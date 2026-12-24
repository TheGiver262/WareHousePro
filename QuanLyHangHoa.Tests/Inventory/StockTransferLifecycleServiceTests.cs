using QuanLyHangHoa.Inventory;

namespace QuanLyHangHoa.Tests.Inventory;

public sealed class StockTransferLifecycleServiceTests
{
    private readonly StockTransferLifecycleService _service = new();

    [Fact]
    public void Approved_transfer_moves_to_awaiting_carrier_after_source_handover() =>
        Assert.Equal(
            StockTransferStatus.AwaitingCarrier,
            _service.ConfirmSourceHandover(StockTransferStatus.Approved));

    [Fact]
    public void Unaccepted_handover_can_return_to_approved() =>
        Assert.Equal(
            StockTransferStatus.Approved,
            _service.WithdrawSourceHandover(StockTransferStatus.AwaitingCarrier));

    [Theory]
    [InlineData(StockTransferStatus.InTransit, true, StockTransferStatus.PartiallyReceived)]
    [InlineData(StockTransferStatus.InTransit, false, StockTransferStatus.Completed)]
    [InlineData(StockTransferStatus.PartiallyReceived, false, StockTransferStatus.Completed)]
    public void Outcome_updates_receiving_state(
        StockTransferStatus current,
        bool hasRemaining,
        StockTransferStatus expected) =>
        Assert.Equal(expected, _service.ApplyOutcome(current, hasRemaining));

    [Fact]
    public void Accepted_transfer_cannot_be_cancelled() =>
        Assert.Throws<InventoryDomainException>(() =>
            _service.Cancel(StockTransferStatus.InTransit));
}