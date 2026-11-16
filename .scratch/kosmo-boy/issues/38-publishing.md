# 38 — Сборка: подпись .exe самоподписанным сертификатом

Type: task
Status: resolved
Blocked by: —
Label: ready-for-agent

## Что строим

Публикация приложения — самодостаточная папка `artifacts/publish/app-win-x64` (203 МБ),
запускается `KosmoBoy.exe`. Файл не подписан (`Get-AuthenticodeSignature` → `NotSigned`),
в ресурсах версии нет `Company`/`Product`, манифеста приложения нет, шага подписи в
сборке нет, публикация приложения в README не описана. Выбранный способ — свой
код-сигнальный сертификат для локального запуска сборок: он снимает предупреждение на
машинах, где сертификат установлен доверенным, и не требует денег и проверки личности.

## Приёмка

- [x] Сертификат создан и лежит вне репозитория (PFX с паролем и `.cer`);
      в репозиторий не попадают ни ключ, ни пароль.
- [x] `KosmoBoy.exe` и `kosmoboy-cli.exe` подписаны; `Get-AuthenticodeSignature`
      на машине сборки → `Valid`.
- [x] На машине без установленного сертификата подпись даёт `UntrustedRoot` —
      это ожидаемое ограничение, записано в README вместе с инструкцией установки.
- [x] В ресурсах версии заполнены `Company`, `Product`, `FileDescription`,
      `Copyright`, `FileVersion`; добавлен манифест приложения (`asInvoker`,
      DPI awareness).
- [x] Публикация приложения — один скрипт: `dotnet publish` в папку с версией,
      подпись, `Compress-Archive`, `SHA256SUMS.txt`.
- [x] README описывает публикацию, подпись и ограничение самоподписанного варианта.
- [x] Агент может запустить `.exe` игры без подтверждения пользователя.

## Заметки

- Предупреждение — SmartScreen, а не UAC: манифеста с `requireAdministrator` нет,
  приложение запускается как `asInvoker`.
- Самоподписанный сертификат не даёт репутации SmartScreen: для файла, скачанного
  из интернета, предупреждение останется. На данный момент распространять программу не планируется.
- Порядок для локальной машины: создать сертификат в `Cert:\CurrentUser\My`,
  экспортировать PFX и `.cer`, установить `.cer` в «Доверенные корневые центры»
  и «Доверенные издатели», подписывать `signtool sign /fd SHA256 /tr <метка времени>`.
- Подписываются exe-файлы; DLL рядом подписывать не нужно.
- Заодно проверить, что публикация приложения вообще описана: сейчас в README есть
  только публикация консоли, а папка `artifacts/publish/app-win-x64` собрана вручную.
- `artifacts/` в `.gitignore`, поэтому скриншоты и ключи туда класть можно, но ключи
  лучше держать вообще вне рабочей папки.

## Answer

Публикация, подпись и ресурсы версии сделаны; все семь пунктов приёмки закрыты.

**Версия и манифест.** В `Directory.Build.props` появились `Version` 0.1.0, `Company` KosmoBoy, `Product` KosmoBoy и `Copyright`; `FileDescription` задан через `AssemblyTitle` у каждого проекта. У `KosmoBoy.exe` — `src/KosmoBoy.App/app.manifest`: `asInvoker` и `PerMonitorV2`/`PerMonitor`. Проверено на опубликованном exe: `FileVersionInfo` даёт `KosmoBoy | KosmoBoy | KosmoBoy — симулятор космического боя | © 2026 KosmoBoy | 0.1.0.0`, манифест читается из ресурса `RT_MANIFEST` (`level="asInvoker"`, `dpiAware=true/pm`, `dpiAwareness=PerMonitorV2, PerMonitor`).

