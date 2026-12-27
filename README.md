<p align="center">
  <img src="docs/logo/hubwarden-512.png" alt="HubWarden logo" width="128" height="128">
</p>

<h1 align="center">HubWarden</h1>

<p align="center">
  <strong>The health center of your Windows 11 PC. 100% local.</strong><br>
  Storage, drivers, known security flaws and Windows protections in one clean app, without sending anything about you anywhere.
</p>

<p align="center">
  <a href="../../releases"><img alt="Latest release" src="https://img.shields.io/github/v/release/Abriel-FR/HubWarden?include_prereleases&label=release"></a>
  <a href="../../actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/Abriel-FR/HubWarden/ci.yml?branch=main&label=build"></a>
  <a href="LICENSE"><img alt="License: GPL-3.0" src="https://img.shields.io/badge/license-GPL--3.0-blue"></a>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4">
  <img alt="No telemetry" src="https://img.shields.io/badge/telemetry-none-3DDC97">
</p>

> **Version 2.0 brings a new interface**: a health ring wired to the chip of your PC, and a **Security** tab that explains twelve Windows protections.
> Releases are **not code-signed yet** (see [Code signing](#code-signing-policy)): check the SHA-256 before installing.

<p align="center">
  <img src="docs/screenshots/home.png" alt="HubWarden home page: overall health score on a chip, wired to a ring of five areas, with the best actions on the right" width="900"><br>
  <sub>The real app, filled with sample data.</sub>
</p>

---

## Why HubWarden?

- **Nothing leaves your PC.** No telemetry, no analytics, no account, no online AI. HubWarden only *downloads* public
  data (vulnerability lists, Windows Update offers) and compares it with your PC **locally**.
  It never sends the name of a program, a driver, a file or a path. [Read the privacy policy](PRIVACY.md).
- **Works offline.** One switch in *Settings* blocks every download. The list of sites HubWarden may contact is shown
  in the app, enforced in the code, and every download is written to a local log.
- **Safe by design.** The app always runs with standard user rights. Admin actions go through a tiny helper that only
  knows a fixed list of commands, and a **System Restore point** is created before any change.
- **No background process.** Nothing runs when you don't use it: no service, no tray icon, no "always on" scanner.
- **Precise, not alarming.** Security alerts focus on flaws that really affect programs you have, with the version
  that fixes them. False positives are hunted down: precision over volume.
- **Free and open source** (GPL-3.0). Every line can be read and checked.

## Features

> The images are screenshots of the real app, filled with **sample data**.

### 🏠 Home dashboard

A global **health score out of 100** on a chip, wired to a ring of five areas: Storage, Drivers, Vulnerabilities,
Registry and Security. Next to it, the three actions that
would raise the score most. Below, live CPU / GPU load, the latest flaws and the largest folders.
The score only counts sure findings.

The colours mean the same thing on every tab: **green** is fine, **yellow** is worth a look, **red** needs action,
**grey** is unknown or nothing to do.

<img src="docs/screenshots/home-light.png" alt="Home page in the light theme" width="800">

**Health report**: export the results as one HTML page to print or keep, with a version to share that leaves out the
name of the PC, programs, devices and folders.

### 💽 Storage

See at a glance what takes up space, in the spirit of WizTree / WinDirStat.

<img src="docs/screenshots/storage.png" alt="Storage tab: drive cards with their health, folder tree and treemap colored by file type" width="800">

- Drive cards with used space (green, yellow from 75 %, red above 90 %).
- **Drive health** (SMART) on each card: state, temperature and wear, when the drive reports them.
- Scan a whole drive or a single folder (a full `C:` of ~300 GB is scanned in about a minute, without admin rights).
- Sortable folder tree that expands on demand, with size, share of the parent, file count and last change.
- **Treemap** colored by file type (videos, images, archives, programs...). The largest files carry their name. Hover to see a path, click to find it in the tree.
- Right-click: open in Explorer, copy the path, send to the **Recycle Bin** (never a permanent delete; system and
  program folders are protected).
- **Analyze this folder** on any line to zoom in, and *Up one level* to come back.
- Space split by file type under the treemap, and adjustable tree / treemap layout (remembered).
- **Export to CSV** (protected against spreadsheet formula injection).
- **Duplicate files finder**: compares sizes, then content hashes, and lets you recycle the extra copies.
- **Clean-up**: old temporary files, crash reports and graphics caches, by type. You tick what you accept, and it goes to the
  Recycle Bin. No admin rights, and browser data is never touched.
- **Tidy up**: suggests where the files of Downloads and the Desktop could go: papers of everyday life, pictures, music... (`Invoices\EDF\2026`, `Photos\2026\2026-08`...). You
  accept or refuse each file, nothing is replaced, and every tidy-up can be undone, even later.
  If a name says too little, it can read the start of the document, on your PC, in an isolated process. OCR for scans is an option.

### 🔌 Drivers

<img src="docs/screenshots/drivers.png" alt="Drivers tab: installed drivers, with the updates offered by Windows Update in red" width="800">

- Lists every device and its driver: publisher, version, date, INF file, hardware ID, device status.
- Counters that filter the list: up to date, updates available, old drivers (over 5 years without update), devices with a problem.
- **Check for updates through Windows Update**, the official source, exactly like *Settings > Windows Update*.
- Install the updates you choose, after a restore point, with a single UAC prompt.
- **Roll back** a driver to its previous version, with a restore point first.
- For old drivers Windows Update no longer covers: a link to the maker's official site.

### 🛡️ Vulnerabilities (CVE)

HubWarden's signature feature: know whether a program you have installed has a **known security flaw**, and how to fix it.

<img src="docs/screenshots/vulnerabilities.png" alt="Vulnerabilities tab: installed programs with known flaws, one of them actively exploited, and the version that fixes it" width="800">

- Lists installed programs (for all users and the current user).
- Downloads the full public feeds from **NVD** and the list of flaws **actively exploited** in the wild (**CISA KEV**),
  checks their SHA-256, and stores them in a local database. Matching happens on your PC.
- Separates **sure flaws** (your exact version is affected) from **possible matches to check**, and explains *why*
  each program matched.
- A colored stripe on each program line shows the highest severity at a glance.
- Shows the severity, whether the flaw is exploited in the wild, and the **version that fixes it**.
- **Update with winget** in one click (official winget source only, restore point first), or a link to the publisher's website.
- **"Not relevant for me"**: hide an alert you have reviewed (kept locally, can be undone).

### 🧹 Registry

A **security clean-up** rather than a cosmetic one: find leftovers that widen the attack surface.

- Finds startup entries, services, drivers, COM objects and shell extensions pointing to programs that no longer exist,
  plus persistence points to review (debugger hijacks, AppInit DLLs, Winlogon).
- Red marks the entries to handle first: the missing file is in a folder where malware could put its own.
- Only sure orphans are pre-selected; services, drivers and persistence entries are never selected for you.
  Each entry explains **why it matters**.
- Before any removal: a System Restore point, then a `.reg` backup, all with a single UAC prompt.
- **Restore** any backup later from the app.

### 🔒 Security

Twelve Windows protections in one place, in plain words: what each one is, why it matters, and what to know before you change it.

<img src="docs/screenshots/security.png" alt="Security tab: twelve Windows protections grouped by startup, protection and exposure, with the Secure Boot details" width="800">

- **Startup**: Secure Boot and its 2023 certificates, TPM chip, encryption of the Windows drive.
- **Protection**: antivirus, firewall, User Account Control, memory integrity, ransomware protection.
- **Exposure**: automatic updates, Remote Desktop, old SMBv1 file sharing, account used every day.
- **Read-only**: HubWarden changes nothing here. A button opens the right Windows screen.
- **Secure Boot guide**, step by step and printable. It first checks how your PC starts, and advises against it when Windows
  would no longer start.
- Optional protections never lower the score, and a value Windows does not give is shown as unknown, never as an alert.

### ⚙️ Settings and help

- Settings grouped by section: language (English, French), theme (System, Light, Dark), **offline mode**, the list of sites HubWarden may
  contact, download log, security databases (size, date, *Update now*, reset), registry backups, logs, reset all.
- **Check for a new HubWarden version** on demand only (never automatic); the download is verified by its SHA-256.
- Built-in **Help** page that works offline.

### Also included

- Local activity journal (`%LOCALAPPDATA%\HubWarden\logs`, 7 days): what ran and how long it took, without file or
  program names.
- Installer that lets you choose the install folder and locks its permissions when you leave *Program Files*.

## Roadmap

| Sprint | Content | Status |
| --- | --- | --- |
| 1 | Foundation: app shell, UAC helper, restore points, installer, CI | ✅ Done |
| 2 | Disk usage tab | ✅ Done |
| 3 | Drivers tab | ✅ Done |
| 4 | Vulnerabilities tab | ✅ Done |
| 5 | Registry tab + home dashboard with health score | ✅ Done |
| 6 | Polish: disk tab upgrades, CSV export, driver roll back, update check, version 1.0 | ✅ Done |
| 7 | Settings in sections, offline mode and site list, built-in help | ✅ Done |
| 8 | Drive health (SMART) | ✅ Done |
| 9 | Clean-up of temporary files | ✅ Done |
| 10 | Interface in English and French | ✅ Done |
| 11 | Exportable health report | ✅ Done |
| 12 | Tidy up: suggestions for personal files, every move can be undone | ✅ Done |
| 13 | Tidy up: reading of documents and OCR, fully local, and your own rules | ✅ Done |
| 14 | New interface, version 2.0 | ✅ Done |
| 15 | Security tab: twelve Windows protections and a Secure Boot guide | ✅ Done |

Coming next (subject to change):

- WinGet package. (No Scoop package: Scoop installs into the user profile, where a program without administrator rights could
  replace the elevated helper.)
- **Scheduled analysis** and an *Ignored items* list shared by all tabs.
- Being studied: French security news (CERT-FR).
- Later: code signing (new SignPath Foundation application once the project is better known).

## Install

1. Download `HubWarden-Setup-x.y.z-x64.exe` from the [Releases](../../releases) page.
2. Check its SHA-256 against `SHA256SUMS.txt` (PowerShell: `Get-FileHash .\HubWarden-Setup-*.exe`). The release notes
   also link to the VirusTotal report of that exact file (dozens of antivirus engines).
3. Run the installer. It proposes `C:\Program Files\HubWarden` (recommended). You can choose another folder on a local
   drive; Setup then restricts its permissions so that only administrators can change the files.

Requires Windows 11 (x64).

### "Windows protected your PC"?

HubWarden is not code-signed yet (see [Code signing policy](#code-signing-policy)), so Microsoft Defender SmartScreen
may show this blue window for a new version. It means "not yet known", not "dangerous". Once you have checked the
SHA-256 (step 2), click **More info**, check that the file name is `HubWarden-Setup-...-x64.exe`, then **Run anyway**.
If the SHA-256 does not match, do not run it, and please [open an issue](../../issues).

Each release is also sent to Microsoft for analysis as a legitimate program, which helps SmartScreen recognise it sooner.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user.
When you start an update of public data (vulnerability lists, driver updates, new HubWarden version), HubWarden only
*downloads* public files: it never sends your installed software, drivers, files, paths or any identifier.
No telemetry, no account, no analytics. Details: [PRIVACY.md](PRIVACY.md). Every promise, where it is enforced in
the code and how to check it yourself: [docs/TRANSPARENCY.md](docs/TRANSPARENCY.md).

## Security

The interface always runs with standard user rights. Actions that need administrator rights go through a small
NativeAOT helper (`HubWarden.Elevated.exe`) that accepts only a fixed list of commands and returns exit codes only.
The code is checked by CodeQL, dependencies by Dependabot and NuGet audit, and GitHub Actions are pinned by SHA.

Found a vulnerability? Please report it privately: see [SECURITY.md](SECURITY.md).

## Build from source

Requirements: Windows 11, [.NET 10 SDK](https://dotnet.microsoft.com/download), Visual Studio 2026 with the
"Windows application development" workload (for the WinUI app and the native helper).

```powershell
dotnet test --project tests/HubWarden.Tests
./build/publish.ps1 -Arch x64      # output: artifacts/publish/x64
```

Tech stack: C# / .NET 10, WinUI 3, MVVM (CommunityToolkit.Mvvm), SQLite, Inno Setup, GitHub Actions.
One project per tab (`src/HubWarden.Modules.*`), tests with xUnit v3 (they also run on Linux).

## Code signing policy

**Current status: releases are not code-signed.** Windows SmartScreen may warn you. Check the installer against
`SHA256SUMS.txt`. We applied in December 2026 for free code signing from the [SignPath Foundation](https://signpath.org/). The
application was **declined for now**: the Foundation requires more public visibility than this young project has yet.
We will apply again once HubWarden is better known. HubWarden is **not** signed today.
Meanwhile each installer is checked on VirusTotal (link in the release notes).

If accepted, signed releases will carry this mention:
Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

Rules for signed releases:

- Only binaries built by the public [Release workflow](.github/workflows/release.yml) from a tag of this repository are
  signed: the app, its elevated helper and the installer. No third-party binary is signed with the HubWarden certificate.
- Every signing request is approved manually by an approver.
- Product name and version are checked for each signed file.

Team roles:

- Committers and reviewers: [Abriel-FR](https://github.com/Abriel-FR)
- Approvers: [Abriel-FR](https://github.com/Abriel-FR)

The maintainer writes the code with the help of an AI coding assistant (Claude). Every change goes through a pull request
with the full test suite and CodeQL, and the maintainer decides what is merged and released. External contributions are
reviewed by a committer before they are merged. Details: [How the code is written](docs/TRANSPARENCY.md#6-how-the-code-is-written).

Privacy: this program will not transfer any information to other networked systems unless specifically requested by the
user. See the [privacy policy](PRIVACY.md) and [what HubWarden does, and how to check it yourself](docs/TRANSPARENCY.md).

## License

[GNU GPL v3.0 or later](LICENSE). HubWarden is not affiliated with Microsoft, NIST or CISA.
