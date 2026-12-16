# Вызывается из Verify.ps1 после загрузки сборок. Выполняем префиксы вручную, без запуска Unity.
param([Parameter(Mandatory)] [Reflection.Assembly] $Plugin)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$flags = [Reflection.BindingFlags]'Static,Instance,Public,NonPublic,DeclaredOnly'
$profileType = $Plugin.GetType('Bazoolka.KeyboardProfile', $true)
$load = $profileType.GetMethod('Load', $flags)
$save = $profileType.GetMethod('Save', $flags)
$pathProperty = [BepInEx.Paths].GetProperty('ConfigPath', $flags)
$current = [Platform].GetField('current', $flags)
$previousPath = $pathProperty.GetValue($null)
$previousPlatform = $current.GetValue($null)

# Настоящие методы GameSettings работают с пустым хранилищем в памяти без файлов игры.
$desktop = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([DesktopPlatform])
$shared = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([JsonSharedData])
$vanilla = [Collections.Generic.Dictionary[string,string]]::new()
[CustomSharedData].GetField('sharedData', $flags).SetValue($shared, $vanilla)
[DesktopPlatform].GetField('localSharedData', $flags).SetValue($desktop, $shared)
$gs = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([GameSettings])
$defaults = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([GameSettings])
$handler = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([InputHandler])
$actions = [HeroActions]::new()
[InputHandler].GetField('gs', $flags).SetValue($handler, $gs)
[InputHandler].GetField('inputActions', $flags).SetValue($handler, $actions)
$folder = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())))
$path = Join-Path $folder.FullName 'hkss.bazoolka.keyboard.json'

try {
    $pathProperty.SetValue($null, $folder.FullName)
    $current.SetValue($null, $desktop)
    $defaults.LoadKeyboardSettings()
    $vanilla['KeyJump'] = 'Space'
    $vanilla['KeyAttack'] = 'K'
    if (!$load.Invoke($null, @($gs))) { throw 'First load must use the existing game layout.' }
    $gs.LoadKeyboardSettings()
    if ($gs.jumpKey -ne 'Space' -or $gs.attackKey -ne 'K' -or [IO.File]::Exists($path)) { throw 'Unexpected first load.' }

    # Тот же обмен с InControl, что при загрузке и выходе из меню. Снятое назначение даёт None.
    $gs.attackKey = 'LeftButton'
    $gs.upKey = 'W'
    $gs.quickMapKey = 'Button4'
    [InputHandler].GetMethod('MapKeyboardLayoutFromGameSettings', $flags).Invoke($handler, @())
    $actions.Taunt.ClearBindings()
    $handler.SendKeyBindingsToGameSettings()
    if ($gs.attackKey -ne 'LeftButton' -or $gs.upKey -ne 'W' -or $gs.tauntKey -ne 'None' -or
        $gs.quickMapKey -ne 'Button4') { throw 'InControl did not preserve the mapped keys.' }
    if ($save.Invoke($null, @($gs))) { throw 'Mod layout would be written to game settings.' }
    $json = [IO.File]::ReadAllText($path)
    $stored = ConvertFrom-Json -AsHashtable -InputObject $json
    $keys = [GameSettings].GetFields($flags) | Where-Object Name -like '*Key' | ForEach-Object Name
    if ($keys.Count -ne 18 -or (Compare-Object $keys @($stored.Keys))) { throw 'Incorrect keyboard file fields.' }
    $loaded = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([GameSettings])
    $loaded.masterVolume = 0.25
    $loaded.vibrationSetting = 7
    if ($load.Invoke($null, @($loaded))) { throw 'Saved keyboard layout was ignored.' }
    foreach ($key in $keys) {
        if ($loaded.$key -cne $gs.$key) { throw "Incorrect keyboard binding $key" }
    }
    if ($loaded.masterVolume -ne 0.25 -or $loaded.vibrationSetting -ne 7) { throw 'Other settings changed.' }

    # Сбой замены файла не должен повредить предыдущую раскладку или разрешить штатную запись.
    if ($IsWindows) {
        $locked = [IO.File]::OpenRead($path)
        try {
            if ($save.Invoke($null, @($defaults))) { throw 'Failed save fell through to game settings.' }
        } finally { $locked.Dispose() }
        if ([IO.File]::ReadAllText($path) -cne $json) { throw 'Failed save damaged the existing profile.' }
    }
    $stored.rightKey = 'UnknownKey'
    foreach ($bad in '{', '{}', (ConvertTo-Json $stored)) {
        [IO.File]::WriteAllText($path, $bad)
        $loaded.attackKey = 'K'
        if (!$load.Invoke($null, @($loaded)) -or $loaded.attackKey -ne 'K') { throw 'Partial or broken layout applied.' }
    }
    if ($save.Invoke($null, @($defaults)) -or $load.Invoke($null, @($loaded)) -or
        $loaded.attackKey -ne $defaults.attackKey -or $loaded.jumpKey -ne $defaults.jumpKey) {
        throw 'Reset did not replace the mod layout.'
    }

    # Запуск без префиксов должен вернуть прежние пользовательские назначения.
    $loaded.LoadKeyboardSettings()
    if ($vanilla.Count -ne 2 -or $loaded.jumpKey -ne 'Space' -or $loaded.attackKey -ne 'K') {
        throw 'Original game layout was modified.'
    }
} finally {
    $current.SetValue($null, $previousPlatform)
    $pathProperty.SetValue($null, $previousPath)
    $actions.Destroy()
    [IO.File]::Delete($path)
    $folder.Delete()
}
Write-Host 'PASS 18 keyboard bindings, InControl mouse and None, reset, invalid data, write failure and vanilla reload'
