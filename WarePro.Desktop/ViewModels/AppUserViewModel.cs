using QuanLyHangHoa.Localization;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Views;

namespace QuanLyHangHoa.ViewModels
{
    public partial class AppUserViewModel : ObservableObject
    {
        private readonly AppUserService _userService;
        private readonly AppUser _currentUser;
        private CancellationTokenSource? _filterDebounceCts;

        [ObservableProperty]
        private ObservableCollection<AppUser> _users = [];

        [ObservableProperty]
        private AppUser? _selectedUser;

        [ObservableProperty] private AppUser _currentInputUser = new();
        
        [ObservableProperty] private string _searchFullName = string.Empty;
        [ObservableProperty] private string _searchUsername = string.Empty;
        [ObservableProperty] private string _searchRole = "Tất cả";
        [ObservableProperty] private string? _searchStatus = "Tất cả";
        [ObservableProperty] private DateTime? _searchDate;
        [ObservableProperty] private bool _isEditPanelOpen;

        public ObservableCollection<string> Roles { get; } = ["Tất cả", "Quản trị viên", "Quản lý", "Nhân viên bảo hành", "Nhân viên bán hàng", "Nhân viên kho"];
        public ObservableCollection<string> StatusOptions { get; } = ["Tất cả", "Hoạt động", "Dừng"];

        private readonly Func<AppDbContext> _contextFactory;

        public AppUserViewModel(AppUser currentUser, Func<AppDbContext> contextFactory)
        {
            ArgumentNullException.ThrowIfNull(currentUser);
            _currentUser = currentUser;
            _contextFactory = contextFactory;
            _userService = new AppUserService(_contextFactory);
            LoadData();
        }

        public bool IsAdmin => AuthorizationService.CanPerform(_currentUser, PermissionAction.ManageUsers);

        [RelayCommand]
        private void OpenAddUserDialog()
        {

            var vm = new AddUserViewModel(_currentUser.Id, _userService);
            var window = new AddUserWindow { DataContext = vm };
            
            if (window.ShowDialog() == true)
            {
                LoadData();
            }
        }

