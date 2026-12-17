using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using GlobalEnums;
using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using InControl;

namespace Bazoolka;

[HarmonyPatch]
internal static class Firing
{
    private static readonly MethodInfo Throw = Hooks.Method(typeof(HeroController), "ThrowTool");
    [ThreadStatic] private static bool firing;

    // В норме Take Control уже отключает ходьбу. Если игра вернула ввод
    // до конца очереди, не даём Move заменить отдачу скоростью ходьбы.
    [HarmonyPatch(typeof(HeroController), "DoMovement"), HarmonyPrefix]
    private static void StopWalking(HeroController __instance, ref bool useInput)
    {
        if (useInput && CannonAim.InUse && Cannon.Active(__instance)) useInput = false;
    }

    [HarmonyPatch(typeof(Fsm), nameof(Fsm.SwitchState)), HarmonyPrefix]
    private static void RouteState(Fsm __instance, ref FsmState toState)
    {
        if (toState == null) return;
        if (EmptyHold.IsDrawing(__instance))
        {
            toState = EmptyHold.RouteDraw(__instance, toState);
            return;
        }
        if (EmptyHold.IsShotExit(__instance.ActiveState?.Name, toState.Name))
        {
            if (Session.IsTools(__instance)) toState = EmptyHold.AfterShot(__instance, toState);
            return;
        }

        // У спринта собственная ветка удара. Attack Cancel передаёт нажатие в обычный DoAttack.
        if (toState.Name != "Dash Stab Dir") return;
        var hero = HeroController.instance;
        if (!hero || !hero.sprintFSM || __instance != hero.sprintFSM.Fsm || !Cannon.Active(hero)) return;
        toState = __instance.GetState("Attack Cancel") ?? toState;
    }

    // DoAttack уже выбрал направление с учётом земли, отскока и особых состояний знака.
    [HarmonyPatch(typeof(HeroController), "Attack"), HarmonyPrefix]
    private static bool Attack(HeroController __instance, AttackDirection attackDir,
        ref ToolItem ___willThrowTool, ref bool ___attackQueuing)
    {
        if (attackDir == AttackDirection.downward) return true;
        var gun = Cannon.Active(__instance);
        if (!gun) return true;
        // Буфер атаки не должен повторять пустой сигнал и менять направление на удар при удержании.
        ___attackQueuing = false;
        var binding = ToolItemManager.GetAttackToolBinding(gun);
        if (!binding.HasValue || firing) return false;
        if (gun.IsEmpty)
        {
            ToolItemManager.ReportBoundAttackToolFailed(binding.Value);
            if (__instance.CanThrowTool(false) && Cannon.Inputs.Attack.IsPressed)
                EmptyHold.Draw(Session.Tools);
            return false;
        }
        // Штатный граф сам выбирает RC Charge Air или RC Charge Ground.
        if (!__instance.CanThrowTool(false)) return false;

        var previous = ___willThrowTool;
        try
        {
            firing = true;
            ___willThrowTool = gun;
            Throw.Invoke(__instance, new object[] { false });
        }
        finally
        {
            ___willThrowTool = previous;
            firing = false;
        }
        return false;
    }

    [HarmonyPatch(typeof(HeroController), nameof(HeroController.GetWillThrowTool)), HarmonyPrefix]
    private static bool IgnoreSlot(HeroController __instance, ref ToolItem ___willThrowTool, ref bool __result)
    {
        var gun = Cannon.Active(__instance);
        if (!gun) return true;
        var input = Cannon.Inputs;
        var binding = input.Up.IsPressed ? AttackToolBinding.Up :
            input.Down.IsPressed ? AttackToolBinding.Down : AttackToolBinding.Neutral;
        if (ToolItemManager.GetBoundAttackTool(binding, ToolEquippedReadSource.Active, out _) != gun) return true;
        ___willThrowTool = null;
        __result = false;
        return false;
    }

    [HarmonyPatch(typeof(HeroController), "ThrowTool"), HarmonyPrefix]
    private static bool OnlyFromAttack(HeroController __instance, ToolItem ___willThrowTool) =>
        firing || !Cannon.Is(___willThrowTool) || !Cannon.Active(__instance);

    [HarmonyPatch(typeof(HeroController), "CanNailCharge"), HarmonyPostfix]
    private static void NoCharge(HeroController __instance, ref bool __result)
    {
        if (__result && Cannon.Active(__instance)) __result = false;
    }

    [HarmonyPatch(typeof(HeroController), nameof(HeroController.CanNailArt)), HarmonyPostfix]
    private static void NoArt(HeroController __instance, ref bool __result) => NoCharge(__instance, ref __result);

    // У пушки источником очереди остаётся кнопка атаки. Состояние соседнего слота не сбрасываем.
    [HarmonyPatch(typeof(HeroController), "ThrowTool"), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> PreserveSlot(IEnumerable<CodeInstruction> instructions)
    {
        var clear = Hooks.Method(typeof(OneAxisInputControl), nameof(OneAxisInputControl.ClearInputState));
        var wrapper = Hooks.Method(typeof(Firing), nameof(ClearSlot));
        int count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(clear))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = wrapper;
                count++;
            }
            yield return instruction;
        }
        if (count != 1) throw new InvalidOperationException("Unexpected tool input reset.");
    }

    private static void ClearSlot(OneAxisInputControl input)
    {
        if (!firing) input.ClearInputState();
    }

    private static bool IsCannonListener(ListenForToolThrow action) =>
        action.State?.Name is "RC Charge Ground" or "RC Charge Air" or "Shoot Loop" or "Shoot Land" &&
        Session.IsTools(action.Fsm) && Cannon.Active(HeroController.instance);

    [HarmonyPatch(typeof(ListenForToolThrow), "CanDo"), HarmonyPrefix]
    private static bool AllowHeldAttack(ListenForToolThrow __instance, ref bool __result)
    {
        if (!__instance.RequireToolToThrow.Value || !IsCannonListener(__instance)) return true;
        __result = !Cannon.Active(HeroController.instance).IsEmpty;
        return false;
    }

    // Сохраняем проверки паузы и все четыре события штатного действия PlayMaker.
    [HarmonyPatch(typeof(ListenForToolThrow), nameof(ListenForToolThrow.OnUpdate)), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> MapHold(IEnumerable<CodeInstruction> instructions)
    {
        var field = typeof(HeroActions).GetField(nameof(HeroActions.QuickCast));
        var select = Hooks.Method(typeof(Firing), nameof(SelectInput));
        int count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Ldfld && field.Equals(instruction.operand))
            {
                instruction.opcode = OpCodes.Ldarg_0;
                instruction.operand = null;
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Call, select);
                count++;
            }
            else yield return instruction;
        }
        if (count != 4) throw new InvalidOperationException("Unexpected tool listener.");
    }

    private static PlayerAction SelectInput(HeroActions input, ListenForToolThrow action) =>
        IsCannonListener(action) ? input.Attack : input.QuickCast;
}
