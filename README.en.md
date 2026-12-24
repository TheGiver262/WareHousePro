<div align="center">

<img src="docs/branding/warepro-icon.png" width="88" height="88" alt="WarePro application icon" />

# WarePro

**Inventory & warranty management for Windows**

A practical open-source workspace for products, warehouse operations, sales invoices, serial traceability and after-sales service.

[![Tiếng Việt](https://img.shields.io/badge/Ti%E1%BA%BFng_Vi%E1%BB%87t-64748B?style=flat-square)](README.md)
[![English](https://img.shields.io/badge/English-4F46E5?style=flat-square)](README.en.md)

[![MIT License](https://img.shields.io/badge/License-MIT-4F46E5?style=flat-square)](LICENSE)
[![Windows](https://img.shields.io/badge/Platform-Windows-0078D4?style=flat-square&logo=windows)](#getting-started)
[![.NET 8](https://img.shields.io/badge/.NET-8-512BD4?style=flat-square&logo=dotnet)](#technology)
[![SQL Server](https://img.shields.io/badge/Database-SQL%20Server-CC2927?style=flat-square)](#architecture)
[![Source v1.2.0](https://img.shields.io/badge/Source-v1.2.0-198754?style=flat-square)](#project-status)

[Explore the app](#product-tour) &nbsp;·&nbsp; [Features](#features) &nbsp;·&nbsp; [Getting started](#getting-started) &nbsp;·&nbsp; [Roadmap](#project-status) &nbsp;·&nbsp; [Security](SECURITY.md)

<img src="docs/screenshots/products.png" alt="WarePro desktop product catalog, with filters, prices and stock-tracking information" width="1040" />

<sub>Real WPF application interface · 1440 × 900 · Synthetic demo data</sub>

</div>

---

> **Source available now:** MIT-licensed Windows application with a Vietnamese UI. Build from source; an official signed Windows installer is not yet published.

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
- Temporary-password change enforcement and signed-update verification.

## Product tour

The following are actual WPF screens rendered with the sanitized demo workbook on a disposable SQL Server instance. They show illustrative records rather than real customer or business information.

### 01 · Business dashboard

Review revenue, purchasing and payment summaries, alongside charts and top-selling products.

<img src="docs/screenshots/dashboard.png" alt="Business dashboard with demo revenue charts and payment summaries" width="1040" />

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

The v1.2.0 source has undergone business-workflow and UI QA on 24 December 2026. The update improves inventory and invoice consistency, stock counting, reversals, Excel import/export, warranty workflows, authorization, SQL Server schema compatibility and upgrade recovery. The table describes implementation status, **not** production certification or a release promise. Do not use live business data until the remaining deployment validation has been completed.

| Status | Scope |
| --- | --- |
| Implemented | Core product, stock, invoice, warranty, import, reporting, account and audit workflows |
| Implemented | Multi-client SQL Server architecture, transaction/concurrency protection, schema upgrade logic, temporary-password change enforcement |
| Implemented; packaging not released | Inno Setup source for standalone, data-server and workstation modes; update signature/hash verification |
| Verification still needed | End-to-end installer runs on clean Windows configurations, signed installer distribution, upgrade/rollback rehearsal and official update feed |
| Verification still needed | Long-running LAN deployments, larger concurrent workloads, hardware/peripheral compatibility and independent security review |
| Known demo-data limitations | The workbook seeder does not yet import complete balances and stock ledgers; some sample warranty states and invoice totals need reconciliation |
| Further work needed | Multi-page printing (oversized documents are currently blocked), consistent warehouse scope, and installer interruption recovery rehearsal |
| Not provided | Web/mobile clients, English-language application UI, cloud-hosted multi-tenant service and offline synchronization |

### Suggested next milestones

- [ ] Validate the installer and uninstaller in disposable clean Windows environments.
- [ ] Test the three installation modes and upgrades from supported prior versions.
- [ ] Publish a signed, checksum-verified installer and configure its official update feed.
- [ ] Expand interactive UI and multi-workstation acceptance tests; document supported scenarios.
- [ ] Improve demo-data consistency using supported opening-balance/ledger posting and normalize historical warranty states.
- [ ] Evaluate a separately designed English localization, without changing the current Vietnamese workflow.

These are proposed next steps rather than release dates. The source is available now; binary distribution is not yet ready.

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

- C# / .NET 8, Windows Presentation Foundation (WPF), XAML, CommunityToolkit.Mvvm
- Entity Framework Core 8, Microsoft.Data.SqlClient and SQL Server
- Material Design UI, LiveChartsCore, ClosedXML, CsvHelper and BCrypt.Net
- xUnit, Moq, SQLite in-memory tests and SQL Server integration tests
- Inno Setup for Windows packaging

## Getting started

### Prerequisites

- Windows 10 or 11 x64 and a compatible .NET 8 SDK with WPF targeting support.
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

These commands build a development installer; they do **not** create a trusted signed release.

```powershell
dotnet publish WarePro.Desktop/WarePro.Desktop.csproj -c Release -r win-x64 --self-contained true -o artifacts/publish/win-x64
dotnet publish WarePro.SetupHelper/WarePro.SetupHelper.csproj -c Release -r win-x64 --self-contained true -o artifacts/setup-helper
ISCC.exe installer/WarePro.iss
```

Read the [Windows installation guide (Vietnamese)](docs/user-guides/windows-installation.vi.md) for the supported setup roles. Do not bypass the signature checks in the update client.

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

Latest local verification (24 December 2026): **1,202 unique tests passed, 0 failed, 3 deliberately skipped**. This includes 1,168 desktop tests (including SQL Server integration), 25 SQL Server schema tests, and nine SetupHelper lifecycle tests on disposable SQL Server databases. Release build had 0 errors/warnings. Twenty-four UI navigation targets were exercised at four logical sizes, including a simulated 125% DPI layout. Three tests that can mutate an external database were deliberately skipped. Run the [SetupHelper SQL suite](WarePro.SetupHelper.SqlRegressionTests/README.md) separately on a disposable localhost SQL Server instance. Never point test connections at a business database.

## Security and data

WarePro uses BCrypt password hashing, temporary passwords that must be changed before entering the workspace, service-level authorization, audit records, and signed-update verification. The application assumes a trusted local or LAN deployment. Application permissions are not a security boundary against someone who has direct database credentials or controls a modified client.

Restrict SQL access to trusted workstations, use least-privilege accounts, maintain backups, and do not expose SQL Server to the public internet. See [SECURITY.md](SECURITY.md). The included Excel workbook contains synthetic demo records, not production customer or account data.

## Contributing

Bug reports and focused improvements are welcome. Describe reproduction steps and the expected outcome, use synthetic data, and include a regression test where possible. Never attach database backups, customer information or credentials to issues. Security reports should follow [SECURITY.md](SECURITY.md).

## License

Original WarePro source is licensed under the [MIT License](LICENSE). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for dependency licenses. Microsoft SQL Server and installation tooling have their own terms.
