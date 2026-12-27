# What HubWarden does, and how to check it yourself

HubWarden asks for your trust: it reads your disk, your drivers, your installed programs and your registry,
and it can change some of them. This page lists every promise we make, where it is enforced in the code,
and how you can check it without trusting us.

## 1. Nothing about you or your PC is sent anywhere

| Promise | Where it is enforced | How to check |
| --- | --- | --- |
| No telemetry, analytics, crash reporting, account or online AI | No such code or package: see [`Directory.Packages.props`](../Directory.Packages.props) for the full list of dependencies | Search the code; watch the app with a firewall or Resource Monitor |
| Only public data is downloaded, never a list of your programs, drivers, files or paths | Whole public feeds are fetched (NVD, CISA KEV) and matched on your PC: [`src/HubWarden.Modules.Cve`](../src/HubWarden.Modules.Cve) | The download log below shows each address: fixed public files, the same for everyone |
| Every download goes through one gate with a fixed list of sites | [`NetworkPolicy.cs`](../src/HubWarden.Core/Network/NetworkPolicy.cs): offline switch, site list, every redirect checked. Tested in [`NetworkPolicyTests.cs`](../tests/HubWarden.Tests/Settings/NetworkPolicyTests.cs) | *Settings > Privacy and network* shows the same list. Each download is written to `%LOCALAPPDATA%\HubWarden\logs\downloads.log` |
| The health report you export stays with you: a file without script or link, and a version without any name of your PC, programs, devices or folders | [`HealthReport.cs`](../src/HubWarden.Presentation/Report/HealthReport.cs), tested in [`HealthReportTests.cs`](../tests/HubWarden.Tests/Report/HealthReportTests.cs) | Open the file in a text editor, or in a browser with the network off |
| Offline mode blocks every download | Same gate | Turn it on in *Settings* and try any update button |
| Nothing runs on its own | No service, scheduled task, startup entry or tray icon; checks for updates only on click | Task Manager > Startup apps, Task Scheduler, Services |

Driver updates and program updates are made by Windows itself (Windows Update Agent and winget), exactly as when you
use them from Windows Settings or a terminal. HubWarden adds nothing to their requests. Details: [PRIVACY.md](../PRIVACY.md).

## 2. No change to your system without your consent, and always a way back

| Promise | Where it is enforced |
| --- | --- |
| Every change is shown and confirmed by you first | Confirmation dialogs in each tab; nothing is changed by a scan |
| A System Restore point is created before any change, and the change is cancelled if it fails | [`IRestorePointService`](../src/HubWarden.Core/Restore/IRestorePointService.cs); the elevated commands create it first ([`ElevatedCommand.cs`](../src/HubWarden.Core/Elevation/ElevatedCommand.cs)) |
| Registry fixes are saved to a `.reg` backup that you can restore from the app | [`RegFile.cs`](../src/HubWarden.Modules.Registry/RegFile.cs), command `RestoreRegistryBackup` |
| A driver update can be rolled back | Command `RollbackDriver` (same as "Roll Back Driver" in Device Manager) |
| Files are never deleted directly: they go to the Recycle Bin | Storage tab |
| The Recycle Bin is emptied only if you ask for it and confirm each time | Clean-up in the Storage tab, [`CleanupViewModel.cs`](../src/HubWarden.Presentation/Disk/CleanupViewModel.cs) |
| The clean-up only touches a closed list of folders, never browser data | [`CleanupCatalog.cs`](../src/HubWarden.Modules.Disk/Cleanup/CleanupCatalog.cs) |
| Tidy-up never replaces a file, never copies to another drive, and writes each move to the disk before doing it, so it can be undone | [`TidyRunner.cs`](../src/HubWarden.Modules.Disk/Tidy/TidyRunner.cs), list of moves in `%LOCALAPPDATA%\HubWarden\tidy` |
| The content of a document is read only after your consent, by a separate process with no network, no access to your files and no right to start anything. The text is never saved or logged. OCR of scans is an option, done by Windows itself on the PC | [`SandboxedProcess.cs`](../src/HubWarden.Platform/SandboxedProcess.cs), [`HubWarden.Reader`](../src/HubWarden.Reader); its walls are tested on each change in [`SandboxedProcessTests.cs`](../tests/HubWarden.Windows.Tests/SandboxedProcessTests.cs). Windows keeps an empty folder for this process in `%LOCALAPPDATA%\Packages\hubwarden.reader` |
| Full uninstall | Windows Settings > Apps > HubWarden > Uninstall. Your data stays in `%LOCALAPPDATA%\HubWarden` until you delete that folder |

## 3. Least privilege

- The window always runs with standard user rights.
- Admin work goes through a small helper, `HubWarden.Elevated.exe`, started through the Windows UAC prompt. It only knows
  the fixed list of commands in [`ElevatedCommand.cs`](../src/HubWarden.Core/Elevation/ElevatedCommand.cs), checks every
  argument, never runs a command line, path or script sent by the window, and returns an exit code only.
  Tested in [`HelperArgumentsTests.cs`](../tests/HubWarden.Tests/HelperArgumentsTests.cs).
- The program is installed for all users in Program Files, so only administrators can replace its files.

## 4. What HubWarden is not

- **Not a hacking or penetration-testing tool.** The Vulnerabilities tab works like Windows Update or winget: it reads the
  version of the programs installed on your own PC and compares it with public security advisories, to tell you which
  update fixes a known flaw. It never probes a network or another computer, contains no exploit code, and does not try
  to get around any Windows protection.
- **Not an "optimizer" that promises speed.** No fake alerts, no scare counters, no paid "full version". The Registry tab
  focuses on leftovers that matter for security (startup entries, services, drivers pointing to missing files), and
  alerts are filtered to avoid false positives.
- **Not a tool that changes your security settings for you.** The Security tab reads the state of the Windows protections
  without administrator rights, explains them and opens the right Windows screen. You make the change yourself.
- **No ads, no bundled software, no data sale.** HubWarden is free software under the GPL-3.0 licence.

## 5. How the releases are built

- Every release is built by the public [Release workflow](../.github/workflows/release.yml) on GitHub Actions, from a tag
  of this repository. Nobody uploads a binary built on a personal PC.
- Every installer comes with `SHA256SUMS.txt`.
- The code is checked on every change by the test suite, CodeQL, Dependabot and NuGet audit (the build fails on a
  vulnerable package). GitHub Actions are pinned to an exact version (SHA).
- Code signing: see the [code signing policy](../README.md#code-signing-policy).

## 6. How the code is written

HubWarden is developed by one maintainer, [Abriel-FR](https://github.com/Abriel-FR), with the help of an AI coding
assistant (Claude, by Anthropic). The assistant only works inside this repository, through pull requests; it has no
access to users' PCs or data. Every change goes through a pull request with the full test suite and CodeQL, and the
maintainer decides what is merged and released. Rules for the assistant are public in [`CLAUDE.md`](../CLAUDE.md).

Found something that does not match this page? Please open an issue, or report it privately: [SECURITY.md](../SECURITY.md).
