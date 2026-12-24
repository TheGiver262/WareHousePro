using System;

namespace QuanLyHangHoa.Models;

public sealed class AppUserWarehouse
{
    public int AppUserId { get; set; }
    public int WarehouseId { get; set; }
    public bool IsActive { get; set; } = true;
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public AppUser AppUser { get; set; } = null!;
    public Warehouse Warehouse { get; set; } = null!;
    public AppUser CreatedByUser { get; set; } = null!;
    public AppUser? UpdatedByUser { get; set; }
}