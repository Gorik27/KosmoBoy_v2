Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command', "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
Start-Sleep -Seconds 6
$p = Get-Process -Name KosmoBoy | Select-Object -First 1
$h = $p.MainWindowHandle
Write-Output ("game h={0} pid={1}" -f $h, $p.Id)
$fg = [WinInput]::GetForegroundWindow()
Write-Output ("fg={0}" -f $fg)
$j = 0
$fgTid = [WinDiag]::GetWindowThreadProcessId($fg, [ref]$j)
Write-Output ("fg tid={0} pid={1}" -f $fgTid, $j)
$myTid = [WinDiag]::GetWindowThreadProcessId($h, [ref]$j)
Write-Output ("game tid={0} pid={1}" -f $myTid, $j)
$sb = New-Object System.Text.StringBuilder 256
[WinDiag]::GetWindowText($fg, $sb, 256) | Out-Null
Write-Output ("fg title={0}" -f $sb.ToString())
[WinDiag]::SwitchToThisWindow($h, $true)
Start-Sleep -Milliseconds 500
$now = [WinInput]::GetForegroundWindow()
Write-Output ("fg after switch={0} eq={1}" -f $now, ($now -eq $h))
Get-Process -Name KosmoBoy | Stop-Process -Force
