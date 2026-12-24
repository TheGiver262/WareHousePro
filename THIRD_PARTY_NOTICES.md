# Third-party dependency inventory

This source repository references third-party packages via NuGet. Their own license terms apply. The list below was generated from the resolved package metadata for all six source/test projects (.NET 10 LTS and win-x64 lock targets); it is not a replacement for the license/copyright text supplied by each package. The scope column indicates whether a package appears in a Core, Desktop or SetupHelper locked graph (which can include build-time tools), or only in test project locks; it does not assert that every app-graph package is redistributed.

Sql Server Express and Inno Setup are separate products subject to their own license terms. This source snapshot does not bundle Microsoft SQL Server installation media, application binaries, NuGet packages, or a signed installer. Retain all applicable notices and license files when producing a binary distribution.

The installer includes the upstream Inno Setup Vietnamese language resource, with original attribution and a separate license. See [installer/languages/README.md](installer/languages/README.md) and [Inno Setup license](installer/languages/INNO-SETUP-LICENSE.txt). The translation is not part of the WarePro MIT-licensed original code.

The project icon is an application asset, not a third-party library; the owner must confirm its provenance before public release.

| Package/version | Declared license or license reference | Scope |
| --- | --- | --- |
| Azure.Core/1.50.0 | MIT | App/setup graph (may include build tooling) |
| Azure.Identity/1.17.1 | MIT | App/setup graph (may include build tooling) |
| BCrypt.Net-Next/4.1.0 | MIT | App/setup graph (may include build tooling) |
| Castle.Core/5.1.1 | Apache-2.0 | Test-only lock graph |
| ClosedXML/0.105.0 | MIT | App/setup graph (may include build tooling) |
| ClosedXML.Parser/2.0.0 | MIT | App/setup graph (may include build tooling) |
| CommunityToolkit.Mvvm/8.2.2 | MIT | App/setup graph (may include build tooling) |
| coverlet.collector/6.0.2 | MIT | Test-only lock graph |
| CsvHelper/33.1.0 | MS-PL OR Apache-2.0 | App/setup graph (may include build tooling) |
| DocumentFormat.OpenXml/3.1.1 | MIT | App/setup graph (may include build tooling) |
| DocumentFormat.OpenXml.Framework/3.1.1 | MIT | App/setup graph (may include build tooling) |
| ExcelNumberFormat/1.1.0 | MIT | App/setup graph (may include build tooling) |
| HarfBuzzSharp/8.3.1.1 | MIT | App/setup graph (may include build tooling) |
| HarfBuzzSharp.NativeAssets.macOS/8.3.1.1 | MIT | App/setup graph (may include build tooling) |
| HarfBuzzSharp.NativeAssets.Win32/8.3.1.1 | MIT | App/setup graph (may include build tooling) |
| Humanizer.Core/2.14.1 | MIT | App/setup graph (may include build tooling) |
| LiveChartsCore/2.0.4 | MIT | App/setup graph (may include build tooling) |
| LiveChartsCore.SkiaSharpView/2.0.4 | MIT | App/setup graph (may include build tooling) |
| LiveChartsCore.SkiaSharpView.WPF/2.0.4 | MIT | App/setup graph (may include build tooling) |
| MaterialDesignColors/2.0.9 | MIT | App/setup graph (may include build tooling) |
| MaterialDesignThemes/4.6.1 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Bcl.AsyncInterfaces/8.0.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Build.Framework/18.0.2 | MIT | App/setup graph (may include build tooling) |
| Microsoft.CodeAnalysis.Analyzers/3.11.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.CodeAnalysis.Analyzers/3.3.4 | MIT | Test-only lock graph |
| Microsoft.CodeAnalysis.Common/4.11.0 | MIT | Test-only lock graph |
| Microsoft.CodeAnalysis.Common/5.0.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.CodeAnalysis.CSharp/4.11.0 | MIT | Test-only lock graph |
| Microsoft.CodeAnalysis.CSharp/5.0.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.CodeAnalysis.CSharp.Workspaces/5.0.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.CodeAnalysis.Workspaces.Common/5.0.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.CodeAnalysis.Workspaces.MSBuild/5.0.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.CodeCoverage/17.12.0 | MIT | Test-only lock graph |
| Microsoft.Data.SqlClient/6.1.8 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Data.SqlClient.SNI.runtime/6.0.3 | [License file: LICENSE.txt](https://www.nuget.org/packages/Microsoft.Data.SqlClient.SNI.runtime/6.0.3) | App/setup graph (may include build tooling) |
| Microsoft.Data.Sqlite/10.0.16 | MIT | Test-only lock graph |
| Microsoft.Data.Sqlite.Core/10.0.16 | MIT | Test-only lock graph |
| Microsoft.EntityFrameworkCore/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.EntityFrameworkCore.Abstractions/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.EntityFrameworkCore.Analyzers/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.EntityFrameworkCore.Design/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.EntityFrameworkCore.Relational/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.EntityFrameworkCore.Sqlite/10.0.16 | MIT | Test-only lock graph |
| Microsoft.EntityFrameworkCore.Sqlite.Core/10.0.16 | MIT | Test-only lock graph |
| Microsoft.EntityFrameworkCore.SqlServer/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.EntityFrameworkCore.Tools/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.Caching.Abstractions/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.Caching.Memory/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.Configuration.Abstractions/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.DependencyInjection/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.DependencyInjection.Abstractions/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.DependencyModel/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.Logging/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.Logging.Abstractions/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.Options/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Extensions.Primitives/10.0.16 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Identity.Client/4.84.2 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Identity.Client.Broker/4.84.2 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Identity.Client.Extensions.Msal/4.78.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.Identity.Client.NativeInterop/0.20.6 | [License file: LICENSE](https://www.nuget.org/packages/Microsoft.Identity.Client.NativeInterop/0.20.6) | App/setup graph (may include build tooling) |
| Microsoft.IdentityModel.Abstractions/8.14.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.IdentityModel.JsonWebTokens/7.7.1 | MIT | App/setup graph (may include build tooling) |
| Microsoft.IdentityModel.Logging/7.7.1 | MIT | App/setup graph (may include build tooling) |
| Microsoft.IdentityModel.Protocols/7.7.1 | MIT | App/setup graph (may include build tooling) |
| Microsoft.IdentityModel.Protocols.OpenIdConnect/7.7.1 | MIT | App/setup graph (may include build tooling) |
| Microsoft.IdentityModel.Tokens/7.7.1 | MIT | App/setup graph (may include build tooling) |
| Microsoft.NET.Test.Sdk/17.12.0 | MIT | Test-only lock graph |
| Microsoft.SqlServer.Server/1.0.0 | MIT | App/setup graph (may include build tooling) |
| Microsoft.TestPlatform.ObjectModel/17.12.0 | MIT | Test-only lock graph |
| Microsoft.TestPlatform.TestHost/17.12.0 | MIT | Test-only lock graph |
| Microsoft.VisualStudio.SolutionPersistence/1.0.52 | MIT | App/setup graph (may include build tooling) |
| Mono.TextTemplating/3.0.0 | MIT | App/setup graph (may include build tooling) |
| Moq/4.20.72 | BSD-3-Clause | Test-only lock graph |
| Newtonsoft.Json/13.0.1 | MIT | Test-only lock graph |
| Newtonsoft.Json/13.0.4 | MIT | App/setup graph (may include build tooling) |
| OpenTK/3.3.1 | http://github.com/opentk/opentk/blob/master/License.txt | App/setup graph (may include build tooling) |
| OpenTK.GLWpfControl/3.3.0 | https://github.com/varon/GLWpfControl/blob/master/LICENSE.md | App/setup graph (may include build tooling) |
| RBush.Signed/4.0.0 | MIT | App/setup graph (may include build tooling) |
| SixLabors.Fonts/1.0.0 | Apache-2.0 | App/setup graph (may include build tooling) |
| SkiaSharp/3.119.0 | MIT | App/setup graph (may include build tooling) |
| SkiaSharp.HarfBuzz/3.119.0 | MIT | App/setup graph (may include build tooling) |
| SkiaSharp.NativeAssets.macOS/3.119.0 | MIT | App/setup graph (may include build tooling) |
| SkiaSharp.NativeAssets.Win32/3.119.0 | MIT | App/setup graph (may include build tooling) |
| SkiaSharp.Views.Desktop.Common/3.119.0 | MIT | App/setup graph (may include build tooling) |
| SkiaSharp.Views.WPF/3.119.0 | MIT | App/setup graph (may include build tooling) |
| SQLitePCLRaw.bundle_e_sqlite3/2.1.14 | Apache-2.0 | Test-only lock graph |
| SQLitePCLRaw.core/2.1.14 | Apache-2.0 | Test-only lock graph |
| SQLitePCLRaw.lib.e_sqlite3/2.1.14 | Apache-2.0 | Test-only lock graph |
| SQLitePCLRaw.provider.e_sqlite3/2.1.14 | Apache-2.0 | Test-only lock graph |
| System.ClientModel/1.8.0 | MIT | App/setup graph (may include build tooling) |
| System.Composition/9.0.0 | MIT | App/setup graph (may include build tooling) |
| System.Composition.AttributedModel/9.0.0 | MIT | App/setup graph (may include build tooling) |
| System.Composition.Convention/9.0.0 | MIT | App/setup graph (may include build tooling) |
| System.Composition.Hosting/9.0.0 | MIT | App/setup graph (may include build tooling) |
| System.Composition.Runtime/9.0.0 | MIT | App/setup graph (may include build tooling) |
| System.Composition.TypedParts/9.0.0 | MIT | App/setup graph (may include build tooling) |
| System.Configuration.ConfigurationManager/10.0.16 | MIT | App/setup graph (may include build tooling) |
| System.Diagnostics.EventLog/10.0.16 | MIT | App/setup graph (may include build tooling) |
| System.IdentityModel.Tokens.Jwt/7.7.1 | MIT | App/setup graph (may include build tooling) |
| System.Memory.Data/8.0.1 | MIT | App/setup graph (may include build tooling) |
| System.Security.Cryptography.Pkcs/10.0.16 | MIT | App/setup graph (may include build tooling) |
| System.Security.Cryptography.ProtectedData/10.0.16 | MIT | App/setup graph (may include build tooling) |
| xunit/2.9.2 | Apache-2.0 | Test-only lock graph |
| xunit.abstractions/2.0.3 | https://raw.githubusercontent.com/xunit/xunit/master/license.txt | Test-only lock graph |
| xunit.analyzers/1.16.0 | Apache-2.0 | Test-only lock graph |
| xunit.assert/2.9.2 | Apache-2.0 | Test-only lock graph |
| xunit.core/2.9.2 | Apache-2.0 | Test-only lock graph |
| xunit.extensibility.core/2.9.2 | Apache-2.0 | Test-only lock graph |
| xunit.extensibility.execution/2.9.2 | Apache-2.0 | Test-only lock graph |
| xunit.runner.visualstudio/2.8.2 | Apache-2.0 | Test-only lock graph |
