# Тикет 117: живое окно в режиме ironman (шаг е) — запуск и удержание.
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
$exe = "$root\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe"
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
cmd /c start "" "$exe" "$root\content\scenarios\ship-korvet.json" -nogoman --ironman
Start-Sleep -Seconds 6
Add-Type @'
using System; using System.Runtime.InteropServices;
public class W117 {
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
'@
$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if ($p) { [W117]::ShowWindow($p.MainWindowHandle, 9) | Out-Null; [W117]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Write-Output ("hwnd {0}" -f $p.MainWindowHandle) } else { Write-Output 'NO PROCESS' }
Start-Sleep -Seconds 14400
