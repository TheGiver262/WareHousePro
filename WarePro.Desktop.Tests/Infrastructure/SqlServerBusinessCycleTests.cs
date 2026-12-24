using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using WarePro.Database;

namespace QuanLyHangHoa.Tests.Infrastructure;

/// <summary>Cross-module contract: every write after master-data setup uses the same entry point as the desktop app.</summary>
public sealed class SqlServerBusinessCycleTests
{
    [SqlServerConcurrencyFact]
    [Trait("Category", "SqlServerConcurrency")]
    public async Task Purchase_transfer_sell_collect_and_warranty_reconcile_to_the_same_serial()
    {
        await using var database = SqlServerTestDatabase.FromEnvironment();
        await database.InitializeAsync();
        var secret = Guid.NewGuid().ToString("N")+"aA9!";
        const string serial = "QA-SERIAL-001";
        await using var db = database.CreateContext();
        foreach (var batch in DatabaseSchemaScripts.BaselineBatches)
            await db.Database.ExecuteSqlRawAsync(batch);
        await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildUpgradeSql(12,"1.2.0"));
        var admin = new AppUser {Username="qa-owner",FullName="QA Owner",PasswordHash=BCrypt.Net.BCrypt.HashPassword(secret),RoleCode="Quản trị viên",IsActive=true,CreatedAt=DateTime.UtcNow,MustChangePassword=false};
        var carrier = new AppUser {Username="qa-carrier",FullName="QA Carrier",PasswordHash=BCrypt.Net.BCrypt.HashPassword(secret),RoleCode="Quản trị viên",IsActive=true,CreatedAt=DateTime.UtcNow,MustChangePassword=false};
        db.AppUsers.AddRange(admin,carrier);
        await db.SaveChangesAsync();

