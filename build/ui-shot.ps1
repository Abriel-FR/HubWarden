Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
  [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)] public struct DM { [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string n; public short a,b,size,c; public int fields; public int x,y,o,fo; public short color,dup,yr,tt,coll; [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string form; public short lp; public int bpp,w,h,fl,fr,i1,i2,i3,i4,i5,i6,i7,i8; }
  [DllImport("user32.dll",CharSet=CharSet.Ansi)] public static extern int ChangeDisplaySettingsA(ref DM d,int f);
  public static int Res(int w,int h){ var d=new DM(); d.size=(short)Marshal.SizeOf(typeof(DM)); d.w=w; d.h=h; d.fields=0x180000; return ChangeDisplaySettingsA(ref d,0); }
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
Write-Host "RES $([W]::Res(1920,1080))"
Set-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize AppsUseLightTheme 0
$num=0
foreach($fold in 'Videos','Videos\Family holidays in the mountains 2025','Videos\Family holidays in the mountains 2025\Original files from the camera','Pictures','Music','Downloads','Documents','Backups'){
  New-Item -ItemType Directory -Force "D:\$fold" | Out-Null
  foreach($x in 'mp4','jpg','mp3','zip','pdf','iso'){ $num++; fsutil file createnew "D:\$fold\File number $num.$x" ((($num*37)%50+1)*4000000) | Out-Null } }
function Screen($name){ $b=New-Object System.Drawing.Bitmap 1500,900; $g=[System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size)
  $m=New-Object IO.MemoryStream; $b.Save($m,[System.Drawing.Imaging.ImageFormat]::Jpeg); $s=[Convert]::ToBase64String($m.ToArray())
  Write-Host "SHOT-BEGIN $name"; for($i=0;$i -lt $s.Length;$i+=4000){Write-Host ("SHOT "+$s.Substring($i,[Math]::Min(4000,$s.Length-$i)))}; Write-Host "SHOT-END $name" }
foreach($theme in 0,1){
  Set-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize AppsUseLightTheme $theme
  $p=Start-Process artifacts/publish/x64/HubWarden.exe -PassThru; Start-Sleep 6; $p.Refresh(); $h=$p.MainWindowHandle
  $r=$A::FromHandle($h)
  if($env:SHOT_HOME){ Start-Sleep 60; Shot $h 1500 900 "home-$theme" }
  Act (Find $r 'Disk usage'); Start-Sleep 2
  $card=$r.FindAll($D,(New-Object $PC($A::ControlTypeProperty,[System.Windows.Automation.ControlType]::ListItem))) | ?{$_.Current.Name -like 'D:*'} | select -First 1
  Act $card; Start-Sleep 1; Act (Find $r 'Scan'); [void](Find $r 'Rescan'); Start-Sleep 1
  Shot $h 1500 900 "disk-$theme"
  if($theme -eq 0){ Shot $h 760 700 'narrow'; [void][W]::SetWindowPos($h,[IntPtr]::Zero,0,0,1500,900,0x0010); Start-Sleep 1 }
  $b=$r.FindAll($D,(New-Object $PC($A::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button))) | ?{$_.Current.Name -like 'Health of*'} | select -First 1
  if($b){ Write-Host "BUTTON $($b.Current.Name)"; Act $b; Start-Sleep 2; Screen "flyout-$theme" } else { Write-Host 'NO HEALTH BUTTON' }
  if($p.HasExited){ Write-Host "EXITED $($p.ExitCode)"; Get-Content (Join-Path $dir crash.log) -ErrorAction SilentlyContinue } else { Stop-Process -Id $p.Id -Force }
}
Get-Content (Join-Path $dir crash.log) -ErrorAction SilentlyContinue
