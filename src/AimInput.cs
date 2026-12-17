using GlobalEnums;
using HarmonyLib;
using InControl;
using UnityEngine;

namespace Bazoolka;

[HarmonyPatch]
internal static class AimInput
{
    private static bool ownsCursor, originalVisibility, mouseActive;
    private static CursorLockMode originalLock;
    private static Vector2 cursorPosition, heldStick;
    private static int sampledFrame = -1;

    internal static bool ControlsFacing { get; private set; }
    internal static float StickDeflection { get; private set; }

    private static bool Gamepad(BindingSourceType source) =>
        source is BindingSourceType.DeviceBindingSource or BindingSourceType.UnknownDeviceBindingSource;

    // У MoveVector свои привязки и источник. Правый стик и кнопки других
    // действий не должны менять угол, даже если изменился общий LastInputType.
    private static Vector2 MovementStick(HeroActions input) =>
        Gamepad(input.MoveVector.LastInputType) ? input.MoveVector.Value : Vector2.zero;

    // Учитываем источник кнопки атаки только в кадре нажатия. Нажатия клавиш
    // на клавиатуре не должны сбрасывать активный курсор.
    private static bool SelectMouse(bool active, bool moved, bool stick, BindingSourceType attack) =>
        !stick && !Gamepad(attack) && (active || moved || attack == BindingSourceType.MouseBindingSource);

    private static bool Key(PlayerAction action) =>
        action.IsPressed && action.LastInputType == BindingSourceType.KeyBindingSource;

    // Используем назначенные в игре действия. Только пара из разных осей
    // даёт диагональ. Одиночная ↓ на земле по-прежнему означает выстрел вперёд.
    private static Vector2 KeyboardAim(HeroActions input)
    {
        bool up = Key(input.Up), down = Key(input.Down);
        if (up != down)
        {
            bool left = Key(input.Left), right = Key(input.Right);
            if (left != right) return new Vector2(left ? -1 : 1, up ? 1 : -1);
        }
        return up ? Vector2.up : Vector2.zero;
    }

    // В обычной очереди одиночные ← и → слушает Shoot Loop. При пустом
    // магазине он не выполняется, а мышь и стик сохраняют прежний приоритет.
    internal static float EmptyFacingX(HeroActions input, float aimX)
    {
        if (ControlsFacing) return aimX;
        bool left = Key(input.Left), right = Key(input.Right);
        return left == right ? 0f : right ? 1f : -1f;
    }

    internal static void EndBurst()
    {
        heldStick = Vector2.zero;
        StickDeflection = 0f;
        ControlsFacing = false;
    }

    internal static bool InGameplay(GameManager gm, HeroController hero) =>
        gm.GameState == GameState.PLAYING && !gm.isPaused &&
        hero.cState != null && !hero.cState.transitioning &&
        hero.playerData != null && !hero.playerData.isInventoryOpen;

    // При подъёме на уступ RelinquishControl временно сбрасывает acceptingInput.
    // Проверяем его только при захвате. Даже один кадр с Locked центрирует курсор.
    private static bool CanTrackCursor(GameManager gm, HeroController hero) =>
        InGameplay(gm, hero) && (ownsCursor || hero.acceptingInput || CannonAim.InUse);

    private static bool Playable(GameManager gm, HeroController hero) =>
        Application.isFocused && gm && hero && CanTrackCursor(gm, hero) &&
        gm.inputHandler && gm.inputHandler.inputActions != null && Cannon.Active(hero);

    internal static void Reset()
    {
        if (ownsCursor)
        {
            // При открытии меню игра уже могла вернуть себе курсор. Не затираем её решение.
            if (Cursor.lockState == CursorLockMode.Confined)
            {
                Cursor.lockState = originalLock;
                Cursor.visible = originalVisibility;
            }
            ownsCursor = false;
        }
        mouseActive = false;
        sampledFrame = -1;
    }

