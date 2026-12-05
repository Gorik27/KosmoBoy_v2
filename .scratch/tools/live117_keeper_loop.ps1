# Тикет 117: хранитель — перезапускает живое окно игры, если процесс умер.
while ($true) {
    if (-not (Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue)) {
        cmd /c start '' /min 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\live117_keeper.cmd'
    }
    Start-Sleep -Seconds 15
}
