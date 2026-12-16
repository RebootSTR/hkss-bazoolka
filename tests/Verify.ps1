#requires -Version 7.0
param(
    [Parameter(Mandatory)] [string] $SilksongPath,
    [Parameter(Mandatory)] [string] $BepInExCore
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$managed = Join-Path $SilksongPath 'Hollow Knight Silksong_Data\Managed'
foreach ($file in '0Harmony.dll','BepInEx.dll','Mono.Cecil.dll') {
    $null = [Reflection.Assembly]::LoadFrom((Join-Path $BepInExCore $file))
}
foreach ($file in 'UnityEngine.CoreModule.dll','UnityEngine.dll','PlayMaker.dll','Assembly-CSharp.dll') {
    $null = [Reflection.Assembly]::LoadFrom((Join-Path $managed $file))
}
$plugin = [Reflection.Assembly]::LoadFrom((Join-Path $root 'dist\Bazoolka.dll'))
$flags = [Reflection.BindingFlags]'Static,Instance,Public,NonPublic,DeclaredOnly'
$checked = 0
$transpilers = 0
$modules = @{}
$opcodes = @{}
foreach ($field in [Reflection.Emit.OpCodes].GetFields()) {
    $value = $field.GetValue($null)
    $opcodes[$value.Name] = $value
}
# Читаем тела через Cecil. Игра и MonoMod не инициализируются в среде PowerShell.
function Get-MethodBody([Reflection.MethodInfo] $target) {
    $path = $target.Module.FullyQualifiedName
    if (!$modules.ContainsKey($path)) { $modules[$path] = [Mono.Cecil.ModuleDefinition]::ReadModule($path) }
    return $modules[$path].LookupToken($target.MetadataToken).Body
}
function Read-GameCode([Reflection.MethodInfo] $target) {
    $body = Get-MethodBody $target
    $code = [Collections.Generic.List[HarmonyLib.CodeInstruction]]::new()
    $generator = [Reflection.Emit.DynamicMethod]::new('labels',[void],[Type[]]@()).GetILGenerator()
    foreach ($ins in $body.Instructions) {
        $operand = $ins.Operand
        if ($operand -is [Mono.Cecil.MemberReference]) {
            $operand = $target.Module.ResolveMember($operand.MetadataToken.ToInt32())
        } elseif ($operand -is [Mono.Cecil.Cil.Instruction]) {
            $operand = $generator.DefineLabel()
        }
        $code.Add([HarmonyLib.CodeInstruction]::new($opcodes[$ins.OpCode.Name], $operand))
    }
    return ,$code
}
foreach ($type in $plugin.GetTypes()) {
    foreach ($patch in $type.GetMethods($flags)) {
        $attr = $patch.GetCustomAttributes([HarmonyLib.HarmonyPatch], $false)
        if (!$attr.Length) { continue }
        $info = $attr[0].info
        $target = $info.declaringType.GetMethod($info.methodName, $flags)
        if (!$target) { throw "Missing $($info.methodName) for $patch" }
        $label = "$($info.declaringType.Name).$($target.Name) / $($patch.Name)"
        if ($patch.IsDefined([HarmonyLib.HarmonyTranspiler], $false)) {
            $inputCode = Read-GameCode $target
            $argsForPatch = [object[]]::new(1)
            $argsForPatch[0] = $inputCode
            $outputCode = $patch.Invoke($null, $argsForPatch)
            $rewritten = @($outputCode | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.DeclaringType.Assembly -eq $plugin })
            if (!$rewritten.Count) { throw "No replacement in $label" }
            $transpilers++
        } else {
            foreach ($parameter in $patch.GetParameters()) {
                $name = $parameter.Name
                if ($name -eq '__instance') { $expected = $target.DeclaringType }
                elseif ($name -eq '__result') { $expected = $target.ReturnType }
                elseif ($name.StartsWith('___')) {
                    $expected = $target.DeclaringType.GetField($name.Substring(3), $flags).FieldType
                } else {
                    $expected = ($target.GetParameters() | Where-Object Name -eq $name).ParameterType
                }
                $actual = $parameter.ParameterType
                if ($actual.IsByRef) { $actual = $actual.GetElementType() }
                if ($expected -ne $actual) { throw "Unexpected type of $name in $label" }
            }
        }
        Write-Host "OK $label"
        $checked++
    }
}
if ($checked -lt 42 -or $transpilers -lt 13) { throw 'Incomplete patch set.' }
Write-Host "PASS $checked patches including $transpilers transpilers"

