#requires -Version 7.0
param(
    [Parameter(Mandatory)] [string] $SilksongPath,
    [Parameter(Mandatory)] [string] $BepInExCore,
    [switch] $Roslyn
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$SilksongPath = (Resolve-Path -LiteralPath $SilksongPath).ProviderPath
$BepInExCore = (Resolve-Path -LiteralPath $BepInExCore).ProviderPath
$managed = Join-Path $SilksongPath 'Hollow Knight Silksong_Data\Managed'
$dest = Join-Path $PSScriptRoot 'bin\Release\netstandard2.1'
$null = New-Item -ItemType Directory -Force -Path $dest
$dll = Join-Path $dest 'Bazoolka.dll'
$loader = Join-Path $BepInExCore 'BepInEx.dll'
$version = [Reflection.AssemblyName]::GetAssemblyName($loader).Version
if ($version.Major -ne 5) { throw 'Нужен BepInEx 5 для Mono.' }
Write-Host "BepInEx $version, Assembly-CSharp SHA256 $((Get-FileHash (Join-Path $managed 'Assembly-CSharp.dll')).Hash)"
if ($Roslyn) {
    # Компиляция без NuGet. Roslyn читает метаданные игры, не загружая игру в PowerShell.
    Add-Type -AssemblyName Microsoft.CodeAnalysis.CSharp
    $refs = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
    $sources = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
    $files = Get-ChildItem -LiteralPath $managed -File -Filter '*.dll' | Where-Object {
        $_.Length -gt 1024 -and $_.Name -match '^(mscorlib|netstandard|System(\..+)?|Assembly-CSharp(-firstpass)?|Unity.*|TeamCherry\..*|PlayMaker|Newtonsoft\.Json)\.dll$'
    }
    foreach ($path in @($files.FullName) + @($loader, (Join-Path $BepInExCore '0Harmony.dll'))) {
        $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path))
    }
    foreach ($file in (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Recurse -Filter '*.cs' | Sort-Object FullName)) {
        $sources.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName), $null, $file.Name))
    }
    $options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new(
        [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithDeterministic($true).WithOptimizationLevel('Release')
    $build = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('Bazoolka', $sources, $refs, $options)
    $stream = [IO.MemoryStream]::new()
    try {
        $result = $build.Emit($stream)
        $result.Diagnostics | Where-Object { $_.Severity -in 'Warning','Error' } |
            ForEach-Object { $_.ToString() } | Sort-Object -Unique | ForEach-Object { Write-Host $_ }
        if (!$result.Success) { throw 'Ошибка компиляции.' }
        [IO.File]::WriteAllBytes($dll, $stream.ToArray())
    } finally { $stream.Dispose() }
} else {
    dotnet build (Join-Path $PSScriptRoot 'Bazoolka.csproj') -c Release "-p:SilksongPath=$SilksongPath" "-p:BepInExCore=$BepInExCore"
    if ($LASTEXITCODE -ne 0) { throw 'Сбой dotnet build.' }
}
$dist = Join-Path $PSScriptRoot 'dist'
$null = New-Item -ItemType Directory -Force -Path $dist
Copy-Item -LiteralPath $dll -Destination $dist -Force
Write-Host "Собрано $dll"
