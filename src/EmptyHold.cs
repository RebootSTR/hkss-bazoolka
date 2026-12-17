using System.Linq;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace Bazoolka;

// Пока атака удерживается, граф сохраняет контроль над героем и спрайт пушки.
// Временное состояние не меняет ни шаблон, ни действия штатного Shoot Loop.
internal sealed class EmptyHold : FsmStateAction
{
    internal const string StateName = "Bazoolka Empty Hold";
    private static FsmState pendingHold;
    private bool? groundedPose;
    private tk2dSpriteAnimator animator;
    private tk2dSpriteAnimationClip turn;
    private bool turnRight;

    internal static bool IsDrawing(Fsm fsm) => pendingHold != null && pendingHold.Fsm == fsm;

    internal static void ResetDraw()
    {
        if (pendingHold == null) return;
        pendingHold = null;
        // При обычном выстреле вибрацию выключает Shoot Start. При пустом
        // магазине до него не доходим, в том числе при прерывании анимации.
        var hero = HeroController.UnsafeInstance;
        var vibration = hero ? hero.GetVibrationCtrl() : null;
        if (vibration) vibration.StopRosaryCannonCharge();
    }

    internal static void Draw(Fsm fsm)
    {
        if (fsm?.ActiveState?.Name is not ("Idle" or "Cooldown")) return;
        var choice = fsm.GetState("Tool Choice");
        var charge = fsm.GetState("RC Charge");
        var actions = charge?.Actions;
        var sprite = fsm.Variables.FindFsmGameObject("Tool Hornet")?.Value;
        if (choice == null || actions == null || !actions.Any(a => a is SetMeshRenderer) ||
            !actions.Any(a => a is ActivateGameObject) || fsm.GetState("Stop Rosary Cannon Charge") == null ||
            fsm.GetState("RC Charge Ground") == null || fsm.GetState("RC Charge Air") == null ||
            !sprite || !sprite.TryGetComponent<tk2dSpriteAnimator>(out _))
            return;

        // Штатный RC Charge сам воспроизводит звук доставания, выбирает наземную
        // или воздушную анимацию и учитывает Quick Sling.
        var hold = Create(fsm);
        if (hold == null) return;

        fsm.Event("TAKE CONTROL");
        if (fsm.ActiveState != choice) return;
        pendingHold = hold;
        fsm.SwitchState(charge);
    }

    internal static FsmState RouteDraw(Fsm fsm, FsmState next)
    {
        // При приземлении во время доставания сначала доигрывается Shoot Land.
        if (next.Name is "RC Charge" or "RC Charge Ground" or "RC Charge Air" or "Shoot Land") return next;

        if (next.Name is "Shoot Start Ground" or "Shoot Start Air")
            next = Cannon.Active(HeroController.UnsafeInstance) && Cannon.Inputs.Attack.IsPressed
                ? pendingHold : fsm.GetState("Stop Rosary Cannon Charge");

        if (next.Name == "Stop Rosary Cannon Charge") pendingHold = null;
        else ResetDraw();
        return next;
    }

    internal static bool IsShotExit(string from, string to) => to switch
    {
        "Shoot Loop" => from is "Shoot" or "Shoot Turn End" or "Shoot Fall",
        // При приземлении в развороте Shoot Land может сразу запустить ещё один выстрел.
        "Shoot Land" or "Stop Rosary Cannon Charge" => from == "Shoot Turn",
        _ => false
    };

    internal static FsmState AfterShot(Fsm fsm, FsmState next)
    {
        var gun = Cannon.Active(HeroController.UnsafeInstance);
        if (!gun || !gun.IsEmpty || !Cannon.Inputs.Attack.IsPressed) return next;
        return Create(fsm) ?? next;
    }

    private static FsmState Create(Fsm fsm)
    {
        var exit = fsm.GetState("Return Control");
        if (exit == null) return null;
        return new FsmState(fsm)
        {
            Name = StateName,
            Actions = new FsmStateAction[] { new EmptyHold() },
            Transitions = new[]
            {
                new FsmTransition { FsmEvent = FsmEvent.Finished, ToState = exit.Name, ToFsmState = exit }
            }
        };
    }

