using System.IO;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services.DataImport;
using WarePro.Database;

namespace QuanLyHangHoa.Tests.Infrastructure;

public sealed class InvoiceImportMoneySqlTests
{
    [SqlServerConcurrencyFact]
    [Trait("Category","SqlServerConcurrency")]
    public async Task Rounded_line_totals_and_paid_amount_remain_consistent_for_excel_sales_and_purchase_import()
    {
        await using var database=SqlServerTestDatabase.FromEnvironment();
        await database.InitializeAsync();
        await using var db=database.CreateContext();
        foreach(var batch in DatabaseSchemaScripts.BaselineBatches) await db.Database.ExecuteSqlRawAsync(batch);
        await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildUpgradeSql(12,"1.2.0"));
        var admin=new AppUser{Username="qa-xlsx",FullName="QA",PasswordHash=BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")),RoleCode="Quản trị viên",CreatedAt=DateTime.UtcNow,IsActive=true};
        var category=new Category{CategoryCode="QA-CAT",DisplayName="QA category",IsActive=true};
        var brand=new Brand{BrandCode="QA-BRAND",DisplayName="QA brand",IsActive=true};
        var unit=new Unit{UnitCode="QA-UNIT",DisplayName="QA unit",IsActive=true};
        var supplier=new Supplier{SupplierCode="QA-SUP",DisplayName="QA supplier",IsActive=true};
        var customer=new Customer{CustomerCode="QA-CUST",DisplayName="QA customer",IsActive=true};
        db.AddRange(admin,category,brand,unit,supplier,customer);await db.SaveChangesAsync();
        var product=new Product{ProductCode="QA-P",DisplayName="QA product",CategoryId=category.Id,BrandId=brand.Id,DefaultUnitId=unit.Id,DefaultPrice=100m};
        db.Products.Add(product);await db.SaveChangesAsync();
        var service=new DynamicImportService(()=>database.CreateContext());
        foreach(bool purchase in new[]{false,true})
        {
            var type=purchase ? ImportFileType.PurchaseInvoice : ImportFileType.SalesInvoice;
            var code=purchase?"QA-PI":"QA-SI";
            var party=purchase?"SupplierName":"CustomerName";
            var name=purchase?"QA supplier":"QA customer";
            foreach(var (suffix,total,price,paid,expectedSuccess) in new[]{
                ("-RAW",.01m,.02m,.01m,false),
                ("-PRECISION",.02m,.021m,.02m,false),
                ("-PAYPREC",.02m,.02m,.001m,false),
                ("",.02m,.02m,.02m,true)})
            {
                var file=Path.Combine(Path.GetTempPath(),$"warepro-import-money-{Guid.NewGuid():N}.xlsx");
                try{
                    string[] headers=["InvoiceCode","InvoiceDate",party,"TotalAmount","PaidAmount","PaymentStatus","ProductCode","Quantity","UnitPrice","TaxRate","TaxAmount"];
                    using(var workbook=new XLWorkbook())
                    {
                        var sheet=workbook.Worksheets.Add("Invoice");
                        for(int i=0;i<headers.Length;i++)sheet.Cell(1,i+1).Value=headers[i];
                        for(int row=2;row<=3;row++)
                        {
                            sheet.Cell(row,1).Value=code+suffix;
                            sheet.Cell(row,2).Value="2026-07-18";
                            sheet.Cell(row,3).Value=name;
                            sheet.Cell(row,4).Value=total;
                            sheet.Cell(row,5).Value=paid;
                            sheet.Cell(row,6).Value=paid==total?"Paid":"PartiallyPaid";
                            sheet.Cell(row,7).Value=product.ProductCode;
                            sheet.Cell(row,8).Value=.25m;
                            sheet.Cell(row,9).Value=price;
                            sheet.Cell(row,10).Value=0;
                            sheet.Cell(row,11).Value=0;
                        }
                        workbook.SaveAs(file);
                    }
                    var data=DynamicImportService.ReadFile(file);
                    if (suffix is "-PRECISION" or "-PAYPREC") { await Assert.ThrowsAsync<ArgumentException>(() => service.ExecuteImportAsync(data.rows,type,headers.ToDictionary(k=>k,k=>k),admin.Id,false,Guid.NewGuid())); continue; }
                    var result=await service.ExecuteImportAsync(data.rows,type,headers.ToDictionary(k=>k,k=>k),admin.Id,false,Guid.NewGuid());
                    if(expectedSuccess){
                        Assert.Empty(result.Errors);Assert.Equal(2,result.SuccessCount);
                    }else{
                        Assert.NotEmpty(result.Errors);Assert.Equal(0,result.SuccessCount);
                    }
                }finally{if(File.Exists(file))File.Delete(file);}
            }
        }
        var sales=Assert.Single(await db.SalesInvoices.AsNoTracking().Include(i=>i.Lines).ToListAsync());
        var purchases=Assert.Single(await db.PurchaseInvoices.AsNoTracking().Include(i=>i.Lines).ToListAsync());
        Assert.Equal(.02m,sales.GrandTotal); Assert.Equal(sales.GrandTotal,sales.Lines.Sum(l=>l.GrandTotal));
        Assert.Equal(.02m,purchases.GrandTotal); Assert.Equal(purchases.GrandTotal,purchases.Lines.Sum(l=>l.GrandTotal));
        Assert.Equal(sales.GrandTotal,sales.PaidAmount); Assert.Equal(purchases.GrandTotal,purchases.PaidAmount);
    }
}
