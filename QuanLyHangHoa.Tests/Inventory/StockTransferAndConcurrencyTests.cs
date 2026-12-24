using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Tests.Helpers;
using Xunit;

namespace QuanLyHangHoa.Tests.Inventory;

public class StockTransferAndConcurrencyTests
{
    [Fact]
    public async Task PostTransfer_uses_base_quantity_for_balances_and_ledgers()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.Warehouses.Add(new Warehouse
            {
                Id = 2,
                WarehouseCode = "WH2",
                DisplayName = "Second Warehouse",
                IsActive = true
            });
            setup.Products.Add(new Product
            {
                Id = 120,
                ProductCode = "BOX-12",
                DisplayName = "Box of 12",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                DefaultPrice = 120m,
                IsActive = true,
                IsSerialTracked = false
            });
            setup.StockBalances.Add(new StockBalance
            {
                ProductId = 120,
                WarehouseId = 1,
                OnHandQuantity = 24m,
                AvailableQuantity = 24m,
                ReservedQuantity = 0m
            });
            setup.Warehouses.Add(new Warehouse
            {
                Id = 99,
                WarehouseCode = "SYS_IN_TRANSIT",
                DisplayName = "Hàng đang chuyển",
                Kind = WarehouseKind.InTransit.ToString(),
                IsActive = true
            });
            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 700,
                DocumentCode = "ST-BASE-24",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = "Draft",
                TransporterUserId = 1,
                TransporterPhone = "0901234567",
                ExpectedArrivalAt = new DateTime(2026, 7, 14),
                TransferDate = new DateTime(2026, 7, 13),
                CreatedBy = 1,
                CreatedAt = new DateTime(2026, 7, 13),
                Lines = new List<StockTransferLine>
                {
                    new()
                    {
                        ProductId = 120,
                        UnitId = 1,
                        Quantity = 2m,
                        BaseQuantity = 24m
                    }
                }
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] rowVersion;
        int lineId;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var st = db.StockTransfers.Include(s => s.Lines).Single(s => s.Id == 700);
            rowVersion = st.RowVersion;
            lineId = st.Lines.Single().Id;
        }
        var v1 = await service.SubmitForApprovalAsync(700, rowVersion, 1, Guid.NewGuid());
        var v2 = await service.ApproveAsync(700, v1, 1, Guid.NewGuid());
        var handoverRowVersion = await service.ConfirmSourceHandoverAsync(700, v2, 1, Guid.NewGuid());
        var acceptRowVersion = await service.AcceptCarrierAsync(700, handoverRowVersion, handoverUserId: 1, "admin", "admin123", Guid.NewGuid());
        await service.ReceiveAsync(700, acceptRowVersion, 1, Guid.NewGuid(), new ReceiveTransferRequest(
            new List<ReceiveTransferLineItem>
            {
                new(lineId, 24m)
            }));

        using var verify = DatabaseHelper.CreateContext(connection);
        var source = verify.StockBalances.Single(balance => balance.ProductId == 120 && balance.WarehouseId == 1);
        var destination = verify.StockBalances.Single(balance => balance.ProductId == 120 && balance.WarehouseId == 2);
        Assert.Equal(0m, source.OnHandQuantity);
        Assert.Equal(0m, source.AvailableQuantity);
        Assert.Equal(24m, destination.OnHandQuantity);
        Assert.Equal(24m, destination.AvailableQuantity);
        var ledgers = verify.StockLedgers.Where(ledger => ledger.SourceDocumentId == 700).ToList();
        Assert.Equal(4, ledgers.Count);
        Assert.All(ledgers, ledger => Assert.Equal(24m, ledger.Quantity));
    }

    [Fact]
    public void Commit_propagates_second_writer_concurrency_conflict()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            setup.Database.EnsureCreated();
            setup.StockBalances.Add(new StockBalance
            {
                Id = 900,
                ProductId = 1,
                WarehouseId = 1,
                OnHandQuantity = 10m,
                AvailableQuantity = 10m,
                ReservedQuantity = 0m
            });
            setup.SaveChanges();
        }

        using var firstContext = DatabaseHelper.CreateContext(connection);
        using var secondContext = DatabaseHelper.CreateContext(connection);
        var first = new EfInventoryUnitOfWork(firstContext);
        var second = new EfInventoryUnitOfWork(secondContext);
        var firstSnapshot = first.FindBalance(1, 1)!;
        var secondSnapshot = second.FindBalance(1, 1)!;
        first.SaveBalance(firstSnapshot with { OnHandQuantity = 3m, AvailableQuantity = 3m });
        second.SaveBalance(secondSnapshot with { OnHandQuantity = 3m, AvailableQuantity = 3m });

        first.Commit();
        Assert.Throws<DbUpdateConcurrencyException>(() => second.Commit());
        using var verify = DatabaseHelper.CreateContext(connection);
        var persisted = verify.StockBalances.Single(balance => balance.Id == 900);
        Assert.Equal(3m, persisted.OnHandQuantity);
        Assert.Equal(3m, persisted.AvailableQuantity);
    }

    [Fact]
    public async Task Transfer_Approve_with_stale_rowversion_throws_concurrency_exception()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "Kho 2", IsActive = true });
            setup.Warehouses.Add(new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "Hàng đang chuyển", Kind = WarehouseKind.InTransit.ToString(), IsActive = true });
            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 801,
                DocumentCode = "ST-CONCURRENCY-1",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = "PendingApproval",
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var staleRowVersion = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };

        await Assert.ThrowsAnyAsync<Exception>(() =>
            service.ApproveAsync(801, staleRowVersion, 1, Guid.NewGuid()));
    }

    [Fact]
    public async Task Incident_mutations_throw_ArgumentException_when_rowversion_is_null_or_empty()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var req = new RecordIncidentRequest(TransferIncidentType.Damaged, 1, DateTime.UtcNow, "desc", new List<RecordIncidentLineItem> { new(1, 1m, null) }, null);

        // Record incident null/empty
        await Assert.ThrowsAsync<ArgumentException>(() => service.RecordIncidentAsync(1, 1, req, Guid.NewGuid(), null!));
        await Assert.ThrowsAsync<ArgumentException>(() => service.RecordIncidentAsync(1, 1, req, Guid.NewGuid(), Array.Empty<byte>()));

        // Approve incident null/empty
        await Assert.ThrowsAsync<ArgumentException>(() => service.ApproveIncidentAsync(1, 1, Guid.NewGuid(), null!, new byte[] { 1 }));
        await Assert.ThrowsAsync<ArgumentException>(() => service.ApproveIncidentAsync(1, 1, Guid.NewGuid(), new byte[] { 1 }, null!));
        await Assert.ThrowsAsync<ArgumentException>(() => service.ApproveIncidentAsync(1, 1, Guid.NewGuid(), Array.Empty<byte>(), new byte[] { 1 }));
        await Assert.ThrowsAsync<ArgumentException>(() => service.ApproveIncidentAsync(1, 1, Guid.NewGuid(), new byte[] { 1 }, Array.Empty<byte>()));

        // Reject incident null/empty
        await Assert.ThrowsAsync<ArgumentException>(() => service.RejectIncidentAsync(1, 1, "reason", Guid.NewGuid(), null!));
        await Assert.ThrowsAsync<ArgumentException>(() => service.RejectIncidentAsync(1, 1, "reason", Guid.NewGuid(), Array.Empty<byte>()));
    }

    [Fact]
    public async Task ReadPath_WarehouseScope_filters_and_blocks_unauthorized_warehouses()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int adminId, managerId, staffWh1Id, staffWh2Id, wh1Id, wh2Id, wh3Id, transfer1Id, transfer2Id, attId;

        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);

            var admin = new AppUser { Username = "admin_rd", FullName = "Admin Read", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = "hash" };
            var manager = new AppUser { Username = "mgr_rd", FullName = "Manager Read", RoleCode = "Quản lý", IsActive = true, PasswordHash = "hash" };
            var staff1 = new AppUser { Username = "staff_rd1", FullName = "Staff Read 1", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            var staff2 = new AppUser { Username = "staff_rd2", FullName = "Staff Read 2", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };

            var wh1 = new Warehouse { WarehouseCode = "WH_RD1", DisplayName = "Warehouse RD1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { WarehouseCode = "WH_RD2", DisplayName = "Warehouse RD2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh3 = new Warehouse { WarehouseCode = "WH_RD3", DisplayName = "Warehouse RD3", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var whTransit = new Warehouse { WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };

            setup.AppUsers.AddRange(admin, manager, staff1, staff2);
            setup.Warehouses.AddRange(wh1, wh2, wh3, whTransit);
            setup.SaveChanges();

            adminId = admin.Id;
            managerId = manager.Id;
            staffWh1Id = staff1.Id;
            staffWh2Id = staff2.Id;
            wh1Id = wh1.Id;
            wh2Id = wh2.Id;
            wh3Id = wh3.Id;

            // Assign staff1 -> WH1, staff2 -> WH3 (manager has NO explicit warehouse assignments)
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = staffWh1Id, WarehouseId = wh1Id, IsActive = true, CreatedBy = adminId, CreatedAt = DateTime.UtcNow });
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = staffWh2Id, WarehouseId = wh3Id, IsActive = true, CreatedBy = adminId, CreatedAt = DateTime.UtcNow });

            var p1 = new Product { ProductCode = "P_RD", DisplayName = "Product Read", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true };
            setup.Products.Add(p1);
            setup.SaveChanges();

            // Transfer 1: WH1 -> WH2
            var t1 = new StockTransfer
            {
                DocumentCode = "ST-RD-1",
                FromWarehouseId = wh1Id,
                ToWarehouseId = wh2Id,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = adminId,
                CreatedAt = DateTime.UtcNow
            };
            t1.Lines.Add(new StockTransferLine { ProductId = p1.Id, UnitId = 1, Quantity = 5, BaseQuantity = 5 });

            // Transfer 2: WH2 -> WH3
            var t2 = new StockTransfer
            {
                DocumentCode = "ST-RD-2",
                FromWarehouseId = wh2Id,
                ToWarehouseId = wh3Id,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = adminId,
                CreatedAt = DateTime.UtcNow
            };
            t2.Lines.Add(new StockTransferLine { ProductId = p1.Id, UnitId = 1, Quantity = 3, BaseQuantity = 3 });

            setup.StockTransfers.AddRange(t1, t2);
            setup.SaveChanges();

            transfer1Id = t1.Id;
            transfer2Id = t2.Id;

            var inc = new StockTransferIncident
            {
                StockTransferId = transfer2Id,
                Type = TransferIncidentType.Damaged.ToString(),
                Status = TransferIncidentStatus.Pending.ToString(),
                RecordedByUserId = adminId,
                OccurredAt = DateTime.UtcNow,
                RecordedAt = DateTime.UtcNow,
                Description = "Báo cáo sự cố hư hỏng"
            };
            var att = new StockTransferIncidentAttachment
            {
                Incident = inc,
                FileName = "proof.jpg",
                MediaType = "image/jpeg",
                ByteLength = 4,
                Sha256 = "abc",
                Content = new byte[] { 1, 2, 3, 4 },
                UploadedBy = adminId,
                UploadedAt = DateTime.UtcNow
            };
            setup.StockTransferIncidents.Add(inc);
            setup.StockTransferIncidentAttachments.Add(att);
            setup.AuditLogs.Add(new AuditLog { EntityName = "StockTransfer", EntityId = transfer2Id, ActionCode = "Create", PerformedBy = adminId, PerformedAt = DateTime.UtcNow });
            setup.SaveChanges();

            attId = att.Id;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        // 1. GetAll
        var adminAll = service.GetAll(adminId);
        Assert.Equal(2, adminAll.Count);

        var managerAll = service.GetAll(managerId);
        Assert.Equal(2, managerAll.Count); // Manager receives wildcard access

        var staff1All = service.GetAll(staffWh1Id);
        Assert.Single(staff1All);
        Assert.Equal(transfer1Id, staff1All[0].Id);

        var staff2All = service.GetAll(staffWh2Id);
        Assert.Single(staff2All);
        Assert.Equal(transfer2Id, staff2All[0].Id);

        // 2. GetById
        var t1ByStaff1 = service.GetById(transfer1Id, staffWh1Id);
        Assert.NotNull(t1ByStaff1);

        var t2ByManager = service.GetById(transfer2Id, managerId);
        Assert.NotNull(t2ByManager); // Manager wildcard

        var t2ByStaff1 = service.GetById(transfer2Id, staffWh1Id);
        Assert.Null(t2ByStaff1); // Fail-closed

        // 3. GetExecutionSummaryAsync
        var summaryManager = await service.GetExecutionSummaryAsync(transfer2Id, managerId);
        Assert.NotNull(summaryManager);

        var summaryStaff2 = await service.GetExecutionSummaryAsync(transfer2Id, staffWh2Id);
        Assert.NotNull(summaryStaff2);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GetExecutionSummaryAsync(transfer2Id, staffWh1Id));

        // 4. GetAuditLogsAsync
        var logsManager = await service.GetAuditLogsAsync(transfer2Id, managerId);
        Assert.NotEmpty(logsManager);

        var logsStaff2 = await service.GetAuditLogsAsync(transfer2Id, staffWh2Id);
        Assert.NotEmpty(logsStaff2);

        var logsStaff1 = await service.GetAuditLogsAsync(transfer2Id, staffWh1Id);
        Assert.Empty(logsStaff1);

        // 5. GetIncidentAttachmentContentAsync
        var contentManager = await service.GetIncidentAttachmentContentAsync(attId, managerId);
        Assert.NotEmpty(contentManager);

        var contentStaff2 = await service.GetIncidentAttachmentContentAsync(attId, staffWh2Id);
        Assert.NotEmpty(contentStaff2);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GetIncidentAttachmentContentAsync(attId, staffWh1Id));

        // 6. Fail-closed on invalid or inactive actor
        Assert.Throws<ArgumentException>(() => service.GetAll(0));
        Assert.Throws<ArgumentException>(() => service.GetAll(-1));
        Assert.Throws<UnauthorizedAccessException>(() => service.GetAll(99999));
    }

    [Fact]
    public void Receipt_with_serial_not_in_transit_status_throws_InventoryDomainException()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Nhân viên kho";

            var wh1 = new Warehouse { Id = 1, WarehouseCode = "WH1", DisplayName = "Kho 1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "Kho 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var whTransit = new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };
            var p1 = new Product { Id = 101, ProductCode = "P101", DisplayName = "Product 101", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true, IsSerialTracked = true };

            // Serial is at transit warehouse but status is InStock (illegal state)
            var serial = new ProductSerial
            {
                Id = 501,
                SerialNumber = "SN-ERR-001",
                ProductId = 101,
                CurrentWarehouseId = 99,
                CurrentStatus = SerialStatus.InStock.ToString()
            };

            setup.Warehouses.AddRange(wh2, whTransit);
            setup.Products.Add(p1);
            setup.ProductSerials.Add(serial);
            setup.StockBalances.Add(new StockBalance { WarehouseId = 99, ProductId = 101, OnHandQuantity = 1, AvailableQuantity = 0 });
            setup.StockBalances.Add(new StockBalance { WarehouseId = 2, ProductId = 101, OnHandQuantity = 0, AvailableQuantity = 0 });
            setup.SaveChanges();
        }

        using var db = DatabaseHelper.CreateContext(connection);
        var uow = new EfInventoryUnitOfWork(db);
        var postingService = new InventoryPostingService(uow, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var command = new PostStockTransferReceiptCommand(
            DocumentId: 100,
            InTransitWarehouseId: 99,
            ToWarehouseId: 2,
            Lines: new List<PostStockTransferReceiptLineCommand>
            {
                new(ProductId: 101, Quantity: 1m, SerialNumbers: new List<string> { "SN-ERR-001" })
            },
            PostedByUserId: 1
        );

        var ex = Assert.Throws<InventoryDomainException>(() => postingService.PostStockTransferReceipt(command));
        Assert.Contains("InTransit", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadPath_throws_UnauthorizedAccessException_when_user_has_no_transfer_capability()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int salesUserId;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            var salesUser = new AppUser { Username = "sales_nocap", FullName = "Sales No Cap", RoleCode = "Nhân viên bán hàng", IsActive = true, PasswordHash = "hash" };
            setup.AppUsers.Add(salesUser);
            setup.SaveChanges();
            salesUserId = salesUser.Id;

            // Even if assigned to warehouse, Sales user has no transfer capability
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = salesUserId, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Task.FromResult(service.GetAll(salesUserId)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Task.FromResult(service.GetById(1, salesUserId)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetAuditLogsAsync(1, salesUserId));
    }

    [Fact]
    public async Task GetAuditLogs_returns_empty_for_deleted_transfer_when_user_is_not_manager_or_admin()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int adminId, staffId;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            var admin = new AppUser { Username = "admin_aud", FullName = "Admin Aud", RoleCode = "Quản trị viên", IsActive = true, PasswordHash = "hash" };
            var staff = new AppUser { Username = "staff_aud", FullName = "Staff Aud", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            setup.AppUsers.AddRange(admin, staff);
            setup.SaveChanges();

            adminId = admin.Id;
            staffId = staff.Id;

            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = staffId, WarehouseId = 1, IsActive = true, CreatedBy = adminId, CreatedAt = DateTime.UtcNow });
            // Add orphaned audit log (e.g. transfer 9999 was deleted)
            setup.AuditLogs.Add(new AuditLog { EntityName = "StockTransfer", EntityId = 9999, ActionCode = "Create", PerformedBy = adminId, PerformedAt = DateTime.UtcNow, BeforeJson = "{\"secret\":\"data\"}" });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        // Staff (non-wildcard) cannot access audit logs of deleted transfer 9999
        var staffLogs = await service.GetAuditLogsAsync(9999, staffId);
        Assert.Empty(staffLogs);

        // Admin (wildcard) can view logs of deleted transfer
        var adminLogs = await service.GetAuditLogsAsync(9999, adminId);
        Assert.NotEmpty(adminLogs);
    }

    [Fact]
    public async Task Manager_can_withdraw_handover_without_warehouse_assignment()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int managerId, transferId;
        byte[] v2;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            var manager = new AppUser { Username = "mgr_wd", FullName = "Manager WD", RoleCode = "Quản lý", IsActive = true, PasswordHash = "hash" };
            var staffWh1 = new AppUser { Username = "staff_wh1_wd", FullName = "Staff WH1", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            setup.AppUsers.AddRange(manager, staffWh1);

            var wh1 = new Warehouse { Id = 10, WarehouseCode = "WH_WD1", DisplayName = "WH WD1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { Id = 11, WarehouseCode = "WH_WD2", DisplayName = "WH WD2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var whTransit = new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };
            var p1 = new Product { Id = 201, ProductCode = "P201", DisplayName = "P201", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true };

            setup.Warehouses.AddRange(wh1, wh2, whTransit);
            setup.Products.Add(p1);
            setup.StockBalances.Add(new StockBalance { WarehouseId = 10, ProductId = 201, OnHandQuantity = 10, AvailableQuantity = 10 });
            setup.SaveChanges();

            managerId = manager.Id;
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = staffWh1.Id, WarehouseId = 10, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });

            var transfer = new StockTransfer
            {
                DocumentCode = "ST-WD-01",
                FromWarehouseId = 10,
                ToWarehouseId = 11,
                Status = StockTransferStatus.Approved.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = staffWh1.Id,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine>
                {
                    new() { ProductId = 201, UnitId = 1, Quantity = 2, BaseQuantity = 2 }
                }
            };
            setup.StockTransfers.Add(transfer);
            setup.SaveChanges();

            transferId = transfer.Id;
            v2 = transfer.RowVersion;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var v3 = await service.ConfirmSourceHandoverAsync(transferId, v2, 1, Guid.NewGuid());

        // Manager has no assignment to warehouse 10, but can withdraw handover system-wide
        var v4 = await service.WithdrawSourceHandoverAsync(transferId, v3, managerId, "Thu hoi ban giao", Guid.NewGuid());
        Assert.NotNull(v4);
    }

    [Fact]
    public async Task Cancel_is_only_allowed_for_Approved_transfers_by_Manager()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int managerId, staffId, draftTransferId, approvedTransferId;
        byte[] draftV, approvedV;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            var manager = new AppUser { Username = "mgr_can", FullName = "Manager Can", RoleCode = "Quản lý", IsActive = true, PasswordHash = "hash" };
            var staff = new AppUser { Username = "staff_can", FullName = "Staff Can", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "hash" };
            setup.AppUsers.AddRange(manager, staff);

            var wh1 = new Warehouse { Id = 20, WarehouseCode = "WH_C1", DisplayName = "WH C1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { Id = 21, WarehouseCode = "WH_C2", DisplayName = "WH C2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var p1 = new Product { Id = 301, ProductCode = "P301", DisplayName = "P301", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true };

            setup.Warehouses.AddRange(wh1, wh2);
            setup.Products.Add(p1);
            setup.StockBalances.Add(new StockBalance { WarehouseId = 20, ProductId = 301, OnHandQuantity = 10, AvailableQuantity = 10, ReservedQuantity = 2 });
            setup.SaveChanges();

            managerId = manager.Id;
            staffId = staff.Id;
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = staff.Id, WarehouseId = 20, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });

            var draft = new StockTransfer
            {
                DocumentCode = "ST-DRAFT-CAN",
                FromWarehouseId = 20,
                ToWarehouseId = 21,
                Status = StockTransferStatus.Draft.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = staff.Id,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { new() { ProductId = 301, UnitId = 1, Quantity = 2, BaseQuantity = 2 } }
            };

            var approved = new StockTransfer
            {
                DocumentCode = "ST-APP-CAN",
                FromWarehouseId = 20,
                ToWarehouseId = 21,
                Status = StockTransferStatus.Approved.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = staff.Id,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { new() { ProductId = 301, UnitId = 1, Quantity = 2, BaseQuantity = 2 } }
            };

            setup.StockTransfers.AddRange(draft, approved);
            setup.SaveChanges();

            draftTransferId = draft.Id;
            draftV = draft.RowVersion;
            approvedTransferId = approved.Id;
            approvedV = approved.RowVersion;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        // 1. Attempting to cancel a Draft transfer throws InventoryDomainException
        await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.CancelAsync(draftTransferId, draftV, managerId, "Huy draft", Guid.NewGuid()));

        // 2. Staff attempting to cancel Approved transfer throws InvalidOperationException (unauthorized)
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CancelAsync(approvedTransferId, approvedV, staffId, "Staff huy", Guid.NewGuid()));

        // 3. Manager cancelling Approved transfer succeeds and transitions to Cancelled
        var cancelledV = await service.CancelAsync(approvedTransferId, approvedV, managerId, "Manager huy", Guid.NewGuid());
        Assert.NotNull(cancelledV);

        var verify = service.GetById(approvedTransferId, managerId);
        Assert.Equal(StockTransferStatus.Cancelled.ToString(), verify!.Status);
    }

    [Fact]
    public async Task Destination_staff_cannot_hijack_draft_by_changing_source_warehouse()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int draftId, destStaffId;
        byte[] draftRowVersion;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            var sourceStaff = new AppUser { Username = "src_staff", FullName = "Source Staff", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };
            var destStaff = new AppUser { Username = "dest_staff", FullName = "Dest Staff", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };
            setup.AppUsers.AddRange(sourceStaff, destStaff);

            var wh1 = new Warehouse { Id = 31, WarehouseCode = "WH_SRC", DisplayName = "WH Source", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { Id = 32, WarehouseCode = "WH_DEST", DisplayName = "WH Dest", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var p1 = new Product { Id = 401, ProductCode = "P401", DisplayName = "P401", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true };

            setup.Warehouses.AddRange(wh1, wh2);
            setup.Products.Add(p1);
            setup.StockBalances.Add(new StockBalance { WarehouseId = 31, ProductId = 401, OnHandQuantity = 10, AvailableQuantity = 10 });
            setup.StockBalances.Add(new StockBalance { WarehouseId = 32, ProductId = 401, OnHandQuantity = 10, AvailableQuantity = 10 });
            setup.SaveChanges();

            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = sourceStaff.Id, WarehouseId = 31, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = destStaff.Id, WarehouseId = 32, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });

            var draft = new StockTransfer
            {
                DocumentCode = "ST-HIJACK-01",
                FromWarehouseId = 31,
                ToWarehouseId = 32,
                Status = StockTransferStatus.Draft.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = sourceStaff.Id,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { new() { ProductId = 401, UnitId = 1, Quantity = 2, BaseQuantity = 2 } }
            };
            setup.StockTransfers.Add(draft);
            setup.SaveChanges();

            draftId = draft.Id;
            destStaffId = destStaff.Id;
            draftRowVersion = draft.RowVersion;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        // Destination staff attempts to edit draft by swapping FromWarehouseId to their own warehouse (32)
        var modifiedDraft = new StockTransfer
        {
            Id = draftId,
            DocumentCode = "ST-HIJACK-01",
            FromWarehouseId = 32, // Changing source warehouse
            ToWarehouseId = 31,
            TransferDate = DateTime.UtcNow,
            RowVersion = draftRowVersion,
            Lines = new List<StockTransferLine> { new() { ProductId = 401, UnitId = 1, Quantity = 2, BaseQuantity = 2 } }
        };

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.SaveDraftAsync(modifiedDraft, modifiedDraft.Lines.ToList(), destStaffId, Guid.NewGuid()));
        Assert.Contains("Kho xuất hiện tại", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Create_and_Edit_draft_logs_accurate_audit_entries_with_valid_entity_id_and_diff()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int staffId;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            var staff = new AppUser { Username = "audit_staff", FullName = "Audit Staff", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };
            setup.AppUsers.Add(staff);

            var wh1 = new Warehouse { Id = 41, WarehouseCode = "WH_AUD1", DisplayName = "WH AUD1", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var wh2 = new Warehouse { Id = 42, WarehouseCode = "WH_AUD2", DisplayName = "WH AUD2", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var p1 = new Product { Id = 501, ProductCode = "P501", DisplayName = "P501", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true };

            setup.Warehouses.AddRange(wh1, wh2);
            setup.Products.Add(p1);
            setup.StockBalances.Add(new StockBalance { WarehouseId = 41, ProductId = 501, OnHandQuantity = 10, AvailableQuantity = 10 });
            setup.SaveChanges();

            staffId = staff.Id;
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = staff.Id, WarehouseId = 41, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        // 1. Create Draft
        var newTransfer = new StockTransfer
        {
            DocumentCode = "ST-AUD-TEST",
            FromWarehouseId = 41,
            ToWarehouseId = 42,
            TransferDate = DateTime.UtcNow,
            Notes = "Ghi chu goc",
            Lines = new List<StockTransferLine> { new() { ProductId = 501, UnitId = 1, Quantity = 2, BaseQuantity = 2 } }
        };

        await service.SaveDraftAsync(newTransfer, newTransfer.Lines.ToList(), staffId, Guid.NewGuid());
        var createdId = newTransfer.Id;
        Assert.True(createdId > 0);

        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var createLog = await db.AuditLogs.FirstOrDefaultAsync(a => a.EntityName == "StockTransfer" && a.ActionCode == "CreateStockTransfer");
            Assert.NotNull(createLog);
            Assert.Equal(createdId, createLog.EntityId);
            Assert.Null(createLog.BeforeJson);
            Assert.NotNull(createLog.AfterJson);
        }

        // 2. Edit Draft
        newTransfer.Notes = "Ghi chu cap nhat";
        await service.SaveDraftAsync(newTransfer, newTransfer.Lines.ToList(), staffId, Guid.NewGuid());

        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var editLog = await db.AuditLogs.FirstOrDefaultAsync(a => a.EntityName == "StockTransfer" && a.ActionCode == "EditStockTransfer");
            Assert.NotNull(editLog);
            Assert.Equal(createdId, editLog.EntityId);
            Assert.NotNull(editLog.BeforeJson);
            Assert.NotNull(editLog.AfterJson);
            Assert.NotEqual(editLog.BeforeJson, editLog.AfterJson);
            Assert.Contains("Ghi chu goc", editLog.BeforeJson);
            Assert.Contains("Ghi chu cap nhat", editLog.AfterJson);
        }
    }

    [Fact]
    public async Task ReceiveAsync_and_RecordIncidentAsync_support_idempotent_replays_and_valid_incident_audit_id()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int transferId, staffDestId, driverId;
        byte[] inTransitRowVersion;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);

            var driver = new AppUser { Username = "driver_idem", FullName = "Driver Idem", RoleCode = "Tài xế", IsActive = true, PasswordHash = "h" };
            var destStaff = new AppUser { Username = "dest_staff_idem", FullName = "Dest Staff Idem", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };
            setup.AppUsers.AddRange(driver, destStaff);

            var inTransitWh = new Warehouse { Id = 50, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true };
            var whFrom = new Warehouse { Id = 51, WarehouseCode = "WH_FROM_IDEM", DisplayName = "WH From", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var whTo = new Warehouse { Id = 52, WarehouseCode = "WH_TO_IDEM", DisplayName = "WH To", Kind = WarehouseKind.Physical.ToString(), IsActive = true };
            var p1 = new Product { Id = 601, ProductCode = "P601", DisplayName = "P601", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true };

            setup.Warehouses.AddRange(inTransitWh, whFrom, whTo);
            setup.Products.Add(p1);
            setup.StockBalances.Add(new StockBalance { WarehouseId = 50, ProductId = 601, OnHandQuantity = 10, AvailableQuantity = 10 });
            setup.StockBalances.Add(new StockBalance { WarehouseId = 52, ProductId = 601, OnHandQuantity = 0, AvailableQuantity = 0 });
            setup.SaveChanges();

            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = destStaff.Id, WarehouseId = 52, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });

            var transfer = new StockTransfer
            {
                DocumentCode = "ST-IDEM-01",
                FromWarehouseId = 51,
                ToWarehouseId = 52,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                TransporterUserId = driver.Id,
                TransporterPhone = "0900000000",
                ExpectedArrivalAt = DateTime.UtcNow.AddDays(1),
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { new() { Id = 1, ProductId = 601, UnitId = 1, Quantity = 5, BaseQuantity = 5 } }
            };
            setup.StockTransfers.Add(transfer);
            setup.SaveChanges();

            transferId = transfer.Id;
            staffDestId = destStaff.Id;
            driverId = driver.Id;
            inTransitRowVersion = transfer.RowVersion;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        // 1. Test RecordIncidentAsync creates valid incident ID in AuditLog and handles idempotent replay
        var incidentOpId = Guid.NewGuid();
        var incidentReq = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            driverId,
            DateTime.UtcNow,
            "Hang bi hu hong khi van chuyen",
            new List<RecordIncidentLineItem>
            {
                new(1, 1, new List<int>())
            },
            new List<RecordIncidentAttachmentItem>
            {
                new("evidence.jpg", "image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0x00 })
            }
        );

        var incId1 = await service.RecordIncidentAsync(transferId, staffDestId, incidentReq, incidentOpId, inTransitRowVersion);
        Assert.True(incId1 > 0);

        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var auditIncident = await db.AuditLogs.FirstOrDefaultAsync(a => a.ActionCode == "RecordStockTransferIncident");
            Assert.NotNull(auditIncident);
            Assert.Equal(transferId, auditIncident.EntityId);
            Assert.Contains($"\"Id\":{incId1}", auditIncident.AfterJson);
        }

        // Replaying same operation ID returns same incident ID without creating a new incident
        var incId2 = await service.RecordIncidentAsync(transferId, staffDestId, incidentReq, incidentOpId, inTransitRowVersion);
        Assert.Equal(incId1, incId2);

        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var incidentCount = await db.StockTransferIncidents.CountAsync(i => i.StockTransferId == transferId);
            Assert.Equal(1, incidentCount);
        }

        // 2. Test ReceiveAsync handles idempotent replay
        var receiveOpId = Guid.NewGuid();
        var receiveReq = new ReceiveTransferRequest(
            new List<ReceiveTransferLineItem>
            {
                new(1, 2, new List<int>())
            },
            "Nhan hang dot 1"
        );

        var latestTransfer = service.GetById(transferId, staffDestId);
        Assert.NotNull(latestTransfer);

        var receiveV1 = await service.ReceiveAsync(transferId, latestTransfer.RowVersion, staffDestId, receiveOpId, receiveReq);
        Assert.NotNull(receiveV1);

        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var receiptCount = await db.StockTransferReceipts.CountAsync(r => r.StockTransferId == transferId);
            Assert.Equal(1, receiptCount);
        }

        // Replaying same receive operation ID returns same result without creating extra receipt
        var receiveV2 = await service.ReceiveAsync(transferId, receiveV1, staffDestId, receiveOpId, receiveReq);
        Assert.NotNull(receiveV2);

        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var receiptCount = await db.StockTransferReceipts.CountAsync(r => r.StockTransferId == transferId);
            Assert.Equal(1, receiptCount);
        }
    }

    [Fact]
    public async Task SaveDraft_And_Mutations_Support_Idempotent_Replay_Via_OperationLedger()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int whSourceId, whDestId, driverId, managerId;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            var wh1 = new Warehouse { WarehouseCode = "WH_S", DisplayName = "Source WH", IsActive = true, Kind = WarehouseKind.Physical.ToString() };
            var wh2 = new Warehouse { WarehouseCode = "WH_D", DisplayName = "Dest WH", IsActive = true, Kind = WarehouseKind.Physical.ToString() };
            db.Warehouses.AddRange(wh1, wh2);

            var driver = new AppUser { Username = "driver_replay", FullName = "Driver Replay", PasswordHash = "hash", RoleCode = "Nhân viên", IsActive = true };
            var manager = new AppUser { Username = "manager_replay", FullName = "Manager Replay", PasswordHash = "hash", RoleCode = "Quản lý", IsActive = true };
            db.AppUsers.AddRange(driver, manager);
            await db.SaveChangesAsync();

            whSourceId = wh1.Id;
            whDestId = wh2.Id;
            driverId = driver.Id;
            managerId = manager.Id;

            var product = new Product
            {
                Id = 1,
                ProductCode = "P01",
                DisplayName = "Product 01",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                DefaultPrice = 100m,
                IsActive = true,
                IsSerialTracked = false
            };
            var balance = new StockBalance
            {
                ProductId = 1,
                WarehouseId = whSourceId,
                OnHandQuantity = 100m,
                AvailableQuantity = 100m,
                ReservedQuantity = 0m
            };
            db.Products.Add(product);
            db.StockBalances.Add(balance);

            db.AppUserWarehouses.AddRange(
                new AppUserWarehouse { AppUserId = managerId, WarehouseId = whSourceId, IsActive = true, CreatedBy = managerId, CreatedAt = DateTime.UtcNow },
                new AppUserWarehouse { AppUserId = managerId, WarehouseId = whDestId, IsActive = true, CreatedBy = managerId, CreatedAt = DateTime.UtcNow }
            );
            await db.SaveChangesAsync();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        // 1. Create draft with OperationId
        var createOpId = Guid.NewGuid();
        var transfer = new StockTransfer
        {
            DocumentCode = "ST-IDEMP-01",
            FromWarehouseId = whSourceId,
            ToWarehouseId = whDestId,
            TransferDate = DateTime.Today,
            TransporterUserId = driverId,
            TransporterPhone = "0912345678",
            ExpectedArrivalAt = DateTime.Today.AddDays(2),
            Status = StockTransferStatus.Draft.ToString()
        };
        var lines = new List<StockTransferLine>
        {
            new() { ProductId = 1, UnitId = 1, Quantity = 5, BaseQuantity = 5 }
        };

        await service.SaveDraftAsync(transfer, lines, managerId, createOpId);
        var transferId = transfer.Id;
        var rowVersion1 = transfer.RowVersion;
        Assert.True(transferId > 0);
        Assert.NotNull(rowVersion1);

        // Replay create draft with same OperationId returns same transfer
        var replayTransfer = new StockTransfer
        {
            DocumentCode = "ST-IDEMP-01",
            FromWarehouseId = whSourceId,
            ToWarehouseId = whDestId,
            TransferDate = DateTime.Today,
            TransporterUserId = driverId,
            TransporterPhone = "0912345678",
            ExpectedArrivalAt = DateTime.Today.AddDays(2),
            Status = StockTransferStatus.Draft.ToString()
        };
        await service.SaveDraftAsync(replayTransfer, lines, managerId, createOpId);
        Assert.Equal(transferId, replayTransfer.Id);

        // 2. Edit draft with OperationId
        var editOpId = Guid.NewGuid();
        transfer.Notes = "Updated draft notes";
        await service.SaveDraftAsync(transfer, lines, managerId, editOpId);
        var rowVersion2 = transfer.RowVersion;
        Assert.NotNull(rowVersion2);

        // Replay edit draft with same OperationId returns same result
        await service.SaveDraftAsync(transfer, lines, managerId, editOpId);
        Assert.Equal(transferId, transfer.Id);

        // 3. Submit for approval idempotency
        var submitOpId = Guid.NewGuid();
        var submitRv1 = await service.SubmitForApprovalAsync(transferId, transfer.RowVersion, managerId, submitOpId);
        var submitRv2 = await service.SubmitForApprovalAsync(transferId, submitRv1, managerId, submitOpId);
        Assert.Equal(submitRv1, submitRv2);

        // 4. Approve idempotency
        var approveOpId = Guid.NewGuid();
        var approveRv1 = await service.ApproveAsync(transferId, submitRv1, managerId, approveOpId);
        var approveRv2 = await service.ApproveAsync(transferId, approveRv1, managerId, approveOpId);
        Assert.Equal(approveRv1, approveRv2);

        // 5. Confirm handover idempotency
        var handoverOpId = Guid.NewGuid();
        var handoverRv1 = await service.ConfirmSourceHandoverAsync(transferId, approveRv1, managerId, handoverOpId);
        var handoverRv2 = await service.ConfirmSourceHandoverAsync(transferId, handoverRv1, managerId, handoverOpId);
        Assert.Equal(handoverRv1, handoverRv2);
    }

    [Fact]
    public async Task Replay_fails_when_user_warehouse_scope_is_revoked()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        int userId, whId, transferId;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            var wh = new Warehouse { WarehouseCode = "WH_REVOKE", DisplayName = "Revoke WH", IsActive = true, Kind = WarehouseKind.Physical.ToString() };
            var wh2 = new Warehouse { WarehouseCode = "WH_DEST2", DisplayName = "Dest WH 2", IsActive = true, Kind = WarehouseKind.Physical.ToString() };
            db.Warehouses.AddRange(wh, wh2);

            var staff = new AppUser { Username = "staff_revoke", FullName = "Staff Revoke", PasswordHash = "hash", RoleCode = "Nhân viên kho", IsActive = true };
            db.AppUsers.Add(staff);
            await db.SaveChangesAsync();

            userId = staff.Id;
            whId = wh.Id;

            db.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = userId, WarehouseId = whId, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            var st = new StockTransfer
            {
                DocumentCode = "ST-REVOKE-01",
                FromWarehouseId = whId,
                ToWarehouseId = wh2.Id,
                TransferDate = DateTime.Today,
                Status = StockTransferStatus.Approved.ToString()
            };
            db.StockTransfers.Add(st);
            await db.SaveChangesAsync();
            transferId = st.Id;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var handoverOpId = Guid.NewGuid();
        byte[] rv;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rv = (await db.StockTransfers.FindAsync(transferId))!.RowVersion;
        }

        // First attempt succeeds
        var newRv = await service.ConfirmSourceHandoverAsync(transferId, rv, userId, handoverOpId);

        // Revoke user's warehouse assignment
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var assignment = await db.AppUserWarehouses.FirstAsync(a => a.AppUserId == userId && a.WarehouseId == whId);
            assignment.IsActive = false;
            await db.SaveChangesAsync();
        }

        // Replay with revoked scope MUST fail
        await Assert.ThrowsAnyAsync<InventoryDomainException>(() =>
            service.ConfirmSourceHandoverAsync(transferId, newRv, userId, handoverOpId));
    }

    [Fact]
    public async Task Delete_draft_supports_idempotent_replay_after_deletion()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        int userId, whId, transferId;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            userId = 1; // manager/admin
            whId = 1;

            var st = new StockTransfer
            {
                DocumentCode = "ST-DEL-01",
                FromWarehouseId = whId,
                ToWarehouseId = 1,
                TransferDate = DateTime.Today,
                Status = StockTransferStatus.Draft.ToString()
            };
            db.StockTransfers.Add(st);
            await db.SaveChangesAsync();
            transferId = st.Id;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var deleteOpId = Guid.NewGuid();
        byte[] rv;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rv = (await db.StockTransfers.FindAsync(transferId))!.RowVersion;
        }

        // First delete succeeds
        await service.DeleteAsync(transferId, rv, userId, deleteOpId);

        // Verify entity is deleted from DB
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var entity = await db.StockTransfers.FindAsync(transferId);
            Assert.Null(entity);
        }

        // Replay delete with same operationId MUST succeed idempotently (not throw "not found")
        await service.DeleteAsync(transferId, rv, userId, deleteOpId);
    }

    [Fact]
    public async Task Replay_with_different_entity_or_actor_is_rejected()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        int user1Id, user2Id, transfer1Id, transfer2Id;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            var u1 = db.AppUsers.Find(1)!;
            var u2 = db.AppUsers.Find(2)!;
            user1Id = u1.Id;
            user2Id = u2.Id;

            var wh2 = new Warehouse { WarehouseCode = "WH_DEST_REPLAY", DisplayName = "Dest WH", IsActive = true, Kind = WarehouseKind.Physical.ToString() };
            db.Warehouses.Add(wh2);
            await db.SaveChangesAsync();

            var st1 = new StockTransfer { DocumentCode = "ST-RP-01", FromWarehouseId = 1, ToWarehouseId = wh2.Id, TransferDate = DateTime.Today, Status = StockTransferStatus.PendingApproval.ToString(), Lines = new List<StockTransferLine>() };
            var st2 = new StockTransfer { DocumentCode = "ST-RP-02", FromWarehouseId = 1, ToWarehouseId = wh2.Id, TransferDate = DateTime.Today, Status = StockTransferStatus.PendingApproval.ToString(), Lines = new List<StockTransferLine>() };
            db.StockTransfers.AddRange(st1, st2);
            await db.SaveChangesAsync();
            transfer1Id = st1.Id;
            transfer2Id = st2.Id;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var approveOpId = Guid.NewGuid();
        byte[] rv1, rv2;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rv1 = (await db.StockTransfers.FindAsync(transfer1Id))!.RowVersion;
            rv2 = (await db.StockTransfers.FindAsync(transfer2Id))!.RowVersion;
        }

        // Approve transfer 1 with approveOpId by user 1
        await service.ApproveAsync(transfer1Id, rv1, user1Id, approveOpId);

        // Replay with DIFFERENT entity (transfer 2) MUST throw InventoryDomainException
        await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ApproveAsync(transfer2Id, rv2, user1Id, approveOpId));

        // Replay with DIFFERENT actor (user 2) on transfer 1 MUST throw InventoryDomainException
        await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ApproveAsync(transfer1Id, rv1, user2Id, approveOpId));
    }

    [Fact]
    public async Task Replay_with_different_payload_is_rejected()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        int userId, transferId;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            userId = 1;
            var wh2 = new Warehouse { WarehouseCode = "WH_DEST_FP", DisplayName = "Dest WH", IsActive = true, Kind = WarehouseKind.Physical.ToString() };
            db.Warehouses.Add(wh2);
            var st = new StockTransfer { DocumentCode = "ST-FP-01", FromWarehouseId = 1, ToWarehouseId = wh2.Id, TransferDate = DateTime.Today, Status = StockTransferStatus.PendingApproval.ToString(), Lines = new List<StockTransferLine>() };
            db.StockTransfers.Add(st);
            await db.SaveChangesAsync();
            transferId = st.Id;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var rejectOpId = Guid.NewGuid();
        byte[] rv;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rv = (await db.StockTransfers.FindAsync(transferId))!.RowVersion;
        }

        // First reject with Reason A
        await service.RejectAsync(transferId, rv, userId, "Reason A", rejectOpId);

        // Replay with SAME OperationId but DIFFERENT Reason B MUST throw InventoryDomainException
        await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.RejectAsync(transferId, rv, userId, "Reason B (altered)", rejectOpId));
    }

    [Fact]
    public async Task SaveDraft_replay_with_different_Payload_is_rejected()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        int userId, whSourceId, whDestId;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            userId = 1;
            whSourceId = 1;
            var wh2 = new Warehouse { WarehouseCode = "WH_DEST_BQ", DisplayName = "Dest WH", IsActive = true, Kind = WarehouseKind.Physical.ToString() };
            db.Warehouses.Add(wh2);
            db.Products.Add(new Product
            {
                Id = 101,
                ProductCode = "P-BQ-01",
                DisplayName = "Product BQ",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                IsActive = true,
                IsSerialTracked = false
            });
            await db.SaveChangesAsync();
            whDestId = wh2.Id;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var saveOpId = Guid.NewGuid();

        var st = new StockTransfer
        {
            DocumentCode = "ST-BQ-01",
            FromWarehouseId = whSourceId,
            ToWarehouseId = whDestId,
            TransferDate = DateTime.Today,
            Status = StockTransferStatus.Draft.ToString()
        };
        var lines1 = new List<StockTransferLine>
        {
            new() { ProductId = 101, UnitId = 1, Quantity = 5m, BaseQuantity = 5m }
        };

        // First SaveDraft with BaseQuantity = 5
        await service.SaveDraftAsync(st, lines1, userId, saveOpId);

        // Replay with SAME OperationId, but DIFFERENT Quantity MUST throw InventoryDomainException
        var lines2 = new List<StockTransferLine>
        {
            new() { ProductId = 101, UnitId = 1, Quantity = 10m, BaseQuantity = 10m }
        };
        await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.SaveDraftAsync(st, lines2, userId, saveOpId));
    }

    [Fact]
    public async Task RecordIncident_replay_with_different_OccurredAt_or_Attachment_is_rejected()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        int userId, transferId, driverId;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            userId = 1;
            driverId = 10;
            var driver = new AppUser { Id = driverId, Username = "driver_inc", FullName = "Driver Inc", PasswordHash = "hash", RoleCode = "Nhân viên", IsActive = true };
            db.AppUsers.Add(driver);

            var wh2 = new Warehouse { WarehouseCode = "WH_DEST_INC", DisplayName = "Dest WH", IsActive = true, Kind = WarehouseKind.Physical.ToString() };
            var inTransit = new Warehouse { WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", IsActive = true, Kind = WarehouseKind.InTransit.ToString() };
            db.Warehouses.AddRange(wh2, inTransit);

            db.Products.Add(new Product { Id = 201, ProductCode = "P-INC-01", DisplayName = "Product Inc", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true, IsSerialTracked = false });
            await db.SaveChangesAsync();

            var line = new StockTransferLine { Id = 501, StockTransferId = 701, ProductId = 201, UnitId = 1, Quantity = 10m, BaseQuantity = 10m };
            var st = new StockTransfer
            {
                Id = 701,
                DocumentCode = "ST-INC-01",
                FromWarehouseId = 1,
                ToWarehouseId = wh2.Id,
                TransferDate = DateTime.Today,
                Status = StockTransferStatus.InTransit.ToString(),
                TransporterUserId = driverId,
                Lines = new List<StockTransferLine> { line }
            };
            db.StockTransfers.Add(st);
            await db.SaveChangesAsync();
            transferId = st.Id;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var incidentOpId = Guid.NewGuid();
        byte[] rv;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rv = (await db.StockTransfers.FindAsync(transferId))!.RowVersion;
        }

        var validJpeg1 = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 };
        var validJpeg2 = new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x10, 0x4A, 0x46, 0x99 };

        var req1 = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            driverId,
            new DateTime(2026, 9, 1, 10, 0, 0, DateTimeKind.Utc),
            "Damaged in transit",
            new List<RecordIncidentLineItem> { new(501, 2m) },
            new List<RecordIncidentAttachmentItem> { new("photo1.jpg", "image/jpeg", validJpeg1) }
        );

        // First record incident succeeds
        var incidentId = await service.RecordIncidentAsync(transferId, userId, req1, incidentOpId, rv);
        Assert.True(incidentId > 0);

        // Replay with DIFFERENT OccurredAt MUST throw InventoryDomainException
        var reqDifferentTime = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            driverId,
            new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc), // changed time
            "Damaged in transit",
            new List<RecordIncidentLineItem> { new(501, 2m) },
            new List<RecordIncidentAttachmentItem> { new("photo1.jpg", "image/jpeg", validJpeg1) }
        );
        await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.RecordIncidentAsync(transferId, userId, reqDifferentTime, incidentOpId, rv));

        // Replay with DIFFERENT Attachment Content MUST throw InventoryDomainException
        var reqDifferentPhoto = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            driverId,
            new DateTime(2026, 9, 1, 10, 0, 0, DateTimeKind.Utc),
            "Damaged in transit",
            new List<RecordIncidentLineItem> { new(501, 2m) },
            new List<RecordIncidentAttachmentItem> { new("photo1.jpg", "image/jpeg", validJpeg2) } // changed content
        );
        await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.RecordIncidentAsync(transferId, userId, reqDifferentPhoto, incidentOpId, rv));
    }

    [Fact]
    public async Task ReceiveAsync_stale_rowversion_throws_database_write_conflict_exception()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int transferId, lineId;
        byte[] initialRowVersion;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });

            setup.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "WH 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true });
            setup.Warehouses.Add(new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true });

            setup.Products.Add(new Product { Id = 810, ProductCode = "P810", DisplayName = "P810", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true });
            setup.StockBalances.Add(new StockBalance { ProductId = 810, WarehouseId = 99, OnHandQuantity = 10m, AvailableQuantity = 0m, ReservedQuantity = 0m });

            var line = new StockTransferLine { Id = 1810, ProductId = 810, UnitId = 1, Quantity = 10m, BaseQuantity = 10m };
            var transfer = new StockTransfer
            {
                Id = 1810,
                DocumentCode = "ST-STALE-RV",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { line }
            };
            setup.StockTransfers.Add(transfer);
            setup.SaveChanges();

            transferId = transfer.Id;
            lineId = line.Id;
            initialRowVersion = transfer.RowVersion;
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        // Advance the transfer's row version by receiving 2 units
        var updatedRowVersion = await service.ReceiveAsync(transferId, initialRowVersion, userId: 1, operationId: Guid.NewGuid(),
            new ReceiveTransferRequest(new List<ReceiveTransferLineItem> { new(lineId, 2m) }));
        Assert.NotEqual(initialRowVersion, updatedRowVersion);

        // Attempting to receive again using the STALE initialRowVersion must throw DatabaseWriteConflictException
        await Assert.ThrowsAsync<DatabaseWriteConflictException>(() =>
            service.ReceiveAsync(transferId, initialRowVersion, userId: 1, operationId: Guid.NewGuid(),
                new ReceiveTransferRequest(new List<ReceiveTransferLineItem> { new(lineId, 2m) })));
    }

    [Fact]
    public async Task ReceiveAsync_rejects_staff_without_dest_warehouse_access()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        int transferId, lineId, otherStaffId;
        byte[] rowVersion;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            var otherStaff = new AppUser { Username = "other_staff_recv", FullName = "Other Staff", RoleCode = "Nhân viên kho", IsActive = true, PasswordHash = "h" };
            setup.AppUsers.Add(otherStaff);

            setup.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "WH 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true });
            setup.Warehouses.Add(new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true });

            setup.Products.Add(new Product { Id = 811, ProductCode = "P811", DisplayName = "P811", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true });
            setup.StockBalances.Add(new StockBalance { ProductId = 811, WarehouseId = 99, OnHandQuantity = 10m, AvailableQuantity = 0m, ReservedQuantity = 0m });

            var line = new StockTransferLine { Id = 1811, ProductId = 811, UnitId = 1, Quantity = 10m, BaseQuantity = 10m };
            var transfer = new StockTransfer
            {
                Id = 1811,
                DocumentCode = "ST-NO-DEST-SCOPE",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { line }
            };
            setup.StockTransfers.Add(transfer);
            setup.SaveChanges();

            transferId = transfer.Id;
            lineId = line.Id;
            rowVersion = transfer.RowVersion;
            otherStaffId = otherStaff.Id;

            // Assign staff to WH 1 (source), but NOT WH 2 (destination)
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = otherStaffId, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ReceiveAsync(transferId, rowVersion, userId: otherStaffId, operationId: Guid.NewGuid(),
                new ReceiveTransferRequest(new List<ReceiveTransferLineItem> { new(lineId, 2m) })));
        Assert.Contains("không được phân quyền thao tác tại kho nhập", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
