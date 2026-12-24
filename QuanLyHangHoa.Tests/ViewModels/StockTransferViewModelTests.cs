using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.ViewModels;
using Xunit;

namespace QuanLyHangHoa.Tests.ViewModels;

public sealed class StockTransferViewModelTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public StockTransferViewModelTests()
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

    private async Task SeedDataAsync()
    {
        using var db = CreateContext();
        var admin = new AppUser { Id = 1, Username = "admin", FullName = "Admin", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = "h" };
        var staffSource = new AppUser { Id = 2, Username = "staffSrc", FullName = "Staff Src", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };
        var staffDest = new AppUser { Id = 3, Username = "staffDest", FullName = "Staff Dest", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };

        var wh1 = new Warehouse { Id = 1, WarehouseCode = "WH1", DisplayName = "Kho 1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var wh2 = new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "Kho 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var transitWh = new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "Hàng đang chuyển", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };

        var unit = new Unit { Id = 1, UnitCode = "CAI", DisplayName = "Cái", IsActive = true };
        var category = new Category { Id = 1, CategoryCode = "CAT1", DisplayName = "Cat 1", IsActive = true };
        var brand = new Brand { Id = 1, BrandCode = "BR1", DisplayName = "Brand 1", IsActive = true };

        var product = new Product
        {
            Id = 10,
            ProductCode = "P1",
            DisplayName = "Product 1",
            CategoryId = 1,
            BrandId = 1,
            DefaultUnitId = 1,
            DefaultPrice = 100m,
            IsSerialTracked = false,
            IsActive = true
        };

        var balanceWh1 = new StockBalance { WarehouseId = 1, ProductId = 10, OnHandQuantity = 10m, AvailableQuantity = 10m, ReservedQuantity = 0m };
        var balanceTransit = new StockBalance { WarehouseId = 99, ProductId = 10, OnHandQuantity = 0m, AvailableQuantity = 0m, ReservedQuantity = 0m };
        var balanceWh2 = new StockBalance { WarehouseId = 2, ProductId = 10, OnHandQuantity = 0m, AvailableQuantity = 0m, ReservedQuantity = 0m };

        var staffWh1Assignment = new AppUserWarehouse { AppUserId = 2, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };
        var staffWh2Assignment = new AppUserWarehouse { AppUserId = 3, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };

        db.AppUsers.AddRange(admin, staffSource, staffDest);
        db.Warehouses.AddRange(wh1, wh2, transitWh);
        db.Units.Add(unit);
        db.Categories.Add(category);
        db.Brands.Add(brand);
        db.Products.Add(product);
        db.StockBalances.AddRange(balanceWh1, balanceTransit, balanceWh2);
        db.AppUserWarehouses.AddRange(staffWh1Assignment, staffWh2Assignment);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ViewModel_loads_scoped_warehouses_for_warehouse_staff()
    {
        await SeedDataAsync();

        var staffSrc = new AppUser { Id = 2, Username = "staffSrc", FullName = "Staff Src", RoleCode = "Nhân viên kho", IsActive = true };
        var vm = new StockTransferViewModel(staffSrc, CreateContext);

        Assert.Single(vm.AvailableWarehouses);
        Assert.Equal("WH1", vm.AvailableWarehouses[0].WarehouseCode);
    }

    [Fact]
    public async Task ViewModel_loads_all_physical_warehouses_for_admin()
    {
        await SeedDataAsync();

        var admin = new AppUser { Id = 1, Username = "admin", FullName = "Admin", RoleCode = "Quản trị viên", IsActive = true };
        var vm = new StockTransferViewModel(admin, CreateContext);

        Assert.Equal(2, vm.AvailableWarehouses.Count);
        Assert.DoesNotContain(vm.AvailableWarehouses, w => w.Kind == WarehouseKind.InTransit.ToString());
    }
}