using System;
using System.Collections.Generic;

namespace QuanLyHangHoa.Models;

public partial class StockTransfer
{
    public int Id { get; set; }

    public string DocumentCode { get; set; } = null!;

    public int FromWarehouseId { get; set; }

    public int ToWarehouseId { get; set; }

    public string Status { get; set; } = null!;

    public DateTime TransferDate { get; set; }

    public string? Notes { get; set; }

    public int CreatedBy { get; set; }

    public int? ApprovedBy { get; set; }

    public int? PostedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ApprovedAt { get; set; }

    public DateTime? PostedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public int? UpdatedBy { get; set; }

    public int? TransporterUserId { get; set; }
    public string? TransporterPhone { get; set; }
    public DateTime? ExpectedArrivalAt { get; set; }
    public int? SourceHandedOverBy { get; set; }
    public DateTime? SourceHandedOverAt { get; set; }
    public int? CarrierAcceptedBy { get; set; }
    public DateTime? CarrierAcceptedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int? RejectedBy { get; set; }
    public DateTime? RejectedAt { get; set; }
    public string? RejectionReason { get; set; }
    public int? CancelledBy { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancellationReason { get; set; }
    public int? ReturnRequestedBy { get; set; }
    public DateTime? ReturnRequestedAt { get; set; }
    public string? ReturnReason { get; set; }
    public int? ReturnedBy { get; set; }
    public DateTime? ReturnedAt { get; set; }

    public virtual AppUser? Approver { get; set; }

    public virtual AppUser Creator { get; set; } = null!;

    public virtual AppUser? Poster { get; set; }

    public virtual AppUser? TransporterUser { get; set; }
    public virtual AppUser? SourceHandedOverByUser { get; set; }
    public virtual AppUser? CarrierAcceptedByUser { get; set; }
    public virtual AppUser? Rejecter { get; set; }
    public virtual AppUser? Canceller { get; set; }
    public virtual AppUser? ReturnRequestedByUser { get; set; }
    public virtual AppUser? ReturnedByUser { get; set; }

    public virtual Warehouse FromWarehouse { get; set; } = null!;

    public virtual Warehouse ToWarehouse { get; set; } = null!;

    public virtual ICollection<StockTransferLine> Lines { get; set; } = new List<StockTransferLine>();
    public virtual ICollection<StockTransferReceipt> Receipts { get; set; } = new List<StockTransferReceipt>();
    public virtual ICollection<StockTransferIncident> Incidents { get; set; } = new List<StockTransferIncident>();
    public byte[] RowVersion { get; set; } = [];
}