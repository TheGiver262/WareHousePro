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

public sealed class StockTransferReservationTests
{
    private static SqliteConnection CreateOpenConnection()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        return connection;
    }

    [Fact]
    public async Task Approve_reserves_available_stock_and_marks_serials_as_reserved()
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
            setup.Products.Add(new Product
            {
                Id = 501,
                ProductCode = "TRACKED-P1",
                DisplayName = "Tracked Product 1",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                IsActive = true,
                IsSerialTracked = true
            });
            setup.StockBalances.Add(new StockBalance
            {
                ProductId = 501,
                WarehouseId = 1,
                OnHandQuantity = 10m,
                AvailableQuantity = 10m,
                ReservedQuantity = 0m
            });
            var ps1 = new ProductSerial
            {
                ProductId = 501,
                SerialNumber = "SN-501-1",
                CurrentWarehouseId = 1,
                CurrentStatus = SerialStatus.InStock.ToString(),
                LastStockInLineId = 0
            };
            var ps2 = new ProductSerial
            {
                ProductId = 501,
                SerialNumber = "SN-501-2",
                CurrentWarehouseId = 1,
                CurrentStatus = SerialStatus.InStock.ToString(),
                LastStockInLineId = 0
            };
            setup.ProductSerials.AddRange(ps1, ps2);
            setup.SaveChanges();

            var line = new StockTransferLine
            {
                ProductId = 501,
                UnitId = 1,
                Quantity = 2m,
                BaseQuantity = 2m
            };
            line.SerialSelections.Add(new StockTransferLineSerial { ProductSerialId = ps1.Id, ProductSerial = ps1 });
            line.SerialSelections.Add(new StockTransferLineSerial { ProductSerialId = ps2.Id, ProductSerial = ps2 });

            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 801,
                DocumentCode = "ST-RES-01",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.Draft.ToString(),
                TransporterUserId = 1,
                TransporterPhone = "0901234567",
                TransferDate = DateTime.UtcNow,
                ExpectedArrivalAt = DateTime.UtcNow.AddDays(2),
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
            rowVersion = db.StockTransfers.Single(s => s.Id == 801).RowVersion;
        }

        var submittedVersion = await service.SubmitForApprovalAsync(801, rowVersion, 1, Guid.NewGuid());
        await service.ApproveAsync(801, submittedVersion, 1, Guid.NewGuid());

        using var verify = DatabaseHelper.CreateContext(connection);
        var balance = verify.StockBalances.Single(b => b.ProductId == 501 && b.WarehouseId == 1);
        Assert.Equal(10m, balance.OnHandQuantity);
        Assert.Equal(8m, balance.AvailableQuantity);
        Assert.Equal(2m, balance.ReservedQuantity);

        var serials = verify.ProductSerials.Where(s => s.ProductId == 501).ToList();
        Assert.All(serials, s => Assert.Equal(SerialStatus.Reserved.ToString(), s.CurrentStatus));
        Assert.All(serials, s => Assert.Equal(1, s.CurrentWarehouseId));
    }

    [Fact]
    public async Task Approve_throws_when_available_quantity_is_insufficient()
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
            setup.Products.Add(new Product
            {
                Id = 502,
                ProductCode = "UNTRACKED-P2",
                DisplayName = "Untracked Product 2",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                IsActive = true,
                IsSerialTracked = false
            });
            setup.StockBalances.Add(new StockBalance
            {
                ProductId = 502,
                WarehouseId = 1,
                OnHandQuantity = 5m,
                AvailableQuantity = 1m, // only 1 available!
                ReservedQuantity = 4m
            });
            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 802,
                DocumentCode = "ST-RES-02",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.Draft.ToString(),
                TransporterUserId = 1,
                TransporterPhone = "0901234567",
                TransferDate = DateTime.UtcNow,
                ExpectedArrivalAt = DateTime.UtcNow.AddDays(1),
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = new List<StockTransferLine>
                {
                    new()
                    {
                        ProductId = 502,
                        UnitId = 1,
                        Quantity = 3m,
                        BaseQuantity = 3m
                    }
                }
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] rowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rowVersion = db.StockTransfers.Single(s => s.Id == 802).RowVersion;
        }

        var submittedVersion = await service.SubmitForApprovalAsync(802, rowVersion, 1, Guid.NewGuid());

        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.ApproveAsync(802, submittedVersion, 1, Guid.NewGuid()));
        Assert.Contains("không đủ", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cancel_approved_transfer_releases_reservation_and_serials()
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
            setup.Products.Add(new Product
            {
                Id = 503,
                ProductCode = "TRACKED-P3",
                DisplayName = "Tracked Product 3",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                IsActive = true,
                IsSerialTracked = true
            });
            setup.StockBalances.Add(new StockBalance
            {
                ProductId = 503,
                WarehouseId = 1,
                OnHandQuantity = 10m,
                AvailableQuantity = 10m,
                ReservedQuantity = 0m
            });
            var ps = new ProductSerial
            {
                ProductId = 503,
                SerialNumber = "SN-503-1",
                CurrentWarehouseId = 1,
                CurrentStatus = SerialStatus.InStock.ToString(),
                LastStockInLineId = 0
            };
            setup.ProductSerials.Add(ps);
            setup.SaveChanges();

            var line = new StockTransferLine
            {
                ProductId = 503,
                UnitId = 1,
                Quantity = 1m,
                BaseQuantity = 1m
            };
            line.SerialSelections.Add(new StockTransferLineSerial { ProductSerialId = ps.Id, ProductSerial = ps });

            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 803,
                DocumentCode = "ST-RES-03",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.Draft.ToString(),
                TransporterUserId = 1,
                TransporterPhone = "0901234567",
                TransferDate = DateTime.UtcNow,
                ExpectedArrivalAt = DateTime.UtcNow.AddDays(1),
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
            rowVersion = db.StockTransfers.Single(s => s.Id == 803).RowVersion;
        }

        var submittedVersion = await service.SubmitForApprovalAsync(803, rowVersion, 1, Guid.NewGuid());
        var approvedVersion = await service.ApproveAsync(803, submittedVersion, 1, Guid.NewGuid());
        await service.CancelAsync(803, approvedVersion, 1, "Cancelled before dispatch", Guid.NewGuid());

        using var verify = DatabaseHelper.CreateContext(connection);
        var balance = verify.StockBalances.Single(b => b.ProductId == 503 && b.WarehouseId == 1);
        Assert.Equal(10m, balance.OnHandQuantity);
        Assert.Equal(10m, balance.AvailableQuantity);
        Assert.Equal(0m, balance.ReservedQuantity);

        var serial = verify.ProductSerials.Single(s => s.ProductId == 503);
        Assert.Equal(SerialStatus.InStock.ToString(), serial.CurrentStatus);
        Assert.Equal(1, serial.CurrentWarehouseId);

        var transfer = verify.StockTransfers.Single(s => s.Id == 803);
        Assert.Equal(StockTransferStatus.Cancelled.ToString(), transfer.Status);
        Assert.Equal("Cancelled before dispatch", transfer.CancellationReason);
    }

    [Fact]
    public async Task Cancel_fails_closed_when_serial_is_not_reserved_and_leaves_balance_untouched()
    {
        using var connection = CreateOpenConnection();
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
                DisplayName = "Destination WH",
                Kind = WarehouseKind.Physical.ToString(),
                IsActive = true
            });

            setup.Products.Add(new Product
            {
                Id = 504,
                ProductCode = "P504",
                DisplayName = "Serial Product 504",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                IsSerialTracked = true,
                IsActive = true
            });

            setup.StockBalances.Add(new StockBalance
            {
                ProductId = 504,
                WarehouseId = 1,
                OnHandQuantity = 5m,
                AvailableQuantity = 3m,
                ReservedQuantity = 2m
            });

            setup.ProductSerials.Add(new ProductSerial
            {
                Id = 704,
                ProductId = 504,
                SerialNumber = "SN504-01",
                CurrentWarehouseId = 1,
                CurrentStatus = SerialStatus.Reserved.ToString()
            });
            setup.ProductSerials.Add(new ProductSerial
            {
                Id = 705,
                ProductId = 504,
                SerialNumber = "SN504-02",
                CurrentWarehouseId = 1,
                // Intentionally corrupted / changed outside: InStock instead of Reserved
                CurrentStatus = SerialStatus.InStock.ToString()
            });

            var line = new StockTransferLine
            {
                Id = 904,
                ProductId = 504,
                UnitId = 1,
                Quantity = 2m,
                BaseQuantity = 2m
            };
            line.SerialSelections.Add(new StockTransferLineSerial { ProductSerialId = 704 });
            line.SerialSelections.Add(new StockTransferLineSerial { ProductSerialId = 705 });

            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 804,
                DocumentCode = "ST-RES-CORRUPT",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = StockTransferStatus.Approved.ToString(),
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
            rowVersion = db.StockTransfers.Single(s => s.Id == 804).RowVersion;
        }

        // Cancel must fail-closed because SN504-02 is not Reserved!
        var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
            service.CancelAsync(804, rowVersion, 1, "Attempt cancel", Guid.NewGuid()));
        Assert.Contains("không ở trạng thái Reserved", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Verify balance was NOT mutated (still Reserved = 2, Available = 3)
        using var verify = DatabaseHelper.CreateContext(connection);
        var balance = verify.StockBalances.Single(b => b.ProductId == 504 && b.WarehouseId == 1);
        Assert.Equal(2m, balance.ReservedQuantity);
        Assert.Equal(3m, balance.AvailableQuantity);
    }

    [Fact]
    public void ReserveStockTransfer_rejects_fractional_quantity_for_serial_item()
    {
        var uow = new InMemoryInventoryStore();
        uow.Products[1] = new ProductSnapshot(1, true);
        uow.Balances[(1, 1)] = new StockBalanceSnapshot(1, 1, 10m, 10m, 0m);
        var posting = new InventoryPostingService(uow, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var cmd = new ReserveStockTransferCommand(
            100,
            1,
            new[] { new ReserveStockTransferLineCommand(1, 1.5m, new[] { "SN1" }) },
            1);

        var ex = Assert.Throws<InventoryDomainException>(() => posting.ReserveStockTransfer(cmd));
        Assert.Contains("quản lý theo serial yêu cầu số lượng nguyên", ex.Message);
    }

    [Fact]
    public void ReserveStockTransfer_rejects_serial_for_non_serial_product()
    {
        var uow = new InMemoryInventoryStore();
        uow.Products[2] = new ProductSnapshot(2, false);
        uow.Balances[(2, 1)] = new StockBalanceSnapshot(2, 1, 10m, 10m, 0m);
        var posting = new InventoryPostingService(uow, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var cmd = new ReserveStockTransferCommand(
            100,
            1,
            new[] { new ReserveStockTransferLineCommand(2, 1m, new[] { "SN1" }) },
            1);

        var ex = Assert.Throws<InventoryDomainException>(() => posting.ReserveStockTransfer(cmd));
        Assert.Contains("không quản lý serial không được truyền danh sách serial", ex.Message);
    }

    [Fact]
    public void ReleaseStockTransferReservation_rejects_fractional_quantity_for_serial_item()
    {
        var uow = new InMemoryInventoryStore();
        uow.Products[1] = new ProductSnapshot(1, true);
        uow.Balances[(1, 1)] = new StockBalanceSnapshot(1, 1, 10m, 5m, 5m);
        var posting = new InventoryPostingService(uow, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var cmd = new ReleaseStockTransferReservationCommand(
            100,
            1,
            new[] { new ReserveStockTransferLineCommand(1, 1.5m, new[] { "SN1" }) },
            1);

        var ex = Assert.Throws<InventoryDomainException>(() => posting.ReleaseStockTransferReservation(cmd));
        Assert.Contains("quản lý theo serial yêu cầu số lượng nguyên", ex.Message);
    }

    [Fact]
    public void ReleaseStockTransferReservation_rejects_serial_for_non_serial_product()
    {
        var uow = new InMemoryInventoryStore();
        uow.Products[2] = new ProductSnapshot(2, false);
        uow.Balances[(2, 1)] = new StockBalanceSnapshot(2, 1, 10m, 5m, 5m);
        var posting = new InventoryPostingService(uow, new FixedWarehouseProvider(1), new FixedClock(DateTime.UtcNow));

        var cmd = new ReleaseStockTransferReservationCommand(
            100,
            1,
            new[] { new ReserveStockTransferLineCommand(2, 1m, new[] { "SN1" }) },
            1);

        var ex = Assert.Throws<InventoryDomainException>(() => posting.ReleaseStockTransferReservation(cmd));
        Assert.Contains("không quản lý serial không được truyền danh sách serial", ex.Message);
    }
}
