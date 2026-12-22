Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
}
'@
$A=[System.Windows.Automation.AutomationElement]; $PC=[System.Windows.Automation.PropertyCondition]; $D=[System.Windows.Automation.TreeScope]::Descendants
function Find($root,$name){ for($i=0;$i -lt 20;$i++){ $e=$root.FindFirst($D,(New-Object $PC($A::NameProperty,$name))); if($e){return $e}; Start-Sleep -Milliseconds 500 }; Write-Host "NOT FOUND $name"; $null }
function Act($e){ if(!$e){return}
  $o=$null
  if($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern,[ref]$o)){$o.Select()}
  elseif($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern,[ref]$o)){$o.Invoke()} else {Write-Host 'no pattern'} }
function Shot($h,$w,$t,$name){
  [void][W]::SetWindowPos($h,[IntPtr]::Zero,0,0,$w,$t,0x0010); Start-Sleep 2
  $b=New-Object System.Drawing.Bitmap $w,$t; $g=[System.Drawing.Graphics]::FromImage($b); $dc=$g.GetHdc(); [void][W]::PrintWindow($h,$dc,2); $g.ReleaseHdc($dc)
  $m=New-Object IO.MemoryStream; $c=[System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders()|?{$_.MimeType -eq 'image/jpeg'}
  $q=New-Object System.Drawing.Imaging.EncoderParameters 1; $q.Param[0]=New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality),([long]80)
  $b.Save($m,$c,$q); $s=[Convert]::ToBase64String($m.ToArray())
  Write-Host "SHOT-BEGIN $name"; for($i=0;$i -lt $s.Length;$i+=4000){Write-Host ("SHOT "+$s.Substring($i,[Math]::Min(4000,$s.Length-$i)))}; Write-Host "SHOT-END $name" }
$dir=Join-Path $env:LOCALAPPDATA HubWarden; New-Item -ItemType Directory -Force $dir | Out-Null
$first=$true
foreach($split in '0.60','0.45','0.36','0.25'){
  Set-Content (Join-Path $dir disk-split.txt) $split -NoNewline
  $p=Start-Process artifacts/publish/x64/HubWarden.exe -PassThru; Start-Sleep 8; $p.Refresh(); $h=$p.MainWindowHandle
  $r=$A::FromHandle($h)
  Act (Find $r 'Disk usage'); Start-Sleep 2
  if($first){ Shot $h 1500 900 'before-scan' }
  Act (Find $r 'Scan'); Start-Sleep 2
  if($first){ Shot $h 1500 900 'scanning' }
  for($i=0;$i -lt 90;$i++){ if($r.FindFirst($D,(New-Object $PC($A::NameProperty,'Rescan')))){break}; Start-Sleep 1 }
  Shot $h 1500 900 "split-$split"
  if($first){ Shot $h 1000 760 'small'; Act (Find $r 'More actions'); Start-Sleep 1; Act (Find $r 'Duplicates'); Shot $h 1500 900 'duplicates' }
  $first=$false
  if($p.HasExited){ Write-Host "EXITED $($p.ExitCode)"; Get-Content (Join-Path $dir crash.log) -ErrorAction SilentlyContinue } else { Stop-Process -Id $p.Id -Force }
}
