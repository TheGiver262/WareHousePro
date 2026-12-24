using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using WarePro.Database;
namespace QuanLyHangHoa.Tests.Infrastructure;
public sealed class FinanceAuditSqlTests
{
    [SqlServerConcurrencyFact]
    [Trait("Category","SqlServerConcurrency")]
    public async Task Persisted_invoice_money_balances_and_dashboard_respects_periods_and_fractional_units()
    {
        await using var database=SqlServerTestDatabase.FromEnvironment();
        await database.InitializeAsync();
        await using var db=database.CreateContext();
        foreach (var batch in DatabaseSchemaScripts.BaselineBatches) await db.Database.ExecuteSqlRawAsync(batch);
        await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildUpgradeSql(12,"1.2.0"));
        var admin=new AppUser{Username="qa-invoice",FullName="QA",PasswordHash=BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")),RoleCode="Quản trị viên",CreatedAt=DateTime.UtcNow,IsActive=true};
        var category=new Category{CategoryCode="QA-CAT",DisplayName="QA category",IsActive=true};
        var brand=new Brand{BrandCode="QA-BRAND",DisplayName="QA brand",IsActive=true};
        var unit=new Unit{UnitCode="QA-UNIT",DisplayName="QA unit",IsActive=true};
        var warehouse=new Warehouse{WarehouseCode="QA-WH",DisplayName="QA WH",IsActive=true};
        var customer=new Customer{CustomerCode="QA-CUST",DisplayName="QA customer",IsActive=true};
        db.AddRange(admin,category,brand,unit,warehouse,customer);await db.SaveChangesAsync();
        var products=Enumerable.Range(1,2).Select(i=>new Product{ProductCode=$"QA-P{i}",DisplayName=$"QA {i}",CategoryId=category.Id,BrandId=brand.Id,DefaultUnitId=unit.Id,DefaultPrice=100.05m}).ToList();
        db.Products.AddRange(products); await db.SaveChangesAsync();
        db.StockBalances.Add(new StockBalance{WarehouseId=warehouse.Id,ProductId=products[0].Id,OnHandQuantity=.75m,AvailableQuantity=.75m}); await db.SaveChangesAsync();
        var sale=new SalesInvoice{InvoiceCode="QA-FUTURE",CustomerId=customer.Id,InvoiceDate=new DateTime(DateTime.Today.Year+1,1,1),CreatedAt=DateTime.UtcNow,
            Lines=products.Select(p=>new SalesInvoiceLine{ProductId=p.Id,UnitId=unit.Id,Quantity=1,UnitPrice=100.05m,TaxRate=.1m}).ToList()};
        int id=await new InvoiceService(()=>database.CreateContext()).SaveSalesInvoiceAsync(sale,admin.Id,Guid.NewGuid());
        var invoice=await db.SalesInvoices.AsNoTracking().Include(x=>x.Lines).SingleAsync(i=>i.Id==id);
        var report=new QuanLyHangHoa.ViewModels.ReportViewModel(()=>database.CreateContext());
        report.ActiveTabIndex=1;
        await report.Refresh();
        if(report.StockInOutTonReports.Count==0){await report.Refresh();}
        Assert.True(string.IsNullOrWhiteSpace(report.LoadErrorMessage),report.LoadErrorMessage);
        Assert.Equal(2, report.StockInOutTonReports.Count(row=>row.UnitName=="QA unit"));
        var dash=await new DashboardService(()=>database.CreateContext()).GetStatsAsync();
        // One read of the same persisted snapshot, so failures report each observable actual value.
        Assert.Equal((220.12m,220.12m,20.02m,20.02m,0,0,0m,0m,.75m),
                     (invoice.GrandTotal,invoice.Lines.Sum(l=>l.GrandTotal),invoice.TaxAmount,invoice.Lines.Sum(l=>l.TaxAmount),dash.SalesInvoiceMonthCount,dash.SalesInvoiceYearCount,dash.RevenueMonth,dash.RevenueYear,(decimal)dash.TotalInventoryCount));
    }
}
