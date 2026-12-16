using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

namespace Bazoolka;

[HarmonyPatch]
internal static class Reload
{
    private static Fsm request;
    private static ToolItem gun;
    private static bool paid;
    private static bool started;
    private static bool completed;
    [ThreadStatic] private static bool skipWaste;

    internal static void Reset()
    {
        if (request != null) request.StateChanged -= OnState;
        request = null;
        gun = null;
        paid = started = completed = false;
    }

    private static void OnState(FsmState state)
    {
        if (state.Name is "Can Bind?" or "Idle" or "Cancel Frame" or "End Bind") Reset();
    }

    // Эту же ёмкость читают при выдаче до экипировки, в инвентаре и на HUD.
    [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.GetToolStorageAmount)), HarmonyPostfix]
    private static void MagazineCapacity(ToolItem tool, ref int __result)
    {
        if (!Cannon.Is(tool) || !PlayerData.HasInstance || ToolItemManager.IsCustomToolOverride) return;
        __result = MagazineSettings.Capacity(PlayerData.instance.ToolPouchUpgrades);
    }

    // Get уже увеличил связанный счётчик на единицу. Смена знака сюда не попадает.
    [HarmonyPatch(typeof(PlayerDataCollectable), nameof(PlayerDataCollectable.Get)), HarmonyPostfix]
    private static void PouchUpgrade(string ___linkedPDInt)
    {
        if (!MagazineSettings.RefillOnUpgrade || ___linkedPDInt != nameof(PlayerData.ToolPouchUpgrades) ||
            !PlayerData.HasInstance || PlayerData.instance.ToolPouchUpgrades is < 1 or > MagazineSettings.MaxUpgrades ||
            ToolItemManager.IsCustomToolOverride) return;

        var cannon = ToolItemManager.GetToolByName(Cannon.Name);
        if (!cannon || !cannon.SavedData.IsUnlocked) return;
        FillMagazine(cannon);
        Plugin.Trace("Pouch upgraded, magazine " + cannon.SavedData.AmountLeft);
    }

    private static void FillMagazine(ToolItem cannon)
    {
        int capacity = ToolItemManager.GetToolStorageAmount(cannon);
        int remaining = cannon.SavedData.AmountLeft;
        if (remaining < capacity) cannon.CollectFree(capacity - remaining);
    }

    // В конце Can Bind? уже выполнены игровые проверки управления, таймера и блокировки.
    // Состояние запроса захватывает одно нажатие, а не требует держать вверх до конца анимации.
    [HarmonyPatch(typeof(PlayerdataIntCompare), nameof(PlayerdataIntCompare.OnEnter)), HarmonyPrefix]
    private static bool Begin(PlayerdataIntCompare __instance)
    {
        if (__instance.State?.Name != "Can Bind?" || __instance.playerdataInt.Value != "silk" ||
            !Session.IsBind(__instance.Fsm)) return true;

        Reset();
        var hero = HeroController.instance;
        var active = Cannon.Active(hero);
        if (!active || !Cannon.Inputs.Up.IsPressed) return true;
        paid = Rules.PayForCraft(hero.IsArchitectCrestEquipped(), hero.playerData.silk,
            __instance.compareTo.Value, CanActuallyCraft);
        gun = active;
        request = __instance.Fsm;
        request.StateChanged += OnState;
        Plugin.Trace(paid ? "Reload + Architect craft" : "Reload only");
        // Не переходить в Not Enough и не активировать запасное связывание.
        __instance.Finish();
        return false;
    }

    private static bool ForRequest(FsmStateAction action) => request != null && request == action.Fsm;

    [HarmonyPatch(typeof(ListenForUp), nameof(ListenForUp.OnEnter)), HarmonyPrefix]
    private static bool RememberDirection(ListenForUp __instance)
    {
        if (!ForRequest(__instance) || __instance.State.Name != "Can Quick Craft?") return true;
        __instance.isPressedBool.Value = true;
        __instance.Finish();
        return false;
    }

    // Только две проверки в графе связывания. Сам знак и остальные его эффекты не меняются.
    [HarmonyPatch(typeof(CheckIfCrestEquipped), "get_IsTrue"), HarmonyPostfix]
    private static void PermitCraft(CheckIfCrestEquipped __instance, ref bool __result)
    {
        if (ForRequest(__instance) && __instance.State.Name is "Can Quick Craft?" or "Quick Craft?")
            __result = true;
    }

    [HarmonyPatch(typeof(TakeSilk), nameof(TakeSilk.OnEnter)), HarmonyPrefix]
    private static bool TakeCost(TakeSilk __instance)
    {
        if (!ForRequest(__instance) || __instance.State.Name != "Quick Craft Start") return true;
        if (!started)
        {
            started = true;
            if (paid && Cannon.Active(HeroController.instance) == gun) return true;
            paid = false;
        }
        __instance.Finish();
        return false;
    }

    [HarmonyPatch(typeof(TryReplenishTools), "get_IsTrue"), HarmonyPrefix]
    private static bool Craft(TryReplenishTools __instance, ref bool __result)
    {
        if (!ForRequest(__instance)) return true;
        if (__instance.State.Name == "Can Quick Craft?")
        {
            __result = true;
            return false;
        }
        if (__instance.State.Name != "Quick Craft Burst" || !__instance.DoReplenish.Value) return true;
        __result = true;
        if (!started || completed || !gun || Cannon.Active(HeroController.instance) != gun) return false;
        completed = true;
        FillMagazine(gun);
        Plugin.Trace("Reload completed, magazine " + gun.SavedData.AmountLeft);
        // Игра сама пропускает OneForOne, в том числе Rosary Cannon.
        if (paid) __result = WithoutWaste(true);
        return false;
    }

    private static bool CanActuallyCraft() => WithoutWaste(false);

    private static bool WithoutWaste(bool replenish)
    {
        bool previous = skipWaste;
        skipWaste = true;
        try
        {
            return ToolItemManager.TryReplenishTools(replenish, ToolItemManager.ReplenishMethod.QuickCraft);
        }
        finally { skipWaste = previous; }
    }

    // Если игра не смогла пополнить ни один инструмент, QuickCraft обычно всё равно
    // списывает осколки. Пропускаем только эту последнюю ветку во время нашего вызова.
    [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.TryReplenishTools)), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> NoWaste(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var filter = Hooks.Method(typeof(Reload), nameof(FallbackMethod));
        var ceiling = Hooks.Method(typeof(UnityEngine.Mathf), nameof(UnityEngine.Mathf.CeilToInt));
        int count = 0;
        for (int i = 0; i < code.Count; i++)
        {
            yield return code[i];
            if (i < 2 || i + 6 >= code.Count || code[i].opcode != OpCodes.Ldarg_1 ||
                code[i-2].opcode != OpCodes.Ldloc_0 || !code[i-1].Branches(out _) ||
                code[i+1].opcode != OpCodes.Ldc_I4_1 || !code[i+2].Branches(out _) ||
                code[i+3].opcode != OpCodes.Ldsfld || code[i+4].opcode != OpCodes.Ldc_I4_1 ||
                code[i+5].opcode != OpCodes.Ldelem_R4 ||
                !code[i+6].Calls(ceiling))
                continue;
            yield return new CodeInstruction(OpCodes.Call, filter);
            count++;
        }
        if (count != 1) throw new InvalidOperationException("Unexpected empty quick craft branch.");
    }

    private static ToolItemManager.ReplenishMethod FallbackMethod(ToolItemManager.ReplenishMethod method) =>
        skipWaste ? ToolItemManager.ReplenishMethod.Bench : method;

    [HarmonyPatch(typeof(ToolItem), nameof(ToolItem.CanReload)), HarmonyPostfix]
    private static void HideBenchReload(ToolItem __instance, ref bool __result)
    {
        if (Cannon.Is(__instance)) __result = false;
    }

    [HarmonyPatch(typeof(ToolItem), nameof(ToolItem.ReloadSingle)), HarmonyPrefix]
    private static bool BlockBenchReload(ToolItem __instance) => !Cannon.Is(__instance);
}
