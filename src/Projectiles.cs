using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace Bazoolka;

[HarmonyPatch]
internal static class Projectiles
{
    private static readonly HashSet<DamageEnemies> Observed = new();
    private static HeroController lastHero;
    private static double nextSilk;

    // BreakSpawn относится к самому снаряду. Добыча убитого врага создаётся отдельно.
    [HarmonyPatch(typeof(SimpleProjectile), "BreakSpawn"), HarmonyPrefix]
    private static bool PreventRefund(DamageEnemies ___damager, GameObject ___spawnFlingOnBreak) =>
        !___damager || !Cannon.Is(___damager.RepresentingTool) ||
        !___spawnFlingOnBreak || ___spawnFlingOnBreak.name != "Geo Small";

    [HarmonyPatch(typeof(SimpleProjectile), "OnEnable"), HarmonyPostfix]
    private static void Track(DamageEnemies ___damager)
    {
        if (!___damager || !Cannon.Is(___damager.RepresentingTool)) return;
        // При повторном извлечении из пула подписка остаётся единственной.
        if (Observed.Add(___damager)) ___damager.DamagedEnemyHealthManager += OnDamage;
    }

    internal static void Reset()
    {
        foreach (var source in Observed)
            if (source) source.DamagedEnemyHealthManager -= OnDamage;
        Observed.Clear();
        lastHero = null;
        nextSilk = 0;
    }

    private static void OnDamage(HealthManager enemy)
    {
        var hero = HeroController.instance;
        if (!enemy || enemy.EnemyType != HealthManager.EnemyTypes.Regular ||
            enemy.DoNotGiveSilk || !Cannon.Active(hero)) return;
        double now = Time.timeAsDouble;
        if (hero == lastHero && now < nextSilk) return;
        var config = hero.Config;
        lastHero = hero;
        nextSilk = now + Rules.SilkInterval(config.AttackDuration, config.AttackCooldownTime,
            config.QuickAttackCooldownTime, hero.IsUsingQuickening);
        hero.SilkGain();
    }

    [HarmonyPatch(typeof(SpawnProjectileV2), nameof(SpawnProjectileV2.OnEnter)), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Shoot(IEnumerable<CodeInstruction> instructions) =>
        Redirect(instructions, VelocitySetter, nameof(SetVelocity));

    [HarmonyPatch(typeof(FlingObjectsFromGlobalPoolTime), nameof(FlingObjectsFromGlobalPoolTime.OnUpdate)), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Turn(IEnumerable<CodeInstruction> instructions) =>
        Redirect(instructions, VelocitySetter, nameof(SetVelocity));

    [HarmonyPatch(typeof(Rigidbody2DMoveBy), nameof(Rigidbody2DMoveBy.OnEnter)), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> FirstKick(IEnumerable<CodeInstruction> instructions) =>
        Redirect(instructions, typeof(Rigidbody2D).GetMethod(nameof(Rigidbody2D.MovePosition),
            new[] { typeof(Vector2) }), nameof(MoveHero));

    [HarmonyPatch(typeof(SetVelocityByScale), "DoSetVelocity"), HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Recoil(IEnumerable<CodeInstruction> instructions) =>
        Redirect(instructions, VelocitySetter, nameof(SetHeroVelocity));

    private static MethodInfo VelocitySetter =>
        typeof(Rigidbody2D).GetProperty(nameof(Rigidbody2D.linearVelocity)).SetMethod;

    // У всех четырёх действий на стеке остаётся пара Rigidbody2D и Vector2.
    // Передаём само действие, чтобы ограничить изменение графом и состоянием пушки.
    private static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> instructions,
        MethodInfo setter, string handler)
    {
        var wrapper = Hooks.Method(typeof(Projectiles), handler);
        int count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(setter))
            {
                instruction.opcode = OpCodes.Ldarg_0;
                instruction.operand = null;
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Call, wrapper);
                count++;
            }
            else yield return instruction;
        }
        if (count != 1) throw new InvalidOperationException("Unexpected physics call for " + handler);
    }

    private static void MoveHero(Rigidbody2D body, Vector2 target, FsmStateAction action)
    {
        if (action.State?.Name == "Big Shoot" && Session.IsTools(action.Fsm) &&
            body == HeroController.instance?.Body && CannonAim.TryGet(action.Fsm, out var direction))
        {
            var origin = body.position;
            target.x = origin.x + Rules.RecoilX(target.x - origin.x, direction.x);
        }
        body.MovePosition(target);
    }

    private static void SetHeroVelocity(Rigidbody2D body, Vector2 velocity, FsmStateAction action)
    {
        if (action.State?.Name == "Shoot Loop" && Session.IsTools(action.Fsm) &&
            body == HeroController.instance?.Body && CannonAim.TryGet(action.Fsm, out var direction))
        {
            float speed = Math.Abs(velocity.x);
            velocity.x = Rules.RecoilX(speed, direction.x);
            // На опоре вертикальную составляющую гасит пол. Не сдвигаем коллайдер сквозь него.
            if (!HeroController.instance.cState.onGround)
                velocity.y = Math.Min(velocity.y, -speed * direction.y);
        }
        body.linearVelocity = velocity;
    }

    private static void SetVelocity(Rigidbody2D body, Vector2 velocity, FsmStateAction action)
    {
        if (action.State?.Name is "Shoot" or "Shoot Turn" && Session.IsTools(action.Fsm) &&
            CannonAim.TryGet(action.Fsm, out var direction))
        {
            var source = body.GetComponentInChildren<DamageEnemies>();
            if (source && Cannon.Is(source.RepresentingTool))
            {
                velocity = direction * velocity.magnitude;
                // У Geo Small Projectile исходный масштаб X положительный. SpawnProjectileV2
                // может зеркалить его до установки скорости. Поворот уже учитывает левую сторону.
                var scale = body.transform.localScale;
                if (scale.x < 0)
                {
                    scale.x = -scale.x;
                    body.transform.localScale = scale;
                }
                body.rotation = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
                source.direction = body.rotation;
                if (action.State.Name == "Shoot Turn" && CannonAim.Point)
                    body.position = CannonAim.Point.position;
            }
        }
        body.linearVelocity = velocity;
    }
}
