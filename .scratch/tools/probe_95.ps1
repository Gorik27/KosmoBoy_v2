# Ticket 95 probe: does 'F' (center.ship) and '1' (view.ship) re-anchor the camera?
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Drawing

$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\95probe'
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
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
$cx = [int]($w / 2); $cy = [int](31 + ($ht - 31) / 2)

function Snap($name) {
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Black)
    $hdc = $g.GetHdc()
    [WinInput]::PrintWindow($h, $hdc, 2) | Out-Null
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output "saved $name"
}

function Key([string]$label, [string]$keys) {
    $null = [WinInput]::LoadKeyboardLayout('00000409', 1)
    $ws = New-Object -ComObject WScript.Shell
    Add-Type -AssemblyName System.Windows.Forms
    for ($i = 0; $i -lt 8; $i++) {
        [WinInput]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 150
        if ([WinInput]::GetForegroundWindow() -eq $h) { break }
    }
    $null = $ws.AppActivate($p.Id)
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait($keys)
    Start-Sleep -Milliseconds 700
    Write-Output ("key {0} fgOk={1}" -f $label, ([WinInput]::GetForegroundWindow() -eq $h))
}

function Wheel($x, $y, $delta) {
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 120
    [WinInput]::mouse_event(0x0800, 0, 0, $delta, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 250
}

function Drag($x0, $y0, $dx, $dy) {
    [WinInput]::SetCursorPos($r.Left + $x0, $r.Top + $y0) | Out-Null
    Start-Sleep -Milliseconds 150
    [WinInput]::mouse_event(0x0020, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    for ($i = 1; $i -le 15; $i++) {
        [WinInput]::SetCursorPos($r.Left + $x0 + [int]($dx * $i / 15), $r.Top + $y0 + [int]($dy * $i / 15)) | Out-Null
        Start-Sleep -Milliseconds 40
    }
    Start-Sleep -Milliseconds 150
    [WinInput]::mouse_event(0x0040, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
}

# resume intro
[WinInput]::SetCursorPos($r.Left + 212, $r.Top + 112) | Out-Null
Start-Sleep -Milliseconds 250
[WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 80
[WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Seconds 3

Snap 'p0.png'
Drag 1000 700 -150 -100
Snap 'p1-panned.png'
foreach ($i in 1..3) { Key "F-$i" 'f'; Snap "pF-$i.png" }
foreach ($i in 1..3) { Key "one-$i" '{1}'; Snap "p1-$i.png" }
Write-Output 'DONE'
