using QuanLyHangHoa.Updates;
using QuanLyHangHoa.ViewModels;

namespace QuanLyHangHoa.Tests.ViewModels;

public class UpdateViewModelTests
{
    [Fact]
    public void Initial_state_is_idle_and_download_is_disabled()
    {
        var viewModel = CreateViewModel(new FakeUpdateOperations());

        Assert.Equal(UpdateUiState.Idle, viewModel.State);
        Assert.False(viewModel.DownloadUpdateCommand.CanExecute(null));
    }

    [Fact]
    public async Task Check_moves_to_available_and_exposes_release_information()
    {
        var candidate = CreateCandidate("1.1.0");
        var operations = new FakeUpdateOperations
        {
            CheckResult = new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, candidate)
        };
        var viewModel = CreateViewModel(operations);

        await viewModel.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Equal(UpdateUiState.Available, viewModel.State);
        Assert.Equal("1.1.0", viewModel.AvailableVersion);
        Assert.Equal("Sửa lỗi và cải thiện ổn định.", viewModel.ReleaseNotes);
        Assert.True(viewModel.HasUpdate);
        Assert.True(viewModel.DownloadUpdateCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(UpdateCheckStatus.NoUpdate, UpdateUiState.UpToDate)]
    [InlineData(UpdateCheckStatus.Offline, UpdateUiState.Failed)]
    [InlineData(UpdateCheckStatus.InvalidRelease, UpdateUiState.Failed)]
    public async Task Check_maps_non_available_results_to_safe_UI_states(
        UpdateCheckStatus checkStatus,
        UpdateUiState expectedState)
    {
        var operations = new FakeUpdateOperations
        {
            CheckResult = new UpdateCheckResult(checkStatus, ErrorCode: "UPD-OFFLINE")
        };
        var viewModel = CreateViewModel(operations);

        await viewModel.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Equal(expectedState, viewModel.State);
        Assert.False(viewModel.HasUpdate);
        Assert.False(viewModel.DownloadUpdateCommand.CanExecute(null));
    }

    [Fact]
    public async Task Automatic_check_uses_the_throttled_service_mode()
    {
        var operations = new FakeUpdateOperations();
        var viewModel = CreateViewModel(operations);

        viewModel.AutomaticUpdatesEnabled = true;
        await viewModel.CheckAutomaticallyAsync();

        Assert.False(operations.LastManual);
        Assert.Equal(1, operations.CheckCount);
    }

    [Fact]
    public async Task Double_check_does_not_start_two_concurrent_requests()
    {
        var gate = new TaskCompletionSource<UpdateCheckResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var operations = new FakeUpdateOperations { CheckGate = gate };
        var viewModel = CreateViewModel(operations);

        var first = viewModel.CheckForUpdatesCommand.ExecuteAsync(null);
        var second = viewModel.CheckForUpdatesCommand.ExecuteAsync(null);
        gate.SetResult(new UpdateCheckResult(UpdateCheckStatus.NoUpdate));
        await Task.WhenAll(first, second);

        Assert.Equal(1, operations.CheckCount);
        Assert.Equal(UpdateUiState.UpToDate, viewModel.State);
    }

    [Fact]
    public async Task Download_prepares_but_does_not_launch_until_explicitly_confirmed()
    {
        var candidate = CreateCandidate("1.1.0");
        var operations = new FakeUpdateOperations { CheckResult = new(UpdateCheckStatus.UpdateAvailable, candidate) };
        var confirm = false;
        var vm = CreateViewModel(operations, confirm: () => confirm);
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        await vm.DownloadUpdateCommand.ExecuteAsync(null);
        Assert.Equal(100,vm.ProgressPercent);
        Assert.Equal(UpdateUiState.Ready,vm.State);
        Assert.Equal(0, operations.LaunchCount);
        await vm.InstallPreparedCommand.ExecuteAsync(null);
        Assert.Equal(0, operations.LaunchCount);
        confirm = true;
        await vm.InstallPreparedCommand.ExecuteAsync(null);
        Assert.Equal(1,operations.LaunchCount);
    }

