using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using Xunit;

namespace QuanLyHangHoa.Tests.Services;

public sealed class UserWarehouseScopeServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public UserWarehouseScopeServiceTests()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        using var db = CreateContext();
        db.Database.EnsureCreated();
    }

    private AppDbContext CreateContext() => new(_options);

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task Admin_has_wildcard_access_while_unassigned_Manager_is_fail_closed()
    {
        using (var db = CreateContext())
        {
            var admin = new AppUser { Username = "admin", FullName = "Admin User", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = "hash" };
            var manager = new AppUser { Username = "mgr", FullName = "Manager User", RoleCode = "Quản lý", IsActive = true, PasswordHash = "hash" };
            var wh1 = new Warehouse { WarehouseCode = "KHO1", DisplayName = "Kho 1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { WarehouseCode = "KHO2", DisplayName = "Kho 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var whInactive = new Warehouse { WarehouseCode = "KHO_INACTIVE", DisplayName = "Kho cu", Kind = WarehouseKind.Physical.ToString(), IsActive = false };
            var transit = new Warehouse { WarehouseCode = "TRANSIT", DisplayName = "Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };

            db.AppUsers.AddRange(admin, manager);
            db.Warehouses.AddRange(wh1, wh2, whInactive, transit);
            await db.SaveChangesAsync();
        }

        var service = new UserWarehouseScopeService(CreateContext);

        using (var db = CreateContext())
        {
            var admin = await db.AppUsers.FirstAsync(u => u.Username == "admin");
            var manager = await db.AppUsers.FirstAsync(u => u.Username == "mgr");

            var adminWarehouses = await service.GetAuthorizedWarehouseIdsAsync(admin.Id);
            var managerWarehouses = await service.GetAuthorizedWarehouseIdsAsync(manager.Id);

            Assert.Equal(2, adminWarehouses.Count);
            Assert.Empty(managerWarehouses); // Fail-closed!
        }
    }

    [Fact]
    public async Task Staff_is_restricted_to_assigned_warehouses()
    {
        int staffId, wh1Id, wh2Id;
        using (var db = CreateContext())
        {
            var admin = new AppUser { Username = "admin2", FullName = "Admin Two", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = "hash" };
            var staff = new AppUser { Username = "staff1", FullName = "Staff One", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            var wh1 = new Warehouse { WarehouseCode = "K1", DisplayName = "Kho 1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { WarehouseCode = "K2", DisplayName = "Kho 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };

            db.AppUsers.AddRange(admin, staff);
            db.Warehouses.AddRange(wh1, wh2);
            await db.SaveChangesAsync();

            staffId = staff.Id;
            wh1Id = wh1.Id;
            wh2Id = wh2.Id;

            db.AppUserWarehouses.Add(new AppUserWarehouse
            {
                AppUserId = staffId,
                WarehouseId = wh1Id,
                IsActive = true,
                CreatedBy = admin.Id,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var service = new UserWarehouseScopeService(CreateContext);

        var authorizedIds = await service.GetAuthorizedWarehouseIdsAsync(staffId);
        Assert.Single(authorizedIds);
        Assert.Contains(wh1Id, authorizedIds);
        Assert.DoesNotContain(wh2Id, authorizedIds);

        Assert.True(await service.HasAccessToWarehouseAsync(staffId, wh1Id));
        Assert.False(await service.HasAccessToWarehouseAsync(staffId, wh2Id));
    }

    [Fact]
    public async Task Admin_can_assign_and_unassign_user_warehouses()
    {
        int adminId, staffId, wh1Id, wh2Id;
        byte[] rowVersion;
        using (var db = CreateContext())
        {
            var admin = new AppUser { Username = "admin3", FullName = "Admin Three", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = "hash" };
            var staff = new AppUser { Username = "staff2", FullName = "Staff Two", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            var wh1 = new Warehouse { WarehouseCode = "WH1", DisplayName = "Warehouse 1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { WarehouseCode = "WH2", DisplayName = "Warehouse 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };

            db.AppUsers.AddRange(admin, staff);
            db.Warehouses.AddRange(wh1, wh2);
            await db.SaveChangesAsync();

            adminId = admin.Id;
            staffId = staff.Id;
            wh1Id = wh1.Id;
            wh2Id = wh2.Id;
            rowVersion = staff.RowVersion;
        }

        var service = new UserWarehouseScopeService(CreateContext);

        // Assign WH1 and WH2
        await service.AssignUserToWarehousesAsync(adminId, staffId, [wh1Id, wh2Id], rowVersion);
        var assigned1 = await service.GetAuthorizedWarehouseIdsAsync(staffId);
        Assert.Equal(2, assigned1.Count);

        // Fetch fresh rowVersion for next update
        var freshRowVersion = await service.GetUserRowVersionAsync(staffId);

        // Unassign WH1, keep only WH2
        await service.AssignUserToWarehousesAsync(adminId, staffId, [wh2Id], freshRowVersion);
        var assigned2 = await service.GetAuthorizedWarehouseIdsAsync(staffId);
        Assert.Single(assigned2);
        Assert.Contains(wh2Id, assigned2);
    }

    [Fact]
    public async Task Assignment_requires_completed_password_change_and_leaves_existing_state_unchanged()
    {
        int adminId, staffId, previousId, nextId;
        byte[] expected;
        using (var db = CreateContext())
        {
            var admin = new AppUser { Username = "qa_admin", FullName = "QA Admin", RoleCode = "Quản trị viên", PasswordHash = "test-only", IsActive = true, MustChangePassword = true };
            var staff = new AppUser { Username = "qa_staff", FullName = "QA Staff", RoleCode = "Nhân viên kho", PasswordHash = "test-only", IsActive = true };
            var a = new Warehouse { WarehouseCode = "A", DisplayName = "Warehouse A", Kind = "Physical", IsActive = true };
            var b = new Warehouse { WarehouseCode = "B", DisplayName = "Warehouse B", Kind = "Physical", IsActive = true };
            db.AppUsers.AddRange(admin, staff);
            db.Warehouses.AddRange(a, b);
            await db.SaveChangesAsync();
            adminId = admin.Id; staffId = staff.Id; previousId = a.Id; nextId = b.Id;
            db.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = staff.Id, WarehouseId = a.Id, IsActive = true, CreatedBy = admin.Id, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            expected = staff.RowVersion.ToArray();
        }
        var service = new UserWarehouseScopeService(CreateContext);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.AssignUserToWarehousesAsync(adminId, staffId, [nextId], expected));
        using var verify = CreateContext();
        var unchanged = Assert.Single(verify.AppUserWarehouses.Where(a => a.AppUserId == staffId));
        Assert.True(unchanged.IsActive);
        Assert.Equal(previousId, unchanged.WarehouseId);
        Assert.Equal(expected, verify.AppUsers.Single(u => u.Id == staffId).RowVersion);
        Assert.Empty(verify.AuditLogs);
    }

    [Fact]
    public async Task Manager_and_Staff_cannot_assign_warehouses_or_self_assign()
    {
        int managerId, staffId, wh1Id;
        byte[] staffRowVersion, managerRowVersion;
        using (var db = CreateContext())
        {
            var manager = new AppUser { Username = "mgr_sec", FullName = "Manager Sec", RoleCode = "Quản lý", IsActive = true, PasswordHash = "hash" };
            var staff = new AppUser { Username = "staff_sec", FullName = "Staff Sec", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            var wh1 = new Warehouse { WarehouseCode = "WH_SEC", DisplayName = "Warehouse Sec", Kind = WarehouseKind.Physical.ToString(), IsActive = true };

            db.AppUsers.AddRange(manager, staff);
            db.Warehouses.Add(wh1);
            await db.SaveChangesAsync();

            managerId = manager.Id;
            staffId = staff.Id;
            wh1Id = wh1.Id;
            staffRowVersion = staff.RowVersion;
            managerRowVersion = manager.RowVersion;
        }

        var service = new UserWarehouseScopeService(CreateContext);

        // 1. Manager attempts to assign to staff -> UnauthorizedAccessException
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.AssignUserToWarehousesAsync(actorUserId: managerId, targetUserId: staffId, warehouseIds: [wh1Id], expectedTargetUserRowVersion: staffRowVersion));

        // 2. Manager attempts self-assignment -> UnauthorizedAccessException
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.AssignUserToWarehousesAsync(actorUserId: managerId, targetUserId: managerId, warehouseIds: [wh1Id], expectedTargetUserRowVersion: managerRowVersion));

        // 3. Staff attempts self-assignment -> UnauthorizedAccessException
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.AssignUserToWarehousesAsync(actorUserId: staffId, targetUserId: staffId, warehouseIds: [wh1Id], expectedTargetUserRowVersion: staffRowVersion));
    }

    [Fact]
    public async Task AssignUserToWarehouses_with_stale_rowversion_throws_conflict()
    {
        int adminId, staffId, wh1Id, wh2Id;
        byte[] staleRowVersion;

        using (var db = CreateContext())
        {
            var admin = new AppUser { Username = "admin_cnc", FullName = "Admin Cnc", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = "hash" };
            var staff = new AppUser { Username = "staff_cnc", FullName = "Staff Cnc", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            var wh1 = new Warehouse { WarehouseCode = "WH_C1", DisplayName = "Warehouse C1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { WarehouseCode = "WH_C2", DisplayName = "Warehouse C2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };

            db.AppUsers.AddRange(admin, staff);
            db.Warehouses.AddRange(wh1, wh2);
            await db.SaveChangesAsync();

            adminId = admin.Id;
            staffId = staff.Id;
            wh1Id = wh1.Id;
            wh2Id = wh2.Id;
            staleRowVersion = staff.RowVersion;
        }

        var service = new UserWarehouseScopeService(CreateContext);

        // 1. First admin updates assignment -> rowversion changes
        await service.AssignUserToWarehousesAsync(adminId, staffId, [wh1Id], staleRowVersion);

        // 2. Second admin tries to update with old staleRowVersion -> DatabaseWriteConflictException
        await Assert.ThrowsAsync<DatabaseWriteConflictException>(() =>
            service.AssignUserToWarehousesAsync(adminId, staffId, [wh2Id], staleRowVersion));
    }

    [Fact]
    public async Task AssignUserToWarehouses_throws_when_rowversion_is_missing_or_empty()
    {
        int adminId, staffId, wh1Id;

        using (var db = CreateContext())
        {
            var admin = new AppUser { Username = "admin_miss", FullName = "Admin Miss", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = "hash" };
            var staff = new AppUser { Username = "staff_miss", FullName = "Staff Miss", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            var wh1 = new Warehouse { WarehouseCode = "WH_M1", DisplayName = "Warehouse M1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };

            db.AppUsers.AddRange(admin, staff);
            db.Warehouses.Add(wh1);
            await db.SaveChangesAsync();

            adminId = admin.Id;
            staffId = staff.Id;
            wh1Id = wh1.Id;
        }

        var service = new UserWarehouseScopeService(CreateContext);

        // Null token -> ArgumentException
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.AssignUserToWarehousesAsync(adminId, staffId, [wh1Id], expectedTargetUserRowVersion: null!));

        // Empty token -> ArgumentException
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.AssignUserToWarehousesAsync(adminId, staffId, [wh1Id], expectedTargetUserRowVersion: Array.Empty<byte>()));
    }

    [Fact]
    public async Task GetAssignmentSnapshot_returns_all_active_physical_warehouses_assignments_and_rowversion()
    {
        int staffId, wh1Id, wh2Id;

        using (var db = CreateContext())
        {
            var staff = new AppUser { Username = "staff_snap", FullName = "Staff Snap", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            var wh1 = new Warehouse { WarehouseCode = "WH_S1", DisplayName = "Warehouse S1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { WarehouseCode = "WH_S2", DisplayName = "Warehouse S2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var whTransit = new Warehouse { WarehouseCode = "SYS_TRANSIT", DisplayName = "Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };

            db.AppUsers.Add(staff);
            db.Warehouses.AddRange(wh1, wh2, whTransit);
            await db.SaveChangesAsync();

            staffId = staff.Id;
            wh1Id = wh1.Id;
            wh2Id = wh2.Id;

            db.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = staffId, WarehouseId = wh1Id, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        var service = new UserWarehouseScopeService(CreateContext);
        var snapshot = await service.GetAssignmentSnapshotAsync(staffId);

        Assert.Equal(2, snapshot.Warehouses.Count); // only physical warehouses
        Assert.Contains(snapshot.Warehouses, w => w.Id == wh1Id);
        Assert.Contains(snapshot.Warehouses, w => w.Id == wh2Id);
        Assert.DoesNotContain(snapshot.Warehouses, w => w.Kind == WarehouseKind.InTransit.ToString());

        Assert.Single(snapshot.AssignedWarehouseIds);
        Assert.Equal(wh1Id, snapshot.AssignedWarehouseIds[0]);

        Assert.NotNull(snapshot.RowVersion);
        Assert.True(snapshot.RowVersion.Length > 0);
    }
}