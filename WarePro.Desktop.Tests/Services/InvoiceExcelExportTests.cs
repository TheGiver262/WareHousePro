using ClosedXML.Excel;
using QuanLyHangHoa.Localization;
using System.Reflection;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Data.Sqlite;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Tests.Helpers;
using System.IO;

namespace QuanLyHangHoa.Tests.Services;
public sealed class InvoiceExcelExportTests
{
    [Theory]
    [InlineData(false,"vi")]
    [InlineData(false,"en")]
    [InlineData(true,"vi")]
    [InlineData(true,"en")]
    public void Export_includes_all_103_filtered_headers_even_after_first_100_and_keeps_document_status(bool purchase, string language)
    {
        using var c=new SqliteConnection("Data Source=:memory:");
        c.Open(); AppDbContext Db()=>DatabaseHelper.CreateContext(c);
        var day=new DateTime(2026,1,10);
        using(var db=Db())
        {
            DatabaseHelper.SeedBasicData(db);
            for(int i=1;i<=106;i++)
            {
                string code=(i==104?"OTHER":"QA")+i.ToString("D3");
                var date=i==105?day.AddDays(10):day;
                decimal sub=i==106?999m:100.25m;
                var status=i==103?InvoiceStatus.Voided:InvoiceStatus.Active;
                if(purchase) db.PurchaseInvoices.Add(new PurchaseInvoice{InvoiceCode=code,SupplierId=1,InvoiceDate=date,CreatedAt=day,CreatedBy=1,SubTotal=sub,GrandTotal=sub,PaymentStatus=PaymentStatus.Unpaid,Status=status});
                else db.SalesInvoices.Add(new SalesInvoice{InvoiceCode=code,CustomerId=1,InvoiceDate=date,CreatedAt=day,CreatedBy=1,SubTotal=sub,GrandTotal=sub,PaymentStatus=PaymentStatus.Unpaid,Status=status});
            }
            db.SaveChanges();
        }
        var path=Path.Combine(Path.GetTempPath(),$"warepro-export-regression-{Guid.NewGuid():N}.xlsx");
        try
        {
            var filter=new InvoiceExportFilter("QA",purchase?"General Supplier":"General Customer",day,day,"",100m,101m);
            var localization = (Localizer)Activator.CreateInstance(typeof(Localizer), BindingFlags.NonPublic | BindingFlags.Instance, null, new object?[] { null, null }, null)!;
            localization.Language = language;
            int count=new InvoiceService(Db).ExportInvoiceList(path,purchase,filter,localization);
            Assert.Equal("QA103", localization.Display("QA103"));
            Assert.Equal(103,count);
            using(var doc=SpreadsheetDocument.Open(path,false))
                Assert.Empty(new OpenXmlValidator().Validate(doc));
            using var book=new XLWorkbook(path);var sheet=book.Worksheets.Single();
            Assert.Equal(104,sheet.LastRowUsed()!.RowNumber());
            Assert.Equal("QA103",sheet.Cell("A2").GetString());
            Assert.Equal("QA001",sheet.Cell("A104").GetString());
            Assert.Equal(100.25m,sheet.Cell("F104").GetValue<decimal>());
            Assert.Equal(day,sheet.Cell("B104").GetDateTime());
            Assert.Equal(language=="en"?"Voided":"Đã hủy",sheet.Cell("I2").GetString());
            Assert.Equal(language=="en"?"Not applicable":"Không áp dụng",sheet.Cell("H2").GetString());
            Assert.Equal(language=="en"?"Active":"Có hiệu lực",sheet.Cell("I104").GetString());
            Assert.Equal(language=="en"?"Invoice number":"Số hóa đơn",sheet.Cell("A1").GetString());
            Assert.Equal(103,sheet.Column(1).CellsUsed().Skip(1).Select(cell=>cell.GetString()).Distinct().Count());
        }
        finally{if(File.Exists(path))File.Delete(path);}
    }
}
