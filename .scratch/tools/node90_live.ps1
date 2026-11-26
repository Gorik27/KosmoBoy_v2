# Ticket 90 live acceptance driver (recipe: docs/agents/ui-automation.md).
# Subcommands: start | snap <name> | key <keys> | click <x> <y> | drag <x1> <y1> <x2> <y2> | stop
param(
    [Parameter(Mandatory=$true)][string]$Command,
    [int]$X1, [int]$Y1, [int]$X2, [int]$Y2,
    [string]$Name = 't90',
    [string]$Keys = ''
)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\90'
$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'

function Snap($name) {
    $p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
    $r = New-Object 'WinInput+RECT'
    [WinInput]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
    $w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Black)
    $hdc = $g.GetHdc()
    $ok = [WinInput]::PrintWindow($p.MainWindowHandle, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("snap {0} ok={1} rect={2},{3} {4}x{5}" -f $name, $ok, $r.Left, $r.Top, $w, $ht)
}

switch ($Command) {
    'start' {
        Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Milliseconds 500
        Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command',
            "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
        Start-Sleep -Seconds 6
        $p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
        [WinInput]::ShowWindow($p.MainWindowHandle, 9) | Out-Null
        Start-Sleep -Milliseconds 600
        $r = New-Object 'WinInput+RECT'
        [WinInput]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
        Write-Output ("rect {0},{1} {2}x{3}" -f $r.Left, $r.Top, ($r.Right-$r.Left), ($r.Bottom-$r.Top))
    }
    'click' {
        $p = Get-Process -Name KosmoBoy | Select-Object -First 1
        $r = New-Object 'WinInput+RECT'
        [WinInput]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
        [WinInput]::SetCursorPos($r.Left + $X1, $r.Top + $Y1) | Out-Null
        Start-Sleep -Milliseconds 250
        [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 80
        [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 400
        Write-Output "click $X1,$Y1"
    }
    'drag' {
        $p = Get-Process -Name KosmoBoy | Select-Object -First 1
        $r = New-Object 'WinInput+RECT'
        [WinInput]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
        [WinInput]::SetCursorPos($r.Left + $X1, $r.Top + $Y1) | Out-Null
        Start-Sleep -Milliseconds 250
        [WinInput]::keybd_event(0x10, 0, 0, [UIntPtr]::Zero)   # Shift down (x5 delta-v per px)
        [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 150
        $steps = 10
        for ($i = 1; $i -le $steps; $i++) {
            $x = $X1 + [int](($X2 - $X1) * $i / $steps)
            $y = $Y1 + [int](($Y2 - $Y1) * $i / $steps)
            [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
            Start-Sleep -Milliseconds 60
        }
        Start-Sleep -Milliseconds 200
        [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        [WinInput]::keybd_event(0x10, 0, 2, [UIntPtr]::Zero)   # Shift up
        Start-Sleep -Milliseconds 300
        Write-Output "drag $X1,$Y1 -> $X2,$Y2"
    }
    'key' {
        $ws = New-Object -ComObject WScript.Shell
        $p = Get-Process -Name KosmoBoy | Select-Object -First 1
        for ($i = 0; $i -lt 5; $i++) {
            [WinInput]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
            Start-Sleep -Milliseconds 200
            if ([WinInput]::GetForegroundWindow() -eq $p.MainWindowHandle) { break }
        }
        $null = $ws.AppActivate($p.Id)
        Start-Sleep -Milliseconds 400
        [System.Windows.Forms.SendKeys]::SendWait($Keys)
        Start-Sleep -Milliseconds 500
        Write-Output ("key {0} fg={1}" -f $Keys, ([WinInput]::GetForegroundWindow() -eq $p.MainWindowHandle))
    }
    'snap' { Snap ($Name + '.png') }
    'stop' {
        Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
        Write-Output 'stopped'
    }
}