# Проверяем, что игра и мод читают одну и ту же ёмкость, включая оба пути пополнения.
$reload = $plugin.GetType('Bazoolka.Reload', $true)
$session = $plugin.GetType('Bazoolka.Session', $true)
$rules = $plugin.GetType('Bazoolka.Rules', $true)
$pluginType = $plugin.GetType('Bazoolka.Plugin', $true)
$settings = $plugin.GetType('Bazoolka.MagazineSettings', $true)
$bindSettings = $pluginType.GetMethod('BindSettings', $flags)
$capacity = $settings.GetMethod('Capacity', $flags)
$refill = $settings.GetProperty('RefillOnUpgrade', $flags)
$storage = [ToolItemManager].GetMethod('GetToolStorageAmount', $flags)
$fill = $reload.GetMethod('FillMagazine', $flags)
function Assert-MethodCall([Reflection.MethodInfo]$caller, [Reflection.MethodInfo]$callee) {
    foreach ($ins in (Get-MethodBody $caller).Instructions) {
        if ($ins.OpCode.Name -in 'call','callvirt' -and $ins.Operand.Name -eq $callee.Name -and
            $ins.Operand.DeclaringType.FullName -eq $callee.DeclaringType.FullName) { return }
    }
    throw "Missing $($callee.Name) in $($caller.DeclaringType.Name).$($caller.Name)"
}
foreach ($reader in @(
    $session.GetMethod('Tick', $flags),
    $fill,
    [ToolItem].GetMethod('CollectFree', $flags),
    [ToolHudIcon].GetMethod('GetAmounts', $flags),
    [InventoryItemToolManager].GetMethod('SetDisplay', $flags, $null, [Type[]]@([InventoryItemSelectable]), $null),
    [HutongGames.PlayMaker.Actions.GetToolEquipInfo].GetMethod('DoAction', $flags)
)) { Assert-MethodCall $reader $storage }
Assert-MethodCall ($reload.GetMethod('MagazineCapacity', $flags)) $capacity
Assert-MethodCall ($pluginType.GetMethod('Awake', $flags)) $bindSettings
Assert-MethodCall ($reload.GetMethod('PouchUpgrade', $flags)) ($refill.GetGetMethod($true))
Assert-MethodCall ($reload.GetMethod('Craft', $flags)) $fill
Assert-MethodCall ($reload.GetMethod('PouchUpgrade', $flags)) $fill
Assert-MethodCall $fill ([ToolItem].GetMethod('CollectFree', $flags))

# При выборе пушки сохраняем штатные проверки атаки, без отдельной блокировки прыжка.
$attack = $plugin.GetType('Bazoolka.Firing', $true).GetMethod('Attack', $flags)
$canThrow = [HeroController].GetMethod('CanThrowTool', $flags, $null, [Type[]]@([bool]), $null)
Assert-MethodCall $attack $canThrow
Assert-MethodCall $canThrow ([HeroController].GetMethod('ThrowToolCooldownReady', $flags))
Assert-MethodCall $canThrow ([HeroController].GetMethod('CanAttackAction', $flags))
foreach ($ins in (Get-MethodBody $attack).Instructions) {
    if ($ins.Operand -is [Mono.Cecil.FieldReference] -and $ins.Operand.DeclaringType.Name -eq 'HeroControllerStates' -and
        $ins.Operand.Name -in 'onGround','jumping','doubleJumping','wallJumping') {
        throw "Unexpected airborne firing restriction on $($ins.Operand.Name)"
    }
}
Write-Host 'PASS shared attack path on ground and in air with native action and cooldown checks (static only)'

