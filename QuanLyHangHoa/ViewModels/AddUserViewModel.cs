using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;

namespace QuanLyHangHoa.ViewModels
{
    public partial class AddUserViewModel : ObservableObject
    {
        private readonly AppUserService _userService;
        private readonly int _currentUserId;

        [ObservableProperty] private string _fullName = string.Empty;
        [ObservableProperty] private string _username = string.Empty;
        [ObservableProperty] private string _roleCode = "Nhân viên bán hàng";
        [ObservableProperty] private bool _isActive = true;
        
        public ObservableCollection<string> Roles { get; } = ["Quản trị viên", "Quản lý", "Nhân viên bảo hành", "Nhân viên bán hàng", "Nhân viên kho"];

        public AddUserViewModel(int currentUserId, AppUserService userService)
        {
            _currentUserId = currentUserId;
            _userService = userService;
        }

        [RelayCommand]
        // form chỉ thu thập tên/role; service kiểm tra actor, tên trùng, hash mật khẩu mặc định và audit
        private async Task Confirm(Window? window)
        {
            if (string.IsNullOrWhiteSpace(FullName) || string.IsNullOrWhiteSpace(Username))
            {
                MessageBox.Show("Vui lòng điền đầy đủ Tên và Tên tài khoản!", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var temporaryPassword = AppUserService.GenerateTemporaryPassword();
                var newUser = new AppUser
                {
                    FullName = FullName.Trim(),
                    Username = Username.Trim(),
                    RoleCode = RoleCode,
                    PasswordHash = temporaryPassword,
                    IsActive = IsActive,
                    MustChangePassword = true 
                };

                await _userService.AddUserAsync(newUser, _currentUserId, Guid.NewGuid());
                newUser.PasswordHash = string.Empty;
                MessageBox.Show($"Mật khẩu tạm (chỉ hiển thị lần này):\n{temporaryPassword}\nHãy chuyển riêng cho người dùng; họ phải đổi khi đăng nhập.", "Tài khoản đã tạo", MessageBoxButton.OK, MessageBoxImage.Information);
                
                if (window != null)
                {
                    window.DialogResult = true;
                    window.Close();
                }
            }
            catch (Exception)
            {
                MessageBox.Show(DatabaseWriteUi.TechnicalErrorMessage, "Không thể tạo người dùng", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        [RelayCommand]
        private void Cancel(Window? window)
        {
            if (window != null)
            {
                window.DialogResult = false;
                window.Close();
            }
        }
    }
}