    public override void OnEnter()
    {
        var hero = HeroController.UnsafeInstance;
        if (!hero) { Finish(); return; }
        // Снимаем остаток боковой отдачи один раз. Падение и последующие толчки не блокируем.
        if (hero.Body) hero.Body.linearVelocityX = 0f;
        var audio = Fsm.Variables.FindFsmGameObject("Audio Loop Rosary Cannon")?.Value;
        if (audio && audio.TryGetComponent<AudioSource>(out var source) && source.loop) source.Stop();
        HoldPose(hero);
    }

    // При коротком нажатии клавиши нить остаётся с новой стороны до конца
    // разворота, хотя сам персонаж ещё смотрит в прежнюю сторону.
    internal float HorizontalAim(HeroActions input, float facingX)
    {
        float x = AimInput.EmptyFacingX(input, facingX);
        if (x != 0f) return x;
        return turn == null ? facingX : turnRight ? 1f : -1f;
    }

    // У штатного Shoot Turn есть расход и выстрелы. В пустой стойке берём
    // только его клип и меняем сторону на выходе, как CallMethodOnExit.
    internal bool TryTurn(bool right)
    {
        // StateChanged приходит перед OnEnter. Дождёмся определения опоры.
        if (!groundedPose.HasValue || turn != null) return true;
        if (!animator) return false;
        var clip = animator.GetClipByName(groundedPose.Value ? "Rosary Cannon Turn" : "Rosary Cannon Turn Air");
        if (clip?.frames == null || clip.frames.Length == 0) return false;
        turnRight = right;
        turn = clip;
        animator.Play(clip);
        return true;
    }

    private void HoldPose(HeroController hero)
    {
        // Пока инструмент управляет героем, cState.onGround может остаться прежним.
        // Повторяем проверку CheckIsCharacterGrounded из штатного Shoot Loop.
        var body = hero.Body;
        bool onGround = (!body || body.linearVelocityY <= 0.01f) && hero.CheckTouchingGround(forced: true);
        if (turn != null)
        {
            // LAND и AIR тоже завершают штатный разворот. Сразу возвращаем
            // подходящую стойку, даже если опора сменилась посреди клипа.
            if (groundedPose == onGround && animator && animator.IsPlaying(turn)) return;
            turn = null;
            if (turnRight) hero.FaceRight();
            else hero.FaceLeft();
            groundedPose = null;
        }
        if (groundedPose == onGround) return;

        if (!animator)
        {
            var sprite = Fsm.Variables.FindFsmGameObject("Tool Hornet")?.Value;
            if (!sprite || !sprite.TryGetComponent(out animator)) return;
        }

        // После доставания или последней бусины удерживаем позу перед выстрелом.
        string pose = onGround ? "Rosary Cannon Charge" : "Rosary Cannon Air Charge";
        var frame = ReadyFrame(animator.GetClipByName(pose));
        if (frame == null || !frame.spriteCollection || frame.spriteId < 0) return;
        animator.Stop();
        animator.SetSprite(frame.spriteCollection, frame.spriteId);
        groundedPose = onGround;
    }

    private static tk2dSpriteAnimationFrame ReadyFrame(tk2dSpriteAnimationClip charge) =>
        charge?.frames is { Length: > 0 } frames ? frames[frames.Length - 1] : null;

    public override void OnExit()
    {
        if (turn != null && animator && animator.IsPlaying(turn)) animator.Stop();
        turn = null;
    }

    public override void OnUpdate()
    {
        var hero = HeroController.UnsafeInstance;
        if (hero && hero.IsPaused()) return;
        if (!Cannon.Active(hero) || !Cannon.Inputs.Attack.IsPressed)
        {
            Finish();
            return;
        }
        HoldPose(hero);
    }
}