    [Fact]
    public async Task Failed_installer_launch_keeps_ready_session_open()
    {
        var operations = new FakeUpdateOperations
        {
            CheckResult = new(UpdateCheckStatus.UpdateAvailable,CreateCandidate("1.1.0")),
            LaunchException = new InvalidOperationException("launcher failed")
        };
        var vm = CreateViewModel(operations);
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        await vm.DownloadUpdateCommand.ExecuteAsync(null);
        await vm.InstallPreparedCommand.ExecuteAsync(null);
        Assert.Equal(UpdateUiState.Failed,vm.State);
        Assert.Equal(1,operations.LaunchCount);
    }

    [Fact]
    public async Task Mandatory_update_is_visible_but_never_installed_automatically()
    {
        var ops=new FakeUpdateOperations {CheckResult=new(UpdateCheckStatus.UpdateAvailable,CreateCandidate("1.1.0") with { Mandatory=true })};
        var vm=CreateViewModel(ops);
        vm.AutomaticUpdatesEnabled=true;
        await vm.CheckAutomaticallyAsync();
        Assert.True(vm.IsMandatory);
        Assert.Equal(UpdateUiState.Ready,vm.State);
        Assert.Equal(0,ops.LaunchCount);
    }

    [Fact]
    public async Task Off_does_not_check_in_background_but_manual_check_remains_available()
    {
        var ops = new FakeUpdateOperations();
        var vm = CreateViewModel(ops);
        await vm.CheckAutomaticallyAsync();
        Assert.Equal(0,ops.CheckCount);
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.Equal(1,ops.CheckCount);
        Assert.True(ops.LastManual);
    }

    [Fact]
    public async Task Enabled_offline_and_reconnect_checks_and_downloads_once_without_launching()
    {
        var ops = new FakeUpdateOperations { CheckResult = new(UpdateCheckStatus.UpdateAvailable,CreateCandidate("1.1.0")) };
        bool online = false;
        var now = DateTimeOffset.UtcNow;
        var vm = CreateViewModel(ops, network:()=>online, clock:()=>now);
        vm.AutomaticUpdatesEnabled = true;
        await vm.CheckAutomaticallyAsync();
        Assert.Equal(0,ops.CheckCount);
        online=true; await vm.CheckAutomaticallyAsync();
        Assert.Equal(1,ops.CheckCount); Assert.Equal(1,ops.DownloadCount); Assert.Equal(0,ops.LaunchCount);
        await vm.CheckAutomaticallyAsync();
        Assert.Equal(1,ops.CheckCount);
        online=false; await vm.CheckAutomaticallyAsync();
        online=true; await vm.CheckAutomaticallyAsync();
        Assert.Equal(2,ops.CheckCount);
        Assert.Equal(1,ops.DownloadCount);
        Assert.Equal(UpdateUiState.Ready,vm.State);
    }

