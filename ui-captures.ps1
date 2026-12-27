$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L,T,Ri,B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int he, bool r);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
'@
[void][W]::SetProcessDPIAware()
$data = Join-Path $env:LOCALAPPDATA 'HubWarden'; mkdir $data -Force | Out-Null
Set-Content "$data/settings.json" '{"Language":"French"}' -Encoding ascii
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class D {
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct M { [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string n; public short sv,dv,size,extra; public int fields,x,y,o,fo; public short c,du,yr,tt,co; [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string f; public short lp; public int bpp,w,h,fl,fr,a,b,c1,d,e,g,h1,i; }
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int ChangeDisplaySettingsW(ref M m, int f);
}
'@
$m = New-Object D+M; $m.size = [System.Runtime.InteropServices.Marshal]::SizeOf($m); $m.fields = 0x180000; $m.w = 1920; $m.h = 1080
Write-Host "display $([D]::ChangeDisplaySettingsW([ref]$m, 0))"
$p = Start-Process artifacts/publish/x64/HubWarden.exe -PassThru; Start-Sleep 12
$p.Refresh(); $h = $p.MainWindowHandle
[void][W]::MoveWindow($h, 0, 0, 1440, 900, $true); Start-Sleep 2
$A = [System.Windows.Automation.AutomationElement]; $root = $A::FromHandle($h)
function Find($name, [int]$tries = 20) {
  for ($i = 0; $i -lt $tries; $i++) {
    $c = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)
    $all = $root.FindAll('Descendants', $c)
    foreach ($e in $all) { if (-not $e.Current.IsOffscreen) { return $e } }
    Start-Sleep -Milliseconds 500
  }
  Write-Host "NOT FOUND: $name"; return $null
}
function Go($name) {
  $e = Find $name; if (-not $e) { return }
  $w = [System.Windows.Automation.TreeWalker]::ControlViewWalker
  while ($e) {
    foreach ($pat in [System.Windows.Automation.InvokePattern]::Pattern, [System.Windows.Automation.SelectionItemPattern]::Pattern, [System.Windows.Automation.TogglePattern]::Pattern) {
      $o = $null
      if ($e.TryGetCurrentPattern($pat, [ref]$o)) {
        if ($pat -eq [System.Windows.Automation.InvokePattern]::Pattern) { $o.Invoke() } elseif ($pat -eq [System.Windows.Automation.TogglePattern]::Pattern) { $o.Toggle() } else { $o.Select() }
        Start-Sleep 1; return
      }
    }
    $e = $w.GetParent($e)
  }
}
function Shot($name) {
  $r = New-Object W+R; [void][W]::GetWindowRect($h, [ref]$r)
  $b = New-Object System.Drawing.Bitmap ($r.Ri - $r.L), ($r.B - $r.T)
  $g = [System.Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [void][W]::PrintWindow($h, $dc, 2); $g.ReleaseHdc($dc)
  $m = New-Object IO.MemoryStream; $enc = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
  $ep = New-Object System.Drawing.Imaging.EncoderParameters 1; $ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), 85L
  $b.Save($m, $enc, $ep); $t = [Convert]::ToBase64String($m.ToArray())
  Write-Host "BEGIN-IMG $name"; for ($i = 0; $i -lt $t.Length; $i += 4000) { Write-Host $t.Substring($i, [Math]::Min(4000, $t.Length - $i)) }; Write-Host "END-IMG"
}
try {
  Start-Sleep 60; Shot '01-accueil'
  Go 'Stockage'; Start-Sleep 2; Go 'Analyser'; Start-Sleep 45; Shot '02-stockage'
  Go 'Nettoyage'; Start-Sleep 5; Shot '03-nettoyage'; Go 'Rangement'; Start-Sleep 3; Shot '04-rangement'
  Go 'Pilotes'; Start-Sleep 8; Shot '05-pilotes'
  Go ([string][char]0x56 + 'uln' + [char]0xE9 + 'rabilit' + [char]0xE9 + 's'); Start-Sleep 6; Shot '06-failles'
  Go 'Registre'; Start-Sleep 8; Shot '07-registre'
  Go 'Aide'; Start-Sleep 2; Shot '08-aide'
  Go ('Param' + [char]0xE8 + 'tres'); Start-Sleep 2; Shot '09-reglages'; Go 'Clair'; Start-Sleep 2; Shot '10-reglages-clair'
  Go 'Accueil'; Start-Sleep 2; Shot '11-accueil-clair'
  Go 'Stockage'; Start-Sleep 2; Go 'Espace'; Start-Sleep 1; Shot '12-stockage-clair'
  [void][W]::MoveWindow($h, 0, 0, 1000, 720, $true); Go 'Accueil'; Start-Sleep 2; Shot '13-accueil-petit'
} finally {
  Get-ChildItem $data -Recurse -File | Where-Object Extension -in '.log', '.txt' | ForEach-Object { "--- $($_.Name)"; Get-Content $_.FullName -Tail 40 }
  Get-ChildItem "$env:LOCALAPPDATA\Packages" -Filter 'hubwarden*' | Select-Object -Expand FullName
}
