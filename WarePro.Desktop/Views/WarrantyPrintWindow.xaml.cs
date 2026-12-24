using QuanLyHangHoa.Localization;
using System;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuanLyHangHoa.Models;

namespace QuanLyHangHoa.Views
{
    public partial class WarrantyPrintWindow : Window
    {
        private readonly WarrantyClaim _claim;

        public WarrantyPrintWindow(WarrantyClaim claim)
        {
            _claim = claim;
            InitializeComponent();
            PopulateData(claim);
            Loc.ObserveLanguage(OnLanguageChanged);
        }

        private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            PopulateData(_claim);
        }

        private void PopulateData(WarrantyClaim claim)
        {
            // Claim Code
            ClaimCodeText.Text = claim.ClaimCode;

            // Customer Info
            var customer = claim.WarrantyCoverage?.Customer;
            CustomerNameRun.Text = customer?.DisplayName ?? "—";
            CustomerPhoneRun.Text = customer?.Phone ?? "—";
            ReceivedDateRun.Text = claim.ReceivedDate.ToString("dd/MM/yyyy");
            ExpectedReturnDateRun.Text = claim.ExpectedReturnDate?.ToString("dd/MM/yyyy") ?? "—";

            // Product Info
            var serial = claim.ProductSerial;
            ProductNameRun.Text = serial?.Product?.DisplayName ?? "—";
            SerialNumberRun.Text = serial?.SerialNumber ?? "—";
            WarrantyEndDateRun.Text = claim.WarrantyCoverage?.WarrantyEndDate.ToString("dd/MM/yyyy") ?? "—";

            // Status mapping
            StatusRun.Text = claim.Status switch
            {
                "Open" => Loc.T("Tiếp nhận"),
                "Ready" => Loc.T("Chờ trả khách"),
                "ManufacturerWait" => Loc.T("Chờ hãng"),
                "Closed" => Loc.T("Đã đóng"),
                "Rejected" => Loc.T("Từ chối"),
                _ => claim.Status
            };

            // Problem & Conclusion
            ProblemText.Text = claim.ProblemDescription ?? "—";
            ConclusionText.Text = claim.TechnicalConclusion ?? Loc.T("(Chưa có kết luận)");

            // Resolution section visibility
            if (string.IsNullOrWhiteSpace(claim.TechnicalConclusion))
            {
                ResolutionSection.Visibility = Visibility.Collapsed;
            }

            // Signatures
            TechnicianNameText.Text = claim.Processor?.FullName ?? "—";
            CustomerSignNameText.Text = customer?.DisplayName ?? "—";
        }

        // ButtonPanel nằm trong visual cần in nên tạm ẩn và khôi phục trong finally
        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Hide print buttons during printing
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
                printDialog.PrintVisual(PrintArea, Loc.T("Phiếu Bảo Hành"));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(Loc.Format("Lỗi khi in: {0}", Loc.Message(ex.Message)), Loc.T("Lỗi"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                // Restore print buttons
                ButtonPanel.Visibility = Visibility.Visible;
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
