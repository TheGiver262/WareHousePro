using QuanLyHangHoa.Localization;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Models;

namespace QuanLyHangHoa.Services;

public sealed record InvoiceExportFilter(string Code,string Partner,DateTime? Start,DateTime? End,string Payment,decimal? Min,decimal? Max);

public partial class InvoiceService
{
    private sealed record ExportRow(string Code, DateTime Date,string Partner,decimal Subtotal,decimal Tax,decimal Total,decimal Paid,string Payment,string Status,DateTime? Due);

    public int ExportInvoiceList(string destination, bool purchases, InvoiceExportFilter filter, Localizer? localization = null)
    {
        using var db=_contextFactory();
        // A single filtered query projects header columns only. No invoice lines or UI pages are loaded.
        IEnumerable<ExportRow> rows=purchases
            ? ApplyPurchaseInvoiceFilters(db.PurchaseInvoices.AsNoTracking(),filter.Code,filter.Partner,filter.Start,filter.End,filter.Payment,filter.Min,filter.Max)
              .OrderByDescending(i=>i.InvoiceDate).ThenByDescending(i=>i.Id)
              .Select(i=>new ExportRow(i.InvoiceCode,i.InvoiceDate,i.Supplier.DisplayName,i.SubTotal,i.TaxAmount,i.GrandTotal,i.PaidAmount,i.PaymentStatus,i.Status,i.DueDate))
            : ApplySalesInvoiceFilters(db.SalesInvoices.AsNoTracking(),filter.Code,filter.Partner,filter.Start,filter.End,filter.Payment,filter.Min,filter.Max)
              .OrderByDescending(i=>i.InvoiceDate).ThenByDescending(i=>i.Id)
              .Select(i=>new ExportRow(i.InvoiceCode,i.InvoiceDate,i.Customer.DisplayName,i.SubTotal,i.TaxAmount,i.GrandTotal,i.PaidAmount,i.PaymentStatus,i.Status,i.DueDate));
        var full=Path.GetFullPath(destination);
        var tmp=Path.Combine(Path.GetDirectoryName(full)!, $".warepro-export-{Guid.NewGuid():N}.tmp");
        try
        {
            var count=WriteInvoiceWorkbook(tmp,rows,purchases, localization ?? Loc.Current);
            File.Move(tmp,full,overwrite:true);
            return count;
        }
        finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }

    private static int WriteInvoiceWorkbook(string path,IEnumerable<ExportRow> rows,bool purchases, Localizer localization)
    {
        using var file=SpreadsheetDocument.Create(path,SpreadsheetDocumentType.Workbook);
        var wb=file.AddWorkbookPart(); wb.Workbook=new Workbook();
        var st=wb.AddNewPart<WorkbookStylesPart>();
        st.Stylesheet=new Stylesheet(
            new NumberingFormats(new NumberingFormat{NumberFormatId=164,FormatCode="dd/mm/yyyy"},new NumberingFormat{NumberFormatId=165,FormatCode="#,##0.##"}){Count=2},
            new Fonts(new Font()){Count=1},new Fills(new Fill(new PatternFill{PatternType=PatternValues.None}),new Fill(new PatternFill{PatternType=PatternValues.Gray125})){Count=2},
            new Borders(new Border()){Count=1},new CellStyleFormats(new CellFormat()){Count=1},
            new CellFormats(new CellFormat(),new CellFormat{NumberFormatId=164,ApplyNumberFormat=true},new CellFormat{NumberFormatId=165,ApplyNumberFormat=true}){Count=3});
        st.Stylesheet.Save();
        var sheet=wb.AddNewPart<WorksheetPart>();
        uint rowNumber=1;
        string[] labels = ["Số hóa đơn","Ngày","Nhà cung cấp","Khách hàng","Trước thuế","Thuế","Tổng tiền","Đã trả","Thanh toán","Hiệu lực hóa đơn","Không áp dụng","Chưa thanh toán","Đã thanh toán","Thanh toán một phần","Quá hạn","Đã hủy","Có hiệu lực"];
        var translated = labels.ToDictionary(label => label, localization.Translate);
        string T(string label) => translated[label];
        using(var writer=OpenXmlWriter.Create(sheet))
        {
            writer.WriteStartElement(new Worksheet());
            writer.WriteElement(new Columns(new Column{Min=1,Max=9,Width=22,CustomWidth=true}));
            writer.WriteStartElement(new SheetData());
            writer.WriteStartElement(new Row{RowIndex=rowNumber});
            string[] headers=[T("Số hóa đơn"),T("Ngày"),purchases?T("Nhà cung cấp"):T("Khách hàng"),T("Trước thuế"),T("Thuế"),T("Tổng tiền"),T("Đã trả"),T("Thanh toán"),T("Hiệu lực hóa đơn")];
            foreach(var h in headers) writer.WriteElement(TextCell(h));
            writer.WriteEndElement();
            foreach(var v in rows)
            {
                if(rowNumber==1048576) throw new InvalidOperationException("Vượt giới hạn số dòng của Excel. Hãy thu hẹp bộ lọc.");
                writer.WriteStartElement(new Row{RowIndex=++rowNumber});
                writer.WriteElement(TextCell(v.Code));
                writer.WriteElement(new Cell{StyleIndex=1,CellValue=new CellValue(v.Date.ToOADate().ToString("R",CultureInfo.InvariantCulture))});
                writer.WriteElement(TextCell(v.Partner));
                foreach(var amount in new[]{v.Subtotal,v.Tax,v.Total,v.Paid})
                    writer.WriteElement(new Cell{StyleIndex=2,CellValue=new CellValue(amount.ToString(CultureInfo.InvariantCulture))});
                writer.WriteElement(TextCell(v.Status==InvoiceStatus.Voided?T("Không áp dụng"): (IsEffectivelyOverdue(v.Due,v.Payment)?PaymentStatus.Overdue:v.Payment) switch
                {
                    PaymentStatus.Unpaid=>T("Chưa thanh toán"),PaymentStatus.Paid=>T("Đã thanh toán"),PaymentStatus.PartiallyPaid=>T("Thanh toán một phần"),PaymentStatus.Overdue=>T("Quá hạn"),var other=>other
                }));
                writer.WriteElement(TextCell(v.Status==InvoiceStatus.Voided?T("Đã hủy"):T("Có hiệu lực")));
                writer.WriteEndElement();
            }
            writer.WriteEndElement(); writer.WriteEndElement();
        }
        wb.Workbook.AppendChild(new Sheets(new Sheet{Id=wb.GetIdOfPart(sheet),SheetId=1,Name=purchases?"HoaDonMua":"HoaDonBan"}));
        wb.Workbook.Save(); return checked((int)rowNumber-1);
    }
    private static Cell TextCell(string text)=>new Cell(new InlineString(new Text(text??string.Empty))){DataType=CellValues.InlineString};
}
