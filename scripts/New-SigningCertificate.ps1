<#
.SYNOPSIS
Создаёт локальный сертификат подписи кода KosmoBoy и делает его доверенным.

.DESCRIPTION
Самоподписанный (self-signed, то есть подписанный сам собой) сертификат для подписи
сборок игры на этой машине. Ничего не публикуется и не покупается: сертификат нужен,
чтобы Windows не показывала предупреждение о неизвестном издателе при запуске
локальных сборок.

Файлы сертификата лежат вне репозитория, в $env:USERPROFILE\.kosmoboy-signing:
  kosmoboy-codesign.pfx — закрытый ключ, защищённый паролем;
  kosmoboy-codesign.cer — открытая часть для установки в доверенные;
  pfx-password.dpapi — пароль PFX, зашифрованный DPAPI (или pfx-password.txt,
                        если DPAPI недоступен).

Сертификат ставится в хранилища текущего пользователя «Доверенные корневые центры»
и «Доверенные издатели», поэтому Get-AuthenticodeSignature на этой машине даёт Valid.

.PARAMETER SkipTrust
Создать сертификат, но не устанавливать доверие: тогда подпись даёт UntrustedRoot.

.PARAMETER TrustOnly
Не создавать сертификат, только установить доверие к уже существующему .cer.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\New-SigningCertificate.ps1
#>
[CmdletBinding()]
param(
    [string]$Subject = 'CN=KosmoBoy Local Build, O=KosmoBoy',
    [string]$OutDir = (Join-Path $env:USERPROFILE '.kosmoboy-signing'),
    [int]$Years = 5,
    [string]$Password,
    [switch]$SkipTrust,
    [switch]$TrustOnly,
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$outDirFull = [System.IO.Path]::GetFullPath($OutDir)
$pfxPath = Join-Path $outDirFull 'kosmoboy-codesign.pfx'
$cerPath = Join-Path $outDirFull 'kosmoboy-codesign.cer'
$passwordPath = Join-Path $outDirFull 'pfx-password.dpapi'
$plainPasswordPath = Join-Path $outDirFull 'pfx-password.txt'
$passwordFile = $passwordPath

function New-RandomPassword {
    $bytes = New-Object byte[] 24
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
    }
    finally {
        $rng.Dispose()
    }

    return [Convert]::ToBase64String($bytes)
}

function Save-SigningPassword([string]$Secret, [string]$Path, [string]$PlainPath) {
    try {
        Add-Type -AssemblyName System.Security
        $plain = [System.Text.Encoding]::UTF8.GetBytes($Secret)
        $protected = [System.Security.Cryptography.ProtectedData]::Protect(
            $plain,
            $null,
            [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
        [System.IO.File]::WriteAllText(
            $Path,
            [Convert]::ToBase64String($protected),
            [System.Text.Encoding]::ASCII)
        if (Test-Path $PlainPath) {
            Remove-Item $PlainPath -Force
        }

        return $Path
    }
    catch {
        Write-Warning "DPAPI недоступен ($($_.Exception.Message)); пароль сохранён открытым текстом в $PlainPath."
        [System.IO.File]::WriteAllText($PlainPath, $Secret, [System.Text.Encoding]::UTF8)
        if (Test-Path $Path) {
            Remove-Item $Path -Force
        }

        return $PlainPath
    }
}

function Install-TrustedCertificate([string]$CertificatePath) {
    foreach ($storeName in @('Root', 'TrustedPublisher')) {
        $storePath = "Cert:\CurrentUser\$storeName"
        try {
            Import-Certificate -FilePath $CertificatePath -CertStoreLocation $storePath -ErrorAction Stop | Out-Null
            Write-Host "Сертификат добавлен в $storePath"
        }
        catch {
            Write-Warning "Import-Certificate не сработал для $storePath ($($_.Exception.Message)); пробую certutil."
            $certutilOutput = certutil -user -addstore -f $storeName $CertificatePath 2>&1
            if ($LASTEXITCODE -ne 0) {
                throw "Не удалось добавить сертификат в ${storePath}: код $LASTEXITCODE. $certutilOutput"
            }

            Write-Host "Сертификат добавлен в $storePath через certutil"
        }
    }
}

function Assert-TrustedChain([System.Security.Cryptography.X509Certificates.X509Certificate2]$Certificate) {
    $chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
    if ($chain.Build($Certificate)) {
        Write-Host 'Проверка цепочки: сертификат доверенный.'
        return
    }

    $details = ($chain.ChainStatus | ForEach-Object { $_.StatusInformation.Trim() }) -join '; '
    throw "Сертификат не проходит проверку цепочки: $details"
}

if (-not (Test-Path $outDirFull)) {
    New-Item -ItemType Directory -Force -Path $outDirFull | Out-Null
}

if ($TrustOnly) {
    if (-not (Test-Path $cerPath)) {
        throw "Нет файла $cerPath — сначала создайте сертификат без -TrustOnly."
    }

    $cert = New-Object -TypeName System.Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList $cerPath
    Install-TrustedCertificate -CertificatePath $cerPath
}
else {
    if ((Test-Path $pfxPath) -and -not $Force) {
        throw "Сертификат уже лежит в $pfxPath. Повторный выпуск — с -Force; только доверие — с -TrustOnly."
    }

    if (-not $Password) {
        $Password = New-RandomPassword
    }

    $secure = ConvertTo-SecureString -String $Password -AsPlainText -Force

    Write-Host "Создаю сертификат подписи кода: $Subject"
    $cert = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $Subject `
        -FriendlyName 'KosmoBoy local build signing' `
        -CertStoreLocation 'Cert:\CurrentUser\My' `
        -KeyAlgorithm RSA `
        -KeyLength 3072 `
        -KeyExportPolicy Exportable `
        -NotAfter (Get-Date).AddYears($Years) `
        -ErrorAction Stop

    Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $secure -ErrorAction Stop | Out-Null
    Export-Certificate -Cert $cert -FilePath $cerPath -ErrorAction Stop | Out-Null
    $passwordFile = Save-SigningPassword -Secret $Password -Path $passwordPath -PlainPath $plainPasswordPath

    if (-not $SkipTrust) {
        Install-TrustedCertificate -CertificatePath $cerPath
    }
}

if (-not $SkipTrust) {
    Assert-TrustedChain -Certificate $cert
}

[pscustomobject]@{
    Subject      = $cert.Subject
    Thumbprint   = $cert.Thumbprint
    NotAfter     = $cert.NotAfter
    Pfx          = $pfxPath
    Cer          = $cerPath
    PasswordFile = $passwordFile
    Trusted      = (-not $SkipTrust)
} | Format-List
