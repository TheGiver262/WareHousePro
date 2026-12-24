namespace QuanLyHangHoa.Services;
public static class SinglePagePrintGuard
{
    public static bool Fits(double width, double height, double printableWidth, double printableHeight)
        => double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0
        && double.IsFinite(printableWidth) && double.IsFinite(printableHeight)
        && width <= printableWidth && height <= printableHeight;
}
