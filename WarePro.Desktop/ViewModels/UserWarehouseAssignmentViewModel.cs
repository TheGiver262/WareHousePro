using QuanLyHangHoa.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;

namespace QuanLyHangHoa.ViewModels;

public partial class WarehouseAssignmentItemViewModel : ObservableObject
{
    public int WarehouseId { get; set; }
    public string WarehouseCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;

    [ObservableProperty]
    private bool _isAssigned;
}

public partial class UserWarehouseAssignmentViewModel : ObservableObject
{
    private readonly int _actorUserId;
    private readonly AppUser _targetUser;
    private readonly IUserWarehouseScopeService _warehouseScopeService;
    private byte[] _targetUserRowVersion;

    public string TargetUserFullName => _targetUser.FullName ?? _targetUser.Username;
    public string TargetUsername => _targetUser.Username;
    public string TargetUserRole => _targetUser.RoleCode;
    public bool IsTargetAdmin => string.Equals(_targetUser.RoleCode, "Quản trị viên", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private ObservableCollection<WarehouseAssignmentItemViewModel> _warehouses = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isSaving;

    public UserWarehouseAssignmentViewModel(
        int actorUserId,
        AppUser targetUser,
        IUserWarehouseScopeService warehouseScopeService)
    {
        _actorUserId = actorUserId;
        _targetUser = targetUser ?? throw new ArgumentNullException(nameof(targetUser));
        _warehouseScopeService = warehouseScopeService ?? throw new ArgumentNullException(nameof(warehouseScopeService));
        _targetUserRowVersion = targetUser.RowVersion ?? Array.Empty<byte>();

        _ = LoadWarehousesAsync();
    }

    public async Task LoadWarehousesAsync()
    {
        IsLoading = true;
        try
        {
            var snapshot = await _warehouseScopeService.GetAssignmentSnapshotAsync(_targetUser.Id);
            var assignedIds = snapshot.AssignedWarehouseIds.ToHashSet();
            if (snapshot.RowVersion != null && snapshot.RowVersion.Length > 0)
            {
                _targetUserRowVersion = snapshot.RowVersion;
            }

            var items = snapshot.Warehouses.Select(w => new WarehouseAssignmentItemViewModel
            {
                WarehouseId = w.Id,
                WarehouseCode = w.WarehouseCode,
                DisplayName = w.DisplayName,
                IsAssigned = assignedIds.Contains(w.Id)
            }).ToList();

            Warehouses = new ObservableCollection<WarehouseAssignmentItemViewModel>(items);
        }
        catch (Exception)
        {
            MessageBox.Show(Loc.T(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private bool CanSave(Window? window) => !IsLoading && !IsSaving && Warehouses != null && Warehouses.Count > 0;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save(Window? window)
    {
        if (!CanSave(window)) return;
        if (IsSaving) return;
        IsSaving = true;

        try
        {
            var selectedWarehouseIds = Warehouses
                .Where(w => w.IsAssigned)
                .Select(w => w.WarehouseId)
                .ToList();

            await _warehouseScopeService.AssignUserToWarehousesAsync(
                _actorUserId,
                _targetUser.Id,
                selectedWarehouseIds,
                _targetUserRowVersion);

            MessageBox.Show(
                Loc.Format("Đã cập nhật phân công kho thành công cho người dùng '{0}'.", TargetUserFullName),
                Loc.T("Thành công"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            if (window != null)
            {
                window.DialogResult = true;
                window.Close();
            }
        }
        catch (DatabaseWriteConflictException)
        {
            MessageBox.Show(Loc.T(DatabaseWriteUi.ConflictMessage), Loc.T("Xung đột dữ liệu"), MessageBoxButton.OK, MessageBoxImage.Warning);
            await LoadWarehousesAsync();
        }
        catch (UnauthorizedAccessException ex)
        {
            MessageBox.Show(Loc.Message(ex.Message), Loc.T("Không có quyền"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (InventoryDomainException ex)
        {
            MessageBox.Show(Loc.Message(ex.Message), Loc.T("Lỗi nghiệp vụ"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(Loc.Message(ex.Message), Loc.T("Thông báo"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception)
        {
            MessageBox.Show(Loc.T(DatabaseWriteUi.TechnicalErrorMessage), Loc.T("Lỗi"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsSaving = false;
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