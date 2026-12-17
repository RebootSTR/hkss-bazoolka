using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using HutongGames.PlayMaker;

namespace Bazoolka;

[HarmonyPatch]
internal static class Session
{
    // Флаг хранится в самом слоте. Перенос или удаление слота не оставляет стороннего файла.
    private const string Marker = "starter-v1";
    private static PlayerData pending;
    private static Fsm tools;
    private static Fsm bind;

    internal static Fsm Tools => tools;

    internal static bool IsTools(Fsm fsm) => fsm != null && (fsm == tools ||
        (fsm.GetState("RC Charge Ground") != null && fsm.GetState("Shoot Loop") != null));

    internal static bool IsBind(Fsm fsm) => fsm != null && (fsm == bind ||
        (HeroController.instance && HeroController.instance.spellControl &&
         HeroController.instance.spellControl.Fsm == fsm) ||
        (fsm.GetState("Quick Craft Burst") != null && fsm.GetState("Can Quick Craft?") != null));

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.StartNewGame)), HarmonyPostfix]
    private static void NewRun(GameManager __instance, bool bossRushMode)
    {
        Reset();
        if (!bossRushMode) pending = __instance.playerData;
    }

    // В старом слоте или после изменения конфига запас может превышать новый предел.
    [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.SetupExistingPlayerData)), HarmonyPostfix]
    private static void LimitLoadedMagazine(PlayerData __instance)
    {
        if (__instance.Tools == null) return;
        var data = __instance.GetToolData(Cannon.Name);
        if (!data.IsUnlocked) return;
        int capacity = MagazineSettings.Capacity(__instance.ToolPouchUpgrades);
        if (data.AmountLeft <= capacity) return;
        data.AmountLeft = capacity;
        __instance.SetToolData(Cannon.Name, data);
    }

    [HarmonyPatch(typeof(HeroController), "Start"), HarmonyPostfix]
    private static void HeroReady(HeroController __instance, PlayMakerFSM ___toolEventTarget)
    {
        Detach();
        if (___toolEventTarget) tools = ___toolEventTarget.Fsm;
        if (__instance.spellControl) bind = __instance.spellControl.Fsm;
        if (tools != null) tools.StateChanged += OnToolState;
        if (bind != null) bind.StateChanged += OnBindState;
        Tick();
    }

    private static void OnToolState(FsmState state)
    {
        Plugin.Trace("Tools / " + state.Name);
        CannonAim.OnState(state);
    }
    private static void OnBindState(FsmState state) => Plugin.Trace("Bind / " + state.Name);

    private static void Detach()
    {
        EmptyHold.ResetDraw();
        CannonAim.ResetPose();
        AimGuide.Release();
        AimInput.Reset();
        Reload.Reset();
        Projectiles.Reset();
        if (tools != null) tools.StateChanged -= OnToolState;
        if (bind != null) bind.StateChanged -= OnBindState;
        tools = bind = null;
    }

    internal static void Reset()
    {
        pending = null;
        Detach();
    }

    internal static void Tick()
    {
        if (pending == null) return;
        var pd = pending;
        var gm = GameManager.instance;
        if (!gm || gm.playerData != pd || PlayerData.instance != pd)
        {
            pending = null;
            return;
        }
        var hero = HeroController.instance;
        if (!hero || hero.playerData != pd || !gm.IsGameplayScene() || !hero.spellControl ||
            pd.CurrentCrestID != "Hunter" || SceneData.instance == null ||
            ToolItemManager.IsCustomToolOverride || pd.ToolEquips == null || pd.Tools == null)
            return;
        var crest = ToolItemManager.GetCrestByName(pd.CurrentCrestID);
        var gun = ToolItemManager.GetToolByName(Cannon.Name);
        if (!crest || !gun || crest.Slots == null) return;
        var loadout = pd.ToolEquips.GetData(pd.CurrentCrestID);
        if (!loadout.IsUnlocked) return;
        // AutoEquip выбирает последнюю свободную ячейку, включая закрытые.
        var names = new List<string>();
        int slot = -1;
        for (int i = 0; i < crest.Slots.Length; i++)
        {
            var info = crest.Slots[i];
            string current = loadout.Slots != null && i < loadout.Slots.Count
                ? loadout.Slots[i].EquippedTool : null;
            names.Add(current ?? string.Empty);
            if (info.Type == ToolItemType.Red && !info.IsLocked && string.IsNullOrEmpty(current) && slot < 0)
                slot = i;
        }
        pending = null;
        if (slot < 0 || gun.IsUnlocked)
        {
            Plugin.Log.LogWarning("Starter skipped: occupied slot or cannon already owned.");
            return;
        }
        var original = gun.SavedData;
        var data = original;
        data.IsUnlocked = true;
        data.IsHidden = false;
        data.AmountLeft = ToolItemManager.GetToolStorageAmount(gun);
        var flags = SceneData.instance.PersistentBools;
        var updated = new List<string>(names) { [slot] = Cannon.Name };
        try
        {
            gun.SavedData = data;
            flags.SetValue(new PersistentItemData<bool> { SceneName = Plugin.Id, ID = Marker, Value = true });
            ToolItemManager.SetEquippedTools(pd.CurrentCrestID, updated);
            ToolItemManager.SendEquippedChangedEvent(true);
            Plugin.Log.LogInfo("Starter equipped, magazine " + data.AmountLeft);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError(ex);
            flags.Remove(Plugin.Id, Marker);
            gun.SavedData = original;
            ToolItemManager.SetEquippedTools(pd.CurrentCrestID, names);
            ToolItemManager.SendEquippedChangedEvent(true);
        }
    }

    private static bool HasStarter => SceneData.instance != null &&
        SceneData.instance.PersistentBools.GetValueOrDefault(Plugin.Id, Marker);

    private static bool Deferred(PlayerData pd) =>
        pd != null && !pd.destroyedRosaryCannonMachine && HasStarter;

    // У уже открытого инструмента TryGet ведёт в Unlock с полным пополнением.
    // Пропускаем только выдачу. У объекта остаются OnPickup, OnPickedUp и завершение подбора.
    [HarmonyPatch(typeof(CollectableItemPickup), "DoPickupAction"), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> MachinePickup(IEnumerable<CodeInstruction> instructions)
    {
        var get = Hooks.Method(typeof(SavedItem), nameof(SavedItem.TryGet));
        var wrapper = Hooks.Method(typeof(Session), nameof(TryPickup));
        int count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(get))
            {
                instruction.opcode = OpCodes.Ldarg_0;
                instruction.operand = null;
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Call, wrapper);
                count++;
            }
            else yield return instruction;
        }
        if (count != 1) throw new InvalidOperationException("Unexpected item pickup.");
    }

    private static bool TryPickup(SavedItem item, bool breakIfAtMax, bool showPopup, CollectableItemPickup pickup)
    {
        if (item is ToolItem tool && Cannon.Is(tool) && PlayerData.instance is { } pd &&
            Rules.SkipMachineGrant(HasStarter, tool.SavedData.IsUnlocked, pd.destroyedRosaryCannonMachine,
                pickup.gameObject.scene.name, pickup.gameObject.name))
        {
            Plugin.Trace("Starter already owned, keeping magazine " + tool.SavedData.AmountLeft);
            return true;
        }
        return item.TryGet(breakIfAtMax, showPopup);
    }

    // Уведомление с кнопкой слота вводило бы в заблуждение. SeenToolUsePrompt
    // не меняем, чтобы оно по-прежнему появилось на первом другом инструменте.
    [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.SendEquippedChangedEvent)), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> SlotReminder(IEnumerable<CodeInstruction> instructions)
    {
        var filter = Hooks.Method(typeof(Session), nameof(ReminderTool));
        int count = 0;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (instruction.opcode == OpCodes.Ldfld && instruction.operand is System.Reflection.FieldInfo field &&
                field.DeclaringType == typeof(ToolItemManager) && field.Name == "lastEquippedAttackTool" &&
                field.FieldType == typeof(ToolItem))
            {
                yield return new CodeInstruction(OpCodes.Call, filter);
                count++;
            }
        }
        if (count != 1) throw new InvalidOperationException("Unexpected tool tutorial.");
    }

    private static ToolItem ReminderTool(ToolItem tool) => Cannon.Is(tool) ? null : tool;

    // CountGameCompletion использует отдельный подсчёт через GetCount, минуя GetCompletionAmount.
    [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.CountGameCompletion)), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> FilterProgress(IEnumerable<CodeInstruction> instructions)
    {
        var original = Hooks.Method(typeof(ToolItemManager), nameof(ToolItemManager.GetUnlockedTools));
        var wrapper = Hooks.Method(typeof(Session), nameof(CountableTools));
        int count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(original))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = wrapper;
                count++;
            }
            yield return instruction;
        }
        if (count != 1) throw new InvalidOperationException("Unexpected completion counter.");
    }

    private static IEnumerable<ToolItem> CountableTools()
    {
        var unlocked = ToolItemManager.GetUnlockedTools();
        return Deferred(PlayerData.instance) ? unlocked.Where(item => !Cannon.Is(item)) : unlocked;
    }

    [HarmonyPatch(typeof(ToolItem), nameof(ToolItem.GetCompletionAmount)), HarmonyPostfix]
    private static void ItemProgress(ToolItem __instance, ref int __result)
    {
        if (__result != 0 && Cannon.Is(__instance) && Deferred(PlayerData.instance)) __result = 0;
    }
}
