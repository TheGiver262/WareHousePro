using System;
using System.Collections.Generic;

namespace QuanLyHangHoa.Models;

public sealed class StockTransferReceipt
{
    public int Id { get; set; }
    public int StockTransferId { get; set; }
    public int WarehouseId { get; set; }
    public int ReceivedBy { get; set; }
    public DateTime ReceivedAt { get; set; }
    public string? Notes { get; set; }
    public Guid? OperationId { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public StockTransfer StockTransfer { get; set; } = null!;
    public Warehouse Warehouse { get; set; } = null!;
    public AppUser Receiver { get; set; } = null!;
    public ICollection<StockTransferReceiptLine> Lines { get; set; } = new List<StockTransferReceiptLine>();
}