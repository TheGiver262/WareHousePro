using QuanLyHangHoa.Localization;
using Xunit;

namespace QuanLyHangHoa.Tests.Inventory;

public sealed class InventoryLocalizationTests
{
    [Fact]
    public void Catalog_switches_labels_without_translating_the_business_identity()
    {
        var localizer = new Localizer(null);
        const string canonicalStatus = "nháp";
        localizer.Language = "en";
        Assert.Equal("STOCK COUNT", localizer.Translate("KIỂM KÊ KHO"));
        Assert.Equal("Draft", localizer.Display(canonicalStatus));
        Assert.Equal("nháp", canonicalStatus);
        localizer.Language = "vi";
        Assert.Equal("KIỂM KÊ KHO", localizer.Translate("STOCK COUNT"));
        Assert.Equal("nháp", canonicalStatus);
    }

    [Fact]
    public void Domain_error_translation_keeps_document_id_and_lot_data_unchanged()
    {
        var localizer = new Localizer(null);
        localizer.Language = "en";
        const string raw = "Tồn kho của sản phẩm #721 đã thay đổi. Hãy lập phiên mới và đếm lại trước khi điều chỉnh.";
        Assert.Equal("Stock for product #721 has changed. Create a new count and recount before making adjustments.", localizer.Message(raw));
        localizer.Language = "vi";
        Assert.Equal(raw, localizer.Message(raw));
    }
    // These are accounting/operation labels: swapping them can mislead an operator.
    [Theory]
    [InlineData("KHÁCH HÀNG", "CUSTOMER")]
    [InlineData("MÃ SP", "PRODUCT CODE")]
    [InlineData("ĐƠN GIÁ", "UNIT PRICE")]
    [InlineData("GHI CHÚ", "NOTES")]
    [InlineData("NGÀY", "DATE")]
    [InlineData("THỜI GIAN", "TIME")]
    [InlineData("NGƯỜI NHẬN", "RECEIVED BY")]
    [InlineData("Ghi chú", "Notes")]
    [InlineData("Xóa", "Delete")]
    [InlineData("KHO HÀNG", "WAREHOUSE")]
    [InlineData("Từ chối", "Reject")]
    [InlineData("Duyệt điều chuyển", "Approve transfer")]
    [InlineData("HÀNH ĐỘNG", "ACTION")]
    [InlineData("ĐƠN VỊ TÍNH", "UNITS OF MEASURE")]
    [InlineData("ĐIỀU CHỈNH KHO", "STOCK ADJUSTMENTS")]
    [InlineData("ĐẢO CHỨNG TỪ", "REVERSE DOCUMENT")]
    [InlineData("CHI TIẾT PHIẾU NHẬP", "RECEIPT DETAILS")]
    [InlineData("CHI TIẾT PHIẾU XUẤT KHO", "ISSUE DETAILS")]
    public void Critical_inventory_actions_and_headings_translate_to_the_correct_meaning(string vi, string en)
    {
        var localizer=new Localizer(null);
        var key="inventory."+System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(vi))).ToLowerInvariant()[..12];
        localizer.Language="en";
        Assert.Equal(en,localizer[key]);
        localizer.Language="vi";
        Assert.Equal(vi,localizer[key]);
    }
}
