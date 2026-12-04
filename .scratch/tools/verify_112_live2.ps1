# Ticket 112 live verification stage 2: helio view, both lines visible.
# (a) lines re-project on pause (camera drag), (d) node placed on the line and edited,
# (e) «прогноз устарел» after an order while the tail rebuilds (long horizon).
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
$py = 'C:\Users\Georgiy\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$exe = "$root\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe"
$scn = "$root\content\scenarios\ship-korvet.json"
$out = "$root\.scratch\shots\live-112"
New-Item -ItemType Directory -Force -Path $out | Out-Null

Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
'@

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command', "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
Start-Sleep -Seconds 6
$p = Get-Process -Name KosmoBoy | Select-Object -First 1
$h = $p.MainWindowHandle
[WinInput]::ShowWindow($h, 9) | Out-Null
Start-Sleep -Milliseconds 600
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top

function Snap($name) {
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Black)
    $hdc = $g.GetHdc()
    $ok = [WinInput]::PrintWindow($h, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("snap {0} ok={1}" -f $name, $ok)
}
function KeyTap($vk, $scan, $label) {
    $down = [IntPtr](($scan -shl 16))
    $up = [IntPtr]((($scan -shl 16)) -bor 0xC0000000)
    $null = [Pm]::PostMessage($h, 0x0100, [IntPtr]$vk, $down)
    Start-Sleep -Milliseconds 60
    $null = [Pm]::PostMessage($h, 0x0101, [IntPtr]$vk, $up)
    Start-Sleep -Milliseconds 400
    Write-Output ("key {0}" -f $label)
}
function Drag($x1, $y1, $x2, $y2, $label) {
    [WinInput]::SetCursorPos($r.Left + $x1, $r.Top + $y1) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    $steps = 10
    for ($i = 1; $i -le $steps; $i++) {
        [WinInput]::SetCursorPos(($r.Left + $x1 + [int](($x2 - $x1) * $i / $steps)), ($r.Top + $y1 + [int](($y2 - $y1) * $i / $steps))) | Out-Null
        Start-Sleep -Milliseconds 40
    }
    Start-Sleep -Milliseconds 120
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    Write-Output ("drag {0}" -f $label)
}
function ClickAt($x, $y, $label) {
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    Write-Output ("click {0} at {1},{2}" -f $label, $x, $y)
}

Snap 'h00_dialog.png'
ClickAt 212 112 'continue'
Start-Sleep -Seconds 3
KeyTap 0x33 0x04 'helio'
Start-Sleep -Seconds 2
Snap 'h01_helio.png'

# --- (a) paused: camera drag re-projects both lines ---
KeyTap 0x50 0x19 'pause'
Start-Sleep -Seconds 1
Snap 'h02_paused.png'
Drag 700 500 900 560 'rotate-on-pause'
Start-Sleep -Milliseconds 800
Snap 'h03_paused_rotated.png'

# --- (d) node: click on the ballistic line, then drag the node along it ---
$line = (& $py "$root\.scratch\tools\line112.py" (Join-Path $out 'h03_paused_rotated.png')) -join ' '
Write-Output ("line: {0}" -f $line)
if ($line -match 'LINE (\d+),(\d+)') {
    $lx = [int]$Matches[1]; $ly = [int]$Matches[2]
    ClickAt $lx $ly 'place-node-on-line'
    Start-Sleep -Seconds 2
    Snap 'h04_node_placed.png'
    Drag $lx $ly ($lx + 45) ($ly + 8) 'edit-node-drag'
    Start-Sleep -Seconds 2
    Snap 'h05_node_edited.png'
    # cancel the node to leave a clean state
    KeyTap 0x08 0x0E 'node-cancel-backspace'
    Start-Sleep -Seconds 1
    Snap 'h06_node_cancelled.png'
} else {
    Write-Output 'LINE NOT FOUND - node step skipped'
}

# --- (e) order while running: burst frames, long horizon in helio shows stale tail ---
KeyTap 0x50 0x19 'unpause'
Start-Sleep -Milliseconds 500
KeyTap 0x20 0x39 'engine-toggle'
for ($i = 1; $i -le 12; $i++) {
    Start-Sleep -Milliseconds 200
    Snap ("h07_stale_{0}.png" -f $i)
}
Start-Sleep -Seconds 3
Snap 'h08_complete.png'

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