        var a = new Warehouse{WarehouseCode="QA-A",DisplayName="QA source",Kind="Physical",IsActive=true};
        var b = new Warehouse{WarehouseCode="QA-B",DisplayName="QA destination",Kind="Physical",IsActive=true};
        db.Warehouses.AddRange(a,b);
        if (!await db.Warehouses.AnyAsync(w=>w.Kind=="InTransit")) db.Warehouses.Add(new Warehouse{WarehouseCode="SYS_IN_TRANSIT",DisplayName="QA transit",Kind="InTransit",IsActive=true});
        var brand=new Brand{BrandCode="QA-BR",DisplayName="QA Brand",IsActive=true}; db.Brands.Add(brand);
        var cat=new Category{CategoryCode="QA-CAT",DisplayName="QA category",IsActive=true}; db.Categories.Add(cat);
        var u=new Unit{UnitCode="QA-U",DisplayName="QA unit",IsActive=true}; db.Units.Add(u);
        var supplier=new Supplier{SupplierCode="QA-S",DisplayName="QA supplier",IsActive=true}; db.Suppliers.Add(supplier);
        var customer=new Customer{CustomerCode="QA-C",DisplayName="QA customer",IsActive=true}; db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var item=new Product{ProductCode="QA-DEVICE",DisplayName="QA device",BrandId=brand.Id,CategoryId=cat.Id,DefaultUnitId=u.Id,DefaultPrice=150m,CostPrice=100m,IsActive=true,IsSerialTracked=true,WarrantyPeriodMonths=12};
        db.Products.Add(item); await db.SaveChangesAsync(); db.ProductUnits.Add(new ProductUnit{ProductId=item.Id,UnitId=u.Id,ConversionFactor=1m,IsBaseUnit=true,IsPurchaseUnit=true,IsSalesUnit=true}); await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildFinalizeSql(12,"1.2.0"));
        var actor=admin.Id;
        var stockIn=new StockInService(database.CreateContext);
        var incoming=new StockIn{DocumentCode="QA-RECEIVE",WarehouseId=a.Id,SupplierId=supplier.Id,PurposeCode="Purchase",ImportDate=DateTime.Today,CreatedAt=DateTime.Now};
        await stockIn.SaveDraftAsync(incoming,[new StockInLine{ProductId=item.Id,UnitId=u.Id,Quantity=1m,UnitPrice=100m,ProductSerials=[new ProductSerial{SerialNumber=serial}]}],actor,Guid.NewGuid());
        var rev=await stockIn.SubmitForApprovalAsync(incoming.Id,incoming.RowVersion,actor,Guid.NewGuid());
        rev=await stockIn.ApproveAsync(incoming.Id,rev,actor,Guid.NewGuid());
        await stockIn.PostAsync(incoming.Id,rev,actor,Guid.NewGuid());
        var stored=await db.ProductSerials.AsNoTracking().SingleAsync(s=>s.SerialNumber==serial);
        Assert.Equal(a.Id,stored.CurrentWarehouseId);
        var siLine=await db.StockInLines.AsNoTracking().SingleAsync(l=>l.StockInId==incoming.Id);
        var inv=new InvoiceService(database.CreateContext);
        await inv.SavePurchaseInvoiceAsync(new PurchaseInvoice{InvoiceCode="QA-PUR",StockInId=incoming.Id,SupplierId=supplier.Id,InvoiceDate=DateTime.Today,Lines=[new PurchaseInvoiceLine{StockInLineId=siLine.Id,ProductId=item.Id,UnitId=u.Id,Quantity=1,UnitPrice=100}]},actor,Guid.NewGuid());
        var transfers=new StockTransferService(database.CreateContext);
        var transfer=new StockTransfer{DocumentCode="QA-MOVE",FromWarehouseId=a.Id,ToWarehouseId=b.Id,TransporterUserId=carrier.Id,TransporterPhone="0900000000",ExpectedArrivalAt=DateTime.Now.AddDays(1),TransferDate=DateTime.Now};
        await transfers.SaveDraftAsync(transfer,[new StockTransferLine{ProductId=item.Id,UnitId=u.Id,Quantity=1,BaseQuantity=1,ProductSerials=[new ProductSerial{Id=stored.Id,SerialNumber=serial}]}],actor,Guid.NewGuid());
        rev=await transfers.SubmitForApprovalAsync(transfer.Id,transfer.RowVersion,actor,Guid.NewGuid());
        rev=await transfers.ApproveAsync(transfer.Id,rev,actor,Guid.NewGuid());
        rev=await transfers.ConfirmSourceHandoverAsync(transfer.Id,rev,actor,Guid.NewGuid());
        rev=await transfers.AcceptCarrierAsync(transfer.Id,rev,actor,carrier.Username,secret,Guid.NewGuid());
        var line=await db.StockTransferLines.AsNoTracking().Include(l=>l.SerialSelections).SingleAsync(l=>l.StockTransferId==transfer.Id);
        await transfers.ReceiveAsync(transfer.Id,rev,actor,Guid.NewGuid(),new ReceiveTransferRequest([new ReceiveTransferLineItem(line.Id,1m,[line.SerialSelections.Single().Id])],"QA receive"));
        Assert.Equal(b.Id,(await db.ProductSerials.AsNoTracking().SingleAsync(s=>s.Id==stored.Id)).CurrentWarehouseId);
        var stockOut=new StockOutService(database.CreateContext);
        var sale=new StockOut{DocumentCode="QA-SHIP",WarehouseId=b.Id,CustomerId=customer.Id,PurposeCode="Sale",ExportDate=DateTime.Today,CreatedAt=DateTime.Now};
        await stockOut.SaveDraftAsync(sale,[new StockOutLine{ProductId=item.Id,UnitId=u.Id,Quantity=1m,UnitPrice=150m,ProductSerials=[new ProductSerial{Id=stored.Id,SerialNumber=serial}]}],actor,Guid.NewGuid());
        rev=await stockOut.SubmitForApprovalAsync(sale.Id,sale.RowVersion,actor,Guid.NewGuid());
        rev=await stockOut.ApproveAsync(sale.Id,rev,actor,Guid.NewGuid());
        await stockOut.PostAsync(sale.Id,rev,actor,Guid.NewGuid());
        var soLine=await db.StockOutLines.AsNoTracking().SingleAsync(l=>l.StockOutId==sale.Id);
        var invoice=new SalesInvoice{InvoiceCode="QA-SALE",StockOutId=sale.Id,CustomerId=customer.Id,InvoiceDate=DateTime.Today,PaidAmount=0,Lines=[new SalesInvoiceLine{StockOutLineId=soLine.Id,ProductId=item.Id,UnitId=u.Id,Quantity=1m,UnitPrice=150m,TaxRate=.1m}]};
        var id=await inv.SaveSalesInvoiceAsync(invoice,actor,Guid.NewGuid());
        invoice=await db.SalesInvoices.AsNoTracking().Include(i=>i.Lines).SingleAsync(i=>i.Id==id);
        Assert.Equal(165m,invoice.GrandTotal);
        invoice.PaidAmount=165m;
        await inv.SaveSalesInvoiceAsync(invoice,actor,Guid.NewGuid());
        var paid=await db.SalesInvoices.AsNoTracking().SingleAsync(i=>i.Id==id);
        Assert.Equal(PaymentStatus.Paid,paid.PaymentStatus); Assert.Equal(paid.GrandTotal,paid.PaidAmount);
        var coverage=await db.WarrantyCoverages.AsNoTracking().SingleAsync(c=>c.ProductSerialId==stored.Id);
        Assert.Equal(id,coverage.SalesInvoiceId); Assert.Equal(customer.Id,coverage.CustomerId);
        var claims=new WarrantyClaimService(database.CreateContext);
        var claim=await claims.CreateClaimAsync("QA-CLAIM",serial,"QA display test",actor,Guid.NewGuid());
        var logged=await db.WarrantyClaims.AsNoTracking().SingleAsync(l=>l.Id==claim);
        Assert.Equal("Open",logged.Status); Assert.Equal(coverage.Id,logged.WarrantyCoverageId);
        var ledgerBeforeRepair=await db.StockLedgers.CountAsync(l=>l.ProductId==item.Id);
        await claims.CompleteRepairAsync(claim,"QA repaired",actor,logged.RowVersion,Guid.NewGuid());
        var ready=await db.WarrantyClaims.AsNoTracking().SingleAsync(l=>l.Id==claim);
        Assert.Equal("Ready",ready.Status);
        Assert.Equal("InWarrantyProcess",(await db.ProductSerials.AsNoTracking().SingleAsync(s=>s.Id==stored.Id)).CurrentStatus);
        await claims.CloseClaimAsync(claim,"QA returned to customer",actor,ready.RowVersion,Guid.NewGuid());
        var closed=await db.WarrantyClaims.AsNoTracking().SingleAsync(l=>l.Id==claim);
        Assert.Equal("Closed",closed.Status);
        var returned=await db.ProductSerials.AsNoTracking().SingleAsync(s=>s.Id==stored.Id);
        Assert.Equal("Sold",returned.CurrentStatus); Assert.Null(returned.CurrentWarehouseId);
        var nextClaim=await claims.CreateClaimAsync("QA-CLAIM-2",serial,"QA repeat issue",actor,Guid.NewGuid());
        Assert.NotEqual(claim,nextClaim);
        var reopened=await db.WarrantyClaims.AsNoTracking().SingleAsync(l=>l.Id==nextClaim);
        Assert.Equal("Open",reopened.Status); Assert.Equal(coverage.Id,reopened.WarrantyCoverageId);
        Assert.Equal(ledgerBeforeRepair,await db.StockLedgers.CountAsync(l=>l.ProductId==item.Id));
        var trace=Assert.Single(new ReportTraceService(database.CreateContext).SearchSerialTrace(new SerialTraceFilter{SearchText=serial})); Assert.Equal("QA-SALE",trace.SalesInvoiceCode); Assert.Equal("QA-RECEIVE",trace.ImportDocCode); Assert.Equal("QA-SHIP",trace.ExportDocCode); Assert.Equal(customer.DisplayName,trace.WarrantyCustomerName);
        var ledger=await db.StockLedgers.AsNoTracking().Where(l=>l.ProductId==item.Id).ToListAsync();
        Assert.Equal(6,ledger.Count); Assert.Equal(3m,ledger.Where(l=>l.MovementType=="In").Sum(l=>l.Quantity)); Assert.Equal(3m,ledger.Where(l=>l.MovementType=="Out").Sum(l=>l.Quantity));
        foreach(var bal in await db.StockBalances.AsNoTracking().Where(l=>l.ProductId==item.Id).ToListAsync())
        {
            var signed=ledger.Where(l=>l.WarehouseId==bal.WarehouseId).Sum(l=>l.MovementType=="In"?l.Quantity:-l.Quantity);
            Assert.Equal(signed,bal.OnHandQuantity); Assert.Equal(0m,bal.OnHandQuantity); Assert.Equal(0m,bal.ReservedQuantity);
        }
        Assert.True(await db.AuditLogs.AsNoTracking().AnyAsync(l=>l.PerformedBy==actor && l.EntityName=="StockIn" && l.EntityId==incoming.Id));
        Assert.True(await db.AuditLogs.AsNoTracking().AnyAsync(l=>l.PerformedBy==actor && l.EntityName=="StockOut" && l.EntityId==sale.Id));
        Assert.True(await db.StockTransferOperations.AsNoTracking().AnyAsync(op=>op.EntityId==transfer.Id));
        // A later defect under the same coverage can require an actual manufacturer replacement.
        await claims.SendToManufacturerAsync(nextClaim,"QA maker","QA-TRACK",DateTime.Today.AddDays(3),"QA send",actor,reopened.RowVersion,Guid.NewGuid());
        var waiting=await db.WarrantyClaims.AsNoTracking().SingleAsync(l=>l.Id==nextClaim);
        await claims.ReceiveFromManufacturerReplacedAsync(nextClaim,"QA-REPLACEMENT-01","QA replacement",actor,waiting.RowVersion,Guid.NewGuid());
        Assert.True(await db.StockIns.AsNoTracking().AnyAsync(d=>d.PurposeCode=="WarrantyReceive"));
        Assert.True(await db.StockOuts.AsNoTracking().AnyAsync(d=>d.PurposeCode=="WarrantyReplacement"));
        var replacement=await db.ProductSerials.AsNoTracking().SingleAsync(s=>s.SerialNumber=="QA-REPLACEMENT-01");
        Assert.Equal("Sold",replacement.CurrentStatus);
        Assert.Equal("Replaced",(await db.ProductSerials.AsNoTracking().SingleAsync(s=>s.Id==stored.Id)).CurrentStatus);
    }

    [SqlServerConcurrencyFact]
    [Trait("Category", "SqlServerConcurrency")]
    public async Task Stock_count_accepts_real_positive_and_negative_corrections_once_and_rejects_unknown_purposes()
    {
        await using var database = SqlServerTestDatabase.FromEnvironment();
        await database.InitializeAsync();
        var secret = Guid.NewGuid().ToString("N")+"aA9!";

        await using var db = database.CreateContext();
        foreach (var batch in DatabaseSchemaScripts.BaselineBatches)
            await db.Database.ExecuteSqlRawAsync(batch);
        await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildUpgradeSql(12,"1.2.0"));
        var admin = new AppUser {Username="qa-owner",FullName="QA Owner",PasswordHash=BCrypt.Net.BCrypt.HashPassword(secret),RoleCode="Quản trị viên",IsActive=true,CreatedAt=DateTime.UtcNow,MustChangePassword=false};
        var carrier = new AppUser {Username="qa-carrier",FullName="QA Carrier",PasswordHash=BCrypt.Net.BCrypt.HashPassword(secret),RoleCode="Quản trị viên",IsActive=true,CreatedAt=DateTime.UtcNow,MustChangePassword=false};
        db.AppUsers.AddRange(admin,carrier);
        await db.SaveChangesAsync();

        var a = new Warehouse{WarehouseCode="QA-A",DisplayName="QA source",Kind="Physical",IsActive=true};
        var b = new Warehouse{WarehouseCode="QA-B",DisplayName="QA destination",Kind="Physical",IsActive=true};
        db.Warehouses.AddRange(a,b);
        if (!await db.Warehouses.AnyAsync(w=>w.Kind=="InTransit")) db.Warehouses.Add(new Warehouse{WarehouseCode="SYS_IN_TRANSIT",DisplayName="QA transit",Kind="InTransit",IsActive=true});
        var brand=new Brand{BrandCode="QA-BR",DisplayName="QA Brand",IsActive=true}; db.Brands.Add(brand);
        var cat=new Category{CategoryCode="QA-CAT",DisplayName="QA category",IsActive=true}; db.Categories.Add(cat);
        var u=new Unit{UnitCode="QA-U",DisplayName="QA unit",IsActive=true}; db.Units.Add(u);
        var supplier=new Supplier{SupplierCode="QA-S",DisplayName="QA supplier",IsActive=true}; db.Suppliers.Add(supplier);
        var customer=new Customer{CustomerCode="QA-C",DisplayName="QA customer",IsActive=true}; db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var item=new Product{ProductCode="QA-DEVICE",DisplayName="QA device",BrandId=brand.Id,CategoryId=cat.Id,DefaultUnitId=u.Id,DefaultPrice=150m,CostPrice=100m,IsActive=true,IsSerialTracked=false,WarrantyPeriodMonths=12};
        db.Products.Add(item); await db.SaveChangesAsync(); db.ProductUnits.Add(new ProductUnit{ProductId=item.Id,UnitId=u.Id,ConversionFactor=1m,IsBaseUnit=true,IsPurchaseUnit=true,IsSalesUnit=true}); await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildFinalizeSql(12,"1.2.0"));
        var actor=admin.Id;
        var count=new StockCountService(database.CreateContext);
        StockCountSession Make(string code,decimal sys,decimal qty,int copies=1)=>new()
        {
            WarehouseId=a.Id,SessionCode=code,Status="đã kiểm kê",CountDate=DateTime.Now,
            Lines=Enumerable.Range(0,copies).Select(_=>new StockCountLine{ProductId=item.Id,SystemQuantity=sys,CountedQuantity=qty}).ToList()
        };
        var one=Make("QA-COUNT-1",0,7); var stale=Make("QA-COUNT-2",0,7);
        await count.CreateAsync(one,actor,Guid.NewGuid());
        await count.CreateAsync(stale,actor,Guid.NewGuid());
        await count.ProcessResultsAsync(one.Id,actor,Guid.NewGuid());
        await Assert.ThrowsAsync<InventoryDomainException>(()=>count.ProcessResultsAsync(stale.Id,actor,Guid.NewGuid()));
        async Task<decimal> Balance()=>await db.StockBalances.AsNoTracking().Where(x=>x.WarehouseId==a.Id&&x.ProductId==item.Id).Select(x=>x.OnHandQuantity).SingleAsync();
        Assert.Equal(7m,await Balance());
        var duplicate=Make("QA-COUNT-DUP",7,9,2);
        await Assert.ThrowsAsync<InventoryDomainException>(async()=>{
            await count.CreateAsync(duplicate,actor,Guid.NewGuid());
            await count.ProcessResultsAsync(duplicate.Id,actor,Guid.NewGuid());
        });
        Assert.Equal(7m,await Balance());
        var minus=Make("QA-COUNT-3",7,5);
        await count.CreateAsync(minus,actor,Guid.NewGuid()); await count.ProcessResultsAsync(minus.Id,actor,Guid.NewGuid());
        Assert.Equal(5m,await Balance());
        var pos=await db.StockIns.AsNoTracking().SingleAsync(i=>i.StockCountSessionId==one.Id);
        var neg=await db.StockOuts.AsNoTracking().SingleAsync(i=>i.StockCountSessionId==minus.Id);
        Assert.Equal("Adjustment",pos.PurposeCode); Assert.Equal("Adjustment",neg.PurposeCode);
        var ex= new QuanLyHangHoa.Data.DatabaseWriteExecutor(database.CreateContext);
        foreach (var sql in new[]{"UPDATE dbo.StockIn SET PurposeCode=N'NotKnown' WHERE StockCountSessionId IS NOT NULL", "UPDATE dbo.StockOut SET PurposeCode=N'NotKnown' WHERE StockCountSessionId IS NOT NULL"})
        {
            var invalid=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>ex.ExecuteAsync(
                new QuanLyHangHoa.Data.DatabaseWriteRequest("qa.invalid-purpose", Guid.NewGuid()),
                async(cx,ct)=>{await cx.Database.ExecuteSqlRawAsync(sql,ct);}));
            Assert.Equal(547,invalid.Number);
        }
        Assert.Equal(2,await db.StockLedgers.AsNoTracking().CountAsync(l=>l.ProductId==item.Id));
    }
}
