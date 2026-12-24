using QuanLyHangHoa.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;

namespace QuanLyHangHoa.Views
{
    public class SerialOptionItem : ObservableObject
    {
        public int Id { get; set; }
        public string SerialNumber { get; set; } = string.Empty;
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }

    public sealed class ReceiveLineItemViewModel : ObservableObject
    {
        public int StockTransferLineId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string UnitName { get; set; } = string.Empty;
        public bool IsSerialTracked { get; set; }
        public decimal InTransitQuantity { get; set; }

        private decimal _receivedQuantity;
        public decimal ReceivedQuantity
        {
            get => _receivedQuantity;
            set => SetProperty(ref _receivedQuantity, value);
        }

        public ObservableCollection<SerialOptionItem> Serials { get; } = new();
        public List<int> SelectedSerialIds => Serials.Where(s => s.IsSelected).Select(s => s.Id).ToList();
        public string SerialSelectionSummary => IsSerialTracked ? Loc.Format("Đã chọn {0}/{1} serial", SelectedSerialIds.Count, Serials.Count) : string.Empty;

        public void UpdateSerialCount()
        {
            if (IsSerialTracked)
            {
                ReceivedQuantity = SelectedSerialIds.Count;
                OnPropertyChanged(nameof(SerialSelectionSummary));
                OnPropertyChanged(nameof(SelectedSerialIds));
            }
        }
    }

    public partial class ReceiveTransferWindow : Window
    {
        private readonly ObservableCollection<ReceiveLineItemViewModel> _lines = new();

        public IReadOnlyList<ReceiveLineItemViewModel> ReceivedLines => _lines.Where(l => l.ReceivedQuantity > 0).ToList();

        public ReceiveTransferWindow(StockTransferExecutionSummaryDto summary)
        {
            InitializeComponent();

            foreach (var line in summary.Lines)
            {
                var lineVm = new ReceiveLineItemViewModel
                {
                    StockTransferLineId = line.StockTransferLineId,
                    ProductName = line.ProductName,
                    UnitName = line.UnitName,
                    IsSerialTracked = line.IsSerialTracked,
                    InTransitQuantity = line.RemainingInTransitQuantity,
                    ReceivedQuantity = line.IsSerialTracked ? 0m : line.RemainingInTransitQuantity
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
            if (sender is Button btn && btn.Tag is ReceiveLineItemViewModel item)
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

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            var active = ReceivedLines;
            if (active.Count == 0)
            {
                MessageBox.Show(Loc.T("Vui lòng nhập số lượng hoặc chọn Serial nhận lớn hơn 0 cho ít nhất một sản phẩm."), Loc.T("Cảnh báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            foreach (var l in active)
            {
                if (l.ReceivedQuantity > l.InTransitQuantity)
                {
                    MessageBox.Show(Loc.Format("Số lượng nhận cho {0} ({1}) vượt quá số lượng đang chuyển ({2}).", l.ProductName, l.ReceivedQuantity, l.InTransitQuantity), Loc.T("Cảnh báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (l.IsSerialTracked)
                {
                    if (l.SelectedSerialIds.Count != (int)l.ReceivedQuantity)
                    {
                        MessageBox.Show(Loc.Format("Số lượng serial được chọn ({0}) không khớp với số lượng nhận ({1}) cho sản phẩm {2}.", l.SelectedSerialIds.Count, l.ReceivedQuantity, l.ProductName), Loc.T("Cảnh báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
            }

            DialogResult = true;
            Close();
        }
    }

    public class PhysicalSerialSelectDialog : Window
    {
        private readonly List<SerialOptionItem> _originalSerials;
        private readonly ObservableCollection<SerialOptionItem> _draftSerials;

        public PhysicalSerialSelectDialog(string productName, IEnumerable<SerialOptionItem> serials)
        {
            Title = Loc.Format("Chọn Serial - {0}", productName);
            Width = 450;
            Height = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;

            _originalSerials = serials.ToList();
            // Draft clone: Người dùng chọn/bỏ chọn chỉ tác động lên draft
            _draftSerials = new ObservableCollection<SerialOptionItem>(
                _originalSerials.Select(s => new SerialOptionItem
                {
                    Id = s.Id,
                    SerialNumber = s.SerialNumber,
                    IsSelected = s.IsSelected
                }));

            var root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new TextBlock
            {
                Text = Loc.Format("Tích chọn các mã Serial thực tế đã tiếp nhận ({0}):", productName),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            var list = new ListBox
            {
                ItemsSource = _draftSerials,
                Margin = new Thickness(0, 0, 0, 12)
            };
            var dt = new DataTemplate();
            var factory = new FrameworkElementFactory(typeof(CheckBox));
            factory.SetBinding(CheckBox.ContentProperty, new System.Windows.Data.Binding("SerialNumber"));
            factory.SetBinding(CheckBox.IsCheckedProperty, new System.Windows.Data.Binding("IsSelected") { Mode = System.Windows.Data.BindingMode.TwoWay });
            factory.SetValue(CheckBox.MarginProperty, new Thickness(4, 3, 4, 3));
            dt.VisualTree = factory;
            list.ItemTemplate = dt;

            Grid.SetRow(list, 1);
            root.Children.Add(list);

            var footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var selectAllBtn = new Button
            {
                Content = Loc.T("Chọn tất cả"),
                Margin = new Thickness(0, 0, 8, 0),
                Height = 30,
                Padding = new Thickness(10, 0, 10, 0)
            };
            selectAllBtn.Click += (s, e) => { foreach (var item in _draftSerials) item.IsSelected = true; };

            var unselectAllBtn = new Button
            {
                Content = Loc.T("Bỏ chọn tất cả"),
                Margin = new Thickness(0, 0, 16, 0),
                Height = 30,
                Padding = new Thickness(10, 0, 10, 0)
            };
            unselectAllBtn.Click += (s, e) => { foreach (var item in _draftSerials) item.IsSelected = false; };

            var okBtn = new Button
            {
                Content = Loc.T("Xác nhận"),
                IsDefault = true,
                Height = 30,
                Padding = new Thickness(16, 0, 16, 0)
            };
            okBtn.Click += (s, e) =>
            {
                // Chỉ copy draft về original khi xác nhận
                for (int i = 0; i < _originalSerials.Count && i < _draftSerials.Count; i++)
                {
                    _originalSerials[i].IsSelected = _draftSerials[i].IsSelected;
                }
                DialogResult = true;
                Close();
            };

            footer.Children.Add(selectAllBtn);
            footer.Children.Add(unselectAllBtn);
            footer.Children.Add(okBtn);

            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
        }
    }
}