        [RelayCommand]
        private void OpenWarehouseAssignmentDialog(AppUser? user)
        {
            var target = user ?? SelectedUser;
            if (target == null)
            {
                MessageBox.Show(Loc.T("Vui lòng chọn người dùng cần phân công kho!"), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var scopeService = new UserWarehouseScopeService(_contextFactory);
            var vm = new UserWarehouseAssignmentViewModel(_currentUser.Id, target, scopeService);
            var window = new UserWarehouseAssignmentWindow { DataContext = vm };
            window.ShowDialog();
        }

        // lấy snapshot người dùng mới rồi lọc trong bộ nhớ; thao tác CRUD thành công luôn gọi lại để phản ánh rule service
        private void LoadData()
        {
            var list = _userService.GetAllUsers();
            
            // Apply Filters
            if (!string.IsNullOrWhiteSpace(SearchFullName))
            {
                var term = SearchFullName.ToLower();
                list = list.Where(u => u.FullName != null && u.FullName.ToLower().Contains(term)).ToList();
            }

            if (!string.IsNullOrWhiteSpace(SearchUsername))
            {
                var term = SearchUsername.ToLower();
                list = list.Where(u => u.Username != null && u.Username.ToLower().Contains(term)).ToList();
            }

            if (SearchRole != "Tất cả")
            {
                list = list.Where(u => string.Equals(u.RoleCode, SearchRole, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (SearchDate.HasValue)
            {
                list = list.Where(u => u.CreatedAt.Date == SearchDate.Value.Date).ToList();
            }

            if (SearchStatus == "Hoạt động")
            {
                list = list.Where(u => u.IsActive).ToList();
            }
            else if (SearchStatus == "Dừng")
            {
                list = list.Where(u => !u.IsActive).ToList();
            }

            Users = new ObservableCollection<AppUser>(list);
        }

        [RelayCommand]
        public void Search()
        {
            LoadData();
        }

        [RelayCommand]
        private void ResetFilter()
        {
            SearchFullName = string.Empty;
            SearchUsername = string.Empty;
            SearchRole = "Tất cả";
            SearchStatus = "Tất cả";
            SearchDate = null;
        }

        [RelayCommand]
        private void ClearInput()
        {
            CurrentInputUser = new AppUser();
            SelectedUser = null;
            IsEditPanelOpen = false;
        }

        [RelayCommand]
        // copy row được chọn vào field form, không sửa trực tiếp object trong collection
        private void EditUser(AppUser? user)
        {
            if (user == null) return;
            
            SelectedUser = user;
            CurrentInputUser = new AppUser 
            {
                Id = user.Id,
                Username = user.Username,
                FullName = user.FullName,
                RoleCode = user.RoleCode,
                IsActive = user.IsActive,
                PasswordHash = "",
                RowVersion = user.RowVersion.ToArray()
            };
            IsEditPanelOpen = true;
        }

        [RelayCommand]
        // service đọc lại actor và target trong serializable transaction; ViewModel chỉ validate field và hiển thị lỗi
        private async Task SaveUser()
        {
            if (string.IsNullOrWhiteSpace(CurrentInputUser.FullName) || string.IsNullOrWhiteSpace(CurrentInputUser.Username))
            {
                System.Windows.MessageBox.Show(Loc.T("Vui lòng điền đủ Tên Đầy đủ và Tên tài khoản!"), Loc.T("Cảnh báo"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return;
            }

            if (!IsAdmin)
            {
                System.Windows.MessageBox.Show(Loc.T("Bạn không có quyền thực hiện thao tác này."), Loc.T("Lỗi"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                return;
            }

            var operationId = Guid.NewGuid();
            try
            {
                if (CurrentInputUser.Id == 0)
                {
                    var temporaryPassword = AppUserService.GenerateTemporaryPassword();
                    CurrentInputUser.PasswordHash = temporaryPassword;
                    try
                    {
                        await _userService.AddUserAsync(CurrentInputUser, _currentUser.Id, operationId);
                    }
                    finally
                    {
                        CurrentInputUser.PasswordHash = string.Empty;
                    }
                    System.Windows.MessageBox.Show(Loc.Format("Mật khẩu tạm (chỉ hiển thị lần này):\n{0}\nHãy chuyển riêng cho người dùng.", temporaryPassword), Loc.T("Tài khoản đã tạo"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                }
                else
                {
                    await _userService.UpdateUserAsync(CurrentInputUser.Id, CurrentInputUser, CurrentInputUser.RowVersion.ToArray(), _currentUser.Id, operationId);
                }

                LoadData();
                IsEditPanelOpen = false;
                SelectedUser = null;
            }
            catch (DatabaseWriteConflictException)
            {
                LoadData();
                ClearInput();
                System.Windows.MessageBox.Show(
                    Loc.T("Người dùng đã thay đổi trên máy khác. Danh sách đã được tải lại."),
                    Loc.T("Dữ liệu đã thay đổi"),
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
            catch (InventoryDomainException ex)
            {
                LoadData();
                ClearInput();
                IsEditPanelOpen = false;
                System.Windows.MessageBox.Show(
                    Loc.Message(ex.Message),
                    Loc.T("Dữ liệu không còn tồn tại"),
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
            catch (Exception)
            {
                System.Windows.MessageBox.Show(Loc.T(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        [RelayCommand]
        // dependency quyết định lời xác nhận xóa cứng hay inactive; service kiểm tra lại trước khi commit
        private async Task DeleteUser(AppUser? user)
        {
            if (user == null) return;

            var hasDependencies = _userService.HasDependencies(user.Id);
            var message = hasDependencies
                ? Loc.Format("Người dùng '{0}' đang được tham chiếu bởi dữ liệu hệ thống. Thao tác này sẽ chuyển trạng thái người dùng sang 'Dừng'. Bạn có muốn tiếp tục?", user.Username)
                : Loc.Format("Người dùng '{0}' chưa có dữ liệu liên quan. Bạn có chắc chắn muốn xoá vĩnh viễn người dùng này khỏi hệ thống?", user.Username);

            var result = System.Windows.MessageBox.Show(
                message,
                hasDependencies ? Loc.T("Xác nhận dừng") : Loc.T("Xác nhận xoá"),
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning);

            if (result == System.Windows.MessageBoxResult.Yes)
            {
                try
                {
                    await _userService.DeleteUserAsync(user.Id, user.RowVersion.ToArray(), _currentUser.Id, Guid.NewGuid());
                    LoadData();
                    if (SelectedUser?.Id == user.Id) ClearInput();
                }
                catch (DatabaseWriteConflictException)
                {
                    LoadData();
                    if (SelectedUser?.Id == user.Id) ClearInput();
                    System.Windows.MessageBox.Show(
                        Loc.T("Người dùng đã thay đổi trên máy khác. Danh sách đã được tải lại."),
                        Loc.T("Dữ liệu đã thay đổi"),
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                }
                catch (InventoryDomainException ex)
                {
                    LoadData();
                    if (SelectedUser?.Id == user.Id) ClearInput();
                    System.Windows.MessageBox.Show(
                        Loc.Message(ex.Message),
                        Loc.T("Dữ liệu không còn tồn tại"),
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                }
                catch (Exception)
                {
                    System.Windows.MessageBox.Show(Loc.T(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                }
            }
        }

        [RelayCommand]
        // không đổi IsActive trực tiếp trên row; gọi service để giữ rule admin cuối và audit
        private async Task ToggleStatus(AppUser? user)
        {
            if (user == null) return;

            try
            {
                await _userService.ToggleUserStatusAsync(
                    user.Id,
                    user.RowVersion.ToArray(),
                    _currentUser.Id,
                    Guid.NewGuid());
                LoadData();
            }
            catch (DatabaseWriteConflictException)
            {
                LoadData();
                System.Windows.MessageBox.Show(
                    Loc.T("Người dùng đã thay đổi trên máy khác. Danh sách đã được tải lại."),
                    Loc.T("Dữ liệu đã thay đổi"),
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
            catch (InventoryDomainException ex)
            {
                LoadData();
                System.Windows.MessageBox.Show(
                    Loc.Message(ex.Message),
                    Loc.T("Dữ liệu không còn tồn tại"),
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
            catch (Exception)
            {
                System.Windows.MessageBox.Show(Loc.T(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        partial void OnSelectedUserChanged(AppUser? value)
        {
            // Do nothing automatically to avoid popups when just clicking rows
        }
        partial void OnSearchFullNameChanged(string value) => ScheduleFilterReload();
        partial void OnSearchUsernameChanged(string value) => ScheduleFilterReload();
        partial void OnSearchRoleChanged(string value) => ScheduleFilterReload();
        partial void OnSearchStatusChanged(string? value) => ScheduleFilterReload();
        partial void OnSearchDateChanged(DateTime? value) => ScheduleFilterReload();

        // debounce filter trong bộ nhớ để nhiều thay đổi liên tiếp chỉ chạy LoadData một lần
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
                LoadData();
            }
            catch (OperationCanceledException)
            {
            }
        }

        [RelayCommand]
        private void ExportToExcel()
        {
            try
            {
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                    FileName = $"DanhSachNguoiDung_{DateTime.Now:yyyyMMdd_HHmm}"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    using (var workbook = new ClosedXML.Excel.XLWorkbook())
                    {
                        var worksheet = workbook.Worksheets.Add("Users");

                        // Headers
                        worksheet.Cell(1, 1).Value = Loc.T("Tên đầy đủ");
                        worksheet.Cell(1, 2).Value = Loc.T("Tên tài khoản");
                        worksheet.Cell(1, 3).Value = Loc.T("Vai trò");
                        worksheet.Cell(1, 4).Value = Loc.T("Ngày tạo");
                        worksheet.Cell(1, 5).Value = Loc.T("Trạng thái");

                        var headerRange = worksheet.Range(1, 1, 1, 5);
                        headerRange.Style.Font.Bold = true;
                        headerRange.Style.Fill.BackgroundColor = ClosedXML.Excel.XLColor.LightGray;

                        // Data
                        for (int i = 0; i < Users.Count; i++)
                        {
                            worksheet.Cell(i + 2, 1).Value = Users[i].FullName;
                            worksheet.Cell(i + 2, 2).Value = Users[i].Username;
                            worksheet.Cell(i + 2, 3).Value = Users[i].RoleCode;
                            worksheet.Cell(i + 2, 4).Value = Users[i].CreatedAt.ToString("dd/MM/yyyy HH:mm");
                            worksheet.Cell(i + 2, 5).Value = Users[i].IsActive ? Loc.T("Hoạt động") : Loc.T("Dừng");
                        }

                        worksheet.Columns().AdjustToContents();
                        workbook.SaveAs(saveFileDialog.FileName);
                    }
                    System.Windows.MessageBox.Show(Loc.T("Xuất file Excel thành công!"), Loc.T("Thông báo"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(Loc.Format("Lỗi khi xuất Excel: {0}", Loc.Message(ex.Message)), Loc.T("Lỗi"), System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }
    }
}
