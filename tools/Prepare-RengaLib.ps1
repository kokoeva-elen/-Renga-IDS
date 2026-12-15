<#
.SYNOPSIS
  Готовит папку lib\ для сборки Renga IDS Checker без Visual Studio.

.DESCRIPTION
  1. Генерирует lib\Interop.Renga.dll из библиотеки типов Renga (по умолчанию RengaSDK_9.4\tlb\RengaCOMAPI.tlb)
     через System.Runtime.InteropServices.TypeLibConverter — так же, как это делает COMFileReference
     в Visual Studio: сборка «Interop.Renga» 1.0.0.0 без строгого имени, пространство имён Renga,
     массивы SAFEARRAY -> типизированные массивы (int[]), без флага SafeArrayAsSystemArray.
  2. Копирует lib\Renga.NET8.PluginUtility.dll из RengaSDK_9.4\Net.

  Ничего не устанавливает и не меняет вне папки lib\ этого решения. Реестр не трогает
  (библиотека типов загружается с REGKIND_NONE).

  TypeLibConverter есть только в .NET Framework, поэтому скрипт работает в Windows PowerShell 5.1
  (powershell.exe). Если запустить его из PowerShell 7 (pwsh), он перезапустит себя в powershell.exe.

.PARAMETER SdkDir
  Папка Renga SDK. По умолчанию — ..\RengaSDK_9.4 рядом с папкой решения.

.PARAMETER TypeLib
  Явный путь к библиотеке типов: .tlb из SDK или RengaCOMAPI.dll установленной Renga
  (её встроенная библиотека типов — компиляция покажет, если код использует члены API новее установленной версии).

.PARAMETER Force
  Пересоздать файлы, даже если они уже есть.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\Prepare-RengaLib.ps1

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\Prepare-RengaLib.ps1 -TypeLib "C:\Program Files\Renga Professional\RengaCOMAPI.dll" -Force
#>
[CmdletBinding()]
param(
    [string]$SdkDir,
    [string]$TypeLib,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -eq 'Core') {
    Write-Host 'PowerShell 7 не поддерживает TypeLibConverter — перезапуск в Windows PowerShell 5.1...'
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath)
    if ($SdkDir) { $argList += @('-SdkDir', $SdkDir) }
    if ($TypeLib) { $argList += @('-TypeLib', $TypeLib) }
    if ($Force) { $argList += '-Force' }
    & "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" @argList
    exit $LASTEXITCODE
}

