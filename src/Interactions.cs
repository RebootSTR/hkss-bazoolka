using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Bazoolka;

[HarmonyPatch]
internal static class Interactions
{
    // Оба варианта рычага отбрасывают попадания без флага иглы.
    // Меняем только проверку допуска. Ограничения зоны, блокировки и отдача остаются в игре.
    [HarmonyPatch(typeof(Lever), nameof(Lever.Hit)), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> LeverHit(IEnumerable<CodeInstruction> instructions) =>
        AcceptAtLever(instructions);

    [HarmonyPatch(typeof(Lever_tk2d), nameof(Lever_tk2d.Hit)), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> AnimatedLeverHit(IEnumerable<CodeInstruction> instructions) =>
        AcceptAtLever(instructions);

    private static IEnumerable<CodeInstruction> AcceptAtLever(IEnumerable<CodeInstruction> instructions)
    {
        var test = typeof(HitInstance).GetProperty(nameof(HitInstance.IsNailDamage)).GetMethod;
        var wrapper = Hooks.Method(typeof(Interactions), nameof(Accept));
        bool found = false;
        foreach (var instruction in instructions)
        {
            if (!found && instruction.Calls(test))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = wrapper;
                found = true;
            }
            yield return instruction;
        }
        if (!found) throw new InvalidOperationException("Missing lever condition.");
    }

    private static bool Accept(ref HitInstance hit) =>
        hit.IsNailDamage || (Cannon.Is(hit.RepresentingTool) && Cannon.Active(HeroController.instance));

    // Старый рычаг моста сравнивает тег коллайдера. Не меняем сам тег даже на один кадр.
    [HarmonyPatch(typeof(BridgeLever), "OnTriggerEnter2D"), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Bridge(IEnumerable<CodeInstruction> instructions)
    {
        var tag = typeof(Component).GetProperty(nameof(Component.tag)).GetMethod;
        var wrapper = Hooks.Method(typeof(Interactions), nameof(BridgeTag));
        int matches = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(tag))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = wrapper;
                matches++;
            }
            yield return instruction;
        }
        if (matches != 1) throw new InvalidOperationException("Unexpected bridge lever condition.");
    }

    private static string BridgeTag(Component collider) =>
        collider.TryGetComponent<DamageEnemies>(out var source) && Cannon.Is(source.RepresentingTool) &&
        Cannon.Active(HeroController.instance) ? "Nail Attack" : collider.tag;
}
