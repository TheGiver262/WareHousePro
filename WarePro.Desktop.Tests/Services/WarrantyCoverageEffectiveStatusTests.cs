using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Tests.Helpers;
using QuanLyHangHoa.ViewModels;
using Xunit;

namespace QuanLyHangHoa.Tests.Services;

public class WarrantyCoverageEffectiveStatusTests
{
    [Theory]
    [InlineData("Active", -1, "NotStarted")]
    [InlineData("Active", 0, "Active")]
    [InlineData("Active", 1, "Active")]
    [InlineData("Active", 2, "Expired")]
    [InlineData("Inactive", -1, "Inactive")]
    [InlineData("Voided", 0, "Voided")]
    public void DateRangeIsInclusiveForTheEntireCalendarDay(string stored, int asOfOffset, string expected)
    {
        var date = new DateTime(2027, 1, 31);
        Assert.Equal(expected, WarrantyClaimService.GetEffectiveCoverageStatus(
            stored, date.AddHours(23), date.AddDays(1), date.AddDays(asOfOffset).AddHours(12)));
    }

    [Fact]
    public async Task FutureRightsAndInactiveRightsAreFilterableWithoutChangingStoredRights()
    {
        using var cn = new SqliteConnection("Data Source=:memory:"); cn.Open();
        using (var db = DatabaseHelper.CreateContext(cn))
        {
            DatabaseHelper.SeedBasicData(db);
            var p = new Product { ProductCode = "QA-W-COV", DisplayName = "QA coverage", CategoryId = 1, BrandId = 1, DefaultUnitId = 1, IsSerialTracked = true };
            db.Products.Add(p); db.SaveChanges();
            for (int i = 0; i < 3; i++)
            {
                var serial = new ProductSerial { ProductId = p.Id, SerialNumber = $"QA-COV-{i}", CurrentStatus = "Sold" };
                db.ProductSerials.Add(serial); db.SaveChanges();
                db.WarrantyCoverages.Add(new WarrantyCoverage { ProductSerialId = serial.Id, CustomerId = 1,
                    WarrantyStartDate = DateTime.Today.AddDays(i == 0 ? 1 : -1),
                    WarrantyEndDate = DateTime.Today.AddDays(5), CoverageStatus = i == 2 ? "Inactive" : "Active" });
            }
            db.SaveChanges();
        }
        var vm = new WarrantyCoverageViewModel(() => DatabaseHelper.CreateContext(cn));
        await vm.LoadData();
        Assert.Null(vm.LoadErrorMessage);
        Assert.Equal(3, vm.TotalCount);
        Assert.Equal(1, vm.NotStartedCount);
        Assert.Equal(1, vm.ActiveCount);
        Assert.Equal(1, vm.InactiveCount);
        Assert.Contains("NotStarted", vm.StatusFilterOptions);
        vm.SelectedStatusFilter = "NotStarted";
        await vm.LoadData();
        Assert.Equal("QA-COV-0", Assert.Single(vm.Coverages).ProductSerial.SerialNumber);
        vm.SelectedStatusFilter = "Inactive";
        await vm.LoadData();
        Assert.Equal("QA-COV-2", Assert.Single(vm.Coverages).ProductSerial.SerialNumber);
        using var check = DatabaseHelper.CreateContext(cn);
        Assert.Equal(2, check.WarrantyCoverages.AsNoTracking().Count(w => w.CoverageStatus == "Active"));
    }
}
