namespace QuanLyHangHoa.Models;

public sealed class StockTransferIncidentSerial
{
    public int StockTransferIncidentLineId { get; set; }
    public int StockTransferLineSerialId { get; set; }
    public StockTransferIncidentLine IncidentLine { get; set; } = null!;
    public StockTransferLineSerial TransferLineSerial { get; set; } = null!;
}