    [Fact]
    public async Task Disabling_cancels_inflight_automatic_check_without_download()
    {
        var gate = new TaskCompletionSource<UpdateCheckResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ops = new FakeUpdateOperations { CheckGate=gate };
        var vm = CreateViewModel(ops);
        vm.AutomaticUpdatesEnabled=true;
        var check = vm.CheckAutomaticallyAsync();
        await ops.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.AutomaticUpdatesEnabled=false;
        gate.TrySetResult(new(UpdateCheckStatus.UpdateAvailable,CreateCandidate("1.1.0")));
        await check;
        Assert.Equal(0,ops.DownloadCount); Assert.Equal(0,ops.LaunchCount);
        await vm.CheckAutomaticallyAsync(); Assert.Equal(1,ops.CheckCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Off_or_logout_stops_active_download_without_preparing_or_launching(bool logout)
    {
        var ops=new FakeUpdateOperations {
            CheckResult = new(UpdateCheckStatus.UpdateAvailable,CreateCandidate("1.1.0")),
            DownloadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        var vm=CreateViewModel(ops);
        vm.AutomaticUpdatesEnabled=true;
        var task=vm.CheckAutomaticallyAsync();
        await ops.DownloadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if(logout) vm.StopAutomaticUpdates(); else vm.AutomaticUpdatesEnabled=false;
        await task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(vm.InstallPreparedCommand.CanExecute(null));
        Assert.Equal(0,ops.LaunchCount);
    }

    [Fact]
    public async Task Fresh_authorization_and_confirmation_are_both_required_to_launch()
    {
        var ops = new FakeUpdateOperations { CheckResult = new(UpdateCheckStatus.UpdateAvailable,CreateCandidate("1.1.0")) };
        bool auth = false;
        var vm=CreateViewModel(ops, auth:()=>auth);
        vm.AutomaticUpdatesEnabled=true;
        await vm.CheckAutomaticallyAsync();
        await vm.InstallPreparedCommand.ExecuteAsync(null);
        Assert.Equal(0,ops.LaunchCount);
        var staff = CreateViewModel(ops, canRequest:()=>false);
        staff.AutomaticUpdatesEnabled=true;
        await staff.CheckAutomaticallyAsync();
        Assert.False(staff.InstallPreparedCommand.CanExecute(null));
        Assert.Equal(0,ops.LaunchCount);
    }

    [Fact]
    public void Automatic_preference_is_per_user_persisted_and_defaults_to_off()
    {
        var directory=Path.Combine(Path.GetTempPath(),"WareProAutoQA",Guid.NewGuid().ToString("N"));
        try
        {
            var store = new UpdateStateStore(Path.Combine(directory,"state.json"));
            var ops = new FakeUpdateOperations();
            var vm=CreateViewModel(ops,store:store);
            Assert.False(vm.AutomaticUpdatesEnabled);
            vm.AutomaticUpdatesEnabled=true;
            var next=CreateViewModel(ops,store:new UpdateStateStore(Path.Combine(directory,"state.json")));
            Assert.True(next.AutomaticUpdatesEnabled);
            next.AutomaticUpdatesEnabled=false;
            Assert.False(store.Load().AutomaticUpdatesEnabled);
        }
        finally { if(Directory.Exists(directory))Directory.Delete(directory,true); }
    }

    [Theory]
    [InlineData("Chưa kiểm tra", "")]
    [InlineData("", "Nhà phát hành chưa cung cấp nội dung cập nhật.")]
    public async Task Publisher_notes_remain_raw_and_placeholder_is_separate(string notes,string placeholder)
    {
        var candidate=CreateCandidate("1.1.0");
        candidate.Release.Manifest.ReleaseNotes=notes;
        var operations=new FakeUpdateOperations { CheckResult=new(UpdateCheckStatus.UpdateAvailable,candidate) };
        var vm=CreateViewModel(operations);
        Assert.Empty(vm.ReleaseNotes);
        Assert.NotEmpty(vm.ReleaseNotesPlaceholder);
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.Equal(notes,vm.ReleaseNotes);
        Assert.Equal(placeholder,vm.ReleaseNotesPlaceholder);
        Assert.Empty(vm.TechnicalDetails);
    }

    [Fact]
    public async Task Invalid_new_metadata_clears_ready_install_and_does_not_launch_stale_package()
    {
        var ops=new FakeUpdateOperations{CheckResult=new(UpdateCheckStatus.UpdateAvailable,CreateCandidate("1.1.0"))};
        var vm=CreateViewModel(ops);
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        await vm.DownloadUpdateCommand.ExecuteAsync(null);
        Assert.True(vm.InstallPreparedCommand.CanExecute(null));
        ops.CheckResult=new(UpdateCheckStatus.InvalidRelease,ErrorCode:"UPD-MANIFEST-SIGNATURE");
        await vm.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.False(vm.InstallPreparedCommand.CanExecute(null));
        Assert.False(vm.HasUpdate);
        Assert.Equal(0,ops.LaunchCount);
    }

    [Fact]
    public void Update_view_uses_safe_text_bindings_and_no_purple_or_violet()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var xaml = File.ReadAllText(Path.Combine(
            root, "WarePro.Desktop", "Views", "UpdateView.xaml"));

        foreach (var binding in new[]
                 {
                     "CurrentVersion",
                     "AvailableVersion",
                     "ReleaseNotes",
                     "ProgressPercent",
                     "CheckForUpdatesCommand",
                     "DownloadUpdateCommand"
                 })
        {
            Assert.Contains(binding, xaml, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("purple", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("violet", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Text=\"{Binding ReleaseNotes}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"{loc:Display Path=ReleaseNotesPlaceholder}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("{loc:Display Path=ReleaseNotes}", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("WebBrowser", xaml, StringComparison.OrdinalIgnoreCase);
    }

    private static UpdateViewModel CreateViewModel(
        IUpdateOperations operations, Func<bool>? confirm=null,Func<bool>? auth=null,Func<bool>? canRequest=null,
        Func<bool>? network=null,Func<DateTimeOffset>? clock=null,IUpdateStateStore? store=null) => new(
        operations, currentVersion: "1.0.0", currentSchemaVersion: 5,
        downloadDirectory: Path.Combine(Path.GetTempPath(), "WarePro", "Updates"),
        installerLogPath: Path.Combine(Path.GetTempPath(), "WarePro", "Logs", "update.log"),
        stateStore:store, networkAvailable:network, clock:clock,
        canRequestInstall:canRequest??(()=>true),authorizeInstall:auth??(()=>true),confirmInstall:confirm??(()=>true));

    private static UpdateCandidate CreateCandidate(string version)
    {
        var manifest = new UpdateManifest
        {
            SchemaVersion = 1,
            Version = version,
            MinimumClientVersion = "1.0.0",
            MinimumSchemaVersion = 5,
            MaximumSchemaVersion = 5,
            InstallerAssetName = "WarePro-Setup.exe",
            InstallerSize = 1024,
            Sha256 = new string('a', 64),
            Mandatory = false,
            ReleaseNotes = "Sửa lỗi và cải thiện ổn định."
        };
        var release = new UpdateRelease(
            SemanticVersion.Parse(version),
            false,
            false,
            new Uri("https://example.test/WarePro-Setup.exe"),
            manifest.InstallerSize,
            manifest,new SignedManifestEnvelope([1],[2]));
        return new UpdateCandidate(release, Mandatory: false);
    }

    private sealed class FakeUpdateOperations : IUpdateOperations
    {
        public UpdateCheckResult CheckResult { get; set; } =
            new(UpdateCheckStatus.NoUpdate);
        public TaskCompletionSource<UpdateCheckResult>? CheckGate { get; init; }
        public TaskCompletionSource DownloadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? DownloadGate { get; init; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CheckCount { get; private set; }
        public int DownloadCount { get; private set; }
        public int LaunchCount { get; private set; }
        public bool LastManual { get; private set; } = true;
        public Exception? LaunchException { get; init; }

        public Task<UpdateCheckResult> CheckAsync(
            string currentVersion,
            int currentSchemaVersion,
            bool manual,
            CancellationToken cancellationToken)
        {
            CheckCount++;
            LastManual = manual;
            Entered.TrySetResult();
            return CheckGate?.Task.WaitAsync(cancellationToken) ?? Task.FromResult(CheckResult);
        }

        public async Task<PreparedUpdate> DownloadAndPrepareAsync(
            UpdateCandidate candidate,
            string downloadDirectory,
            CancellationToken cancellationToken)
        {
            DownloadCount++;
            DownloadEntered.TrySetResult();
            if (DownloadGate is not null) await DownloadGate.Task.WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new PreparedUpdate(
                candidate.Version.ToString(),
                Path.Combine(downloadDirectory, $"WarePro-Setup-{candidate.Version}.exe"),candidate.Release.Manifest.Sha256,candidate.Release.InstallerSize,candidate.Release.SignedManifest);
        }

        public void LaunchPreparedInstaller(PreparedUpdate update, string logPath, CancellationToken cancellationToken=default)
        {
            LaunchCount++;
            if (LaunchException is not null) throw LaunchException;
        }
    }
}
