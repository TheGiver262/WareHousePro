using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.ViewModels;
using Xunit;

namespace QuanLyHangHoa.Tests.Services;

public partial class WarrantyClaimServiceTests
{
    [Fact]
    public async Task ManufacturerRepair_ReceiptOnlyAndHandoffAreSeparateWithRetry()
    {
        using var cn = new SqliteConnection("Data Source=:memory:"); cn.Open();
        var id = SeedReplacementClaim(cn, "Open", false);
        var (vm, svc) = NewQaVm(cn, id);
        vm.ManufacturerName = "QA manufacturer";
        await vm.SendManufacturerCommand.ExecuteAsync(null);
        vm = NewQaVm(cn, id).Vm;
        var op = Guid.NewGuid();
        var original = vm.SelectedWarranty!.RowVersion;
        int audit = 0;
        using (var context = CreateContext(cn))
            audit = context.AuditLogs.Count();
        await svc.ReceiveFromManufacturerRepairedAsync(id, "QA repaired", 4, original, op);
        // The new operation must be rejected if the same receipt button is submitted twice.
        using (var context = CreateContext(cn))
        {
            var claim = context.WarrantyClaims.Single(c => c.Id == id);
            Assert.Equal("Ready", claim.Status);
            Assert.Null(claim.ClosedDate);
            Assert.Equal("ManufacturerRepair", claim.ResolutionType);
            Assert.Equal("InWarrantyProcess", context.ProductSerials.Single(s => s.SerialNumber == "DEFECTIVE-1").CurrentStatus);
            Assert.Empty(context.StockIns);
            Assert.Empty(context.StockOuts);
            Assert.True(context.AuditLogs.Count() > audit);
            audit = context.AuditLogs.Count();
        }
        vm = NewQaVm(cn, id).Vm;
        Assert.False(vm.ReceiveManufacturerRepairedCommand.CanExecute(null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ReceiveFromManufacturerRepairedAsync(id,
            "QA repaired again", 4, vm.SelectedWarranty!.RowVersion, Guid.NewGuid()));
        using (var context = CreateContext(cn))
            Assert.Equal(audit, context.AuditLogs.Count());
        await vm.HandoffWarrantyCommand.ExecuteAsync(null);
        using var db = CreateContext(cn);
        Assert.Equal("Closed", db.WarrantyClaims.Single().Status);
        Assert.Equal("Sold", db.ProductSerials.Single(s => s.SerialNumber == "DEFECTIVE-1").CurrentStatus);
        Assert.NotNull(db.WarrantyClaims.Single().ClosedDate);
        Assert.True(db.AuditLogs.Count() > audit);
    }
    [Fact]
    public async Task ManufacturerRepair_RollsBackReceiptIfAuditWriteFails()
    {
        using var cn = new SqliteConnection("Data Source=:memory:"); cn.Open();
        var id = SeedReplacementClaim(cn, "Open", false);
        var (vm, svc) = NewQaVm(cn, id);
        await vm.SendManufacturerCommand.ExecuteAsync(null);
        vm = NewQaVm(cn, id).Vm;
        using (var cmd = cn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TRIGGER FailWarrantyReceiptAudit
                BEFORE INSERT ON AuditLog
                WHEN NEW.ActionCode = 'RECEIVE_REPAIRED'
                BEGIN SELECT RAISE(ABORT, 'forced audit failure'); END;
                """;
            cmd.ExecuteNonQuery();
        }
        await Assert.ThrowsAsync<DbUpdateException>(() => svc.ReceiveFromManufacturerRepairedAsync(
            id, "QA repaired", 4, vm.SelectedWarranty!.RowVersion, Guid.NewGuid()));
        using var context = CreateContext(cn);
        Assert.Equal("ManufacturerWait", context.WarrantyClaims.Single().Status);
        Assert.Null(context.WarrantyClaims.Single().ClosedDate);
        Assert.Equal("ReturnedToManufacturer", context.ProductSerials.Single(s => s.SerialNumber == "DEFECTIVE-1").CurrentStatus);
        Assert.False(context.AuditLogs.Any(a => a.ActionCode == "RECEIVE_REPAIRED"));
    }

}
