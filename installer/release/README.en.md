# WarePro – manual Windows release preparation

[Tiếng Việt](README.vi.md)

The local pipeline does not use GitHub Actions; the repository workflow is only a manually triggered fallback. **This script never creates a Git tag, pushes commits, creates a GitHub release, uploads packages, or installs software on the development workstation.** Do not provide real credentials or a production database connection to the tests.

## Running the pipeline

Prerequisites: PowerShell 7, Git, the .NET SDK 10.0.405 pinned by `global.json` (`net10.0-windows`, runtime 10.0.16), and Docker Desktop configured for Linux containers. Start from a clean checkout:

~~~powershell
pwsh -NoProfile -File installer/release/Test-WareProReleaseStages.ps1
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode Qa -Through G1
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode Qa -Through G3 -PullSqlImage
~~~

If a compatible SQL Server image is already present, omit `-PullSqlImage`. Without the image, G2 stops rather than downloading it automatically. The explicit flag permits downloading the Microsoft SQL Server 2022 image, which may be large. Docker assigns a random localhost SQL port, and the script generates a random test password. The tests may only use the databases inside that container. Cleanup removes only the container with the matching run ID and label; it does not run Docker prune or delete unrelated resources. If the process is interrupted, verify the `warepro.manual.qa` label before removing the specific container manually.

Offline QA is exploratory only and is **not sufficient for release** because dependency audit is disabled. Substitute the path of your local package cache:

~~~powershell
$env:NUGET_PACKAGES='C:\path\to\nuget-cache'
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode Qa -Through G1 -OfflineQa -NuGetSource 'C:\path\to\nuget-cache'
~~~

Use `-AllowDirtyQa` only in a disposable development checkout while preparing a patch. The receipt identifies the checkout as dirty, so it is not evidence for a clean commit. Do not enable legacy mutating `RealDatabase` tests: those use the regular database configuration and are excluded from the pipeline.

## Required gates

| Gate | Verification | If evidence is missing |
| --- | --- | --- |
| G0 | Commit, clean checkout, client/helper versions, schema policy, tracked filenames that may contain secrets, dependency lockfiles and audit mode | ReleasePrep refuses missing lockfiles, publisher pin or approved timestamp service |
| G1 | Restore, Release build, desktop unit suite and minimum TRX counts; skipped tests are not accepted | Stop on failure |
| G2 | Ephemeral SQL Server 2022: schema/upgrade, SetupHelper, desktop real-SQL tests; minimum suites of 25/9/9 respectively, all pass with no skips | Stop on failure; missing image/tools are blocked |
| G3 | SQL business cycle: purchasing → transfer → sales → payment → warranty/repair/replacement and positive/negative stock counts, including negative cases; real WPF smoke runner confirms commit, version and language switching | Blocked without the runner or valid evidence. SQL tests are not a substitute for GUI verification |
| G4 | Build self-contained app/helper, verify version/size/hash and embedded pinned P-256 SPKI, compile with verified Inno Setup 6.5+ engine | Optional Authenticode; do not claim unsigned EXE is signed |
| G5 | Actual reviewed isolated Windows VM lifecycle for exact artifact; verify hash, size/version and Authenticode status | No reviewed runner/guest evidence = Blocked |

The G3 runner contract is `installer/release/Invoke-WareProWpfSmoke.ps1 -OutputDirectory <run> -Commit <sha> -Version <version>`. The source-controlled and reviewed runner runs on a Windows host, uses only the QA SQL master connection supplied in the environment, and isolates the application's profile/settings and synthetic data. It must produce `wpf-smoke.json` with `status=Passed`, commit, version, `actualWpf=true` and `languageSwitchVerified=true`. If that runner is absent, G3 stops. Do not supply an externally fabricated evidence file instead.

G5 requires a tracked, reviewed disposable Windows VM runner, explicit approved name/path/GUID and secure in-process PSCredential. Inside the actual guest test Full, AppOnly, upgrade, forced application rollback (not just snapshot restore), uninstall, DB integrity, artifact size/hash/version, actual Authenticode status and credential leakage. Restore the clean checkpoint at the end. Never reuse an external proof; without an actual runner and guest G5 remains Blocked.

## Preparing a manifest-authenticated release, without publishing

~~~powershell
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode ReleasePrep -Through G5 -IsccPath '<ISCC.exe>' -ReleaseNotesFile '<approved notes>' -VmName 'WarePro-QA-Test' -VmPath '<approved VM path>' -VmId '<approved GUID>' -VmCredential $credential -ConfirmDisposableVm -AllowQaMicrosoftSqlDownload -SqlMediaPath '<verified SQL Express offline media>' -PreviousInstaller '<previous exe>' -PreviousManifestPath '<previous manifest>' -PreviousManifestSignaturePath '<previous sig>'
~~~