# Сохранение при закрытии меню и сбросе клавиш, повторная загрузка сразу после сохранения.
$saveKeys = [GameSettings].GetMethod('SaveKeyboardSettings', $flags)
$reloadKeys = [InputHandler].GetMethod('LoadSavedInputBindings', $flags)
$hideMenu = [UIManager].GetNestedTypes($flags) | Where-Object Name -like '<HideCurrentMenu>*'
$hideStep = $hideMenu.GetMethod('MoveNext', $flags)
Assert-MethodCall $hideStep ([InputHandler].GetMethod('SendKeyBindingsToGameSettings', $flags))
Assert-MethodCall $hideStep $saveKeys
Assert-MethodCall $hideStep $reloadKeys
Assert-MethodCall $reloadKeys ([GameSettings].GetMethod('LoadKeyboardSettings', $flags))
Assert-MethodCall ([InputHandler].GetMethod('ResetDefaultKeyBindings', $flags)) $saveKeys
foreach ($module in $modules.Values) { $module.Dispose() }
Write-Host 'PASS shared capacity for starter, reload, pouch upgrade, HUD, inventory and PlayMaker (static only)'
& (Join-Path $PSScriptRoot 'VerifyKeyboard.ps1') -Plugin $plugin

# Проверяем правила и векторы из собранного плагина без запуска движка и записи в профиль.
$limitLoaded = $session.GetMethod('LimitLoadedMagazine', $flags)
$player = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([PlayerData])
$player.Tools = [ToolItemsData]::new()
$other = [ToolItemsData+Data]::new()
$other.IsUnlocked = $true
$other.AmountLeft = 99
$player.SetToolData('Other Tool', $other)
$limitLoaded.Invoke($null, @($player))
if ($player.GetToolData('Rosary Cannon').IsUnlocked) { throw 'Loading a slot granted a cannon.' }
$loadCases = 0
foreach ($test in @(@([int]::MinValue,20), @(-1,20), @(0,20), @(1,35), @(2,50), @(3,65), @(4,80), @(5,80), @([int]::MaxValue,80))) {
    $level, $expected = $test
    if ($capacity.Invoke($null, @($level)) -ne $expected) { throw "Incorrect magazine at pouch level $level" }
    $player.ToolPouchUpgrades = $level
    foreach ($amount in 0,7,$expected,63,80) {
        $item = [ToolItemsData+Data]::new()
        $item.IsUnlocked = $item.HasBeenSeen = $true
        $item.AmountLeft = $amount
        $player.SetToolData('Rosary Cannon', $item)
        $limitLoaded.Invoke($null, @($player))
        $loaded = $player.GetToolData('Rosary Cannon')
        if ($loaded.AmountLeft -ne [Math]::Min($expected, $amount) -or !$loaded.IsUnlocked -or !$loaded.HasBeenSeen -or
            $player.GetToolData('Other Tool').AmountLeft -ne 99) { throw "Incorrect load at level $level with $amount beads" }
        $loadCases++
    }
}
Write-Host "PASS 5 pouch levels, 4 out-of-range levels, $loadCases load cases and a slot without the cannon"

# Читаем и записываем только временный конфиг тем же кодом, который вызывается при запуске.
$configPath = [IO.Path]::GetTempFileName()
$log = [BepInEx.Logging.ManualLogSource]::new('BazoolkaTest')
function Test-MagazineConfig([string]$text, [int[]]$expected, [bool]$autoRefill) {
    [IO.File]::WriteAllText($configPath, $text)
    $config = [BepInEx.Configuration.ConfigFile]::new($configPath, $false)
    $bindSettings.Invoke($null, @($config, $log))
    if ($refill.GetValue($null) -ne $autoRefill) { throw 'Incorrect RefillOnUpgrade' }
    foreach ($level in 0..4) {
        if ($capacity.Invoke($null, @($level)) -ne $expected[$level]) { throw "Incorrect Capacity$level" }
        $player.ToolPouchUpgrades = $level
        $item.AmountLeft = 200
        $player.SetToolData('Rosary Cannon', $item)
        $limitLoaded.Invoke($null, @($player))
        if ($player.GetToolData('Rosary Cannon').AmountLeft -ne $expected[$level]) {
            throw "Save did not use configured Capacity$level"
        }
    }
}
try {
    $defaults = @(20,35,50,65,80)
    Test-MagazineConfig "[Controls]`nMouseAim = false`n[Debug]`nTrace = true" $defaults $true
    $generated = [IO.File]::ReadAllText($configPath)
    foreach ($line in 'MouseAim = false','Trace = true','[Magazine]','RefillOnUpgrade = true') {
        if (!$generated.Contains($line)) { throw "Missing setting $line after upgrade" }
    }
    foreach ($level in 0..4) {
        if (!$generated.Contains("Capacity$level = $($defaults[$level])")) { throw "Missing Capacity$level" }
    }
    $custom = "[Magazine]`nCapacity0 = 15`nCapacity1 = 25`nCapacity2 = 40`nCapacity3 = 60`nCapacity4 = 90`nRefillOnUpgrade = false"
    Test-MagazineConfig $custom @(15,25,40,60,90) $false
    Test-MagazineConfig ([IO.File]::ReadAllText($configPath)) @(15,25,40,60,90) $false
    Test-MagazineConfig "[Magazine]`nCapacity1 = 45`nCapacity2 = 45" @(20,45,45,65,80) $true
    Test-MagazineConfig "[Magazine]`nCapacity0 = -1`nCapacity1 = bad`nCapacity2 = 0`nCapacity3 = 42" @(20,35,50,50,80) $true
    Test-MagazineConfig '' $defaults $true
} finally {
    $log.Dispose()
    [IO.File]::Delete($configPath)
}
Write-Host 'PASS BepInEx config migration, custom levels, refill toggle, persistence, partial and invalid settings'

