using QuanLyHangHoa.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.ViewModels;

namespace QuanLyHangHoa.Views;

public partial class IncidentEvidenceViewerWindow : Window
{
    private readonly IReadOnlyList<StockTransferIncidentAttachment> _attachments;
    private readonly Func<int, Task<byte[]>>? _contentLoader;
    private int _currentIndex;

    public IncidentEvidenceViewerWindow(
        IReadOnlyList<StockTransferIncidentAttachment> attachments,
        Func<int, Task<byte[]>>? contentLoader = null)
    {
        InitializeComponent();
        _attachments = attachments ?? Array.Empty<StockTransferIncidentAttachment>();
        _contentLoader = contentLoader;
        _currentIndex = 0;
        _ = DisplayCurrentAttachmentAsync();
    }

    private async Task DisplayCurrentAttachmentAsync()
    {
        if (_attachments.Count == 0)
        {
            TxtFileName.Text = Loc.T("Không có bằng chứng hình ảnh");
            TxtFileSize.Text = "0 KB";
            TxtMediaType.Text = "N/A";
            TxtUploadInfo.Text = "";
            TxtImageIndex.Text = "0 / 0";
            ImgEvidence.Source = null;
            BtnPrev.IsEnabled = false;
            BtnNext.IsEnabled = false;
            return;
        }

        if (_currentIndex < 0) _currentIndex = 0;
        if (_currentIndex >= _attachments.Count) _currentIndex = _attachments.Count - 1;

        var att = _attachments[_currentIndex];
        TxtFileName.Text = att.FileName;
        TxtFileSize.Text = Loc.Format("Kích thước: {0:0.#} KB", (att.ByteLength / 1024.0));
        TxtMediaType.Text = Loc.Format("Định dạng: {0}", att.MediaType);
        TxtUploadInfo.Text = Loc.Format("Tải lên lúc: {0:dd/MM/yyyy HH:mm}", att.UploadedAt);
        TxtImageIndex.Text = $"{_currentIndex + 1} / {_attachments.Count}";

        BtnPrev.IsEnabled = _currentIndex > 0;
        BtnNext.IsEnabled = _currentIndex < _attachments.Count - 1;

        string? loadErrorMessage = null;
        if ((att.Content == null || att.Content.Length == 0) && _contentLoader != null)
        {
            try
            {
                att.Content = await _contentLoader(att.Id);
            }
            catch (UnauthorizedAccessException)
            {
                att.Content = Array.Empty<byte>();
                loadErrorMessage = Loc.T("Bạn không có quyền truy cập bằng chứng hình ảnh của kho này.");
            }
            catch (Exception)
            {
                att.Content = Array.Empty<byte>();
                loadErrorMessage = DatabaseWriteUi.TechnicalErrorMessage;
            }
        }

        if (att.Content != null && att.Content.Length > 0)
        {
            try
            {
                var bitmap = new BitmapImage();
                using var stream = new MemoryStream(att.Content);
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                ImgEvidence.Source = bitmap;
                ScrollImage.Visibility = Visibility.Visible;
                PnlError.Visibility = Visibility.Collapsed;
            }
            catch (Exception)
            {
                ImgEvidence.Source = null;
                ScrollImage.Visibility = Visibility.Collapsed;
                PnlError.Visibility = Visibility.Visible;
                TxtErrorMessage.Text = Loc.T("Không thể hiển thị hình ảnh: Tệp ảnh bị hỏng hoặc định dạng không hợp lệ.");
            }
        }
        else
        {
            ImgEvidence.Source = null;
            ScrollImage.Visibility = Visibility.Collapsed;
            PnlError.Visibility = Visibility.Visible;
            TxtErrorMessage.Text = loadErrorMessage ?? Loc.T("Tệp hình ảnh không có nội dung.");
        }
    }

    private async void Prev_Click(object sender, RoutedEventArgs e)
    {
        if (_currentIndex > 0)
        {
            _currentIndex--;
            await DisplayCurrentAttachmentAsync();
        }
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_currentIndex < _attachments.Count - 1)
        {
            _currentIndex++;
            await DisplayCurrentAttachmentAsync();
        }
    }

    private void SaveAs_Click(object sender, RoutedEventArgs e)
    {
        if (_attachments.Count == 0 || _currentIndex >= _attachments.Count) return;

        var att = _attachments[_currentIndex];
        if (att.Content == null || att.Content.Length == 0)
        {
            MessageBox.Show(this, Loc.T("Không có dữ liệu ảnh để tải về."), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var sfd = new SaveFileDialog
        {
            FileName = att.FileName,
            Filter = "Image Files (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png|All Files (*.*)|*.*",
            DefaultExt = Path.GetExtension(att.FileName)
        };

        if (sfd.ShowDialog(this) == true)
        {
            File.WriteAllBytes(sfd.FileName, att.Content);
            MessageBox.Show(this, Loc.T("Đã lưu ảnh bằng chứng thành công!"), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
