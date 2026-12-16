using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace Bazoolka;

[HarmonyPatch]
internal static class CannonAim
{
    // Shoot Effect — дочерний объект точки вылета. Поворачиваем его вместе с ней.
    // Tool Hornet содержит всё тело. Его поворот и физику персонажа не меняем.
    internal static Transform Point { get; private set; }
    private static Transform turnFlash;
    private static Vector3 restPosition, restTurnPosition;
    private static Quaternion restRotation, restTurnRotation;
    private static Fsm owner;
    internal static bool InUse => owner != null;

    internal static void ResetPose()
    {
        AimInput.EndBurst();
        if (Point) Point.SetLocalPositionAndRotation(restPosition, restRotation);
        if (turnFlash) turnFlash.SetLocalPositionAndRotation(restTurnPosition, restTurnRotation);
        Point = turnFlash = null;
        owner = null;
    }

    private static Transform Locate(Fsm fsm, HeroController hero, string name)
    {
        var obj = fsm.Variables.FindFsmGameObject(name)?.Value;
        var target = obj ? obj.transform : hero.transform.Find("Tool Effects/" + name);
        return target && target != hero.transform && target.IsChildOf(hero.transform) ? target : null;
    }

    private static void Capture(Fsm fsm, HeroController hero)
    {
        if (owner != fsm)
        {
            ResetPose();
            owner = fsm;
        }
        else if (Point) return;
        Point = Locate(fsm, hero, "Rosary Cannon Point");
        if (!Point) return;
        restPosition = Point.localPosition;
        restRotation = Point.localRotation;
        turnFlash = Locate(fsm, hero, "RosaryCannon TurnShootEffect");
        if (turnFlash)
        {
            restTurnPosition = turnFlash.localPosition;
            restTurnRotation = turnFlash.localRotation;
        }
    }

    internal static bool TryGet(Fsm fsm, out Vector2 direction)
    {
        direction = default;
        var hero = HeroController.instance;
        if (!Cannon.Active(hero)) return false;
        Capture(fsm, hero);
        var pivot = new Vector3(0, restPosition.y, restPosition.z);
        var origin = Point ? Point.parent.TransformPoint(pivot) : hero.transform.position;
        direction = AimInput.Direction(hero, origin);
        if (!Point) return true;

        // В локальных координатах исходный выстрел смотрит влево. У героя,
        // смотрящего вправо, зеркальный масштаб. InverseTransformVector учитывает оба случая.
        var local = (Vector2)Point.parent.InverseTransformVector(direction);
        var rotation = Quaternion.AngleAxis(Rules.LocalRotation(local.x, local.y), Vector3.forward);
        Point.SetLocalPositionAndRotation(pivot + rotation * (restPosition - pivot), rotation * restRotation);
        if (turnFlash && turnFlash.parent == Point.parent)
            turnFlash.SetLocalPositionAndRotation(pivot + rotation * (restTurnPosition - pivot),
                rotation * restTurnRotation);
        return true;
    }

    // Переставляем точку до того, как действие прочитает TransformPoint для нового снаряда.
    [HarmonyPatch(typeof(SpawnProjectileV2), nameof(SpawnProjectileV2.OnEnter)), HarmonyPrefix]
    private static void BeforeShot(SpawnProjectileV2 __instance)
    {
        if (__instance.State?.Name == "Shoot" && Session.IsTools(__instance.Fsm))
            TryGet(__instance.Fsm, out _);
    }

    // Внутри очереди игра слушает только клавиши влево и вправо. Подставляем
    // сторону прицела в её же проверку TURN, оставляя анимацию и расход штатными.
    [HarmonyPatch(typeof(ListenForLeft), nameof(ListenForLeft.CheckForInput)), HarmonyPostfix]
    private static void Left(ListenForLeft __instance) =>
        AimTurn(__instance, __instance.isPressedBool, false);

    [HarmonyPatch(typeof(ListenForRight), nameof(ListenForRight.CheckForInput)), HarmonyPostfix]
    private static void Right(ListenForRight __instance) =>
        AimTurn(__instance, __instance.isPressedBool, true);

    private static void AimTurn(FsmStateAction action, FsmBool button, bool right)
    {
        if (action.State?.Name != "Shoot Loop" || button == null || button.IsNone ||
            !Session.IsTools(action.Fsm) || !TryGet(action.Fsm, out var direction) ||
            !AimInput.ControlsFacing) return;
        button.Value = right ? direction.x > 0 : direction.x < 0;
    }

    internal static void OnState(FsmState state)
    {
        bool starting = state.Name is "RC Charge Ground" or "RC Charge Air" or
            "Shoot Start Ground" or "Shoot Start Air" or "Big Shoot";
        if (starting || state.Name is "RC Charge" or "Shoot Start" or "Shoot" or "Shoot Loop" or
            "Shoot Turn Angles" or "Shoot Turn" or "Shoot Turn End" or "Shoot Fall" or "Shoot Land")
        {
            if (TryGet(state.Fsm, out var direction) && AimInput.ControlsFacing && starting)
            {
                var hero = HeroController.instance;
                if (direction.x > 0 && !hero.cState.facingRight) hero.FaceRight();
                else if (direction.x < 0 && hero.cState.facingRight) hero.FaceLeft();
                else return;
                TryGet(state.Fsm, out _);
            }
        }
        else if (owner == state.Fsm) ResetPose();
    }

    internal static void Refresh()
    {
        if (owner == null) return;
        if (owner.ActiveState == null || !Cannon.Active(HeroController.instance))
        {
            ResetPose();
            return;
        }
        OnState(owner.ActiveState);
    }
}