$pay = $rules.GetMethod('PayForCraft', $flags)
$interval = $rules.GetMethod('SilkInterval', $flags)
$cases = 0
foreach ($architect in $false,$true) {
    foreach ($silk in 0,8,9,12) {
        foreach ($otherTool in $false,$true) {
            $script:probeCount = 0
            $probe = [Func[bool]]{ $script:probeCount++; return $otherTool }
            $answer = $pay.Invoke($null, @($architect, $silk, 9, $probe))
            $mayCheck = $architect -and $silk -ge 9
            if ($answer -ne ($mayCheck -and $otherTool) -or $script:probeCount -ne [int]$mayCheck) {
                throw "Incorrect cost choice ($architect / $silk / $otherTool)"
            }
            $cases++
        }
    }
}
foreach ($test in @(@(0.3,0.5,0.2,$false,0.5),@(0.3,0.5,0.2,$true,0.3),
    @(0.6,0.5,0.2,$false,0.6),@(0.1,0.5,0.2,$true,0.2))) {
    $argsForTest = @([float]$test[0],[float]$test[1],[float]$test[2],$test[3])
    if ($interval.Invoke($null, $argsForTest) -ne [float]$test[4]) { throw 'Incorrect silk interval.' }
    $cases++
}
Write-Host "PASS $cases rule checks"

$downArgs = [object[]]@($null,[GlobalEnums.AttackDirection]::downward,$null,$true)
if (!$attack.Invoke($null, $downArgs) -or !$downArgs[3]) { throw 'Down attack must pass through unchanged.' }
Write-Host 'PASS native down attack bypasses firing and preserves attack buffer'

$unit = $rules.GetMethod('AimDirection', $flags)
$roll = $rules.GetMethod('LocalRotation', $flags)
$kick = $rules.GetMethod('RecoilX', $flags)
foreach ($angle in -89..269) {
    $radians = $angle * [Math]::PI / 180
    $rawX = if ($angle -eq 90) { 0.0 } else { [Math]::Cos($radians) }
    $rawY = if ($angle -eq 180) { 0.0 } else { [Math]::Sin($radians) }
    $expected = [Math]::Clamp([int]$angle, -45, 225) * [Math]::PI / 180
    $x = [Math]::Cos($expected)
    $y = [Math]::Sin($expected)
    foreach ($distance in 0.13,1.0,815.0) {
        # Специально передаём взгляд в противоположную сторону.
        $values = [object[]]@([single]($rawX * $distance),[single]($rawY * $distance),($rawX -lt 0),[single]0,[single]0)
        if (!$unit.Invoke($null, $values) -or [Math]::Abs($values[3] - $x) -gt 0.00001 -or
            [Math]::Abs($values[4] - $y) -gt 0.00001) { throw "Aim $angle / $distance" }
        foreach ($mirror in -1,1) {
            $degrees = $roll.Invoke($null, @([single]($values[3]*$mirror), $values[4]))
            $local = $degrees * [Math]::PI / 180
            if ([Math]::Abs(-$mirror * [Math]::Cos($local) - $x) -gt 0.00001 -or
                [Math]::Abs(-[Math]::Sin($local) - $y) -gt 0.00001) { throw "Flash $angle / $mirror" }
        }
        foreach ($strength in -0.4,0.4,-5.0,5.0) {
            $horizontal = $kick.Invoke($null, @([single]$strength,$values[3]))
            if ([Math]::Abs($horizontal + [Math]::Abs($strength)*$x) -gt 0.00001 -or
                ($angle -eq 90 -and $horizontal -ne 0)) { throw "Recoil $angle / $strength" }
        }
    }
}
if ($unit.Invoke($null,@([single]0,[single]0,$true,[single]0,[single]0))) { throw 'Missing neutral input guard.' }
$diagonal = [Math]::Sqrt(0.5)
foreach ($side in -1,1) {
    $values = [object[]]@([single]0,[single]-3,($side -gt 0),[single]0,[single]0)
    if (!$unit.Invoke($null, $values) -or [Math]::Abs($values[3] - $side*$diagonal) -gt 0.00001 -or
        [Math]::Abs($values[4] + $diagonal) -gt 0.00001) { throw "Aim straight down / $side" }
}
Write-Host 'PASS aim over 360 input angles, including 270 degree arc, clamping, mirrored flash and recoil'

