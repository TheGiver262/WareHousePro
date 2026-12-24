using Microsoft.Data.Sqlite;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Tests.Helpers;
using Xunit;

namespace QuanLyHangHoa.Tests.Services;

public sealed class StockReversalReferenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reverse_negative_physical_count_only_if_serial_still_matches_original_adjustment(bool movedAfter)
    {
        using var conn = new SqliteConnection("Data Source=:memory:"); conn.Open();
        using (var db = DatabaseHelper.CreateContext(conn))
        {
            DatabaseHelper.SeedBasicData(db);
            db.AppUsers.Find(1)!.RoleCode = "Quản lý";
            db.Products.Add(new Product { Id=1801, ProductCode="QA-S1", DisplayName="QA Serial",
                CategoryId=1, BrandId=1, DefaultUnitId=1, DefaultPrice=10m, IsActive=true, IsSerialTracked=true });
            db.StockBalances.Add(new StockBalance { ProductId=1801, WarehouseId=1,
                OnHandQuantity=1m, AvailableQuantity=1m });
            db.ProductSerials.Add(new ProductSerial { ProductId=1801, SerialNumber="COUNT-S1",
                CurrentWarehouseId=1, CurrentStatus="InStock", LastStockInLineId=0 });
            db.SaveChanges();
        }
        var session = new StockCountSession { SessionCode="COUNT-MISSING", WarehouseId=1, CreatedBy=1,
            Status="đã kiểm kê", CountDate=DateTime.UtcNow, Lines = new List<StockCountLine> {
                new() { ProductId=1801, SystemQuantity=1m, CountedQuantity=0m, VarianceQuantity=-1m, SerialNumbers="COUNT-S1" } } };
        var count = new StockCountService(()=>DatabaseHelper.CreateContext(conn));
        await count.CreateAsync(session,1,Guid.NewGuid());
        await count.ProcessResultsAsync(session.Id,1,Guid.NewGuid());
        int docId;
        using(var db=DatabaseHelper.CreateContext(conn))
        {
            docId=db.StockOuts.Single().Id;
            var serial=db.ProductSerials.Single(s=>s.SerialNumber=="COUNT-S1");
            Assert.Equal("Inactive",serial.CurrentStatus);
            if(movedAfter){serial.CurrentStatus="Sold";db.SaveChanges();}
        }

        var service = new StockReversalService(()=>DatabaseHelper.CreateContext(conn));
        Task<int> Reverse() => service.ReverseDocumentAsync("StockOut",docId,1,Guid.NewGuid());
        if(movedAfter) await Assert.ThrowsAsync<InventoryDomainException>(Reverse);
        else await Reverse();
        using var check=DatabaseHelper.CreateContext(conn);
        var s1=check.ProductSerials.Single(s=>s.SerialNumber=="COUNT-S1");
        Assert.Equal(movedAfter?"Sold":"InStock",s1.CurrentStatus);
        Assert.Equal(movedAfter?(int?)null:1,s1.CurrentWarehouseId);
        Assert.Equal(movedAfter?0m:1m,check.StockBalances.Single(s=>s.ProductId==1801).OnHandQuantity);
        Assert.Equal(movedAfter?0:1, check.StockAdjustments.Count());
    }

    [Theory]
    [InlineData("StockIn", "111", 0)]
    [InlineData("StockOut", "111", 0)]
    [InlineData("StockIn", "ID:111", 111)]
    [InlineData("StockOut", "ID:111", 111)]
    [InlineData("StockIn", "CODE:111", 222)]
    [InlineData("StockOut", "CODE:111", 222)]
    [InlineData("StockIn", "333", 444)]
    [InlineData("StockOut", "333", 444)]
    [InlineData("StockTransfer", "111", 0)]
    public async Task A_reference_never_silently_reverses_a_different_printed_document(
        string type, string reference, int expectedId)
    {
        using var connection = new SqliteConnection("Data Source=:memory:"); connection.Open();
        using(var db = DatabaseHelper.CreateContext(connection))
        {
            DatabaseHelper.SeedBasicData(db);
            db.AppUsers.Find(1)!.RoleCode = "Quản lý";
            db.Products.Add(new Product { Id = 1800, ProductCode = "REV-QA", DisplayName = "Reversal QA",
                CategoryId = 1, BrandId = 1, DefaultUnitId = 1, DefaultPrice = 10m, IsActive = true });
            var now = DateTime.UtcNow;
            foreach(var (id,code,qty) in new[]{(111,"PRINTED-111",2),(222,"111",5),(444,"333",1)})
            {
                if(type=="StockIn") db.StockIns.Add(new StockIn {Id=id,DocumentCode=code, WarehouseId=1,
                    PurposeCode="Purchase",Status="Posted",CreatedBy=1,PostedBy=1,CreatedAt=now,PostedAt=now});
                else if(type=="StockOut") db.StockOuts.Add(new StockOut {Id=id,DocumentCode=code, WarehouseId=1,
                    PurposeCode="Sale",Status="Posted",CreatedBy=1,PostedBy=1,CreatedAt=now,PostedAt=now});
                else continue;
                db.StockLedgers.Add(new StockLedger {SourceDocumentType=type,SourceDocumentId=id,ProductId=1800,
                    WarehouseId=1,MovementType=type=="StockIn"?"In":"Out",Quantity=qty,PostedAt=now,PostedBy=1});
            }
            db.StockBalances.Add(new StockBalance {ProductId=1800,WarehouseId=1,OnHandQuantity=8m,AvailableQuantity=8m});
            db.SaveChanges();
        }
        var service = new StockReversalService(()=>DatabaseHelper.CreateContext(connection));
        Task<int> Reverse() => service.ReverseDocumentAsync(type,reference,"QA check",1,Guid.NewGuid());
        if(expectedId==0) await Assert.ThrowsAsync<InventoryDomainException>(Reverse);
        else await Reverse();

        using var after = DatabaseHelper.CreateContext(connection);
        var stock = after.StockBalances.Single(i=>i.ProductId==1800).OnHandQuantity;
        if(expectedId==0)
        {
            Assert.Empty(after.StockAdjustments);
            Assert.Equal(8m,stock);
        }
        else
        {
            Assert.Equal(expectedId, Assert.Single(after.StockAdjustments).ReferenceDocumentId);
            var change = expectedId==111 ? 2m : expectedId==222 ? 5m : 1m;
            Assert.Equal(type=="StockIn" ? 8m-change : 8m+change, stock);
        }
    }
}
