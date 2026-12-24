using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using Xunit;

namespace QuanLyHangHoa.Tests.Inventory;

public sealed class StockTransferDispatchPostingTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public StockTransferDispatchPostingTests()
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

    private async Task SeedBaseDataAsync()
    {
        using var db = CreateContext();
        var admin = new AppUser { Id = 1, Username = "admin", FullName = "Admin", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("admin123") };
        var staffSource = new AppUser { Id = 2, Username = "staffSrc", FullName = "Staff Src", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("staff123") };
        var staffOther = new AppUser { Id = 3, Username = "staffOth", FullName = "Staff Other", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("staff123") };

        var wh1 = new Warehouse { Id = 1, WarehouseCode = "WH1", DisplayName = "Kho 1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var wh2 = new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "Kho 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var transitWh = new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "Hàng đang chuyển", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };

        var unit = new Unit { Id = 1, UnitCode = "CAI", DisplayName = "Cái", IsActive = true };
        var category = new Category { Id = 1, CategoryCode = "CAT1", DisplayName = "Cat 1", IsActive = true };
        var brand = new Brand { Id = 1, BrandCode = "BR1", DisplayName = "Brand 1", IsActive = true };

        var product = new Product
        {
            Id = 10,
            ProductCode = "LAPTOP",
            DisplayName = "Laptop Gaming",
            CategoryId = 1,
            BrandId = 1,
            DefaultUnitId = 1,
            DefaultPrice = 1000m,
            IsSerialTracked = true,
            IsActive = true
        };

        var serial1 = new ProductSerial { Id = 101, ProductId = 10, SerialNumber = "SN-001", CurrentStatus = SerialStatus.Reserved.ToString(), CurrentWarehouseId = 1 };
        var serial2 = new ProductSerial { Id = 102, ProductId = 10, SerialNumber = "SN-002", CurrentStatus = SerialStatus.Reserved.ToString(), CurrentWarehouseId = 1 };

        var balanceWh1 = new StockBalance { WarehouseId = 1, ProductId = 10, OnHandQuantity = 2m, AvailableQuantity = 0m, ReservedQuantity = 2m };
        var balanceTransit = new StockBalance { WarehouseId = 99, ProductId = 10, OnHandQuantity = 0m, AvailableQuantity = 0m, ReservedQuantity = 0m };

        var staffWh1Assignment = new AppUserWarehouse { AppUserId = 2, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };

        db.AppUsers.AddRange(admin, staffSource, staffOther);
        db.Warehouses.AddRange(wh1, wh2, transitWh);
        db.Units.Add(unit);
        db.Categories.Add(category);
        db.Brands.Add(brand);
        db.Products.Add(product);
        db.ProductSerials.AddRange(serial1, serial2);
        db.StockBalances.AddRange(balanceWh1, balanceTransit);
        db.AppUserWarehouses.Add(staffWh1Assignment);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Handover_and_AcceptCarrier_moves_stock_and_serials_to_intransit_and_records_ledgers()
    {
        await SeedBaseDataAsync();

        int transferId;
        byte[] rowVersion;

        using (var db = CreateContext())
        {
            var transfer = new StockTransfer
            {
                DocumentCode = "ST-2026-001",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.Approved.ToString(),
                TransporterUserId = 2,
                TransporterPhone = "0901234567",
                ExpectedArrivalAt = DateTime.UtcNow.AddDays(1),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 2,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine>
                {
                    new()
                    {
                        ProductId = 10,
                        UnitId = 1,
                        Quantity = 2m,
                        BaseQuantity = 2m,
                        SerialSelections = new List<StockTransferLineSerial>
                        {
                            new() { ProductSerialId = 101 },
                            new() { ProductSerialId = 102 }
                        }
                    }
                }
            };
            db.StockTransfers.Add(transfer);
            await db.SaveChangesAsync();
            transferId = transfer.Id;
            rowVersion = transfer.RowVersion;
        }

        var transferService = new StockTransferService(CreateContext);

        var handoverRowVersion = await transferService.ConfirmSourceHandoverAsync(transferId, rowVersion, userId: 2, operationId: Guid.NewGuid());
        await transferService.AcceptCarrierAsync(transferId, handoverRowVersion, handoverUserId: 2, "staffSrc", "staff123", operationId: Guid.NewGuid());

        using (var db = CreateContext())
        {
            var updatedTransfer = await db.StockTransfers.Include(t => t.Lines).FirstAsync(t => t.Id == transferId);
            Assert.Equal(StockTransferStatus.InTransit.ToString(), updatedTransfer.Status);
            Assert.Equal(2, updatedTransfer.SourceHandedOverBy);
            Assert.NotNull(updatedTransfer.SourceHandedOverAt);

            // Verify balances
            var srcBalance = await db.StockBalances.FirstAsync(b => b.WarehouseId == 1 && b.ProductId == 10);
            var transitBalance = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);

            Assert.Equal(0m, srcBalance.OnHandQuantity);
            Assert.Equal(0m, srcBalance.AvailableQuantity);
            Assert.Equal(2m, transitBalance.OnHandQuantity);
            Assert.Equal(0m, transitBalance.AvailableQuantity); // In-transit stock must NEVER be available

            // Verify Serials
            var s1 = await db.ProductSerials.FirstAsync(s => s.Id == 101);
            var s2 = await db.ProductSerials.FirstAsync(s => s.Id == 102);
            Assert.Equal(SerialStatus.InTransit.ToString(), s1.CurrentStatus);
            Assert.Equal(99, s1.CurrentWarehouseId);
            Assert.Equal(SerialStatus.InTransit.ToString(), s2.CurrentStatus);
            Assert.Equal(99, s2.CurrentWarehouseId);

            // Verify Ledgers
            var ledgers = await db.StockLedgers.Where(l => l.SourceDocumentId == transferId).ToListAsync();
            Assert.Equal(2, ledgers.Count);
            Assert.Contains(ledgers, l => l.WarehouseId == 1 && l.Quantity == 2m && l.MovementType == "Out");
            Assert.Contains(ledgers, l => l.WarehouseId == 99 && l.Quantity == 2m && l.MovementType == "In");

            // Verify Audit
            var audit = await db.AuditLogs.FirstOrDefaultAsync(a => a.EntityName == "StockTransfer" && a.EntityId == transferId && a.ActionCode == "ConfirmSourceHandover");
            Assert.NotNull(audit);
        }
    }

    [Fact]
    public async Task Handover_throws_when_actor_lacks_source_warehouse_access()
    {
        await SeedBaseDataAsync();

        int transferId;
        byte[] rowVersion;

        using (var db = CreateContext())
        {
            var transfer = new StockTransfer
            {
                DocumentCode = "ST-2026-002",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.Approved.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine>
                {
                    new()
                    {
                        ProductId = 10,
                        UnitId = 1,
                        Quantity = 1m,
                        BaseQuantity = 1m,
                        SerialSelections = new List<StockTransferLineSerial>
                        {
                            new() { ProductSerialId = 101 }
                        }
                    }
                }
            };
            db.StockTransfers.Add(transfer);
            await db.SaveChangesAsync();
            transferId = transfer.Id;
            rowVersion = transfer.RowVersion;
        }

        var transferService = new StockTransferService(CreateContext);

        // User 3 is staffOther without access to WH 1
        var ex = await Assert.ThrowsAsync<InventoryDomainException>(async () =>
        {
            await transferService.ConfirmSourceHandoverAsync(transferId, rowVersion, userId: 3, operationId: Guid.NewGuid());
        });
        Assert.Contains("không được phân quyền", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InTransit_balance_must_always_have_zero_available_quantity()
    {
        await SeedBaseDataAsync();

        int transferId;
        byte[] rowVersion;

        using (var db = CreateContext())
        {
            var transfer = new StockTransfer
            {
                DocumentCode = "ST-2026-INV",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.Approved.ToString(),
                TransferDate = DateTime.UtcNow,
                TransporterUserId = 2,
                TransporterPhone = "0901234567",
                ExpectedArrivalAt = DateTime.UtcNow.AddDays(1),
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine>
                {
                    new()
                    {
                        ProductId = 10,
                        UnitId = 1,
                        Quantity = 2m,
                        BaseQuantity = 2m,
                        SerialSelections = new List<StockTransferLineSerial>
                        {
                            new() { ProductSerialId = 101 },
                            new() { ProductSerialId = 102 }
                        }
                    }
                }
            };
            db.StockTransfers.Add(transfer);
            await db.SaveChangesAsync();
            transferId = transfer.Id;
            rowVersion = transfer.RowVersion;
        }

        var transferService = new StockTransferService(CreateContext);
        var handoverRowVersion = await transferService.ConfirmSourceHandoverAsync(transferId, rowVersion, userId: 2, operationId: Guid.NewGuid());
        await transferService.AcceptCarrierAsync(transferId, handoverRowVersion, handoverUserId: 2, "staffSrc", "staff123", operationId: Guid.NewGuid());

        using (var db = CreateContext())
        {
            var transitBalance = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);
            Assert.Equal(0m, transitBalance.AvailableQuantity);
            Assert.True(transitBalance.OnHandQuantity > 0);
        }
    }

    [Fact]
    public void PostStockTransferDispatch_rejects_fractional_quantity_for_serial_item()
    {
        var uow = new InMemoryInventoryStore();
        uow.Products[1] = new ProductSnapshot(1, true);
        uow.Balances[(1, 1)] = new StockBalanceSnapshot(1, 1, 10m, 5m, 5m);
        var posting = new InventoryPostingService(uow, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var cmd = new PostStockTransferDispatchCommand(
            100,
            1,
            99,
            new[] { new PostStockTransferDispatchLineCommand(1, 1.5m, new[] { "SN1" }) },
            1);

        var ex = Assert.Throws<InventoryDomainException>(() => posting.PostStockTransferDispatch(cmd));
        Assert.Contains("quản lý theo serial yêu cầu số lượng nguyên", ex.Message);
    }

    [Fact]
    public void PostStockTransferDispatch_rejects_serial_for_non_serial_product()
    {
        var uow = new InMemoryInventoryStore();
        uow.Products[2] = new ProductSnapshot(2, false);
        uow.Balances[(2, 1)] = new StockBalanceSnapshot(2, 1, 10m, 5m, 5m);
        var posting = new InventoryPostingService(uow, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var cmd = new PostStockTransferDispatchCommand(
            100,
            1,
            99,
            new[] { new PostStockTransferDispatchLineCommand(2, 1m, new[] { "SN1" }) },
            1);

        var ex = Assert.Throws<InventoryDomainException>(() => posting.PostStockTransferDispatch(cmd));
        Assert.Contains("không quản lý serial không được truyền danh sách serial", ex.Message);
    }
}