ReleasePrep requires a clean tested commit, pinned SDK/runtime, reviewed lockfiles and online NuGet audit. Update trust is the approved nonexportable user-scoped CNG P-256 key WarePro.ReleaseSigning.2026.P256 (Microsoft Software Key Storage Provider). Decoded DER SPKI SHA256: 4ac308185dd4055f5b612432fd261df29b5cfeb13c6201e52f800007f1f7b105; the public key is embedded in WarePro. The private key is tied to this Windows user/profile: do not reset/delete it or export it. If lost, currently pinned applications cannot trust a new key; users must manually reinstall via an authenticated channel. Plan any rotation using the existing key and a separately reviewed transition build before loss. Never silently replace the pinned key remotely. Optional Authenticode requires explicit approved thumbprint, SignTool and HTTPS RFC3161 timestamp. Without it, EXE is NotSigned and Windows/SmartScreen may warn; never bypass warnings or claim platform trust.

G4 prepares `manifest-draft.json` with SHA-256, size, version and release notes. It is intentionally not valid as a live updater manifest: its draft status remains and `publishedAtUtc` is unset.

Only after G0–G5 and explicit approval does publication sign the exact UTF-8 manifest bytes with local CNG ECDSA P-256 SHA256, RFC3279 DER canonical Base64 detached signature. Three matching assets are mandatory: WarePro-Setup.exe, warepro-update.json, warepro-update.json.sig. QA/preflight never signs a public update manifest.

## User update behavior

The user's optional background update feature checks the approved feed and can download and verify the installer when online. It is off by default. Downloading an installer is not installation: an authorized administrator must explicitly confirm launching it, close all relevant sessions as instructed, and choose a maintenance window. The user-facing updater never silently closes the application or upgrades its database.

## Evidence and retention

Each invocation uses a separate `artifacts/manual-release/<timestamp>-<id>/receipt.json` with stage results (Passed, Failed, Blocked, NotRun), timestamps, logs/TRX and their SHA-256 values, version, commit, tool checksums, package digest and SQL cleanup status. Partial runs have `complete=false`; the script always records `published=false`. Do not infer a pass for a stage that did not run. Keep QA logs out of the public repository, and never share credentials, real business data or database backups. Random container passwords are redacted from local logs before hashing. Review failures locally; provide only the evidence needed for diagnosis.

## Security gates, initial release and explicit publication

The release restore uses a controlled official NuGet package/audit source, locked runtime graph (RuntimeIdentifiers=win-x64), fresh reevaluation and full transitive vulnerability auditing. NU1900/NU1905 (audit data unavailable) and NU1903/NU1904 (high/critical advisories) fail the gate. Offline QA deliberately disables audit and cannot qualify for publication. Six lockfiles were generated and verified in locked mode against the approved offline cache; this is **not** an online audit.

G1 excludes only the separately-run SQL integration, legacy mutating real database tests and dedicated ReleaseWpfSmokeTests. It still rejects unexpected skips. G3 runs the actual WPF localization STA suite and full WPF menu route smoke against a guarded synthetic database. The full runner must emit a fresh wpf-smoke.json for all 24 menu routes, commit/version and live language-switch checks.

G4 validates both payloads, exact runtime, embedded public SPKI DER pin and resource bytes, artifact version/hash/size. QA packages remain dev-only. ReleasePrep manifest-only package remains NotSigned; when optional official Authenticode is explicitly supplied, its certificate and timestamp must verify. Preflight manifest signature status is PendingPublication.

G5 requires a tracked, reviewed disposable Windows VM runner, explicit approved name/path/GUID and secure in-process PSCredential. Inside the actual guest test Full, AppOnly, upgrade, forced application rollback (not just snapshot restore), uninstall, DB integrity, artifact size/hash/version, actual Authenticode status and credential leakage. Restore the clean checkpoint at the end. Never reuse an external proof; without an actual runner and guest G5 remains Blocked.

For the first public manifest-authenticated release only, the older baseline may be an unsigned QA-only installer from an approved clean ancestor commit. Build-WareProBootstrapBaseline.ps1 records source commit/version, SDK/compiler, lock hashes and exact installer SHA. Offline baseline is VM-only, not release eligible. Supply -FirstReleaseBootstrap, -PreviousBaselineCommit, -PreviousBaselineSha256, -PreviousBaselineReceiptPath and -PreviousInstaller with all VM parameters. Guest proof must match approved prior commit/hash and all lifecycle checks. Subsequent public releases require the previous installer plus its public manifest and signature verified with the pinned SPKI.

Approved public feed: TheGiver262/WareHousePro. Exactly 3 assets: WarePro-Setup.exe, warepro-update.json, warepro-update.json.sig. No public write without owner approval and all gates.

After explicit approval and G0–G5 pass, publication verifies exact clean source/remote commit, payload and public key, receipt evidence and actual VM tests, then signs the manifest with the local key:

