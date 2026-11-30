<#
.SYNOPSIS
Публикует игру KosmoBoy и консоль одним проходом: папка с версией, подпись .exe,
архив и SHA256SUMS.txt.

.DESCRIPTION
Скрипт делает всё, что нужно для локальной поставки:

  1. читает версию из Directory.Build.props (или берёт её из -Version);
  2. запускает dotnet publish для src/KosmoBoy.App и src/KosmoBoy.Cli в
     artifacts/publish/kosmoboy-<версия>-win-x64 — папка пересоздаётся;
  3. подписывает KosmoBoy.exe и kosmoboy-cli.exe сертификатом из
     %USERPROFILE%\.kosmoboy-signing (SHA256 и метка времени) и проверяет,
     что подпись проходит (на этой машине — Valid);
  4. упаковывает папку в kosmoboy-<версия>-win-x64.zip;
  5. пишет SHA256SUMS.txt с хешами архива и обоих .exe.

Перед первым запуском создайте сертификат: scripts\New-SigningCertificate.ps1.

.PARAMETER SkipSign
Собрать и упаковать без подписи (например, на машине без сертификата).

.PARAMETER AllowUntrustedCertificate
Подписать, но не требовать Valid: подойдёт, если сертификат ещё не установлен
в доверенные. На чужой машине такая подпись даёт UntrustedRoot.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1 -Version 0.2.0 -SkipSign
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$OutputRoot = 'artifacts/publish',
    [string]$SigningDirectory = (Join-Path $env:USERPROFILE '.kosmoboy-signing'),
    [string]$PfxPath,
    [string]$PasswordFile,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [switch]$SkipSign,
    [switch]$SkipArchive,
    [switch]$NoTimestamp,
    [switch]$AllowUntrustedCertificate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$runtime = 'win-x64'
if ([System.IO.Path]::IsPathRooted($OutputRoot)) {
    $publishRoot = [System.IO.Path]::GetFullPath($OutputRoot)
}
else {
    $publishRoot = [System.IO.Path]::GetFullPath((Join-Path $repoRoot $OutputRoot))
}

function Read-VersionFromProps([string]$Path) {
    if (-not (Test-Path $Path)) {
        return $null
    }

    [xml]$props = Get-Content -Raw -Path $Path
    $node = $props.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($node) {
        return $node.InnerText.Trim()
    }

    return $null
}

function Invoke-DotNetPublish([string]$Project, [string]$OutputDir, [string]$PackageVersion, [string]$RuntimeIdentifier) {
    $arguments = @(
        'publish', $Project,
        '-c', 'Release',
        '-r', $RuntimeIdentifier,
        '--self-contained',
        '-o', $OutputDir,
        "-p:Version=$PackageVersion"
    ) + $auditOffArguments

    Write-Host ("dotnet " + ($arguments -join ' '))
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish завершился с кодом $LASTEXITCODE."
    }
}

