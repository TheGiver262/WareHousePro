using System;

namespace QuanLyHangHoa.Models;

public sealed class StockTransferIncidentAttachment
{
    public int Id { get; set; }
    public int StockTransferIncidentId { get; set; }
    public string FileName { get; set; } = null!;
    public string MediaType { get; set; } = null!;
    public long ByteLength { get; set; }
    public string Sha256 { get; set; } = null!;
    public byte[] Content { get; set; } = [];
    public int UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; }
    public StockTransferIncident Incident { get; set; } = null!;
    public AppUser Uploader { get; set; } = null!;
}