using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Tests.Helpers;
using QuanLyHangHoa.ViewModels;
using Xunit;

namespace QuanLyHangHoa.Tests.Inventory;

public class StockTransferSerialBaseQuantityTests
{
    [Fact]
    public async Task PostTransfer_matches_serial_count_to_base_quantity()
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
                Id = 121,
                ProductCode = "PAIR-SERIAL",
                DisplayName = "Serial pair",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                DefaultPrice = 200m,
                IsActive = true,
                IsSerialTracked = true
            });
            setup.StockBalances.Add(new StockBalance
            {
                ProductId = 121,
                WarehouseId = 1,
                OnHandQuantity = 2m,
                AvailableQuantity = 2m,
                ReservedQuantity = 0m
            });
            setup.Warehouses.Add(new Warehouse
            {
                Id = 99,
                WarehouseCode = "SYS_IN_TRANSIT",
                DisplayName = "Hàng đang chuyển",
                Kind = QuanLyHangHoa.Inventory.WarehouseKind.InTransit.ToString(),
                IsActive = true
            });
            var line = new StockTransferLine
            {
                ProductId = 121,
                UnitId = 1,
                Quantity = 1m,
                BaseQuantity = 2m
            };
            var ps1 = new ProductSerial
            {
                ProductId = 121,
                SerialNumber = "PAIR-001",
                CurrentWarehouseId = 1,
                CurrentStatus = "InStock",
                LastStockInLineId = 0
            };
            var ps2 = new ProductSerial
            {
                ProductId = 121,
                SerialNumber = "PAIR-002",
                CurrentWarehouseId = 1,
                CurrentStatus = "InStock",
                LastStockInLineId = 0
            };
            setup.ProductSerials.AddRange(ps1, ps2);
            setup.SaveChanges();

            line.SerialSelections.Add(new StockTransferLineSerial
            {
                ProductSerialId = ps1.Id,
                ProductSerial = ps1
            });
            line.SerialSelections.Add(new StockTransferLineSerial
            {
                ProductSerialId = ps2.Id,
                ProductSerial = ps2
            });

            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 701,
                DocumentCode = "ST-SERIAL-BASE",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = "Draft",
                TransporterUserId = 1,
                TransporterPhone = "0901234567",
                ExpectedArrivalAt = new DateTime(2026, 7, 14),
                TransferDate = new DateTime(2026, 7, 13),
                CreatedBy = 1,
                CreatedAt = new DateTime(2026, 7, 13),
                Lines = new List<StockTransferLine> { line }
            });
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));
        byte[] rowVersion;
        int lineId;
        List<int> lineSerialIds;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            var transferLine = db.StockTransferLines.Include(l => l.SerialSelections).Single(l => l.StockTransferId == 701);
            var st = db.StockTransfers.Single(s => s.Id == 701);
            rowVersion = st.RowVersion;
            lineId = transferLine.Id;
            lineSerialIds = transferLine.SerialSelections.Select(s => s.Id).ToList();
        }
        var v1 = await service.SubmitForApprovalAsync(701, rowVersion, 1, Guid.NewGuid());
        var v2 = await service.ApproveAsync(701, v1, 1, Guid.NewGuid());
        var handoverRowVersion = await service.ConfirmSourceHandoverAsync(701, v2, 1, Guid.NewGuid());
        var acceptRowVersion = await service.AcceptCarrierAsync(701, handoverRowVersion, handoverUserId: 1, "admin", "admin123", Guid.NewGuid());
        await service.ReceiveAsync(701, acceptRowVersion, 1, Guid.NewGuid(), new ReceiveTransferRequest(
            new List<ReceiveTransferLineItem>
            {
                new(lineId, 2m, lineSerialIds)
            }));

        using var verify = DatabaseHelper.CreateContext(connection);
        var serials = verify.ProductSerials.Where(serial => serial.ProductId == 121).ToList();
        Assert.Equal(2, serials.Count);
        Assert.All(serials, serial => Assert.Equal(2, serial.CurrentWarehouseId));
        Assert.All(serials, serial => Assert.Equal("InStock", serial.CurrentStatus));
    }
    [Fact]
    public void DispatchTransfer_query_count_does_not_grow_per_line()
    {
        var singleLineCount = CountPostSelects(1);
        var sixLineCount = CountPostSelects(6);

        Assert.True(
            sixLineCount <= singleLineCount + 8,
            $"Expected at most {singleLineCount + 8} SELECTs, but observed {sixLineCount}.");
    }

    [Fact]
    public void SaveDraft_query_count_does_not_grow_per_line()
    {
        var singleLineCount = CountSaveDraftSelects(1);
        var sixLineCount = CountSaveDraftSelects(6);

        Assert.True(
            sixLineCount <= singleLineCount + 4,
            $"Expected at most {singleLineCount + 4} SELECTs for SaveDraft, but observed {sixLineCount}.");
    }

    private static int CountSaveDraftSelects(int lineCount)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var lines = new List<StockTransferLine>();

        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.Warehouses.Add(new Warehouse
            {
                Id = 2,
                WarehouseCode = "WH2-N1-DRAFT",
                DisplayName = "Transfer destination",
                IsActive = true
            });

            foreach (var index in Enumerable.Range(0, lineCount))
            {
                var productId = 800 + index;
                setup.Products.Add(new Product
                {
                    Id = productId,
                    ProductCode = $"N1-DRAFT-{index}",
                    DisplayName = $"N+1 draft product {index}",
                    CategoryId = 1,
                    BrandId = 1,
                    DefaultUnitId = 1,
                    DefaultPrice = 10m,
                    IsActive = true,
                    IsSerialTracked = true
                });
                var ps1 = new ProductSerial
                {
                    ProductId = productId,
                    SerialNumber = $"DRAFT-SN-{index}-A",
                    CurrentWarehouseId = 1,
                    CurrentStatus = "InStock",
                    LastStockInLineId = 0
                };
                var ps2 = new ProductSerial
                {
                    ProductId = productId,
                    SerialNumber = $"DRAFT-SN-{index}-B",
                    CurrentWarehouseId = 1,
                    CurrentStatus = "InStock",
                    LastStockInLineId = 0
                };
                setup.ProductSerials.AddRange(ps1, ps2);
                setup.SaveChanges();

                var line = new StockTransferLine
                {
                    ProductId = productId,
                    UnitId = 1,
                    Quantity = 2m,
                    BaseQuantity = 2m,
                    ProductSerials = new List<ProductSerial> { ps1, ps2 }
                };
                lines.Add(line);
            }
        }

        var counter = new SelectCommandCounter();
        var service = new StockTransferService(
            () => DatabaseHelper.CreateContext(connection, counter));

        var transfer = new StockTransfer
        {
            DocumentCode = $"ST-DRAFT-TEST-{lineCount}",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            TransferDate = DateTime.UtcNow,
            ExpectedArrivalAt = DateTime.UtcNow.AddDays(1),
            TransporterUserId = 1,
            TransporterPhone = "0901234567"
        };

        service.SaveDraftAsync(transfer, lines, userId: 1, Guid.NewGuid()).GetAwaiter().GetResult();
        return counter.Count;
    }

    private static int CountPostSelects(int lineCount)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(setup);
            setup.Warehouses.Add(new Warehouse
            {
                Id = 2,
                WarehouseCode = "WH2-N1",
                DisplayName = "Transfer destination",
                IsActive = true
            });
            setup.Warehouses.Add(new Warehouse
            {
                Id = 99,
                WarehouseCode = "SYS_IN_TRANSIT",
                DisplayName = "Hàng đang chuyển",
                Kind = QuanLyHangHoa.Inventory.WarehouseKind.InTransit.ToString(),
                IsActive = true
            });

            var lines = new List<StockTransferLine>();
            foreach (var index in Enumerable.Range(0, lineCount))
            {
                var productId = 700 + index;
                setup.Products.Add(new Product
                {
                    Id = productId,
                    ProductCode = $"N1-TRANSFER-{index}",
                    DisplayName = $"N+1 transfer product {index}",
                    CategoryId = 1,
                    BrandId = 1,
                    DefaultUnitId = 1,
                    DefaultPrice = 10m,
                    IsActive = true,
                    IsSerialTracked = true
                });
                setup.StockBalances.Add(new StockBalance
                {
                    ProductId = productId,
                    WarehouseId = 1,
                    OnHandQuantity = 1m,
                    AvailableQuantity = 1m
                });
                var ps = new ProductSerial
                {
                    ProductId = productId,
                    SerialNumber = $"N1-TRANSFER-SN-{index}",
                    CurrentWarehouseId = 1,
                    CurrentStatus = "InStock",
                    LastStockInLineId = 0
                };
                setup.ProductSerials.Add(ps);
                setup.SaveChanges();

                var line = new StockTransferLine
                {
                    ProductId = productId,
                    UnitId = 1,
                    Quantity = 1m,
                    BaseQuantity = 1m
                };
                line.SerialSelections.Add(new StockTransferLineSerial
                {
                    ProductSerialId = ps.Id,
                    ProductSerial = ps
                });
                lines.Add(line);
            }

            setup.StockTransfers.Add(new StockTransfer
            {
                Id = 702,
                DocumentCode = $"ST-N1-{lineCount}",
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Status = "Draft",
                TransporterUserId = 1,
                TransporterPhone = "0901234567",
                ExpectedArrivalAt = DateTime.UtcNow.AddDays(1),
                TransferDate = DateTime.UtcNow,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                Lines = lines
            });
            setup.SaveChanges();
        }

        var counter = new SelectCommandCounter();
        var service = new StockTransferService(
            () => DatabaseHelper.CreateContext(connection, counter));
        byte[] rowVersion;
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            rowVersion = db.StockTransfers.Single(s => s.Id == 702).RowVersion;
        }
        var v1 = service.SubmitForApprovalAsync(702, rowVersion, 1, Guid.NewGuid()).GetAwaiter().GetResult();
        var v2 = service.ApproveAsync(702, v1, 1, Guid.NewGuid()).GetAwaiter().GetResult();
        var handoverRowVersion = service.ConfirmSourceHandoverAsync(702, v2, 1, Guid.NewGuid()).GetAwaiter().GetResult();
        service.AcceptCarrierAsync(702, handoverRowVersion, handoverUserId: 1, "admin", "admin123", Guid.NewGuid()).GetAwaiter().GetResult();

        return counter.Count;
    }

    [Fact]
    public void StockTransferLineEditor_computes_IsSerialComplete_based_on_BaseQuantity_for_unit_conversions()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            var baseUnit = new Unit { Id = 10, UnitCode = "CAI", DisplayName = "Cái", IsActive = true };
            var boxUnit = new Unit { Id = 11, UnitCode = "THUNG", DisplayName = "Thùng", IsActive = true };
            db.Units.AddRange(baseUnit, boxUnit);

            var product = new Product
            {
                Id = 999,
                ProductCode = "P-SERIAL-CONV",
                DisplayName = "Serial Item Conversion",
                DefaultUnitId = 10,
                IsActive = true,
                IsSerialTracked = true
            };
            db.Products.Add(product);
            db.ProductUnits.Add(new ProductUnit
            {
                ProductId = 999,
                UnitId = 11,
                ConversionFactor = 2m // 1 Thùng = 2 Cái
            });
            db.SaveChanges();
        }

        var productUnitService = new ProductUnitService(() => DatabaseHelper.CreateContext(connection));
        var editor = new StockTransferLineEditor(productUnitService);

        var trackedProduct = new Product
        {
            Id = 999,
            ProductCode = "P-SERIAL-CONV",
            DisplayName = "Serial Item Conversion",
            DefaultUnitId = 10,
            IsActive = true,
            IsSerialTracked = true
        };
        var box = new Unit { Id = 11, UnitCode = "THUNG", DisplayName = "Thùng", IsActive = true };

        editor.SelectedProduct = trackedProduct;
        editor.SelectedUnit = box;
        editor.Quantity = 1m; // 1 Thùng -> BaseQuantity = 2

        Assert.Equal(2m, editor.BaseQuantity);
        Assert.True(editor.IsSerialRequired);

        // 0 serials -> incomplete
        Assert.False(editor.IsSerialComplete);

        // 1 serial -> still incomplete because BaseQuantity = 2 (even though Quantity = 1)
        editor.SerialNumbers.Add("SN-001");
        Assert.False(editor.IsSerialComplete);

        // 2 serials -> complete!
        editor.SerialNumbers.Add("SN-002");
        Assert.True(editor.IsSerialComplete);
    }

    [Fact]
    public async Task SaveDraft_recalculates_BaseQuantity_server_side_and_rejects_fractional_serial_quantity()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            db.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH-02", DisplayName = "Kho 2", IsActive = true, Kind = "Physical" });
            var baseUnit = new Unit { Id = 10, UnitCode = "CAI", DisplayName = "Cái", IsActive = true };
            var boxUnit = new Unit { Id = 11, UnitCode = "THUNG", DisplayName = "Thùng", IsActive = true };
            db.Units.AddRange(baseUnit, boxUnit);

            var product = new Product
            {
                Id = 999,
                ProductCode = "P-SERIAL-CONV",
                DisplayName = "Serial Item Conversion",
                DefaultUnitId = 10,
                IsActive = true,
                IsSerialTracked = true
            };
            db.Products.Add(product);
            db.ProductUnits.Add(new ProductUnit
            {
                ProductId = 999,
                UnitId = 11,
                ConversionFactor = 2.5m // 1 Thùng = 2.5 Cái
            });
            db.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        var stockTransfer = new StockTransfer
        {
            Id = 0,
            DocumentCode = "",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            TransferDate = DateTime.Today
        };

        var lineReq = new StockTransferLine
        {
            ProductId = 999,
            UnitId = 11,
            Quantity = 1m, // 1 Thùng = 2.5 Cái -> Fractional base quantity!
            BaseQuantity = 2m, // Client tampered value (pretending it's 2 to bypass UI integer check)
        };
        lineReq.ProductSerials.Add(new ProductSerial { SerialNumber = "SN-001" });
        lineReq.ProductSerials.Add(new ProductSerial { SerialNumber = "SN-002" });
        var ex = await Assert.ThrowsAsync<QuanLyHangHoa.Inventory.InventoryDomainException>(() =>
            service.SaveDraftAsync(stockTransfer, new List<StockTransferLine> { lineReq }, 1, Guid.NewGuid()));

        Assert.Contains("không phải là số nguyên", ex.Message);
    }

    [Fact]
    public void StockTransferLineEditor_ReplaceSerials_does_not_mutate_Quantity_for_unit_conversions()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            var baseUnit = new Unit { Id = 10, UnitCode = "CAI", DisplayName = "Cái", IsActive = true };
            var boxUnit = new Unit { Id = 11, UnitCode = "THUNG", DisplayName = "Thùng", IsActive = true };
            db.Units.AddRange(baseUnit, boxUnit);

            var product = new Product
            {
                Id = 999,
                ProductCode = "P-SERIAL-CONV",
                DisplayName = "Serial Item Conversion",
                DefaultUnitId = 10,
                IsActive = true,
                IsSerialTracked = true
            };
            db.Products.Add(product);
            db.ProductUnits.Add(new ProductUnit
            {
                ProductId = 999,
                UnitId = 11,
                ConversionFactor = 2m // 1 Thùng = 2 Cái
            });
            db.SaveChanges();
        }

        var productUnitService = new ProductUnitService(() => DatabaseHelper.CreateContext(connection));
        var editor = new StockTransferLineEditor(productUnitService);

        var trackedProduct = new Product
        {
            Id = 999,
            ProductCode = "P-SERIAL-CONV",
            DisplayName = "Serial Item Conversion",
            DefaultUnitId = 10,
            IsActive = true,
            IsSerialTracked = true
        };
        var box = new Unit { Id = 11, UnitCode = "THUNG", DisplayName = "Thùng", IsActive = true };

        editor.SelectedProduct = trackedProduct;
        editor.SelectedUnit = box;
        editor.Quantity = 1m; // 1 Thùng -> BaseQuantity = 2

        // Replacing serials with 2 serial numbers (base units)
        editor.ReplaceSerials(new[] { "SN-001", "SN-002" });

        // Quantity MUST remain 1 Thùng, NOT mutated to 2
        Assert.Equal(1m, editor.Quantity);
        Assert.Equal(2m, editor.BaseQuantity);
        Assert.True(editor.IsSerialComplete);
        Assert.Equal(2, editor.SerialNumbers.Count);
    }

    [Fact]
    public async Task SaveDraft_uses_ProductUnit_mapping_for_DefaultUnitId_when_ConversionFactor_differs_from_one()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            db.Warehouses.Add(new Warehouse { Id = 2, WarehouseCode = "WH-02", DisplayName = "Kho 2", IsActive = true, Kind = "Physical" });
            var defaultUnit = new Unit { Id = 10, UnitCode = "HOP", DisplayName = "Hộp", IsActive = true };
            db.Units.Add(defaultUnit);

            var product = new Product
            {
                Id = 888,
                ProductCode = "P-DEFAULT-MAPPING",
                DisplayName = "Default Unit Mapped Product",
                DefaultUnitId = 10,
                IsActive = true,
                IsSerialTracked = false
            };
            db.Products.Add(product);
            db.ProductUnits.Add(new ProductUnit
            {
                ProductId = 888,
                UnitId = 10,
                ConversionFactor = 3m // Default unit itself is mapped with factor = 3
            });
            db.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        var stockTransfer = new StockTransfer
        {
            Id = 0,
            DocumentCode = "ST-DEF-UNIT-01",
            FromWarehouseId = 1,
            ToWarehouseId = 2,
            TransferDate = DateTime.Today
        };

        var lineReq = new StockTransferLine
        {
            ProductId = 888,
            UnitId = 10,
            Quantity = 2m, // 2 Hộp * factor 3 = 6 BaseQuantity
            BaseQuantity = 2m // client-side sent 2, server MUST recalculate to 6 using ProductUnit mapping
        };

        await service.SaveDraftAsync(stockTransfer, new List<StockTransferLine> { lineReq }, 1, Guid.NewGuid());

        using var verifyDb = DatabaseHelper.CreateContext(connection);
        var savedLine = await verifyDb.StockTransferLines.FirstOrDefaultAsync(l => l.StockTransferId == stockTransfer.Id);
        Assert.NotNull(savedLine);
        Assert.Equal(2m, savedLine.Quantity);
        Assert.Equal(6m, savedLine.BaseQuantity);
    }
}
