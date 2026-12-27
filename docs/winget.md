# Publishing HubWarden on WinGet

Done once per release, after the GitHub release is published and its installer is attached by the release workflow.

1. On Windows, from the repository folder: `./build/winget-manifest.ps1 -Version 1.0.0`
   (reads the public release, checks the installer SHA-256 against `SHA256SUMS.txt`, writes four YAML files
   to `artifacts\winget\manifests\a\AbrielFR\HubWarden\1.0.0\`).
2. Check them: `winget validate --manifest artifacts\winget\manifests\a\AbrielFR\HubWarden\1.0.0`
   and try them: `winget install --manifest artifacts\winget\manifests\a\AbrielFR\HubWarden\1.0.0`
   (needs `winget settings --enable LocalManifestFiles` once, as administrator).
3. Fork [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), add the folder
   `manifests/a/AbrielFR/HubWarden/1.0.0/` with the four files, and open a pull request.
   Microsoft's bots validate and scan the installer; a moderator then merges it.

After that, `winget install AbrielFR.HubWarden` works, and later versions only need steps 1 to 3 with the new number.
