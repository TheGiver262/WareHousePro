# AppVeyor → SignPath Foundation (public repository only, preparation)

**Not yet approved, configured, or release-qualified.** This folder prepares an artifact origin pipeline for
[TheGiver262/WareHousePro](https://github.com/TheGiver262/WareHousePro). Do not add the private
WarePro repo, upload private history/data, create a GitHub release of unsigned files, or enable GitHub Actions.

## Eligibility and a candid first-release enquiry

The [SignPath Foundation conditions](https://signpath.org/terms) require an actively maintained
OSI-licensed, documented project, already released in the form to be signed. Foundation-signed
executables also need verifiable project reputation; acceptance is discretionary. WareHousePro
has public source under MIT, but at preparation time the anonymous GitHub API reported
no latest public release (HTTP 404). There is **no verified public Windows installer release history**.
An internal QA package, source-only repository or developer CI artifact is not evidence of a prior
public release.

Suggested enquiry, for the owner to review/send through [Apply](https://signpath.org/apply):

> WarePro is an MIT-licensed Vietnamese/English Windows desktop inventory and warranty application.
> Its public source is https://github.com/TheGiver262/WareHousePro. It is a maintained project with
> a local SQL Server deployment model and extensive automated business/workflow tests.
> We are preparing our first verified public Windows installer. We have not previously published
> a public installer, and do not want to distribute unsigned installers to customers just to establish history.
> Your terms require a release in the form to be signed. Is there an approved first-release eligibility
> process, or should we wait? We can provide the public source, source-controlled AppVeyor origin
> build setup, a non-release CI artifact for review, documentation and screenshots.
> The setup can optionally obtain Microsoft's own SQL Express bootstrapper from Microsoft for
> server/standalone installations; that component is not signed by us.
> We'd like to know whether outer Inno Setup Authenticode signing of the installer is accepted
> for this initial installer format and what additional own-binary coverage you require.
> We will enable MFA, confirm team roles, document privacy and require manual release approval
> before requesting release signing.

Do not claim prior installers, user counts, downloads, active community/reputation, verified MFA,
approved certificate, completed VM tests or existing SignPath sponsorship without confirming them.
If eligibility is declined, keep the installer unreleased and ask the owner to decide a legitimate
alternative; do not work around Origin Verification or submit an unsigned installer as a release.

## AppVeyor project setup (owner action, no credentials in source)

- Use the free open-source/public plan only if it is available on the account and project.
  Authorize GitHub access for public repositories only; select **TheGiver262/WareHousePro**,
  never the private WarePro repository or broad private scope.
- Project visibility: public. Use exactly the root appveyor.yml (do not ignore/customize the filename).
  No additional UI/global scripts, cache, secure files, custom build images, source overrides,
  secret build environment variables, remote build-agent access, signing credentials or deployments.
  Disable automatic PR builds. Do not build untrusted forks.
- The YAML limits ordinary automatic builds to reviewed main-branch commits containing
  [appveyor-build], skips tags, and the source script rejects PRs, other repositories and other branches.
  Queue the approved immutable main commit using AppVeyor's manual build/rebuild feature; if a
  manual build is filtered by the service, use a reviewed dedicated build-trigger commit and test
  that exact commit before signing. Confirm no auto deploy and only one worker. Do not change
  settings between the build start and origin-verified signing.
- Visual Studio 2022 provides Windows; the build downloads only the exact official Microsoft
  SDK 10.0.405 ZIP and Inno Setup 6.7.3 vendor installer using checked-in hashes. It uses the
  pinned SDK path and checks the self-contained runtime against 10.0.16. If image or vendor checks
  fail, investigate; do not silently fall back to whichever tools happen to be installed.
- Fresh temporary package store and explicit NuGet.org package/audit sources, locked restore with
  online vulnerability audit at all severities including advisory access failures; compile solution
  and publish self-contained Windows x64 application and helper from the exact clean commit.
  Check product/file version, source revision, publisher pin, runtime, lock hashes, Inno vendor
  signatures and exact compiler version. Package an unsigned installer, not a release or updater
  manifest. Inputs are pinned and recorded; bit-identical installer reproduction across worker
  images/timestamps has not been demonstrated.
- Public AppVeyor projects can expose downloadable build artifacts. The single ZIP is clearly marked
  **UNSIGNED CI SIGNING INPUT—NOT FOR INSTALLATION OR REDISTRIBUTION** and includes the unsigned
  installer plus origin.json and warning. Do not publish it in GitHub Releases or send it to customers.
  If the owner does not want public CI artifacts at all, do not start this public project.
- This CI is a compile/package origin gate, not the project's full QA receipt. Independent local
  G0–G5, disposable SQL and clean Windows VM Evaluation installer rehearsal for the exact same commit
  and actual signed final artifact remain release gates. No paid trial is necessary for this preparation.
  AppVeyor's hosted jobs have a 60 minute limit; actual build duration and available image compatibility
  remain unverified until the owner creates the project.

See [AppVeyor public setup](https://www.appveyor.com/docs/) and
[configuration reference](https://www.appveyor.com/docs/appveyor-yml/).

## SignPath after approval only

Use [SignPath's AppVeyor origin connector](https://docs.signpath.io/trusted-build-systems/appveyor)
and [project policies](https://docs.signpath.io/projects). Link the public AppVeyor project; enable
origin verification and restrict the release policy to the exact public Git URL and reviewed main branch,
finished successful builds with trusted settings. Restrict trusted build identities and signing roles;
no direct/manual binary uploads with unverifiable origin for release signing.

- Owner enables MFA on GitHub and SignPath and verifies it for every code-signing contributor.
- Actual roles must be confirmed by the owner; if sole maintainer, list GitHub owner TheGiver262
  as committer/reviewer and release approver, provided the provider permits this structure.
  Review external changes, especially build scripts and dependency locks. No invented team members.
- Confirm artifact format with provider. The draft artifact-configuration.xml permits only the
  named installer entry and inert provenance/warning files in the ZIP. It requires matching
  WarePro product metadata and explicitly supplied stable app version. It signs only the outer
  project installer; request provider guidance on additional own-binary coverage, never sign arbitrary
  third-party executables/libraries with the project's certificate. Upload a sample/configure the
  version and restrictions only through the approved project's UI, validate against provider schema.
- Get the approved **public certificate SHA-1 thumbprint** from SignPath, verify issuer and certificate
  metadata. This is not a private key. Add it to trusted-build.json in a separately reviewed commit
  and set releaseSigningReady: true only after actual release policy approval, supported runtime,
  and re-running required QA for that commit. Do not use a placeholder/test pin or an environment
  override. The initial working configuration has no pin and releaseSigningReady: false; do not
  send those artifacts to release signing.
- After provider approval, the owner configures the AppVeyor connector and API access as documented.
  API keys remain in the provider UI/password manager; the official webhook may be added in a later
  reviewed configuration using only AppVeyor encrypted authorization and the approved exact project,
  policy/artifact slugs. No token, even encrypted placeholder, is present in this preparation.
  SignPath requires the build finish first, then an origin-verified request. Release approval remains
  manual; do not automatically deploy signed files.
- Compare returned signed installer bytes and provider's origin record against the exact approved build,
  verify Authenticode signature, timestamp, public chain and pinned certificate. Obtain the final
  WarePro-Setup.exe by extracting the provider-approved signed installer from the returned archive
  and renaming (no binary change); produce warepro-update.json **from the signed bytes** only.
  Preserve evidence and run final signed installer gates. Existing release publisher must not accept
  this raw AppVeyor receipt as a completed ReleasePrep receipt. Integrate a reviewed detached-signing
  receipt-verification path with the release owner before publishing; do not fabricate evidence or
  bypass existing release gates.

## Website policy draft (publish only truthful, verified statements)

Use the exact section title **Code signing policy** on public README/home page and download/release
page. After acceptance and verified roles, include the Foundation's required attribution:
“Free code signing provided by [SignPath.io](https://signpath.io/), certificate by
[SignPath Foundation](https://signpath.org/)”. Before approval, say signing is pending instead.
Include confirmed committer/reviewer and approver members, and a link to the privacy policy below.

Privacy draft: WarePro stores business records and application accounts in the SQL Server chosen by
the installer/operator (local or configured LAN/remote database). It does not intentionally upload
inventory, warranty, or customer records to a developer-operated online service. Exports are
user-selected local files. Windows Credential Manager is used for configured SQL credentials.
Manual update checks and opt-in automatic update checks/downloads contact the selected GitHub
release feed; GitHub receives standard connection metadata such as IP address and the app version
in the User-Agent. Automatic update checking is off by default. No background installer execution
or forced database upgrade. Server/standalone setup may obtain Microsoft SQL Express from
Microsoft when the user selected that install mode; Microsoft and GitHub provide their own privacy
policies ([Microsoft](https://privacy.microsoft.com/privacystatement), [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement)).
Review with owner and include installer-visible privacy notice and disable options where required
by Foundation terms; do not state this draft has already been reviewed or displayed in setup.
Document system changes (UAC, SQL/network configuration, selected components) and uninstallation.

Official references:
- [Foundation conditions](https://signpath.org/terms), [application](https://signpath.org/apply)
- [AppVeyor origin restrictions](https://docs.signpath.io/trusted-build-systems/appveyor)
- [Artifact configuration and restrictions](https://docs.signpath.io/artifact-configuration/reference)
- [Microsoft release metadata 10.0](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json)
  (SDK 10.0.405, SHA-512 of Windows x64 ZIP in policy)
- [Official Inno 6.7.3 release](https://github.com/jrsoftware/issrc/releases/tag/is-6_7_3)
  (official GitHub asset digest for installer; check signature and compiler)