~~~powershell
& ./installer/release/Publish-WareProRelease.ps1 -ReceiptPath '<completed receipt.json>' -ExpectedGitHubLogin '<approved account>' -ConfirmRepository 'TheGiver262/WareHousePro' -ApprovePublish -WhatIf
~~~

WhatIf validates locally without signing, uploading or public mutation. Remove only with express approval; keep confirmation. Optional Authenticode also uses -ExpectedPublisherThumbprint and -SignToolPath. Publisher refuses duplicates/incorrect account/feed/commit, creates draft bound to tested SHA, downloads and verifies all 3 exact assets and signature, then publishes. After visibility change anonymously download and verify all three public artifacts and tag commit. No overwriting, deleting or auto retrying failed releases; consult publication-receipt.json. PublishedVerified means public readback succeeded.

Run local fail-closed simulations without network:

~~~powershell
pwsh -NoProfile -File installer/release/Test-WareProReleaseStages.ps1
pwsh -NoProfile -File installer/release/Test-WareProPublishGates.ps1
~~~
### VMware G5 lifecycle runner

Use a dedicated disposable VMware Workstation VM whose VMX name, path and BIOS UUID are approved. The guest must be named `WAREPRO-QA`, with synthetic local Administrator credentials, VMware Tools, a clean `WarePro-QA-Clean-NoAutologon` snapshot, one disconnected NAT adapter, and no shared folders or clipboard integration. The runner refuses unrelated guests, extra NICs, and disks outside the VM directory. At G5 explicitly allow the temporary guest-only NAT needed for a fresh Microsoft SQL bootstrap (`-AllowQaMicrosoftSqlDownload`), and provide the verified Microsoft-signed SQL Server 2022 Express offline media (`-SqlMediaPath`, SHA256 pinned by the runner). The runner disconnects NAT after the bootstrap and restores the clean snapshot on completion or failure. It does not install into the host or use real data. SQL media and credentials are never repository assets.

The fresh Standalone, Server, Client, restart, historical, forced post-prepare rollback, upgrade and uninstall scenarios require actual guest receipts, exact installed source version, database marker/DBCC and credential checks. Each step is hash-bound to `vm-smoke.json`, and both the release and publication gates validate the complete ordered evidence again. A simulated test receipt is not VM evidence.
The VMware VIX command transiently uses the synthetic guest password in its process arguments. Never give the runner an actual user or production account. Client and Server role checks use local SQL within the guest; they do not establish two-computer LAN connectivity.

For this first-release bootstrap only (approved 1.2.0 baseline), the old installer cannot silently accept a protected bootstrap file because it has the historical wizard bug. To rehearse a real upgrade without modifying old binaries, pass the original baseline helper payload, manifest and exact receipt-bound compiler log via `-HistoricalHelperDirectory`, `-HistoricalPayloadManifestPath`, `-HistoricalCompilerLogPath`. The original helper builds a synthetic 1.2 schema and the unchanged 1.2 Client installer must install that same verified helper tree before the forced rollback/upgrade. This is an app-only historical baseline, not a full historical installation or a bypass for later releases. Actual SQL 3010 requires a guest-only reboot, readiness/version proof and interactive QA sign-in. Manual sign-in remains the default.


### Explicit disposable-QA one-time sign-in (optional)

After the normal Client reboot, G5 waits at most 480 seconds (monotonic, read-only) for the existing automatic SQL Express service, actual SQL Server 2022 Express version, master connectivity, and the already provisioned database to become ONLINE and queryable. No service start, configuration change, database creation or repair is performed; non-transient errors or timeout block release. The original installed app-only helper connection, persisted marker, and DBCC CHECKDB remain mandatory; the reboot receipt includes all readiness observations, timestamps, and exact installed helper exit code.

If the operator cannot attend a real QA guest reboot and has explicitly approved it, `-AllowDisposableQaAutologon` permits a one-time sign-in of ONLY the synthetic local `WAREPRO-QA\Administrator` on the verified offline disposable VM. Never use it for a host, domain account, production credential, or ordinary deployment. The existing credential is encrypted in process to a guest-generated ephemeral RSA-3072 OAEP-SHA256 public key; the guest private key is DPAPI-protected and private-ACL guarded. Transport files are removed before reboot. Winlogon uses the documented protected `DefaultPassword` LSA secret, not a plaintext registry password, with a single `AutoLogonCount`. As Microsoft documents, guest administrators may still retrieve an LSA secret during its short lifetime; the offline isolated synthetic-only restriction is mandatory. The runner verifies actual new boot and interactive console, clears the secret and autologon configuration before further work or NAT, and requires final no-secret/no-config/no-staging proof after restoring the secure checkpoint. Any failure blocks release. This QA code is not installed in the WarePro application or included in its updater. To publish a verified receipt that used this mode, explicitly add `-ApproveQaAutologonEvidence` to the owner-approved publication command. Reference: [Microsoft protected automatic logon password](https://learn.microsoft.com/en-us/windows/win32/secauthn/protecting-the-automatic-logon-password).
