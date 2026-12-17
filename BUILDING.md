# Сборка Bazoolka

## ZIP для Thunderstore

Параметры выпуска хранятся в [thunderstore_release_info.yaml](thunderstore_release_info.yaml). В `version` укажите номер `X.Y.Z` без префикса `v` и ведущих нулей. В `changelog` запишите изменения в Markdown с отступом в два пробела. Заголовок с номером добавится автоматически.

```yaml
version: "0.9.0"
changelog: |
  - Теперь можно достать пушку с пустым магазином.
  - You can now draw the cannon with an empty magazine.
```

1. Отправьте изменения в `main`. [GitHub Actions](.github/workflows/thunderstore.yml) собирает ZIP при добавлении или изменении этого YAML, в том числе при правке одного описания. Можно включить в тот же push изменения исходников. Если содержимое YAML осталось прежним, сборки не будет.
2. Откройте **Actions → Сборка для Thunderstore → нужный запуск → Artifacts**. Скачайте `Bazoolka-<версия>-Thunderstore.zip`. Его можно сразу импортировать в менеджер. GitHub Release и публикация на Thunderstore остаются ручными.
3. Перед публикацией проверьте пакет в игре. Для следующего обновления уже опубликованного пакета повысьте версию.

Чтобы повторить сборку CI на Windows с PowerShell 7 и .NET 10 SDK, запустите из корня проекта одну команду.

```powershell
./package.ps1 -ThunderstoreRelease
```

Готовый ZIP лежит в `dist/Thunderstore/`. Версия из YAML используется в имени файла, `AssemblyVersion`, `BepInPlugin`, `manifest.json` и `CHANGELOG.md`. К описанию добавляется история предыдущих выпусков `X.Y.0` из [CHANGELOG.md](thunderstore/CHANGELOG.md). Чтобы сохранить историю после публикации, перенесите в этот файл раздел из готового пакета. Правки истории сами по себе CI не запускают.

Для сборки без игры нужны [источники NuGet](thunderstore/nuget.config) из [шаблона Silksong](https://github.com/silksong-modding/Silksong.Modding.Templates). Используются Silksong.GameLibs для 1.1.33339, Unity 6000.0.61, BepInEx.Core 5.4.21 и HarmonyX 2.9.0. CI проверяет метаданные DLL, манифест, тексты, иконку и состав ZIP. Проверки игрового кода и графов PlayMaker требуют локальных файлов игры.

## Локальная тестовая сборка

Для тестовой сборки нужны PowerShell 7, .NET 10 SDK, локальная установка Hollow Knight: Silksong и отдельный профиль с [BepInExPack Silksong 1.0.3](https://thunderstore.io/c/hollow-knight-silksong/p/silksong_modding/BepInExPack_Silksong/). Проект нацелен на `netstandard2.1` для Unity Mono. SDK получает HarmonyX 2.9.0 для .NET Standard из NuGet. В игре используются HarmonyX и Mono.Cecil из загрузчика.

Команды выполняйте из корня репозитория в новом процессе PowerShell. Укажите папку с исполняемым файлом игры и каталог профиля, в котором находится папка `BepInEx`.

```powershell
$gameRoot = Read-Host 'Корневая папка Silksong'
$profileRoot = Read-Host 'Папка профиля модов'
$core = Join-Path $profileRoot 'BepInEx/core'
./package.ps1 -SilksongPath $gameRoot -BepInExCore $core
```

Для сборки без SDK в PowerShell с доступным `Microsoft.CodeAnalysis.CSharp` добавьте `-Roslyn` к последней команде. Этот вариант проверен на Windows x64 с PowerShell 7.7, Steam 1.1.33404 и BepInEx 5.4.23.4.

### Результат тестовой сборки

| Файл в `dist/` | Назначение |
|---|---|
| `Bazoolka.dll` | Плагин BepInEx |
| `Bazoolka-<версия>.zip` | Ручная установка |
| `Bazoolka-<версия>-Thunderstore.zip` | Импорт в менеджер и публикация на Thunderstore |
| `manifest.json` | Манифест с версией из DLL |

Для компиляции без упаковки используйте `./build.ps1` с теми же параметрами. Для проверки собранного плагина запустите `./tests/Verify.ps1 -SilksongPath $gameRoot -BepInExCore $core`. Проверки читают сигнатуры методов и данные PlayMaker, применяют преобразования к копиям инструкций и моделируют игровые состояния. Игровые библиотеки используются локально и в архивы не попадают.

## Нумерация версий

Номер тестовой сборки задаёт `PluginVersion` в [Plugin.cs](src/Plugin.cs) в ветке `#else`. В тестовых версиях сохраняйте первые два числа последнего публичного выпуска и последовательно увеличивайте третье. После 0.9.0 идут 0.9.1, 0.9.2 и далее. При подготовке публикации увеличьте второе число и обнулите третье в YAML. Сверьте номер в локальной сборке, README и обоих архивах.

## Перед выпуском

1. Сверьте изменения с [инструкцией](README.md) и [страницей мода](thunderstore/README.md).
2. Прогоните локальные проверки и сверьте номер и описание в ZIP из GitHub Actions.
3. Импортируйте готовый пакет в новый профиль с BepInExPack Silksong. Проверьте единственную копию DLL, версию и сообщение `Bazoolka ready` в `BepInEx/LogOutput.log`.
4. Сохраните резервную копию прогресса и протестируйте игру на отдельном слоте. Проверьте старт, управление, перезарядку, снятие пушки и повторный вход. Профили модов используют общие сохранения.
