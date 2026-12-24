using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;

namespace QuanLyHangHoa.Services;

public class UserWarehouseScopeService : IUserWarehouseScopeService
{
    private readonly Func<AppDbContext> _contextFactory;
    private readonly DatabaseWriteExecutor _writeExecutor;

    public UserWarehouseScopeService(Func<AppDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _writeExecutor = new DatabaseWriteExecutor(contextFactory);
    }

    public async Task<IReadOnlyList<int>> GetAuthorizedWarehouseIdsAsync(int userId, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var user = await db.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        return await AuthorizedWarehouseIds(db, user).ToListAsync(ct);
    }

    // Both UI initialization and async callers use the same fail-closed warehouse scope.
    private static IQueryable<int> AuthorizedWarehouseIds(AppDbContext db, AppUser? user)
    {
        if (user == null || !user.IsActive)
        {
            return db.Warehouses.Where(_ => false).Select(w => w.Id);
        }

        // Quản trị viên có quyền truy cập tất cả các kho vật lý đang hoạt động
        if (string.Equals(user.RoleCode, "Quản trị viên", StringComparison.OrdinalIgnoreCase))
        {
            var physicalKind = WarehouseKind.Physical.ToString();
            return db.Warehouses
                .AsNoTracking()
                .Where(w => w.IsActive && (w.Kind == physicalKind || w.Kind == null || w.Kind == ""))
                .Select(w => w.Id);
        }

        // Quản lý và các role khác dựa trên bảng phân quyền AppUserWarehouse (Fail-Closed)
        return db.AppUserWarehouses
            .AsNoTracking()
            .Where(uw => uw.AppUserId == user.Id && uw.IsActive && uw.Warehouse.IsActive)
            .Select(uw => uw.WarehouseId);
    }

    public async Task<IReadOnlyList<int>> GetAssignedWarehouseIdsAsync(int userId, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        return await db.AppUserWarehouses
            .AsNoTracking()
            .Where(uw => uw.AppUserId == userId && uw.IsActive && uw.Warehouse.IsActive)
            .Select(uw => uw.WarehouseId)
            .ToListAsync(ct);
    }

    public async Task<bool> HasAccessToWarehouseAsync(int userId, int warehouseId, CancellationToken ct = default)
    {
        var authorizedIds = await GetAuthorizedWarehouseIdsAsync(userId, ct);
        return authorizedIds.Contains(warehouseId);
    }

    public async Task EnsureWarehouseAccessAsync(int userId, int warehouseId, CancellationToken ct = default)
    {
        var hasAccess = await HasAccessToWarehouseAsync(userId, warehouseId, ct);
        if (!hasAccess)
        {
            throw new UnauthorizedAccessException($"User {userId} does not have access to warehouse {warehouseId}.");
        }
    }

    internal IReadOnlyList<Warehouse> GetAccessiblePhysicalWarehouses(int userId)
    {
        using var db = _contextFactory();
        var user = db.AppUsers.AsNoTracking().FirstOrDefault(u => u.Id == userId);
        var ids = AuthorizedWarehouseIds(db, user);
        return db.Warehouses.AsNoTracking()
            .Where(w => w.IsActive && ids.Contains(w.Id))
            .OrderBy(w => w.WarehouseCode)
            .ToList();
    }

    public async Task<IReadOnlyList<Warehouse>> GetAccessiblePhysicalWarehousesAsync(int userId, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var authorizedIds = await GetAuthorizedWarehouseIdsAsync(userId, ct);
        if (authorizedIds.Count == 0)
        {
            return Array.Empty<Warehouse>();
        }

        return await db.Warehouses
            .AsNoTracking()
            .Where(w => authorizedIds.Contains(w.Id) && w.IsActive)
            .OrderBy(w => w.WarehouseCode)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Warehouse>> GetAssignablePhysicalWarehousesAsync(CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var physicalKind = WarehouseKind.Physical.ToString();
        return await db.Warehouses
            .AsNoTracking()
            .Where(w => w.IsActive && (w.Kind == physicalKind || w.Kind == null || w.Kind == ""))
            .OrderBy(w => w.WarehouseCode)
            .ToListAsync(ct);
    }

    public async Task<byte[]> GetUserRowVersionAsync(int userId, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var rowVersion = await db.AppUsers
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.RowVersion)
            .FirstOrDefaultAsync(ct);

        return rowVersion ?? Array.Empty<byte>();
    }

