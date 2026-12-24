using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using WarePro.SetupHelper;

namespace QuanLyHangHoa.Tests.Deployment;

public sealed class BootstrapInputTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("wp-bootstrap-test-").FullName;
    private string Fixture(byte[] value, bool broad = false)
    {
        var path = Path.Combine(root, Guid.NewGuid().ToString("N"));
        using var current = WindowsIdentity.GetCurrent();
        var acl = new FileSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new FileSystemAccessRule(current.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        if (broad) acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            FileSystemRights.Read, AccessControlType.Allow));
        using var stream = new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, acl);
        stream.Write(value);
        return path;
    }
    public void Dispose() => Directory.Delete(root, true);

    [Theory]
    [InlineData("test-only-123", true)]
    [InlineData("short", false)]
    [InlineData("            ", false)]
    [InlineData("test-only-123\r\n", false)]
    [InlineData("test-only-123\0", false)]
    public async Task Validates_without_mutating_or_logging_input(string password, bool valid)
    {
        var original = Encoding.UTF8.GetBytes(password);
        var source = Fixture(original);
        var stage = Fixture([]);
        var result = await SetupCommands.CreateDefault().ExecuteAsync(["validate-bootstrap", "--bootstrap-secret-file", source, "--stage-file", stage]);
        Assert.Equal(valid ? SetupExitCode.Success : SetupExitCode.ValidationFailed, result.ExitCode);
        Assert.Equal(original, await File.ReadAllBytesAsync(source));
        Assert.Equal(valid ? original : Array.Empty<byte>(), await File.ReadAllBytesAsync(stage));
        Assert.DoesNotContain(password, result.Summary + result.TechnicalDetail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(24, true)]
    [InlineData(25, false)]
    public async Task Counts_actual_utf8_bytes_not_characters(int count, bool valid)
    {
        var value = new string('界', count);
        var source = Fixture(Encoding.UTF8.Preamble.ToArray().Concat(Encoding.UTF8.GetBytes(value)).ToArray());
        var result = await SetupCommands.CreateDefault().ExecuteAsync(["validate-bootstrap", "--bootstrap-secret-file", source]);
        Assert.Equal(valid ? SetupExitCode.Success : SetupExitCode.ValidationFailed, result.ExitCode);
    }

    [Fact]
    public async Task Unicode_utf8_bom_input_stages_and_revalidates_exact_password_bytes()
    {
        var value = new string('\u4e2d', 24);
        var bytes = Encoding.UTF8.GetBytes(value);
        var source = Fixture(Encoding.UTF8.Preamble.ToArray().Concat(bytes).ToArray());
        var stage = Fixture([]);
        var command = SetupCommands.CreateDefault();
        var first = await command.ExecuteAsync(["validate-bootstrap", "--bootstrap-secret-file", source, "--stage-file", stage]);
        Assert.Equal(SetupExitCode.Success, first.ExitCode);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(stage));
        var second = await command.ExecuteAsync(["validate-bootstrap", "--bootstrap-secret-file", stage]);
        Assert.Equal(SetupExitCode.Success, second.ExitCode);
    }
    [Fact]
    public async Task Rejects_leading_bom_character_in_password_without_mutating_input()
    {
        var source = Fixture(Encoding.UTF8.Preamble.ToArray().Concat(Encoding.UTF8.GetBytes("\uFEFFtest-only-123")).ToArray());
        var stage = Fixture([]);
        var before = await File.ReadAllBytesAsync(source);
        var result = await SetupCommands.CreateDefault().ExecuteAsync(["validate-bootstrap", "--bootstrap-secret-file", source, "--stage-file", stage]);
        Assert.Equal(SetupExitCode.ValidationFailed, result.ExitCode);
        Assert.Equal(before, await File.ReadAllBytesAsync(source));
        Assert.Empty(await File.ReadAllBytesAsync(stage));
    }
    [Fact]
    public async Task Rejects_missing_broad_inherited_and_invalid_utf8_input()
    {
        var inherited = Path.Combine(root, "inherited");
        await File.WriteAllTextAsync(inherited, "test-only-123");
        foreach (var input in new[] { Path.Combine(root, "missing"), inherited,
                     Fixture(Encoding.UTF8.GetBytes("test-only-123"), true), Fixture(Enumerable.Repeat((byte)0xff, 12).ToArray()) })
        {
            var result = await SetupCommands.CreateDefault().ExecuteAsync(["validate-bootstrap", "--bootstrap-secret-file", input]);
            Assert.Equal(SetupExitCode.ValidationFailed, result.ExitCode);
        }
    }

    [Fact]
    public async Task Rejects_unprotected_or_nonempty_stage_without_overwriting()
    {
        var input = Fixture("test-only-123"u8.ToArray());
        foreach (var stage in new[] { Fixture([], true), Fixture("keep"u8.ToArray()) })
        {
            var before = await File.ReadAllBytesAsync(stage);
            var result = await SetupCommands.CreateDefault().ExecuteAsync(["validate-bootstrap", "--bootstrap-secret-file", input, "--stage-file", stage]);
            Assert.Equal(SetupExitCode.ValidationFailed, result.ExitCode);
            Assert.Equal(before, await File.ReadAllBytesAsync(stage));
        }
    }
}
