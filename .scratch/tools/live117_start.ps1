# Запуск живого окна KosmoBoy тикета 117 через скрытого хранителя (docs/agents/ui-automation.md).
# Аргументы: доп. аргументы exe (например, --ironman). Окно показывается, раскладка EN US.
param([string[]]$AppArgs = @())
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
$exe = "$root\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe"
$scn = "$root\content\scenarios\ship-korvet.json"
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800
$argList = "cmd /c start '' `"$exe`" `"$scn`" -nogoman"
foreach ($a in $AppArgs) { $argList += " `"$a`"" }
$argList += '; Start-Sleep 7200'
Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command', $argList
Start-Sleep -Seconds 6
$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
[WinInput]::ShowWindow($h, 9) | Out-Null
$null = [WinInput]::LoadKeyboardLayout('00000409', 1)
Write-Output ("started hwnd {0}" -f $h)