    // Во время игры InputHandler.Update каждый кадр вызывает SetCursorEnabled(false).
    // Сохраняем свободный курсор только пока прицел им владеет. В меню, на паузе
    // и после снятия пушки штатная обработка продолжает работать.
    [HarmonyPatch(typeof(InputHandler), "SetCursorEnabled"), HarmonyPrefix]
    private static bool AllowCursorChange(bool isEnabled)
    {
        if (!ownsCursor) return true;
        if (!isEnabled && Playable(GameManager.UnsafeInstance, HeroController.UnsafeInstance)) return false;
        Reset();
        return true;
    }

    internal static void Tick()
    {
        if (!Plugin.MouseAim || sampledFrame == Time.frameCount) return;
        var gm = GameManager.UnsafeInstance;
        var hero = HeroController.UnsafeInstance;
        var mouse = InControl.InputManager.MouseProvider;
        if (!Playable(gm, hero) || mouse == null || !mouse.HasMousePresent())
        {
            Reset();
            return;
        }
        sampledFrame = Time.frameCount;
        var inputs = gm.inputHandler.inputActions;
        bool acquired = !ownsCursor;
        if (acquired)
        {
            originalLock = Cursor.lockState;
            originalVisibility = Cursor.visible;
            ownsCursor = true;
            Plugin.Trace("Aim / mouse detected");
        }
        if (Cursor.lockState != CursorLockMode.Confined) Cursor.lockState = CursorLockMode.Confined;

        // Координаты и смещение берём из одного кадра InControl. Перемещение
        // самим окном при освобождении курсора не должно включить прицел.
        cursorPosition = mouse.GetPosition();
        bool moved = !acquired && (mouse.GetDeltaX() != 0 || mouse.GetDeltaY() != 0);
        bool wasActive = mouseActive;
        var attack = inputs.Attack.WasPressed ? inputs.Attack.LastInputType : BindingSourceType.None;
        mouseActive = SelectMouse(wasActive, moved, MovementStick(inputs) != Vector2.zero, attack);
        if (wasActive != mouseActive) Plugin.Trace(mouseActive ? "Aim / mouse active" : "Aim / gamepad active");
        if (Cursor.visible != mouseActive) Cursor.visible = mouseActive;
    }

    internal static Vector2 Direction(HeroController hero, Vector3 origin)
    {
        Tick();
        var inputs = Cannon.Inputs;
        var camera = mouseActive && GameCameras.SilentInstance ? GameCameras.SilentInstance.mainCamera : null;
        Vector2 raw = MovementStick(inputs);
        if (camera)
        {
            Vector3 screen = cursorPosition;
            screen.z = camera.WorldToScreenPoint(origin).z;
            raw = camera.ScreenToWorldPoint(screen) - origin;
        }
        return Resolve(raw, camera != null, KeyboardAim(inputs), hero.cState.facingRight);
    }

    // Сохраняем уже ограниченный угол в мировых координатах на всю очередь,
    // включая разворот, падение и приземление. В паузе сбрасывается только курсор.
    internal static Vector2 Resolve(Vector2 raw, bool mouse, Vector2 keys, bool faceRight)
    {
        if (mouse) heldStick = Vector2.zero;
        bool stick = !mouse && raw != Vector2.zero;
        // После отпускания стика сохраняется только угол, нить возвращается ближе к дулу.
        StickDeflection = 0f;
        ControlsFacing = mouse || stick || heldStick != Vector2.zero || keys.x != 0;
        if (!mouse && !stick)
        {
            if (heldStick != Vector2.zero) return heldStick;
            raw = keys;
        }
        if (!Rules.AimDirection(raw.x, raw.y, faceRight, out float x, out float y))
            return faceRight ? Vector2.right : Vector2.left;
        var direction = new Vector2(x, y);
        if (stick)
        {
            heldStick = direction;
            // Используем сигнал InControl до нормализации и ограничения угла.
            StickDeflection = Mathf.Clamp01(raw.magnitude);
        }
        return direction;
    }
}
