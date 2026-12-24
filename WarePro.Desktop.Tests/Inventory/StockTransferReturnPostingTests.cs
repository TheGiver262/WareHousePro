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
using QuanLyHangHoa.Tests.Helpers;
using Xunit;

namespace QuanLyHangHoa.Tests.Inventory;

public sealed class StockTransferReturnPostingTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public StockTransferReturnPostingTests()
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
            ProductCode = "MOUSE",
            DisplayName = "Chuot Gaming",
            CategoryId = 1,
            BrandId = 1,
            DefaultUnitId = 1,
            DefaultPrice = 50m,
            IsSerialTracked = true,
            IsActive = true
        };

        var serial1 = new ProductSerial { Id = 401, ProductId = 10, SerialNumber = "SN-R01", CurrentStatus = SerialStatus.InTransit.ToString(), CurrentWarehouseId = 99 };

        var balanceTransit = new StockBalance { WarehouseId = 99, ProductId = 10, OnHandQuantity = 1m, AvailableQuantity = 0m, ReservedQuantity = 0m };
        var balanceWh1 = new StockBalance { WarehouseId = 1, ProductId = 10, OnHandQuantity = 0m, AvailableQuantity = 0m, ReservedQuantity = 0m };

        var staffWh1Assignment = new AppUserWarehouse { AppUserId = 2, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };
        var staffWh2Assignment = new AppUserWarehouse { AppUserId = 3, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };

        db.AppUsers.AddRange(admin, staffSource, staffDest);
        db.Warehouses.AddRange(wh1, wh2, transitWh);
        db.Units.Add(unit);
        db.Categories.Add(category);
        db.Brands.Add(brand);
        db.Products.Add(product);
        db.ProductSerials.Add(serial1);
        db.StockBalances.AddRange(balanceTransit, balanceWh1);
        db.AppUserWarehouses.AddRange(staffWh1Assignment, staffWh2Assignment);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task InitiateReturn_and_ReceiveReturn_returns_goods_to_source_warehouse()
    {
        await SeedDataAsync();

        int transferId, lineId, lineSerialId;
        byte[] rowVersion;

        using (var db = CreateContext())
        {
            var transfer = new StockTransfer
            {
                DocumentCode = "ST-RET-001",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 2,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine>
                {
                    new()
                    {
                        ProductId = 10,
                        UnitId = 1,
                        Quantity = 1m,
                        BaseQuantity = 1m
                    }
                }
            };
            db.StockTransfers.Add(transfer);
            await db.SaveChangesAsync();
            transferId = transfer.Id;
            lineId = transfer.Lines.First().Id;
            rowVersion = transfer.RowVersion;

            var stl = new StockTransferLineSerial { StockTransferLineId = lineId, ProductSerialId = 401 };
            db.StockTransferLineSerials.Add(stl);
            await db.SaveChangesAsync();
            lineSerialId = stl.Id;
        }

        var scopeService = new UserWarehouseScopeService(CreateContext);
        var transferService = new StockTransferService(CreateContext);

        // 1. Initiate return from destination or transporter
        var retRowVersion = await transferService.InitiateReturnAsync(transferId, rowVersion, userId: 3, reason: "Kho dich tu choi nhan do qua tai", operationId: Guid.NewGuid());

        using (var db = CreateContext())
        {
            var transfer = await db.StockTransfers.FirstAsync(t => t.Id == transferId);
            Assert.Equal(StockTransferStatus.Returning.ToString(), transfer.Status);
        }

        // 2. Source warehouse receives return
        await transferService.ReceiveReturnAsync(transferId, retRowVersion, userId: 2, operationId: Guid.NewGuid());

        using (var db = CreateContext())
        {
            var transfer = await db.StockTransfers.FirstAsync(t => t.Id == transferId);
            Assert.Equal(StockTransferStatus.Returned.ToString(), transfer.Status);
            Assert.NotNull(transfer.ReturnedAt);
            Assert.Equal(2, transfer.ReturnedBy);

            var transitBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);
            var wh1Bal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 1 && b.ProductId == 10);

            Assert.Equal(0m, transitBal.OnHandQuantity);
            Assert.Equal(1m, wh1Bal.OnHandQuantity);
            Assert.Equal(1m, wh1Bal.AvailableQuantity);

            var s1 = await db.ProductSerials.FirstAsync(s => s.Id == 401);
            Assert.Equal(SerialStatus.InStock.ToString(), s1.CurrentStatus);
            Assert.Equal(1, s1.CurrentWarehouseId);

            var ledgers = await db.StockLedgers.Where(l => l.SourceDocumentId == transferId && l.SourceDocumentType == "StockTransfer_Return").ToListAsync();
            Assert.Equal(2, ledgers.Count);
            Assert.Contains(ledgers, l => l.WarehouseId == 99 && l.MovementType == "Out" && l.Quantity == 1m);
            Assert.Contains(ledgers, l => l.WarehouseId == 1 && l.MovementType == "In" && l.Quantity == 1m);
        }
    }

    [Fact]
    public void PostStockTransferReturn_rejects_mismatched_serial_count_and_mutates_nothing()
    {
        var store = new InMemoryInventoryStore();
        store.Products[10] = new ProductSnapshot(10, IsSerialTracked: true);
        store.Balances[(10, 99)] = new StockBalanceSnapshot(10, 99, OnHandQuantity: 5m, AvailableQuantity: 0m, ReservedQuantity: 0m);
        store.Balances[(10, 1)] = new StockBalanceSnapshot(10, 1, OnHandQuantity: 1m, AvailableQuantity: 1m, ReservedQuantity: 0m);
        store.Serials["SN-R01"] = new ProductSerialSnapshot("SN-R01", 10, 99, SerialStatus.InTransit, StockTransferLineId: 100);

        var postingService = new InventoryPostingService(store, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var command = new PostStockTransferReturnCommand(
            DocumentId: 501,
            InTransitWarehouseId: 99,
            SourceWarehouseId: 1,
            Lines: new[]
            {
                new PostStockTransferReturnLineCommand(
                    ProductId: 10,
                    Quantity: 2m, // Requires 2 serials!
                    SerialNumbers: new[] { "SN-R01" } // Malformed: only 1 serial provided
                )
            },
            PostedByUserId: 2
        );

        var ex = Assert.Throws<InventoryDomainException>(() =>
            postingService.PostStockTransferReturn(command));

        Assert.Contains("Số lượng serial không khớp với số lượng hoàn hàng", ex.Message);

        // Prove nothing was mutated:
        // 1. InTransit balance unchanged
        var inTransit = store.Balances[(10, 99)];
        Assert.Equal(5m, inTransit.OnHandQuantity);
        Assert.Equal(0m, inTransit.AvailableQuantity);

        // 2. Source balance unchanged
        var source = store.Balances[(10, 1)];
        Assert.Equal(1m, source.OnHandQuantity);
        Assert.Equal(1m, source.AvailableQuantity);

        // 3. Serial status unchanged
        var serial = store.Serials["SN-R01"];
        Assert.Equal(SerialStatus.InTransit, serial.Status);
        Assert.Equal(99, serial.CurrentWarehouseId);

        // 4. Zero ledgers added
        Assert.Empty(store.Ledgers);
    }

    [Fact]
    public void PostStockTransferReturn_rejects_fractional_quantity_for_serial_tracked_item()
    {
        var store = new InMemoryInventoryStore();
        store.Products[10] = new ProductSnapshot(10, IsSerialTracked: true);
        var postingService = new InventoryPostingService(store, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var command = new PostStockTransferReturnCommand(
            DocumentId: 502,
            InTransitWarehouseId: 99,
            SourceWarehouseId: 1,
            Lines: new[]
            {
                new PostStockTransferReturnLineCommand(
                    ProductId: 10,
                    Quantity: 1.5m,
                    SerialNumbers: new[] { "SN-R01" }
                )
            },
            PostedByUserId: 2
        );

        var ex = Assert.Throws<InventoryDomainException>(() =>
            postingService.PostStockTransferReturn(command));

        Assert.Contains("quản lý theo serial yêu cầu số lượng nguyên", ex.Message);
    }

    private async Task<(int TransferId, byte[] RetRowVersion)> SetupReturningTransferAsync(int lineCount, string prefix)
    {
        using var db = CreateContext();
        var transfer = new StockTransfer
        {
            DocumentCode = $"ST-RET-{prefix}-{lineCount}",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            Status = StockTransferStatus.InTransit.ToString(),
            TransferDate = DateTime.UtcNow,
            CreatedBy = 2,
            CreatedAt = DateTime.UtcNow
        };

        // Avoid randomized string hashes (negative or colliding fixture IDs).
        var lastProductId = await db.Products.MaxAsync(product => product.Id);
        for (int i = 1; i <= lineCount; i++)
        {
            int pid = checked(lastProductId + i);
            var prod = new Product
            {
                Id = pid,
                ProductCode = $"PROD-RET-{prefix}-{i}",
                DisplayName = $"Product Return {prefix} {i}",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                DefaultPrice = 100m,
                IsSerialTracked = true,
                IsActive = true
            };
            db.Products.Add(prod);

            var sn = $"SN-RET-{prefix}-{i}";
            var serial = new ProductSerial
            {
                ProductId = pid,
                SerialNumber = sn,
                CurrentStatus = SerialStatus.InTransit.ToString(),
                CurrentWarehouseId = 99
            };
            db.ProductSerials.Add(serial);

            db.StockBalances.Add(new StockBalance
            {
                WarehouseId = 99,
                ProductId = pid,
                OnHandQuantity = 10m,
                AvailableQuantity = 0m,
                ReservedQuantity = 0m
            });
            db.StockBalances.Add(new StockBalance
            {
                WarehouseId = 1,
                ProductId = pid,
                OnHandQuantity = 0m,
                AvailableQuantity = 0m,
                ReservedQuantity = 0m
            });

            var tLine = new StockTransferLine
            {
                ProductId = pid,
                UnitId = 1,
                Quantity = 1m,
                BaseQuantity = 1m
            };
            var tLineSerial = new StockTransferLineSerial
            {
                ProductSerial = serial
            };
            tLine.SerialSelections.Add(tLineSerial);
            transfer.Lines.Add(tLine);
        }

        db.StockTransfers.Add(transfer);
        await db.SaveChangesAsync();

        var transferService = new StockTransferService(CreateContext);
        var retRowVersion = await transferService.InitiateReturnAsync(
            transfer.Id,
            transfer.RowVersion,
            userId: 3,
            reason: "Return all items",
            operationId: Guid.NewGuid()
        );

        return (transfer.Id, retRowVersion);
    }

    [Fact]
    public async Task ReceiveReturnAsync_query_count_does_not_scale_with_transfer_lines_count()
    {
        await SeedDataAsync();

        var (tId1, retRv1) = await SetupReturningTransferAsync(1, "R1");
        var (tId3, retRv3) = await SetupReturningTransferAsync(3, "R3");

        var counter1 = new SelectCommandCounter();
        var service1 = new StockTransferService(() => DatabaseHelper.CreateContext(_connection, counter1));
        await service1.ReceiveReturnAsync(tId1, retRv1, userId: 2, operationId: Guid.NewGuid());
        int queriesFor1Line = counter1.Count;

        var counter3 = new SelectCommandCounter();
        var service3 = new StockTransferService(() => DatabaseHelper.CreateContext(_connection, counter3));
        await service3.ReceiveReturnAsync(tId3, retRv3, userId: 2, operationId: Guid.NewGuid());
        int queriesFor3Lines = counter3.Count;

        Assert.Equal(queriesFor1Line, queriesFor3Lines);
    }

    [Fact]
    public async Task ReceiveReturnAsync_idempotent_replay_does_not_double_mutate()
    {
        await SeedDataAsync();

        var (transferId, retRv) = await SetupReturningTransferAsync(1, "REPLAY-RET");
        var opId = Guid.NewGuid();
        var service = new StockTransferService(CreateContext);

        // First receive return
        var firstResultRv = await service.ReceiveReturnAsync(transferId, retRv, userId: 2, operationId: opId);
        Assert.NotNull(firstResultRv);

        List<decimal> onHandAfterFirst;
        int ledgerCountAfterFirst;
        using (var db = CreateContext())
        {
            onHandAfterFirst = await db.StockBalances.OrderBy(b => b.Id).Select(b => b.OnHandQuantity).ToListAsync();
            ledgerCountAfterFirst = await db.StockLedgers.CountAsync(l => l.SourceDocumentId == transferId);
        }

        // Second receive return with SAME operationId (replay)
        var secondResultRv = await service.ReceiveReturnAsync(transferId, retRv, userId: 2, operationId: opId);
        Assert.NotNull(secondResultRv);

        // Verify balance and ledger were NOT mutated again
        using (var db = CreateContext())
        {
            var onHandAfterSecond = await db.StockBalances.OrderBy(b => b.Id).Select(b => b.OnHandQuantity).ToListAsync();
            Assert.Equal(onHandAfterFirst, onHandAfterSecond);
            var ledgerCountAfterSecond = await db.StockLedgers.CountAsync(l => l.SourceDocumentId == transferId);
            Assert.Equal(ledgerCountAfterFirst, ledgerCountAfterSecond);
        }
    }

    [Fact]
    public async Task ReceiveReturnAsync_rejects_staff_without_source_warehouse_access()
    {
        await SeedDataAsync();

        var (transferId, retRv) = await SetupReturningTransferAsync(1, "NO-SCOPE-RET");
        var service = new StockTransferService(CreateContext);

        // User 3 is staffDest without access to WH 1 (source warehouse)
        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ReceiveReturnAsync(transferId, retRv, userId: 3, operationId: Guid.NewGuid()));
        Assert.Contains("không được phân quyền thao tác tại kho xuất", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}