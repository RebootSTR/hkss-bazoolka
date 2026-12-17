#requires -Version 7.0
param(
    [Parameter(Mandatory)] [Alias('BepInExCore')] [string] $CecilDirectory,
    [string] $Dist = (Join-Path $PSScriptRoot '../dist'),
    [string] $ChangelogPath = (Join-Path $PSScriptRoot '../thunderstore/CHANGELOG.md'),
    [switch] $ThunderstoreRelease
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$utf8 = [Text.UTF8Encoding]::new($false, $true)

function Read-PackageText([string]$Path) {
    $text = $utf8.GetString([IO.File]::ReadAllBytes($Path))
    if ([string]::IsNullOrWhiteSpace($text) -or $text[0] -eq [char]0xFEFF) {
        throw "Нужен непустой текст в UTF-8 без BOM в $Path"
    }
    if ($text -match '(?i)([a-z]:[\\/](?!/)|file:/|\{\{version\}\})') {
        throw "В $Path остался локальный путь или шаблон версии."
    }
    return $text
}

# Читаем атрибут плагина из готовой DLL без запуска игры.
$null = [Reflection.Assembly]::LoadFrom((Join-Path $CecilDirectory 'Mono.Cecil.dll'))
$plugin = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $Dist 'Bazoolka.dll'))
try {
    $version = $plugin.Name.Version.ToString(3)
    $type = $plugin.MainModule.GetType('Bazoolka.Plugin')
    $attr = $type.CustomAttributes | Where-Object { $_.AttributeType.FullName -eq 'BepInEx.BepInPlugin' }
    if ($plugin.Name.Name -cne 'Bazoolka' -or !$attr -or
        $attr.ConstructorArguments[0].Value -cne 'hkss.bazoolka' -or
        $attr.ConstructorArguments[1].Value -cne 'Bazoolka' -or
        $attr.ConstructorArguments[2].Value -cne $version) {
        throw 'Проверьте имя, идентификатор и версию BepInPlugin в DLL.'
    }
    # GameLibs открывает одноимённое поле HeroController, закрытое в Steam 1.1.33404.
    if ($plugin.MainModule.GetMemberReferences().FullName -ccontains 'UnityEngine.Transform HeroController::transform') {
        throw 'Используйте публичное свойство Component.transform вместо закрытого поля HeroController.'
    }
} finally { $plugin.Dispose() }

$json = Read-PackageText (Join-Path $Dist 'manifest.json')
if (!(Test-Json -Json $json)) { throw 'Ошибка JSON в manifest.json.' }
$manifest = ConvertFrom-Json -InputObject $json -AsHashtable
if (($manifest.Keys | Sort-Object) -join ',' -cne 'dependencies,description,name,version_number,website_url' -or
    $manifest.name -cne 'Bazoolka_Rosary_Cannon' -or $manifest.version_number -cne $version -or
    $manifest.description -isnot [string] -or [string]::IsNullOrWhiteSpace($manifest.description) -or
    $manifest.description.Length -gt 250 -or $manifest.website_url -isnot [string] -or
    ($manifest.website_url -and ![Uri]::IsWellFormedUriString($manifest.website_url, [UriKind]::Absolute)) -or
    $manifest.dependencies -isnot [array] -or $manifest.dependencies.Count -ne 1 -or
    $manifest.dependencies[0] -cne 'silksong_modding-BepInExPack_Silksong-1.0.3') {
    throw "Проверьте поля manifest.json для Bazoolka $version."
}

$null = Read-PackageText (Join-Path $root 'thunderstore/README.md')
$changelog = Read-PackageText $ChangelogPath
if (($changelog -split '\r?\n', 2)[0] -cne "## $version") {
    if ($ThunderstoreRelease) { throw "Версия в CHANGELOG.md не совпадает с версией DLL $version." }
    Write-Warning "Перед публикацией добавьте изменения $version в thunderstore/CHANGELOG.md."
}
Add-Type -AssemblyName System.Drawing
$icon = [Drawing.Image]::FromFile((Join-Path $root 'thunderstore/icon.png'))
try {
    if ($icon.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
        $icon.Width -ne 256 -or $icon.Height -ne 256) {
        throw 'Для Thunderstore нужен icon.png в формате PNG размером 256 × 256.'
    }
} finally { $icon.Dispose() }
Write-Host "PASS Thunderstore $($manifest.name) $version — DLL, манифест, зависимость, README, CHANGELOG, PNG 256 x 256"
