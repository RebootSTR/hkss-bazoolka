#requires -Version 7.0
[CmdletBinding(DefaultParameterSetName='Local')]
param(
    [Parameter(Mandatory, ParameterSetName='Local')] [string] $SilksongPath,
    [Parameter(Mandatory, ParameterSetName='Local')] [string] $BepInExCore,
    [Parameter(ParameterSetName='Local')] [switch] $Roslyn,
    [Parameter(Mandatory, ParameterSetName='Release')] [switch] $ThunderstoreRelease
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Test-BazoolkaArchive([string]$Path, [Collections.IDictionary]$Files) {
    if (![IO.File]::Exists($Path)) { return $false }
    try { $zip = [IO.Compression.ZipFile]::OpenRead($Path) }
    catch [IO.InvalidDataException] { return $false }
    try {
        if ($zip.Entries.Count -ne $Files.Count) { return $false }
        foreach ($file in $Files.GetEnumerator()) {
            $entry = $zip.GetEntry($file.Key)
            if (!$entry) { return $false }
            $stream = $entry.Open()
            try {
                if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $file.Value).Hash) {
                    return $false
                }
            } finally { $stream.Dispose() }
        }
        return $true
    } catch [IO.InvalidDataException] { return $false }
    finally { $zip.Dispose() }
}

function New-BazoolkaArchive([string]$Path, [Collections.IDictionary]$Files) {
    # Не перезаписываем уже проверенный ZIP, если ни один файл не изменился.
    if (!(Test-BazoolkaArchive $Path $Files)) {
        $temp = $Path + '.' + [IO.Path]::GetRandomFileName()
        try {
            $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
            try {
                foreach ($file in $Files.GetEnumerator()) {
                    $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.Value, $file.Key)
                }
            } finally { $zip.Dispose() }
            if (!(Test-BazoolkaArchive $temp $Files)) { throw "Ошибка проверки архива $Path" }
            [IO.File]::Move($temp, $Path, $true)
        } finally {
            if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
        }
    }
    Write-Host "Готово $Path"
}

$catalog = Join-Path $PSScriptRoot 'thunderstore'
$license = Join-Path $PSScriptRoot 'LICENSE'
$pluginEntry = 'BepInEx/plugins/Bazoolka/Bazoolka.dll'
if ($ThunderstoreRelease) {
    $dist = Join-Path $PSScriptRoot 'dist/Thunderstore'
    $release = & (Join-Path $catalog 'BuildRelease.ps1') -OutputPath $dist
    $version = $release.Version
    $cecil = $release.CecilDirectory
    $changelog = Join-Path $dist 'CHANGELOG.md'
} else {
    & (Join-Path $PSScriptRoot 'build.ps1') @PSBoundParameters
    & (Join-Path $PSScriptRoot 'tests/Verify.ps1') -SilksongPath $SilksongPath -BepInExCore $BepInExCore
    $dist = Join-Path $PSScriptRoot 'dist'
    $cecil = $BepInExCore
    $changelog = Join-Path $catalog 'CHANGELOG.md'
    $dll = Join-Path $dist 'Bazoolka.dll'
    $version = [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3)
    New-BazoolkaArchive (Join-Path $dist "Bazoolka-$version.zip") ([ordered]@{
        $pluginEntry = $dll
        'README.md' = Join-Path $PSScriptRoot 'README.md'
        'LICENSE' = $license
    })
}

$template = [IO.File]::ReadAllText((Join-Path $catalog 'manifest.template.json'))
$manifest = Join-Path $dist 'manifest.json'
[IO.File]::WriteAllText($manifest, $template.Replace('{{version}}', $version), [Text.UTF8Encoding]::new($false))
& (Join-Path $PSScriptRoot 'tests/VerifyThunderstore.ps1') -CecilDirectory $cecil -Dist $dist `
    -ChangelogPath $changelog -ThunderstoreRelease:$ThunderstoreRelease
New-BazoolkaArchive (Join-Path $dist "Bazoolka-$version-Thunderstore.zip") ([ordered]@{
    'manifest.json' = $manifest
    'icon.png' = Join-Path $catalog 'icon.png'
    'README.md' = Join-Path $catalog 'README.md'
    'CHANGELOG.md' = $changelog
    'LICENSE' = $license
    $pluginEntry = Join-Path $dist 'Bazoolka.dll'
})
