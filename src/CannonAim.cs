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
    private static Vector2 aimDirection;
    private static bool hasFired;
    internal static bool InUse => owner != null;

    internal static void ResetPose()
    {
        AimGuide.Hide();
        hasFired = false;
        AimInput.EndBurst();
        if (Point) Point.SetLocalPositionAndRotation(restPosition, restRotation);
        if (turnFlash) turnFlash.SetLocalPositionAndRotation(restTurnPosition, restTurnRotation);
        Point = turnFlash = null;
        owner = null;
    }

    // В GameLibs у HeroController есть открытое поле transform, которое в
    // самой игре закрыто. Обращаемся к публичному свойству Unity Component.
    private static Transform Locate(Fsm fsm, Transform root, string name)
    {
        var obj = fsm.Variables.FindFsmGameObject(name)?.Value;
        var target = obj ? obj.transform : root.Find("Tool Effects/" + name);
        return target && target != root && target.IsChildOf(root) ? target : null;
    }

    private static void Capture(Fsm fsm, Component hero)
    {
        if (owner != fsm)
        {
            ResetPose();
            owner = fsm;
        }
        else if (Point) return;
        var root = hero.transform;
        Point = Locate(fsm, root, "Rosary Cannon Point");
        if (!Point) return;
        restPosition = Point.localPosition;
        restRotation = Point.localRotation;
        turnFlash = Locate(fsm, root, "RosaryCannon TurnShootEffect");
        if (turnFlash)
        {
            restTurnPosition = turnFlash.localPosition;
            restTurnRotation = turnFlash.localRotation;
        }
    }

    internal static bool TryGet(Fsm fsm, out Vector2 direction, EmptyHold hold = null)
    {
        direction = default;
        var hero = HeroController.instance;
        if (!Cannon.Active(hero)) return false;
        Capture(fsm, hero);
        var pivot = new Vector3(0, restPosition.y, restPosition.z);
        var origin = Point ? Point.parent.TransformPoint(pivot) : ((Component)hero).transform.position;
        direction = AimInput.Direction(hero, origin);
        if (hold != null && !AimInput.ControlsFacing && direction.y == 0f)
            direction.x = hold.HorizontalAim(Cannon.Inputs, direction.x);
        aimDirection = direction;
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
        var hold = state.Name == EmptyHold.StateName && state.Actions is [EmptyHold action] ? action : null;
        bool holding = hold != null || EmptyHold.IsDrawing(state.Fsm);
        if (starting || holding || state.Name is "RC Charge" or "Shoot Start" or "Shoot" or "Shoot Loop" or
            "Shoot Turn Angles" or "Shoot Turn" or "Shoot Turn End" or "Shoot Fall" or "Shoot Land")
        {
            if (!TryGet(state.Fsm, out var direction, hold)) return;
            // Приземление посреди очереди снова ведёт через Shoot Start.
            // Оставляем штрих бледным до конца стрельбы, без повторной вспышки.
            if (state.Name is "Shoot" or "Shoot Turn") hasFired = true;
            if (holding) hasFired = false;
            var hero = HeroController.instance;
            if (holding)
            {
                if (hero.IsPaused()) return;
                // Во время доставания сохраняем штатную анимацию до конца.
                if (hold == null) direction.x = AimInput.EmptyFacingX(Cannon.Inputs, direction.x);
            }
            else if (!starting || !AimInput.ControlsFacing) return;

            bool right = direction.x > 0f;
            if (direction.x == 0f || hero.cState.facingRight == right) return;
            if (hold != null && hold.TryTurn(right)) return;
            if (right) hero.FaceRight();
            else hero.FaceLeft();
            TryGet(state.Fsm, out _);
        }
        else if (owner == state.Fsm) ResetPose();
    }

    internal static void Refresh()
    {
        if (owner == null) return;
        var hero = HeroController.instance;
        if (owner.ActiveState == null || !Cannon.Active(hero))
        {
            ResetPose();
            return;
        }
        OnState(owner.ActiveState);
        if (owner != null) AimGuide.Refresh(hero, Point, aimDirection, hasFired);
    }
}
