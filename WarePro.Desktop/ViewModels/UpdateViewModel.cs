using System;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuanLyHangHoa.Configuration;
using QuanLyHangHoa.Localization;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Updates;

namespace QuanLyHangHoa.ViewModels;

public enum UpdateUiState { Idle, Checking, Available, Downloading, Ready, Failed, UpToDate }

public partial class UpdateViewModel : ObservableObject
{
    private readonly IUpdateOperations _operations;
    private readonly IUpdateStateStore? _stateStore;
    private readonly int _currentSchemaVersion;
    private readonly string _downloadDirectory;
    private readonly string _installerLogPath;
    private readonly Func<bool> _networkAvailable, _canRequestInstall, _authorizeInstall, _confirmInstall;
    private readonly Func<DateTimeOffset> _clock;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _automaticRequest;
    private DispatcherTimer? _timer;
    private UpdateCandidate? _candidate;
    private PreparedUpdate? _prepared;
    private bool _busy, _revertingPreference;
    private bool? _lastOnline;
    private DateTimeOffset _nextAutomaticAttempt;

    [ObservableProperty] private UpdateUiState _state = UpdateUiState.Idle;
    private readonly string _currentVersion;
    public string CurrentVersion => _currentVersion;
    [ObservableProperty] private string _availableVersion = "-";
    // Release notes are publisher-authored content, never an app-localization key.
    [ObservableProperty] private string _releaseNotes = string.Empty;
    [ObservableProperty] private string _releaseNotesPlaceholder = "Chưa kiểm tra bản cập nhật.";
    [ObservableProperty] private string _technicalDetails = string.Empty;
    [ObservableProperty] private string _lastCheck = "Chưa kiểm tra";
    [ObservableProperty] private string _downloadSize = "-";
    [ObservableProperty] private bool _isMandatory;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _statusMessage = "Bạn có thể tiếp tục sử dụng WarePro trong khi kiểm tra.";
    [ObservableProperty] private string _errorAction = string.Empty;
    [ObservableProperty] private bool _automaticUpdatesEnabled;
    public string StateLabel => State switch
    {
        UpdateUiState.Checking => "Đang kiểm tra", UpdateUiState.Available => "Có bản cập nhật",
        UpdateUiState.Downloading => "Đang tải", UpdateUiState.Ready => "Sẵn sàng",
        UpdateUiState.Failed => "Chưa thành công", UpdateUiState.UpToDate => "Đã mới nhất", _ => "Chưa kiểm tra"
    };
    partial void OnStateChanged(UpdateUiState value) => OnPropertyChanged(nameof(StateLabel));

