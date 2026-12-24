using System;
using System.Collections.Generic;

namespace QuanLyHangHoa.Models;

public sealed class StockTransferIncident
{
    public int Id { get; set; }
    public int StockTransferId { get; set; }
    public string Type { get; set; } = null!;
    public string Status { get; set; } = null!;
    public int ReportedTransporterUserId { get; set; }
    public int RecordedByUserId { get; set; }
    public DateTime OccurredAt { get; set; }
    public DateTime RecordedAt { get; set; }
    public string Description { get; set; } = null!;
    public int? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public int? RejectedBy { get; set; }
    public DateTime? RejectedAt { get; set; }
    public string? RejectionReason { get; set; }
    public Guid? OperationId { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public StockTransfer StockTransfer { get; set; } = null!;
    public AppUser ReportedTransporter { get; set; } = null!;
    public AppUser RecordedByUser { get; set; } = null!;
    public AppUser? Approver { get; set; }
    public AppUser? Rejecter { get; set; }
    public ICollection<StockTransferIncidentLine> Lines { get; set; } = new List<StockTransferIncidentLine>();
    public ICollection<StockTransferIncidentAttachment> Attachments { get; set; } = new List<StockTransferIncidentAttachment>();

    public bool IsPending => string.Equals(Status, "Pending", StringComparison.OrdinalIgnoreCase);
    public bool HasAttachments => Attachments != null && Attachments.Count > 0;
}