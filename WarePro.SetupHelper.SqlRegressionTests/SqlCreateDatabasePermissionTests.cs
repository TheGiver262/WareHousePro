using WarePro.SetupHelper;
using Xunit;

public sealed class SqlCreateDatabasePermissionTests
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(null, false)]
    [InlineData("1", false)]
    [InlineData(true, false)]
    public void Only_SQL_integer_one_is_an_affirmative_permission(object? scalar, bool expected)
        => Assert.Equal(expected, SqlSetupProbe.IsPermissionGranted(scalar));

    [Fact]
    public void Indeterminate_SQL_permission_is_denied_without_a_conversion_exception()
        => Assert.False(SqlSetupProbe.IsPermissionGranted(DBNull.Value));
}
