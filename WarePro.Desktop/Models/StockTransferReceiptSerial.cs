namespace QuanLyHangHoa.Models;

public sealed class StockTransferReceiptSerial
{
    public int StockTransferReceiptLineId { get; set; }
    public int StockTransferLineSerialId { get; set; }
    public StockTransferReceiptLine ReceiptLine { get; set; } = null!;
    public StockTransferLineSerial TransferLineSerial { get; set; } = null!;
}