# Privacy policy

HubWarden works **entirely on your computer**. It has no telemetry, no analytics, no crash reporting, no account and no online AI.

## What HubWarden sends over the network

Nothing about you or your PC. This program will not transfer any information to other networked systems unless
specifically requested by the user.

Network access happens only when you ask for it (a button you click), and only to
**download public data**, which is then compared with your PC locally:

| Purpose | Source | What is downloaded |
| --- | --- | --- |
| Vulnerabilities ("Check for vulnerabilities" in the Vulnerabilities tab) | NVD (`nvd.nist.gov`), CISA (`www.cisa.gov`) | The full public CVE feeds and the full list of actively exploited flaws. Each request names a fixed public file (e.g. the feed for one year), never a product you have. Downloads are checked against NVD's published SHA-256 before use. Matching with your programs happens on your PC. |
| Driver updates ("Check for updates" in the Drivers tab) | Windows Update, through Windows itself | Driver offers. The request is made by the Windows Update Agent built into Windows, exactly as in Settings > Windows Update (Windows sends the hardware IDs it needs to find matching drivers). HubWarden adds nothing to it. |
| Program update ("Update with winget" in the Vulnerabilities tab, after you confirm) | winget, the package manager built into Windows, official `winget` source only | winget downloads its whole catalogue index and finds the program on your PC, then downloads the installer from the address in the reviewed catalogue entry and checks its SHA-256. The Microsoft Store source, which sends searches, is never used. Like other Windows components, winget may report usage events to Microsoft according to your Windows diagnostic data settings (winget's own `telemetry.disable` setting turns this off). |
| New HubWarden version ("Check now" in Settings; never automatic) | GitHub (`api.github.com`, and `github.com` / `release-assets.githubusercontent.com` for the installer you choose to download) | The public list of HubWarden releases, the same for everyone. The installer is downloaded only when you click "Download and verify", and checked against the SHA-256 that GitHub publishes for it before it can run. |

Like any download, these servers see a standard web request (your IP address and a generic user agent).
Their own privacy policies apply to that request. HubWarden adds no identifier, no list of software, drivers, files or paths.

In *Settings > Privacy and network*, an **Offline mode** blocks every download, and the list of sites HubWarden may
contact is shown. That list is the one enforced in the code: any other site, including after a redirect, is refused.
Each download is written to `%LOCALAPPDATA%\HubWarden\logs\downloads.log` (address without query string), on this PC only.

How to check all this yourself: [docs/TRANSPARENCY.md](docs/TRANSPARENCY.md).

## What stays on your computer

Scan results, settings and logs are stored only in `%LOCALAPPDATA%\HubWarden`. The activity journal (`logs` folder, one file per day, kept 7 days) records what ran (a line before each action and one after), how long it took, counts and errors: no file names, paths or program names. `logs\session.lock` lists the actions in progress, so that after a sudden stop (for example an antivirus quarantine) HubWarden can tell you what was interrupted; it is deleted when HubWarden closes normally. Flaws you mark "Not relevant for me" are kept in `dismissed-flaws.txt` (CVE id and program name), on this PC only. To be able to undo a tidy-up, the names and folders of the files it moved are kept in the `tidy` folder (last 50 tidy-ups), on this PC only. If you ask the tidy-up to read the content of your documents, their text is read in memory by an isolated process without network or file access, and is never saved, logged or sent. Uninstalling HubWarden removes the program;
you can delete that folder to remove all its data.

## Changes to your system

HubWarden only changes your system when you confirm an action, and creates a System Restore point first.
