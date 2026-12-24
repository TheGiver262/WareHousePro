using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace WarePro.SetupHelper;

internal static class BootstrapSecret
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    // No normalization, trimming or ANSI conversion: hash the actual password.
    public static string ReadProtected(string path)
    {
        using var stream = OpenProtected(path, FileAccess.Read);
        if (stream.Length is < 12 or > 75) throw Invalid(); // optional 3-byte UTF-8 BOM
        Span<byte> bytes = stackalloc byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        try
        {
            var valueBytes = bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[3..] : bytes;
            if (valueBytes.Length > 72) throw Invalid();
            var value = Utf8.GetString(valueBytes);
            if (value.Length < 12 || string.IsNullOrWhiteSpace(value) || value[0] == '\uFEFF' || value.Any(char.IsControl)) throw Invalid();
            return value;
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    public static void WriteProtectedStage(string path, string value)
    {
        using var stream = OpenProtected(path, FileAccess.ReadWrite);
        if (stream.Length != 0) throw Invalid();
        Span<byte> bytes = stackalloc byte[72];
        try { var length = Utf8.GetBytes(value.AsSpan(), bytes); stream.Write(bytes[..length]); }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    private static FileStream OpenProtected(string path, FileAccess access)
    {
        if (!Path.IsPathFullyQualified(path)) throw Invalid();
        var full = Path.GetFullPath(path);
        if (full.Length < 3 || !char.IsAsciiLetter(full[0]) || full[1] != ':' ||
            full.AsSpan(2).Contains(':') || full.StartsWith(@"\\", StringComparison.Ordinal)) throw Invalid();
        for (string? part = full; part is not null; part = Path.GetDirectoryName(part))
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) throw Invalid();
        var stream = new FileStream(full, FileMode.Open, access, FileShare.None);
        try
        {
            // Validate security on the opened handle, not by reopening a path for the data read.
            var security = stream.GetAccessControl();
            using var identity = WindowsIdentity.GetCurrent();
            var current = identity.User;
            bool Trusted(SecurityIdentifier? sid) => sid is not null &&
                (sid == current || sid.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
                 sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
            if (!security.AreAccessRulesProtected || !Trusted(security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier))
                throw Invalid();
            var allows = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Where(x => x.AccessControlType == AccessControlType.Allow).ToArray();
            if (allows.Length == 0 || allows.Any(x => !Trusted(x.IdentityReference as SecurityIdentifier))) throw Invalid();
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    private static Exception Invalid() => new DatabaseUpgradeException(
        SetupExitCode.ValidationFailed, "Invalid bootstrap secret, permissions or password length.");
}
