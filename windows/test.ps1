# Runs the built app on a real Windows desktop and checks the screen dims only while Home is held.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type 'using System; using System.Runtime.InteropServices; public class K { [DllImport("user32.dll")] public static extern void keybd_event(byte v, byte s, uint f, UIntPtr e); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); }'
$b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
function Shot($name) {
  $i = New-Object Drawing.Bitmap $b.Width, $b.Height
  $g = [Drawing.Graphics]::FromImage($i); $g.CopyFromScreen(0, 0, 0, 0, $i.Size); $i.Save("$PWD\$name.png"); $i
}
# White full-screen page to measure against, in its own process so it keeps painting.
$page = Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-Command', 'Add-Type -A System.Windows.Forms; $f=New-Object Windows.Forms.Form; $f.FormBorderStyle=0; $f.BackColor=''White''; $f.TopMost=$true; $f.WindowState=2; [void]$f.ShowDialog()'
Start-Sleep 5
$app = Start-Process '.\Clicker Spotlight.exe' -ArgumentList '--test' -PassThru
Start-Sleep 3
$cx = [int]($b.Width / 2); $cy = [int]($b.Height / 2); $nx = [int]($b.Width / 4)
$fail = 0
function Check($what, $img, $x, $y, $lo, $hi) {
  $v = $img.GetPixel($x, $y).R; $ok = $v -ge $lo -and $v -le $hi
  "{0} {1}: brightness {2}, wanted {3}-{4}" -f $(if ($ok) {'PASS'} else {'FAIL'}), $what, $v, $lo, $hi
  if (-not $ok) { $script:fail++ }
}
[void][K]::SetCursorPos($cx, $cy); Start-Sleep 1
$browsers = @(Get-Process msedge, chrome, firefox, iexplore -ErrorAction SilentlyContinue).Count
$s = Shot 'before'; Write-Host (Check 'before, corner' $s 40 40 250 255)
[K]::keybd_event(0xAC, 0, 1, [UIntPtr]::Zero); Start-Sleep 2
$s = Shot 'held'
Write-Host (Check 'held, corner dark' $s 40 40 80 98); Write-Host (Check 'held, circle clear' $s ($cx + 30) ($cy + 30) 250 255)
[void][K]::SetCursorPos($nx, $cy); Start-Sleep 1
$s = Shot 'moved'
Write-Host (Check 'moved, old spot dark' $s ($cx + 30) ($cy + 30) 80 98); Write-Host (Check 'moved, new spot clear' $s ($nx + 30) ($cy + 30) 250 255)
[K]::keybd_event(0xAC, 0, 3, [UIntPtr]::Zero); Start-Sleep 1
$s = Shot 'released'; Write-Host (Check 'released, corner' $s 40 40 250 255)
$after = @(Get-Process msedge, chrome, firefox, iexplore -ErrorAction SilentlyContinue).Count
if ($after -gt $browsers) { Write-Host 'FAIL a browser opened'; $fail++ } else { Write-Host 'PASS no browser opened' }
if ($app.HasExited) { Write-Host 'FAIL app stopped running'; $fail++ } else { Write-Host 'PASS app still running'; $app.Kill() }
$page.Kill()
exit $fail
