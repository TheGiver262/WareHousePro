using QuanLyHangHoa.Localization;
using System;
using System.Windows;
using System.Windows.Controls;
using QuanLyHangHoa.Services;

namespace QuanLyHangHoa.Views;

public partial class DocumentPrintWindow : Window
{
    private readonly DocumentPrintModel _model;

    public DocumentPrintWindow(DocumentPrintModel model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        Title = model.Title;

        if (Application.Current?.MainWindow is { } owner && owner != this)
        {
            Owner = owner;
        }
    }

    // ẩn nút khỏi vùng PrintVisual và luôn hiện lại trong finally kể cả người dùng hủy hoặc in lỗi
    private void PrintButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ButtonPanel.Visibility = Visibility.Collapsed;
            var printDialog = new PrintDialog();
            if (printDialog.ShowDialog() == true)
            {
                PrintArea.UpdateLayout();
                if (!QuanLyHangHoa.Services.SinglePagePrintGuard.Fits(PrintArea.ActualWidth, PrintArea.ActualHeight,
                    printDialog.PrintableAreaWidth, printDialog.PrintableAreaHeight))
                {
                    MessageBox.Show(Loc.T("Phiếu vượt quá vùng in của một trang. WarePro chưa hỗ trợ in phiếu nhiều trang. Không có trang nào được gửi đến máy in."),
                        Loc.T("Không thể in đủ nội dung"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                printDialog.PrintVisual(PrintArea, $"{_model.Title} {_model.Code}");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.Format("Lỗi khi in: {0}", Loc.Message(ex.Message)), Loc.T("Lỗi"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ButtonPanel.Visibility = Visibility.Visible;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
