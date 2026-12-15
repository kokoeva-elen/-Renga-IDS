# lib — сборки Renga для компиляции

Папка заполняется скриптом `tools\Prepare-RengaLib.ps1` (запускается из `build.ps1`):

| Файл | Откуда |
|---|---|
| `Interop.Renga.dll` | генерируется из `RengaSDK_9.4\tlb\RengaCOMAPI.tlb` (TypeLibConverter, как `COMFileReference` в Visual Studio: массивы SAFEARRAY → типизированные массивы `int[]`) |
| `Renga.NET8.PluginUtility.dll` | копируется из `RengaSDK_9.4\Net` |

Обе сборки кладутся рядом с плагином при установке (`Embed Interop Types = False`, требование SDK).
Файлы в эту папку вручную не добавлять и в репозиторий не коммитить.

Сборка проверки совместимости — против библиотеки типов, встроенной в установленную Renga:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -RefreshLib -TypeLib "C:\Program Files\Renga Professional\RengaCOMAPI.dll"
```

Если код использует член API, которого нет в установленной версии, будет ошибка компиляции.
На 29.10.2026 в облаке все 130 обращений плагина к Interop.Renga сверены с библиотекой типов Renga 8.12 (API 2.46): всё есть.
