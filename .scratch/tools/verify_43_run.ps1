# Ticket 43 decisive runtime verification.
# Launches the current Debug build with ship-korvet.json, then captures frames
# across ~3 orbit positions in each orientation:
#   i0  - Inertial at t~0; p1 - ProgradeUp at t~0; then warp x500:
#   p2,p3,p4 - ProgradeUp, ~66 deg of orbit apart;
#   f1,f2    - FacingUp, two positions; i1,i2 - Inertial, two positions;
#   p5       - ProgradeUp again.
# No-bug expectation: p* arrow~90 const, earth~180 const, nose sweeps;
# f* nose~90 const; i* nose~0 const, arrow/earth sweep with orbit.
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\43'
New-Item -ItemType Directory -Force -Path $out | Out-Null

# kill leftovers, launch via hidden keeper so the process tree survives
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command', "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
Start-Sleep -Seconds 6

$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
[WinInput]::ShowWindow($h, 9) | Out-Null
Start-Sleep -Milliseconds 600

$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
Write-Output ("rect L={0} T={1} R={2} B={3}" -f $r.Left, $r.Top, $r.Right, $r.Bottom)

function Snap($name) {
    $w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Black)
    $hdc = $g.GetHdc()
    $ok = [WinInput]::PrintWindow($h, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose()
    $path = Join-Path $out $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("saved {0} (printwindow={1})" -f $name, $ok)
}

$ws = New-Object -ComObject WScript.Shell
function Key($s) {
    $ws.AppActivate($p.Id) | Out-Null
    Start-Sleep -Milliseconds 150
    [System.Windows.Forms.SendKeys]::SendWait($s)
}

# dismiss the intro overlay («продолжить»), same spot as ctl_experiment2.ps1
[WinInput]::SetCursorPos($r.Left + 212, $r.Top + 112) | Out-Null
Start-Sleep -Milliseconds 250
[WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 80
[WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Seconds 2

Snap 'i0-t0.png'

# V -> ProgradeUp
Key 'v'; Start-Sleep -Seconds 1
Snap 'p1.png'

# warp x1 -> x500 (six presses of '.')
Key '.'; Key '.'; Key '.'; Key '.'; Key '.'; Key '.'
Start-Sleep -Milliseconds 500
Snap 'p2.png'
Start-Sleep -Seconds 2
Snap 'p3.png'
Start-Sleep -Seconds 2
Snap 'p4.png'

# V -> FacingUp
Key 'v'; Start-Sleep -Seconds 1
Snap 'f1.png'
Start-Sleep -Seconds 2
Snap 'f2.png'

# V -> Inertial
Key 'v'; Start-Sleep -Seconds 1
Snap 'i1.png'
Start-Sleep -Seconds 2
Snap 'i2.png'

# V -> ProgradeUp again, one more warped frame
Key 'v'; Start-Sleep -Seconds 1
Snap 'p5.png'

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