$aim = $plugin.GetType('Bazoolka.AimInput', $true)
# Два независимых вектора InControl без подключения устройств. Правый
# специально отклонён сильнее в другую сторону, чтобы обнаружить старый GetSticksInput.
$stick = $aim.GetMethod('MovementStick', $flags)
$actions = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([HeroActions])
foreach ($name in 'MoveVector','RightStick') {
    $axis = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([InControl.PlayerTwoAxisAction])
    [HeroActions].GetField($name, $flags).SetValue($actions, $axis)
    $axis.LastInputType = [InControl.BindingSourceType]::DeviceBindingSource
}
$vector = [InControl.TwoAxisInputControl].GetField('thisValue', $flags)
$vector.SetValue($actions.MoveVector, [UnityEngine.Vector2]::new(0.45,0.64))
$vector.SetValue($actions.RightStick, [UnityEngine.Vector2]::new(-1,0))
foreach ($source in [Enum]::GetValues([InControl.BindingSourceType])) {
    $actions.MoveVector.LastInputType = $source
    $expected = if ($source -in 'DeviceBindingSource','UnknownDeviceBindingSource') {
        $actions.MoveVector.Value
    } else { [UnityEngine.Vector2]::zero }
    if ($stick.Invoke($null, @($actions)) -ne $expected) { throw "Movement stick source $source" }
}
Write-Host 'PASS movement stick selection with stronger right stick and different input sources'

$resolve = $aim.GetMethod('Resolve', $flags)
$endBurst = $aim.GetMethod('EndBurst', $flags)
function Assert-Aim([float]$x, [float]$y, [bool]$mouse, [bool]$up, [bool]$right, [float]$nx, [float]$ny) {
    $keys = [UnityEngine.Vector2]::new(0, [int]$up)
    $direction = $resolve.Invoke($null, @([UnityEngine.Vector2]::new($x,$y), $mouse, $keys, $right))
    if ([Math]::Abs($direction.x - $nx) -gt 0.00001 -or [Math]::Abs($direction.y - $ny) -gt 0.00001) {
        throw "Aim conflict for ($x, $y), mouse=$mouse, up=$up, facingRight=$right"
    }
}
Assert-Aim 3 4 $false $true $true 0.6 0.8
Assert-Aim 0 0 $false $false $false 0.6 0.8
Assert-Aim -1 -3 $false $false $true (-$diagonal) (-$diagonal)
Assert-Aim 0 0 $false $false $true (-$diagonal) (-$diagonal)
$endBurst.Invoke($null, @())
Assert-Aim 0 0 $false $false $true 1 0
Assert-Aim 0 0 $false $true $false 0 1
Assert-Aim 0 0 $false $false $false -1 0
Assert-Aim -3 4 $false $false $false -0.6 0.8
Assert-Aim 4 -3 $true $true $false 0.8 -0.6
Assert-Aim 0 0 $false $false $false -1 0
Write-Host 'PASS stick hold and release, burst reset, keyboard aim, mouse priority'

