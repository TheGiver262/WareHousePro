using System.Linq;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Models;
using Xunit;

namespace QuanLyHangHoa.Tests.Data;

public sealed class StockTransferModelTests
{
    [Fact]
    public void Transfer_supports_assignment_receipts_incidents_and_serial_history()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        var model = db.Model;

        Assert.NotNull(model.FindEntityType(typeof(AppUserWarehouse)));
        Assert.NotNull(model.FindEntityType(typeof(StockTransferLineSerial)));
        Assert.NotNull(model.FindEntityType(typeof(StockTransferReceipt)));
        Assert.NotNull(model.FindEntityType(typeof(StockTransferIncident)));
        Assert.NotNull(model.FindEntityType(typeof(StockTransferIncidentAttachment)));
        var userWarehouseEntity = model.FindEntityType(typeof(AppUserWarehouse));
        Assert.NotNull(userWarehouseEntity);
        var primaryKey = userWarehouseEntity.FindPrimaryKey();
        Assert.NotNull(primaryKey);
        Assert.Equal(2, primaryKey.Properties.Count);
    }
}