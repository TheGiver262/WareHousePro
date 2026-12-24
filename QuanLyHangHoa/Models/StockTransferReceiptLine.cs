using System.Collections.Generic;

namespace QuanLyHangHoa.Models;

public sealed class StockTransferReceiptLine
{
    public int Id { get; set; }
    public int StockTransferReceiptId { get; set; }
    public int StockTransferLineId { get; set; }
    public decimal BaseQuantity { get; set; }
    public StockTransferReceipt Receipt { get; set; } = null!;
    public StockTransferLine StockTransferLine { get; set; } = null!;
    public ICollection<StockTransferReceiptSerial> Serials { get; set; } = new List<StockTransferReceiptSerial>();
}