# Проверяем сами переназначаемые действия InControl, включая отпускание кнопок
# в одной очереди. Каждому из четырёх направлений соответствует один бит.
$keyboard = $aim.GetMethod('KeyboardAim', $flags)
$facing = $aim.GetProperty('ControlsFacing', $flags)
$directions = [ordered]@{ Left = 1; Right = 2; Up = 4; Down = 8 }
foreach ($name in $directions.Keys) {
    $action = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([InControl.PlayerAction])
    [HeroActions].GetField($name, $flags).SetValue($actions, $action)
    [InControl.OneAxisInputControl].GetField('enabled', $flags).SetValue($action, $true)
    [InControl.OneAxisInputControl].GetField('ownerEnabled', $flags).SetValue($action, $true)
    $action.LastInputType = [InControl.BindingSourceType]::KeyBindingSource
}
function Get-AimKeys([int]$mask) {
    foreach ($pair in $directions.GetEnumerator()) {
        $button = [InControl.InputControlState]::new()
        $button.State = [bool]($mask -band $pair.Value)
        [InControl.OneAxisInputControl].GetField('thisState', $flags).SetValue($actions.($pair.Key), $button)
    }
    return $keyboard.Invoke($null, @($actions))
}
$endBurst.Invoke($null, @())
foreach ($right in $false,$true) {
    foreach ($mask in 0..15) {
        $keys = Get-AimKeys $mask
        $direction = $resolve.Invoke($null, @([UnityEngine.Vector2]::zero, $false, $keys, $right))
        $isDiagonal = $mask -in 5,6,9,10
        if ($isDiagonal) {
            $nx = if ($mask -in 5,9) { -$diagonal } else { $diagonal }
            $ny = if ($mask -in 5,6) { $diagonal } else { -$diagonal }
        } elseif ($mask -band 4) {
            $nx = 0
            $ny = 1
        } else {
            # Одиночный поворот остаётся в штатном графе. Задаём текущую сторону вручную.
            $nx = if ($right) { 1 } else { -1 }
            $ny = 0
        }
        if ([Math]::Abs($direction.x - $nx) -gt 0.00001 -or [Math]::Abs($direction.y - $ny) -gt 0.00001 -or
            $facing.GetValue($null) -ne $isDiagonal) { throw "Keyboard aim mask $mask / facingRight=$right" }
    }
}
$keys = Get-AimKeys 9
$mouseDir = $resolve.Invoke($null, @([UnityEngine.Vector2]::right, $true, $keys, $false))
if ($mouseDir -ne [UnityEngine.Vector2]::right) { throw 'Mouse lost priority to diagonal keys.' }
$actions.Left.LastInputType = [InControl.BindingSourceType]::DeviceBindingSource
if ((Get-AimKeys 9) -ne [UnityEngine.Vector2]::zero) { throw 'Mixed keyboard and stick created a diagonal.' }
Write-Host 'PASS 32 keyboard direction and facing combinations, mouse priority and mixed input'

$selectMouse = $aim.GetMethod('SelectMouse', $flags)
foreach ($test in @(
    @($false, $false, $false, 'KeyBindingSource', $false),
    @($false, $true,  $false, 'None', $true),
    @($false, $false, $false, 'MouseBindingSource', $true),
    @($true,  $false, $false, 'None', $true),
    @($true,  $false, $false, 'KeyBindingSource', $true),
    @($true,  $false, $true,  'None', $false),
    @($true,  $false, $false, 'DeviceBindingSource', $false),
    @($true,  $false, $false, 'UnknownDeviceBindingSource', $false)
)) {
    $argsForTest = @($test[0], $test[1], $test[2], [InControl.BindingSourceType]$test[3])
    if ($selectMouse.Invoke($null, $argsForTest) -ne $test[4]) { throw "Mouse activation $test" }
}
Write-Host 'PASS 8 mouse activation and gamepad handoff checks'

