using QuanLyHangHoa.Localization;
using System;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace QuanLyHangHoa.ViewModels
{
    public partial class WarrantyViewModel : ObservableObject, IRefreshable
    {
        private readonly WarrantyClaimService _warrantyService;
        private readonly Action<string, string> _showMessage;
        private readonly AppUser _currentUser;
        private readonly Func<AppDbContext> _contextFactory;
        private CancellationTokenSource? _filterDebounceCts;
        private CancellationTokenSource? _loadCts;

        // Create Claim fields
        [ObservableProperty] private string _claimCode = string.Empty;
        [ObservableProperty] private string _serialNumber = string.Empty;
        [ObservableProperty] private string _problemDescription = string.Empty;
        [ObservableProperty] private string _statusMessage = string.Empty;
        [ObservableProperty] private ObservableCollection<string> _availableSerials = new();

        // List & Filter fields
        [ObservableProperty] private ObservableCollection<WarrantyClaim> _warranties = new();
        [ObservableProperty] private WarrantyClaim? _selectedWarranty;
        [ObservableProperty] private string _searchSerial = string.Empty;
        [ObservableProperty] private string _searchCustomer = string.Empty;
        [ObservableProperty] private string _searchClaimCode = string.Empty;
        [ObservableProperty] private string _selectedStatusFilter = "Tất cả";
        [ObservableProperty] private DateTime? _searchFromDate;
        [ObservableProperty] private DateTime? _searchToDate;
        [ObservableProperty] private bool _isAdvancedFilterOpen;
        [ObservableProperty] private List<string> _statusList = new() { "Tất cả", "Open", "Ready", "ManufacturerWait", "Closed", "Rejected" };

        // Resolution fields
        [ObservableProperty] private string _technicalConclusion = string.Empty;
        [ObservableProperty] private string _manufacturerNote = string.Empty;
        [ObservableProperty] private string _rejectionReason = string.Empty;
        [ObservableProperty] private string _replacementSerialNumber = string.Empty;

        // Manufacturer tracking fields
        [ObservableProperty] private string _manufacturerName = string.Empty;
        [ObservableProperty] private string _manufacturerTrackingCode = string.Empty;
        [ObservableProperty] private DateTime? _manufacturerExpectedReturnDate;
        [ObservableProperty] private string _newManufacturerSerial = string.Empty;

        // Summary stats
        [ObservableProperty] private int _totalWarrantyCount;
        [ObservableProperty] private int _repairingCount;
        [ObservableProperty] private int _completedCount;
        [ObservableProperty] private int _overdueCount;

        // Detailed stats for footer
        [ObservableProperty] private int _openCount;
        [ObservableProperty] private int _manufacturerWaitCount;
        [ObservableProperty] private int _readyCount;
        [ObservableProperty] private int _closedCount;
        [ObservableProperty] private int _rejectedCount;

        // Detail panel visibility
        [ObservableProperty] private bool _isDetailPanelOpen;

        public bool CanApproveStockReplacement =>
            AuthorizationService.CanPerform(_currentUser, PermissionAction.CreateWarrantyClaim)
            && IsActionAllowed(WarrantyClaimAction.Resolve);

        public bool CanHandoffWarranty =>
            AuthorizationService.CanPerform(_currentUser, PermissionAction.CreateWarrantyClaim)
            && IsActionAllowed(WarrantyClaimAction.Close);

        public bool CanDeleteWarranty =>
            AuthorizationService.CanPerform(_currentUser, PermissionAction.CreateWarrantyClaim)
            && WarrantyClaimTransitions.CanDelete(SelectedWarranty);

        public bool CanCompleteRepair => IsActionAllowed(WarrantyClaimAction.CompleteShopRepair);

        public bool CanSendManufacturer => IsActionAllowed(WarrantyClaimAction.Send);

        public bool CanReceiveManufacturerRepaired =>
            IsActionAllowed(WarrantyClaimAction.ReceiveManufacturerRepair);

        public bool CanReceiveManufacturerReplaced =>
            IsActionAllowed(WarrantyClaimAction.ReceiveManufacturerReplacement);

        public bool CanReceiveManufacturerActions =>
            CanReceiveManufacturerRepaired || CanReceiveManufacturerReplaced;

        public bool CanRejectWarranty => IsActionAllowed(WarrantyClaimAction.Reject);

        public bool CanReplaceWarrantySerial => IsActionAllowed(WarrantyClaimAction.ReplaceFromStock);

        public bool IsSelectedWarrantyMutable => SelectedWarranty != null
            && !WarrantyClaimTransitions.IsTerminal(SelectedWarranty.Status);

        // trạng thái nút dùng cùng WarrantyClaimTransitions với service để UI và backend không lệch luật
        private bool IsActionAllowed(WarrantyClaimAction action) =>
            SelectedWarranty != null
            && WarrantyClaimTransitions.IsAllowed(SelectedWarranty, action);

        public WarrantyViewModel(AppUser currentUser, Func<AppDbContext> contextFactory)
            : this(
                currentUser,
                contextFactory,
                (message, title) => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information))
        {
        }

        public WarrantyViewModel(
            AppUser currentUser,
            Func<AppDbContext> contextFactory,
            Action<string, string> showMessage)
        {
            _currentUser = currentUser;
            _contextFactory = contextFactory;
            _warrantyService = new WarrantyClaimService(contextFactory);
            _showMessage = showMessage;
            ClaimCode = CreateDefaultClaimCode();
        }

        // Keep backward-compatible constructor for tests
        public WarrantyViewModel(
            AppUser currentUser,
            Func<AppDbContext> contextFactory,
            Func<string, string, string, int, int> createClaim,
            Action<string, string> showMessage)
        {
            _currentUser = currentUser;
            _contextFactory = contextFactory;
            _warrantyService = new WarrantyClaimService(contextFactory);
            _showMessage = showMessage;
            ClaimCode = CreateDefaultClaimCode();
        }

        [RelayCommand]
        private void ToggleAdvancedFilter() => IsAdvancedFilterOpen = !IsAdvancedFilterOpen;

        [RelayCommand]
        private void ResetFilter()
        {
            SearchSerial = string.Empty;
            SearchCustomer = string.Empty;
            SearchClaimCode = string.Empty;
            SelectedStatusFilter = "Tất cả";
            SearchFromDate = null;
            SearchToDate = null;
        }

        partial void OnSearchSerialChanged(string value) => ScheduleFilterReload();
        partial void OnSearchCustomerChanged(string value) => ScheduleFilterReload();
        partial void OnSearchClaimCodeChanged(string value) => ScheduleFilterReload();
        partial void OnSelectedStatusFilterChanged(string value) => ScheduleFilterReload();
        partial void OnSearchFromDateChanged(DateTime? value) => ScheduleFilterReload();
        partial void OnSearchToDateChanged(DateTime? value) => ScheduleFilterReload();

        // debounce filter danh sách claim, hủy lượt chờ cũ khi người dùng tiếp tục nhập
        private void ScheduleFilterReload()
        {
            _filterDebounceCts?.Cancel();
            _filterDebounceCts?.Dispose();
            _filterDebounceCts = new CancellationTokenSource();
            _ = ReloadAfterDelayAsync(_filterDebounceCts.Token);
        }

        private async Task ReloadAfterDelayAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(300, cancellationToken);
                await LoadData();
            }
            catch (OperationCanceledException)
            {
            }
        }

        [RelayCommand]
        // tải claim và thống kê ở worker, sau đó thay collection một lần để giảm nhấp nháy UI
        public async Task LoadData()
        {
            // chỉ lượt tải mới nhất được phép thay collection; đổi filter liên tiếp sẽ hủy truy vấn cũ.
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            var cancellationToken = _loadCts.Token;

            try
            {
                using var db = _contextFactory();
                var today = DateTime.Today;

                var stats = await db.WarrantyClaims
                    .AsNoTracking()
                    .GroupBy(_ => 1)
                    .Select(group => new
                    {
                        Total = group.Count(),
                        Repairing = group.Count(claim => claim.Status == "Open" || claim.Status == "ManufacturerWait"),
                        Completed = group.Count(claim => claim.Status == "Ready"),
                        Overdue = group.Count(claim => claim.ExpectedReturnDate.HasValue
                            && claim.ExpectedReturnDate.Value < today
                            && claim.Status != "Closed"
                            && claim.Status != "Rejected"),
                        Open = group.Count(claim => claim.Status == "Open"),
                        ManufacturerWait = group.Count(claim => claim.Status == "ManufacturerWait"),
                        Ready = group.Count(claim => claim.Status == "Ready"),
                        Closed = group.Count(claim => claim.Status == "Closed"),
                        Rejected = group.Count(claim => claim.Status == "Rejected")
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                var query = db.WarrantyClaims
                    .AsNoTracking()
                    .Include(claim => claim.ProductSerial)
                    .ThenInclude(serial => serial.Product)
                    .Include(claim => claim.WarrantyCoverage)
                    .ThenInclude(coverage => coverage.Customer)
                    .AsQueryable();

                if (!string.IsNullOrWhiteSpace(SearchClaimCode))
                {
                    var term = SearchClaimCode.ToLower();
                    query = query.Where(claim => claim.ClaimCode != null && claim.ClaimCode.ToLower().Contains(term));
                }

                if (!string.IsNullOrWhiteSpace(SearchSerial))
                {
                    var term = SearchSerial.ToLower();
                    query = query.Where(claim => claim.ProductSerial != null
                        && claim.ProductSerial.SerialNumber.ToLower().Contains(term));
                }

                if (!string.IsNullOrWhiteSpace(SearchCustomer))
                {
                    var term = SearchCustomer.ToLower();
                    query = query.Where(claim => claim.WarrantyCoverage != null
                        && claim.WarrantyCoverage.Customer != null
                        && claim.WarrantyCoverage.Customer.DisplayName.ToLower().Contains(term));
                }

                if (SelectedStatusFilter != "Tất cả")
                {
                    query = query.Where(claim => claim.Status == SelectedStatusFilter);
                }

                var from = SearchFromDate?.Date;
                if (from.HasValue)
                {
                    query = query.Where(claim => claim.ReceivedDate >= from.Value);
                }

                var toExclusive = SearchToDate?.Date.AddDays(1);
                if (toExclusive.HasValue)
                {
                    query = query.Where(claim => claim.ReceivedDate < toExclusive.Value);
                }

                var claims = await query
                    .OrderByDescending(claim => claim.ReceivedDate)
                    .ToListAsync(cancellationToken);

                TotalWarrantyCount = stats?.Total ?? 0;
                RepairingCount = stats?.Repairing ?? 0;
                CompletedCount = stats?.Completed ?? 0;
                OverdueCount = stats?.Overdue ?? 0;
                OpenCount = stats?.Open ?? 0;
                ManufacturerWaitCount = stats?.ManufacturerWait ?? 0;
                ReadyCount = stats?.Ready ?? 0;
                ClosedCount = stats?.Closed ?? 0;
                RejectedCount = stats?.Rejected ?? 0;
                Warranties = new ObservableCollection<WarrantyClaim>(claims);
            }
            catch (OperationCanceledException)
            {
            }
        }

        [RelayCommand]
        private void CreateWarranty()
        {
            SelectedWarranty = null;
            ResetForm();

            LoadAvailableSerials();

            var createClaimWindow = new Views.CreateWarrantyWindow(this);
            createClaimWindow.ShowDialog();
        }

        // chỉ lấy serial có coverage còn hiệu lực làm lựa chọn tạo claim
        public void LoadAvailableSerials()
        {
            try
            {
                using var db = _contextFactory();
                var serials = db.ProductSerials
                    .Where(s => s.WarrantyCoverages.Any(coverage =>
                        coverage.CoverageStatus == "Active"
                        && coverage.WarrantyStartDate.Date <= DateTime.Today
                        && coverage.WarrantyEndDate.Date >= DateTime.Today))
                    .Select(s => s.SerialNumber)
                    .Distinct()
                    .OrderBy(s => s)
                    .ToList();
                AvailableSerials = new ObservableCollection<string>(serials);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Lỗi tải danh sách Serial: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task CreateWarrantyClaimAsync(object? parameter)
        {
            if (!Validate()) return;
            var operationId = Guid.NewGuid();

            try
            {
                var claimId = await _warrantyService.CreateClaimAsync(
                    ClaimCode.Trim(),
                    SerialNumber.Trim(),
                    ProblemDescription.Trim(),
                    _currentUser.Id,
                    operationId);

                StatusMessage = Loc.Format("Đã tạo phiếu bảo hành #{0}.", claimId);
                _showMessage(StatusMessage, Loc.T("Thông báo"));
                ResetForm();
                await LoadData();

                if (parameter is Window window)
                {
                    window.Close();
                }
            }
            catch (InventoryDomainException ex)
            {
                StatusMessage = Loc.Message(ex.Message);
                _showMessage(Loc.Message(ex.Message), Loc.T("Lỗi bảo hành"));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                StatusMessage = Loc.T(DatabaseWriteUi.TechnicalErrorMessage);
                _showMessage(Loc.T(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi bảo hành"));
            }
        }

        [RelayCommand(CanExecute = nameof(IsSelectedWarrantyMutable))]
        private async Task SaveWarrantyAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null) return;
            await RunWarrantyActionAsync(
                operationId => _warrantyService.UpdateClaimAsync(
                    selected.Id,
                    selected.ProblemDescription,
                    selected.ExpectedReturnDate,
                    selected.RowVersion,
                    _currentUser.Id,
                    operationId),
                Loc.T("Cập nhật phiếu bảo hành thành công!"));
        }

        [RelayCommand(CanExecute = nameof(CanDeleteWarranty))]
        private async Task DeleteWarrantyAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null) return;
            if (MessageBox.Show(Loc.T("Bạn có chắc chắn muốn xóa phiếu bảo hành này?"), Loc.T("Xác nhận"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            await RunWarrantyActionAsync(
                operationId => _warrantyService.DeleteClaimAsync(
                    selected.Id,
                    selected.RowVersion,
                    _currentUser.Id,
                    operationId),
                Loc.T("Đã xóa phiếu bảo hành."));
        }

        [RelayCommand(CanExecute = nameof(CanApproveStockReplacement))]
        private async Task ApproveStockReplacementAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null || !CanApproveStockReplacement) return;
            if (string.IsNullOrWhiteSpace(TechnicalConclusion))
            {
                _showMessage(Loc.T("Vui lòng nhập kết luận kỹ thuật trước khi duyệt đổi máy."), Loc.T("Bảo hành"));
                return;
            }
            await RunWarrantyActionAsync(
                operationId => _warrantyService.ResolveClaimAsync(
                    selected.Id, "Replace", TechnicalConclusion.Trim(), _currentUser.Id, selected.RowVersion, operationId),
                Loc.T("Đã duyệt đổi máy. Mở lại phiếu để chọn serial thay thế và xuất kho."));
        }

        [RelayCommand(CanExecute = nameof(CanHandoffWarranty))]
        private async Task HandoffWarrantyAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null || !CanHandoffWarranty) return;
            await RunWarrantyActionAsync(
                operationId => _warrantyService.CloseClaimAsync(
                    selected.Id, "Đã bàn giao máy cho khách.", _currentUser.Id, selected.RowVersion, operationId),
                Loc.T("Đã xác nhận khách nhận máy và đóng phiếu bảo hành."));
        }

        [RelayCommand(CanExecute = nameof(CanCompleteRepair))]
        private async Task CompleteRepairAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null) return;
            await RunWarrantyActionAsync(
                operationId => _warrantyService.CompleteRepairAsync(
                    selected.Id,
                    TechnicalConclusion.Trim(),
                    _currentUser.Id,
                    selected.RowVersion,
                    operationId),
                Loc.T("Đã hoàn tất sửa bảo hành."));
        }

        [RelayCommand(CanExecute = nameof(CanSendManufacturer))]
        private async Task SendManufacturerAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null) return;
            await RunWarrantyActionAsync(
                operationId => _warrantyService.SendToManufacturerAsync(
                    selected.Id,
                    ManufacturerName.Trim(),
                    ManufacturerTrackingCode.Trim(),
                    ManufacturerExpectedReturnDate,
                    ManufacturerNote.Trim(),
                    _currentUser.Id,
                    selected.RowVersion,
                    operationId),
                Loc.T("Đã gửi hãng bảo hành."));
        }

        [RelayCommand(CanExecute = nameof(CanReceiveManufacturerRepaired))]
        private async Task ReceiveManufacturerRepairedAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null) return;
            await RunWarrantyActionAsync(
                operationId => _warrantyService.ReceiveFromManufacturerRepairedAsync(
                    selected.Id,
                    TechnicalConclusion.Trim(),
                    _currentUser.Id,
                    selected.RowVersion,
                    operationId),
                Loc.T("Đã nhận máy hãng sửa xong, đang chờ bàn giao khách."));
        }

        [RelayCommand(CanExecute = nameof(CanReceiveManufacturerReplaced))]
        private async Task ReceiveManufacturerReplacedAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null) return;
            if (string.IsNullOrWhiteSpace(NewManufacturerSerial))
            {
                _showMessage(Loc.T("Vui lòng nhập Serial mới từ hãng."), Loc.T("Cảnh báo"));
                return;
            }

            if (MessageBox.Show(
                Loc.T("Chỉ xác nhận khi đã nhận máy mới từ hãng và đang giao máy cho khách ngay. Thao tác này nhập, xuất kho và đóng phiếu cùng lúc. Tiếp tục?"),
                Loc.T("Xác nhận nhận máy và giao khách"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            await RunWarrantyActionAsync(
                operationId => _warrantyService.ReceiveFromManufacturerReplacedAsync(
                    selected.Id,
                    NewManufacturerSerial.Trim(),
                    TechnicalConclusion.Trim(),
                    _currentUser.Id,
                    selected.RowVersion,
                    operationId),
                Loc.T("Đã nhận máy đổi từ hãng, bàn giao khách và đóng phiếu; đã ghi phiếu nhập/xuất kho."));
        }

        [RelayCommand(CanExecute = nameof(CanRejectWarranty))]
        private async Task RejectWarrantyAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null) return;
            await RunWarrantyActionAsync(
                operationId => _warrantyService.RejectClaimAsync(
                    selected.Id,
                    RejectionReason.Trim(),
                    _currentUser.Id,
                    selected.RowVersion,
                    operationId),
                Loc.T("Đã từ chối và trả máy cho khách."));
        }

        [RelayCommand(CanExecute = nameof(CanReplaceWarrantySerial))]
        private async Task ReplaceWarrantySerialAsync()
        {
            var selected = SelectedWarranty;
            if (selected == null) return;
            if (string.IsNullOrWhiteSpace(ReplacementSerialNumber))
            {
                _showMessage(Loc.T("Vui lòng nhập Serial thay thế."), Loc.T("Cảnh báo"));
                return;
            }

            await RunWarrantyActionAsync(
                operationId => _warrantyService.ReplaceSerialAsync(
                    selected.Id,
                    ReplacementSerialNumber.Trim(),
                    TechnicalConclusion.Trim(),
                    selected.RowVersion,
                    _currentUser.Id,
                    operationId),
                Loc.T("Đã đổi serial bảo hành từ kho."));
        }

        [RelayCommand]
        private void PrintWarranty()
        {
            if (SelectedWarranty == null)
            {
                _showMessage(Loc.T("Vui lòng chọn phiếu bảo hành để in."), Loc.T("Cảnh báo"));
                return;
            }

            try
            {
                using var db = _contextFactory();
                var claim = db.WarrantyClaims
                    .Include(c => c.ProductSerial)
                        .ThenInclude(s => s.Product)
                    .Include(c => c.WarrantyCoverage)
                        .ThenInclude(wc => wc.Customer)
                    .Include(c => c.Processor)
                    .FirstOrDefault(c => c.Id == SelectedWarranty.Id);

                if (claim == null)
                {
                    _showMessage(Loc.T("Không tìm thấy phiếu bảo hành."), Loc.T("Lỗi"));
                    return;
                }

                var printWindow = new Views.WarrantyPrintWindow(claim);
                printWindow.ShowDialog();
            }
            catch (InventoryDomainException ex)
            {
                _showMessage(Loc.Message(ex.Message), Loc.T("Lỗi"));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                _showMessage(Loc.T(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        // copy claim đang chọn sang field chi tiết và cập nhật CanExecute của toàn bộ action
        private void ViewDetail()
        {
            if (SelectedWarranty == null) return;

            // Populate fields from selected warranty for editing
            TechnicalConclusion = SelectedWarranty.TechnicalConclusion ?? string.Empty;
            ManufacturerNote = SelectedWarranty.ManufacturerResult ?? string.Empty;
            ManufacturerName = SelectedWarranty.ManufacturerName ?? string.Empty;
            ManufacturerTrackingCode = SelectedWarranty.ManufacturerTrackingCode ?? string.Empty;
            ManufacturerExpectedReturnDate = SelectedWarranty.ManufacturerExpectedReturnDate;
            RejectionReason = SelectedWarranty.RejectionReason ?? string.Empty;
            NewManufacturerSerial = string.Empty;
            ReplacementSerialNumber = string.Empty;
            IsDetailPanelOpen = true;
        }

        partial void OnSelectedWarrantyChanged(WarrantyClaim? value)
        {
            OnPropertyChanged(nameof(CanDeleteWarranty));
            OnPropertyChanged(nameof(CanApproveStockReplacement));
            OnPropertyChanged(nameof(CanHandoffWarranty));
            ApproveStockReplacementCommand.NotifyCanExecuteChanged();
            HandoffWarrantyCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CanCompleteRepair));
            OnPropertyChanged(nameof(CanSendManufacturer));
            OnPropertyChanged(nameof(CanReceiveManufacturerRepaired));
            OnPropertyChanged(nameof(CanReceiveManufacturerReplaced));
            OnPropertyChanged(nameof(CanReceiveManufacturerActions));
            OnPropertyChanged(nameof(CanRejectWarranty));
            OnPropertyChanged(nameof(CanReplaceWarrantySerial));
            OnPropertyChanged(nameof(IsSelectedWarrantyMutable));

            CompleteRepairCommand.NotifyCanExecuteChanged();
            SendManufacturerCommand.NotifyCanExecuteChanged();
            ReceiveManufacturerRepairedCommand.NotifyCanExecuteChanged();
            ReceiveManufacturerReplacedCommand.NotifyCanExecuteChanged();
            RejectWarrantyCommand.NotifyCanExecuteChanged();
            ReplaceWarrantySerialCommand.NotifyCanExecuteChanged();
            SaveWarrantyCommand.NotifyCanExecuteChanged();
            DeleteWarrantyCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand]
        private void CloseDetail()
        {
            IsDetailPanelOpen = false;
        }

        private bool Validate()
        {
            if (string.IsNullOrWhiteSpace(ClaimCode))
            {
                StatusMessage = Loc.T("Vui lòng nhập mã phiếu bảo hành.");
                _showMessage(StatusMessage, Loc.T("Cảnh báo"));
                return false;
            }

            if (string.IsNullOrWhiteSpace(SerialNumber))
            {
                StatusMessage = Loc.T("Vui lòng nhập serial.");
                _showMessage(StatusMessage, Loc.T("Cảnh báo"));
                return false;
            }

            if (string.IsNullOrWhiteSpace(ProblemDescription))
            {
                StatusMessage = Loc.T("Vui lòng nhập mô tả lỗi.");
                _showMessage(StatusMessage, Loc.T("Cảnh báo"));
                return false;
            }

            return true;
        }

        private void ResetForm()
        {
            ClaimCode = CreateDefaultClaimCode();
            SerialNumber = string.Empty;
            ProblemDescription = string.Empty;
        }

        // mỗi action có operation id riêng để executor nhận diện đúng một lần transition khi commit không chắc chắn.
        private async Task RunWarrantyActionAsync(
            Func<Guid, Task> action,
            string successMessage)
        {
            var operationId = Guid.NewGuid();
            try
            {
                await action(operationId);
                StatusMessage = successMessage;
                _showMessage(StatusMessage, Loc.T("Thông báo"));
                await LoadData();
                IsDetailPanelOpen = false;
            }
            // bỏ panel đang giữ snapshot cũ sau conflict; LoadData lấy lại rowversion mới trước thao tác tiếp theo.
            catch (DatabaseWriteConflictException)
            {
                StatusMessage = Loc.T("Phiếu bảo hành đã được thay đổi ở máy khác.");
                _showMessage(Loc.Format("{0} Dữ liệu mới nhất sẽ được tải lại.", StatusMessage), Loc.T("Dữ liệu đã thay đổi"));
                await LoadData();
                IsDetailPanelOpen = false;
            }
            catch (InventoryDomainException ex)
            {
                StatusMessage = Loc.Message(ex.Message);
                _showMessage(Loc.Message(ex.Message), Loc.T("Lỗi bảo hành"));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                StatusMessage = Loc.T(DatabaseWriteUi.TechnicalErrorMessage);
                _showMessage(Loc.T(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi bảo hành"));
            }
        }

        private static string CreateDefaultClaimCode()
        {
            return $"WC-{DateTime.Now:yyyyMMddHHmmss}";
        }

        public void RefreshData()
        {
            _ = LoadData();
        }
    }
}
