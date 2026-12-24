namespace QuanLyHangHoa.Inventory;

/// <summary>Kho và sổ kho dùng decimal(18,2); không làm tròn âm thầm trong quá trình ghi sổ.</summary>
internal static class InventoryQuantityPrecision
{
    internal static void RequireExact(decimal quantity)
    {
        if (decimal.Round(quantity, 2) != quantity
            || quantity > 9999999999999999.99m || quantity < -9999999999999999.99m)
            throw new InventoryDomainException(
                "Số lượng hàng tồn phải biểu diễn chính xác với tối đa 2 chữ số thập phân và không vượt quá giới hạn lưu trữ. Hãy sửa số lượng hoặc đơn vị quy đổi.");
    }
    internal static void RequireExactFactor(decimal factor)
    {
        if (decimal.Round(factor, 6) != factor
            || factor > 999999999999.999999m || factor < -999999999999.999999m)
            throw new InventoryDomainException(
                "Hệ số quy đổi phải biểu diễn chính xác với tối đa 6 chữ số thập phân và không vượt quá giới hạn lưu trữ.");
    }
}