function Read-SigningPassword([string]$File) {
    if (-not (Test-Path $File)) {
        throw "Нет файла с паролем PFX: $File. Создайте сертификат scripts\New-SigningCertificate.ps1 или укажите -PasswordFile."
    }

    $raw = [System.IO.File]::ReadAllText($File).Trim()
    if ($File.EndsWith('.dpapi', [System.StringComparison]::OrdinalIgnoreCase)) {
        Add-Type -AssemblyName System.Security
        $protected = [Convert]::FromBase64String($raw)
        $plain = [System.Security.Cryptography.ProtectedData]::Unprotect(
            $protected,
            $null,
            [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
        return [System.Text.Encoding]::UTF8.GetString($plain)
    }

    return $raw
}

function Set-FileSignature([string]$File, [System.Security.Cryptography.X509Certificates.X509Certificate2]$Certificate) {
    $parameters = @{
        FilePath      = $File
        Certificate   = $Certificate
        HashAlgorithm = 'SHA256'
    }

    if (-not $NoTimestamp -and $TimestampUrl) {
        $parameters['TimestampServer'] = $TimestampUrl
    }

    Set-AuthenticodeSignature @parameters -ErrorAction Stop | Out-Null
}

if (-not $Version) {
    $Version = Read-VersionFromProps -Path (Join-Path $repoRoot 'Directory.Build.props')
}

if (-not $Version) {
    throw 'Не удалось прочитать версию из Directory.Build.props; задайте её через -Version.'
}

$publishRootWithSeparator = $publishRoot.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
$outDir = [System.IO.Path]::GetFullPath((Join-Path $publishRoot "kosmoboy-$Version-$runtime"))
$zipPath = $null

if (-not $outDir.StartsWith($publishRootWithSeparator, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Отказ пересоздавать папку вне $publishRoot : $outDir"
}

if (-not (Test-Path $publishRoot)) {
    New-Item -ItemType Directory -Force -Path $publishRoot | Out-Null
}

if (Test-Path $outDir) {
    # Републикация той же версии пересоздаёт папку вместе с пользовательским
    # состоянием панелей — спасаем его во временную папку (тикет 99).
    $stashPath = Join-Path ([System.IO.Path]::GetTempPath()) 'kosmoboy-layouts-backup.json'
    if (Test-Path $stashPath) {
        Remove-Item -Path $stashPath -Force
    }

    $staleState = Join-Path $outDir 'ui/layouts.json'
    if (Test-Path $staleState) {
        Copy-Item -Path $staleState -Destination $stashPath -Force
        Write-Host "Сохранил ui/layouts.json во временную папку перед пересозданием: $stashPath"
    }

    Write-Host "Удаляю старую папку $outDir"
    Remove-Item -Path $outDir -Recurse -Force
}

# Телеметрия Avalonia пишет в %LOCALAPPDATA% и падает в песочнице без доступа туда.
$env:AVALONIA_TELEMETRY_OPTOUT = '1'

# Аудит уязвимостей NuGet ходит по сети на api.nuget.org — в песочнице это даёт NU1900/NU1301.
# Восстановление идёт из уже согретого глобального кэша (%USERPROFILE%\.nuget\packages) офлайн.
$auditOffArguments = @('-p:NuGetAudit=false')

Invoke-DotNetPublish -Project (Join-Path $repoRoot 'src/KosmoBoy.App/KosmoBoy.App.csproj') -OutputDir $outDir -PackageVersion $Version -RuntimeIdentifier $runtime
Invoke-DotNetPublish -Project (Join-Path $repoRoot 'src/KosmoBoy.Cli/KosmoBoy.Cli.csproj') -OutputDir $outDir -PackageVersion $Version -RuntimeIdentifier $runtime

# Состояние панелей (ui/layouts.json) — пользовательский файл рядом с .exe.
# dotnet publish кладёт туда дефолт из content/ui, поэтому после публикации
# перезаписываем его копией из предыдущей папки (тикет 99), чтобы раскладка
# панелей пережила обновление сборки. Нет предыдущей папки или файла —
# остаётся дефолт, это не ошибка.
function Copy-PanelState([string]$NewOutDir) {
    $stateRelative = Join-Path 'ui' 'layouts.json'
    $destination = Join-Path $NewOutDir $stateRelative

    # Состояние, спасённое перед пересозданием этой же папки, — самый свежий
    # источник; предыдущая папка другой версии — запасной вариант.
    $stashPath = Join-Path ([System.IO.Path]::GetTempPath()) 'kosmoboy-layouts-backup.json'
    if (Test-Path $stashPath) {
        $destinationDirectory = Split-Path -Parent $destination
        if (-not (Test-Path $destinationDirectory)) {
            New-Item -ItemType Directory -Force -Path $destinationDirectory | Out-Null
        }

        Copy-Item -Path $stashPath -Destination $destination -Force -ErrorAction Stop
        Remove-Item -Path $stashPath -Force
        Write-Host "Вернул состояние панелей из временной папки: ui/layouts.json."
        return
    }

    $pattern = '^kosmoboy-(\d+(?:\.\d+){1,3})-win-x64$'
    $candidates = @()
    foreach ($dir in (Get-ChildItem -Path $publishRoot -Directory)) {
        if ($dir.FullName -eq $NewOutDir) {
            continue
        }

        if ($dir.Name -match $pattern) {
            $candidates += [pscustomobject]@{ Directory = $dir; Version = [version]$Matches[1] }
        }
    }

    $previous = $candidates |
        Sort-Object -Property Version -Descending |
        Select-Object -First 1

    if (-not $previous) {
        Write-Host 'Предыдущая папка публикации не найдена — состояние панелей не переносится.'
        return
    }

    $source = Join-Path $previous.Directory.FullName $stateRelative
    if (-not (Test-Path $source)) {
        Write-Host "В предыдущей папке $($previous.Directory.FullName) нет ui/layouts.json — состояние панелей не переносится."
        return
    }

    $destinationDirectory = Split-Path -Parent $destination
    if (-not (Test-Path $destinationDirectory)) {
        New-Item -ItemType Directory -Force -Path $destinationDirectory | Out-Null
    }

    Copy-Item -Path $source -Destination $destination -Force -ErrorAction Stop
    Write-Host "Перенёс состояние панелей из $($previous.Directory.FullName): ui/layouts.json (копия, предыдущая версия не тронута)."
}

Copy-PanelState -NewOutDir $outDir

$exeNames = @('KosmoBoy.exe', 'kosmoboy-cli.exe')

if (-not $SkipSign) {
    if (-not $PfxPath) {
        $PfxPath = Join-Path $SigningDirectory 'kosmoboy-codesign.pfx'
    }

    if (-not $PasswordFile) {
        $dpapiPassword = Join-Path $SigningDirectory 'pfx-password.dpapi'
        $plainPassword = Join-Path $SigningDirectory 'pfx-password.txt'
        if (Test-Path $dpapiPassword) {
            $PasswordFile = $dpapiPassword
        }
        elseif (Test-Path $plainPassword) {
            $PasswordFile = $plainPassword
        }
        else {
            $PasswordFile = $dpapiPassword
        }
    }

    if (-not (Test-Path $PfxPath)) {
        throw "Нет PFX: $PfxPath. Создайте сертификат scripts\New-SigningCertificate.ps1 или укажите -PfxPath."
    }

    $password = Read-SigningPassword -File $PasswordFile
    $certificate = New-Object -TypeName System.Security.Cryptography.X509Certificates.X509Certificate2 `
        -ArgumentList @(
            $PfxPath,
            $password,
            [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)

    foreach ($name in $exeNames) {
        $exe = Join-Path $outDir $name
        if (-not (Test-Path $exe)) {
            throw "После публикации нет файла $name."
        }

        Write-Host "Подписываю $name"
        Set-FileSignature -File $exe -Certificate $certificate

        $signature = Get-AuthenticodeSignature -FilePath $exe
        if ($signature.Status -eq 'Valid') {
            if (-not $NoTimestamp -and $TimestampUrl -and -not $signature.TimeStamperCertificate) {
                throw "Подпись $name без метки времени: сервер $TimestampUrl её не поставил. Повторите с -NoTimestamp, если метка не нужна."
            }

            Write-Host "  подпись: Valid, издатель $($signature.SignerCertificate.Subject)"
        }
        elseif ($AllowUntrustedCertificate) {
            Write-Warning "  подпись есть, но цепочка не доверена: $($signature.Status) — $($signature.StatusMessage)"
        }
        else {
            throw "Подпись $name не прошла проверку: $($signature.Status) — $($signature.StatusMessage). Установите сертификат (scripts\New-SigningCertificate.ps1) или повторите с -AllowUntrustedCertificate."
        }
    }
}

if (-not $SkipArchive) {
    $zipPath = "$outDir.zip"
    if (Test-Path $zipPath) {
        Remove-Item -Path $zipPath -Force
    }

    Write-Host "Упаковываю $zipPath"
    Compress-Archive -Path $outDir -DestinationPath $zipPath -CompressionLevel Optimal -ErrorAction Stop
}

$sumsPath = Join-Path $publishRoot 'SHA256SUMS.txt'
$targets = @()
if ($zipPath -and (Test-Path $zipPath)) {
    $targets += $zipPath
}

foreach ($name in $exeNames) {
    $targets += (Join-Path $outDir $name)
}

$lines = @()
foreach ($target in $targets) {
    $hash = (Get-FileHash -Path $target -Algorithm SHA256).Hash.ToLowerInvariant()
    $relative = $target.Substring($publishRoot.Length).TrimStart([char[]]@('\', '/')).Replace('\', '/')
    $lines += "$hash  $relative"
}

[System.IO.File]::WriteAllLines($sumsPath, [string[]]$lines, [System.Text.Encoding]::ASCII)

Write-Host ''
Write-Host "Публикация готова: $outDir"
if ($zipPath -and (Test-Path $zipPath)) {
    Write-Host "Архив: $zipPath"
}

Write-Host "Контрольные суммы: $sumsPath"
