using QuanLyHangHoa.Localization;
using System.Windows;
using System.Windows.Input;

namespace QuanLyHangHoa.Views
{
    public partial class CarrierAuthWindow : Window
    {
        public string Username => UsernameBox.Text.Trim();
        public string Password => PasswordBox.Password;

        public CarrierAuthWindow(string? suggestedUsername = null)
        {
            InitializeComponent();
            if (!string.IsNullOrWhiteSpace(suggestedUsername))
            {
                UsernameBox.Text = suggestedUsername;
                PasswordBox.Focus();
            }
            else
            {
                UsernameBox.Focus();
            }
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(Username))
            {
                MessageBox.Show(Loc.T("Vui lòng nhập tên đăng nhập của tài xế."), Loc.T("Cảnh báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
                UsernameBox.Focus();
                return;
            }

            if (string.IsNullOrEmpty(Password))
            {
                MessageBox.Show(Loc.T("Vui lòng nhập mật khẩu của tài xế."), Loc.T("Cảnh báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
                PasswordBox.Focus();
                return;
            }

            DialogResult = true;
            Close();
        }
    }
}
