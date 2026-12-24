using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Tests.Helpers;
using Xunit;

namespace QuanLyHangHoa.Tests.Inventory;

public sealed class InventoryQuantityPrecisionTests
{
    [Theory]
    [InlineData(0.005)]
    [InlineData(0.001)]
    public void Posting_rejects_unrepresentable_quantities_before_balance_or_ledger_changes(double invalid)
    {
        var quantity=(decimal)invalid;
        var store = new InMemoryInventoryStore();
        store.Products[9]=new ProductSnapshot(9,false);
        store.Balances[(9,1)]=new StockBalanceSnapshot(9,1,1m,1m,0m);
        var service=new InventoryPostingService(store,new FixedWarehouseProvider(1),new FixedClock(DateTime.UtcNow));
        Assert.Throws<InventoryDomainException>(() => service.PostStockIn(
            new PostStockInCommand(100,1,StockInKind.Purchase,StockDocumentStatus.Approved,9,quantity,Array.Empty<string>(),7)));
        Assert.Throws<InventoryDomainException>(() => service.PostStockOut(
            new PostStockOutCommand(101,1,StockOutKind.Sale,StockDocumentStatus.Approved,9,quantity,Array.Empty<string>(),7)));
        Assert.Equal(1m,store.Balances[(9,1)].OnHandQuantity);
        Assert.Empty(store.Ledgers);
    }

    [Fact]
    public void Posting_preserves_exact_hundredths_in_ledger()
    {
        var store=new InMemoryInventoryStore();
        store.Products[9]=new ProductSnapshot(9,false);
        var service=new InventoryPostingService(store,new FixedWarehouseProvider(1),new FixedClock(DateTime.UtcNow));
        service.PostStockIn(new PostStockInCommand(100,1,StockInKind.Purchase,StockDocumentStatus.Approved,9,.01m,Array.Empty<string>(),7));
        service.PostStockIn(new PostStockInCommand(100,1,StockInKind.Purchase,StockDocumentStatus.Approved,9,.01m,Array.Empty<string>(),7));
        Assert.Equal(.02m,store.Balances[(9,1)].OnHandQuantity);
        Assert.Equal(.02m,store.Ledgers.Sum(l=>l.Quantity));
    }

    [Theory]
    [InlineData(1,false)]
    [InlineData(2,true)]
    public async Task Validator_allows_six_decimal_conversion_only_when_result_is_exact(int qty,bool valid)
    {
        using var conn=new SqliteConnection("Data Source=:memory:"); conn.Open();
        using var db=DatabaseHelper.CreateContext(conn);
        DatabaseHelper.SeedBasicData(db);
        db.Products.Add(new Product {Id=1800,ProductCode="Q",DisplayName="Q",CategoryId=1,BrandId=1,DefaultUnitId=1,DefaultPrice=10,IsActive=true});
        db.ProductUnits.Add(new ProductUnit {ProductId=1800,UnitId=1,ConversionFactor=.005m});
        db.SaveChanges();
        var lines=new[]{new StockInLine{ProductId=1800,UnitId=1,Quantity=qty}};
        if(valid){await StockDocumentDraftValidator.ValidateAsync(db,lines,default);Assert.Equal(.01m,lines[0].BaseQuantity);}
        else await Assert.ThrowsAsync<InventoryDomainException>(()=>StockDocumentDraftValidator.ValidateAsync(db,lines,default));
    }

    [Fact]
    public void Database_guard_rejects_rounding_before_persisting_direct_count_and_ledger()
    {
        using var conn=new SqliteConnection("Data Source=:memory:"); conn.Open();
        using var db=DatabaseHelper.CreateContext(conn);
        db.Database.EnsureCreated();
        db.StockCountLines.Add(new StockCountLine{SessionId=1,ProductId=1,SystemQuantity=1m,CountedQuantity=.005m,VarianceQuantity=-.995m});
        Assert.Throws<InventoryDomainException>(()=>db.SaveChanges());
        db.ChangeTracker.Clear();
        Assert.Empty(db.StockCountLines);
        db.StockLedgers.Add(new StockLedger{SourceDocumentType="StockIn",SourceDocumentId=1,ProductId=1,WarehouseId=1,MovementType="In",Quantity=.005m,PostedAt=DateTime.UtcNow,PostedBy=1});
        Assert.Throws<InventoryDomainException>(()=>db.SaveChanges());
        db.ChangeTracker.Clear();
        Assert.Empty(db.StockLedgers);
    }
    [Fact]
    public void Conversion_factors_never_silently_round_from_seven_to_six_places()
    {
        using var conn=new SqliteConnection("Data Source=:memory:");conn.Open();
        using var db=DatabaseHelper.CreateContext(conn);
        DatabaseHelper.SeedBasicData(db);
        db.Products.Add(new Product {Id=1800,ProductCode="Q",DisplayName="Q",CategoryId=1,BrandId=1,DefaultUnitId=1,DefaultPrice=10,IsActive=true});
        db.SaveChanges();
        db.ProductUnits.Add(new ProductUnit{ProductId=1800,UnitId=1,ConversionFactor=.0001234m});
        Assert.Throws<InventoryDomainException>(()=>db.SaveChanges());
        db.ChangeTracker.Clear();
        Assert.Empty(db.ProductUnits);
        db.ProductUnits.Add(new ProductUnit{ProductId=1800,UnitId=1,ConversionFactor=.000123m});
        db.SaveChanges();
        Assert.Equal(.000123m,db.ProductUnits.Single().ConversionFactor);
    }
}
