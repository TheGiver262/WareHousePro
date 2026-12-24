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

public sealed class StockTransferTwoStepE2EIntegrationTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public StockTransferTwoStepE2EIntegrationTests()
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
        var admin = new AppUser { Id = 1, Username = "admin", FullName = "Admin", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("admin123") };
        var staffSource = new AppUser { Id = 2, Username = "staffSrc", FullName = "Staff Src", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("staff123") };
        var staffDest = new AppUser { Id = 3, Username = "staffDest", FullName = "Staff Dest", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("staff123") };
        var manager = new AppUser { Id = 4, Username = "mgr", FullName = "Manager", RoleCode = "Quản lý", IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("mgr123") };

        var wh1 = new Warehouse { Id = 1, WarehouseCode = "WH1", DisplayName = "Kho Tổng", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var wh2 = new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "Kho Chi Nhánh", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
        var transitWh = new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "Hàng đang chuyển", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };
        var defAreaWh2 = new Warehouse { Id = 20, WarehouseCode = "DEF_WH2", DisplayName = "Khu hàng lỗi - Kho 2", Kind = WarehouseKind.DefectiveArea.ToString(), ParentWarehouseId = 2, IsActive = true };

        var unit = new Unit { Id = 1, UnitCode = "CAI", DisplayName = "Cái", IsActive = true };
        var category = new Category { Id = 1, CategoryCode = "CAT1", DisplayName = "Cat 1", IsActive = true };
        var brand = new Brand { Id = 1, BrandCode = "BR1", DisplayName = "Brand 1", IsActive = true };

        var product = new Product
        {
            Id = 10,
            ProductCode = "IPHONE15",
            DisplayName = "iPhone 15 Pro",
            CategoryId = 1,
            BrandId = 1,
            DefaultUnitId = 1,
            DefaultPrice = 1200m,
            IsSerialTracked = true,
            IsActive = true
        };

        var serial1 = new ProductSerial { Id = 501, ProductId = 10, SerialNumber = "SN-E2E-01", CurrentStatus = SerialStatus.InStock.ToString(), CurrentWarehouseId = 1 };
        var serial2 = new ProductSerial { Id = 502, ProductId = 10, SerialNumber = "SN-E2E-02", CurrentStatus = SerialStatus.InStock.ToString(), CurrentWarehouseId = 1 };
        var serial3 = new ProductSerial { Id = 503, ProductId = 10, SerialNumber = "SN-E2E-03", CurrentStatus = SerialStatus.InStock.ToString(), CurrentWarehouseId = 1 };

        var balanceWh1 = new StockBalance { WarehouseId = 1, ProductId = 10, OnHandQuantity = 3m, AvailableQuantity = 3m, ReservedQuantity = 0m };
        var balanceTransit = new StockBalance { WarehouseId = 99, ProductId = 10, OnHandQuantity = 0m, AvailableQuantity = 0m, ReservedQuantity = 0m };
        var balanceWh2 = new StockBalance { WarehouseId = 2, ProductId = 10, OnHandQuantity = 0m, AvailableQuantity = 0m, ReservedQuantity = 0m };
        var balanceDefArea = new StockBalance { WarehouseId = 20, ProductId = 10, OnHandQuantity = 0m, AvailableQuantity = 0m, ReservedQuantity = 0m };

        var staffWh1 = new AppUserWarehouse { AppUserId = 2, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };
        var staffWh2 = new AppUserWarehouse { AppUserId = 3, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };
        var managerWh1 = new AppUserWarehouse { AppUserId = 4, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };
        var managerWh2 = new AppUserWarehouse { AppUserId = 4, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow };

        db.AppUsers.AddRange(admin, staffSource, staffDest, manager);
        db.Warehouses.AddRange(wh1, wh2, transitWh, defAreaWh2);
        db.Units.Add(unit);
        db.Categories.Add(category);
        db.Brands.Add(brand);
        db.Products.Add(product);
        db.ProductSerials.AddRange(serial1, serial2, serial3);
        db.StockBalances.AddRange(balanceWh1, balanceTransit, balanceWh2, balanceDefArea);
        db.AppUserWarehouses.AddRange(staffWh1, staffWh2, managerWh1, managerWh2);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Full_HappyPath_Create_Submit_Approve_Dispatch_Receive()
    {
        await SeedDataAsync();

        var scopeService = new UserWarehouseScopeService(CreateContext);
        var transferService = new StockTransferService(CreateContext);

        // 1. Create Draft
        var transfer = new StockTransfer
        {
            DocumentCode = "ST-E2E-HAPPY",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            TransporterUserId = 1,
            TransporterPhone = "0901234567",
            ExpectedArrivalAt = DateTime.UtcNow.AddDays(1),
            TransferDate = DateTime.UtcNow,
            Notes = "Chuyen hang happy path"
        };
        var lines = new List<StockTransferLine>
        {
            new()
            {
                ProductId = 10,
                UnitId = 1,
                Quantity = 2m,
                BaseQuantity = 2m,
                ProductSerials = new List<ProductSerial>
                {
                    new() { Id = 501, SerialNumber = "SN-E2E-01" },
                    new() { Id = 502, SerialNumber = "SN-E2E-02" }
                }
            }
        };
        await transferService.SaveDraftAsync(transfer, lines, userId: 2, operationId: Guid.NewGuid());
        int transferId = transfer.Id;

        // 2. Submit For Approval
        var v1 = await transferService.SubmitForApprovalAsync(transferId, transfer.RowVersion, userId: 2, operationId: Guid.NewGuid());

        // 3. Manager Approves
        var v2 = await transferService.ApproveAsync(transferId, v1, userId: 4, operationId: Guid.NewGuid());

        // 4. Source Handover and Carrier Acceptance
        var vHandover = await transferService.ConfirmSourceHandoverAsync(transferId, v2, userId: 2, operationId: Guid.NewGuid());
        var v3 = await transferService.AcceptCarrierAsync(transferId, vHandover, handoverUserId: 2, "admin", "admin123", operationId: Guid.NewGuid());

        using (var db = CreateContext())
        {
            var t = await db.StockTransfers.FirstAsync(item => item.Id == transferId);
            Assert.Equal(StockTransferStatus.InTransit.ToString(), t.Status);
            var srcBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 1 && b.ProductId == 10);
            var transBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);
            Assert.Equal(1m, srcBal.OnHandQuantity);
            Assert.Equal(2m, transBal.OnHandQuantity);
        }

        // 5. Destination Receives Full
        int lineId;
        int ls1, ls2;
        using (var db = CreateContext())
        {
            var line = await db.StockTransferLines.Include(l => l.SerialSelections).FirstAsync(l => l.StockTransferId == transferId);
            lineId = line.Id;
            ls1 = line.SerialSelections.First(s => s.ProductSerialId == 501).Id;
            ls2 = line.SerialSelections.First(s => s.ProductSerialId == 502).Id;
        }

        var receiveReq = new ReceiveTransferRequest(
            Lines: new List<ReceiveTransferLineItem>
            {
                new(StockTransferLineId: lineId, BaseQuantity: 2m, SelectedStockTransferLineSerialIds: [ls1, ls2])
            },
            Notes: "Nhan du 2 may");

        await transferService.ReceiveAsync(transferId, v3, userId: 3, operationId: Guid.NewGuid(), request: receiveReq);

        using (var db = CreateContext())
        {
            var t = await db.StockTransfers.FirstAsync(item => item.Id == transferId);
            Assert.Equal(StockTransferStatus.Completed.ToString(), t.Status);
            Assert.NotNull(t.CompletedAt);

            var destBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 2 && b.ProductId == 10);
            var transBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);

            Assert.Equal(2m, destBal.OnHandQuantity);
            Assert.Equal(2m, destBal.AvailableQuantity);
            Assert.Equal(0m, transBal.OnHandQuantity);

            var s1 = await db.ProductSerials.FirstAsync(s => s.Id == 501);
            var s2 = await db.ProductSerials.FirstAsync(s => s.Id == 502);
            Assert.Equal(SerialStatus.InStock.ToString(), s1.CurrentStatus);
            Assert.Equal(2, s1.CurrentWarehouseId);
            Assert.Equal(SerialStatus.InStock.ToString(), s2.CurrentStatus);
            Assert.Equal(2, s2.CurrentWarehouseId);
        }
    }

    [Fact]
    public async Task Flow2_PartialIntake_Plus_LossResolution()
    {
        await SeedDataAsync();

        var scopeService = new UserWarehouseScopeService(CreateContext);
        var transferService = new StockTransferService(CreateContext);

        var transfer = new StockTransfer
        {
            DocumentCode = "ST-E2E-PARTIAL-LOST",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            TransporterUserId = 1,
            TransporterPhone = "0901234567",
            ExpectedArrivalAt = DateTime.UtcNow.AddDays(1),
            TransferDate = DateTime.UtcNow
        };
        var lines = new List<StockTransferLine>
        {
            new()
            {
                ProductId = 10,
                UnitId = 1,
                Quantity = 2m,
                BaseQuantity = 2m,
                ProductSerials = new List<ProductSerial>
                {
                    new() { Id = 501, SerialNumber = "SN-E2E-01" },
                    new() { Id = 502, SerialNumber = "SN-E2E-02" }
                }
            }
        };
        await transferService.SaveDraftAsync(transfer, lines, userId: 2, operationId: Guid.NewGuid());
        int transferId = transfer.Id;

        var v1 = await transferService.SubmitForApprovalAsync(transferId, transfer.RowVersion, userId: 2, operationId: Guid.NewGuid());
        var v2 = await transferService.ApproveAsync(transferId, v1, userId: 4, operationId: Guid.NewGuid());
        var vHandover = await transferService.ConfirmSourceHandoverAsync(transferId, v2, userId: 2, operationId: Guid.NewGuid());
        var v3 = await transferService.AcceptCarrierAsync(transferId, vHandover, handoverUserId: 2, "admin", "admin123", operationId: Guid.NewGuid());

        int lineId, ls1, ls2;
        using (var db = CreateContext())
        {
            var line = await db.StockTransferLines.Include(l => l.SerialSelections).FirstAsync(l => l.StockTransferId == transferId);
            lineId = line.Id;
            ls1 = line.SerialSelections.First(s => s.ProductSerialId == 501).Id;
            ls2 = line.SerialSelections.First(s => s.ProductSerialId == 502).Id;
        }

        // Receive 1
        var recReq = new ReceiveTransferRequest(
            Lines: new List<ReceiveTransferLineItem>
            {
                new(StockTransferLineId: lineId, BaseQuantity: 1m, SelectedStockTransferLineSerialIds: [ls1])
            });
        await transferService.ReceiveAsync(transferId, v3, userId: 3, operationId: Guid.NewGuid(), request: recReq);

        byte[] v4;
        using (var db = CreateContext())
        {
            var t = await db.StockTransfers.FirstAsync(item => item.Id == transferId);
            Assert.Equal(StockTransferStatus.PartiallyReceived.ToString(), t.Status);
            v4 = t.RowVersion;
        }

        // Report 1 Lost
        var incReq = new RecordIncidentRequest(
            Type: TransferIncidentType.Lost,
            ReportedTransporterUserId: 1,
            OccurredAt: DateTime.UtcNow,
            Description: "That lac 1 chiec",
            Lines: new List<RecordIncidentLineItem>
            {
                new(StockTransferLineId: lineId, BaseQuantity: 1m, IncidentLineSerialIds: [ls2])
            });
        var incId = await transferService.RecordIncidentAsync(transferId, recordedByUserId: 3, request: incReq, operationId: Guid.NewGuid(), expectedTransferRowVersion: v4);

        byte[] incVersion;
        byte[] v5;
        using (var db = CreateContext())
        {
            var inc = await db.StockTransferIncidents.FirstAsync(i => i.Id == incId);
            incVersion = inc.RowVersion;
            var t = await db.StockTransfers.FirstAsync(item => item.Id == transferId);
            v5 = t.RowVersion;
        }

        // Approve Loss
        await transferService.ApproveIncidentAsync(incId, approvedByUserId: 4, operationId: Guid.NewGuid(), expectedIncidentRowVersion: incVersion, expectedTransferRowVersion: v5);

        using (var db = CreateContext())
        {
            var t = await db.StockTransfers.FirstAsync(item => item.Id == transferId);
            Assert.Equal(StockTransferStatus.Completed.ToString(), t.Status);
            Assert.NotNull(t.CompletedAt);

            var s2 = await db.ProductSerials.FirstAsync(s => s.Id == 502);
            Assert.Equal(SerialStatus.Lost.ToString(), s2.CurrentStatus);
            Assert.Null(s2.CurrentWarehouseId);

            var transitBal = await db.StockBalances.FirstAsync(b => b.WarehouseId == 99 && b.ProductId == 10);
            Assert.Equal(0m, transitBal.OnHandQuantity);
        }
    }

    private async Task<int> CreateDraftTransferAsync(StockTransferService transferService, decimal qty = 2m)
    {
        var transfer = new StockTransfer
        {
            DocumentCode = $"ST-E2E-{Guid.NewGuid():N}",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            TransporterUserId = 1,
            TransporterPhone = "0988777666",
            TransferDate = DateTime.UtcNow,
            ExpectedArrivalAt = DateTime.UtcNow.AddDays(2),
            Notes = "Chuyen hang test"
        };
        var lines = new List<StockTransferLine>
        {
            new()
            {
                ProductId = 10,
                UnitId = 1,
                Quantity = qty,
                BaseQuantity = qty,
                ProductSerials = new List<ProductSerial>
                {
                    new() { Id = 501, SerialNumber = "SN-E2E-01" },
                    new() { Id = 502, SerialNumber = "SN-E2E-02" }
                }
            }
        };
        await transferService.SaveDraftAsync(transfer, lines, userId: 2, operationId: Guid.NewGuid());
        return transfer.Id;
    }

    [Fact]
    public async Task RecordIncidentAsync_rejects_duplicate_lines_or_serials_in_single_request()
    {
        await SeedDataAsync();
        var transferService = new StockTransferService(CreateContext);

        var transferId = await CreateDraftTransferAsync(transferService, qty: 2);
        using var db = CreateContext();
        var transfer = await db.StockTransfers.Include(t => t.Lines).ThenInclude(l => l.SerialSelections).FirstAsync(t => t.Id == transferId);
        var v1 = await transferService.SubmitForApprovalAsync(transferId, transfer.RowVersion, userId: 2, operationId: Guid.NewGuid());
        var v2 = await transferService.ApproveAsync(transferId, v1, userId: 4, operationId: Guid.NewGuid());
        var v3 = await transferService.ConfirmSourceHandoverAsync(transferId, v2, userId: 2, operationId: Guid.NewGuid());
        var v4 = await transferService.AcceptCarrierAsync(transferId, v3, handoverUserId: 2, "admin", "admin123", operationId: Guid.NewGuid());

        var lineId = transfer.Lines.First().Id;
        var serialId = transfer.Lines.First().SerialSelections.First().Id;

        // Duplicate line id
        var dupLineReq = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            ReportedTransporterUserId: 1,
            OccurredAt: DateTime.UtcNow,
            Description: "Duplicate line",
            Lines: new List<RecordIncidentLineItem>
            {
                new(StockTransferLineId: lineId, BaseQuantity: 1m, IncidentLineSerialIds: [serialId]),
                new(StockTransferLineId: lineId, BaseQuantity: 1m, IncidentLineSerialIds: [serialId])
            },
            Attachments: new List<RecordIncidentAttachmentItem>
            {
                new("evidence.png", "image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 })
            });

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            transferService.RecordIncidentAsync(transferId, recordedByUserId: 3, request: dupLineReq, operationId: Guid.NewGuid(), expectedTransferRowVersion: v4));
        Assert.Contains("trùng lặp", ex.Message);
    }

    [Fact]
    public async Task InitiateReturnAsync_requires_pending_incidents_to_be_handled()
    {
        await SeedDataAsync();
        var transferService = new StockTransferService(CreateContext);

        var transferId = await CreateDraftTransferAsync(transferService, qty: 2);
        using var db = CreateContext();
        var transfer = await db.StockTransfers.Include(t => t.Lines).ThenInclude(l => l.SerialSelections).FirstAsync(t => t.Id == transferId);
        var v1 = await transferService.SubmitForApprovalAsync(transferId, transfer.RowVersion, userId: 2, operationId: Guid.NewGuid());
        var v2 = await transferService.ApproveAsync(transferId, v1, userId: 4, operationId: Guid.NewGuid());
        var v3 = await transferService.ConfirmSourceHandoverAsync(transferId, v2, userId: 2, operationId: Guid.NewGuid());
        var v4 = await transferService.AcceptCarrierAsync(transferId, v3, handoverUserId: 2, "admin", "admin123", operationId: Guid.NewGuid());

        var lineId = transfer.Lines.First().Id;
        var serialId = transfer.Lines.First().SerialSelections.First().Id;

        var incReq = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            ReportedTransporterUserId: 1,
            OccurredAt: DateTime.UtcNow,
            Description: "Pending damage incident",
            Lines: new List<RecordIncidentLineItem>
            {
                new(StockTransferLineId: lineId, BaseQuantity: 1m, IncidentLineSerialIds: [serialId])
            },
            Attachments: new List<RecordIncidentAttachmentItem>
            {
                new("evidence.png", "image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 })
            });
        await transferService.RecordIncidentAsync(transferId, recordedByUserId: 3, request: incReq, operationId: Guid.NewGuid(), expectedTransferRowVersion: v4);

        // Initiate return should fail when incident is Pending
        var retEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            transferService.InitiateReturnAsync(transferId, v4, userId: 3, reason: "Muon tra lai", operationId: Guid.NewGuid()));
        Assert.Contains("chờ duyệt", retEx.Message);
    }

    [Fact]
    public async Task AcceptCarrierAsync_audit_payload_records_both_handover_and_carrier_users()
    {
        await SeedDataAsync();
        var transferService = new StockTransferService(CreateContext);

        var transferId = await CreateDraftTransferAsync(transferService, qty: 2);
        using var db = CreateContext();
        var transfer = await db.StockTransfers.Include(t => t.Lines).ThenInclude(l => l.SerialSelections).FirstAsync(t => t.Id == transferId);
        var v1 = await transferService.SubmitForApprovalAsync(transferId, transfer.RowVersion, userId: 2, operationId: Guid.NewGuid());
        var v2 = await transferService.ApproveAsync(transferId, v1, userId: 4, operationId: Guid.NewGuid());
        var v3 = await transferService.ConfirmSourceHandoverAsync(transferId, v2, userId: 2, operationId: Guid.NewGuid());
        await transferService.AcceptCarrierAsync(transferId, v3, handoverUserId: 2, "admin", "admin123", operationId: Guid.NewGuid());

        using var verifyDb = CreateContext();
        var audit = await verifyDb.AuditLogs.FirstAsync(a => a.EntityId == transferId && a.ActionCode == "AcceptCarrier");
        Assert.Contains("\"HandedOverByUserId\":2", audit.AfterJson);
        Assert.Contains("\"CarrierAcceptedByUserId\":1", audit.AfterJson);
        Assert.Contains("\"CarrierUsername\":\"admin\"", audit.AfterJson);
    }
}