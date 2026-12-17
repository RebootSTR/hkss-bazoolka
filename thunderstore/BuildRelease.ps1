#requires -Version 7.0
param([Parameter(Mandatory)] [string] $OutputPath)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'Bazoolka.csproj'
$obj = Join-Path $root 'obj/Thunderstore'
$properties = @('-p:ThunderstoreRelease=true', '-p:BaseIntermediateOutputPath=obj/Thunderstore/')
dotnet restore $project @properties | Out-Host
if ($LASTEXITCODE) { throw 'Не удалось получить зависимости релизной сборки.' }
$paths = dotnet msbuild $project @properties -getProperty:PkgYamlDotNet,PkgMono_Cecil
if ($LASTEXITCODE) { throw 'Не удалось определить пути к библиотекам сборки.' }
$packages = ($paths | ConvertFrom-Json).Properties

# Разбираем ровно один документ. В исходный код попадает только проверенный номер версии.
$null = [Reflection.Assembly]::LoadFrom((Join-Path $packages.PkgYamlDotNet 'lib/netstandard2.0/YamlDotNet.dll'))
$yaml = [YamlDotNet.Serialization.DeserializerBuilder]::new().WithDuplicateKeyChecking().Build()
$file = Join-Path $root 'thunderstore_release_info.yaml'
try {
    $text = [IO.File]::ReadAllText($file, [Text.UTF8Encoding]::new($false, $true))
    $info = $yaml.Deserialize($text, [Collections.Generic.Dictionary[string,string]])
} catch {
    throw "Не удалось прочитать thunderstore_release_info.yaml. $($_.Exception.GetBaseException().Message)"
}
if (!$info -or $info.Count -ne 2 -or !$info.ContainsKey('version') -or !$info.ContainsKey('changelog')) {
    throw 'В thunderstore_release_info.yaml нужны два поля — version и changelog.'
}
$version = $info['version']
if ($version -cnotmatch '\A(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}\z' -or
    @($version.Split('.') | Where-Object { [int]$_ -gt 65534 }).Count) {
    throw 'Укажите version в формате X.Y.Z. Допустимы числа от 0 до 65534 без ведущих нулей.'
}
if ([string]::IsNullOrWhiteSpace($info['changelog'])) { throw 'Заполните changelog в thunderstore_release_info.yaml.' }

$source = "namespace Bazoolka; internal static class ReleaseInfo { internal const string Version = `"$version`"; }"
[IO.File]::WriteAllText((Join-Path $obj 'ReleaseInfo.g.cs'), $source)
dotnet build $project @properties --no-restore -c Release -o $OutputPath | Out-Host
if ($LASTEXITCODE) { throw 'Ошибка сборки Bazoolka для Thunderstore.' }

# В публичную историю не дублируем промежуточные тестовые версии X.Y.1, X.Y.2 и т. д.
$history = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'CHANGELOG.md'))
$entries = @(
    "## $version`n`n$($info['changelog'].TrimEnd())"
    foreach ($section in ($history -split '(?m)(?=^## \d+\.\d+\.\d+\s*$)')) {
        if ($section -match '^## (\d+\.\d+\.0)\s' -and [version]$Matches[1] -lt [version]$version) {
            $section.TrimEnd()
        }
    }
)
[IO.File]::WriteAllText((Join-Path $OutputPath 'CHANGELOG.md'), ($entries -join "`n`n") + "`n")
[pscustomobject]@{
    Version = $version
    CecilDirectory = Join-Path $packages.PkgMono_Cecil 'lib/netstandard2.0'
}
