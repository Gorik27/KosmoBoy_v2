# Тикет 126: живое окно — правило сброса поворота при входе в уровень, повторное
# нажатие клавиши уровня, смена ближайшей планеты, старт живой игры.
# По образцу live125_run.ps1. Параметры: -Exe, -Out, -Scn, -Steps, -Cycles (циклы ход/пауза
# для сценария ухода), -KeepRunning.
param(
  [string]$Exe = '',
  [string]$Out = '',
  [string]$Scn = '',
  [string]$Steps = '',
  [int]$Cycles = 0,
  [switch]$KeepRunning
)
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
if (-not $Exe) { $Exe = "$root\artifacts\publish\kosmoboy-0.1.0-win-x64\KosmoBoy.exe" }
if (-not $Out) { $Out = "$root\.scratch\kosmo-boy\issues\frames\126\before" }
if (-not $Scn) { $Scn = "$root\content\scenarios\ship-korvet.json" }
$scn = $Scn
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm126 {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    public struct POINT { public int X; public int Y; }
    // Мышь через сообщения (реальная инъекция mouse_event в этой сессии до игры не доходит)
    public static void Move(IntPtr h, int x, int y) {
        PostMessage(h, 0x0200, (IntPtr)0, (IntPtr)((y << 16) | (x & 0xFFFF)));
    }
    public static void LDown(IntPtr h, int x, int y, bool shift) {
        IntPtr w = (IntPtr)(0x0001 | (shift ? 0x0004 : 0)); // MK_LBUTTON | MK_SHIFT
        PostMessage(h, 0x0201, w, (IntPtr)((y << 16) | (x & 0xFFFF)));
    }
    public static void LUp(IntPtr h, int x, int y) {
        PostMessage(h, 0x0202, (IntPtr)0, (IntPtr)((y << 16) | (x & 0xFFFF)));
    }
    public static void Wheel(IntPtr h, int x, int y, int delta) {
        IntPtr w = (IntPtr)(((uint)(delta << 16)) & 0xFFFFFFFF);
        PostMessage(h, 0x020A, w, (IntPtr)((y << 16) | (x & 0xFFFF)));
    }
    public static void KeyDown(IntPtr h, int vk, int scan) {
        PostMessage(h, 0x0100, (IntPtr)vk, (IntPtr)(scan << 16));
    }
    public static void KeyUp(IntPtr h, int vk, int scan) {
        PostMessage(h, 0x0101, (IntPtr)vk, (IntPtr)((uint)scan << 16 | 0xC0000000u));
    }
    // Реальный Shift через SendInput (PostMessage не меняет состояние клавиатуры)
    [StructLayout(LayoutKind.Explicit)] public struct KINPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public ushort wVk; [FieldOffset(10)] public ushort wScan; [FieldOffset(12)] public uint dwFlags; [FieldOffset(16)] public uint time; [FieldOffset(24)] public IntPtr extra; }
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, KINPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    public static void ShiftDown() {
        keybd_event(0x10, 0x2A, 0, UIntPtr.Zero);
        LastSent = 1;
    }
    public static uint LastSent;
    public static void ShiftUp() {
        keybd_event(0x10, 0x2A, 2, UIntPtr.Zero);
    }
}
'@
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$log = "$root\.scratch\tools\live126_run.log"
function Log($m) { Add-Content -Path $log -Value ("[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss.fff'), $m) }
Add-Type -AssemblyName System.Drawing
Log "script start exe=$Exe out=$Out scn=$Scn"

& cmd /c start '' "$Exe" "$scn" -nogoman
Log 'launch issued'
$deadline = (Get-Date).AddSeconds(20)
do {
  Start-Sleep -Milliseconds 500
  $p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
} while (-not $p -and (Get-Date) -lt $deadline)
if (-not $p) { Write-Output 'NO PROCESS'; Log 'no process'; exit 1 }
Log ("pid {0}" -f $p.Id)
$h = $p.MainWindowHandle
[Pm126]::ShowWindow($h, 9) | Out-Null
$null = [WinInput]::LoadKeyboardLayout('00000409', 1)
# Принудительный фокус + верх z-порядка (окно браузера DSH перекрывает весь экран;
# проверка — WindowFromPoint в центре окна должен попасть в игру)
function ForceForeground {
    for ($i = 0; $i -lt 5; $i++) {
        $null = [Pm126]::SetForegroundWindow($h)
        $null = [Pm126]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003) # HWND_TOPMOST, NOSIZE|NOMOVE
        $null = [Pm126]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0003) # HWND_NOTOPMOST
        Start-Sleep -Milliseconds 150
        $ctr = ToClient 700 450
        $ptw = New-Object 'Pm126+POINT'; $ptw.X = $ctr[0]; $ptw.Y = $ctr[1]
        $null = [Pm126]::ClientToScreen($h, [ref]$ptw)
        if ([WinInput]::GetForegroundWindow() -eq $h -and [Pm126]::WindowFromPoint($ptw) -eq $h) {
            Write-Output "focus ok (try $($i+1))"; return $true
        }
    }
    $null = [Pm126]::ShowWindow($h, 6)
    Start-Sleep -Milliseconds 200
    $null = [Pm126]::ShowWindow($h, 9)
    Start-Sleep -Milliseconds 300
    $ctr = ToClient 700 450
    $ptw = New-Object 'Pm126+POINT'; $ptw.X = $ctr[0]; $ptw.Y = $ctr[1]
    $null = [Pm126]::ClientToScreen($h, [ref]$ptw)
    if ([WinInput]::GetForegroundWindow() -eq $h -and [Pm126]::WindowFromPoint($ptw) -eq $h) {
        Write-Output 'focus ok (minimize/restore)'; return $true
    }
    Write-Output 'FOCUS FAILED'
    return $false
}
$null = [Pm126]::SetForegroundWindow($h)
if ([WinInput]::GetForegroundWindow() -ne $h) { Start-Sleep -Milliseconds 200; $null = [Pm126]::SetForegroundWindow($h) }
Start-Sleep -Milliseconds 400
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
Log ("win {0}x{1}" -f ($r.Right - $r.Left), ($r.Bottom - $r.Top))
Write-Output ("started pid {0} hwnd {1} win {2}x{3}" -f $p.Id, $h, ($r.Right - $r.Left), ($r.Bottom - $r.Top))

