using QuanLyHangHoa.Inventory;

namespace QuanLyHangHoa.Services;

internal static class MasterDataFields
{
    public static bool IsValid(string? code, string? name, int nameLimit)
        => code?.Trim().Length is > 0 and <= 50
           && name?.Trim().Length is int length && length > 0 && length <= nameLimit;

    public static (string Code, string Name) Require(string? code, string? name, int nameLimit)
    {
        if (!IsValid(code, name, nameLimit))
            throw new InventoryDomainException($"Mã phải có 1–50 ký tự và tên phải có 1–{nameLimit} ký tự.");
        return (code!.Trim(), name!.Trim());
    }
}
