using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using HutongGames.PlayMaker;
using System;
using System.Reflection;
using UnityEngine;

[assembly: AssemblyVersion(Bazoolka.Plugin.PluginVersion + ".0")]

namespace Bazoolka;

[BepInPlugin(Id, "Bazoolka", PluginVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    internal const string Id = "hkss.bazoolka";
#if THUNDERSTORE_RELEASE
    internal const string PluginVersion = ReleaseInfo.Version;
#else
    internal const string PluginVersion = "0.9.0";
#endif
    internal static ManualLogSource Log;
    internal static bool MouseAim { get; private set; }
    private Harmony patches;
    private static bool trace;

    private static void BindSettings(ConfigFile config, ManualLogSource log)
    {
        trace = config.Bind("Debug", "Trace", false, "Писать в журнал изменения состояний пушки, перезарядки и работу с раскладкой.").Value;
        MouseAim = config.Bind("Controls", "MouseAim", true,
            "Прицеливание мышью. Отключите для управления только клавиатурой и геймпадом.").Value;
        MagazineSettings.Bind(config, log);
    }

    private void Awake()
    {
        Log = Logger;
        Logger.LogInfo("Bazoolka " + Info.Metadata.Version + " / Silksong " + Application.version);
        try
        {
            BindSettings(Config, Logger);
            patches = new Harmony(Id);
            patches.PatchAll(typeof(Plugin).Assembly);
            Logger.LogInfo("Bazoolka ready");
        }
        catch (Exception ex)
        {
            Logger.LogError(ex);
            StopPlugin();
        }
    }

    private void OnDestroy() => StopPlugin();

    private void StopPlugin()
    {
        if (patches == null) return;
        patches.UnpatchSelf();
        patches = null;
        Session.Reset();
    }

    internal static void Trace(string message)
    {
        if (trace) Log.LogInfo(message);
    }

    private void Update()
    {
        if (patches == null) return;
        Session.Tick();
        AimInput.Tick();
    }

    private void LateUpdate()
    {
        if (patches != null) CannonAim.Refresh();
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) ResetDisplay();
    }

    private void OnDisable() => ResetDisplay();

    private static void ResetDisplay()
    {
        AimGuide.Hide();
        AimInput.Reset();
    }
}

internal static class Cannon
{
    internal const string Name = "Rosary Cannon";

    internal static bool Is(ToolItem item) => item && item.name == Name;

    internal static ToolItem Active(HeroController hero)
    {
        if (!hero || hero != HeroController.instance || hero.playerData == null ||
            hero.playerData != PlayerData.instance || hero.cState == null ||
            hero.cState.dead || hero.cState.isInCutsceneMovement ||
            ToolItemManager.ActiveState != ToolsActiveStates.Active ||
            ToolItemManager.IsInCutscene || ToolItemManager.IsCustomToolOverride || ToolItemManager.IsCursed)
            return null;

        var tool = ToolItemManager.GetToolByName(Name);
        // IsEquipped учитывает и ExtraToolEquips. Нужна настоящая привязка текущего знака.
        return tool && tool.IsUnlockedNotHidden && tool.IsEquipped &&
            ToolItemManager.GetAttackToolBinding(tool).HasValue ? tool : null;
    }

    internal static HeroActions Inputs => GameManager.instance.inputHandler.inputActions;
}

internal static class Hooks
{
    // Проверяем сигнатуры в конкретном типе без поиска по базовым классам.
    private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    internal static MethodInfo Method(Type owner, string name) =>
        owner.GetMethod(name, Methods) ?? throw new MissingMethodException(owner.FullName, name);
}
