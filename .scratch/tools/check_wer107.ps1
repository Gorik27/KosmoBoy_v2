$since = (Get-Date).AddHours(-2)
$events = Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=$since} -ErrorAction SilentlyContinue |
    Where-Object { $_.Message -match 'KosmoBoy' }
if (-not $events) { Write-Output 'NO KOSMOBOY EVENTS'; exit 0 }
$events | Select-Object -First 6 | ForEach-Object {
    Write-Output ("=== {0} [{1}] id={2}" -f $_.TimeCreated, $_.ProviderName, $_.Id)
    Write-Output ($_.Message.Substring(0, [Math]::Min(1200, $_.Message.Length)))
}
