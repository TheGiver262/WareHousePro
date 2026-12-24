using System.Windows;
using System.Windows.Input;
using QuanLyHangHoa.ViewModels;

namespace QuanLyHangHoa.Views;

public partial class UserWarehouseAssignmentWindow : Window
{
    public UserWarehouseAssignmentWindow()
    {
        InitializeComponent();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
