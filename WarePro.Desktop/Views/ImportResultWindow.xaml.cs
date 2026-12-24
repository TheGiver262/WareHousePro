using QuanLyHangHoa.Localization;
using System.Collections.Generic;
using System.Windows;
using QuanLyHangHoa.Models;

namespace QuanLyHangHoa.Views
{
    public partial class ImportResultWindow : Window
    {
        public List<RowError> Errors { get; set; }
        private readonly int _successCount;
        private void UpdateCounts(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            TxtSuccess.Text = Loc.Format("Thành công: {0}", _successCount);
            TxtFailed.Text = Loc.Format("Thất bại: {0}", Errors.Count);
        }

        public ImportResultWindow(int successCount, List<RowError> errors)
        {
            InitializeComponent();
            Errors = errors;
            _successCount = successCount;
            UpdateCounts(null, new System.ComponentModel.PropertyChangedEventArgs(nameof(Localizer.Language)));
            Loc.ObserveLanguage(UpdateCounts);
            DgErrors.ItemsSource = Errors;
        }

        private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
                DragMove();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
