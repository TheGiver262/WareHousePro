using QuanLyHangHoa.Services;
using Xunit;
namespace QuanLyHangHoa.Tests.Services;
public class SinglePagePrintGuardTests
{
    [Theory]
    [InlineData(746, 900, 750, 1100, true)]
    [InlineData(746, 2853, 750, 1100, false)]
    [InlineData(746, 900, 710, 1100, false)]
    [InlineData(746, 900, 746, 900, true)]
    [InlineData(0, 900, 746, 900, false)]
    [InlineData(746, double.NaN, 746, 900, false)]
    public void Never_spool_truncated_or_unmeasured_documents(double w, double h, double pw, double ph, bool expected)
        => Assert.Equal(expected, SinglePagePrintGuard.Fits(w, h, pw, ph));
}
