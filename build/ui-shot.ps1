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

$tmp=Join-Path $env:LOCALAPPDATA 'Temp'; $nv=Join-Path $env:LOCALAPPDATA 'NVIDIA\DXCache'; $cr=Join-Path $env:LOCALAPPDATA 'CrashDumps'
New-Item -ItemType Directory -Force "$tmp\setup-7F31","$tmp\video-export",$nv,$cr | Out-Null
$old=(Get-Date).AddDays(-34)
function Old($path,$mb){ fsutil file createnew $path ($mb*1MB) | Out-Null; $f=Get-Item -LiteralPath $path; $f.CreationTime=$old; $f.LastWriteTime=$old }
Old "$tmp\setup-7F31\data.cab" 812; Old "$tmp\video-export\part 1.mp4" 288; Old "$tmp\installer_x64.tmp" 391; Old "$tmp\a very long file name left behind by an installer that nobody cleaned.log" 97
$pages=@(@("home","Accueil",6),@("settings","Paramètres",3))
function Texts($root){ $root.FindAll($D,[System.Windows.Automation.Condition]::TrueCondition) | %{ $_.Current.Name } | ?{$_} | select -Unique | %{ "TEXT $_" } }
[IO.File]::WriteAllText((Join-Path $dir settings.json),'{"Language":"French"}')
$p=Start-Process artifacts/publish/x64/HubWarden.exe -PassThru; Start-Sleep 8; $p.Refresh(); $h=$p.MainWindowHandle
$r=$A::FromHandle($h)
foreach($page in $pages){ Act (Find $r $page[1]); Start-Sleep $page[2]; Shot $h 1400 900 $page[0]; Write-Host "PAGE $($page[0])"; Texts $r }
if($p.HasExited){ Write-Host "EXITED $($p.ExitCode)" } else { Stop-Process -Id $p.Id -Force }
Get-Content (Join-Path $dir crash.log) -ErrorAction SilentlyContinue
