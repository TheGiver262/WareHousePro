using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Tests.Helpers;
using QuanLyHangHoa.ViewModels;

namespace QuanLyHangHoa.Tests.ViewModels;

public sealed class StockLifecycleViewModelTests
{
    [Theory]
    [InlineData(nameof(StockDocumentStatus.PendingApproval))]
    [InlineData(nameof(StockDocumentStatus.Approved))]
    public async Task StockIn_resume_states_are_processable_but_not_editable(string status)
    {
        using var connection = OpenDatabase();
        var viewModel = new StockInViewModel(Manager(), () => CreateContext(connection.ConnectionString))
        {
            Status = status
        };
        await viewModel.InitializationTask;

        Assert.False(viewModel.CanEdit);
        Assert.True(viewModel.CanApprove);
    }

    [Theory]
    [InlineData(nameof(StockDocumentStatus.PendingApproval))]
    [InlineData(nameof(StockDocumentStatus.Approved))]
    public async Task StockOut_resume_states_are_processable_but_not_editable(string status)
    {
        using var connection = OpenDatabase();
        var viewModel = new StockOutViewModel(Manager(), () => CreateContext(connection.ConnectionString))
        {
            Status = status
        };
        await viewModel.InitializationTask;

        Assert.False(viewModel.CanEdit);
        Assert.True(viewModel.CanApprove);
    }

    [Fact]
    public async Task StockIn_draft_can_be_submitted_by_warehouse_user()
    {
        using var connection = OpenDatabase();
        var viewModel = new StockInViewModel(WarehouseUser(), () => CreateContext(connection.ConnectionString));
        await viewModel.InitializationTask;

        Assert.True(viewModel.CanEdit);
        Assert.True(viewModel.CanApprove);
    }

    [Fact]
    public async Task StockOut_draft_can_be_submitted_by_warehouse_user()
    {
        using var connection = OpenDatabase();
        var viewModel = new StockOutViewModel(WarehouseUser(), () => CreateContext(connection.ConnectionString));
        await viewModel.InitializationTask;

        Assert.True(viewModel.CanEdit);
        Assert.True(viewModel.CanApprove);
    }

    [Theory]
    [InlineData(nameof(StockDocumentStatus.PendingApproval))]
    [InlineData(nameof(StockDocumentStatus.Approved))]
    public void StockTransfer_resume_states_are_processable_but_not_editable(string status)
    {
        using var connection = OpenDatabase();
        var viewModel = new StockTransferViewModel(Manager(), () => DatabaseHelper.CreateContext(connection))
        {
            Status = status
        };

        Assert.False(viewModel.CanEdit);
        if (status == nameof(StockDocumentStatus.PendingApproval))
        {
            Assert.True(viewModel.CanApprove);
        }
        else if (status == nameof(StockDocumentStatus.Approved))
        {
            Assert.True(viewModel.CanConfirmHandover);
        }
    }

    [Fact]
    public async Task StockTransfer_submit_flow_uses_separate_operation_ids_and_transitions_to_pending_approval()
    {
        using var connection = OpenDatabase();
        int whSourceId, whDestId;
        using (var setup = DatabaseHelper.CreateContext(connection))
        {
            var wh2 = new Warehouse
            {
                WarehouseCode = "WH2-SUBMIT",
                DisplayName = "Destination WH",
                IsActive = true,
                Kind = WarehouseKind.Physical.ToString()
            };
            setup.Warehouses.Add(wh2);
            setup.Products.Add(new Product
            {
                Id = 10,
                ProductCode = "P-SUBMIT-1",
                DisplayName = "Product Submit 1",
                CategoryId = 1,
                BrandId = 1,
                DefaultUnitId = 1,
                DefaultPrice = 100m,
                IsActive = true,
                IsSerialTracked = false
            });
            setup.SaveChanges();

            whSourceId = 1;
            whDestId = wh2.Id;

            setup.StockBalances.Add(new StockBalance
            {
                ProductId = 10,
                WarehouseId = whSourceId,
                OnHandQuantity = 100m,
                AvailableQuantity = 100m
            });
            setup.AppUserWarehouses.AddRange(
                new AppUserWarehouse { AppUserId = 1, WarehouseId = whSourceId, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow },
                new AppUserWarehouse { AppUserId = 1, WarehouseId = whDestId, IsActive = true, CreatedBy = 1, CreatedAt = DateTime.UtcNow }
            );
            setup.SaveChanges();
        }

        var service = new StockTransferService(() => DatabaseHelper.CreateContext(connection));

        // Step 1: SaveDraft with its own operationId
        var saveDraftOpId = Guid.NewGuid();
        var transfer = new StockTransfer
        {
            DocumentCode = "ST-SUBMIT-FLOW-01",
            FromWarehouseId = whSourceId,
            ToWarehouseId = whDestId,
            TransferDate = DateTime.Today,
            TransporterUserId = 1,
            TransporterPhone = "0901234567",
            ExpectedArrivalAt = DateTime.Today.AddDays(1).AddHours(18).AddMinutes(30),
            Status = StockTransferStatus.Draft.ToString()
        };
        var lines = new List<StockTransferLine>
        {
            new() { ProductId = 10, UnitId = 1, Quantity = 5m, BaseQuantity = 5m }
        };

        await service.SaveDraftAsync(transfer, lines, userId: 1, saveDraftOpId);
        Assert.True(transfer.Id > 0);
        Assert.Equal(StockTransferStatus.Draft.ToString(), transfer.Status);

        // Step 2: SubmitForApproval with a DIFFERENT operationId (P1 fix)
        var submitOpId = Guid.NewGuid();
        Assert.NotEqual(saveDraftOpId, submitOpId);

        var newRv = await service.SubmitForApprovalAsync(transfer.Id, transfer.RowVersion, userId: 1, submitOpId);
        Assert.NotNull(newRv);

        // Verify DB status
        using var verifyDb = DatabaseHelper.CreateContext(connection);
        var persisted = await verifyDb.StockTransfers.FindAsync(transfer.Id);
        Assert.NotNull(persisted);
        Assert.Equal(StockTransferStatus.PendingApproval.ToString(), persisted!.Status);
    }

    [Theory]
    [InlineData(nameof(StockDocumentStatus.PendingApproval))]
    [InlineData(nameof(StockDocumentStatus.Approved))]
    public void StockAdjustment_resume_states_are_processable_but_not_editable(string status)
    {
        using var connection = OpenDatabase();
        var viewModel = new StockAdjustmentViewModel(Manager(), () => DatabaseHelper.CreateContext(connection))
        {
            IsEditMode = true,
            Status = status
        };

        Assert.False(viewModel.IsEditMode);
        Assert.True(viewModel.CanProcessLifecycle);
    }

    private static AppUser WarehouseUser() => new()
    {
        Id = 2,
        Username = "warehouse",
        RoleCode = "Nhân viên kho",
        IsActive = true
    };

    private static AppUser Manager() => new()
    {
        Id = 1,
        Username = "manager",
        RoleCode = "Quản lý",
        IsActive = true
    };

    private static SqliteConnection OpenDatabase()
    {
        var connection = new SqliteConnection($"Data Source=stock-lifecycle-{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        connection.Open();
        using var db = DatabaseHelper.CreateContext(connection);
        DatabaseHelper.SeedBasicData(db);
        return connection;
    }

    private static AppDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;
        return new AppDbContext(options);
    }
}