function Snap($name) {
    $w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Black)
    $hdc = $g.GetHdc()
    $ok = [WinInput]::PrintWindow($h, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $Out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("snap {0} ok={1}" -f $name, $ok)
}
function ToScreen($x, $y) { [WinInput]::SetCursorPos($r.Left + [int]$x, $r.Top + [int]$y) | Out-Null }
# Начало клиентской области окна (для координат сообщений мыши)
$cp0 = New-Object 'Pm126+POINT'
$cp0.X = 0; $cp0.Y = 0
$null = [Pm126]::ClientToScreen($h, [ref]$cp0)
function ToClient($x, $y) {
    return , @((($r.Left + [int]$x) - $cp0.X), (($r.Top + [int]$y) - $cp0.Y))
}
function Down { [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero) }
function Up { [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero) }
$keys = @{
  'P' = @(0x50,0x19); 'R' = @(0x52,0x13); 'D1' = @(0x31,0x02); 'D2' = @(0x32,0x03);
  'D3' = @(0x33,0x04); 'PERIOD' = @(0xBE,0x34); 'COMMA' = @(0xBC,0x33); 'H' = @(0x48,0x23)
}
function Key($name) {
    $pair = $keys[$name.ToUpperInvariant()]
    if (-not $pair) { Write-Output "UNKNOWN KEY $name"; return }
    [Pm126]::KeyDown($h, $pair[0], $pair[1])
    Start-Sleep -Milliseconds 80
    [Pm126]::KeyUp($h, $pair[0], $pair[1])
    Start-Sleep -Milliseconds 600
    Write-Output ("key {0}" -f $name)
}
# Свободное вращение: Shift + левая кнопка, перетаскивание из (cx,cy) на (dx,dy).
# Реальная инъекция (рецепт ui-automation.md); ForceForeground перед шагом поднимает
# окно игры в z-порядке (браузер DSH перекрывает экран).
function Rotate($cx, $cy, $dx, $dy) {
    ToScreen $cx $cy
    Start-Sleep -Milliseconds 200
    [Pm126]::ShiftDown()
    Write-Output ("shift sent={0}" -f [Pm126]::LastSent)
    Start-Sleep -Milliseconds 150
    Down
    Start-Sleep -Milliseconds 80
    $steps = 10
    for ($i = 1; $i -le $steps; $i++) {
        ToScreen ($cx + [int]($dx * $i / $steps)) ($cy + [int]($dy * $i / $steps))
        Start-Sleep -Milliseconds 40
    }
    Start-Sleep -Milliseconds 80
    Up
    Start-Sleep -Milliseconds 100
    [Pm126]::ShiftUp()
    Start-Sleep -Milliseconds 600
    Write-Output ("rotate {0},{1} d {2},{3}" -f $cx, $cy, $dx, $dy)
}
try {
  foreach ($step in $Steps.Split(';')) {
    if ($step.Trim() -eq '') { continue }
    $parts = $step.Split(':')
    $cmd = $parts[0]; $arg = if ($parts.Count -gt 1) { $parts[1] } else { '' }
    switch ($cmd) {
      'key'   { $fg = ForceForeground; Write-Output ("fg={0}" -f $fg); Key $arg }
      'wait'  { Start-Sleep -Milliseconds ([int]$arg); Write-Output ("wait {0}" -f $arg) }
      'snap'  { Snap $arg }
      'move' {
        $xy = $arg.Split(',')
        ToScreen ([int]$xy[0]) ([int]$xy[1])
        Start-Sleep -Milliseconds 400
        Write-Output ("move {0}" -f $arg)
      }
      'click' {
        $xy = $arg.Split(',')
        ToScreen ([int]$xy[0]) ([int]$xy[1])
        Start-Sleep -Milliseconds 120
        Down; Start-Sleep -Milliseconds 60; Up
        Start-Sleep -Milliseconds 600
        Write-Output ("click {0}" -f $arg)
      }
      'wheel' {
        $d = if ([int]$arg -gt 0) { 120 } else { 4294967176 }
        $n = [Math]::Max(1, [Math]::Abs([int]$arg))
        foreach ($i in 1..$n) { [WinInput]::mouse_event(0x0800, 0, 0, [uint32]$d, [UIntPtr]::Zero); Start-Sleep -Milliseconds 200 }
        Start-Sleep -Milliseconds 400
        Write-Output ("wheel {0}" -f $arg)
      }
      'rotate' {
        $fg = ForceForeground; Write-Output ("fg={0}" -f $fg)
        $xy = $arg.Split(',')
        Rotate ([int]$xy[0]) ([int]$xy[1]) ([int]$xy[2]) ([int]$xy[3])
      }
      default { Write-Output "UNKNOWN CMD $cmd" }
    }
  }
  if ($Cycles -gt 0) {
    for ($i = 1; $i -le $Cycles; $i++) {
      Key 'P'   # ход
      Start-Sleep -Milliseconds 3000
      Key 'P'   # пауза
      Snap ("cycle{0:d2}.png" -f $i)
    }
  }
}
finally {
  Log 'finally'
  if (-not $KeepRunning) {
    Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
    Write-Output 'game stopped'
  }
}
