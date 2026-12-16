#requires -Version 7.0
param(
    [Parameter(Mandatory)] [string] $SilksongPath,
    [Parameter(Mandatory)] [string] $BepInExCore,
    [switch] $Roslyn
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

& (Join-Path $PSScriptRoot 'build.ps1') @PSBoundParameters
& (Join-Path $PSScriptRoot 'tests\Verify.ps1') -SilksongPath $SilksongPath -BepInExCore $BepInExCore
$dist = Join-Path $PSScriptRoot 'dist'
$dll = Join-Path $dist 'Bazoolka.dll'
$license = Join-Path $PSScriptRoot 'LICENSE'
$version = [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3)
$pluginEntry = 'BepInEx/plugins/Bazoolka/Bazoolka.dll'
New-BazoolkaArchive (Join-Path $dist "Bazoolka-$version.zip") ([ordered]@{
    $pluginEntry = $dll
    'README.md' = Join-Path $PSScriptRoot 'README.md'
    'LICENSE' = $license
})

$catalog = Join-Path $PSScriptRoot 'thunderstore'
$template = [IO.File]::ReadAllText((Join-Path $catalog 'manifest.template.json'))
$manifest = Join-Path $dist 'manifest.json'
[IO.File]::WriteAllText($manifest, $template.Replace('{{version}}', $version), [Text.UTF8Encoding]::new($false))
& (Join-Path $PSScriptRoot 'tests\VerifyThunderstore.ps1') -BepInExCore $BepInExCore
New-BazoolkaArchive (Join-Path $dist "Bazoolka-$version-Thunderstore.zip") ([ordered]@{
    'manifest.json' = $manifest
    'icon.png' = Join-Path $catalog 'icon.png'
    'README.md' = Join-Path $catalog 'README.md'
    'CHANGELOG.md' = Join-Path $catalog 'CHANGELOG.md'
    'LICENSE' = $license
    $pluginEntry = $dll
})
