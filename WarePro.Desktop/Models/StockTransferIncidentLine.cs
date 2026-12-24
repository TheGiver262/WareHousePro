using System.Collections.Generic;

namespace QuanLyHangHoa.Models;

public sealed class StockTransferIncidentLine
{
    public int Id { get; set; }
    public int StockTransferIncidentId { get; set; }
    public int StockTransferLineId { get; set; }
    public decimal BaseQuantity { get; set; }
    public StockTransferIncident Incident { get; set; } = null!;
    public StockTransferLine StockTransferLine { get; set; } = null!;
    public ICollection<StockTransferIncidentSerial> Serials { get; set; } = new List<StockTransferIncidentSerial>();
}