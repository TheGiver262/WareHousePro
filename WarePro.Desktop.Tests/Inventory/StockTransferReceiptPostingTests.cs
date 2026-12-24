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

public sealed class StockTransferReceiptPostingTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public StockTransferReceiptPostingTests()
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
        var staffDest = new AppUser { Id = 2, Username = "staffDest", FullName = "Staff Dest", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };
        var staffOther = new AppUser { Id = 3, Username = "staffOther", FullName = "Staff Other", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };

        var wh1 = new Warehouse { Id = 1, WarehouseCode = "WH1", DisplayName = "Kho 1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var wh2 = new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "Kho 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var transitWh = new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "Hàng đang chuyển", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };

        var unit = new Unit { Id = 1, UnitCode = "CAI", DisplayName = "Cái", IsActive = true };
        var category = new Category { Id = 1, CategoryCode = "CAT1", DisplayName = "Cat 1", IsActive = true };
        var brand = new Brand { Id = 1, BrandCode = "BR1", DisplayName = "Brand 1", IsActive = true };

        var product = new Product
        {
            Id = 10,
            ProductCode = "PHONE",
            DisplayName = "Smartphone X",
            CategoryId = 1,
            BrandId = 1,
            DefaultUnitId = 1,
            DefaultPrice = 500m,
            IsSerialTracked = true,
            IsActive = true
        };

        var serial1 = new ProductSerial { Id = 201, ProductId = 10, SerialNumber = "SN-P01", CurrentStatus = SerialStatus.InTransit.ToString(), CurrentWarehouseId = 99 };
        var serial2 = new ProductSerial { Id = 202, ProductId = 10, SerialNumber = "SN-P02", CurrentStatus = SerialStatus.InTransit.ToString(), CurrentWarehouseId = 99 };

        var balanceTransit = new StockBalance { WarehouseId = 99, ProductId = 10, OnHandQuantity = 2m, AvailableQuantity = 0m, ReservedQuantity = 0m };
        var balanceWh2 = new StockBalance { WarehouseId = 2, ProductId = 10, OnHandQuantity = 0m, AvailableQuantity = 0m, ReservedQuantity = 0m };

        var staffWh2Assignment = new AppUserWarehouse { AppUserId = 2, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };

        db.AppUsers.AddRange(admin, staffDest, staffOther);
        db.Warehouses.AddRange(wh1, wh2, transitWh);
        db.Units.Add(unit);
        db.Categories.Add(category);
        db.Brands.Add(brand);
        db.Products.Add(product);
        db.ProductSerials.AddRange(serial1, serial2);
        db.StockBalances.AddRange(balanceTransit, balanceWh2);
        db.AppUserWarehouses.Add(staffWh2Assignment);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ReceiveAsync_partial_then_full_completes_transfer_and_updates_balances()
    {
        await SeedDataAsync();

        int transferId;
        int lineId;
        int lineSerial1Id, lineSerial2Id;
        byte[] rowVersion;

        using (var db = CreateContext())
        {
            var transfer = new StockTransfer
            {
                DocumentCode = "ST-REC-001",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine>
                {
                    new()
                    {
                        ProductId = 10,
                        UnitId = 1,
                        Quantity = 2m,
                        BaseQuantity = 2m
                    }
                }
            };
            db.StockTransfers.Add(transfer);
            await db.SaveChangesAsync();
            transferId = transfer.Id;
            lineId = transfer.Lines.First().Id;
            rowVersion = transfer.RowVersion;

            var stl1 = new StockTransferLineSerial { StockTransferLineId = lineId, ProductSerialId = 201 };
            var stl2 = new StockTransferLineSerial { StockTransferLineId = lineId, ProductSerialId = 202 };
            db.StockTransferLineSerials.AddRange(stl1, stl2);
            await db.SaveChangesAsync();
            lineSerial1Id = stl1.Id;
            lineSerial2Id = stl2.Id;
        }

        var scopeService = new UserWarehouseScopeService(CreateContext);
        var transferService = new StockTransferService(CreateContext);

        // 1. Partial receipt: Receive 1 of 2 (serial 201)
        var partialRequest = new ReceiveTransferRequest(
            Lines: new List<ReceiveTransferLineItem>
            {
                new(StockTransferLineId: lineId, BaseQuantity: 1m, SelectedStockTransferLineSerialIds: [lineSerial1Id])
            },
            Notes: "Nhan dot 1: 1 cai");

        var newRowVersion = await transferService.ReceiveAsync(transferId, rowVersion, userId: 2, operationId: Guid.NewGuid(), request: partialRequest);

        using (var db = CreateContext())
        {
            var transfer = await db.StockTransfers.Include(t => t.Receipts).FirstAsync(t => t.Id == transferId);
            Assert.Equal(StockTransferStatus.PartiallyReceived.ToString(), transfer.Status);
            Assert.Single(transfer.Receipts);

            var transitBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);
            var wh2Bal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 2 && b.ProductId == 10);

            Assert.Equal(1m, transitBal.OnHandQuantity);
            Assert.Equal(1m, wh2Bal.OnHandQuantity);
            Assert.Equal(1m, wh2Bal.AvailableQuantity);

            var s1 = await db.ProductSerials.FirstAsync(s => s.Id == 201);
            Assert.Equal(SerialStatus.InStock.ToString(), s1.CurrentStatus);
            Assert.Equal(2, s1.CurrentWarehouseId);
        }

        // 2. Second receipt: Receive remaining 1 (serial 202)
        var secondRequest = new ReceiveTransferRequest(
            Lines: new List<ReceiveTransferLineItem>
            {
                new(StockTransferLineId: lineId, BaseQuantity: 1m, SelectedStockTransferLineSerialIds: [lineSerial2Id])
            },
            Notes: "Nhan dot 2: du hang");

        await transferService.ReceiveAsync(transferId, newRowVersion, userId: 2, operationId: Guid.NewGuid(), request: secondRequest);

        using (var db = CreateContext())
        {
            var transfer = await db.StockTransfers.Include(t => t.Receipts).FirstAsync(t => t.Id == transferId);
            Assert.Equal(StockTransferStatus.Completed.ToString(), transfer.Status);
            Assert.NotNull(transfer.CompletedAt);
            Assert.Equal(2, transfer.Receipts.Count);

            var transitBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);
            var wh2Bal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 2 && b.ProductId == 10);

            Assert.Equal(0m, transitBal.OnHandQuantity);
            Assert.Equal(2m, wh2Bal.OnHandQuantity);
            Assert.Equal(2m, wh2Bal.AvailableQuantity);

            var s2 = await db.ProductSerials.FirstAsync(s => s.Id == 202);
            Assert.Equal(SerialStatus.InStock.ToString(), s2.CurrentStatus);
            Assert.Equal(2, s2.CurrentWarehouseId);

            var ledgers = await db.StockLedgers.Where(l => l.SourceDocumentId == transferId && l.SourceDocumentType == "StockTransfer_Receipt").ToListAsync();
            Assert.Equal(4, ledgers.Count); // 2 partial + 2 second = 4
        }
    }

    [Fact]
    public async Task Receipt_with_multiple_lines_completes_atomically_without_n_plus_one()
    {
        await SeedDataAsync();

        int transferId;
        int line1Id, line2Id;
        byte[] rowVersion;

        using (var db = CreateContext())
        {
            var p2 = new Product { Id = 11, ProductCode = "P11", DisplayName = "Product 11", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, DefaultPrice = 100m, IsSerialTracked = false, IsActive = true };
            var p3 = new Product { Id = 12, ProductCode = "P12", DisplayName = "Product 12", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, DefaultPrice = 150m, IsSerialTracked = false, IsActive = true };
            db.Products.AddRange(p2, p3);
            db.StockBalances.Add(new StockBalance { WarehouseId = 99, ProductId = 11, OnHandQuantity = 5m, AvailableQuantity = 0m });
            db.StockBalances.Add(new StockBalance { WarehouseId = 2, ProductId = 11, OnHandQuantity = 0m, AvailableQuantity = 0m });
            db.StockBalances.Add(new StockBalance { WarehouseId = 99, ProductId = 12, OnHandQuantity = 3m, AvailableQuantity = 0m });
            db.StockBalances.Add(new StockBalance { WarehouseId = 2, ProductId = 12, OnHandQuantity = 0m, AvailableQuantity = 0m });

            var transfer = new StockTransfer
            {
                DocumentCode = "ST-MULTI-REC",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine>
                {
                    new() { ProductId = 11, UnitId = 1, Quantity = 5m, BaseQuantity = 5m },
                    new() { ProductId = 12, UnitId = 1, Quantity = 3m, BaseQuantity = 3m }
                }
            };
            db.StockTransfers.Add(transfer);
            await db.SaveChangesAsync();

            transferId = transfer.Id;
            line1Id = transfer.Lines.ElementAt(0).Id;
            line2Id = transfer.Lines.ElementAt(1).Id;
            rowVersion = transfer.RowVersion;
        }

        var transferService = new StockTransferService(CreateContext);

        var request = new ReceiveTransferRequest(
            Lines: new List<ReceiveTransferLineItem>
            {
                new(StockTransferLineId: line1Id, BaseQuantity: 5m),
                new(StockTransferLineId: line2Id, BaseQuantity: 3m)
            },
            Notes: "Nhan toan bo 2 dong");

        var newV = await transferService.ReceiveAsync(transferId, rowVersion, userId: 2, operationId: Guid.NewGuid(), request: request);
        Assert.NotNull(newV);

        using (var db = CreateContext())
        {
            var transfer = await db.StockTransfers.FirstAsync(t => t.Id == transferId);
            Assert.Equal(StockTransferStatus.Completed.ToString(), transfer.Status);
            Assert.NotNull(transfer.CompletedAt);
        }
    }

    private async Task<(int TransferId, List<int> LineIds, byte[] RowVersion)> SetupTransferForReceiptAsync(int lineCount, string prefix)
    {
        using var db = CreateContext();
        var lines = new List<StockTransferLine>();
        for (int i = 1; i <= lineCount; i++)
        {
            var p = new Product
            {
                ProductCode = $"{prefix}_P{i}",
                DisplayName = $"{prefix} Product {i}",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                DefaultPrice = 100m,
                IsSerialTracked = false,
                IsActive = true
            };
            db.Products.Add(p);
            await db.SaveChangesAsync();

            db.StockBalances.Add(new StockBalance { WarehouseId = 99, ProductId = p.Id, OnHandQuantity = 10m, AvailableQuantity = 0m });
            db.StockBalances.Add(new StockBalance { WarehouseId = 2, ProductId = p.Id, OnHandQuantity = 0m, AvailableQuantity = 0m });
            lines.Add(new StockTransferLine { ProductId = p.Id, UnitId = 1, Quantity = 5m, BaseQuantity = 5m });
        }

        var transfer = new StockTransfer
        {
            DocumentCode = $"ST-SCALE-{prefix}",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            Status = StockTransferStatus.InTransit.ToString(),
            TransferDate = DateTime.UtcNow,
            CreatedBy = 1,
            CreatedAt = DateTime.UtcNow,
            Lines = lines
        };
        db.StockTransfers.Add(transfer);
        await db.SaveChangesAsync();

        return (transfer.Id, transfer.Lines.Select(l => l.Id).ToList(), transfer.RowVersion);
    }

    [Fact]
    public async Task ReceiveAsync_query_count_does_not_scale_with_receipt_lines_count()
    {
        await SeedDataAsync();

        var (tId1, lines1, rv1) = await SetupTransferForReceiptAsync(1, "REC1");
        var (tId3, lines3, rv3) = await SetupTransferForReceiptAsync(3, "REC3");

        var counter1 = new SelectCommandCounter();
        var service1 = new StockTransferService(() => DatabaseHelper.CreateContext(_connection, counter1));
        var req1 = new ReceiveTransferRequest(
            Lines: lines1.Select(id => new ReceiveTransferLineItem(id, 5m)).ToList(),
            Notes: "1 line");
        await service1.ReceiveAsync(tId1, rv1, userId: 2, operationId: Guid.NewGuid(), request: req1);
        int queriesFor1Line = counter1.Count;

        var counter3 = new SelectCommandCounter();
        var service3 = new StockTransferService(() => DatabaseHelper.CreateContext(_connection, counter3));
        var req3 = new ReceiveTransferRequest(
            Lines: lines3.Select(id => new ReceiveTransferLineItem(id, 5m)).ToList(),
            Notes: "3 lines");
        await service3.ReceiveAsync(tId3, rv3, userId: 2, operationId: Guid.NewGuid(), request: req3);
        int queriesFor3Lines = counter3.Count;

        Assert.Equal(queriesFor1Line, queriesFor3Lines);
    }

    [Fact]
    public void PostStockTransferReceipt_rejects_fractional_quantity_for_serial_item()
    {
        var uow = new InMemoryInventoryStore();
        uow.Products[1] = new ProductSnapshot(1, true);
        uow.Balances[(1, 99)] = new StockBalanceSnapshot(1, 99, 10m, 0m, 0m);
        var posting = new InventoryPostingService(uow, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var cmd = new PostStockTransferReceiptCommand(
            100,
            99,
            2,
            new[] { new PostStockTransferReceiptLineCommand(1, 1.5m, new[] { "SN1" }) },
            1);

        var ex = Assert.Throws<InventoryDomainException>(() => posting.PostStockTransferReceipt(cmd));
        Assert.Contains("quản lý theo serial yêu cầu số lượng nguyên", ex.Message);
    }

    [Fact]
    public void PostStockTransferReceipt_rejects_serial_for_non_serial_product()
    {
        var uow = new InMemoryInventoryStore();
        uow.Products[2] = new ProductSnapshot(2, false);
        uow.Balances[(2, 99)] = new StockBalanceSnapshot(2, 99, 10m, 0m, 0m);
        var posting = new InventoryPostingService(uow, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var cmd = new PostStockTransferReceiptCommand(
            100,
            99,
            2,
            new[] { new PostStockTransferReceiptLineCommand(2, 1m, new[] { "SN1" }) },
            1);

        var ex = Assert.Throws<InventoryDomainException>(() => posting.PostStockTransferReceipt(cmd));
        Assert.Contains("không quản lý serial không được truyền danh sách serial", ex.Message);
    }
}