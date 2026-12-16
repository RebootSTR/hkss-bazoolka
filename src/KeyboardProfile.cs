using System;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using InControl;
using Newtonsoft.Json.Linq;

namespace Bazoolka;

[HarmonyPatch]
internal static class KeyboardProfile
{
    private static string FilePath => Path.Combine(Paths.ConfigPath, Plugin.Id + ".keyboard.json");

    // Только поля из SaveKeyboardSettings. Кнопки мыши входят в ту же раскладку.
    private static readonly FieldInfo[] Bindings = new[]
    {
        nameof(GameSettings.jumpKey), nameof(GameSettings.attackKey), nameof(GameSettings.dashKey),
        nameof(GameSettings.castKey), nameof(GameSettings.superDashKey), nameof(GameSettings.dreamNailKey),
        nameof(GameSettings.quickMapKey), nameof(GameSettings.quickCastKey), nameof(GameSettings.tauntKey),
        nameof(GameSettings.inventoryKey), nameof(GameSettings.inventoryMapKey),
        nameof(GameSettings.inventoryJournalKey), nameof(GameSettings.inventoryToolsKey),
        nameof(GameSettings.inventoryQuestsKey), nameof(GameSettings.upKey), nameof(GameSettings.downKey),
        nameof(GameSettings.leftKey), nameof(GameSettings.rightKey)
    }.Select(name => typeof(GameSettings).GetField(name)).ToArray();

    [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.LoadKeyboardSettings)), HarmonyPrefix]
    private static bool Load(GameSettings __instance)
    {
        try
        {
            // До первого сохранения в меню берём текущие назначения игрока.
            if (!File.Exists(FilePath)) return true;
            var layout = JObject.Parse(File.ReadAllText(FilePath));
            Validate(layout);
            foreach (var field in Bindings)
                field.SetValue(__instance, (string)layout[field.Name]);
            Plugin.Trace("Keyboard / loaded");
            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning("Не удалось прочитать раскладку Bazoolka. Загружаем настройки игры. " + ex.Message);
            return true;
        }
    }

    [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.SaveKeyboardSettings)), HarmonyPrefix]
    private static bool Save(GameSettings __instance)
    {
        try
        {
            var layout = new JObject();
            foreach (var field in Bindings)
                layout[field.Name] = (string)field.GetValue(__instance);
            Validate(layout);
            WriteLayout(FilePath, layout.ToString());
            Plugin.Trace("Keyboard / saved");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogError("Не удалось сохранить раскладку Bazoolka. " + ex.Message);
        }
        // Даже при ошибке записи нельзя отправлять раскладку мода в LocalSharedData.
        return false;
    }

    private static void Validate(JObject layout)
    {
        // Проверяем весь набор до первого присваивания. None означает свободное действие.
        foreach (var field in Bindings)
        {
            var value = layout[field.Name];
            if (value?.Type != JTokenType.String ||
                (!Enum.IsDefined(typeof(Key), (string)value) && !Enum.IsDefined(typeof(Mouse), (string)value)))
                throw new InvalidDataException("Недопустимое назначение " + field.Name);
        }
    }

    private static void WriteLayout(string path, string contents)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, contents);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
