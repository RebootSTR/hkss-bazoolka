using System;

namespace Bazoolka;

internal static class Rules
{
    // Вверх даёт строго нулевую боковую отдачу, включая первый толчок.
    internal static float RecoilX(float original, float directionX) =>
        -Math.Abs(original) * directionX;

    // Вне дуги 270° проецируем вектор на ближайшую нижнюю диагональ.
    // При x == 0 обе границы равноудалены. Сторону передаёт вызывающий код.
    internal static bool AimDirection(float x, float y, bool faceRight, out float nx, out float ny)
    {
        nx = ny = 0;
        if (float.IsInfinity(x) || float.IsInfinity(y)) return false;
        if (y < -Math.Abs(x))
        {
            x = x == 0 ? (faceRight ? 1 : -1) : Math.Sign(x);
            y = -1;
        }
        double length = Math.Sqrt((double)x * x + (double)y * y);
        if (!(length > 0)) return false;
        nx = (float)(x / length);
        ny = (float)(y / length);
        return true;
    }

    // Исходная ось точки вылета смотрит влево, в том числе у зеркального спрайта.
    internal static float LocalRotation(float localX, float localY) =>
        (float)(Math.Atan2(-localY, -localX) * (180.0 / Math.PI));

    // Та же граница, что у HeroController.DidAttack. На всю очередь один таймер.
    internal static float SilkInterval(float duration, float cooldown, float quickCooldown, bool quickening) =>
        Math.Max(duration, quickening ? quickCooldown : cooldown);

    internal static bool PayForCraft(bool architect, int silk, int cost, Func<bool> canReplenish) =>
        architect && silk >= cost && canReplenish();

    internal static bool SkipMachineGrant(bool starter, bool owned, bool destroyed, string scene, string pickup) =>
        starter && owned && destroyed && string.Equals(scene, "Hang_06_bank", StringComparison.OrdinalIgnoreCase) &&
        pickup == "Rosary Cannon Pickup";
}