# Подъём на уступ временно отключает ввод персонажа. Проверяем общее условие
# для Tick и перехвата SetCursorEnabled без обращения к системному курсору.
$trackCursor = $aim.GetMethod('CanTrackCursor', $flags)
$ownsCursor = $aim.GetField('ownsCursor', $flags)
$gm = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([GameManager])
$gameState = [GameManager].GetField('<GameState>k__BackingField', $flags)
$gameState.SetValue($gm, [GlobalEnums.GameState]::PLAYING)
$hero = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([HeroController])
$hero.cState = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([HeroControllerStates])
$hero.playerData = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([PlayerData])
function Assert-CursorTracking([bool]$expected, [string]$step) {
    if ($trackCursor.Invoke($null, @($gm, $hero)) -ne $expected) { throw "Cursor tracking: $step" }
}
try {
    Assert-CursorTracking $false 'no initial capture while input is blocked'
    $hero.acceptingInput = $true
    Assert-CursorTracking $true 'capture before climb'
    $ownsCursor.SetValue($null, $true)
    $hero.acceptingInput = $false
    [HeroControllerStates].GetField('mantling', $flags).SetValue($hero.cState, $true)
    Assert-CursorTracking $true 'climbing without input'
    [HeroControllerStates].GetField('mantling', $flags).SetValue($hero.cState, $false)
    Assert-CursorTracking $true 'between animation and control return'
    $hero.acceptingInput = $true
    Assert-CursorTracking $true 'after climb'

    $gm.isPaused = $true
    Assert-CursorTracking $false 'pause'
    $gm.isPaused = $false
    $hero.playerData.isInventoryOpen = $true
    Assert-CursorTracking $false 'inventory'
    $hero.playerData.isInventoryOpen = $false
    [HeroControllerStates].GetField('transitioning', $flags).SetValue($hero.cState, $true)
    Assert-CursorTracking $false 'scene transition'
    [HeroControllerStates].GetField('transitioning', $flags).SetValue($hero.cState, $false)
    foreach ($state in [Enum]::GetValues([GlobalEnums.GameState])) {
        $gameState.SetValue($gm, $state)
        Assert-CursorTracking ($state -eq [GlobalEnums.GameState]::PLAYING) $state
    }
} finally { $ownsCursor.SetValue($null, $false) }
Write-Host 'PASS cursor acquisition, ledge climb, recovery, pause, inventory, transition and game states'

$skip = $rules.GetMethod('SkipMachineGrant', $flags)
foreach ($mask in 0..31) {
    $scene = if ($mask -band 8) { 'Hang_06_Bank' } else { 'OtherScene' }
    $pickup = if ($mask -band 16) { 'Rosary Cannon Pickup' } else { 'Other Pickup' }
    $values = [object[]]@([bool]($mask -band 1),[bool]($mask -band 2),[bool]($mask -band 4),$scene,$pickup)
    if ($skip.Invoke($null, $values) -ne ($mask -eq 31)) { throw "Incorrect machine pickup $mask" }
}
Write-Host 'PASS 32 combinations for repeated machine pickup'

$assets = Join-Path $SilksongPath 'Hollow Knight Silksong_Data\StreamingAssets\aa\StandaloneWindows64'
$pickups = Join-Path $assets 'dataassets_assets_assets\dataassets\collectables\fakecollectables.bundle'
$items = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes($pickups))
if ($items -notmatch '(?s)Tool Pouch Pickup\x00.{0,80}INV_MSG_TOOLPOUCH_UPGRADE\x00.{0,80}ToolPouchUpgrades\x00') {
    throw 'Check tool pouch pickup and linked PlayerData field.'
}
Write-Host 'PASS tool pouch pickup and upgrade counter in item data (static only)'

$bundle = Join-Path $assets 'fsmtemplates_assets_shared.bundle'
$templates = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes($bundle))
$contracts = @(
    @('Take Control','RelinquishControlNotVelocity',850),
    @('RC Charge Ground','ListenForToolThrow',650),
    @('RC Charge Air','ListenForToolThrow',725),
    @('RC Charge Air','CheckIsCharacterGrounded',500),
    @('Shoot Start Air','Rosary Cannon Air Shoot',400),
    @('Shoot Loop','ListenForToolThrow',740),
    @('Shoot Loop','GetToolEquipInfo',600),
    @('Shoot','CustomToolUsage',200),
    @('Shoot Turn','GetToolEquipInfo',400),
    @('Shoot Turn','CustomToolUsage',450),
    @('Shoot Loop','ListenForRight',780),
    @('Shoot Loop','ListenForLeft',780),
    @('Shoot Land','ListenForToolThrow',710),
    @('Shoot','SpawnProjectileV2',400),
    @('Shoot Turn','FlingObjectsFromGlobalPoolTime',1300),
    @('Big Shoot','Rigidbody2DMoveBy',200),
    @('Shoot Loop','SetVelocityByScale',1250),
    @('Shoot','Rosary Cannon Shoot Effect',1100),
    @('Attack Cancel','SetStartWithAttack',450),
    @('Dash Stab Dir','Start Attack',200),
    @('Can Bind?','PlayerdataIntCompare',1150),
    @('Can Quick Craft?','TryReplenishTools',680),
    @('Quick Craft?','CheckIfCrestEquipped',400),
    @('Quick Craft Start','TakeSilk',330),
    @('Quick Craft Burst','TryReplenishTools',700)
)
foreach ($contract in $contracts) {
    $pattern = [regex]::Escape($contract[0]) + '\x00.{0,' + $contract[2] + '}' + [regex]::Escape($contract[1])
    if (![regex]::IsMatch($templates,$pattern,[Text.RegularExpressions.RegexOptions]::Singleline)) {
        throw "Check PlayMaker template for $($contract[0])"
    }
}
Write-Host "PASS $($contracts.Count) PlayMaker string pairs (static only)"

