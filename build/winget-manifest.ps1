<#
.SYNOPSIS
  Writes the WinGet manifests of a published HubWarden release, ready to submit to microsoft/winget-pkgs.
.DESCRIPTION
  Reads the public release on GitHub (no account needed), takes the installer address and the SHA-256
  that GitHub publishes for it, checks them against SHA256SUMS.txt, then writes the four manifest files to
  artifacts\winget\manifests\a\AbrielFR\HubWarden\<version>\.
.EXAMPLE
  ./build/winget-manifest.ps1 -Version 1.0.0
#>
param(
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version
)
$ErrorActionPreference = 'Stop'
$repo = 'Abriel-FR/HubWarden'
$id = 'AbrielFR.HubWarden'
$headers = @{ 'User-Agent' = 'HubWarden'; Accept = 'application/vnd.github+json' }

$release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/tags/v$Version" -Headers $headers
if ($release.draft) { throw "v$Version is still a draft: publish it first." }
$name = "HubWarden-Setup-$Version-x64.exe"
$asset = $release.assets | Where-Object name -eq $name
if (-not $asset) { throw "$name is not attached to v$Version yet (the release workflow adds it)." }
if ($asset.digest -notmatch '^sha256:([0-9a-f]{64})$') { throw "No SHA-256 digest published for $name." }
$sha = $Matches[1].ToUpperInvariant()

# Cross-check with the SHA256SUMS.txt made by the release workflow.
$sums = Invoke-RestMethod ($release.assets | Where-Object name -eq 'SHA256SUMS.txt').browser_download_url -Headers $headers
if ($sums -notmatch "(?im)^$($sha.ToLowerInvariant())\s+$([regex]::Escape($name))\r?$") { throw "SHA256SUMS.txt does not match GitHub's digest." }

$date = ([datetime]$release.published_at).ToString('yyyy-MM-dd')
$out = Join-Path $PSScriptRoot "..\artifacts\winget\manifests\a\AbrielFR\HubWarden\$Version"
New-Item -ItemType Directory -Force $out | Out-Null
$schema = '1.28.0'

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $schema
"@ | Set-Content -Encoding utf8NoBOM (Join-Path $out "$id.yaml")

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
MinimumOSVersion: 10.0.22000.0
InstallerType: inno
Scope: machine
ElevationRequirement: elevatesSelf
UpgradeBehavior: install
ProductCode: '{6F1D2B7A-3C4E-4B8F-9A1D-B17C5E0A9F42}_is1'
ReleaseDate: $date
Installers:
- Architecture: x64
  InstallerUrl: $($asset.browser_download_url)
  InstallerSha256: $sha
ManifestType: installer
ManifestVersion: $schema
"@ | Set-Content -Encoding utf8NoBOM (Join-Path $out "$id.installer.yaml")

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: en-US
Publisher: HubWarden contributors
PublisherUrl: https://github.com/$repo
PublisherSupportUrl: https://github.com/$repo/issues
PrivacyUrl: https://github.com/$repo/blob/main/PRIVACY.md
PackageName: HubWarden
PackageUrl: https://github.com/$repo
License: GPL-3.0-or-later
LicenseUrl: https://github.com/$repo/blob/main/LICENSE
Moniker: hubwarden
ShortDescription: The health center of your Windows 11 PC, 100% local.
Description: HubWarden shows what takes up space, outdated drivers, installed programs with a publicly known security flaw, orphaned registry entries and the state of twelve Windows protections. Everything runs on your PC. It only downloads public data and never sends anything about you. No telemetry, no account, no background process.
Tags:
- cve
- disk-usage
- drivers
- maintenance
- open-source
- privacy
- registry
- security
- windows-11
ReleaseNotesUrl: $($release.html_url)
ManifestType: defaultLocale
ManifestVersion: $schema
"@ | Set-Content -Encoding utf8NoBOM (Join-Path $out "$id.locale.en-US.yaml")

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.locale.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: fr-FR
ShortDescription: Le centre de santé de votre PC Windows 11, 100 % local.
Description: HubWarden montre ce qui prend de la place, les pilotes anciens, les programmes installés qui ont une faille de sécurité connue, les entrées de registre orphelines et l'état de douze protections de Windows. Tout se passe sur votre PC. L'application télécharge seulement des données publiques et n'envoie jamais rien sur vous. Pas de télémétrie, pas de compte, rien en arrière-plan.
ManifestType: locale
ManifestVersion: $schema
"@ | Set-Content -Encoding utf8NoBOM (Join-Path $out "$id.locale.fr-FR.yaml")

Write-Host "Manifests written to $out"
Write-Host "Check them with: winget validate --manifest `"$out`""
