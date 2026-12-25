using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace WarePro.SetupHelper;

public sealed record BinaryDatabaseState(string Server, string Database, int Schema, string MinimumClientVersion, string AppliedByAppVersion, string State, string Access, bool ReadOnly)
{
    internal bool Ready => State == "ONLINE" && Access == "MULTI_USER" && !ReadOnly;
    internal bool SameTarget(BinaryDatabaseState other) => StringComparer.OrdinalIgnoreCase.Equals(Server, other.Server) && StringComparer.OrdinalIgnoreCase.Equals(Database, other.Database);
    internal bool SamePrior(BinaryDatabaseState other) => SameTarget(other) && Schema == other.Schema && MinimumClientVersion == other.MinimumClientVersion && AppliedByAppVersion == other.AppliedByAppVersion && other.Ready;
}

// Invoked by the immutable, extracted candidate helper, never the target runtime.
internal sealed class BinaryCutover
{
    internal const string ManifestFile = "warepro-payload.json";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{47F3016C-70E3-4BEE-A4AF-6934F7CB7626}_is1";
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private static readonly string[] RequiredPayload = ["WarePro.exe", "WarePro.Core.dll", "WarePro.deps.json", "WarePro.runtimeconfig.json", "Setup/WarePro.SetupHelper.exe"];
    private static readonly string[] RegistryFields = ["DisplayName", "DisplayVersion", "Publisher", "InstallLocation", "UninstallString", "QuietUninstallString", "DisplayIcon", "URLUpdateInfo", "URLInfoAbout", "EstimatedSize", "NoModify", "NoRepair", "InstallDate", "Inno Setup: App Path", "Inno Setup: Icon Group", "Inno Setup: Language", "Inno Setup: Selected Components", "Inno Setup: Selected Tasks", "Inno Setup: Deselected Tasks", "Inno Setup: Setup Type", "Inno Setup: User"];
    private readonly string root, recovery, version;
    private readonly bool production;
    private readonly HashSet<string> checkedDirectories = new(Paths);
    internal BinaryCutover(string installRoot, string recoveryRoot, string appVersion, bool production = false)
    {
        root = CanonicalDirectory(installRoot); recovery = CanonicalDirectory(recoveryRoot);
        if (Under(root, recovery) || Under(recovery, root) || Paths.Equals(root, recovery)) throw Invalid("Recovery and installation paths overlap.");
        if (!Regex.IsMatch(appVersion, @"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant)) throw Invalid("Invalid binary cutover version.");
        version = appVersion; this.production = production;
    }
    internal static BinaryCutover ForInstalledApplication(string installRoot, string appVersion)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) && !identity.IsSystem) throw Invalid("Binary cutover requires elevation.");
        return new BinaryCutover(installRoot, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WarePro", "BinaryCutover"), appVersion, true);
    }

    internal record PayloadFile(string Path, long Bytes, string Sha256);
    internal record PayloadManifest(int SchemaVersion, string AppVersion, PayloadFile[] Files);
    internal record LegacyManifest(int SchemaVersion, string AppVersion, string AppSha256, PayloadFile[] Files);
    internal record PriorFile(long Bytes, string Sha256, string? AccessSddl, long LastWriteTicks, int Attributes);
    internal record Entry(string Path, PayloadFile? Incoming, PriorFile? Prior, bool Uninstaller, bool Obsolete);
    internal record RegistryValue(string Name, RegistryValueKind Kind, string? Text, int? Number);
    internal record Journal(int SchemaVersion, string InstallRoot, string AppVersion, string State, string? ConfigSha256, BinaryDatabaseState? PriorDatabase, Entry[] Entries, string[] CreatedDirectories, RegistryValue[] Registry);
    private string JournalPath => Path.Combine(recovery, "journal.json");
    private string BackupDirectory => Path.Combine(recovery, "backup");