if (-not [Environment]::Is64BitProcess) {
    throw 'Запустите 64-битный Windows PowerShell (Renga — 64-битное приложение).'
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$libDir = Join-Path $repoRoot 'lib'
if (-not $SdkDir) { $SdkDir = Join-Path (Split-Path -Parent $repoRoot) 'RengaSDK_9.4' }
if (-not $TypeLib) { $TypeLib = Join-Path $SdkDir 'tlb\RengaCOMAPI.tlb' }
$utilitySource = Join-Path $SdkDir 'Net\Renga.NET8.PluginUtility.dll'

foreach ($p in @($TypeLib, $utilitySource)) {
    if (-not (Test-Path -LiteralPath $p)) {
        throw "Не найден файл: $p`nУкажите папку SDK параметром -SdkDir или библиотеку типов параметром -TypeLib."
    }
}

New-Item -ItemType Directory -Force -Path $libDir | Out-Null
$interopPath = Join-Path $libDir 'Interop.Renga.dll'
$utilityPath = Join-Path $libDir 'Renga.NET8.PluginUtility.dll'

# ---------- 1. Interop.Renga.dll ----------
if ((Test-Path -LiteralPath $interopPath) -and -not $Force) {
    Write-Host "Interop.Renga.dll уже есть (для пересоздания: -Force): $interopPath"
}
else {
    Write-Host "Генерация Interop.Renga.dll из $TypeLib"
    $source = @'
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

public static class RengaInteropGenerator
{
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void LoadTypeLibEx(string szFile, int regkind, out ITypeLib pptlib);

    private sealed class Sink : ITypeLibImporterNotifySink
    {
        private readonly string referenceDirectory;

        public Sink(string referenceDirectory)
        {
            this.referenceDirectory = referenceDirectory;
        }

        public void ReportEvent(ImporterEventKind eventKind, int eventCode, string eventMsg)
        {
            if (eventKind != ImporterEventKind.NOTIF_TYPECONVERTED)
            {
                Console.WriteLine("  [tlb] " + eventMsg);
            }
        }

        // Ссылка на другую библиотеку типов. У Renga это stdole (OLE Automation): оттуда тип GUID,
        // который импортёр всё равно превращает в System.Guid, поэтому в итоговом Interop.Renga
        // ссылки на stdole не остаётся (проверяется после генерации).
        // 1) как Visual Studio — берём основную interop-сборку stdole из GAC;
        // 2) если её нет — конвертируем библиотеку во временную папку (только чтобы импортёр мог продолжить).
        public Assembly ResolveRef(object typeLib)
        {
            var lib = (ITypeLib)typeLib;
            string name;
            string doc;
            int ctx;
            string help;
            lib.GetDocumentation(-1, out name, out doc, out ctx, out help);
            Console.WriteLine("  [tlb] ссылка на библиотеку типов: " + name);

            if (string.Equals(name, "stdole", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var pia = Assembly.Load("stdole, Version=7.0.3300.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a");
                    Console.WriteLine("  [tlb] stdole: основная interop-сборка из GAC (" + pia.Location + ")");
                    return pia;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("  [tlb] stdole из GAC не загружена (" + ex.GetType().Name + "), конвертирую stdole2.tlb во временную папку");
                }
            }

            Directory.CreateDirectory(referenceDirectory);
            string file = name + ".dll";
            var builder = new TypeLibConverter().ConvertTypeLibToAssembly(
                lib, Path.Combine(referenceDirectory, file), TypeLibImporterFlags.None, this, null, null, null, null);
            builder.Save(file);
            return builder;
        }
    }

    public static string Generate(string typeLibPath, string outputDirectory)
    {
        ITypeLib typeLib;
        LoadTypeLibEx(typeLibPath, 2 /* REGKIND_NONE: без записи в реестр */, out typeLib);
        const string fileName = "Interop.Renga.dll";
        string previous = Environment.CurrentDirectory;
        Environment.CurrentDirectory = outputDirectory;
        try
        {
            var converter = new TypeLibConverter();
            // Полный путь: динамическая сборка сохраняется в его папку (Save принимает только имя файла).
            var builder = converter.ConvertTypeLibToAssembly(
                typeLib, Path.Combine(outputDirectory, fileName), TypeLibImporterFlags.None, new Sink(Path.Combine(outputDirectory, "refs")), null, null, "Renga", null);
            builder.Save(fileName);
        }
        finally
        {
            Environment.CurrentDirectory = previous;
        }

        return Path.Combine(outputDirectory, fileName);
    }
}
'@
    Add-Type -TypeDefinition $source -Language CSharp

    # Генерация во временную папку: сборка, загруженная для проверки, блокирует свой файл.
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('RengaInterop_' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp | Out-Null
    $generated = [RengaInteropGenerator]::Generate((Resolve-Path -LiteralPath $TypeLib).Path, $tmp)
    Copy-Item -LiteralPath $generated -Destination $interopPath -Force

    # Проверка результата: имя, версия, отсутствие строгого имени, типизированные массивы.
    $asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($interopPath))
    $name = $asm.GetName()
    $selection = $asm.GetType('Renga.ISelection', $true)
    $returnType = $selection.GetMethod('GetSelectedObjects').ReturnType
    if ($name.Name -ne 'Interop.Renga' -or $name.Version -ne [Version]'1.0.0.0') {
        throw "Неожиданное имя сборки: $($name.FullName)"
    }
    if ($name.GetPublicKeyToken().Length -ne 0) {
        throw 'Сборка получила строгое имя — Renga.NET8.PluginUtility ожидает сборку без него.'
    }
    if ($returnType -ne [int[]]) {
        throw "ISelection.GetSelectedObjects возвращает $returnType, ожидался System.Int32[] (типизированные массивы)."
    }
    $refs = @($asm.GetReferencedAssemblies() | ForEach-Object { $_.Name })
    $extra = @($refs | Where-Object { $_ -ne 'mscorlib' })
    if ($extra.Count -gt 0) {
        # Диагностика: какие типы и члены ссылаются на внешние сборки.
        $usage = New-Object System.Collections.Generic.List[string]
        $isExternal = { param($t) $null -ne $t -and $t.Assembly -ne $asm -and $extra -contains $t.Assembly.GetName().Name }
        $flags = [Reflection.BindingFlags]'Public,NonPublic,Instance,Static,DeclaredOnly'
        foreach ($t in $asm.GetTypes()) {
            if (& $isExternal $t.BaseType) { $usage.Add("$($t.FullName) : базовый тип $($t.BaseType.FullName)") }
            foreach ($i in $t.GetInterfaces()) { if (& $isExternal $i) { $usage.Add("$($t.FullName) : интерфейс $($i.FullName)") } }
            foreach ($f in $t.GetFields($flags)) { if (& $isExternal $f.FieldType) { $usage.Add("$($t.FullName).$($f.Name) : поле $($f.FieldType.FullName)") } }
            foreach ($m in $t.GetMethods($flags)) {
                $rt = $m.ReturnType; if ($rt.HasElementType) { $rt = $rt.GetElementType() }
                if (& $isExternal $rt) { $usage.Add("$($t.FullName).$($m.Name) : возвращает $($m.ReturnType.FullName)") }
                foreach ($pa in $m.GetParameters()) {
                    $pt = $pa.ParameterType; if ($pt.HasElementType) { $pt = $pt.GetElementType() }
                    if (& $isExternal $pt) { $usage.Add("$($t.FullName).$($m.Name)($($pa.Name)) : $($pa.ParameterType.FullName)") }
                    try {
                        foreach ($cad in [Reflection.CustomAttributeData]::GetCustomAttributes($pa)) {
                            foreach ($arg in $cad.ConstructorArguments) { if ($arg.Value -is [Type] -and (& $isExternal $arg.Value)) { $usage.Add("$($t.FullName).$($m.Name)($($pa.Name)) : атрибут typeof($($arg.Value.FullName))") } }
                        }
                    } catch { }
                }
                try {
                    foreach ($cad in [Reflection.CustomAttributeData]::GetCustomAttributes($m)) {
                        if (& $isExternal $cad.Constructor.DeclaringType) { $usage.Add("$($t.FullName).$($m.Name) : атрибут $($cad.Constructor.DeclaringType.FullName)") }
                        foreach ($arg in $cad.ConstructorArguments) { if ($arg.Value -is [Type] -and (& $isExternal $arg.Value)) { $usage.Add("$($t.FullName).$($m.Name) : атрибут typeof($($arg.Value.FullName))") } }
                    }
                } catch { }
            }
            try {
                foreach ($cad in [Reflection.CustomAttributeData]::GetCustomAttributes($t)) {
                    if (& $isExternal $cad.Constructor.DeclaringType) { $usage.Add("$($t.FullName) : атрибут $($cad.Constructor.DeclaringType.FullName)") }
                    foreach ($arg in $cad.ConstructorArguments) { if ($arg.Value -is [Type] -and (& $isExternal $arg.Value)) { $usage.Add("$($t.FullName) : атрибут $($cad.Constructor.DeclaringType.Name)(typeof($($arg.Value.FullName)))") } }
                }
            } catch { }
        }
        Write-Host "Использование внешних сборок ($($usage.Count)):" -ForegroundColor Yellow
        $usage | Select-Object -First 40 | ForEach-Object { Write-Host "  $_" }
        $diagFile = Join-Path $libDir 'interop_external_refs.txt'
        $usage | Set-Content -LiteralPath $diagFile -Encoding UTF8
        Write-Host "Полный список: $diagFile"
        if ($usage.Count -eq 0) {
            Write-Host ("  Ссылка на " + ($extra -join ', ') + " формальная: ни один тип и член Interop.Renga её не использует " +
                "(GUID импортирован как System.Guid). .NET её не загружает — продолжаю.") -ForegroundColor Yellow
        }
        else {
        throw "Interop.Renga ссылается на сборки кроме mscorlib: $($extra -join ', '). Такую interop-сборку плагину пришлось бы поставлять вместе с ними — остановлено."
        }
    }
    $guidType = $asm.GetType('Renga.IModelObject', $true).GetProperty('ObjectType').PropertyType
    if ($guidType -ne [Guid]) {
        throw "IModelObject.ObjectType имеет тип $guidType, ожидался System.Guid."
    }
    $typeCount = $asm.GetTypes().Length
    Write-Host "  OK: $($name.FullName); типов: $typeCount; ссылки: $($refs -join ', '); ISelection.GetSelectedObjects -> $returnType; IModelObject.ObjectType -> $guidType"
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

# ---------- 2. Renga.NET8.PluginUtility.dll ----------
if ((Test-Path -LiteralPath $utilityPath) -and -not $Force) {
    Write-Host "Renga.NET8.PluginUtility.dll уже есть: $utilityPath"
}
else {
    Copy-Item -LiteralPath $utilitySource -Destination $utilityPath -Force
    $v = (Get-Item -LiteralPath $utilityPath).VersionInfo.FileVersion
    Write-Host "Скопирована Renga.NET8.PluginUtility.dll, версия $v"
}

Write-Host "Папка lib готова: $libDir"
