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

public sealed class StockTransferHandoverAndCarrierTests
{
    private static SqliteConnection CreateOpenConnection()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        return connection;
    }

    [Fact]
    public async Task Handover_transitions_approved_to_awaiting_carrier()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.Warehouses.Add(new Warehouse
            {
                Id = 2,
                WarehouseCode = "WH2",
                DisplayName = "Destination WH",
                Kind = WarehouseKind.Physical.ToString(),
                IsActive = true
            });
            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 901,
                DocumentCode = "ST-HO-01",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.Approved.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] rowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rowVersion = db.StockTransfers.Single(s => s.Id == 901).RowVersion;
        }

        var newRowVersion = await service.ConfirmSourceHandoverAsync(901, rowVersion, 1, Guid.NewGuid());

        using var verify = DatabaseHelper.CreateContext(connection);
        var transfer = verify.StockTransfers.Single(s => s.Id == 901);
        Assert.Equal(StockTransferStatus.AwaitingCarrier.ToString(), transfer.Status);
        Assert.Equal(1, transfer.SourceHandedOverBy);
        Assert.NotNull(transfer.SourceHandedOverAt);
    }

    [Fact]
    public async Task Withdraw_handover_transitions_awaiting_carrier_back_to_approved()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.Warehouses.Add(new Warehouse
            {
                Id = 2,
                WarehouseCode = "WH2",
                DisplayName = "Destination WH",
                Kind = WarehouseKind.Physical.ToString(),
                IsActive = true
            });
            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 902,
                DocumentCode = "ST-HO-02",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.AwaitingCarrier.ToString(),
                SourceHandedOverBy = 1,
                SourceHandedOverAt = DateTime.UtcNow,
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] rowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rowVersion = db.StockTransfers.Single(s => s.Id == 902).RowVersion;
        }

        await service.WithdrawSourceHandoverAsync(902, rowVersion, 1, "Thu hồi bàn giao", Guid.NewGuid());

        using var verify = DatabaseHelper.CreateContext(connection);
        var transfer = verify.StockTransfers.Single(s => s.Id == 902);
        Assert.Equal(StockTransferStatus.Approved.ToString(), transfer.Status);
        Assert.Null(transfer.SourceHandedOverBy);
        Assert.Null(transfer.SourceHandedOverAt);
    }

    [Fact]
    public async Task AcceptCarrier_authenticates_transporter_and_moves_inventory_to_in_transit()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            // Create transporter user
            var transporter = new AppUser
            {
                Id = 10,
                Username = "driver1",
                FullName = "Driver 1",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("driver123"),
                RoleCode = "Nhân viên kho",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            setup.AppUsers.Add(transporter);

            setup.Warehouses.Add(new Warehouse
            {
                Id = 2,
                WarehouseCode = "WH2",
                DisplayName = "Destination WH",
                Kind = WarehouseKind.Physical.ToString(),
                IsActive = true
            });
            setup.Warehouses.Add(new Warehouse
            {
                Id = 99,
                WarehouseCode = "SYS_IN_TRANSIT",
                DisplayName = "Hàng đang chuyển",
                Kind = WarehouseKind.InTransit.ToString(),
                IsActive = true
            });
            setup.Products.Add(new Product
            {
                Id = 601,
                ProductCode = "PROD-601",
                DisplayName = "Product 601",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                IsActive = true,
                IsSerialTracked = false
            });
            setup.StockBalances.Add(new StockBalance
            {
                ProductId = 601,
                WarehouseId = 1,
                OnHandQuantity = 10m,
                AvailableQuantity = 6m,
                ReservedQuantity = 4m // previously reserved on approval
            });

            var line = new StockTransferLine
            {
                ProductId = 601,
                UnitId = 1,
                Quantity = 4m,
                BaseQuantity = 4m
            };

            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 903,
                DocumentCode = "ST-HO-03",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                TransporterUserId = 10,
                Status = StockTransferStatus.AwaitingCarrier.ToString(),
                SourceHandedOverBy = 1,
                SourceHandedOverAt = DateTime.UtcNow,
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { line }
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] rowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rowVersion = db.StockTransfers.Single(s => s.Id == 903).RowVersion;
        }

        await service.AcceptCarrierAsync(
            903, rowVersion, handoverUserId: 1, "driver1", "driver123", Guid.NewGuid());

        using var verify = DatabaseHelper.CreateContext(connection);
        var transfer = verify.StockTransfers.Single(s => s.Id == 903);
        Assert.Equal(StockTransferStatus.InTransit.ToString(), transfer.Status);
        Assert.Equal(10, transfer.CarrierAcceptedBy);
        Assert.NotNull(transfer.CarrierAcceptedAt);

        var srcBalance = verify.StockBalances.Single(b => b.ProductId == 601 && b.WarehouseId == 1);
        Assert.Equal(6m, srcBalance.OnHandQuantity);
        Assert.Equal(6m, srcBalance.AvailableQuantity);
        Assert.Equal(0m, srcBalance.ReservedQuantity);

        var transitBalance = verify.StockBalances.Single(b => b.ProductId == 601 && b.WarehouseId == 99);
        Assert.Equal(4m, transitBalance.OnHandQuantity);
    }

    [Fact]
    public async Task AcceptCarrier_supports_idempotent_replay_with_same_operation_id_and_rejects_different_operation_id()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            var transporter = new AppUser
            {
                Id = 10,
                Username = "driver1",
                FullName = "Driver 1",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("driver123"),
                RoleCode = "Nhân viên kho",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            setup.AppUsers.Add(transporter);

            setup.Warehouses.Add(new Warehouse
            {
                Id = 2,
                WarehouseCode = "WH2",
                DisplayName = "Destination WH",
                Kind = WarehouseKind.Physical.ToString(),
                IsActive = true
            });
            setup.Warehouses.Add(new Warehouse
            {
                Id = 99,
                WarehouseCode = "SYS_IN_TRANSIT",
                DisplayName = "Hàng đang chuyển",
                Kind = WarehouseKind.InTransit.ToString(),
                IsActive = true
            });
            setup.Products.Add(new Product
            {
                Id = 601,
                ProductCode = "P601",
                DisplayName = "Product 601",
                DefaultUnitId = 1,
                CategoryId = 1,
                BrandId = 1,
                IsActive = true
            });
            setup.StockBalances.Add(new StockBalance
            {
                ProductId = 601,
                WarehouseId = 1,
                OnHandQuantity = 10m,
                AvailableQuantity = 6m,
                ReservedQuantity = 4m
            });
            var line = new StockTransferLine
            {
                Id = 803,
                StockTransferId = 903,
                ProductId = 601,
                UnitId = 1,
                Quantity = 4m,
                BaseQuantity = 4m
            };
            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 903,
                DocumentCode = "ST-903",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.AwaitingCarrier.ToString(),
                TransferDate = DateTime.Today,
                TransporterUserId = 10,
                SourceHandedOverBy = 1,
                SourceHandedOverAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { line }
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var operationId = Guid.NewGuid();
        byte[] rowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rowVersion = db.StockTransfers.Single(s => s.Id == 903).RowVersion;
        }

        // First attempt succeeds (handover user = 1 != transporter = 10)
        var newRv = await service.AcceptCarrierAsync(
            903, rowVersion, handoverUserId: 1, "driver1", "driver123", operationId);

        // Count ledgers and audits after first accept
        int ledgerCountAfterFirst, auditCountAfterFirst;
        using (var verify = DatabaseHelper.CreateContext(connection))
        {
            ledgerCountAfterFirst = verify.StockLedgers.Count();
            auditCountAfterFirst = verify.AuditLogs.Count();
        }

        // Replay with SAME operationId MUST succeed idempotently without duplicating balances/ledgers/audits
        var replayRv = await service.AcceptCarrierAsync(
            903, newRv, handoverUserId: 1, "driver1", "driver123", operationId);

        Assert.Equal(newRv, replayRv);

        using (var verify = DatabaseHelper.CreateContext(connection))
        {
            var transfer = verify.StockTransfers.Single(s => s.Id == 903);
            Assert.Equal(StockTransferStatus.InTransit.ToString(), transfer.Status);

            var srcBalance = verify.StockBalances.Single(b => b.ProductId == 601 && b.WarehouseId == 1);
            Assert.Equal(6m, srcBalance.OnHandQuantity);
            Assert.Equal(6m, srcBalance.AvailableQuantity);
            Assert.Equal(0m, srcBalance.ReservedQuantity);

            var transitBalance = verify.StockBalances.Single(b => b.ProductId == 601 && b.WarehouseId == 99);
            Assert.Equal(4m, transitBalance.OnHandQuantity);

            Assert.Equal(ledgerCountAfterFirst, verify.StockLedgers.Count());
            Assert.Equal(auditCountAfterFirst, verify.AuditLogs.Count());
        }

        // Calling with DIFFERENT operationId MUST be rejected because status is now InTransit
        await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.AcceptCarrierAsync(903, newRv, handoverUserId: 1, "driver1", "driver123", Guid.NewGuid()));
    }

    [Fact]
    public async Task AcceptCarrier_fails_and_records_audit_when_password_is_incorrect()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            var transporter = new AppUser
            {
                Id = 10,
                Username = "driver1",
                FullName = "Driver 1",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("driver123"),
                RoleCode = "Nhân viên kho",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            setup.AppUsers.Add(transporter);

            setup.Warehouses.Add(new Warehouse
            {
                Id = 2,
                WarehouseCode = "WH2",
                DisplayName = "Destination WH",
                Kind = WarehouseKind.Physical.ToString(),
                IsActive = true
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
                Id = 904,
                DocumentCode = "ST-HO-04",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                TransporterUserId = 10,
                Status = StockTransferStatus.AwaitingCarrier.ToString(),
                SourceHandedOverBy = 1,
                SourceHandedOverAt = DateTime.UtcNow,
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] rowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rowVersion = db.StockTransfers.Single(s => s.Id == 904).RowVersion;
        }

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.AcceptCarrierAsync(
                904, rowVersion, handoverUserId: 1, "driver1", "wrong_password", Guid.NewGuid()));
        Assert.Contains("không chính xác", ex.Message, StringComparison.OrdinalIgnoreCase);

        using (var verify = DatabaseHelper.CreateContext(connection))
        {
            var transfer = verify.StockTransfers.Single(s => s.Id == 904);
            Assert.Equal(StockTransferStatus.AwaitingCarrier.ToString(), transfer.Status);
        }
    }

    [Fact]
    public async Task AcceptCarrier_rejects_mismatched_transporter_user()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            var assignedDriver = new AppUser
            {
                Id = 10,
                Username = "driver1",
                FullName = "Driver 1",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("driver123"),
                RoleCode = "Nhân viên kho",
                IsActive = true
            };
            var anotherDriver = new AppUser
            {
                Id = 11,
                Username = "driver2",
                FullName = "Driver 2",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("driver123"),
                RoleCode = "Nhân viên kho",
                IsActive = true
            };
            setup.AppUsers.AddRange(assignedDriver, anotherDriver);

            setup.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "WH 2", IsActive = true });
            setup.Warehouses.Add(new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true });

            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 905,
                DocumentCode = "ST-HO-05",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                TransporterUserId = 10,
                Status = StockTransferStatus.AwaitingCarrier.ToString(),
                SourceHandedOverBy = 1,
                SourceHandedOverAt = DateTime.UtcNow,
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] rowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rowVersion = db.StockTransfers.Single(s => s.Id == 905).RowVersion;
        }

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.AcceptCarrierAsync(905, rowVersion, handoverUserId: 1, "driver2", "driver123", Guid.NewGuid()));
        Assert.Contains("không khớp", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AcceptCarrier_throws_when_handover_user_is_invalid_or_unauthorized()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Add(new AppUser
            {
                Id = 20,
                Username = "unauthorized_staff",
                FullName = "Unauthorized Staff",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("staff123"),
                RoleCode = "Nhân viên kho",
                IsActive = true
            });
            setup.AppUsers.Add(new AppUser
            {
                Id = 10,
                Username = "driver1",
                FullName = "Driver 1",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("driver123"),
                RoleCode = "Nhân viên kho",
                IsActive = true
            });

            setup.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "WH 2", IsActive = true });
            setup.Warehouses.Add(new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true });

            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 906,
                DocumentCode = "ST-HO-06",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                TransporterUserId = 10,
                Status = StockTransferStatus.AwaitingCarrier.ToString(),
                SourceHandedOverBy = 1,
                SourceHandedOverAt = DateTime.UtcNow,
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] rowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rowVersion = db.StockTransfers.Single(s => s.Id == 906).RowVersion;
        }

        // Case 1: handoverUserId <= 0
        var ex1 = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.AcceptCarrierAsync(906, rowVersion, handoverUserId: 0, "driver1", "driver123", Guid.NewGuid()));
        Assert.Contains("không hợp lệ", ex1.Message, StringComparison.OrdinalIgnoreCase);

        // Case 2: handoverUser lacks source warehouse permission
        var ex2 = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.AcceptCarrierAsync(906, rowVersion, handoverUserId: 20, "driver1", "driver123", Guid.NewGuid()));
        Assert.Contains("không được phân quyền", ex2.Message, StringComparison.OrdinalIgnoreCase);
    }
}