    internal void CheckNoPendingRecovery()
    {
        RefuseReparse(recovery);
        try { _ = File.GetAttributes(recovery); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        ValidateRecovery();
        if (Directory.EnumerateFileSystemEntries(recovery).Any(x => !Paths.Equals(Path.GetFileName(x), "transaction.lock")))
            throw Invalid("Prior binary recovery unresolved. Only explicit same-release recovery may continue.");
    }

    internal string? CaptureConfigHash() => ConfigHash();
    internal void Prepare(string manifestPath, BinaryDatabaseState? priorDatabase = null, string? expectedConfigHash = null)
    {
        var registered = ReadRegistration();
        if (Version.Parse(registered.PriorVersion) >= Version.Parse(version))
            throw Invalid("Same-version repair and downgrade are not supported by binary upgrade. Use explicit recovery only for a pending matching transaction.");
        var configHash = ConfigHash();
        if (production && (priorDatabase is null || !priorDatabase.Ready || priorDatabase.Schema < 1 || !StringComparer.Ordinal.Equals(configHash, expectedConfigHash))) throw Invalid("Prior writable database identity and configuration not proven.");
        var source = Path.GetFullPath(manifestPath); RefuseReparse(source);
        if (Under(root, source) || Under(recovery, source)) throw Invalid("Incoming manifest must be outside mutable installation and recovery directories.");
        var manifest = ReadManifest(source, version);
        var incoming = manifest.Files.ToDictionary(x => x.Path, Paths);
        incoming.Add(ManifestFile, Fingerprint(source, ManifestFile)); // manifest cannot hash itself.
        var obsolete = new Dictionary<string, PayloadFile>(Paths);
        var owned = new Dictionary<string, PayloadFile>(Paths);
        var expectedExisting = new Dictionary<string, PayloadFile>(Paths);
        var oldManifestPath = Destination(ManifestFile);
        if (File.Exists(oldManifestPath))
        {
            if (production) AssertInstallAcl(new FileInfo(oldManifestPath).GetAccessControl());
            expectedExisting.Add(ManifestFile, Fingerprint(oldManifestPath, ManifestFile));
            var old = ReadManifest(oldManifestPath, registered.PriorVersion);
            foreach (var file in old.Files) owned.Add(file.Path, file);
        }
        else if (registered.PriorVersion == "1.2.0")
        {
            // Exact immutable historical 1.2 bootstrap payload only; matching a name/version is not enough.
            using var resource = typeof(BinaryCutover).Assembly.GetManifestResourceStream("WarePro.SetupHelper.Resources.Legacy120Payload.json") ?? throw Invalid("Pinned legacy inventory missing.");
            var old = JsonSerializer.Deserialize<LegacyManifest>(resource, Json) ?? throw Invalid("Pinned legacy inventory invalid.");
            if (old.SchemaVersion != 1 || old.AppVersion != "1.2.0" || !ValidHash(old.AppSha256) || old.Files is null || old.Files.Length != 732) throw Invalid("Pinned legacy inventory invalid.");
            var app = Fingerprint(Destination("WarePro.exe"), "WarePro.exe");
            if (app.Sha256 == old.AppSha256)
                foreach (var file in old.Files)
                {
                    ValidRelative(file.Path);
                    if (!ValidHash(file.Sha256) || file.Bytes < 0 || IsUninstaller(file.Path) || Paths.Equals(file.Path, ManifestFile)) throw Invalid("Unsafe pinned legacy inventory entry.");
                    owned.Add(file.Path, file);
                }
        }
        // Every existing incoming destination must be positively owned by the prior manifest.
        // A user-added path colliding with a new release file is not safe to overwrite.
        foreach (var file in incoming.Values.Where(x => !Paths.Equals(x.Path, ManifestFile)))
        {
            var target = Destination(file.Path);
            if (!File.Exists(target)) continue;
            if (!owned.TryGetValue(file.Path, out var prior) || !Matches(target, prior.Bytes, prior.Sha256))
                throw Invalid("An existing destination is not the verified prior owned payload; preserve it and stop upgrade.");
            expectedExisting.Add(file.Path, prior);
        }
        foreach (var file in owned.Values.Where(x => !incoming.ContainsKey(x.Path)))
            if (Matches(Destination(file.Path), file.Bytes, file.Sha256)) { obsolete.Add(file.Path, file); expectedExisting.Add(file.Path, file); }
        // Legacy installs without verified ownership are not silently overwritten.
        EnsureRecovery(); using var transaction = OpenLock();
        if (File.Exists(JournalPath) || Directory.Exists(BackupDirectory) || Directory.EnumerateFileSystemEntries(recovery).Any(x => !Paths.Equals(Path.GetFileName(x), "transaction.lock")))
            throw Invalid("Prior binary recovery unresolved. Preserve its protected backup; inspect database state before recovery.");
        Directory.CreateDirectory(BackupDirectory);
        var entries = new List<Entry>(); var created = new HashSet<string>(Paths);
        foreach (var f in incoming.Values.OrderBy(x => x.Path, StringComparer.Ordinal)) entries.Add(Snapshot(f.Path, f, false, false, created));
        foreach (var f in obsolete.Values.OrderBy(x => x.Path, StringComparer.Ordinal)) entries.Add(Snapshot(f.Path, null, false, true, created));
        foreach (var ext in new[] { ".exe", ".dat", ".msg" }) entries.Add(Snapshot(registered.Stem + ext, null, true, false, created));
        if (entries.Any(x => (x.Obsolete || (x.Uninstaller && x.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) && x.Prior is null)) throw Invalid("Prior owned file changed during backup.");
        foreach (var entry in entries.Where(x => !x.Uninstaller))
            if (expectedExisting.TryGetValue(entry.Path, out var expected)
                ? entry.Prior is null || entry.Prior.Bytes != expected.Bytes || entry.Prior.Sha256 != expected.Sha256
                : entry.Prior is not null)
                throw Invalid("Prior owned file changed between ownership verification and backup.");
        var j = new Journal(1, root, version, "Prepared", configHash, priorDatabase, entries.ToArray(), created.OrderByDescending(x => x.Length).ToArray(), registered.Values);
        ValidateJournal(j); SaveJournal(j);
        // If preparation fails before the durable journal, no application file has changed;
        // any partially created backup is retained, and later prepares fail closed.
    }

    internal void VerifyInstalled()
    {
        using var transaction = OpenLock(); var j = LoadJournal("Prepared", "Verified"); VerifyIncoming(j);
        // Only a previously manifest-owned and still byte-identical obsolete file can be removed.
        foreach (var e in j.Entries.Where(x => x.Obsolete))
        {
            var p = Destination(e.Path); if (!File.Exists(p)) continue;
            if (e.Prior is null || !Matches(p, e.Prior.Bytes, e.Prior.Sha256)) throw Invalid("Obsolete owned file changed; do not delete it.");
            File.Delete(p); if (File.Exists(p)) throw Invalid("Obsolete file removal failed.");
        }
        if (j.State == "Prepared") SaveJournal(j with { State = "Verified" });
    }

    // Hold the binary transaction lock across SQL target proof and file restore/commit.
    internal async Task<SetupProbeResult> BoundDatabaseOperationAsync(string command, Func<BinaryDatabaseState, Task<SetupProbeResult>> operation)
    {
        using var transaction = OpenLock();
        var j = command == "finalize-binary-cutover" ? LoadJournal("Verified", "Committed") : LoadJournal("Prepared", "Verified", "RolledBack");
        var prior = j.PriorDatabase ?? throw Invalid("Prior database identity missing from binary journal.");
        var result = await operation(prior); if (result.ExitCode != SetupExitCode.Success) return result;
        ValidateJournal(j); // configuration must still be the captured one after SQL operation.
        if (command == "rollback-binary-cutover") RollbackCore(j);
        else if (command == "finalize-binary-cutover") FinalizeCore(j);
        return result;
    }
    private string? ConfigHash() => production ? Fingerprint(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WarePro", "Config", "warepro.settings.json"), "config").Sha256 : null;

    // Caller must have confirmed DB rollback (or that DB preparation never began).
    internal void Rollback()
    {
        if (production) throw Invalid("Production rollback requires bound database proof.");
        using var transaction = OpenLock(); RollbackCore(LoadJournal("Prepared", "Verified", "RolledBack"));
    }
    private void RollbackCore(Journal j)
    {
        if (j.State == "RolledBack") { VerifyRestored(j); Cleanup(j); return; }
        foreach (var e in j.Entries.Where(x => x.Prior is not null))
            if (!Matches(BackupPath(e.Path), e.Prior!.Bytes, e.Prior.Sha256)) throw Invalid("Protected backup missing/corrupt; no restore attempted.");
        // Preflight every target before any writes. Unknown changed content is never overwritten.
        foreach (var e in j.Entries)
        {
            var p = Destination(e.Path); if (Directory.Exists(p)) throw Invalid("Owned file path is occupied by a directory; preserve it."); if (!File.Exists(p)) continue;
            if (e.Prior is not null && Matches(p, e.Prior.Bytes, e.Prior.Sha256)) continue;
            if (e.Uninstaller) continue; // registered Inno-generated companions are owned.
            if (e.Incoming is null || !Matches(p, e.Incoming.Bytes, e.Incoming.Sha256)) throw Invalid("Destination changed outside attempted payload; preserve it and recovery backup.");
        }
        foreach (var e in j.Entries)
        {
            var p = Destination(e.Path);
            if (e.Prior is not null)
            {
                if (!Matches(p, e.Prior.Bytes, e.Prior.Sha256)) RestoreFile(e, p);
                RestoreMetadata(p, e.Prior);
            }
            else if (File.Exists(p))
            {
                if (!e.Uninstaller && (e.Incoming is null || !Matches(p, e.Incoming.Bytes, e.Incoming.Sha256))) throw Invalid("New file no longer equals attempted payload.");
                File.Delete(p);
            }
        }
        RestoreRegistration(j.Registry);
        foreach (var d in j.CreatedDirectories)
        {
            var p = Destination(d); if (Directory.Exists(p) && !Directory.EnumerateFileSystemEntries(p).Any()) Directory.Delete(p);
        }
        VerifyRestored(j);
        SaveJournal(j with { State = "RolledBack" }); Cleanup(j);
    }

    private void VerifyRestored(Journal j)
    {
        foreach (var e in j.Entries)
        {
            var p = Destination(e.Path); if (Directory.Exists(p) || (e.Prior is null ? File.Exists(p) : !Matches(p, e.Prior.Bytes, e.Prior.Sha256))) throw Invalid("Restored binary tree did not verify; recovery retained.");
        }
    }

    // DB committed. Never restore old binaries if this cleanup fails.
    internal void FinalizeCommitted()
    {
        if (production) throw Invalid("Production commit requires bound database proof.");
        using var transaction = OpenLock(); FinalizeCore(LoadJournal("Verified", "Committed"));
    }
    private void FinalizeCore(Journal j)
    {
        VerifyIncoming(j);
        if (j.State == "Verified") SaveJournal(j with { State = "Committed" }); Cleanup(j);
    }

    private Entry Snapshot(string relative, PayloadFile? incoming, bool uninstaller, bool obsolete, HashSet<string> dirs)
    {
        var p = Destination(relative);
        for (var d = Path.GetDirectoryName(p)!; !Paths.Equals(d, root); d = Path.GetDirectoryName(d)!)
        {
            if (File.Exists(d)) throw Invalid("Destination directory collides with existing file.");
            if (!Directory.Exists(d)) dirs.Add(Path.GetRelativePath(root, d).Replace('\\', '/'));
        }
        if (Directory.Exists(p)) throw Invalid("File destination collides with existing directory.");
        if (!File.Exists(p)) return new(relative, incoming, null, uninstaller, obsolete);
        var info = new FileInfo(p); if (info.Length > 2L * 1024 * 1024 * 1024) throw Invalid("Prior installation file unexpectedly large.");
        var backup = BackupPath(relative); Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        using var input = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read);
        RefuseHardlinks(input);
        string? acl = null;
        if (production)
        {
            var security = input.GetAccessControl(); AssertInstallAcl(security);
            acl = security.GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        }
        using (var output = new FileStream(backup, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { input.CopyTo(output); output.Flush(true); }
        input.Position = 0; var hash = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        if (!Matches(backup, info.Length, hash)) throw Invalid("Backup verification failed.");
        return new(relative, incoming, new PriorFile(info.Length, hash, acl, info.LastWriteTimeUtc.Ticks, (int)info.Attributes), uninstaller, obsolete);
    }

    private void RestoreFile(Entry e, string target)
    {
        var prior = e.Prior!; Directory.CreateDirectory(Path.GetDirectoryName(target)!); RefuseReparse(Path.GetDirectoryName(target)!);
        var stage = Path.Combine(Path.GetDirectoryName(target)!, ".warepro-restore-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var input = new FileStream(BackupPath(e.Path), FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { input.CopyTo(output); output.Flush(true); }
            if (!Matches(stage, prior.Bytes, prior.Sha256)) throw Invalid("Staged restoration hash mismatch.");
            if (File.Exists(target)) File.Replace(stage, target, null, false); else File.Move(stage, target);
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }

    private void RestoreMetadata(string p, PriorFile prior)
    {
        var file = new FileInfo(p);
        if (production && prior.AccessSddl is not null)
        {
            var security = file.GetAccessControl(AccessControlSections.Access);
            if (security.GetSecurityDescriptorSddlForm(AccessControlSections.Access) != prior.AccessSddl)
            { security.SetSecurityDescriptorSddlForm(prior.AccessSddl, AccessControlSections.Access); file.SetAccessControl(security); }
        }
        if (file.LastWriteTimeUtc.Ticks != prior.LastWriteTicks) file.LastWriteTimeUtc = new DateTime(prior.LastWriteTicks, DateTimeKind.Utc);
        if ((int)file.Attributes != prior.Attributes) file.Attributes = (FileAttributes)prior.Attributes;
    }

    private void VerifyIncoming(Journal j)
    {
        foreach (var e in j.Entries.Where(x => x.Incoming is not null))
            if (!Matches(Destination(e.Path), e.Incoming!.Bytes, e.Incoming.Sha256)) throw Invalid("Installed files do not match exact incoming payload.");
    }

    private Journal LoadJournal(params string[] allowed)
    {
        var j = ReadJson<Journal>(JournalPath, 16 * 1024 * 1024); ValidateJournal(j);
        if (allowed.Length == 0) allowed = ["Prepared"];
        if (!allowed.Contains(j.State, StringComparer.Ordinal)) throw Invalid("Binary cutover state does not permit the requested operation.");
        return j;
    }
    private void ValidateJournal(Journal j)
    {
        if (j.SchemaVersion != 1 || !Paths.Equals(j.InstallRoot, root) || j.AppVersion != version || j.Entries is null || j.Entries.Length == 0 || j.Entries.Length > 20_000 || j.CreatedDirectories is null || j.Registry is null || j.State is not ("Prepared" or "Verified" or "Committed" or "RolledBack") || !StringComparer.Ordinal.Equals(j.ConfigSha256, ConfigHash()) || (production && (j.PriorDatabase is null || !j.PriorDatabase.Ready))) throw Invalid("Invalid binary recovery journal or changed machine configuration.");
        var names = new HashSet<string>(Paths);
        foreach (var e in j.Entries)
        {
            ValidRelative(e.Path);
            if (!names.Add(e.Path) || e.Uninstaller != IsUninstaller(e.Path) || (e.Obsolete && (e.Incoming is not null || e.Prior is null)) || (!e.Uninstaller && !e.Obsolete && e.Incoming is null)) throw Invalid("Invalid binary recovery entry.");
            if (e.Incoming is not null && (!Paths.Equals(e.Path, e.Incoming.Path) || !ValidHash(e.Incoming.Sha256) || e.Incoming.Bytes < 0)) throw Invalid("Invalid incoming binary identity.");
            if (e.Prior is not null && (!ValidHash(e.Prior.Sha256) || e.Prior.Bytes < 0 || (e.Prior.Attributes & (int)(FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)) throw Invalid("Invalid prior file identity.");
        }
        foreach (var d in j.CreatedDirectories) ValidRelative(d);
        if (j.Registry.Any(x => !RegistryFields.Contains(x.Name, Paths)) || j.Registry.Select(x => x.Name).Distinct(Paths).Count() != j.Registry.Length) throw Invalid("Unexpected uninstall registry snapshot.");
    }
    private void SaveJournal(Journal j)
    {
        var stage = Path.Combine(recovery, "journal-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { JsonSerializer.Serialize(file, j, Json); file.Flush(true); }
            if (File.Exists(JournalPath)) File.Replace(stage, JournalPath, null); else File.Move(stage, JournalPath);
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }
    private void Cleanup(Journal j)
    {
        // Only remove files recorded in the protected, completed transaction; no recursive deletion.
        var files = j.Entries.Where(x => x.Prior is not null).Select(x => BackupPath(x.Path)).ToArray();
        foreach (var file in files) if (File.Exists(file)) File.Delete(file);
        var dirs = files.Select(Path.GetDirectoryName).Where(x => x is not null).Select(x => x!).ToHashSet(Paths);
        foreach (var d in dirs.ToArray())
            for (var parent = Path.GetDirectoryName(d); parent is not null && Under(BackupDirectory, parent); parent = Path.GetDirectoryName(parent)) dirs.Add(parent);
        foreach (var d in dirs.OrderByDescending(x => x.Length))
            if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
        if (Directory.Exists(BackupDirectory))
        {
            if (Directory.EnumerateFileSystemEntries(BackupDirectory).Any()) throw Invalid("Unexpected protected recovery file; completed journal retained.");
            Directory.Delete(BackupDirectory);
        }
        File.Delete(JournalPath);
    }

    private (string PriorVersion, string Stem, RegistryValue[] Values) ReadRegistration()
    {
        RefuseReparse(root);
        if (!production) return ("1.2.0", "unins000", []);
        CheckTargetParents(Path.Combine(root, "WarePro.exe"));
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(UninstallKey) ?? throw Invalid("Registered WarePro installation not found.");
        if (key.GetValue("InstallLocation") is not string registered || !Paths.Equals(CanonicalDirectory(registered), root) || key.GetValue("DisplayName") is not string display || !display.StartsWith("WarePro", StringComparison.Ordinal)) throw Invalid("Registered WarePro identity/location does not match.");
        var uninstall = (key.GetValue("UninstallString") as string ?? "").Trim();
        var endQuote = uninstall.StartsWith('"') ? uninstall.IndexOf('"', 1) : -1;
        var uninstallPath = endQuote > 1 ? uninstall[1..endQuote] : uninstall;
        if (!Path.IsPathFullyQualified(uninstallPath) || !Paths.Equals(Path.GetDirectoryName(Path.GetFullPath(uninstallPath)), root) || !IsUninstaller(Path.GetFileName(uninstallPath)) || !uninstallPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw Invalid("Uninstaller path is not the registered WarePro uninstaller.");
        var stem = Path.GetFileNameWithoutExtension(uninstallPath);
        if (!File.Exists(Destination(stem + ".exe")) || !File.Exists(Destination(stem + ".dat"))) throw Invalid("Registered WarePro uninstaller files missing.");
        var pe = FileVersionInfo.GetVersionInfo(Destination("WarePro.exe"));
        if (pe.ProductName != "WarePro" || pe.CompanyName != "WarePro" || !Version.TryParse(pe.FileVersion, out var installed) || installed.Major < 1 || RequiredPayload.Any(x => !File.Exists(Destination(x)))) throw Invalid("Installed WarePro identity/runtime missing.");
        var priorVersion = installed.ToString(3);
        if (key.GetValue("DisplayVersion") is not string dv || dv != priorVersion) throw Invalid("Registered WarePro version disagrees with installed app.");
        var values = new List<RegistryValue>();
        foreach (var name in RegistryFields)
        {
            var val = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames); if (val is null) continue;
            var kind = key.GetValueKind(name);
            if (val is string text && kind is RegistryValueKind.String or RegistryValueKind.ExpandString) values.Add(new(name, kind, text, null));
            else if (val is int number && kind == RegistryValueKind.DWord) values.Add(new(name, kind, null, number));
            else throw Invalid("Unexpected WarePro uninstall registry value kind.");
        }
        return (priorVersion, stem, values.ToArray());
    }

    // The installed ownership record must not be writable by an ordinary user, including custom install roots.
    private static void AssertInstallAcl(FileSystemSecurity security, bool ancestor = false)
    {
        using var identity = WindowsIdentity.GetCurrent();
        bool Trusted(IdentityReference? x) => x is SecurityIdentifier sid &&
            (sid == identity.User || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
             sid.Value == "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"); // TrustedInstaller
        // Ordinary create-directory rights on a volume/ProgramData ancestor are not rights to replace
        // an existing child. Within the owned application tree, deny both creation and mutation.
        var mutation = FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        if (!ancestor) mutation |= FileSystemRights.WriteData | FileSystemRights.AppendData;
        if (!Trusted(security.GetOwner(typeof(SecurityIdentifier))) || security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(x => x.AccessControlType == AccessControlType.Allow && (x.PropagationFlags & PropagationFlags.InheritOnly) == 0 && !Trusted(x.IdentityReference) && (x.FileSystemRights & mutation) != 0))
            throw Invalid("Installed application ownership or file permissions allow untrusted changes; upgrade blocked.");
    }

    private void CheckTargetParents(string path)
    {
        if (!production) return;
        for (var d = Path.GetDirectoryName(path); d is not null; d = Path.GetDirectoryName(d))
        {
            if (!Directory.Exists(d) || !checkedDirectories.Add(d)) continue;
            RefuseReparse(d);
            bool within = Paths.Equals(d, root) || Under(root, d);
            AssertInstallAcl(new DirectoryInfo(d).GetAccessControl(), ancestor: !within);
        }
    }

    private void CheckRecoveryParents()
    {
        if (!production) return;
        for (var d = Path.GetDirectoryName(recovery); d is not null; d = Path.GetDirectoryName(d))
        {
            if (!Directory.Exists(d) || !checkedDirectories.Add(d)) continue;
            RefuseReparse(d); AssertInstallAcl(new DirectoryInfo(d).GetAccessControl(), ancestor: true);
        }
    }
    private void RestoreRegistration(RegistryValue[] prior)
    {
        if (!production) return;
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.CreateSubKey(UninstallKey, writable: true) ?? throw Invalid("Failed to restore WarePro uninstall registration.");
        if (key.GetValue("InstallLocation") is string existing && !string.IsNullOrWhiteSpace(existing) && !Paths.Equals(CanonicalDirectory(existing), root)) throw Invalid("Uninstall registration points elsewhere; do not modify.");
        var values = prior.ToDictionary(x => x.Name, Paths);
        foreach (var name in RegistryFields)
        {
            if (values.TryGetValue(name, out var v))
            {
                object value = v.Kind switch { RegistryValueKind.String or RegistryValueKind.ExpandString when v.Text is not null => v.Text, RegistryValueKind.DWord when v.Number.HasValue => v.Number.Value, _ => throw Invalid("Invalid saved registry value.") };
                key.SetValue(name, value, v.Kind);
            }
            else key.DeleteValue(name, false);
        }
    }

    private void EnsureRecovery()
    {
        RefuseReparse(recovery); CheckRecoveryParents();
        if (!Directory.Exists(recovery))
        {
            var parent = Path.GetDirectoryName(recovery)!; Directory.CreateDirectory(parent); RefuseReparse(parent);
            if (production)
            {
                var security = new DirectorySecurity(); security.SetAccessRuleProtection(true, false);
                var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null); security.SetOwner(admins);
                foreach (var sid in new[] { admins, system }) security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                new DirectoryInfo(recovery).Create(security);
            }
            else Directory.CreateDirectory(recovery);
        }
        ValidateRecovery();
    }
    private void ValidateRecovery()
    {
        RefuseReparse(recovery); CheckRecoveryParents(); if (!Directory.Exists(recovery)) throw Invalid("Protected recovery directory missing.");
        if (!production) return;
        var security = new DirectoryInfo(recovery).GetAccessControl();
        static bool Trusted(IdentityReference? x) => x is SecurityIdentifier sid && (sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid));
        var allows = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Where(x => x.AccessControlType == AccessControlType.Allow).ToArray();
        if (!security.AreAccessRulesProtected || !Trusted(security.GetOwner(typeof(SecurityIdentifier))) || allows.Length == 0 || allows.Any(x => !Trusted(x.IdentityReference))) throw Invalid("Binary recovery directory has unsafe permissions.");
    }
    private FileStream OpenLock()
    {
        ValidateRecovery(); var p = Path.Combine(recovery, "transaction.lock"); RefuseReparse(p);
        return new FileStream(p, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static PayloadManifest ReadManifest(string file, string expectedVersion)
    {
        var m = ReadJson<PayloadManifest>(file, 8 * 1024 * 1024);
        if (m.SchemaVersion != 1 || m.AppVersion != expectedVersion || m.Files is null || m.Files.Length == 0 || m.Files.Length > 10_000) throw Invalid("Invalid installer payload manifest.");
        var names = new HashSet<string>(Paths);
        foreach (var e in m.Files)
        {
            ValidRelative(e.Path);
            if (!names.Add(e.Path) || IsUninstaller(e.Path) || Paths.Equals(e.Path, ManifestFile) || !ValidHash(e.Sha256) || e.Bytes < 0 || e.Bytes > 2L * 1024 * 1024 * 1024) throw Invalid("Invalid or duplicate payload file.");
        }
        if (RequiredPayload.Any(x => !names.Contains(x))) throw Invalid("Required application files absent from manifest.");
        foreach (var path in names) for (int i = path.IndexOf('/'); i >= 0; i = path.IndexOf('/', i + 1)) if (names.Contains(path[..i])) throw Invalid("Payload file/directory collision.");
        return m;
    }
    private static T ReadJson<T>(string file, int maximum)
    {
        RefuseReparse(file); var info = new FileInfo(file);
        if (!info.Exists || info.Length <= 0 || info.Length > maximum) throw Invalid("Recovery document missing or oversized.");
        var data = File.ReadAllBytes(file); using var doc = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 16 });
        static void Check(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var p in e.EnumerateObject()) { if (!names.Add(p.Name)) throw Invalid("Duplicate recovery property."); Check(p.Value); }
            }
            else if (e.ValueKind == JsonValueKind.Array) foreach (var item in e.EnumerateArray()) Check(item);
        }
        Check(doc.RootElement); return JsonSerializer.Deserialize<T>(data, Json) ?? throw Invalid("Invalid recovery document.");
    }
    private static PayloadFile Fingerprint(string file, string relative)
    {
        RefuseReparse(file);
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        RefuseHardlinks(stream);
        return new(relative, stream.Length, Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant());
    }
    private static bool Matches(string file, long bytes, string hash)
    {
        RefuseReparse(file); if (!File.Exists(file)) return false;
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        RefuseHardlinks(stream);
        return stream.Length == bytes && StringComparer.Ordinal.Equals(Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(), hash);
    }
    private static bool ValidHash(string? x) => x is not null && Regex.IsMatch(x, @"^[a-f0-9]{64}$", RegexOptions.CultureInvariant);
    private static bool IsUninstaller(string x) => Regex.IsMatch(x, @"^unins\d{3}\.(exe|dat|msg)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static void ValidRelative(string? x)
    {
        if (string.IsNullOrWhiteSpace(x) || x.Length > 1024 || x.Contains('\\') || x.Contains(':') || x.StartsWith('/')) throw Invalid("Unsafe payload relative path.");
        foreach (var part in x.Split('/'))
            if (part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) throw Invalid("Unsafe payload path segment.");
    }
    private string Destination(string relative)
    {
        var path = ResolveUnder(root, relative); CheckTargetParents(path); return path;
    }
    private string BackupPath(string relative) => ResolveUnder(BackupDirectory, relative);
    private static string ResolveUnder(string parent, string relative)
    {
        ValidRelative(relative); var full = Path.GetFullPath(Path.Combine(parent, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!Under(parent, full)) throw Invalid("Payload path escaped its root."); RefuseReparse(full); return full;
    }
    private static bool Under(string parent, string child) => child.StartsWith(Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static string CanonicalDirectory(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) throw Invalid("Expected local absolute directory.");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (full.Length <= 3 || !char.IsAsciiLetter(full[0]) || full[1] != ':' || full.AsSpan(2).Contains(':')) throw Invalid("Unsafe local directory."); RefuseReparse(full); return full;
    }
    private static void RefuseReparse(string path)
    {
        for (string? p = path; p is not null; p = Path.GetDirectoryName(p))
        {
            try { if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw Invalid("Reparse points forbidden in binary cutover paths."); }
            catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);
    private static void RefuseHardlinks(FileStream file)
    {
        if (!GetFileInformationByHandle(file.SafeFileHandle, out var information) || information.NumberOfLinks != 1)
            throw Invalid("File identity has multiple hard links or cannot be verified; refuse elevated overwrite.");
    }
    private static IOException Invalid(string message) => new(message);
}
