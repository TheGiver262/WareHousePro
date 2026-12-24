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

public sealed class StockTransferIntegrityAndIncidentTests
{
    private static SqliteConnection CreateOpenConnection()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        return connection;
    }

    [Fact]
    public async Task Receive_rejects_duplicate_lines_and_duplicate_serials()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });

            setup.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "WH 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true });
            setup.Warehouses.Add(new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true });

            setup.Products.Add(new Product { Id = 801, ProductCode = "P801", DisplayName = "Product 801", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true });
            setup.StockBalances.Add(new StockBalance { ProductId = 801, WarehouseId = 99, OnHandQuantity = 10m, AvailableQuantity = 0m, ReservedQuantity = 0m });

            var line = new StockTransferLine { Id = 1001, ProductId = 801, UnitId = 1, Quantity = 10m, BaseQuantity = 10m };
            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 1001,
                DocumentCode = "ST-REC-DUP",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.InTransit.ToString(),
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
            rowVersion = db.StockTransfers.Single(s => s.Id == 1001).RowVersion;
        }

        // 1. Duplicate line IDs in request
        var duplicateLineRequest = new ReceiveTransferRequest(new List<ReceiveTransferLineItem>
        {
            new(1001, 2m, null),
            new(1001, 3m, null)
        });

        var ex1 = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ReceiveAsync(1001, rowVersion, 1, Guid.NewGuid(), duplicateLineRequest));
        Assert.Contains("trùng lặp", ex1.Message, StringComparison.OrdinalIgnoreCase);

        // 2. Duplicate serial IDs across lines
        var duplicateSerialRequest = new ReceiveTransferRequest(new List<ReceiveTransferLineItem>
        {
            new(1001, 2m, new List<int> { 55, 55 })
        });

        var ex2 = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ReceiveAsync(1001, rowVersion, 1, Guid.NewGuid(), duplicateSerialRequest));
        Assert.Contains("trùng lặp", ex2.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Incident_enforces_photo_for_damage_and_description_for_loss()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });

            setup.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "WH 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true });
            setup.Warehouses.Add(new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true });

            setup.Products.Add(new Product { Id = 802, ProductCode = "P802", DisplayName = "Product 802", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true });

            var line = new StockTransferLine { Id = 1002, ProductId = 802, UnitId = 1, Quantity = 5m, BaseQuantity = 5m };
            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 1002,
                DocumentCode = "ST-INC-VALID",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                TransporterUserId = 1,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { line }
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        byte[] transferRowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            transferRowVersion = (await db.StockTransfers.FirstAsync(t => t.Id == 1002)).RowVersion;
        }

        // 1. Damaged incident without photo -> throws
        var damagedNoPhoto = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            1,
            DateTime.UtcNow,
            "Box dropped and broken",
            new List<RecordIncidentLineItem> { new(1002, 1m, null) },
            null
        );

        var exDamage = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.RecordIncidentAsync(1002, 1, damagedNoPhoto, Guid.NewGuid(), expectedTransferRowVersion: transferRowVersion));
        Assert.Contains("ảnh", exDamage.Message, StringComparison.OrdinalIgnoreCase);

        // 2. Lost incident without description -> throws
        var lostNoDesc = new RecordIncidentRequest(
            TransferIncidentType.Lost,
            1,
            DateTime.UtcNow,
            "", // empty description!
            new List<RecordIncidentLineItem> { new(1002, 1m, null) },
            null
        );

        var exLost = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.RecordIncidentAsync(1002, 1, lostNoDesc, Guid.NewGuid(), expectedTransferRowVersion: transferRowVersion));
        Assert.Contains("mô tả", exLost.Message, StringComparison.OrdinalIgnoreCase);

        // 3. Attachment with invalid magic bytes (not JPEG/PNG) -> throws
        var invalidBytesAttachment = new List<RecordIncidentAttachmentItem>
        {
            new("test.txt", "text/plain", new byte[] { 0x01, 0x02, 0x03, 0x04 })
        };
        var damagedInvalidMagic = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            1,
            DateTime.UtcNow,
            "Broken item",
            new List<RecordIncidentLineItem> { new(1002, 1m, null) },
            invalidBytesAttachment
        );

        var exMagic = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.RecordIncidentAsync(1002, 1, damagedInvalidMagic, Guid.NewGuid(), expectedTransferRowVersion: transferRowVersion));
        Assert.Contains("định dạng", exMagic.Message, StringComparison.OrdinalIgnoreCase);

        // 4. Valid JPEG attachment (magic bytes: 0xFF, 0xD8, 0xFF) -> succeeds!
        var validJpeg = new List<RecordIncidentAttachmentItem>
        {
            new("damage.jpg", "image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 })
        };
        var validDamaged = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            1,
            DateTime.UtcNow,
            "Valid broken item with photo",
            new List<RecordIncidentLineItem> { new(1002, 1m, null) },
            validJpeg
        );

        var incidentId = await service.RecordIncidentAsync(1002, 1, validDamaged, Guid.NewGuid(), expectedTransferRowVersion: transferRowVersion);
        Assert.True(incidentId > 0);
    }

    [Fact]
    public async Task Concurrency_RecordIncident_conflicts_with_concurrent_ReceiveTransfer()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });

            setup.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "WH 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true });
            setup.Warehouses.Add(new Warehouse { Id = 99, WarehouseCode = "SYS_IN_TRANSIT", DisplayName = "In Transit", Kind = WarehouseKind.InTransit.ToString(), IsActive = true });

            setup.Products.Add(new Product { Id = 803, ProductCode = "P803", DisplayName = "Product 803", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true });
            setup.StockBalances.Add(new StockBalance { ProductId = 803, WarehouseId = 99, OnHandQuantity = 10m, AvailableQuantity = 0m, ReservedQuantity = 0m });

            var line = new StockTransferLine { Id = 1003, ProductId = 803, UnitId = 1, Quantity = 10m, BaseQuantity = 10m };
            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 1003,
                DocumentCode = "ST-OCC-RACE",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                TransporterUserId = 1,
                Status = StockTransferStatus.InTransit.ToString(),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine> { line }
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] initialRowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            initialRowVersion = db.StockTransfers.Single(s => s.Id == 1003).RowVersion;
        }

        // 1. First operation: ReceiveTransfer succeeds and updates StockTransfer RowVersion
        var receiveRequest = new ReceiveTransferRequest(new List<ReceiveTransferLineItem>
        {
            new(1003, 5m, null)
        });
        var newRowVersion = await service.ReceiveAsync(1003, initialRowVersion, 1, Guid.NewGuid(), receiveRequest);
        Assert.NotEqual(initialRowVersion, newRowVersion);

        // 2. Second concurrent operation: RecordIncident with STALE initialRowVersion -> throws DbUpdateConcurrencyException
        var validJpeg = new List<RecordIncidentAttachmentItem>
        {
            new("damage.jpg", "image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 })
        };
        var incidentRequest = new RecordIncidentRequest(
            TransferIncidentType.Damaged,
            1,
            DateTime.UtcNow,
            "Concurrent damaged reporting",
            new List<RecordIncidentLineItem> { new(1003, 2m, null) },
            validJpeg
        );

        await Assert.ThrowsAsync<DatabaseWriteConflictException>(() =>
            service.RecordIncidentAsync(1003, 1, incidentRequest, Guid.NewGuid(), expectedTransferRowVersion: initialRowVersion));
    }

    [Fact]
    public async Task SaveDraft_rejects_duplicate_serial_across_lines_in_same_document()
    {
        using var connection = CreateOpenConnection();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.AppUsers.Find(1)!.RoleCode = "Quản lý";
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 1, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });
            setup.AppUserWarehouses.Add(new AppUserWarehouse { AppUserId = 1, WarehouseId = 2, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow });

            setup.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH2", DisplayName = "WH 2", Kind = WarehouseKind.Physical.ToString(), IsActive = true });
            setup.Products.Add(new Product { Id = 804, ProductCode = "P804", DisplayName = "Product 804", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsActive = true, IsSerialTracked = true });
            setup.ProductSerials.Add(new ProductSerial { Id = 999, ProductId = 804, SerialNumber = "SN-DUP-999", CurrentWarehouseId = 1, CurrentStatus = SerialStatus.InStock.ToString() });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        var transfer = new StockTransfer
        {
            DocumentCode = "ST-DUP-SERIAL-LINES",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            TransferDate = DateTime.UtcNow
        };
        var lines = new List<StockTransferLine>
        {
            new() { ProductId = 804, UnitId = 1, Quantity = 1, BaseQuantity = 1, ProductSerials = new List<ProductSerial> { new() { Id = 999, SerialNumber = "SN-DUP-999" } } },
            new() { ProductId = 804, UnitId = 1, Quantity = 1, BaseQuantity = 1, ProductSerials = new List<ProductSerial> { new() { Id = 999, SerialNumber = "SN-DUP-999" } } }
        };

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.SaveDraftAsync(transfer, lines, userId: 1, operationId: Guid.NewGuid()));
        Assert.Contains("không được xuất hiện trên nhiều dòng", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
