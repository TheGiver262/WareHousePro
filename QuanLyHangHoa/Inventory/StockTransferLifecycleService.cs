namespace QuanLyHangHoa.Inventory;

public sealed class StockTransferLifecycleService
{
    public StockTransferStatus Submit(StockTransferStatus current) =>
        current == StockTransferStatus.Draft
            ? StockTransferStatus.PendingApproval
            : throw Invalid("Only draft transfers can be submitted.");

    public StockTransferStatus Approve(StockTransferStatus current, bool authorized) =>
        authorized && current == StockTransferStatus.PendingApproval
            ? StockTransferStatus.Approved
            : throw Invalid("Only an authorized manager can approve a pending transfer.");

    public StockTransferStatus Reject(StockTransferStatus current) =>
        current == StockTransferStatus.PendingApproval
            ? StockTransferStatus.Draft
            : throw Invalid("Only pending transfers can be rejected.");

    public StockTransferStatus ConfirmSourceHandover(StockTransferStatus current) =>
        current == StockTransferStatus.Approved
            ? StockTransferStatus.AwaitingCarrier
            : throw Invalid("Only approved transfers can be handed over.");

    public StockTransferStatus WithdrawSourceHandover(StockTransferStatus current) =>
        current == StockTransferStatus.AwaitingCarrier
            ? StockTransferStatus.Approved
            : throw Invalid("Only an unaccepted handover can be withdrawn.");

    public StockTransferStatus AcceptCarrier(StockTransferStatus current) =>
        current == StockTransferStatus.AwaitingCarrier
            ? StockTransferStatus.InTransit
            : throw Invalid("Only an awaiting handover can enter transit.");

    public StockTransferStatus ApplyOutcome(StockTransferStatus current, bool hasRemaining)
    {
        if (current is not StockTransferStatus.InTransit and not StockTransferStatus.PartiallyReceived)
            throw Invalid("Only in-transit transfers can receive outcomes.");
        return hasRemaining ? StockTransferStatus.PartiallyReceived : StockTransferStatus.Completed;
    }

    public StockTransferStatus StartReturn(StockTransferStatus current, bool hasOutcomes) =>
        current == StockTransferStatus.InTransit && !hasOutcomes
            ? StockTransferStatus.Returning
            : throw Invalid("Only a completely unreceived transfer can return.");

    public StockTransferStatus CompleteReturn(StockTransferStatus current) =>
        current == StockTransferStatus.Returning
            ? StockTransferStatus.Returned
            : throw Invalid("Only a returning transfer can be received back.");

    public StockTransferStatus Cancel(StockTransferStatus current) =>
        current == StockTransferStatus.Approved
            ? StockTransferStatus.Cancelled
            : throw Invalid("Only approved transfers can be cancelled.");

    public static void EnsureTransition(StockTransferStatus from, StockTransferStatus to)
    {
        var valid = (from, to) switch
        {
            (StockTransferStatus.Draft, StockTransferStatus.PendingApproval) => true,
            (StockTransferStatus.PendingApproval, StockTransferStatus.Approved) => true,
            (StockTransferStatus.PendingApproval, StockTransferStatus.Draft) => true,
            (StockTransferStatus.Approved, StockTransferStatus.AwaitingCarrier) => true,
            (StockTransferStatus.Approved, StockTransferStatus.Cancelled) => true,
            (StockTransferStatus.AwaitingCarrier, StockTransferStatus.Approved) => true,
            (StockTransferStatus.AwaitingCarrier, StockTransferStatus.InTransit) => true,
            (StockTransferStatus.InTransit, StockTransferStatus.PartiallyReceived) => true,
            (StockTransferStatus.InTransit, StockTransferStatus.Completed) => true,
            (StockTransferStatus.InTransit, StockTransferStatus.Returning) => true,
            (StockTransferStatus.PartiallyReceived, StockTransferStatus.PartiallyReceived) => true,
            (StockTransferStatus.PartiallyReceived, StockTransferStatus.Completed) => true,
            (StockTransferStatus.Returning, StockTransferStatus.Returned) => true,
            _ => false
        };

        if (!valid)
        {
            throw new InventoryDomainException($"Invalid transfer transition from {from} to {to}.");
        }
    }

    private static InventoryDomainException Invalid(string message) => new(message);
}