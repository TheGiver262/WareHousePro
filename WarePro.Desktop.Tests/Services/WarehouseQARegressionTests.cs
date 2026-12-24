using Microsoft.Data.Sqlite;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Tests.Helpers;
using QuanLyHangHoa.ViewModels;
using Xunit;

namespace QuanLyHangHoa.Tests.Services;

public sealed class WarehouseQARegressionTests : IDisposable
{
    private const int ProductId = 1800;
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly StockCountService _service;

    public WarehouseQARegressionTests()
    {
        _connection.Open();
        using var db = DatabaseHelper.CreateContext(_connection);
        DatabaseHelper.SeedBasicData(db);
        db.AppUsers.Find(1)!.RoleCode = "Quản lý";
        db.Products.Add(new Product { Id = ProductId, ProductCode = "COUNT-QA", DisplayName = "Count QA",
            CategoryId = 1, BrandId = 1, DefaultUnitId = 1, DefaultPrice = 10m, IsActive = true });
        db.StockBalances.Add(new StockBalance { ProductId = ProductId, WarehouseId = 1,
            OnHandQuantity = 5m, AvailableQuantity = 5m });
        db.SaveChanges();
        _service = new StockCountService(() => DatabaseHelper.CreateContext(_connection));
    }

    public void Dispose() => _connection.Dispose();

    private static StockCountLine Line(decimal counted) => new() { ProductId = ProductId,
        SystemQuantity = 5m, CountedQuantity = counted, VarianceQuantity = counted - 5m };

    private static StockCountSession Session(string code, decimal counted) => new() {
        SessionCode = code, WarehouseId = 1, Status = "đã kiểm kê", CreatedBy = 1,
        CountDate = DateTime.UtcNow, Lines = new List<StockCountLine> { Line(counted) } };

    [Theory]
    [InlineData(7)]
    [InlineData(3)]
    public async Task Overlapping_counts_must_not_adjust_the_same_stock_twice(int physical)
    {
        var a = Session("QA-A", physical);
        var b = Session("QA-B", physical);
        await _service.CreateAsync(a, 1, Guid.NewGuid());
        await _service.CreateAsync(b, 1, Guid.NewGuid());
        await _service.ProcessResultsAsync(a.Id, 1, Guid.NewGuid());
        await _service.ProcessResultsAsync(a.Id, 1, Guid.NewGuid()); // retry of the same session
        await Assert.ThrowsAsync<InventoryDomainException>(() => _service.ProcessResultsAsync(b.Id, 1, Guid.NewGuid()));

        using var after = DatabaseHelper.CreateContext(_connection);
        var balance = after.StockBalances.Single(i => i.ProductId == ProductId);
        Assert.Equal((decimal)physical, balance.OnHandQuantity);
        Assert.Equal((decimal)physical, balance.AvailableQuantity);
        Assert.Single(after.StockLedgers.Where(i => i.ProductId == ProductId));
        Assert.Equal(1, after.StockIns.Count() + after.StockOuts.Count());
        Assert.Equal("đã kiểm kê", after.StockCountSessions.Find(b.Id)!.Status);
    }

    [Fact]
    public async Task Duplicate_SKU_is_rejected_before_persisting_a_new_session()
    {
        var session = Session("QA-DUP", 7); session.Lines.Add(Line(7));
        await Assert.ThrowsAsync<InventoryDomainException>(() => _service.CreateAsync(session, 1, Guid.NewGuid()));
        using var db = DatabaseHelper.CreateContext(_connection);
        Assert.Empty(db.StockCountSessions);
        Assert.Empty(db.StockLedgers);
        Assert.Equal(5m, db.StockBalances.Single(i => i.ProductId == ProductId).OnHandQuantity);
    }

    [Fact]
    public async Task Legacy_duplicate_SKU_cannot_post_adjustments()
    {
        var session = Session("QA-OLD-DUP", 7); session.Lines.Add(Line(7));
        using(var db = DatabaseHelper.CreateContext(_connection)) { db.StockCountSessions.Add(session); db.SaveChanges(); }
        await Assert.ThrowsAsync<InventoryDomainException>(() => _service.ProcessResultsAsync(session.Id, 1, Guid.NewGuid()));
        using var after = DatabaseHelper.CreateContext(_connection);
        Assert.Empty(after.StockLedgers);
        Assert.Equal(5m, after.StockBalances.Single(i => i.ProductId == ProductId).OnHandQuantity);
    }

    [Fact]
    public void Rebinding_same_product_does_not_silently_rebase_a_physical_count()
    {
        decimal currentStock = 5m;
        var editor = new StockCountLineEditor(_ => currentStock) {
            SelectedProduct = new Product { Id = ProductId, ProductCode = "QA-X", DisplayName = "X" },
            CountedQuantity = 7m };
        currentStock = 8m;
        editor.SelectedProduct = new Product { Id = ProductId, ProductCode = "QA-X", DisplayName = "X" };
        Assert.Equal(5m, editor.SystemQuantity);
        Assert.Equal(7m, editor.CountedQuantity);
    }

    [Fact]
    public void Changing_SKU_does_not_transfer_the_old_physical_count_or_serials()
    {
        var a = new Product { Id = 1810, ProductCode = "QA-X", DisplayName = "X", IsSerialTracked = true };
        var b = new Product { Id = 1811, ProductCode = "QA-Y", DisplayName = "Y", IsSerialTracked = true };
        var editor = new StockCountLineEditor(id => id == a.Id ? 5m : 1m) {
            SelectedProduct = a, CountedQuantity = 7m, SerialNumbers = "X-6,X-7" };
        editor.SelectedProduct = b;
        Assert.Null(editor.CountedQuantity);
        Assert.Equal(string.Empty, editor.SerialNumbers);
        Assert.Equal(1m, editor.SystemQuantity);
    }
}
