using System;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace Bazoolka;

internal static class MagazineSettings
{
    internal const int MaxUpgrades = 4;
    private const string Section = "Magazine";
    private static readonly int[] Defaults = new int[MaxUpgrades + 1] { 20, 35, 50, 65, 80 };
    private static int[] capacities = Defaults;

    internal static bool RefillOnUpgrade { get; private set; } = true;

    internal static int Capacity(int pouchUpgrades) =>
        capacities[Math.Min(MaxUpgrades, Math.Max(0, pouchUpgrades))];

    // Читаем все уровни до установки перехватов. Один набор значений действует до перезапуска.
    internal static void Bind(ConfigFile config, ManualLogSource log)
    {
        var values = new int[Defaults.Length];
        for (int level = 0; level < values.Length; level++)
        {
            string key = "Capacity" + level;
            string description = level == 0
                ? "Вместимость магазина без улучшений сумки. Минимум 1 бусина."
                : $"Вместимость после улучшения сумки №{level}. Итоговое число бусин не меньше Capacity{level - 1}.";
            int configured = config.Bind(Section, key, Defaults[level], description).Value;
            int minimum = level == 0 ? 1 : values[level - 1];
            values[level] = Math.Max(minimum, configured > 0 ? configured : Defaults[level]);
            if (values[level] != configured)
                log.LogWarning($"[Magazine] {key} = {configured}. Используется {values[level]}.");
        }

        capacities = values;
        RefillOnUpgrade = config.Bind(Section, "RefillOnUpgrade", true,
            "Полностью заряжать полученную пушку при каждом улучшении сумки. При false сохраняется текущий запас.").Value;
        log.LogInfo($"[Magazine] {string.Join(" / ", capacities)}, RefillOnUpgrade = {RefillOnUpgrade}");
    }
}
