<div align="center">

<img src="docs/branding/warepro-icon.png" width="88" height="88" alt="WarePro application icon" />

# WarePro

**Inventory & warranty management for Windows**

A practical open-source workspace for products, warehouse operations, sales invoices, serial traceability and after-sales service.

[![Tiếng Việt](https://img.shields.io/badge/Ti%E1%BA%BFng_Vi%E1%BB%87t-64748B?style=flat-square)](README.md)
[![English](https://img.shields.io/badge/English-4F46E5?style=flat-square)](README.en.md)

[![MIT License](https://img.shields.io/badge/License-MIT-4F46E5?style=flat-square)](LICENSE)
[![Windows](https://img.shields.io/badge/Platform-Windows-0078D4?style=flat-square&logo=windows)](#getting-started)
[![.NET 10 LTS](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet)](#technology)
[![SQL Server](https://img.shields.io/badge/Database-SQL%20Server-CC2927?style=flat-square)](#architecture)
[![Source v1.3.0](https://img.shields.io/badge/Source-v1.3.0-198754?style=flat-square)](#project-status)

[Explore the app](#product-tour) &nbsp;·&nbsp; [Features](#features) &nbsp;·&nbsp; [Getting started](#getting-started) &nbsp;·&nbsp; [Roadmap](#project-status) &nbsp;·&nbsp; [Security](SECURITY.md) &nbsp;·&nbsp; [Community](#contributing)

<img src="docs/screenshots/products.png" alt="WarePro desktop product catalog, with filters, prices and stock-tracking information" width="1040" />

<sub>Real WPF application interface · 1440 × 900 · Synthetic demo data</sub>

</div>

---

> **[Download WarePro v1.3.0](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0)** · Windows x64 · Vietnamese/English · MIT. This official installer passed G0–G5. The EXE is not Authenticode-signed; the update manifest is signed with ECDSA P-256. Download only from the project Releases page.

## Features

WarePro is built for small and medium-sized businesses. Workstations share a central SQL Server database over a trusted local network, keeping purchasing, selling and after-sales activity together.

### Inventory and warehouse

- Product catalog, categories, brands, units of measure, customers and suppliers.
- Stock receipts/issues, two-stage transfers, stock counts, adjustments and reversals.
- Serial-number traceability, warehouse location and inventory history.

### Sales and after-sales

- Purchase and sales invoices, payment tracking and linked stock documents.
- Warranty coverage, claim intake, manufacturer handling and replacement or closure.
- Business dashboard, inventory reports, printable documents and Excel/CSV imports/exports.

### Administration and maintenance

- Role-based application permissions, warehouse assignments and audit history.
- Transactional database writes, schema migrations, backup and upgrade/rollback logic.
- Temporary-password change enforcement and optional background checks/downloads for verified updates. Installation still requires administrator approval.

### Language and updates

- Select **VI · Tiếng Việt** or **EN · English** on the login screen or in the main window's top bar. The interface changes language immediately and remembers the current Windows user's preference. Vietnamese is the default for a new profile. Business records, product and document codes, and imported data are not translated.
- Open **System > WarePro updates** to check manually, or enable **Automatically check and download updates** (off by default). When enabled and online, WarePro checks periodically and can download a valid, verified installer in the background.
- Automatic checking/downloading **does not mean automatic installation**. Only an authorized administrator can explicitly confirm opening the installer. Save work, close other WarePro sessions as instructed and choose a maintenance window before upgrading. The app does not close itself or upgrade the database automatically.
- The official update channel is [GitHub Releases](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0). WarePro verifies the manifest with the pinned ECDSA P-256 public key and checks the installer version, size and SHA-256. The EXE is not Authenticode-signed; Windows may warn that the publisher is unverified. Do not bypass Windows security policy.

## Product tour

The following are actual WPF screens rendered with the sanitized demo workbook on a disposable SQL Server instance. They show illustrative records rather than real customer or business information.

### 01 · Business dashboard

Review sales and purchase invoice values (including tax), outstanding payments and top-selling products. The invoice value difference is not accounting profit.

<img src="docs/screenshots/dashboard.png" alt="Business dashboard with demo invoice-value charts and payment summaries" width="1040" />

**Warehouse operations:** review recent stock movements, warranty activity and operational totals.

<img src="docs/screenshots/dashboard-operations.png" alt="Warehouse operations dashboard with recent movement activity" width="1040" />

### 02 · Inventory report

Search by product, category or stock status; review balances and export the report.

<img src="docs/screenshots/inventory.png" alt="Inventory report listing synthetic products and initial stock balances" width="1040" />

### 03 · Serial / IMEI tracking

Track individual serial numbers by product, brand and status; inspect details or export to Excel.

<img src="docs/screenshots/serial-tracking.png" alt="Serial tracking screen with individual demo product statuses" width="1040" />

### 04 · Purchase invoices

Manage supplier invoices, payment status, taxes and totals; create invoices from stock receipts.

<img src="docs/screenshots/purchases.png" alt="Purchase invoice list with filters and payment status" width="1040" />

### 05 · Sales invoices

Manage sales documents, amounts, invoice status, payment history and printable records.

<img src="docs/screenshots/sales.png" alt="Sales invoices showing synthetic transactions and payment status" width="1040" />

### 06 · Warranty coverage

Look up warranty entitlements by serial/IMEI, product or customer; track dates and coverage validity.

<img src="docs/screenshots/warranty-coverage.png" alt="Warranty coverage list showing dates and coverage validity" width="1040" />

### 07 · Warranty claims

Find claims by serial number, customer and status; follow warranty processing from intake to resolution.

<img src="docs/screenshots/warranty.png" alt="Warranty claim management with demo claim records" width="1040" />

<sub>Demo limitation: the current import does not post opening balances or reconstruct the stock ledger, so initial balances are zero. Some historical warranty status labels need normalization.</sub>

---

## Project status

Release v1.3.0 passed G0–G5: source and dependency checks, build/tests, SQL Server integration, bilingual WPF UI, Inno Setup packaging and actual clean Windows VM verification. This is release-package validation, **not production certification**. Validate your environment and backups before using live data.

| Status | Scope |
| --- | --- |
| Implemented | Core product, stock, invoice, warranty, import, reporting, account and audit workflows |
| Implemented | Multi-client SQL Server architecture, transaction/concurrency protection, schema upgrade logic, temporary-password change enforcement |
| Implemented and tested | Live Vietnamese/English switching, bilingual installer; optional background update checks/downloads with administrator-confirmed installation |
| G5 verified | Standalone, data-server and workstation installs, reboot, uninstall and upgrade from the historical 1.2.0 build in isolated QA |
| Release package verified | Deliberately failed upgrade after database preparation; rollback restores application files and database to the historical version. ECDSA P-256 manifest and installer SHA-256 verification; no EXE Authenticode |
| Verification still needed | Long-running LAN deployments, larger concurrent workloads, hardware/peripheral compatibility and independent security review |
| Known demo-data limitations | The workbook seeder does not yet import complete balances and stock ledgers; some sample warranty states and invoice totals need reconciliation |
| Further work needed | Multi-page printing (oversized documents currently blocked), consistent warehouse scope, interruption recovery scenarios beyond the tested file-lock fault |
| Not provided | Web/mobile clients, cloud-hosted multi-tenant service and offline synchronization |

### Suggested next milestones

- [x] Validate the installer and uninstaller in disposable clean Windows environments.
- [x] Test the three installation modes and upgrades from supported prior versions.
- [x] Publish an installer with a signed, checksum-verified project manifest and official update feed; disclose any lack of Windows Authenticode.
- [ ] Expand interactive UI and multi-workstation acceptance tests; document supported scenarios.
- [ ] Improve demo-data consistency using supported opening-balance/ledger posting and normalize historical warranty states.
- [ ] Accept bilingual UI in real user environments; expand update tests from later releases.

Unchecked milestones are future improvements, not delivery promises. See [v1.3.0](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0) for the installer.

## Architecture

WarePro is a desktop client, not a public web service. Each Windows workstation runs the WPF application and accesses the same SQL Server database on a trusted LAN.

| Layer | Responsibility |
| --- | --- |
| WPF / XAML | Screens, bindings and user interaction |
| MVVM view models | UI state, commands and navigation |
| Domain and services | Inventory posting, warranty, invoices, authorization, business rules |
| EF Core / SQL Server | Transactions, foreign keys, unique constraints, row-version concurrency and persistence |
| Setup and shared core | Configuration, credentials, database migrations and deployment support |

The application protects inventory consistency with transactional ledger writes, locking and optimistic concurrency. Conflicting writes must be reloaded and retried rather than silently overwritten. See [Database concurrency](docs/DATABASE_CONCURRENCY.md).

## Technology

- C# / .NET 10 LTS, Windows Presentation Foundation (WPF), XAML, CommunityToolkit.Mvvm
- Entity Framework Core 10, Microsoft.Data.SqlClient and SQL Server
- Material Design UI, LiveChartsCore, ClosedXML, CsvHelper and BCrypt.Net
- xUnit, Moq, SQLite in-memory tests and SQL Server integration tests
- Inno Setup for Windows packaging

## Getting started

### Install the release

- Download `WarePro-Setup.exe` from [v1.3.0](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0). The installer includes the required .NET runtime; the SDK is not required to use it.
- The release also includes `warepro-update.json` and `warepro-update.json.sig` for pinned-key verification by the updater. Follow the [installation guide (Vietnamese)](docs/user-guides/windows-installation.vi.md) and validate configuration and backups before using live records.
- The EXE is not Authenticode-signed. The project-signed manifest is not a Windows-trusted code-signing certificate.

### Prerequisites

- An x64 edition of Windows still supported by Microsoft and .NET 10, preferably Windows 11. Windows 10 is limited to currently supported LTSC/Enterprise editions listed by Microsoft; Windows 10 Pro is not a supported customer deployment. For development, use the .NET SDK 10.0.405 pinned in `global.json` (runtime 10.0.16), with WPF targeting support. See the [official .NET 10 OS support list](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md). Windows Server 2022 Desktop Experience is used for installer QA when needed.
- A supported SQL Server installation, such as SQL Server Express 2022.
- Inno Setup 6 and an administrative Windows test environment if building and exercising the installer.

Clone the repository and build the solution:

```powershell
git clone https://github.com/TheGiver262/WareHousePro.git
cd WareHousePro
dotnet restore WarePro.sln
dotnet build WarePro.sln -c Release --no-restore
```

Open **WarePro.sln** in Visual Studio if you prefer using the IDE.

### Set up a development database

Use a **new, disposable database**, never a live business database. Build and run the supported installer in a test environment so it can provision schema version 12 and an operator-selected administrator password. Choose Demo only when synthetic sample data is wanted. Workstations should connect to the shared server rather than each creating an independent database.

Do not execute the historical [database_schema.sql](Database/database_schema.sql) as a fresh-install script. It is retained as a historical reference; supported setup uses the shared migrations. For databases provisioned by an earlier source snapshot, use the supported setup maintenance/upgrade flow before launching the updated client: the schema-12 replay repairs missing serial-count and warranty columns and refreshes document-purpose constraints. Back up any database first; do not just replace the executable.

After provisioning, launch the desktop project with the configured connection:

```powershell
dotnet run --project WarePro.Desktop/WarePro.Desktop.csproj
```

For an isolated local SQL Server database already provisioned for development, an environment override is also supported:

```powershell
$env:WAREPRO_CONNECTION_STRING = 'Server=.\SQLEXPRESS;Database=WareProDev;Trusted_Connection=True;Encrypt=True;TrustServerCertificate=True'
dotnet run --project WarePro.Desktop/WarePro.Desktop.csproj
```

Use a valid trusted SQL Server certificate and `TrustServerCertificate=False` for network deployments. Never commit credentials to source or logs.

### Build a local installer

These commands build a development installer; they do **not** create a validated release with a project-signed manifest.

```powershell
$build = Join-Path (Get-Location) ('artifacts/local-' + [guid]::NewGuid().ToString('N'))
$app = Join-Path $build 'app'; $helper = Join-Path $build 'helper'; $manifest = Join-Path $build 'warepro-payload.json'
$version = '1.3.0'
dotnet publish WarePro.Desktop/WarePro.Desktop.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $app
if ($LASTEXITCODE) { throw 'Desktop publish failed' }
dotnet publish WarePro.SetupHelper/WarePro.SetupHelper.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $helper
if ($LASTEXITCODE) { throw 'SetupHelper publish failed' }
& ./installer/release/New-WareProPayloadManifest.ps1 -AppDirectory $app -HelperDirectory $helper -AppVersion $version -OutputFile $manifest
ISCC.exe "/DMyAppVersion=$version" "/DPublishDir=$app" "/DSetupHelperDir=$helper" "/DPayloadManifest=$manifest" "/O$build" installer/WarePro.iss
if ($LASTEXITCODE) { throw 'Installer compile failed' }
```

Read the [Windows installation guide (Vietnamese)](docs/user-guides/windows-installation.vi.md) for the supported setup roles. Do not bypass the signature checks in the update client. Maintainers: see the [manual G0–G5 release preparation and verification pipeline](installer/release/README.en.md). The pipeline never publishes automatically; signing, isolated Windows VM verification and explicit release approval remain required.

## Repository layout

```text
WareHousePro/
├── WarePro.sln                 # Visual Studio solution
├── WarePro.Desktop/             # WPF client: views, view models and domain services
├── WarePro.Desktop.Tests/       # Unit, UI-source contract and regression tests
├── WarePro.Core/                # Configuration and shared migration infrastructure
├── WarePro.SetupHelper/         # Installer helper, provisioning and maintenance
├── WarePro.SqlServer.Tests/     # SQL Server schema and integration tests
├── WarePro.SetupHelper.SqlRegressionTests/ # Installer lifecycle regression tests
├── Database/                   # Schema scripts and sanitized demo workbook
├── installer/                  # Inno Setup definitions and installer smoke script
└── docs/                       # Public technical documentation
```

Internal C# namespaces remain compatible with the existing application; the folder and project names are English.

## Tests and verification

```powershell
dotnet test WarePro.sln -c Release --no-build --no-restore
```

Release v1.3.0 passed G0–G5, covering automated tests, disposable SQL Server, 24 bilingual WPF screens at four logical sizes, installer integrity and actual clean Windows VM scenarios. A real file-lock upgrade failure verified recovery of the database, application files, uninstall registration, configuration and historical sign-in before a successful retry. This does not cover long-running LAN loads, every printer/peripheral, WCAG certification or independent security review. See the [G0–G5 pipeline](installer/release/README.en.md) and [SQL tests](WarePro.SetupHelper.SqlRegressionTests/README.md). Never point tests at business data.

## Security and data

WarePro uses BCrypt password hashing, temporary passwords that must be changed before entering the workspace, service-level authorization, audit records, and signed-update verification. The application assumes a trusted local or LAN deployment. Application permissions are not a security boundary against someone who has direct database credentials or controls a modified client.

Restrict SQL access to trusted workstations, use least-privilege accounts, maintain backups, and do not expose SQL Server to the public internet. See [SECURITY.md](SECURITY.md). The included Excel workbook contains synthetic demo records, not production customer or account data.

## Contributing

Bug reports and contributions in English or Vietnamese are welcome. Use synthetic data only. Do not post database backups, customer information, passwords or exploitation details in public issues.

- [Contributing guide](CONTRIBUTING.md)
- [Code of Conduct](CODE_OF_CONDUCT.md)
- [Security policy and private reporting](SECURITY.md)
- [Accessibility](ACCESSIBILITY.md)
- [Report a bug or request a feature](https://github.com/TheGiver262/WareHousePro/issues/new/choose)

## License

Original WarePro source is licensed under the [MIT License](LICENSE). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for dependency licenses. Microsoft SQL Server and installation tooling have their own terms.
