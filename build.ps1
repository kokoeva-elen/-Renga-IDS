<#
.SYNOPSIS
  Сборка Renga IDS Checker: lib\ -> dotnet build -> тесты ядра.

.DESCRIPTION
  Нужен только .NET 8 SDK (версия закреплена в global.json). Visual Studio не требуется.
  Результат — папка artifacts\RengaIdsChecker\ (dll, .rndesc, иконка), её ставит install.ps1.
  Скрипт ничего не устанавливает и не меняет вне папки решения.

.PARAMETER Configuration
  Release (по умолчанию) или Debug.

.PARAMETER RefreshLib
  Пересоздать lib\Interop.Renga.dll и lib\Renga.NET8.PluginUtility.dll.

.PARAMETER TypeLib
  Передаётся в tools\Prepare-RengaLib.ps1 (например, RengaCOMAPI.dll установленной Renga).

.PARAMETER SkipTests
  Не запускать тесты ядра.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build.ps1
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$RefreshLib,
    [string]$TypeLib,
    [string]$SdkDir,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location -LiteralPath $root

function Step([string]$text) { Write-Host ''; Write-Host "=== $text ===" -ForegroundColor Cyan }

# 1. .NET SDK
Step '.NET SDK'
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) { throw 'Не найден dotnet. Нужен .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0' }
$sdkVersion = (& dotnet --version) 2>&1
if ($LASTEXITCODE -ne 0 -or -not ($sdkVersion -like '8.*')) {
    Write-Host (& dotnet --list-sdks | Out-String)
    throw "Нужен .NET 8 SDK (global.json требует 8.0.1xx), найден: $sdkVersion"
}
Write-Host "dotnet $sdkVersion"

# 2. lib\
Step 'Сборки Renga (lib\)'
$needLib = $RefreshLib -or $SdkDir -or $TypeLib -or -not (Test-Path 'lib\Interop.Renga.dll') -or -not (Test-Path 'lib\Renga.NET8.PluginUtility.dll')
if ($needLib) {
    $prepare = Join-Path $root 'tools\Prepare-RengaLib.ps1'
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $prepare, '-Force')
    if ($SdkDir) { $argList += @('-SdkDir', $SdkDir) }
    if ($TypeLib) { $argList += @('-TypeLib', $TypeLib) }
    # Отдельный процесс Windows PowerShell 5.1: TypeLibConverter есть только в .NET Framework.
    & "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" @argList
    if ($LASTEXITCODE -ne 0) { throw 'Prepare-RengaLib.ps1 завершился с ошибкой.' }
}
else {
    Write-Host 'lib\ уже подготовлена (пересоздать: -RefreshLib)'
}

# 3. Сборка плагина
Step "Сборка плагина ($Configuration)"
& dotnet build 'src\RengaIdsChecker.Plugin\RengaIdsChecker.Plugin.csproj' -c $Configuration -nologo
if ($LASTEXITCODE -ne 0) { throw 'Сборка плагина не удалась.' }

# 4. Тесты ядра
if (-not $SkipTests) {
    Step 'Тесты ядра'
    & dotnet run --project 'tests\RengaIdsChecker.Core.Tests\RengaIdsChecker.Core.Tests.csproj' -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'Тесты ядра не прошли.' }
}

# 5. Итог
Step 'Готово'
$out = Join-Path $root 'artifacts\RengaIdsChecker'
$required = @('RengaIdsChecker.dll', 'RengaIdsChecker.rndesc', 'RengaIdsChecker.Core.dll', 'RengaIdsChecker.Renga.dll', 'Interop.Renga.dll', 'Renga.NET8.PluginUtility.dll', 'ids_checker_24.png')
$missing = $required | Where-Object { -not (Test-Path (Join-Path $out $_)) }
if ($missing) { throw "В $out не хватает файлов: $($missing -join ', ')" }
Get-ChildItem -LiteralPath $out | Format-Table Name, Length, LastWriteTime -AutoSize
Write-Host "Плагин собран: $out"
Write-Host 'Установка: powershell -ExecutionPolicy Bypass -File install.ps1'
