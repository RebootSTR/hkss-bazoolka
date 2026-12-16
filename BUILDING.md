# Сборка Bazoolka

Для сборки нужны PowerShell 7, .NET 10 SDK, локальная установка Hollow Knight: Silksong и отдельный профиль с [BepInExPack Silksong 1.0.3](https://thunderstore.io/c/hollow-knight-silksong/p/silksong_modding/BepInExPack_Silksong/). Проект нацелен на `netstandard2.1` для Unity Mono. HarmonyX и Mono.Cecil входят в загрузчик.

Команды выполняйте из корня репозитория в новом процессе PowerShell. Укажите папку с исполняемым файлом игры и каталог профиля, в котором находится папка `BepInEx`.

```powershell
$gameRoot = Read-Host 'Корневая папка Silksong'
$profileRoot = Read-Host 'Папка профиля модов'
$core = Join-Path $profileRoot 'BepInEx/core'
./package.ps1 -SilksongPath $gameRoot -BepInExCore $core
```

Для сборки без SDK в PowerShell с доступным `Microsoft.CodeAnalysis.CSharp` добавьте `-Roslyn` к последней команде. Этот вариант проверен на Windows x64 с PowerShell 7.7, Steam 1.1.33404 и BepInEx 5.4.23.4.

## Результат

| Файл в `dist/` | Назначение |
|---|---|
| `Bazoolka.dll` | Плагин BepInEx |
| `Bazoolka-<версия>.zip` | Ручная установка |
| `Bazoolka-<версия>-Thunderstore.zip` | Импорт в менеджер и публикация на Thunderstore |
| `manifest.json` | Манифест с версией из DLL |

Для компиляции без упаковки используйте `./build.ps1` с теми же параметрами. Для проверки собранного плагина запустите `./tests/Verify.ps1 -SilksongPath $gameRoot -BepInExCore $core`. Проверки читают сигнатуры методов и данные PlayMaker, применяют преобразования к копиям инструкций и моделируют игровые состояния. Игровые библиотеки используются локально и в архивы не попадают.

## Перед выпуском

1. Сверьте `AssemblyVersion` и `BepInPlugin` в [Plugin.cs](src/Plugin.cs). Обновите [инструкцию](README.md), [страницу мода](thunderstore/README.md) и [историю версий](thunderstore/CHANGELOG.md).
2. Запустите `package.ps1`. Скрипт проверит манифест, размер иконки и содержимое каждого ZIP.
3. Импортируйте готовый пакет в новый профиль с BepInExPack Silksong. Проверьте единственную копию DLL, версию и сообщение `Bazoolka ready` в `BepInEx/LogOutput.log`.
4. Сохраните резервную копию прогресса и протестируйте игру на отдельном слоте. Проверьте старт, управление, перезарядку, снятие пушки и повторный вход. Профили модов используют общие сохранения.
