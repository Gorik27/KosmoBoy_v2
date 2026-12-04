# Ticket 112 stage 9: node on helio line, Space WHILE PAUSED (banner fades, stale stays
# if the producer is idle during pause), then capture the muted label/line.
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
$py = 'C:\Users\Georgiy\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$exe = "$root\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe"
$scn = "$root\content\scenarios\ship-korvet.json"
$out = "$root\.scratch\shots\live-112"
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm9 {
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
    $down = [IntPtr]($scan -shl 16)
    $up = [IntPtr](($scan -shl 16) -bor 0xC0000000)
    $null = [Pm9]::PostMessage($h, 0x0100, [IntPtr]$vk, $down)
    Start-Sleep -Milliseconds 60
    $null = [Pm9]::PostMessage($h, 0x0101, [IntPtr]$vk, $up)
    Start-Sleep -Milliseconds 400
    Write-Output ("key {0}" -f $label)
}
function ClickAt($x, $y, $label) {
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 300
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
    Write-Output ("click {0} at {1},{2}" -f $label, $x, $y)
}
Snap 'u00_dialog.png'
ClickAt 212 112 'continue'
Start-Sleep -Seconds 3
KeyTap 0x33 0x04 'helio'
Start-Sleep -Seconds 2
KeyTap 0x50 0x19 'pause'
Start-Sleep -Seconds 1
Snap 'u01_helio_paused.png'
$line = (& $py "$root\.scratch\tools\line112.py" (Join-Path $out 'u01_helio_paused.png')) -join ' '
Write-Output ("line: {0}" -f $line)
$pts = [regex]::Matches($line, '(\d+),(\d+)')
if ($pts.Count -gt 0) {
    $last = $pts[$pts.Count - 1]
    $tx = [int]$last.Groups[1].Value; $ty = [int]$last.Groups[2].Value
    ClickAt $tx $ty 'node-on-line'
    Start-Sleep -Seconds 2
    Snap 'u02_node.png'
    KeyTap 0x20 0x39 'engine-toggle-while-paused'
    Start-Sleep -Seconds 1
    Snap 'u03_order.png'
    for ($i = 1; $i -le 16; $i++) {
        Start-Sleep -Milliseconds 500
        Snap ("u04_stale_{0}.png" -f $i)
    }
    KeyTap 0x50 0x19 'unpause'
    Start-Sleep -Seconds 3
    Snap 'u05_after_unpause.png'
    Start-Sleep -Seconds 2
    Snap 'u06_final.png'
}
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
