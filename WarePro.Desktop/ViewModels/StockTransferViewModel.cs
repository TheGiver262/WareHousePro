using QuanLyHangHoa.Localization;
using System;
using System.Collections.Generic;
using QuanLyHangHoa.Data;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using ClosedXML.Excel;
using Microsoft.Win32;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Views;

namespace QuanLyHangHoa.ViewModels
{
    public partial class StockTransferLineEditor : ObservableObject
    {
        private readonly ProductUnitService _productUnitService;

        [ObservableProperty] private int _id;
        [ObservableProperty] private Product? _selectedProduct;
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsSerialComplete))] private decimal _quantity = 1;
        [ObservableProperty] private Unit? _selectedUnit;
        [ObservableProperty] private ObservableCollection<Unit> _availableUnits = new();
        [ObservableProperty] private ObservableCollection<string> _serialNumbers = new();
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsSerialComplete))] private bool _isSerialRequired;
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsSerialComplete))] private decimal _baseQuantity;

        public string SerialSummary => SerialNumbers.Count > 0 ? $"{SerialNumbers.Count} Serial" : "Chưa có Serial";
        public string SerialDetail => SerialNumbers.Count > 0 ? string.Join(", ", SerialNumbers) : "";
        public bool IsSerialComplete => !IsSerialRequired || (BaseQuantity > 0 && BaseQuantity % 1 == 0 && SerialNumbers.Count == (int)BaseQuantity);

        public StockTransferLineEditor(ProductUnitService productUnitService)
        {
            _productUnitService = productUnitService;
            SerialNumbers.CollectionChanged += (s, e) => NotifySerialChanges();
        }

        public void NotifySerialChanges()
        {
            OnPropertyChanged(nameof(SerialSummary));
            OnPropertyChanged(nameof(SerialDetail));
            OnPropertyChanged(nameof(IsSerialComplete));
        }

        public void ReplaceSerials(IEnumerable<string> serials)
        {
            SerialNumbers.Clear();
            foreach (var sn in serials)
            {
                SerialNumbers.Add(sn);
            }
            NotifySerialChanges();
        }

        partial void OnQuantityChanged(decimal value) => UpdateBaseQuantity();
        partial void OnSelectedUnitChanged(Unit? value) => UpdateBaseQuantity();

        // quy đổi về base quantity để hai kho giảm/tăng đúng cùng một lượng
        private void UpdateBaseQuantity()
        {
            if (SelectedProduct != null && SelectedUnit != null)
            {
                BaseQuantity = _productUnitService.ConvertToBaseUnit(SelectedProduct.Id, SelectedUnit.Id, Quantity);
            }
            else
            {
                BaseQuantity = Quantity;
            }
        }

        partial void OnSelectedProductChanged(Product? value)
        {
            if (value != null)
            {
                IsSerialRequired = value.IsSerialTracked;
                LoadUnits(value.Id);
                UpdateBaseQuantity();
            }
            else
            {
                AvailableUnits.Clear();
                IsSerialRequired = false;
                BaseQuantity = 0;
            }
        }

        private void LoadUnits(int productId)
        {
            var productUnits = _productUnitService.GetByProductId(productId, includeDefault: true);
            AvailableUnits.Clear();
            foreach (var pu in productUnits)
            {
                AvailableUnits.Add(pu.Unit);
            }

            if (SelectedProduct != null)
            {
                SelectedUnit = AvailableUnits.FirstOrDefault(u => u.Id == SelectedProduct.DefaultUnitId) 
                               ?? AvailableUnits.FirstOrDefault();
            }
        }
    }

    public partial class StockTransferViewModel : ObservableObject, IRefreshable
    {
        private readonly ProductService _productService;
        private readonly StockTransferService _stockTransferService;
        private readonly ProductUnitService _productUnitService;
        private readonly UserWarehouseScopeService _userWarehouseScopeService;
        private readonly AppUser _currentUser;
        private readonly Func<AppDbContext> _contextFactory;

        [ObservableProperty] private ObservableCollection<Product> _availableProducts = new();
        [ObservableProperty] private ObservableCollection<Warehouse> _availableWarehouses = new();
        [ObservableProperty] private ObservableCollection<Warehouse> _availableDestinationWarehouses = new();
        [ObservableProperty] private ObservableCollection<AppUser> _availableTransporters = new();
        [ObservableProperty] private ObservableCollection<StockTransferLineEditor> _lines = new();

        [ObservableProperty] private int _stockTransferId;
        private byte[] _editingRowVersion = [];
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanEdit))]
        [NotifyPropertyChangedFor(nameof(CanSubmit))]
        [NotifyPropertyChangedFor(nameof(CanApprove))]
        [NotifyPropertyChangedFor(nameof(CanReject))]
        [NotifyPropertyChangedFor(nameof(CanCancel))]
        [NotifyPropertyChangedFor(nameof(CanConfirmHandover))]
        [NotifyPropertyChangedFor(nameof(CanWithdrawHandover))]
        [NotifyPropertyChangedFor(nameof(CanAcceptCarrier))]
        [NotifyPropertyChangedFor(nameof(CanReceive))]
        [NotifyPropertyChangedFor(nameof(CanRecordIncident))]
        [NotifyPropertyChangedFor(nameof(CanRequestReturn))]
        [NotifyPropertyChangedFor(nameof(CanReceiveReturn))]
        private string _status = DocumentStatus.Draft;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanEdit))]
        private bool _isPosted;
        [ObservableProperty] private string _documentCode = string.Empty;
        [ObservableProperty] private Warehouse? _selectedFromWarehouse;
        [ObservableProperty] private Warehouse? _selectedToWarehouse;
        [ObservableProperty] private AppUser? _selectedTransporter;
        [ObservableProperty] private string _transporterPhone = string.Empty;
        [ObservableProperty] private DateTime? _expectedArrivalAt = DateTime.Today.AddDays(1);
        [ObservableProperty] private int _expectedArrivalHour = 17;
        [ObservableProperty] private int _expectedArrivalMinute = 0;
        public ObservableCollection<int> AvailableHours { get; } = new(Enumerable.Range(0, 24));
        public ObservableCollection<int> AvailableMinutes { get; } = new(Enumerable.Range(0, 60));
        [ObservableProperty] private string _rejectionReason = string.Empty;
        [ObservableProperty] private string _cancellationReason = string.Empty;
        [ObservableProperty] private string _returnReason = string.Empty;
        [ObservableProperty] private DateTime _transferDate = DateTime.Now;
        [ObservableProperty] private string _notes = string.Empty;

        // List view properties
        [ObservableProperty] private ObservableCollection<StockTransfer> _stockTransferList = new();
        [ObservableProperty] private bool _isListViewVisible = true;
        [ObservableProperty] private bool _isDetailViewVisible = false;
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedStatus = "Tất cả";
        [ObservableProperty] private ObservableCollection<string> _availableStatuses = new() 
        { 
            "Tất cả", 
            "Phiếu nháp", 
            "Chờ duyệt", 
            "Đã duyệt", 
            "Chờ tài xế",
            "Đang vận chuyển", 
            "Đã nhận một phần", 
            "Hoàn thành", 
            "Đang hoàn", 
            "Đã hoàn", 
            "Đã hủy",
            "Quá hạn vận chuyển"
        };

        // Footer stats
        [ObservableProperty] private int _totalCount;
        [ObservableProperty] private int _draftCount;
        [ObservableProperty] private int _postedCount;
        [ObservableProperty] private bool _isWriting;
        [ObservableProperty] private string _writeStatus = string.Empty;

        // History, Incidents & Outcomes Tabs
        [ObservableProperty] private ObservableCollection<StockTransferReceipt> _receipts = new();
        [ObservableProperty] private ObservableCollection<StockTransferIncident> _incidents = new();
        [ObservableProperty] private ObservableCollection<StockTransferLineOutcomeDto> _lineOutcomes = new();
        [ObservableProperty] private ObservableCollection<AuditLog> _auditLogs = new();
        [ObservableProperty] private ObservableCollection<TransferTimelineStepDto> _timelineSteps = new();
        [ObservableProperty] private int _selectedDetailTabIndex;

        private HashSet<int> _userAssignedWarehouseIds = new();

        public bool IsAdminOrManager => AuthorizationService.CanPerform(_currentUser, PermissionAction.ApproveStockTransfer);
        public bool CanUserEdit => AuthorizationService.CanPerform(_currentUser, PermissionAction.CreateStockTransfer);
        public bool CanEdit => !IsPosted && CanUserEdit && (IsAdminOrManager || HasSourceWarehousePhysicalAccess) && StockDocumentUiLifecycle.IsDraft(Status);

        public bool HasSourceWarehousePhysicalAccess => SelectedFromWarehouse != null && _userAssignedWarehouseIds.Contains(SelectedFromWarehouse.Id);
        public bool HasDestinationWarehousePhysicalAccess => SelectedToWarehouse != null && _userAssignedWarehouseIds.Contains(SelectedToWarehouse.Id);
        public bool HasEitherWarehousePhysicalOrManagerAccess => IsAdminOrManager || HasSourceWarehousePhysicalAccess || HasDestinationWarehousePhysicalAccess;

        public bool CanSubmit => CanUserEdit && (IsAdminOrManager || HasSourceWarehousePhysicalAccess) && (Status == StockTransferStatus.Draft.ToString() || Status == DocumentStatus.Draft);
        public bool CanApprove => IsAdminOrManager && (Status == StockTransferStatus.PendingApproval.ToString() || Status == DocumentStatus.PendingApproval);
        public bool CanReject => IsAdminOrManager && (Status == StockTransferStatus.PendingApproval.ToString() || Status == DocumentStatus.PendingApproval);
        public bool CanCancel => IsAdminOrManager && (Status == StockTransferStatus.Approved.ToString() || Status == DocumentStatus.Approved);
        public bool CanConfirmHandover => AuthorizationService.CanPerform(_currentUser, PermissionAction.DispatchStockTransfer) && HasSourceWarehousePhysicalAccess && (Status == StockTransferStatus.Approved.ToString() || Status == DocumentStatus.Approved);
        public bool CanWithdrawHandover => AuthorizationService.CanPerform(_currentUser, PermissionAction.DispatchStockTransfer) && (IsAdminOrManager || HasSourceWarehousePhysicalAccess) && Status == StockTransferStatus.AwaitingCarrier.ToString();
        public bool CanAcceptCarrier => HasSourceWarehousePhysicalAccess && Status == StockTransferStatus.AwaitingCarrier.ToString();
        public bool CanReceive => AuthorizationService.CanPerform(_currentUser, PermissionAction.ReceiveStockTransfer) && HasDestinationWarehousePhysicalAccess && (Status == StockTransferStatus.InTransit.ToString() || Status == StockTransferStatus.PartiallyReceived.ToString());
        public bool CanRecordIncident => AuthorizationService.CanPerform(_currentUser, PermissionAction.ManageTransferIncident) && HasEitherWarehousePhysicalOrManagerAccess && (Status == StockTransferStatus.InTransit.ToString() || Status == StockTransferStatus.PartiallyReceived.ToString());
        public bool CanRequestReturn => AuthorizationService.CanPerform(_currentUser, PermissionAction.ReceiveStockTransfer) && HasDestinationWarehousePhysicalAccess && Status == StockTransferStatus.InTransit.ToString();
        public bool CanReceiveReturn => AuthorizationService.CanPerform(_currentUser, PermissionAction.DispatchStockTransfer) && HasSourceWarehousePhysicalAccess && Status == StockTransferStatus.Returning.ToString();

        private void NotifyActionPermissions()
        {
            OnPropertyChanged(nameof(CanEdit));
            OnPropertyChanged(nameof(CanSubmit));
            OnPropertyChanged(nameof(CanApprove));
            OnPropertyChanged(nameof(CanReject));
            OnPropertyChanged(nameof(CanCancel));
            OnPropertyChanged(nameof(CanConfirmHandover));
            OnPropertyChanged(nameof(CanWithdrawHandover));
            OnPropertyChanged(nameof(CanAcceptCarrier));
            OnPropertyChanged(nameof(CanReceive));
            OnPropertyChanged(nameof(CanRecordIncident));
            OnPropertyChanged(nameof(CanRequestReturn));
            OnPropertyChanged(nameof(CanReceiveReturn));
        }

        private Task<bool> ExecuteWriteAsync(
            Func<CancellationToken, Task> write,
            CancellationToken cancellationToken) =>
            DatabaseWriteUi.ExecuteAsync(
                write,
                () => IsWriting,
                value => IsWriting = value,
                value => WriteStatus = value,
                LoadData,
                message => MessageBox.Show(Loc.Message(message), Loc.T("Lỗi")),
                cancellationToken);

        public StockTransferViewModel(AppUser currentUser, Func<AppDbContext>? contextFactory = null)
        {
            ArgumentNullException.ThrowIfNull(currentUser);
            _currentUser = currentUser;
            var factory = contextFactory ?? (() => new QuanLyHangHoa.Data.AppDbContext());
            _contextFactory = factory;
            _userWarehouseScopeService = new UserWarehouseScopeService(factory);
            _productService = new ProductService(factory);
            _stockTransferService = new StockTransferService(factory);
            _productUnitService = new ProductUnitService(factory);
            var refDataService = new ReferenceDataService(factory);

            AvailableProducts = new ObservableCollection<Product>(_productService.GetAllProducts());
            
            var physicalWarehouses = refDataService.GetAllWarehouses()
                .Where(w => w.Kind == WarehouseKind.Physical.ToString() && w.IsActive)
                .ToList();

            var isManagerOrAdmin = AuthorizationService.CanPerform(_currentUser, PermissionAction.ApproveStockTransfer);

            var accessibleWarehouses = _userWarehouseScopeService.GetAccessiblePhysicalWarehouses(_currentUser.Id);
            _userAssignedWarehouseIds = accessibleWarehouses.Select(w => w.Id).ToHashSet();

            var sourceWarehouses = isManagerOrAdmin
                ? physicalWarehouses
                : accessibleWarehouses;

            AvailableWarehouses = new ObservableCollection<Warehouse>(sourceWarehouses);
            AvailableDestinationWarehouses = new ObservableCollection<Warehouse>(physicalWarehouses);

            using (var db = _contextFactory())
            {
                var users = db.AppUsers.AsNoTracking().Where(u => u.IsActive).OrderBy(u => u.FullName).ToList();
                AvailableTransporters = new ObservableCollection<AppUser>(users);
            }

            SelectedFromWarehouse = AvailableWarehouses.FirstOrDefault(w => w.IsDefault) ?? AvailableWarehouses.FirstOrDefault();
            SelectedToWarehouse = AvailableDestinationWarehouses.FirstOrDefault(w => w.Id != SelectedFromWarehouse?.Id) ?? AvailableDestinationWarehouses.FirstOrDefault();
            
            DocumentCode = $"ST-{DateTime.Now:yyyyMMddHHmmss}";

            LoadData();
        }

        [RelayCommand]
        private void LoadData()
        {
            var all = _stockTransferService.GetAll(_currentUser.Id);
            
            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                all = all.Where(s => s.DocumentCode.Contains(SearchText, StringComparison.OrdinalIgnoreCase) || 
                                    (s.Notes?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
            }

            if (SelectedStatus == "Quá hạn vận chuyển")
            {
                all = all.Where(s => (s.Status == StockTransferStatus.InTransit.ToString() || s.Status == StockTransferStatus.PartiallyReceived.ToString()) && s.ExpectedArrivalAt != null && s.ExpectedArrivalAt < DateTime.Now).ToList();
            }
            else if (SelectedStatus != "Tất cả")
            {
                var statusValue = SelectedStatus switch
                {
                    "Phiếu nháp" => StockTransferStatus.Draft.ToString(),
                    "Chờ duyệt" => StockTransferStatus.PendingApproval.ToString(),
                    "Đã duyệt" => StockTransferStatus.Approved.ToString(),
                    "Chờ tài xế" => StockTransferStatus.AwaitingCarrier.ToString(),
                    "Đang vận chuyển" => StockTransferStatus.InTransit.ToString(),
                    "Đã nhận một phần" => StockTransferStatus.PartiallyReceived.ToString(),
                    "Hoàn thành" => StockTransferStatus.Completed.ToString(),
                    "Đang hoàn" => StockTransferStatus.Returning.ToString(),
                    "Đã hoàn" => StockTransferStatus.Returned.ToString(),
                    "Đã hủy" => StockTransferStatus.Cancelled.ToString(),
                    _ => SelectedStatus
                };
                all = all.Where(s => s.Status == statusValue).ToList();
            }

            StockTransferList = new ObservableCollection<StockTransfer>(all);
            TotalCount = all.Count;
            DraftCount = all.Count(s => s.Status == StockTransferStatus.Draft.ToString() || s.Status == "Draft");
            PostedCount = all.Count(s => s.Status == StockTransferStatus.Completed.ToString() || s.Status == "Completed");
        }

        [RelayCommand]
        private void ResetFilter()
        {
            SearchText = string.Empty;
            SelectedStatus = "Tất cả";
            LoadData();
        }

        [RelayCommand]
        private void CreateNew()
        {
            ResetForm();
            IsListViewVisible = false;
            IsDetailViewVisible = true;
        }

        [RelayCommand]
        private async Task ViewDetail(StockTransfer st)
        {
            if (st == null) return;
            var full = _stockTransferService.GetById(st.Id, _currentUser.Id) ?? st;
            await LoadFromModelAsync(full);
            IsListViewVisible = false;
            IsDetailViewVisible = true;
        }

        [RelayCommand]
        private async Task EditDetail(StockTransfer st)
        {
            if (st == null) return;
            if (!CanUserEdit)
            {
                MessageBox.Show(Loc.T("Bạn không có quyền chỉnh sửa phiếu này."), Loc.T("Thông báo"));
                return;
            }
            if (!StockDocumentUiLifecycle.IsDraft(st.Status))
            {
                MessageBox.Show(Loc.T("Chỉ có thể sửa phiếu nháp."), Loc.T("Thông báo"));
                return;
            }
            var full = _stockTransferService.GetById(st.Id, _currentUser.Id) ?? st;
            await LoadFromModelAsync(full);
            IsListViewVisible = false;
            IsDetailViewVisible = true;
        }

        [RelayCommand(CanExecute = nameof(CanDeleteDocument))]
        private async Task DeleteDocument(StockTransfer document, CancellationToken cancellationToken)
        {
            if (document == null) return;
            if (!CanUserEdit || (!IsAdminOrManager && !_userAssignedWarehouseIds.Contains(document.FromWarehouseId)))
            {
                MessageBox.Show(Loc.T("Bạn không có quyền xóa phiếu này."), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!StockDocumentUiLifecycle.IsDraft(document.Status))
            {
                MessageBox.Show(Loc.T("Chỉ có thể xóa phiếu chuyển kho ở trạng thái nháp."), Loc.T("Thông báo"));
                return;
            }
            var confirm = MessageBox.Show(Loc.Format("Xóa vĩnh viễn phiếu chuyển kho nháp {0}?", document.DocumentCode), Loc.T("Xác nhận xóa"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;
            var operationId = Guid.NewGuid();
            if (!await ExecuteWriteAsync(
                async _ => await _stockTransferService.DeleteAsync(document.Id, document.RowVersion, _currentUser.Id, operationId, cancellationToken),
                cancellationToken)) return;
            LoadData();
            MessageBox.Show(Loc.T("Đã xóa phiếu chuyển kho nháp."), Loc.T("Thông báo"));
        }
        private bool CanDeleteDocument(StockTransfer? document) =>
            document != null && CanUserEdit && (IsAdminOrManager || _userAssignedWarehouseIds.Contains(document.FromWarehouseId)) && StockDocumentUiLifecycle.IsDraft(document.Status);

        [RelayCommand]
        private void BackToList()
        {
            IsListViewVisible = true;
            IsDetailViewVisible = false;
            LoadData();
        }

        // dựng editor từ snapshot transfer; trạng thái posted khóa mọi thay đổi form
        private async Task LoadFromModelAsync(StockTransfer st)
        {
            StockTransferId = st.Id;
            _editingRowVersion = st.RowVersion?.ToArray() ?? Array.Empty<byte>();
            DocumentCode = st.DocumentCode;
            SelectedFromWarehouse = AvailableWarehouses.FirstOrDefault(w => w.Id == st.FromWarehouseId);
            SelectedToWarehouse = AvailableDestinationWarehouses.FirstOrDefault(w => w.Id == st.ToWarehouseId);
            SelectedTransporter = AvailableTransporters.FirstOrDefault(u => u.Id == st.TransporterUserId);
            TransporterPhone = st.TransporterPhone ?? string.Empty;
            if (st.ExpectedArrivalAt.HasValue)
            {
                ExpectedArrivalAt = st.ExpectedArrivalAt.Value.Date;
                ExpectedArrivalHour = st.ExpectedArrivalAt.Value.Hour;
                ExpectedArrivalMinute = st.ExpectedArrivalAt.Value.Minute;
            }
            else
            {
                ExpectedArrivalAt = null;
                ExpectedArrivalHour = 17;
                ExpectedArrivalMinute = 0;
            }
            RejectionReason = st.RejectionReason ?? string.Empty;
            CancellationReason = st.CancellationReason ?? string.Empty;
            ReturnReason = st.ReturnReason ?? string.Empty;
            TransferDate = st.TransferDate;
            Notes = st.Notes ?? string.Empty;
            Status = st.Status;
            IsPosted = StockDocumentUiLifecycle.IsPosted(st.Status);
            
            Lines.Clear();
            foreach (var line in st.Lines)
            {
                var editor = new StockTransferLineEditor(_productUnitService)
                {
                    Id = line.Id,
                    SelectedProduct = line.Product,
                    SelectedUnit = line.Unit,
                    Quantity = line.Quantity,
                    BaseQuantity = line.BaseQuantity
                };

                if (line.SerialSelections != null && line.SerialSelections.Count > 0)
                {
                    foreach (var sel in line.SerialSelections)
                    {
                        if (sel.ProductSerial != null)
                        {
                            editor.SerialNumbers.Add(sel.ProductSerial.SerialNumber);
                        }
                    }
                }
                else if (line.ProductSerials != null)
                {
                    foreach (var serial in line.ProductSerials)
                    {
                        editor.SerialNumbers.Add(serial.SerialNumber);
                    }
                }

                Lines.Add(editor);
            }

            Receipts = new ObservableCollection<StockTransferReceipt>(st.Receipts ?? Enumerable.Empty<StockTransferReceipt>());
            Incidents = new ObservableCollection<StockTransferIncident>(st.Incidents ?? Enumerable.Empty<StockTransferIncident>());

            var logs = await _stockTransferService.GetAuditLogsAsync(st.Id, _currentUser.Id);
            AuditLogs = new ObservableCollection<AuditLog>(logs);

            var steps = new List<TransferTimelineStepDto>();
            steps.Add(new TransferTimelineStepDto(
                "Created",
                "Tạo phiếu",
                "FileDocumentEditOutline",
                st.CreatedAt,
                st.Creator != null ? (st.Creator.FullName ?? st.Creator.Username) : null,
                "Completed"));

            if (st.RejectedAt != null && st.ApprovedAt == null)
            {
                string rejecterName = st.Rejecter != null ? (st.Rejecter.FullName ?? st.Rejecter.Username) : "Quản lý";
                string? reason = !string.IsNullOrWhiteSpace(st.RejectionReason) ? $"Lý do: {st.RejectionReason}" : null;

                steps.Add(new TransferTimelineStepDto(
                    "Rejected",
                    "Từ chối điều chuyển",
                    "CloseCircleOutline",
                    st.RejectedAt,
                    rejecterName,
                    "Rejected",
                    reason));
            }
            else
            {
                string approveState = st.ApprovedAt != null
                    ? "Completed"
                    : (st.Status == StockTransferStatus.PendingApproval.ToString() ? "Active" : "Pending");
                steps.Add(new TransferTimelineStepDto(
                    "Approved",
                    "Duyệt điều chuyển",
                    "CheckDecagramOutline",
                    st.ApprovedAt,
                    st.Approver != null ? (st.Approver.FullName ?? st.Approver.Username) : null,
                    approveState));
            }

            string handoverState = st.SourceHandedOverAt != null
                ? "Completed"
                : (st.Status == StockTransferStatus.Approved.ToString() ? "Active" : "Pending");
            steps.Add(new TransferTimelineStepDto(
                "Handover",
                "Bàn giao xuất kho",
                "HandshakeOutline",
                st.SourceHandedOverAt,
                null,
                handoverState));

            string carrierState = st.CarrierAcceptedAt != null
                ? "Completed"
                : (st.Status == StockTransferStatus.AwaitingCarrier.ToString() ? "Active" : "Pending");
            steps.Add(new TransferTimelineStepDto(
                "Departure",
                "Xuất kho (Tài xế tiếp nhận)",
                "TruckDeliveryOutline",
                st.CarrierAcceptedAt,
                !string.IsNullOrEmpty(st.TransporterPhone) ? $"SĐT: {st.TransporterPhone}" : null,
                carrierState));

            if (st.Status == StockTransferStatus.Returned.ToString() || st.ReturnedAt != null)
            {
                steps.Add(new TransferTimelineStepDto(
                    "Returned",
                    "Đã hoàn trả về kho xuất",
                    "KeyboardReturn",
                    st.ReturnedAt,
                    null,
                    "Completed"));
            }
            else if (st.Status == StockTransferStatus.Cancelled.ToString() || st.CancelledAt != null)
            {
                steps.Add(new TransferTimelineStepDto(
                    "Cancelled",
                    "Đã hủy phiếu",
                    "Cancel",
                    st.CancelledAt,
                    null,
                    "Cancelled"));
            }
            else
            {
                string completeState = st.CompletedAt != null
                    ? "Completed"
                    : (st.Status == StockTransferStatus.PartiallyReceived.ToString() || st.Status == StockTransferStatus.InTransit.ToString() ? "Active" : "Pending");
                steps.Add(new TransferTimelineStepDto(
                    "Received",
                    "Nhập kho đích (Hoàn tất)",
                    "Warehouse",
                    st.CompletedAt,
                    null,
                    completeState));
            }
            TimelineSteps = new ObservableCollection<TransferTimelineStepDto>(steps);

            var outcomes = new List<StockTransferLineOutcomeDto>();
            foreach (var line in st.Lines)
            {
                var received = st.Receipts?
                    .SelectMany(r => r.Lines)
                    .Where(rl => rl.StockTransferLineId == line.Id)
                    .Sum(rl => rl.BaseQuantity) ?? 0m;

                var damaged = st.Incidents?
                    .Where(i => i.Status == TransferIncidentStatus.Approved.ToString() && i.Type == TransferIncidentType.Damaged.ToString())
                    .SelectMany(i => i.Lines)
                    .Where(il => il.StockTransferLineId == line.Id)
                    .Sum(il => il.BaseQuantity) ?? 0m;

                var lost = st.Incidents?
                    .Where(i => i.Status == TransferIncidentStatus.Approved.ToString() && i.Type == TransferIncidentType.Lost.ToString())
                    .SelectMany(i => i.Lines)
                    .Where(il => il.StockTransferLineId == line.Id)
                    .Sum(il => il.BaseQuantity) ?? 0m;

                var returned = (st.Status == StockTransferStatus.Returned.ToString())
                    ? Math.Max(0m, line.BaseQuantity - received - damaged - lost)
                    : 0m;

                var remainingInTransit = Math.Max(0m, line.BaseQuantity - received - damaged - lost - returned);

                var serialsSummary = new List<string>();
                if (line.SerialSelections != null)
                {
                    foreach (var s in line.SerialSelections)
                    {
                        if (s.ProductSerial != null)
                        {
                            serialsSummary.Add($"{s.ProductSerial.SerialNumber} ({s.ProductSerial.CurrentStatus})");
                        }
                    }
                }

                outcomes.Add(new StockTransferLineOutcomeDto(
                    line.Id,
                    line.Product?.DisplayName ?? $"SP #{line.ProductId}",
                    line.Unit?.DisplayName ?? "Cái",
                    line.BaseQuantity,
                    received,
                    damaged,
                    lost,
                    returned,
                    remainingInTransit,
                    serialsSummary));
            }
            LineOutcomes = new ObservableCollection<StockTransferLineOutcomeDto>(outcomes);

            NotifyActionPermissions();
        }

        [RelayCommand]
        private void ViewIncidentEvidence(StockTransferIncident? incident)
        {
            if (incident == null || incident.Attachments == null || incident.Attachments.Count == 0)
            {
                MessageBox.Show(Loc.T("Biên bản sự cố này không có hình ảnh đính kèm."), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var window = new IncidentEvidenceViewerWindow(
                incident.Attachments.ToList(),
                id => _stockTransferService.GetIncidentAttachmentContentAsync(id, _currentUser.Id));
            window.ShowDialog();
        }

        [RelayCommand]
        private async Task ApproveIncident(StockTransferIncident? incident, CancellationToken cancellationToken)
        {
            if (incident == null) return;
            if (!IsAdminOrManager)
            {
                MessageBox.Show(Loc.T("Bạn không có quyền duyệt sự cố."), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var confirm = MessageBox.Show(Loc.Format("Duyệt biên bản sự cố #{0} ({1})?", incident.Id, incident.Type), Loc.T("Xác nhận duyệt sự cố"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            var operationId = Guid.NewGuid();
            if (!await ExecuteWriteAsync(
                async ct => await _stockTransferService.ApproveIncidentAsync(incident.Id, _currentUser.Id, operationId, incident.RowVersion, _editingRowVersion, ct),
                cancellationToken)) return;

            var full = _stockTransferService.GetById(StockTransferId, _currentUser.Id);
            if (full != null) await LoadFromModelAsync(full);
            MessageBox.Show(Loc.T("Đã duyệt biên bản sự cố thành công."), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Information);
        }

        [RelayCommand]
        private async Task RejectIncident(StockTransferIncident? incident, CancellationToken cancellationToken)
        {
            if (incident == null) return;
            if (!IsAdminOrManager)
            {
                MessageBox.Show(Loc.T("Bạn không có quyền từ chối sự cố."), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var reason = Microsoft.VisualBasic.Interaction.InputBox(Loc.T("Nhập lý do từ chối biên bản sự cố:"), Loc.T("Từ chối sự cố"), "Thông tin không chính xác");
            if (string.IsNullOrWhiteSpace(reason)) return;

            var operationId = Guid.NewGuid();
            if (!await ExecuteWriteAsync(
                async ct => await _stockTransferService.RejectIncidentAsync(incident.Id, _currentUser.Id, reason, operationId, incident.RowVersion, ct),
                cancellationToken)) return;

            var full = _stockTransferService.GetById(StockTransferId, _currentUser.Id);
            if (full != null) await LoadFromModelAsync(full);
            MessageBox.Show(Loc.T("Đã từ chối biên bản sự cố."), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Information);
        }

        [RelayCommand]
        private void AddLine()
        {
            if (!CanEdit) return;
            Lines.Add(new StockTransferLineEditor(_productUnitService));
        }

        [RelayCommand]
        private void RemoveLine(StockTransferLineEditor line)
        {
            if (!CanEdit) return;
            if (line != null)
            {
                Lines.Remove(line);
            }
        }

        [RelayCommand]
        // chỉ chọn serial InStock ở kho nguồn và đúng sản phẩm; serial sẽ đổi kho khi post
        private void OpenSerialInput(StockTransferLineEditor line)
        {
            if (line == null || line.SelectedProduct == null) return;
            
            var existing = string.Join("\n", line.SerialNumbers);
            var isReadOnly = !CanEdit;

            List<ProductSerial>? available = null;
            if (line.SelectedProduct != null && SelectedFromWarehouse != null)
            {
                using (var db = _contextFactory())
                {
                    var query = db.ProductSerials
                        .Where(s => s.ProductId == line.SelectedProduct.Id && s.CurrentWarehouseId == SelectedFromWarehouse.Id && s.CurrentStatus == "InStock");
                    
                    if (!CanEdit)
                    {
                        var lineSerialsQuery = db.ProductSerials
                            .Where(s => s.ProductId == line.SelectedProduct.Id && s.StockTransferLineId == line.Id);
                        
                        var inStockList = query.ToList();
                        var lineList = lineSerialsQuery.ToList();
                        
                        var existIds = new HashSet<int>(inStockList.Select(a => a.Id));
                        foreach (var ls in lineList)
                        {
                            if (!existIds.Contains(ls.Id))
                            {
                                inStockList.Add(ls);
                            }
                        }
                        available = inStockList;
                    }
                    else
                    {
                        available = query.ToList();
                    }
                }
            }

            var dialog = new Views.SerialInputWindow(existing, available, isReadOnly, requireNonEmptySerials: true);
            dialog.Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive) ?? Application.Current.MainWindow;
            
            if (CanEdit)
            {
                if (dialog.ShowDialog() == true)
                {
                    var serials = StockInService.ParseSerialRange(dialog.SerialInput);
                    line.ReplaceSerials(serials);
                }
            }
            else
            {
                dialog.ShowDialog();
            }
        }

        [RelayCommand]
        // draft chưa di chuyển tồn hoặc serial giữa kho
        private async Task SaveDraft(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!ValidateForm()) return;

            try
            {
                var st = CreateModel();
                var stLines = CreateLines();

                if (!await ExecuteWriteAsync(
                    async _ => await _stockTransferService.SaveDraftAsync(st, stLines, _currentUser.Id, operationId, cancellationToken),
                    cancellationToken)) return;
                StockTransferId = st.Id;
                _editingRowVersion = st.RowVersion.ToArray();
                Status = st.Status;
                
                MessageBox.Show(Loc.T("Đã lưu phiếu nháp thành công."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task SubmitForApproval(CancellationToken cancellationToken)
        {
            if (!CanSubmit) return;

            if (StockDocumentUiLifecycle.IsDraft(Status))
            {
                if (!ValidateForm()) return;

                foreach (var line in Lines)
                {
                    if (!line.IsSerialComplete)
                    {
                        if (line.IsSerialRequired && line.BaseQuantity % 1 != 0)
                        {
                            MessageBox.Show(Loc.Format("Sản phẩm {0} có số lượng quy đổi ({1}) không phải số nguyên. Hàng quản lý theo serial yêu cầu số lượng nguyên.", line.SelectedProduct?.DisplayName, line.BaseQuantity), Loc.T("Lỗi"), MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }
                        var result = MessageBox.Show(
                            Loc.Format("Sản phẩm {0} yêu cầu {1} serial, nhưng hiện mới có {2}.\n\nBạn có muốn bổ sung serial ngay bây giờ không?", line.SelectedProduct?.DisplayName, (int)line.BaseQuantity, line.SerialNumbers.Count),
                            Loc.T("Thiếu Serial"), MessageBoxButton.YesNo, MessageBoxImage.Warning);

                        if (result == MessageBoxResult.Yes)
                        {
                            OpenSerialInput(line);
                        }
                        return;
                    }
                }

                try
                {
                    var saveDraftOperationId = Guid.NewGuid();
                    var st = CreateModel();
                    var stLines = CreateLines();
                    if (!await ExecuteWriteAsync(
                        async _ => await _stockTransferService.SaveDraftAsync(st, stLines, _currentUser.Id, saveDraftOperationId, cancellationToken),
                        cancellationToken)) return;
                    StockTransferId = st.Id;
                    _editingRowVersion = st.RowVersion.ToArray();
                }
                catch (Exception)
                {
                    MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
                    return;
                }
            }

            var confirm = MessageBox.Show(Loc.T("Bạn có chắc chắn muốn gửi duyệt phiếu chuyển kho này? Sau khi gửi sẽ không thể chỉnh sửa thông tin hàng hóa."), Loc.T("Xác nhận gửi duyệt"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                var submitOperationId = Guid.NewGuid();
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.SubmitForApprovalAsync(StockTransferId, _editingRowVersion, _currentUser.Id, submitOperationId, cancellationToken);
                    },
                    cancellationToken)) return;
                Status = StockTransferStatus.PendingApproval.ToString();
                MessageBox.Show(Loc.T("Đã gửi phiếu chuyển kho chờ duyệt."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task Approve(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanApprove) return;

            var confirm = MessageBox.Show(Loc.T("Xác nhận phê duyệt phiếu chuyển kho này? Hàng hóa sẽ được đặt trước (Reserved) tại kho xuất."), Loc.T("Xác nhận phê duyệt"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.ApproveAsync(StockTransferId, _editingRowVersion, _currentUser.Id, operationId, cancellationToken);
                    },
                    cancellationToken)) return;
                Status = StockTransferStatus.Approved.ToString();
                MessageBox.Show(Loc.T("Đã duyệt phiếu chuyển kho thành công."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task Reject(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanReject) return;

            var confirm = MessageBox.Show(Loc.T("Từ chối phê duyệt phiếu chuyển kho này? Hàng hóa đã đặt trước (nếu có) sẽ được giải phóng."), Loc.T("Xác nhận từ chối"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            var rawReason = string.IsNullOrWhiteSpace(RejectionReason) ? "Từ chối bởi quản lý" : RejectionReason.Trim();
            var reason = rawReason.Length > 500 ? rawReason.Substring(0, 500) : rawReason;
            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.RejectAsync(StockTransferId, _editingRowVersion, _currentUser.Id, reason, operationId, cancellationToken);
                    },
                    cancellationToken)) return;
                Status = StockTransferStatus.Cancelled.ToString();
                MessageBox.Show(Loc.T("Đã từ chối phiếu chuyển kho."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task CancelDocument(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanCancel) return;

            var confirm = MessageBox.Show(Loc.T("Hủy bỏ phiếu chuyển kho này? Mọi đặt trước tồn kho và serial sẽ được giải phóng hoàn toàn."), Loc.T("Xác nhận hủy phiếu"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            var rawCancelReason = string.IsNullOrWhiteSpace(CancellationReason) ? "Người dùng hủy phiếu" : CancellationReason.Trim();
            var reason = rawCancelReason.Length > 500 ? rawCancelReason.Substring(0, 500) : rawCancelReason;
            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.CancelAsync(StockTransferId, _editingRowVersion, _currentUser.Id, reason, operationId, cancellationToken);
                    },
                    cancellationToken)) return;
                Status = StockTransferStatus.Cancelled.ToString();
                MessageBox.Show(Loc.T("Đã hủy phiếu chuyển kho thành công."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task ConfirmHandover(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanConfirmHandover) return;

            var confirm = MessageBox.Show(Loc.T("Xác nhận bàn giao hàng hóa cho bên vận chuyển? Phiếu sẽ chuyển sang trạng thái 'Chờ tài xế xác nhận'."), Loc.T("Xác nhận bàn giao"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.ConfirmSourceHandoverAsync(StockTransferId, _editingRowVersion, _currentUser.Id, operationId, cancellationToken);
                    },
                    cancellationToken)) return;
                Status = StockTransferStatus.AwaitingCarrier.ToString();
                MessageBox.Show(Loc.T("Đã xác nhận bàn giao hàng hóa. Vui lòng yêu cầu tài xế xác nhận nhận hàng."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task WithdrawHandover(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanWithdrawHandover) return;

            var confirm = MessageBox.Show(Loc.T("Thu hồi bàn giao xuất kho để chuyển lại trạng thái Đã duyệt?"), Loc.T("Xác nhận thu hồi"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.WithdrawSourceHandoverAsync(StockTransferId, _editingRowVersion, _currentUser.Id, Loc.T("Thu hồi bàn giao"), operationId, cancellationToken);
                    },
                    cancellationToken)) return;
                Status = StockTransferStatus.Approved.ToString();
                MessageBox.Show(Loc.T("Đã thu hồi bàn giao thành công."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task AcceptCarrier(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanAcceptCarrier) return;

            var dialog = new Views.CarrierAuthWindow(SelectedTransporter?.Username);
            dialog.Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive) ?? Application.Current.MainWindow;
            if (dialog.ShowDialog() != true) return;

            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.AcceptCarrierAsync(StockTransferId, _editingRowVersion, _currentUser.Id, dialog.Username, dialog.Password, operationId, cancellationToken);
                    },
                    cancellationToken)) return;
                Status = StockTransferStatus.InTransit.ToString();
                MessageBox.Show(Loc.T("Tài xế đã xác nhận nhận hàng. Hàng hóa chính thức chuyển sang trạng thái Đang vận chuyển."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task Receive(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanReceive) return;

            var summary = await _stockTransferService.GetExecutionSummaryAsync(StockTransferId, _currentUser.Id, cancellationToken);
            if (summary == null) return;

            var dialog = new Views.ReceiveTransferWindow(summary);
            dialog.Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive) ?? Application.Current.MainWindow;
            if (dialog.ShowDialog() != true) return;

            var request = new ReceiveTransferRequest(
                dialog.ReceivedLines.Select(l => new ReceiveTransferLineItem(
                    l.StockTransferLineId,
                    l.ReceivedQuantity,
                    l.SelectedSerialIds.ToArray())).ToArray());

            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.ReceiveAsync(StockTransferId, _editingRowVersion, _currentUser.Id, operationId, request, cancellationToken);
                    },
                    cancellationToken)) return;
                MessageBox.Show(Loc.T("Đã nhận hàng chuyển kho thành công vào kho đích."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task RecordIncident(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanRecordIncident) return;

            var current = _stockTransferService.GetById(StockTransferId, _currentUser.Id);
            if (current == null) return;

            var summary = await _stockTransferService.GetExecutionSummaryAsync(StockTransferId, _currentUser.Id, cancellationToken);
            if (summary == null) return;

            var dialog = new Views.RecordIncidentWindow(summary);
            dialog.Owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive) ?? Application.Current.MainWindow;
            if (dialog.ShowDialog() != true) return;

            var request = new RecordIncidentRequest(
                dialog.SelectedType,
                current.TransporterUserId ?? _currentUser.Id,
                DateTime.UtcNow,
                dialog.Description,
                dialog.IncidentLines.Select(l => new RecordIncidentLineItem(
                    l.StockTransferLineId,
                    l.IncidentQuantity,
                    l.SelectedSerialIds.ToArray())).ToArray(),
                dialog.Attachments.Select(a => new RecordIncidentAttachmentItem(
                    a.FileName,
                    a.MediaType,
                    a.Content)).ToArray());

            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        await _stockTransferService.RecordIncidentAsync(StockTransferId, _currentUser.Id, request, operationId, _editingRowVersion, cancellationToken);
                    },
                    cancellationToken)) return;
                MessageBox.Show(Loc.T("Đã gửi báo cáo sự cố chuyển kho thành công. Sự cố đang chờ quản lý xem xét phê duyệt."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task RequestReturn(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanRequestReturn) return;

            var confirm = MessageBox.Show(Loc.T("Yêu cầu hoàn trả toàn bộ lô hàng về lại kho xuất?"), Loc.T("Xác nhận hoàn hàng"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            var rawReturnReason = string.IsNullOrWhiteSpace(ReturnReason) ? "Yêu cầu hoàn trả hàng" : ReturnReason.Trim();
            var reason = rawReturnReason.Length > 500 ? rawReturnReason.Substring(0, 500) : rawReturnReason;
            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.InitiateReturnAsync(StockTransferId, _editingRowVersion, _currentUser.Id, reason, operationId, cancellationToken);
                    },
                    cancellationToken)) return;
                Status = StockTransferStatus.Returning.ToString();
                MessageBox.Show(Loc.T("Đã gửi yêu cầu hoàn hàng. Lô hàng chuyển sang trạng thái Đang hoàn."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }

        [RelayCommand]
        private async Task ReceiveReturn(CancellationToken cancellationToken)
        {
            var operationId = Guid.NewGuid();
            if (!CanReceiveReturn) return;

            var confirm = MessageBox.Show(Loc.T("Xác nhận đã nhận lại hàng hoàn về kho xuất?"), Loc.T("Xác nhận nhận hàng hoàn"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                if (!await ExecuteWriteAsync(
                    async _ =>
                    {
                        _editingRowVersion = await _stockTransferService.ReceiveReturnAsync(StockTransferId, _editingRowVersion, _currentUser.Id, operationId, cancellationToken);
                    },
                    cancellationToken)) return;
                Status = StockTransferStatus.Returned.ToString();
                MessageBox.Show(Loc.T("Đã nhận hàng hoàn thành công vào kho xuất."), Loc.T("Thông báo"));
                BackToList();
            }
            catch (Exception)
            {
                MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
            }
        }



        [RelayCommand]
        private void ExportExcel()
        {
            if (StockTransferList == null || !StockTransferList.Any())
            {
                MessageBox.Show(Loc.T("Không có dữ liệu để xuất."), Loc.T("Thông báo"));
                return;
            }

            var saveFileDialog = new SaveFileDialog
            {
                Filter = "Excel Files (*.xlsx)|*.xlsx",
                FileName = $"ChuyenKho_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
            };

            if (saveFileDialog.ShowDialog() == true)
            {
                try
                {
                    using (var workbook = new XLWorkbook())
                    {
                        var worksheet = workbook.Worksheets.Add("PhieuChuyenKho");

                        // Headers
                        worksheet.Cell(1, 1).Value = "MÃ PHIẾU";
                        worksheet.Cell(1, 2).Value = "KHO ĐI";
                        worksheet.Cell(1, 3).Value = "KHO ĐẾN";
                        worksheet.Cell(1, 4).Value = "NGÀY CHUYỂN";
                        worksheet.Cell(1, 5).Value = "TRẠNG THÁI";
                        worksheet.Cell(1, 6).Value = "GHI CHÚ";

                        // Data
                        int row = 2;
                        foreach (var item in StockTransferList)
                        {
                            worksheet.Cell(row, 1).Value = item.DocumentCode;
                            worksheet.Cell(row, 2).Value = item.FromWarehouse?.DisplayName;
                            worksheet.Cell(row, 3).Value = item.ToWarehouse?.DisplayName;
                            worksheet.Cell(row, 4).Value = item.TransferDate;
                            worksheet.Cell(row, 5).Value = item.Status;
                            worksheet.Cell(row, 6).Value = item.Notes;
                            row++;
                        }

                        // Formatting
                        var headerRange = worksheet.Range(1, 1, 1, 6);
                        headerRange.Style.Font.Bold = true;
                        headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E293B");
                        headerRange.Style.Font.FontColor = XLColor.White;
                        worksheet.Columns().AdjustToContents();

                        workbook.SaveAs(saveFileDialog.FileName);
                    }
                    MessageBox.Show(Loc.T("Xuất file Excel thành công!"), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception)
                {
                    MessageBox.Show(Loc.Message(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"));
                }
            }
        }

        // báo sớm lỗi header, dòng, quantity và serial; không thay invariant phía service
        private bool ValidateForm()
        {
            if (string.IsNullOrWhiteSpace(DocumentCode) || !Lines.Any())
            {
                MessageBox.Show(Loc.T("Vui lòng nhập đủ thông tin sản phẩm."), Loc.T("Cảnh báo"));
                return false;
            }

            if (SelectedFromWarehouse == null || SelectedToWarehouse == null)
            {
                MessageBox.Show(Loc.T("Vui lòng chọn kho đi và kho đến."), Loc.T("Cảnh báo"));
                return false;
            }

            if (SelectedFromWarehouse.Id == SelectedToWarehouse.Id)
            {
                MessageBox.Show(Loc.T("Kho đi và kho đến phải khác nhau."), Loc.T("Cảnh báo"));
                return false;
            }

            return true;
        }

        private StockTransfer CreateModel()
        {
            return new StockTransfer
            {
                Id = StockTransferId,
                DocumentCode = DocumentCode,
                FromWarehouseId = SelectedFromWarehouse?.Id ?? 0,
                ToWarehouseId = SelectedToWarehouse?.Id ?? 0,
                TransferDate = TransferDate,
                Notes = Notes,
                TransporterUserId = SelectedTransporter?.Id,
                TransporterPhone = TransporterPhone,
                ExpectedArrivalAt = ExpectedArrivalAt.HasValue
                    ? ExpectedArrivalAt.Value.Date.AddHours(ExpectedArrivalHour).AddMinutes(ExpectedArrivalMinute)
                    : null,
                Status = "Draft",
                CreatedBy = _currentUser.Id,
                CreatedAt = DateTime.Now,
                RowVersion = _editingRowVersion.ToArray()
            };
        }

        private List<StockTransferLine> CreateLines()
        {
            return Lines.Select(l => new StockTransferLine
            {
                ProductId = l.SelectedProduct?.Id ?? 0,
                UnitId = l.SelectedUnit?.Id ?? 0,
                Quantity = l.Quantity,
                BaseQuantity = _productUnitService.ConvertToBaseUnit(l.SelectedProduct?.Id ?? 0, l.SelectedUnit?.Id ?? 0, l.Quantity),
                ProductSerials = l.SerialNumbers.Select(sn => new ProductSerial 
                { 
                    SerialNumber = sn, 
                    ProductId = l.SelectedProduct?.Id ?? 0,
                    CurrentWarehouseId = SelectedFromWarehouse?.Id,
                    CurrentStatus = "InStock"
                }).ToList()
            }).ToList();
        }

        [RelayCommand]
        private void Cancel()
        {
            BackToList();
        }

        // bỏ id, hai kho và line cũ để lần sau tạo transfer Draft mới
        private void ResetForm()
        {
            StockTransferId = 0;
            _editingRowVersion = [];
            Status = "Draft";
            IsPosted = false;
            SelectedTransporter = null;
            TransporterPhone = string.Empty;
            ExpectedArrivalAt = DateTime.Today.AddDays(1);
            ExpectedArrivalHour = 17;
            ExpectedArrivalMinute = 0;
            RejectionReason = string.Empty;
            CancellationReason = string.Empty;
            ReturnReason = string.Empty;
            NotifyActionPermissions();
            
            Lines.Clear();
            DocumentCode = $"ST-{DateTime.Now:yyyyMMddHHmmss}";
            TransferDate = DateTime.Now;
            Notes = string.Empty;
        }

        public void RefreshData()
        {
            LoadData();
        }
    }
}
