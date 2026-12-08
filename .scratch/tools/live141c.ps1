# Ticket 141: circular preset around the chosen reference body.
Add-Type -TypeDefinition (Get-Content 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs' -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\141'

function Snap($h, $name) {
    $r = New-Object 'WinInput+RECT'
    [WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
    $bmp = New-Object System.Drawing.Bitmap(($r.Right-$r.Left), ($r.Bottom-$r.Top))
    $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
    [WinInput]::PrintWindow($h, $hdc, 2) | Out-Null
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    Write-Output "saved $name"
}
function ForceForeground($h) {
    for ($i = 0; $i -lt 5; $i++) {
        [WinInput]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 200
        if ([WinInput]::GetForegroundWindow() -eq $h) { return }
    }
}
function Key($p, $h, $s, $label) {
    $null = [WinInput]::LoadKeyboardLayout('00000409', 1)
    ForceForeground $h
    $null = (New-Object -ComObject WScript.Shell).AppActivate($p.Id)
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait($s)
    Start-Sleep -Milliseconds 700
    Write-Output "key $label"
}
function Click($h, $x, $y) {
    $r = New-Object 'WinInput+RECT'
    [WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 80
    [WinInput]::mouse_event(0x0004,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 800
    Write-Output "clicked $x,$y"
}

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command',
    "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
Start-Sleep -Seconds 6
$p = Get-Process -Name KosmoBoy | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
[WinInput]::ShowWindow($h, 9) | Out-Null
Start-Sleep -Milliseconds 600
Click $h 212 112
Start-Sleep -Seconds 4

Key $p $h '2' 'planet'
Click $h 706 131
Start-Sleep -Milliseconds 500
Click $h 813 496      # open combo
Click $h 813 562      # Солнце
Start-Sleep -Milliseconds 500
Snap $h 'live-141-15-sun-before-preset.png'
Click $h 852 699      # «круговая»
Start-Sleep -Milliseconds 800
Key $p $h '3' 'helio'
Snap $h 'live-141-16-circular-around-sun.png'
Write-Output 'DONE'
