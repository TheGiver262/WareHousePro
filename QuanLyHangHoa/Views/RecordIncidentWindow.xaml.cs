using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;

namespace QuanLyHangHoa.Views
{
    public sealed class IncidentLineItemViewModel : ObservableObject
    {
        public int StockTransferLineId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public bool IsSerialTracked { get; set; }
        public decimal RemainingInTransit { get; set; }

        private decimal _incidentQuantity;
        public decimal IncidentQuantity
        {
            get => _incidentQuantity;
            set => SetProperty(ref _incidentQuantity, value);
        }

        public ObservableCollection<SerialOptionItem> Serials { get; } = new();
        public List<int> SelectedSerialIds => Serials.Where(s => s.IsSelected).Select(s => s.Id).ToList();
        public string SerialSelectionSummary => IsSerialTracked ? $"Đã chọn {SelectedSerialIds.Count}/{Serials.Count} serial" : string.Empty;

        public void UpdateSerialCount()
        {
            if (IsSerialTracked)
            {
                IncidentQuantity = SelectedSerialIds.Count;
                OnPropertyChanged(nameof(SerialSelectionSummary));
                OnPropertyChanged(nameof(SelectedSerialIds));
            }
        }
    }

    public sealed class IncidentAttachmentItemViewModel
    {
        public string FileName { get; set; } = string.Empty;
        public string MediaType { get; set; } = string.Empty;
        public byte[] Content { get; set; } = Array.Empty<byte>();
        public string SizeText => $"{Content.Length / 1024.0:F1} KB";
    }

    public partial class RecordIncidentWindow : Window
    {
        private readonly ObservableCollection<IncidentAttachmentItemViewModel> _attachments = new();
        private readonly ObservableCollection<IncidentLineItemViewModel> _lines = new();

        public TransferIncidentType SelectedType => DamagedRadio.IsChecked == true ? TransferIncidentType.Damaged : TransferIncidentType.Lost;
        public string Description => DescriptionBox.Text.Trim();
        public IReadOnlyList<IncidentAttachmentItemViewModel> Attachments => _attachments.ToList();
        public IReadOnlyList<IncidentLineItemViewModel> IncidentLines => _lines.Where(l => l.IncidentQuantity > 0).ToList();

        public RecordIncidentWindow(StockTransferExecutionSummaryDto summary)
        {
            InitializeComponent();
            AttachmentsList.ItemsSource = _attachments;

            foreach (var line in summary.Lines)
            {
                var lineVm = new IncidentLineItemViewModel
                {
                    StockTransferLineId = line.StockTransferLineId,
                    ProductName = line.ProductName,
                    IsSerialTracked = line.IsSerialTracked,
                    RemainingInTransit = line.RemainingInTransitQuantity,
                    IncidentQuantity = 0
                };

                foreach (var s in line.InTransitSerials)
                {
                    lineVm.Serials.Add(new SerialOptionItem
                    {
                        Id = s.Id,
                        SerialNumber = s.SerialNumber,
                        IsSelected = false
                    });
                }
                lineVm.UpdateSerialCount();

                _lines.Add(lineVm);
            }
            LinesGrid.ItemsSource = _lines;
        }

        private void SelectSerials_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is IncidentLineItemViewModel item)
            {
                var dialog = new PhysicalSerialSelectDialog(item.ProductName, item.Serials);
                dialog.Owner = this;
                if (dialog.ShowDialog() == true)
                {
                    item.UpdateSerialCount();
                }
            }
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private void Type_Changed(object sender, RoutedEventArgs e)
        {
        }

        private void AddPhoto_Click(object sender, RoutedEventArgs e)
        {
            if (_attachments.Count >= 5)
            {
                MessageBox.Show("Chỉ được đính kèm tối đa 5 tệp hình ảnh.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var dialog = new OpenFileDialog
            {
                Filter = "Hình ảnh (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png",
                Multiselect = true
            };

            if (dialog.ShowDialog() == true)
            {
                foreach (var file in dialog.FileNames)
                {
                    if (_attachments.Count >= 5) break;

                    try
                    {
                        var bytes = File.ReadAllBytes(file);
                        if (bytes.Length > 5242880) // 5MB limit
                        {
                            MessageBox.Show($"Tệp {Path.GetFileName(file)} vượt quá giới hạn 5MB.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                            continue;
                        }

                        var isJpeg = bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
                        var isPng = bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
                        if (!isJpeg && !isPng)
                        {
                            MessageBox.Show($"Tệp {Path.GetFileName(file)} không phải là hình ảnh JPEG hoặc PNG hợp lệ.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                            continue;
                        }

                        var mediaType = isJpeg ? "image/jpeg" : "image/png";
                        _attachments.Add(new IncidentAttachmentItemViewModel
                        {
                            FileName = Path.GetFileName(file),
                            MediaType = mediaType,
                            Content = bytes
                        });
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Không thể đọc tệp: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private void RemovePhoto_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is IncidentAttachmentItemViewModel item)
            {
                _attachments.Remove(item);
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            var activeLines = IncidentLines;
            if (activeLines.Count == 0)
            {
                MessageBox.Show("Vui lòng nhập số lượng sự cố hoặc chọn Serial sự cố lớn hơn 0 cho ít nhất một sản phẩm.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            foreach (var l in activeLines)
            {
                if (l.IncidentQuantity > l.RemainingInTransit)
                {
                    MessageBox.Show($"Số lượng sự cố cho {l.ProductName} ({l.IncidentQuantity}) vượt quá số lượng đang chuyển ({l.RemainingInTransit}).", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (l.IsSerialTracked)
                {
                    if (l.SelectedSerialIds.Count != (int)l.IncidentQuantity)
                    {
                        MessageBox.Show($"Số lượng serial được chọn ({l.SelectedSerialIds.Count}) không khớp với số lượng sự cố ({l.IncidentQuantity}) cho sản phẩm {l.ProductName}.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
            }

            if (SelectedType == TransferIncidentType.Damaged && _attachments.Count == 0)
            {
                MessageBox.Show("Báo cáo hàng hỏng bắt buộc phải đính kèm ít nhất một ảnh bằng chứng.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (SelectedType == TransferIncidentType.Lost && string.IsNullOrWhiteSpace(Description))
            {
                MessageBox.Show("Báo cáo hàng mất bắt buộc phải nhập mô tả chi tiết sự việc.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                DescriptionBox.Focus();
                return;
            }

            DialogResult = true;
            Close();
        }
    }
}
