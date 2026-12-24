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
| G4 | Publish both self-contained win-x64 applications, build with Inno Setup **6.5+**, confirm executable version and digest. QA packages are not releasable; ReleasePrep requires the official signing pin, SHA-256 and RFC 3161 timestamping | Do not automatically install tools or create a substitute certificate |
| G5 | Independently verify signature/hash, then test the installer on an isolated Windows VM | Fail closed unless an approved VM and install/upgrade/rollback evidence are available; never install on the development workstation |

The G3 runner contract is `installer/release/Invoke-WareProWpfSmoke.ps1 -OutputDirectory <run> -Commit <sha> -Version <version>`. The source-controlled and reviewed runner runs on a Windows host, uses only the QA SQL master connection supplied in the environment, and isolates the application's profile/settings and synthetic data. It must produce `wpf-smoke.json` with `status=Passed`, commit, version, `actualWpf=true` and `languageSwitchVerified=true`. If that runner is absent, G3 stops. Do not supply an externally fabricated evidence file instead.

G5 does not yet automate a Windows VM installation. Prepare an isolated disposable VM (for example, Hyper-V), obtain authorization and credentials through a secure channel, and take a pre-test snapshot. Run `installer/tests/Invoke-WareProInstallerSmoke.ps1` **only within the VM** once approved. Use a unique QA database and no real server, data or settings. Exercise Full/SQL Express, AppOnly, upgrade from a verified earlier build, and uninstall. Trigger a controlled upgrade failure to confirm that rollback restores data, configuration and database access. Check version, hashes and database integrity, then restore the snapshot. The G2 SetupHelper tests contribute evidence but do not prove Windows installer behavior. The current G5 gate remains blocked until approved automation and actual guest evidence are integrated; it never reports an assumed pass.

## Preparing a signed release, without publishing

~~~powershell
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode ReleasePrep -Through G5 -PublisherThumbprint '<approved 40-hex pin>' -TimestampUrl '<HTTPS RFC3161 service>' -IsccPath '<ISCC.exe 6.5+>' -SignToolPath '<signtool.exe>' -ReleaseNotesFile '<approved notes file>'
~~~

Dependency lockfiles were missing at baseline. Before release, generate, review and commit all `packages.lock.json` files, including win-x64 runtime dependencies, with NuGet audit enabled. Re-run from a clean checkout. The official certificate and its private key must be available in the Windows certificate store. Do not copy a PFX or password into the repository. Verify the thumbprint against the pin in the already distributed application; **do not casually change the publisher pin**, which may break the updater. The pipeline signs using the supplied thumbprint and independently verifies with WinTrust.

G4 prepares `manifest-draft.json` with SHA-256, size, version and release notes. It is intentionally not valid as a live updater manifest: its draft status remains and `publishedAtUtc` is unset.

Only after all gates pass and the owner expressly approves release may a separate publishing step occur. Use the approved commit/version, re-check hash and signature, generate a manifest conforming to `installer/update-manifest.schema.json` (remove draft state and set the actual publication time), upload the matching `WarePro-Setup.exe` and manifest, verify the release page, and test updating from the previous version. Do not describe it as a release before publishing and verification actually succeed. Preflight performs no publishing. The separate, explicitly approved Publish-WareProRelease.ps1 command below performs release publication only when all gates and credentials qualify. An official trusted update is not available yet.

## User update behavior

The user's optional background update feature checks the approved feed and can download and verify the installer when online. It is off by default. Downloading an installer is not installation: an authorized administrator must explicitly confirm launching it, close all relevant sessions as instructed, and choose a maintenance window. The user-facing updater never silently closes the application or upgrades its database.

## Evidence and retention

Each invocation uses a separate `artifacts/manual-release/<timestamp>-<id>/receipt.json` with stage results (Passed, Failed, Blocked, NotRun), timestamps, logs/TRX and their SHA-256 values, version, commit, tool checksums, package digest and SQL cleanup status. Partial runs have `complete=false`; the script always records `published=false`. Do not infer a pass for a stage that did not run. Keep QA logs out of the public repository, and never share credentials, real business data or database backups. Random container passwords are redacted from local logs before hashing. Review failures locally; provide only the evidence needed for diagnosis.

## Security gates, initial release and explicit publication

