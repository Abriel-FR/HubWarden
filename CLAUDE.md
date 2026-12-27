# HubWarden: notes for Claude

Windows 11 maintenance app. C# / .NET 10 / WinUI 3 (unpackaged), MVVM, GPL-3.0. UI in English and French (see Languages).
Client and discussions are in French; code, comments and commits in English.

## Layout
- `src/HubWarden.Core`: contracts only (net10.0). `IFeatureModule`, scan models, elevation and restore point interfaces.
- `src/HubWarden.Modules.<Tab>`: one project per tab (Registry, Disk, Drivers, Cve, Security). Logic only, implements `IFeatureModule`.
  Security is read-only: `SecurityRules` (Core) judges the facts of `SecurityFactsReader` (Platform); Windows screens open only through the fixed list of `WindowsScreen`.
- `src/HubWarden.Presentation`: view models (CommunityToolkit.Mvvm, manual properties, no WinUI types).
- `src/HubWarden.Platform`: Windows services used by the UI (`ElevationService`, `RestorePointService`).
- `src/HubWarden.Elevated`: NativeAOT helper run through UAC. Closed command list (`ElevatedCommand`), exit codes only.
- `src/HubWarden.Reader`: NativeAOT reader of untrusted documents, one AppContainer process per file (`SandboxedProcess` in Platform): bytes in, text out, no file or network access. Never log or store the text.
- `src/HubWarden.App`: WinUI shell (`MainWindow` + `Controls/NavRail`), `Views/`. Generic `ModulePage` until a tab gets its own page.
- `tests/HubWarden.Tests`: xUnit v3 on Microsoft.Testing.Platform, runs on Linux too.
- `tests/HubWarden.Windows.Tests`: the document reader and its sandbox, needs Windows (CI).

## Rules
- LOCAL ONLY (client requirement): no telemetry, analytics, crash reporting or any data about the user's PC sent anywhere. Logs stay on disk (`%LOCALAPPDATA%\HubWarden`).
  Downloads from official sources are allowed, but never send installed software, drivers, paths or IDs in requests:
  fetch whole public feeds (e.g. CVE/NVD/KEV data sets) and match locally. Windows Update driver lookups go through the OS (WUA).
  Every HttpClient uses `NetworkPolicy.CreateHandler()` (Offline mode, site allowlist, local download log): a new site = a new `NetworkPolicy.Domains` entry.
- UI never elevated. New admin action = new `ElevatedCommand` value + handler in the helper + test in `HelperArgumentsTests`.
- Any system change: call `IRestorePointService.CreateAsync` first and stop on failure. An elevated command
  that changes the system may instead create the restore point itself first (one UAC prompt), e.g. `InstallDriverUpdates`.
- No background process/service. No reflection/plugin loading: register modules in `App.xaml.cs`.
- Package versions only in `Directory.Packages.props`. Warnings are errors. NuGet audit fails on vulnerable packages.
- Pin GitHub Actions by SHA.
- UI: follow `docs/design.md`; use the `Hw*` brushes from `Themes/HubWardenTheme.xaml`, no hard-coded colours in views.

## Commands
- Tests (any OS): `dotnet test --project tests/HubWarden.Tests`
- Libraries build on Linux (`EnableWindowsTargeting`); the WinUI app and AOT helper build on Windows only (CI).
- Package: `./build/publish.ps1 -Arch x64` then `ISCC installer\hubwarden.iss`.

## Working efficiently
- One sprint per thread, one PR per story. Touch only the module of the current tab plus its view.
- Read this file and the module folder; avoid scanning the whole repo.

## Languages
- Every interface text goes through `L10n`: `T("Text {0}", value)` or `N(count, "{0} file", "{0} files")` in C#, `{app:T Text='...'}` in XAML (write ’ for an apostrophe). Literals only, so `TranslationTests` can find them.
- French lives in `src/HubWarden.Presentation/Languages/fr.<area>.json` (English text → French). A text without French fails the tests.
- Logs, restore point names and the elevated helper stay in English. Never compare a displayed text in code: use an id or an enum.
