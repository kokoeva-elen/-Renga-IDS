<#
.SYNOPSIS
  Установка (или удаление) плагина Renga IDS Checker.

.DESCRIPTION
  Копирует artifacts\RengaIdsChecker\ в <папка Renga>\Plugins\RengaIdsChecker.
  Правила:
    * создаётся и меняется ТОЛЬКО папка Plugins\RengaIdsChecker; другие плагины не затрагиваются;
    * если папка RengaIdsChecker уже есть, но в ней нет RengaIdsChecker.rndesc, установка прерывается
      (папка не наша — ничего не перезаписываем);
    * реестр не меняется;
    * Renga должна быть закрыта (иначе файлы плагина заняты);
    * для Program Files нужны права администратора — скрипт спросит и перезапустит себя через UAC.

.PARAMETER RengaDir
  Папка установки Renga (где лежит Renga.exe). По умолчанию ищется в Program Files.

.PARAMETER Uninstall
  Удалить папку Plugins\RengaIdsChecker (только если это наш плагин).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File install.ps1

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File install.ps1 -RengaDir "C:\Program Files\Renga Professional"
#>
[CmdletBinding()]
param(
    [string]$RengaDir,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$source = Join-Path $root 'artifacts\RengaIdsChecker'
$pluginName = 'RengaIdsChecker'

# ---------- Папка Renga ----------
if (-not $RengaDir) {
    $candidates = @(
        "$env:ProgramFiles\Renga Professional",
        "$env:ProgramFiles\Renga",
        "$env:ProgramFiles\Renga Standard"
    ) | Where-Object { Test-Path (Join-Path $_ 'Renga.exe') }
    if (@($candidates).Count -eq 0) { throw 'Renga не найдена в Program Files. Укажите папку параметром -RengaDir.' }
    if (@($candidates).Count -gt 1) {
        Write-Host 'Найдено несколько установок Renga:'
        $i = 0
        foreach ($c in $candidates) { $i++; Write-Host "  $i. $c" }
        $n = Read-Host 'Номер установки'
        $RengaDir = @($candidates)[[int]$n - 1]
    }
    else {
        $RengaDir = @($candidates)[0]
    }
}

if (-not (Test-Path (Join-Path $RengaDir 'Renga.exe'))) { throw "В папке нет Renga.exe: $RengaDir" }
$rengaVersion = (Get-Item (Join-Path $RengaDir 'RengaCOMAPI.dll') -ErrorAction SilentlyContinue).VersionInfo.FileVersion
$target = Join-Path $RengaDir "Plugins\$pluginName"
Write-Host "Renga: $RengaDir (версия $rengaVersion)"
Write-Host "Папка плагина: $target"

# ---------- Проверки ----------
if (Get-Process -Name 'Renga' -ErrorAction SilentlyContinue) {
    throw 'Renga запущена. Закройте Renga (сохранив проекты) и запустите скрипт снова.'
}

if ((Test-Path -LiteralPath $target) -and -not (Test-Path -LiteralPath (Join-Path $target "$pluginName.rndesc"))) {
    throw "Папка $target уже существует, но не содержит $pluginName.rndesc — это не наш плагин. Ничего не меняю."
}

if (-not $Uninstall) {
    foreach ($f in @("$pluginName.dll", "$pluginName.rndesc", 'Interop.Renga.dll', 'Renga.NET8.PluginUtility.dll')) {
        if (-not (Test-Path (Join-Path $source $f))) { throw "Нет $f в $source. Сначала выполните build.ps1." }
    }
}

# ---------- Права администратора ----------
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$probe = Join-Path $RengaDir 'Plugins'
$canWrite = $false
try {
    $tmpFile = Join-Path $probe ('.write_test_' + [Guid]::NewGuid().ToString('N'))
    [IO.File]::WriteAllText($tmpFile, '')
    Remove-Item -LiteralPath $tmpFile -Force
    $canWrite = $true
}
catch { $canWrite = $false }

if (-not $canWrite -and -not $isAdmin) {
    $answer = Read-Host "Для записи в '$probe' нужны права администратора. Перезапустить скрипт с повышением прав (UAC)? [Y/N]"
    if ($answer -notmatch '^[YyДд]') { throw 'Установка отменена.' }
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-NoExit', '-File', "`"$PSCommandPath`"", '-RengaDir', "`"$RengaDir`"")
    if ($Uninstall) { $argList += '-Uninstall' }
    Start-Process -FilePath "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList $argList -Verb RunAs
    return
}

# ---------- Удаление ----------
if ($Uninstall) {
    if (Test-Path -LiteralPath $target) {
        Remove-Item -LiteralPath $target -Recurse -Force
        Write-Host "Плагин удалён: $target" -ForegroundColor Green
    }
    else {
        Write-Host 'Плагин не установлен.'
    }
    return
}

# ---------- Установка ----------
if (Test-Path -LiteralPath $target) {
    # Обновление: заменяем только содержимое нашей папки.
    Get-ChildItem -LiteralPath $target -Force | Remove-Item -Recurse -Force
}
else {
    New-Item -ItemType Directory -Path $target | Out-Null
}

Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse -Force
Get-ChildItem -LiteralPath $target | Format-Table Name, Length -AutoSize
Write-Host "Плагин установлен: $target" -ForegroundColor Green
Write-Host 'Запустите Renga: на основной панели появится кнопка «IDS Checker».'
Write-Host "Журнал плагина: $env:LOCALAPPDATA\RengaIdsChecker\logs\plugin.log"
Write-Host "Журнал Renga:   $env:LOCALAPPDATA\Renga Software\Renga Professional\AecApp.log"