# В шаблоне 1.1.33404 строки Unity имеют 32-битную длину и выравнивание на 4 байта.
# Проверяем упорядоченные записи переходов целиком, без привязки к смещениям в файле.
function Get-FsmTextPattern([string]$name) {
    $length = [Text.Encoding]::Latin1.GetString([BitConverter]::GetBytes($name.Length))
    $padding = [string]::new([char]0, (4 - $name.Length % 4) % 4)
    return [regex]::Escape($length + $name + $padding)
}
function Assert-FsmTransitions([string]$state, [Collections.Specialized.OrderedDictionary]$transitions) {
    $count = [Text.Encoding]::Latin1.GetString([BitConverter]::GetBytes($transitions.Count))
    $pattern = (Get-FsmTextPattern $state) + '.{36}' + [regex]::Escape($count)
    foreach ($pair in $transitions.GetEnumerator()) {
        $pattern += (Get-FsmTextPattern $pair.Key) + '.{8}' + (Get-FsmTextPattern $pair.Value) + '.{16}'
    }
    if (![regex]::IsMatch($templates,$pattern,[Text.RegularExpressions.RegexOptions]::Singleline)) {
        throw "Unexpected PlayMaker transitions for $state"
    }
}
Assert-FsmTransitions 'RC Charge' ([ordered]@{ GROUND = 'RC Charge Ground'; AIR = 'RC Charge Air' })
Assert-FsmTransitions 'RC Charge Air' ([ordered]@{
    FINISHED = 'Shoot Start Air'
    LAND = 'Shoot Land'
    END = 'Stop Rosary Cannon Charge'
})
Assert-FsmTransitions 'RC Charge Ground' ([ordered]@{ FINISHED = 'Shoot Start Ground'; END = 'Stop Rosary Cannon Charge' })
Assert-FsmTransitions 'Shoot Start Air' ([ordered]@{ FINISHED = 'Shoot Start' })
Assert-FsmTransitions 'Shoot Start Ground' ([ordered]@{ FINISHED = 'Shoot Start' })
Assert-FsmTransitions 'Shoot Start' ([ordered]@{ FINISHED = 'Big Shoot' })
Assert-FsmTransitions 'Big Shoot' ([ordered]@{ FINISHED = 'Shoot' })
Assert-FsmTransitions 'Shoot Loop' ([ordered]@{
    FINISHED = 'Shoot'
    END = 'Return Control'
    LAND = 'Shoot Land'
    TURN = 'Shoot Turn Angles'
    AIR = 'Shoot Fall'
})
Assert-FsmTransitions 'Shoot Turn' ([ordered]@{
    FINISHED = 'Shoot Turn End'
    LAND = 'Shoot Land'
    AIR = 'Shoot Fall'
    END = 'Stop Rosary Cannon Charge'
})
Assert-FsmTransitions 'Shoot Fall' ([ordered]@{ FINISHED = 'Shoot Loop' })
Assert-FsmTransitions 'Shoot Land' ([ordered]@{ FINISHED = 'Shoot Start Ground'; END = 'Stop Rosary Cannon Charge' })
Assert-FsmTransitions 'Shoot' ([ordered]@{ FINISHED = 'Shoot Loop' })
Write-Host 'PASS 24 serialized PlayMaker transitions across 12 cannon states including air charge (static only)'

Assert-FsmTransitions 'Check Ledge' ([ordered]@{ CANCEL = 'Test Break'; FINISHED = 'Take Control' })
Assert-FsmTransitions 'Take Control' ([ordered]@{ FINISHED = 'Cling' })
Assert-FsmTransitions 'Cling' ([ordered]@{ FINISHED = 'Vault'; 'DO SPRINT' = 'Queue Sprint' })
Write-Host 'PASS 5 serialized PlayMaker ledge transitions (static only)'
