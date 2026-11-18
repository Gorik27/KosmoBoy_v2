# Ticket 43 instrumented run: the trace in GameView writes O| and D| lines to
# .scratch/tools/orient43.log. This driver only needs two ProgradeUp steps.
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$log = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\orient43.log'
Remove-Item $log -ErrorAction SilentlyContinue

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

$ws = New-Object -ComObject WScript.Shell
function Key($s) {
    $ws.AppActivate($p.Id) | Out-Null
    Start-Sleep -Milliseconds 200
    [System.Windows.Forms.SendKeys]::SendWait($s)
    Start-Sleep -Milliseconds 300
}

# resume via the intro button, let the danger auto-pause fire, then warp to x500
[WinInput]::SetCursorPos($r.Left + 212, $r.Top + 112) | Out-Null
Start-Sleep -Milliseconds 250
[WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 80
[WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Seconds 4

Key 'p'
Key '.'; Key '.'; Key '.'; Key '.'; Key '.'; Key '.'
Start-Sleep -Milliseconds 500
Key 'p'

# V -> ProgradeUp, two live steps
Key 'v'
function Step($name) {
    Key 'p'
    Start-Sleep -Milliseconds 1500
    Key 'p'
    Start-Sleep -Milliseconds 300
}
Step 'pro1'
Step 'pro2'

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output "DONE, log lines: $((Get-Content $log -ErrorAction SilentlyContinue | Measure-Object).Count)"
