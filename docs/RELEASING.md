# Releasing

1. Tag and push: `git tag v1.4.0 && git push origin v1.4.0` (or create the tag from a new GitHub release).
2. The version comes from the tag: installer name, binaries, Settings > About and the update check. The build fails if they differ.
3. The **Release** workflow builds, signs and creates a **draft** release. Review it, then publish.

## Code signing (SignPath Foundation)

Signing is skipped until these exist in the repository settings:

- Variable `SIGNPATH_ORGANIZATION_ID` (Settings → Secrets and variables → Actions → Variables)
- Secret `SIGNPATH_API_TOKEN`

SignPath project: slug `hubwarden`, signing policy `release-signing`, two artifact configurations:

- `binaries`: zip of the publish folder, sign `HubWarden.exe`, `HubWarden.Elevated.exe` and `HubWarden*.dll` (Authenticode).
- `installer`: zip containing `HubWarden-Setup-*.exe` (Authenticode).

Signing policy `release-signing`: manual approval by an approver, origin verification on (GitHub repository, `refs/tags/v*`),
and metadata restrictions: product name `HubWarden`, product version equal to the tag version.

SignPath Foundation conditions (https://signpath.org/terms), checked before applying:

- Public repository, OSI license (GPL-3.0), no proprietary component, already released (unsigned v0.1.0 is enough).
- Multi-factor authentication on GitHub and SignPath for every team member.
- "Code signing policy" and privacy statement in README (home page) and linked from every release.
- Installer has an uninstaller; system changes are confirmed and preceded by a restore point.

Applied in December 2026; declined for lack of public visibility (stars, forks, contributors, external articles or
discussions), with an invitation to reapply later. Reapply at https://signpath.org/apply. Besides the conditions above, SignPath judges the project's reputation: independent
evidence of use (reviews, articles, community discussions, WinGet listing, downloads, stars). Stars alone are not enough.

After acceptance:

1. Create the SignPath project and policy described above; import the artifact configurations.
2. Add the variable and the secret listed at the top of this section.
3. Update the "Code signing policy" section of the README (status: signed) and the release body.
4. Next tag: the Release workflow submits both signing requests; the approver approves them in SignPath.

## SmartScreen (while releases are unsigned)

After each release is published, submit the installer to Microsoft so that SmartScreen and Defender learn it sooner
(free, takes 5 minutes, needs a Microsoft account):

1. Download `HubWarden-Setup-x.y.z-x64.exe` from the release.
2. Go to https://www.microsoft.com/wdsi/filesubmission and choose **Software developer** (sign in with a Microsoft account).
3. Product: *Microsoft Defender SmartScreen*. Select the file. Answer: *Incorrectly detected as malware/malicious*
   (or *I believe this file should not be detected* depending on the form wording).
4. Comment: `Open source (GPL-3.0) Windows maintenance app, built by GitHub Actions from https://github.com/Abriel-FR/HubWarden, release vX.Y.Z. SHA-256: <hash>. Unsigned (open source, single maintainer).`
5. Keep the submission ID. Microsoft answers by e-mail, usually within a few days.

Only the file and the comment are sent: no user data (it is our own installer).

## VirusTotal (every release)

The release notes link to the VirusTotal report of the installer's SHA-256. The report exists only once the file has
been scanned, so right after publishing:

1. Upload `HubWarden-Setup-x.y.z-x64.exe` at https://www.virustotal.com (the file is already public on GitHub).
2. Check the result (expected 0 detections). If a major vendor flags it, send that vendor a false-positive report.
3. A day later, click **Reanalyze** if some engines timed out (large file).

## WinGet

After the release is published, see [winget.md](winget.md).