    public UpdateViewModel(IUpdateOperations operations, string currentVersion, int currentSchemaVersion,
        string downloadDirectory, string installerLogPath, IUpdateStateStore? stateStore = null,
        Func<bool>? networkAvailable = null, Func<DateTimeOffset>? clock = null,
        Func<bool>? canRequestInstall = null, Func<bool>? authorizeInstall = null, Func<bool>? confirmInstall = null)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _currentVersion = currentVersion; _currentSchemaVersion = currentSchemaVersion;
        _downloadDirectory = downloadDirectory; _installerLogPath = installerLogPath; _stateStore = stateStore;
        _automaticUpdatesEnabled = stateStore?.Load().AutomaticUpdatesEnabled ?? false;
        _networkAvailable = networkAvailable ?? (() => true);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _canRequestInstall = canRequestInstall ?? (() => false);
        _authorizeInstall = authorizeInstall ?? (() => false);
        _confirmInstall = confirmInstall ?? (() => false);
    }

    public bool HasUpdate => _candidate is not null || _prepared is not null;
    public event Action<bool>? UpdateAvailabilityChanged;

    public static UpdateViewModel CreateDefault(Func<bool> canRequestInstall, Func<bool> authorizeInstall)
    {
        var assembly = typeof(UpdateViewModel).Assembly;
        var currentVersion = (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString() ?? "1.0.0").Split('+', 2)[0];
        var publisherThumbprint = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => string.Equals(attribute.Key, "WareProPublisherThumbprint", StringComparison.Ordinal))?.Value ?? string.Empty;
        var settings = new WareProSettingsStore().Load() ?? WareProSettings.CreateDefault();
        var repository = settings.Updates.ResolveRepositoryForUpdate();
        var manifestTrust = ReleaseManifestTrust.FromEmbeddedKey();
        var client = GitHubReleaseClient.CreateDefault(repository, currentVersion, manifestTrust);
        var state = new UpdateStateStore();
        var service = new UpdateService(client, state, new AuthenticodeVerifier(), new ProcessInstallerLauncher(),
            publisherThumbprint, () => DateTimeOffset.UtcNow, manifestTrust, repository, currentVersion,
            DatabaseCompatibilityService.CurrentSchemaVersion, settings.Updates.CheckIntervalHours);
        var paths = WareProPaths.Current;
        return new UpdateViewModel(new UpdateOperationsAdapter(service), currentVersion,
            DatabaseCompatibilityService.CurrentSchemaVersion, paths.UpdateCacheDirectory,
            System.IO.Path.Combine(paths.UserLogDirectory, "update-installer.log"),
            state, NetworkInterface.GetIsNetworkAvailable, canRequestInstall: canRequestInstall,
            authorizeInstall: authorizeInstall, confirmInstall: () =>
                MessageBox.Show(Loc.T("Hãy lưu công việc, đóng các phiên WarePro khác và chọn thời điểm bảo trì trước khi cài. Trình cài có thể nâng cấp cơ sở dữ liệu. Hãy đóng WarePro thủ công trước khi tiếp tục trong trình cài. WarePro đã xác minh chữ ký bản kê khai và SHA-256; Windows có thể cảnh báo nếu bộ cài không có Authenticode. Không tắt tính năng bảo vệ của Windows. Mở trình cài ngay?"),
                    Loc.T("Xác nhận cài cập nhật"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No) == MessageBoxResult.Yes);
    }

    partial void OnAutomaticUpdatesEnabledChanged(bool value)
    {
        if (_revertingPreference) return;
        try { _stateStore?.Change(s => s.AutomaticUpdatesEnabled = value); }
        catch (Exception)
        {
            _revertingPreference = true;
            try { AutomaticUpdatesEnabled = !value; }
            finally { _revertingPreference = false; }
            ErrorAction = "Không thể lưu lựa chọn tự động cập nhật. Vui lòng thử lại.";
            return;
        }
        if (!value) _automaticRequest?.Cancel();
        else
        {
            _nextAutomaticAttempt = DateTimeOffset.MinValue;
            if (_timer is not null) _ = CheckAutomaticallyAsync();
        }
    }

    // Timer is UI-owned and stopped on logout/session invalidation/window close.
    // A short poll detects reconnection without retaining static network event handlers.
    public Task StartAutomaticUpdatesAsync()
    {
        if (_timer is null && !_lifetime.IsCancellationRequested)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _timer.Tick += AutomaticTimerTick;
            _timer.Start();
        }
        return CheckAutomaticallyAsync();
    }
    private async void AutomaticTimerTick(object? sender, EventArgs e) => await CheckAutomaticallyAsync();
    public void StopAutomaticUpdates()
    {
        if (_timer is not null) { _timer.Stop(); _timer.Tick -= AutomaticTimerTick; _timer = null; }
        _automaticRequest?.Cancel();
        _lifetime.Cancel();
    }
    public async Task CheckAutomaticallyAsync()
    {
        if (!AutomaticUpdatesEnabled || _lifetime.IsCancellationRequested) return;
        bool online;
        try { online = _networkAvailable(); } catch { online = false; }
        if (!online) { _lastOnline = false; _automaticRequest?.Cancel(); return; }
        if (_lastOnline == false) _nextAutomaticAttempt = DateTimeOffset.MinValue;
        _lastOnline = true;
        if (_busy || _clock() < _nextAutomaticAttempt) return;
        _nextAutomaticAttempt = _clock().AddMinutes(15);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _automaticRequest = request;
        try { await CheckCoreAsync(false, request.Token); }
        finally { if (ReferenceEquals(_automaticRequest, request)) _automaticRequest = null; }
    }
    private bool CanCheckForUpdates() => !_busy && !_lifetime.IsCancellationRequested;
    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private Task CheckForUpdates() => CheckCoreAsync(true, _lifetime.Token);

    private async Task CheckCoreAsync(bool manual, CancellationToken token)
    {
        if (_busy || token.IsCancellationRequested) return;
        _busy = true;
        var previousState = State;
        if (manual || _candidate is null && _prepared is null) State = UpdateUiState.Checking;
        if (manual) StatusMessage = "Đang kiểm tra bản cập nhật...";
        ErrorAction = string.Empty; TechnicalDetails = string.Empty; NotifyCommandState();
        try
        {
            var result = await Task.Run(() => _operations.CheckAsync(CurrentVersion, _currentSchemaVersion, manual, token), token);
            token.ThrowIfCancellationRequested();
            if (result.Status != UpdateCheckStatus.Skipped)
            {
                LastCheck = DateTimeOffset.Now.ToString("g", CultureInfo.CurrentCulture);
                ApplyCheckResult(result);
            }
            else State = previousState;
            if (!manual && AutomaticUpdatesEnabled && _candidate is not null && _prepared is null &&
                result.Status is UpdateCheckStatus.UpdateAvailable or UpdateCheckStatus.Skipped)
                await PrepareCoreAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            State = _prepared is not null ? UpdateUiState.Ready : _candidate is not null ? UpdateUiState.Available : previousState;
            StatusMessage = "Đã hủy tác vụ cập nhật.";
        }
        catch (Exception ex)
        {
            _candidate = null; _prepared = null; IsMandatory = false;
            State = UpdateUiState.Failed; StatusMessage = "Không thể kiểm tra hoặc tải cập nhật.";
            ErrorAction = "Thử lại khi kết nối mạng ổn định.";
            TechnicalDetails = SensitiveDataRedactor.Redact(ex.Message);
        }
        finally { _busy = false; NotifyCommandState(); }
    }
    private bool CanDownloadUpdate() => !_busy && _candidate is not null && _prepared is null && !_lifetime.IsCancellationRequested;
    [RelayCommand(CanExecute = nameof(CanDownloadUpdate))]
    private async Task DownloadUpdate()
    {
        if (!CanDownloadUpdate()) return;
        _busy = true; TechnicalDetails = string.Empty; NotifyCommandState();
        try { await PrepareCoreAsync(_lifetime.Token); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { State = UpdateUiState.Available; }
        catch (Exception ex)
        {
            State = UpdateUiState.Failed; StatusMessage = "Không thể chuẩn bị bản cập nhật.";
            ErrorAction = "Kiểm tra mạng, dung lượng ổ đĩa và chữ ký bản kê khai.";
            TechnicalDetails = SensitiveDataRedactor.Redact(ex.Message);
        }
        finally { _busy = false; NotifyCommandState(); }
    }
    private async Task PrepareCoreAsync(CancellationToken token)
    {
        if (_candidate is null) return;
        var candidate = _candidate;
        State = UpdateUiState.Downloading; ProgressPercent = 0;
        StatusMessage = "Đang tải và kiểm tra chữ ký bản kê khai, SHA-256 bộ cài...";
        var package = await Task.Run(() => _operations.DownloadAndPrepareAsync(candidate, _downloadDirectory, token), token);
        token.ThrowIfCancellationRequested();
        _prepared = package; ProgressPercent = 100; State = UpdateUiState.Ready;
        StatusMessage = _canRequestInstall() ? "Bộ cài đã xác minh. Bạn chủ động chọn thời điểm cài."
            : "Bộ cài đã xác minh. Vui lòng liên hệ quản trị viên để cài đặt.";
    }
    private bool CanInstallPrepared() => !_busy && _prepared is not null && !_lifetime.IsCancellationRequested && _canRequestInstall();
    [RelayCommand(CanExecute = nameof(CanInstallPrepared))]
    private async Task InstallPrepared()
    {
        if (!CanInstallPrepared()) return;
        _busy = true; TechnicalDetails = string.Empty; NotifyCommandState();
        try
        {
            if (!_authorizeInstall() || !_confirmInstall() || !_authorizeInstall())
            {
                StatusMessage = "Chưa cài bản cập nhật. Hãy chọn thời điểm bảo trì phù hợp.";
                return;
            }
            _lifetime.Token.ThrowIfCancellationRequested();
            var package = _prepared!;
            await Task.Run(() => _operations.LaunchPreparedInstaller(package, _installerLogPath, _lifetime.Token), _lifetime.Token);
            // Do not close any active session. The installer enforces SQL maintenance/lease gates.
            StatusMessage = "Đã mở trình cài. Hãy lưu công việc và đóng WarePro thủ công trước khi cài.";
            _prepared = null; _candidate = null; IsMandatory = false; State = UpdateUiState.Idle;
        }
        catch (Exception ex)
        {
            State = UpdateUiState.Failed; StatusMessage = "Không thể mở trình cài đã xác minh.";
            ErrorAction = "Kiểm tra quyền quản trị, chữ ký và thời điểm bảo trì.";
            TechnicalDetails = SensitiveDataRedactor.Redact(ex.Message); _prepared = null;
        }
        finally { _busy = false; NotifyCommandState(); }
    }
    private void ApplyCheckResult(UpdateCheckResult result)
    {
        switch (result.Status)
        {
            case UpdateCheckStatus.UpdateAvailable when result.Candidate is not null:
                var incoming = result.Candidate;
                if (_prepared is not null && (!string.Equals(_prepared.Version, incoming.Version.ToString(), StringComparison.Ordinal)
                    || !string.Equals(_prepared.VerifiedSha256, incoming.Release.Manifest.Sha256, StringComparison.OrdinalIgnoreCase)
                    || _prepared.VerifiedSize != incoming.Release.InstallerSize
                    || _prepared.SignedManifest?.ContentEquals(incoming.Release.SignedManifest) != true))
                    _prepared = null;
                _candidate = incoming; AvailableVersion = incoming.Version.ToString();
                ReleaseNotes = incoming.Release.Manifest.ReleaseNotes ?? string.Empty;
                ReleaseNotesPlaceholder = string.IsNullOrWhiteSpace(ReleaseNotes)
                    ? "Nhà phát hành chưa cung cấp nội dung cập nhật." : string.Empty;
                DownloadSize = $"{incoming.Release.InstallerSize / 1024d / 1024d:N1} MB";
                IsMandatory = incoming.Mandatory;
                State = _prepared is not null ? UpdateUiState.Ready : UpdateUiState.Available;
                StatusMessage = _prepared is not null
                    ? (_canRequestInstall() ? "Bộ cài đã xác minh. Bạn chủ động chọn thời điểm cài." : "Bộ cài đã xác minh. Vui lòng liên hệ quản trị viên để cài đặt.")
                    : "Có bản cập nhật mới. Bạn chủ động chọn thời điểm cài.";
                break;
            case UpdateCheckStatus.NoUpdate:
                _candidate = null; _prepared = null; IsMandatory = false; ProgressPercent = 0;
                State = UpdateUiState.UpToDate; StatusMessage = "WarePro đang ở phiên bản mới nhất.";
                ReleaseNotes = string.Empty; ReleaseNotesPlaceholder = "Không có bản cập nhật mới."; AvailableVersion = "-"; DownloadSize = "-"; break;
            case UpdateCheckStatus.Offline:
                State = _prepared is not null ? UpdateUiState.Ready : UpdateUiState.Failed;
                StatusMessage = "Không thể kết nối máy chủ cập nhật."; ErrorAction = "Tiếp tục làm việc và thử lại sau."; break;
            default:
                _candidate = null; _prepared = null; IsMandatory = false; State = UpdateUiState.Failed;
                ReleaseNotes = string.Empty; ReleaseNotesPlaceholder = "Thông tin bản cập nhật không hợp lệ.";
                StatusMessage = "Thông tin bản cập nhật không hợp lệ."; ErrorAction = "Không cài file này; kiểm tra chữ ký bản kê khai và nguồn phát hành."; break;
        }
    }
    private void NotifyCommandState()
    {
        OnPropertyChanged(nameof(HasUpdate)); UpdateAvailabilityChanged?.Invoke(HasUpdate);
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        DownloadUpdateCommand.NotifyCanExecuteChanged(); InstallPreparedCommand.NotifyCanExecuteChanged();
    }
}
