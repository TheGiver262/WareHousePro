namespace QuanLyHangHoa.Models;

public sealed class StockTransferLineSerial
{
    public int Id { get; set; }
    public int StockTransferLineId { get; set; }
    public int ProductSerialId { get; set; }
    public StockTransferLine StockTransferLine { get; set; } = null!;
    public ProductSerial ProductSerial { get; set; } = null!;
}