The release restore uses a controlled official NuGet package/audit source, locked runtime graph (RuntimeIdentifiers=win-x64), fresh reevaluation and full transitive vulnerability auditing. NU1900/NU1905 (audit data unavailable) and NU1903/NU1904 (high/critical advisories) fail the gate. Offline QA deliberately disables audit and cannot qualify for publication. Six lockfiles were generated and verified in locked mode against the approved offline cache; this is **not** an online audit.

G1 excludes only the separately-run SQL integration, legacy mutating real database tests and dedicated ReleaseWpfSmokeTests. It still rejects unexpected skips. G3 runs the actual WPF localization STA suite and full WPF menu route smoke against a guarded synthetic database. The full runner must emit a fresh wpf-smoke.json for all 24 menu routes, commit/version and live language-switch checks.

G4 builds two self-contained payloads and validates PE FileVersion and informational version/commit, then reads the actual publisher pin from WarePro.dll without executing the application. It compiles with Inno Setup 6.5+ when available. The unsigned QA artifact has a QA suffix and cannot qualify for release. ReleasePrep validates Authenticode publisher/timestamp and independently verifies with SignTool.

G5 requires an explicitly approved running Hyper-V Windows guest named WarePro-QA-* with checkpoint WarePro-QA-Clean, a PSCredential passed in-process, and a trusted previous installer. The tracked runner installer/release/Invoke-WareProVmSmoke.ps1 must be implemented and reviewed, and must perform actual fresh Full, AppOnly, upgrade, forced rollback, uninstall, database integrity and version/signature/credential checks inside the guest. It restores the checkpoint and produces fresh vm-smoke.json with status, commit, version, both installer hashes, exact VM ID, actualWindowsGuest=true, checkpointRestored=true, bootstrap mode and every named test boolean true. It is not acceptable to upload a fabricated or pre-existing proof. The current absence of that approved VM/runner remains a real blocker.

For the first public signed release only, the prior baseline may be an **unsigned local QA installer**, built from an explicitly approved clean ancestor commit and exact source version. Use installer/release/Build-WareProBootstrapBaseline.ps1 with -Source, -ExpectedCommit, -IsccPath, -OutputRoot and the approved cache if needed. It records generated/verified dependency lock snapshots and hashes, SDK/compiler version and installer SHA-256. It cannot install or publish the baseline; it intentionally names the artifact BOOTSTRAP-QA. This is a reproducible source/dependency record, not a claim of byte-for-byte deterministic Inno packaging. For G5, use -FirstReleaseBootstrap, -PreviousBaselineCommit, -PreviousBaselineSha256, -PreviousBaselineReceiptPath and -PreviousInstaller alongside the VM parameters. Guest evidence must record bootstrap=true and the same baseline commit/hash; all upgrade and rollback tests still apply. Every public release after the first must use a previously signed installer from the approved publisher, not bootstrap.

The approved feed is the public source repository TheGiver262/WareHousePro. It currently has no published releases. The updater requires exactly WarePro-Setup.exe and warepro-update.json. Do not publish or change the feed automatically: the owner must approve publication and provide the official signing certificate pin first.

Once the owner approves the exact version and all G0-G5 gates pass, a separate publication command requires the matching clean source commit, immutable artifacts/receipts, full VM and WPF proofs, independent signature verification and authorized GitHub CLI identity:

~~~powershell
& ./installer/release/Publish-WareProRelease.ps1 -ReceiptPath '<completed ReleasePrep receipt.json>' -ExpectedPublisherThumbprint '<approved 40 hex pin>' -ExpectedGitHubLogin '<approved account>' -ConfirmRepository 'TheGiver262/WareHousePro' -SignToolPath '<signtool.exe>' -ApprovePublish -WhatIf
~~~

WhatIf performs local checks only and makes no GitHub writes/uploads; Windows may check certificate revocation. Remove WhatIf only after express approval and do not suppress the separate confirmation. The command refuses wrong repository, non-public/unavailable feed, wrong account, existing tag/version, rollback in version, invalid receipt, wrong hash or absent signing/VM proof. Bootstrap additionally refuses any existing public release, including a prerelease, checking all release pages. It creates a draft first, downloads the installer and manifest from the draft to verify their bytes, then makes the verified draft stable latest. It never overwrites or auto-deletes a release. If interrupted, reconcile publication-receipt.json and the draft manually before retrying. The publishing command is not called by preflight. It has not been executed against a real feed.

Run local fail-closed simulations without network:

~~~powershell
pwsh -NoProfile -File installer/release/Test-WareProReleaseStages.ps1
pwsh -NoProfile -File installer/release/Test-WareProPublishGates.ps1
~~~