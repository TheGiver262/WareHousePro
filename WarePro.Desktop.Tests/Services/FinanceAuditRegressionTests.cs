using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Tests.Helpers;

namespace QuanLyHangHoa.Tests.Services;
public sealed class FinanceAuditRegressionTests
{
    private static SqliteConnection Start()
    {
        var c = new SqliteConnection("Data Source=:memory:");
        c.Open();
        using var db=DatabaseHelper.CreateContext(c);
        DatabaseHelper.SeedBasicData(db);
        for (int i=1; i<=2; i++) db.Products.Add(new Product { Id=i, ProductCode=$"QA-P{i}", DisplayName=$"QA product {i}", CategoryId=1, BrandId=1, DefaultUnitId=1, DefaultPrice=100.05m});
        db.SaveChanges();
        return c;
    }
    private static SalesInvoice Sale(DateTime date, decimal price, decimal tax=0m) => new(){
        InvoiceCode="QA-SALE", CustomerId=1, InvoiceDate=date, CreatedAt=DateTime.Now,
        Lines=[new SalesInvoiceLine { ProductId=1, UnitId=1, Quantity=1, UnitPrice=price, TaxRate=tax },
               new SalesInvoiceLine { ProductId=2, UnitId=1, Quantity=1, UnitPrice=price, TaxRate=tax }]};
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Tax_and_total_are_rounded_per_line_before_header(bool purchase)
    {
        using var c=Start();
        AppDbContext Db()=>DatabaseHelper.CreateContext(c);
        var service=new InvoiceService(Db);
        using var check=Db();
        if(!purchase){
            var id=await service.SaveSalesInvoiceAsync(Sale(DateTime.Today,100.05m,.1m),1,Guid.NewGuid());
            var inv=await check.SalesInvoices.Include(i=>i.Lines).SingleAsync(i=>i.Id==id);
            Assert.Equal(220.12m,inv.GrandTotal); Assert.Equal(20.02m,inv.TaxAmount);
            Assert.All(inv.Lines, l=>Assert.Equal(10.01m,l.TaxAmount)); Assert.Equal(inv.GrandTotal,inv.Lines.Sum(l=>l.GrandTotal));
        } else {
            var inv=new PurchaseInvoice{ InvoiceCode="QA-PUR", SupplierId=1, InvoiceDate=DateTime.Today, CreatedAt=DateTime.Now, Lines=[new PurchaseInvoiceLine{ProductId=1,UnitId=1,Quantity=1,UnitPrice=100.05m,TaxRate=.1m},new PurchaseInvoiceLine{ProductId=2,UnitId=1,Quantity=1,UnitPrice=100.05m,TaxRate=.1m}] };
            var id=await service.SavePurchaseInvoiceAsync(inv,1,Guid.NewGuid());
            var saved=await check.PurchaseInvoices.Include(i=>i.Lines).SingleAsync(i=>i.Id==id);
            Assert.Equal(220.12m,saved.GrandTotal); Assert.Equal(20.02m,saved.TaxAmount);
            Assert.All(saved.Lines, l=>Assert.Equal(10.01m,l.TaxAmount)); Assert.Equal(saved.GrandTotal,saved.Lines.Sum(l=>l.GrandTotal));
        }
    }

    [Fact] public async Task Saving_unlinked_line_with_unit_from_another_product_is_rejected_atomically(){
        using var c=Start();
        AppDbContext Db()=>DatabaseHelper.CreateContext(c);
        using(var db=Db()){db.Units.Add(new Unit{Id=2,UnitCode="QA-BOX",DisplayName="QA box",IsActive=true});db.SaveChanges();}
        var invoice=Sale(DateTime.Today,100m);
        invoice.Lines.First().UnitId=2;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>new InvoiceService(Db).SaveSalesInvoiceAsync(invoice,1,Guid.NewGuid()));
        using var check=Db();Assert.Empty(check.SalesInvoices);
    }
    [Fact] public void Changing_product_on_an_unlinked_saved_line_rebinds_the_default_unit(){
        var old=new Product{Id=1,DefaultUnitId=1}; var replacement=new Product{Id=2,DefaultUnitId=2};
        var sales=new QuanLyHangHoa.ViewModels.SalesInvoiceLineEditor{SelectedProduct=old,SourceUnitId=1};
        var purchases=new QuanLyHangHoa.ViewModels.PurchaseInvoiceLineEditor{SelectedProduct=old,SourceUnitId=1};
        sales.SelectedProduct=replacement;purchases.SelectedProduct=replacement;
        Assert.Equal(2,sales.SourceUnitId??sales.SelectedProduct!.DefaultUnitId);
        Assert.Equal(2,purchases.SourceUnitId??purchases.SelectedProduct!.DefaultUnitId);
    }
    [Fact] public void Both_editors_preview_the_same_rounded_total_that_will_be_saved(){
        var sales=new QuanLyHangHoa.ViewModels.SalesInvoiceLineEditor{Quantity=1m,UnitPrice=100.05m,TaxRate=.1m};
        var purchase=new QuanLyHangHoa.ViewModels.PurchaseInvoiceLineEditor{Quantity=1m,UnitPrice=100.05m,TaxRate=.1m};
        Assert.Equal(110.06m,sales.TotalPrice); Assert.Equal(110.06m,purchase.TotalPrice);
    }
}
