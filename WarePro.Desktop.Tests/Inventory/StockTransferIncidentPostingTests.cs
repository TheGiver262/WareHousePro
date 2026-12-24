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

public sealed class StockTransferIncidentPostingTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public StockTransferIncidentPostingTests()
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
        var staffTransporter = new AppUser { Id = 2, Username = "driver", FullName = "Driver John", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };
        var manager = new AppUser { Id = 3, Username = "mgr", FullName = "Manager Alice", RoleCode = "Quản lý", IsActive = true, PasswordHash = "h" };

        var wh1 = new Warehouse { Id = 1, WarehouseCode = "WH1", DisplayName = "Kho 1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var wh2 = new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "Kho 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var transitWh = new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "Hàng đang chuyển", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };
        var defAreaWh2 = new Warehouse { Id = 20, WarehouseCode = "DEF_WH2", DisplayName = "Khu hàng lỗi - Kho 2", Kind = WarehouseKind.DefectiveArea.ToString(), ParentWarehouseId = 2, IsActive = true };

        var unit = new Unit { Id = 1, UnitCode = "CAI", DisplayName = "Cái", IsActive = true };
        var category = new Category { Id = 1, CategoryCode = "CAT1", DisplayName = "Cat 1", IsActive = true };
        var brand = new Brand { Id = 1, BrandCode = "BR1", DisplayName = "Brand 1", IsActive = true };

        var product = new Product
        {
            Id = 10,
            ProductCode = "MONITOR",
            DisplayName = "Màn hình 4K",
            CategoryId = 1,
            BrandId = 1,
            DefaultUnitId = 1,
            DefaultPrice = 800m,
            IsSerialTracked = true,
            IsActive = true
        };

        var serialLost = new ProductSerial { Id = 301, ProductId = 10, SerialNumber = "SN-M01", CurrentStatus = SerialStatus.InTransit.ToString(), CurrentWarehouseId = 99 };
        var serialDamaged = new ProductSerial { Id = 302, ProductId = 10, SerialNumber = "SN-M02", CurrentStatus = SerialStatus.InTransit.ToString(), CurrentWarehouseId = 99 };

        var balanceTransit = new StockBalance { WarehouseId = 99, ProductId = 10, OnHandQuantity = 2m, AvailableQuantity = 0m, ReservedQuantity = 0m };
        var balanceDefArea = new StockBalance { WarehouseId = 20, ProductId = 10, OnHandQuantity = 0m, AvailableQuantity = 0m, ReservedQuantity = 0m };

        var staffWhAssignment = new AppUserWarehouse { AppUserId = 2, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };

        db.AppUsers.AddRange(admin, staffTransporter, manager);
        db.Warehouses.AddRange(wh1, wh2, transitWh, defAreaWh2);
        db.Units.Add(unit);
        db.Categories.Add(category);
        db.Brands.Add(brand);
        db.Products.Add(product);
        db.ProductSerials.AddRange(serialLost, serialDamaged);
        db.StockBalances.AddRange(balanceTransit, balanceDefArea);
        db.AppUserWarehouses.Add(staffWhAssignment);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ApproveIncidentAsync_for_Lost_deducts_intransit_and_marks_serial_lost()
    {
        await SeedDataAsync();

        int transferId, lineId, lineSerialId;

        using (var db = CreateContext())
        {
            var transfer = new StockTransfer
            {
                DocumentCode = "ST-INC-001",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                TransporterUserId = 2,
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
                        Quantity = 1m,
                        BaseQuantity = 1m
                    }
                }
            };
            db.StockTransfers.Add(transfer);
            await db.SaveChangesAsync();
            transferId = transfer.Id;
            lineId = transfer.Lines.First().Id;

            var stl = new StockTransferLineSerial { StockTransferLineId = lineId, ProductSerialId = 301 };
            db.StockTransferLineSerials.Add(stl);
            await db.SaveChangesAsync();
            lineSerialId = stl.Id;
        }

        var scopeService = new UserWarehouseScopeService(CreateContext);
        var transferService = new StockTransferService(CreateContext);

        // 1. Record Lost incident
        var recordRequest = new RecordIncidentRequest(
            Type: TransferIncidentType.Lost,
            ReportedTransporterUserId: 2,
            OccurredAt: DateTime.UtcNow.AddHours(-2),
            Description: "Roi mat tren cao toc",
            Lines: new List<RecordIncidentLineItem>
            {
                new(StockTransferLineId: lineId, BaseQuantity: 1m, IncidentLineSerialIds: [lineSerialId])
            },
            Attachments: null);

        byte[] transferRowVersion;
        using (var db = CreateContext())
        {
            transferRowVersion = (await db.StockTransfers.FirstAsync(t => t.Id == transferId)).RowVersion;
        }

        var incidentId = await transferService.RecordIncidentAsync(transferId, recordedByUserId: 2, request: recordRequest, operationId: Guid.NewGuid(), expectedTransferRowVersion: transferRowVersion);

        byte[] incRowVersion;
        using (var db = CreateContext())
        {
            var inc = await db.StockTransferIncidents.FirstAsync(i => i.Id == incidentId);
            Assert.Equal(TransferIncidentStatus.Pending.ToString(), inc.Status);
            incRowVersion = inc.RowVersion;
            transferRowVersion = (await db.StockTransfers.FirstAsync(t => t.Id == transferId)).RowVersion;
        }

        // 2. Manager approves Lost incident
        await transferService.ApproveIncidentAsync(incidentId, approvedByUserId: 3, operationId: Guid.NewGuid(), expectedIncidentRowVersion: incRowVersion, expectedTransferRowVersion: transferRowVersion);

        using (var db = CreateContext())
        {
            var inc = await db.StockTransferIncidents.FirstAsync(i => i.Id == incidentId);
            Assert.Equal(TransferIncidentStatus.Approved.ToString(), inc.Status);
            Assert.Equal(3, inc.ApprovedBy);

            var transfer = await db.StockTransfers.FirstAsync(t => t.Id == transferId);
            Assert.Equal(StockTransferStatus.Completed.ToString(), transfer.Status);

            var transitBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);
            Assert.Equal(1m, transitBal.OnHandQuantity); // 2 - 1 = 1

            var s1 = await db.ProductSerials.FirstAsync(s => s.Id == 301);
            Assert.Equal(SerialStatus.Lost.ToString(), s1.CurrentStatus);
            Assert.Null(s1.CurrentWarehouseId);

            var ledger = await db.StockLedgers.FirstOrDefaultAsync(l => l.SourceDocumentId == transferId && l.SourceDocumentType == "StockTransfer_Lost");
            Assert.NotNull(ledger);
            Assert.Equal("Out", ledger.MovementType);
            Assert.Equal(1m, ledger.Quantity);
        }
    }

    [Fact]
    public async Task ApproveIncidentAsync_for_Damaged_moves_stock_and_serial_to_defective_area()
    {
        await SeedDataAsync();

        int transferId, lineId, lineSerialId;

        using (var db = CreateContext())
        {
            var transfer = new StockTransfer
            {
                DocumentCode = "ST-INC-002",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                TransporterUserId = 2,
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
                        Quantity = 1m,
                        BaseQuantity = 1m
                    }
                }
            };
            db.StockTransfers.Add(transfer);
            await db.SaveChangesAsync();
            transferId = transfer.Id;
            lineId = transfer.Lines.First().Id;

            var stl = new StockTransferLineSerial { StockTransferLineId = lineId, ProductSerialId = 302 };
            db.StockTransferLineSerials.Add(stl);
            await db.SaveChangesAsync();
            lineSerialId = stl.Id;
        }

        var scopeService = new UserWarehouseScopeService(CreateContext);
        var transferService = new StockTransferService(CreateContext);

        // 1. Record Damaged incident with valid photo
        var recordRequest = new RecordIncidentRequest(
            Type: TransferIncidentType.Damaged,
            ReportedTransporterUserId: 2,
            OccurredAt: DateTime.UtcNow.AddHours(-1),
            Description: "Vo man hinh khi boc xep",
            Lines: new List<RecordIncidentLineItem>
            {
                new(StockTransferLineId: lineId, BaseQuantity: 1m, IncidentLineSerialIds: [lineSerialId])
            },
            Attachments: new List<RecordIncidentAttachmentItem>
            {
                new("damaged.jpg", "image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 })
            });

        byte[] transferRowVersion;
        using (var db = CreateContext())
        {
            transferRowVersion = (await db.StockTransfers.FirstAsync(t => t.Id == transferId)).RowVersion;
        }

        var incidentId = await transferService.RecordIncidentAsync(transferId, recordedByUserId: 2, request: recordRequest, operationId: Guid.NewGuid(), expectedTransferRowVersion: transferRowVersion);

        byte[] incRowVersion;
        using (var db = CreateContext())
        {
            var inc = await db.StockTransferIncidents.FirstAsync(i => i.Id == incidentId);
            incRowVersion = inc.RowVersion;
            transferRowVersion = (await db.StockTransfers.FirstAsync(t => t.Id == transferId)).RowVersion;
        }

        // 2. Manager approves Damaged incident
        await transferService.ApproveIncidentAsync(incidentId, approvedByUserId: 3, operationId: Guid.NewGuid(), expectedIncidentRowVersion: incRowVersion, expectedTransferRowVersion: transferRowVersion);

        using (var db = CreateContext())
        {
            var inc = await db.StockTransferIncidents.FirstAsync(i => i.Id == incidentId);
            Assert.Equal(TransferIncidentStatus.Approved.ToString(), inc.Status);

            var transfer = await db.StockTransfers.FirstAsync(t => t.Id == transferId);
            Assert.Equal(StockTransferStatus.Completed.ToString(), transfer.Status);

            var transitBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);
            var defAreaBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 20 && b.ProductId == 10);

            Assert.Equal(1m, transitBal.OnHandQuantity);
            Assert.Equal(1m, defAreaBal.OnHandQuantity);
            Assert.Equal(0m, defAreaBal.AvailableQuantity); // DefectiveArea Available is 0

            var s2 = await db.ProductSerials.FirstAsync(s => s.Id == 302);
            Assert.Equal(SerialStatus.Damaged.ToString(), s2.CurrentStatus);
            Assert.Equal(20, s2.CurrentWarehouseId);

            var ledgers = await db.StockLedgers.Where(l => l.SourceDocumentId == transferId && l.SourceDocumentType == "StockTransfer_Damaged").ToListAsync();
            Assert.Equal(2, ledgers.Count);
            Assert.Contains(ledgers, l => l.WarehouseId == 99 && l.MovementType == "Out" && l.Quantity == 1m);
            Assert.Contains(ledgers, l => l.WarehouseId == 20 && l.MovementType == "In" && l.Quantity == 1m);
        }
    }

    [Fact]
    public async Task RecordIncidentAsync_rejects_fractional_base_quantity_for_serial_item_and_writes_nothing()
    {
        await SeedDataAsync();

        int transferId, lineSerialId;
        byte[] transferRowVersion;

        using (var db = CreateContext())
        {
            var transfer = new StockTransfer
            {
                DocumentCode = "ST-INC-FRAC-01",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                TransporterUserId = 2,
                TransferDate = DateTime.UtcNow,
                Status = StockTransferStatus.InTransit.ToString(),
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow
            };
            var line = new StockTransferLine
            {
                ProductId = 10,
                UnitId = 1,
                Quantity = 2m,
                BaseQuantity = 2m
            };
            var lineSerial = new StockTransferLineSerial
            {
                ProductSerialId = 301
            };
            line.SerialSelections.Add(lineSerial);
            transfer.Lines.Add(line);
            db.StockTransfers.Add(transfer);
            await db.SaveChangesAsync();

            transferId = transfer.Id;
            lineSerialId = lineSerial.Id;
            transferRowVersion = transfer.RowVersion;
        }

        var transferService = new StockTransferService(() => CreateContext());

        var recordRequest = new RecordIncidentRequest(
            Type: TransferIncidentType.Lost,
            ReportedTransporterUserId: 2,
            OccurredAt: DateTime.UtcNow.AddHours(-1),
            Description: "Hàng bị rơi mất",
            Lines: new[]
            {
                new RecordIncidentLineItem(
                    StockTransferLineId: 1,
                    BaseQuantity: 1.5m, // Fractional! (int)1.5 == 1, but 1.5 != truncate(1.5)
                    IncidentLineSerialIds: new[] { lineSerialId }
                )
            },
            Attachments: null
        );

        using (var db = CreateContext())
        {
            var transfer = await db.StockTransfers.Include(t => t.Lines).FirstAsync(t => t.Id == transferId);
            recordRequest = recordRequest with
            {
                Lines = new[]
                {
                    new RecordIncidentLineItem(
                        StockTransferLineId: transfer.Lines.First().Id,
                        BaseQuantity: 1.5m,
                        IncidentLineSerialIds: new[] { lineSerialId }
                    )
                }
            };
        }

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            transferService.RecordIncidentAsync(transferId, recordedByUserId: 2, request: recordRequest, operationId: Guid.NewGuid(), expectedTransferRowVersion: transferRowVersion));

        Assert.Contains("quản lý theo serial yêu cầu số lượng nguyên", ex.Message);

        using (var verifyDb = CreateContext())
        {
            var incidentCount = await verifyDb.StockTransferIncidents.CountAsync(i => i.StockTransferId == transferId);
            Assert.Equal(0, incidentCount);

            var serial = await verifyDb.ProductSerials.FirstAsync(s => s.Id == 301);
            Assert.Equal(SerialStatus.InTransit.ToString(), serial.CurrentStatus);

            var transitBal = await verifyDb.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);
            Assert.Equal(2m, transitBal.OnHandQuantity);
        }
    }

    [Fact]
    public void PostStockTransferIncident_rejects_fractional_quantity_for_serial_tracked_item()
    {
        var store = new InMemoryInventoryStore();
        store.Products[10] = new ProductSnapshot(10, IsSerialTracked: true);
        var service = new InventoryPostingService(store, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var command = new PostStockTransferIncidentCommand(
            DocumentId: 100,
            InTransitWarehouseId: 99,
            DefectiveWarehouseId: null,
            Type: TransferIncidentType.Lost,
            Lines: new[]
            {
                new PostStockTransferIncidentLineCommand(
                    ProductId: 10,
                    Quantity: 1.5m,
                    SerialNumbers: new[] { "SN-M01" }
                )
            },
            PostedByUserId: 1
        );

        var ex = Assert.Throws<InventoryDomainException>(() =>
            service.PostStockTransferIncident(command));

        Assert.Contains("quản lý theo serial yêu cầu số lượng nguyên", ex.Message);
    }

    private async Task<(int TransferId, int IncidentId, byte[] IncRowVersion, byte[] TransferRowVersion)> SetupTransferAndIncidentAsync(int lineCount, string prefix)
    {
        using var db = CreateContext();
        var transfer = new StockTransfer
        {
            DocumentCode = $"ST-{prefix}-{lineCount}",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            TransporterUserId = 2,
            TransferDate = DateTime.UtcNow,
            Status = StockTransferStatus.InTransit.ToString(),
            CreatedBy = 1,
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
                ProductCode = $"PROD-{prefix}-{i}",
                DisplayName = $"Product {prefix} {i}",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                DefaultPrice = 100m,
                IsSerialTracked = true,
                IsActive = true
            };
            db.Products.Add(prod);

            var sn = $"SN-{prefix}-{i}";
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

        var transferService = new StockTransferService(() => CreateContext());
        var recordReqLines = transfer.Lines.Select(tl => new RecordIncidentLineItem(
            StockTransferLineId: tl.Id,
            BaseQuantity: 1m,
            IncidentLineSerialIds: tl.SerialSelections.Select(s => s.Id).ToArray()
        )).ToList();

        var req = new RecordIncidentRequest(
            Type: TransferIncidentType.Lost,
            ReportedTransporterUserId: 2,
            OccurredAt: DateTime.UtcNow.AddHours(-1),
            Description: "Lost during transit",
            Lines: recordReqLines,
            Attachments: null
        );

        var incId = await transferService.RecordIncidentAsync(
            transfer.Id,
            recordedByUserId: 2,
            request: req,
            operationId: Guid.NewGuid(),
            expectedTransferRowVersion: transfer.RowVersion
        );

        byte[] incRv;
        byte[] trRv;
        using (var verifyDb = CreateContext())
        {
            incRv = (await verifyDb.StockTransferIncidents.FirstAsync(i => i.Id == incId)).RowVersion;
            trRv = (await verifyDb.StockTransfers.FirstAsync(t => t.Id == transfer.Id)).RowVersion;
        }

        return (transfer.Id, incId, incRv, trRv);
    }

    [Fact]
    public async Task ApproveIncidentAsync_query_count_does_not_scale_with_incident_lines_count()
    {
        await SeedDataAsync();

        var (tId1, incId1, incRv1, trRv1) = await SetupTransferAndIncidentAsync(1, "Q1");
        var (tId3, incId3, incRv3, trRv3) = await SetupTransferAndIncidentAsync(3, "Q3");

        var counter1 = new SelectCommandCounter();
        var service1 = new StockTransferService(() => DatabaseHelper.CreateContext(_connection, counter1));
        await service1.ApproveIncidentAsync(incId1, approvedByUserId: 3, operationId: Guid.NewGuid(), expectedIncidentRowVersion: incRv1, expectedTransferRowVersion: trRv1);
        int queriesFor1Line = counter1.Count;

        var counter3 = new SelectCommandCounter();
        var service3 = new StockTransferService(() => DatabaseHelper.CreateContext(_connection, counter3));
        await service3.ApproveIncidentAsync(incId3, approvedByUserId: 3, operationId: Guid.NewGuid(), expectedIncidentRowVersion: incRv3, expectedTransferRowVersion: trRv3);
        int queriesFor3Lines = counter3.Count;

        Assert.Equal(queriesFor1Line, queriesFor3Lines);
    }

    [Fact]
    public async Task ApproveIncidentAsync_idempotent_replay_does_not_double_mutate()
    {
        await SeedDataAsync();

        var (tId1, incId1, incRv1, trRv1) = await SetupTransferAndIncidentAsync(1, "REPLAY-INC");
        var opId = Guid.NewGuid();
        var service = new StockTransferService(CreateContext);

        // First approval
        await service.ApproveIncidentAsync(incId1, approvedByUserId: 3, operationId: opId, expectedIncidentRowVersion: incRv1, expectedTransferRowVersion: trRv1);

        List<decimal> onHandAfterFirst;
        int ledgerCountAfterFirst;
        using (var db = CreateContext())
        {
            onHandAfterFirst = await db.StockBalances.OrderBy(b => b.Id).Select(b => b.OnHandQuantity).ToListAsync();
            ledgerCountAfterFirst = await db.StockLedgers.CountAsync(l => l.SourceDocumentId == tId1);
        }

        // Replay with SAME operationId
        await service.ApproveIncidentAsync(incId1, approvedByUserId: 3, operationId: opId, expectedIncidentRowVersion: incRv1, expectedTransferRowVersion: trRv1);

        // Verify state is completely unchanged
        using (var db = CreateContext())
        {
            var onHandAfterSecond = await db.StockBalances.OrderBy(b => b.Id).Select(b => b.OnHandQuantity).ToListAsync();
            Assert.Equal(onHandAfterFirst, onHandAfterSecond);
            var ledgerCountAfterSecond = await db.StockLedgers.CountAsync(l => l.SourceDocumentId == tId1);
            Assert.Equal(ledgerCountAfterFirst, ledgerCountAfterSecond);
        }
    }

    [Fact]
    public async Task RecordIncidentAsync_rejects_staff_without_source_or_dest_warehouse_access()
    {
        await SeedDataAsync();

        int unassignedStaffId;
        using (var db = CreateContext())
        {
            var otherStaff = new AppUser { Username = "staffOtherInc", FullName = "Other Staff", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };
            db.AppUsers.Add(otherStaff);
            await db.SaveChangesAsync();
            unassignedStaffId = otherStaff.Id;
        }

        var (tId, incId, incRv, trRv) = await SetupTransferAndIncidentAsync(1, "SCOPE-INC");
        var service = new StockTransferService(CreateContext);

        var req = new RecordIncidentRequest(
            Type: TransferIncidentType.Damaged,
            ReportedTransporterUserId: 2,
            OccurredAt: DateTime.UtcNow.AddHours(-1),
            Description: "Scope violation check",
            Lines: new List<RecordIncidentLineItem> { new(1, 1m) },
            Attachments: new List<RecordIncidentAttachmentItem> { new("pic.jpg", "image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 }) }
        );

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.RecordIncidentAsync(tId, recordedByUserId: unassignedStaffId, request: req, operationId: Guid.NewGuid(), expectedTransferRowVersion: trRv));
        Assert.Contains("không được phân quyền thao tác tại kho xuất hoặc kho nhập", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}