    public async Task<(IReadOnlyList<Warehouse> Warehouses, IReadOnlyList<int> AssignedWarehouseIds, byte[] RowVersion)> GetAssignmentSnapshotAsync(int targetUserId, CancellationToken ct = default)
    {
        await using var db = _contextFactory();
        var physicalKind = WarehouseKind.Physical.ToString();

        var targetUser = await db.AppUsers
            .AsNoTracking()
            .Include(u => u.WarehouseAssignments)
            .FirstOrDefaultAsync(u => u.Id == targetUserId, ct)
            ?? throw new InvalidOperationException($"Không tìm thấy người dùng #{targetUserId}.");

        var warehouses = await db.Warehouses
            .AsNoTracking()
            .Where(w => w.IsActive && (w.Kind == physicalKind || w.Kind == null || w.Kind == ""))
            .OrderBy(w => w.WarehouseCode)
            .ToListAsync(ct);

        var assignedIds = targetUser.WarehouseAssignments
            .Where(uw => uw.IsActive)
            .Select(uw => uw.WarehouseId)
            .ToList();

        var rowVersion = targetUser.RowVersion ?? Array.Empty<byte>();

        return (warehouses, assignedIds, rowVersion);
    }

    public Task AssignUserToWarehousesAsync(
        int actorUserId,
        int targetUserId,
        IEnumerable<int> warehouseIds,
        byte[] expectedTargetUserRowVersion,
        Guid? operationId = null,
        CancellationToken ct = default) =>
        _writeExecutor.ExecuteAsync(
            new DatabaseWriteRequest("user-warehouse.assign", operationId ?? Guid.NewGuid()),
            (db, token) => StageAssignUserToWarehousesAsync(db, actorUserId, targetUserId, warehouseIds, expectedTargetUserRowVersion, token),
            cancellationToken: ct);

    private async Task StageAssignUserToWarehousesAsync(
        AppDbContext db,
        int actorUserId,
        int targetUserId,
        IEnumerable<int> warehouseIds,
        byte[] expectedTargetUserRowVersion,
        CancellationToken ct)
    {
        if (expectedTargetUserRowVersion == null || expectedTargetUserRowVersion.Length == 0)
        {
            throw new ArgumentException("Phiên bản dữ liệu (RowVersion) của người dùng là bắt buộc để chống ghi đè dữ liệu.", nameof(expectedTargetUserRowVersion));
        }

        // Use the common fresh-actor policy; retain this service's established denial exception.
        AuthorizationService.RequireFreshActor(db, actorUserId, PermissionAction.ManageUsers,
            () => new UnauthorizedAccessException("Chỉ Quản trị viên đã hoàn tất đổi mật khẩu mới được phân công kho."));

        var targetUser = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == targetUserId, ct);
        if (targetUser == null)
        {
            throw new InvalidOperationException($"Target user {targetUserId} not found.");
        }

        db.Entry(targetUser).Property(u => u.RowVersion).OriginalValue = expectedTargetUserRowVersion;
        db.Entry(targetUser).State = EntityState.Modified;
        targetUser.LastFailedLoginAt = targetUser.LastFailedLoginAt;

        var warehouseIdSet = (warehouseIds ?? Enumerable.Empty<int>()).ToHashSet();

        if (warehouseIdSet.Count > 0)
        {
            var physicalKind = WarehouseKind.Physical.ToString();
            var validPhysicalWarehouses = await db.Warehouses
                .Where(w => warehouseIdSet.Contains(w.Id) && w.IsActive && (w.Kind == physicalKind || w.Kind == null || w.Kind == ""))
                .Select(w => w.Id)
                .ToListAsync(ct);

            if (validPhysicalWarehouses.Count != warehouseIdSet.Count)
            {
                throw new InvalidOperationException("Chỉ có thể phân công người dùng vào các kho vật lý đang hoạt động.");
            }
        }
        var existingAssignments = await db.AppUserWarehouses
            .Where(uw => uw.AppUserId == targetUserId)
            .ToListAsync(ct);

        foreach (var existing in existingAssignments)
        {
            if (warehouseIdSet.Contains(existing.WarehouseId))
            {
                if (!existing.IsActive)
                {
                    existing.IsActive = true;
                    existing.UpdatedBy = actorUserId;
                    existing.UpdatedAt = DateTime.UtcNow;
                }
            }
            else
            {
                if (existing.IsActive)
                {
                    existing.IsActive = false;
                    existing.UpdatedBy = actorUserId;
                    existing.UpdatedAt = DateTime.UtcNow;
                }
            }
        }

        var existingWarehouseIds = existingAssignments.Select(a => a.WarehouseId).ToHashSet();
        foreach (var whId in warehouseIdSet)
        {
            if (!existingWarehouseIds.Contains(whId))
            {
                db.AppUserWarehouses.Add(new AppUserWarehouse
                {
                    AppUserId = targetUserId,
                    WarehouseId = whId,
                    IsActive = true,
                    CreatedBy = actorUserId,
                    CreatedAt = DateTime.UtcNow
                });
            }
        }
    }
}
