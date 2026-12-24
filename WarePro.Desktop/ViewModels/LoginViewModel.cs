using QuanLyHangHoa.Localization;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Views;

namespace QuanLyHangHoa.ViewModels
{
    public partial class LoginViewModel : ObservableObject
    {
        [ObservableProperty] private string _username = string.Empty;
        [ObservableProperty] private string _password = string.Empty;
        [ObservableProperty] private string _errorMessage = string.Empty;
        [ObservableProperty] private string _startupMessage = "Đang kết nối cơ sở dữ liệu...";
        [ObservableProperty] private bool _isDatabaseReady;

        private readonly AuthenticationService _authService;

        public LoginViewModel()
        {
            _authService = new AuthenticationService(() => new Data.AppDbContext());
            _ = ObserveDatabaseReadyAsync();
        }

        private bool CanLogin() => IsDatabaseReady;

        partial void OnIsDatabaseReadyChanged(bool value)
        {
            LoginCommand.NotifyCanExecuteChanged();
        }

        // khóa nút đăng nhập đến khi startup hoàn tất kết nối/migration, tránh lỗi giả do database chưa sẵn sàng
        private async Task ObserveDatabaseReadyAsync()
        {
            try
            {
                await App.DatabaseReady;
                IsDatabaseReady = true;
                StartupMessage = string.Empty;
            }
            catch
            {
                StartupMessage = string.Empty;
                ErrorMessage = "Không thể kết nối cơ sở dữ liệu. Vui lòng kiểm tra SQL Server và mở lại ứng dụng.";
            }
        }

        [RelayCommand(CanExecute = nameof(CanLogin))]
        // password chỉ đi vào AuthenticationService; session mới chỉ giữ AppUser từ LoginResult và cửa sổ login đóng khi thành công
        private async Task Login(Window currentWindow)
        {
            if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))
            {
                ErrorMessage = "Vui lòng nhập tên tài khoản và mật khẩu!";
                return;
            }

            // BCrypt chạy ở worker để không khóa UI; mọi lỗi đăng nhập dùng thông báo chung, không lộ tài khoản tồn tại
            LoginResult result;
            try
            {
                result = await Task.Run(() =>
                    _authService.AuthenticateAsync(Username, Password, Guid.NewGuid()));
            }
            catch (DatabaseWriteConflictException)
            {
                ErrorMessage = "Tài khoản vừa thay đổi trên máy khác. Vui lòng thử đăng nhập lại.";
                return;
            }
            catch (DatabaseWriteRetryExhaustedException)
            {
                ErrorMessage = DatabaseWriteUi.RetryExhaustedMessage;
                return;
            }
            switch (result.Status)
            {
                case LoginStatus.Success:
                    if (result.User != null)
                    {
                        if (result.User.MustChangePassword)
                        {
                            // Do not create a workspace or session until the temporary password is replaced.
                            var passwordVm = new ChangePasswordViewModel(result.User, () => new AppDbContext());
                            var passwordDialog = new Window
                            {
                                Title = Loc.T("Đổi mật khẩu bắt buộc"),
                                Owner = currentWindow,
                                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                                Width = 640,
                                Height = 640,
                                Content = new ScrollViewer
                                {
                                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                                    Content = new ChangePasswordView { DataContext = passwordVm }
                                }
                            };
                            passwordVm.PasswordChanged += (_, _) => passwordDialog.DialogResult = true;
                            var changed = passwordDialog.ShowDialog() == true;
                            Password = string.Empty;
                            if (currentWindow is LoginView loginView) loginView.ClearPassword();
                            ErrorMessage = changed
                                ? "Đổi mật khẩu thành công. Hãy đăng nhập lại bằng mật khẩu mới."
                                : "Bạn phải đổi mật khẩu trước khi sử dụng WarePro.";
                            return;
                        }

                        var main = new MainWindow(result.User, () => new Data.AppDbContext());
                        Application.Current.MainWindow = main;
                        main.Show();
                        currentWindow?.Close();
                    }
                    break;

                case LoginStatus.LockedOut:
                    ErrorMessage = "Tên tài khoản hoặc mật khẩu không đúng hoặc tài khoản đang tạm khóa!";
                    break;
                case LoginStatus.Inactive:
                    ErrorMessage = "Tên tài khoản hoặc mật khẩu không đúng!";
                    break;
                case LoginStatus.InvalidCredentials:
                default:
                    ErrorMessage = result.FailedLoginCount >= 3 && result.FailedLoginCount < 5
                        ? "Tên tài khoản hoặc mật khẩu không đúng!\n(Nhập sai tên đăng nhập/mật khẩu liên tiếp sẽ bị khóa tài khoản tạm thời)"
                        : "Tên tài khoản hoặc mật khẩu không đúng!";
                    break;
            }
        }
    }
}
