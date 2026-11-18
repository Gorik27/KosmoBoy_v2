# Ticket 43 runtime verification, run 4.
# Run 3 failed: keys silently lost (all frames came out as initial Inertial x1).
# Per the diagnostic-session handoff (handoff-kosmoboy-t43-keys.md):
#  - proven delivery = ForceForeground (SetForegroundWindow + verify) THEN
#    AppActivate + 400ms + SendKeys.SendWait + 400ms, with SWF Add-Type loaded;
#  - verify delivery via the HUD status panel on frames, not via return codes;
#  - no batches of keys without a frame between them: snap dot1..dot6 after
#    each warp press so a vision pass can read the multiplier progression.
# Frames: s0 inertial start; pro1..pro3 ProgradeUp; fac1..fac3 FacingUp;
#         int1..int3 Inertial; pro4 ProgradeUp again; dot1..dot6 warp checks.
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\43'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Remove-Item "$out\*.png" -ErrorAction SilentlyContinue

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

function ForceForeground() {
    for ($i = 0; $i -lt 5; $i++) {
        [WinInput]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 200
        if ([WinInput]::GetForegroundWindow() -eq $h) { return $true }
    }
    return $false
}

function Key([string]$s, [string]$label) {
    $fg = ForceForeground
    $null = $ws.AppActivate($p.Id)
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait($s)
    Start-Sleep -Milliseconds 400
    Write-Output ("key {0} forcedFg={1} fgNow={2}" -f $label, $fg, ([WinInput]::GetForegroundWindow() -eq $h))
}

# resume via the intro «продолжить» button
[WinInput]::SetCursorPos($r.Left + 212, $r.Top + 112) | Out-Null
Start-Sleep -Milliseconds 250
[WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 80
[WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Seconds 4

# warp up one step per press, with a frame after each press (handoff: no
# unverifiable key batches)
Key 'p' 'p'
Key '.' 'dot1'; Snap 'dot1.png'
Key '.' 'dot2'; Snap 'dot2.png'
Key '.' 'dot3'; Snap 'dot3.png'
Key '.' 'dot4'; Snap 'dot4.png'
Key '.' 'dot5'; Snap 'dot5.png'
Key '.' 'dot6'; Snap 'dot6.png'
Start-Sleep -Milliseconds 500
Key 'p' 'p'
Snap 's0-inertial.png'

# one orbit step per frame: resume 1.5s -> pause -> snap
function Step($name) {
    Key 'p' 'p'
    Start-Sleep -Milliseconds 1500
    Key 'p' 'p'
    Start-Sleep -Milliseconds 300
    Snap $name
}

# V -> ProgradeUp, three frames
Key 'v' 'v'
Step 'pro1.png'
Step 'pro2.png'
Step 'pro3.png'

# V -> FacingUp, three frames
Key 'v' 'v'
Step 'fac1.png'
Step 'fac2.png'
Step 'fac3.png'

# V -> Inertial, three frames
Key 'v' 'v'
Step 'int1.png'
Step 'int2.png'
Step 'int3.png'

# V -> ProgradeUp, one more frame
Key 'v' 'v'
Step 'pro4.png'

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
