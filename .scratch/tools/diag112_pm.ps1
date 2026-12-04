Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
'@
$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\shots\live-112-diag'
New-Item -ItemType Directory -Force -Path $out | Out-Null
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
    [WinInput]::PrintWindow($h, $hdc, 2) | Out-Null
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("snap {0}" -f $name)
}
Snap 'd0.png'
# continue click
[WinInput]::SetCursorPos($r.Left + 212, $r.Top + 112) | Out-Null
Start-Sleep -Milliseconds 250
[WinInput]::mouse_event(0x0002,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 80
[WinInput]::mouse_event(0x0004,0,0,0,[UIntPtr]::Zero)
Start-Sleep -Seconds 4
Snap 'd1.png'
# PostMessage 'p' (VK 0x50, scan 0x19)
[Pm]::PostMessage($h, 0x0100, [IntPtr]0x50, [IntPtr](0x190001))
Start-Sleep -Milliseconds 80
[Pm]::PostMessage($h, 0x0101, [IntPtr]0x50, [IntPtr](0xC0190001))
Start-Sleep -Milliseconds 900
Snap 'd2_after_p.png'
Get-Process -Name KosmoBoy | Stop-Process -Force