**Публикация.** `scripts/publish.ps1` читает версию из `Directory.Build.props`, пересоздаёт `artifacts/publish/kosmoboy-0.1.0-win-x64`, публикует туда `KosmoBoy.App` и `KosmoBoy.Cli` (`--self-contained`), подписывает `KosmoBoy.exe` и `kosmoboy-cli.exe` по SHA256 с меткой времени, пакует папку `Compress-Archive` в `kosmoboy-0.1.0-win-x64.zip` и пишет `artifacts/publish/SHA256SUMS.txt` (архив и оба exe). Итог: 253 файла, 204 МБ; архив 73 537 169 байт; хеши сходятся. Параметры: `-Version`, `-SkipSign`, `-SkipArchive`, `-NoTimestamp`, `-TimestampUrl`, `-PfxPath`, `-PasswordFile`, `-OutputRoot`, `-SigningDirectory`, `-AllowUntrustedCertificate`. При включённой метке скрипт проверяет `TimeStamperCertificate` и без неё падает; отключить метку можно только явно, флагом `-NoTimestamp`.

**Сертификат.** `scripts/New-SigningCertificate.ps1` создаёт самоподписанный сертификат `CN=KosmoBoy Local Build, O=KosmoBoy` (RSA 3072, до 16.11.2031, отпечаток `D55D31DB…`) в `Cert:\CurrentUser\My`, кладёт PFX (Personal Information Exchange — файл с закрытым ключом и сертификатом), `.cer` (открытая часть) и пароль под DPAPI (Data Protection API — шифрование с привязкой к учётной записи Windows) в `%USERPROFILE%\.kosmoboy-signing` (вне репозитория), ставит `.cer` в «Доверенные корневые центры» и «Доверенные издатели» текущего пользователя. `-TrustOnly` повторно ставит доверие, `-Force` перевыпускает. Ключ и пароль в git не попадают; `*.pfx`, `*.p12`, `*.cer`, `*.snk`, `*.dpapi` и `pfx-password.txt` добавлены в `.gitignore`.

**Проверено.**

- `dotnet build` — 0 предупреждений, 0 ошибок; 200 тестов, все зелёные (`KosmoBoy.Sim.Tests.exe`; `dotnet test` в песочнице не может поднять именованные каналы — ограничение среды из README).
- `Get-AuthenticodeSignature` на обоих exe → `Valid`, издатель `CN=KosmoBoy Local Build, O=KosmoBoy`, метка времени DigiCert есть.
- До установки доверия те же подписанные файлы давали `Status = UnknownError` с сообщением «A certificate chain processed, but terminated in a root certificate which is not trusted by the trust provider» — это и есть `UntrustedRoot` цепочки; так ведёт себя машина без сертификата. После установки `.cer` те же файлы стали `Valid` без повторной подписи.
- Запуск `artifacts\publish\kosmoboy-0.1.0-win-x64\KosmoBoy.exe` из сессии агента: процесс `KosmoBoy` жив, окно «KosmoBoy — карта», `Responding = True`; запроса администратора и SmartScreen нет (asInvoker + доверенный сертификат).
- `kosmoboy-cli.exe` из опубликованной папки прогоняет `scenarios\ship-korvet.json --burn 500 --until 600` и печатает отчёт.

**Отступления и заметки.**

- В шапке тикета стоял номер 39, а файл назывался 38; исправлено на 38 по вашему выбору.
- `signtool` в системе нет (Windows SDK не установлен), поэтому подпись ставит встроенный `Set-AuthenticodeSignature`; SHA256 и метка времени те же. Если SDK появится, `signtool` можно подключить в `publish.ps1` без изменения контракта скрипта.
- Скриптов два: публикация — один проход (`publish.ps1`), выпуск сертификата — одноразовая подготовка (`New-SigningCertificate.ps1`); тикет требовал «один скрипт» именно для публикации.
- Пароль PFX хранится зашифрованным DPAPI, а не открытым текстом; при недоступном DPAPI скрипт откатывается на `pfx-password.txt` и предупреждает.
- Старые папки `artifacts/publish/app-win-x64`, `win-x64`, `linux-x64` не тронуты: `artifacts/` в `.gitignore`, новая схема — версионная папка.
- Тестов на упаковку нет: у MSBuild-манифеста и скриптов публикации нет шва в ядре; проверка сделана командами выше. Существующие 200 тестов не менялись.
- Во время работы в `.scratch/kosmo-boy/issues/` появился второй файл с номером 38 (`38-prediction-body-frame.md`, рамка прогноза). Он не входит в этот коммит и не тронут; номер 38 по вашему выбору остался за публикацией, файл рамки стоит перенумеровать.