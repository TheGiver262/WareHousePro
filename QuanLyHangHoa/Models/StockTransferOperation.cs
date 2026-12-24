using System;

namespace QuanLyHangHoa.Models;

public partial class StockTransferOperation
{
    public Guid OperationId { get; set; }

    public string ActionCode { get; set; } = null!;

    public int EntityId { get; set; }

    public string? PayloadFingerprint { get; set; }

    public string? ResultJson { get; set; }

    public byte[]? RowVersion { get; set; }

    public int PerformedBy { get; set; }

    public DateTime PerformedAt { get; set; }

    public virtual AppUser? Performer { get; set; }
}
