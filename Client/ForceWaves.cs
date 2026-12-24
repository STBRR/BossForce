using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;

namespace BossForce.Client;

/// <summary>
/// Forces the bosses where the game rolls their spawn chance. The game takes its boss waves from the map list it
/// loaded at login, so what the server sends at raid start does not change them.
/// </summary>
internal class ForceWavesPatch : ModulePatch
{
    /// <summary>The raid's map while bosses or cultists are forced on it, otherwise null.</summary>
    internal static string Map;
    internal static bool Bosses;
    internal static bool Cultists;

    // The waves belong to the map list, which is reused for every raid until the game restarts.
    private static readonly List<(BossLocationSpawn Wave, float Chance, bool Force, bool Karma)> Originals = new();

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BossSpawnScenario), nameof(BossSpawnScenario.Init));

    [PatchPrefix]
    private static void Prefix(Il2CppReferenceArray<BossLocationSpawn> __0)
    {
        try
        {
            Restore();
            if (Map != null && __0 != null)
            {
                Force(__0);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("Forcing bosses failed, raid continues as normal: " + ex);
        }
    }

    internal static void Restore()
    {
        foreach (var (wave, chance, force, karma) in Originals)
        {
            wave.BossChance = chance;
            wave.ForceSpawn = force;
            wave.DependKarma = karma;
        }

        Originals.Clear();
    }

    private static void Force(Il2CppReferenceArray<BossLocationSpawn> waves)
    {
        var goons = Plugin.IsTicked(Plugin.GoonMaps, Map);
        var names = new List<string>();
        foreach (var group in waves.Where(wave => wave != null && ShouldForce(wave, goons)).GroupBy(wave => wave.BossName))
        {
            // Several waves for one boss are alternatives; forcing them all would spawn duplicates.
            var wave = group.OrderByDescending(w => w.BossChance).First();
            Originals.Add((wave, wave.BossChance, wave.ForceSpawn, wave.DependKarma));
            wave.BossChance = 100f;
            if (wave.BossName == "bossPartisan")
            {
                wave.DependKarma = false;
            }
            else if (wave.BossName == "sectantPriest")
            {
                // The game refuses cultists in a zone that already has another boss.
                wave.ForceSpawn = true;
            }

            names.Add(group.Key);
        }

        Plugin.Log.LogInfo($"{Map}: forced {(names.Count > 0 ? string.Join(", ", names) : "nothing, this map has no bosses to force")}");
    }

    private static bool ShouldForce(BossLocationSpawn wave, bool goons)
    {
        switch (wave.BossName)
        {
            case null:
                return false;
            case "sectantPriest":
                return Cultists && string.IsNullOrEmpty(wave.TriggerId);
            case "bossPartisan": // always trigger based
                return Bosses && Plugin.PartisanForced;
            case "bossKnight" when !goons: // keeps its normal chance
                return false;
        }

        // Other triggered waves are scripted events (e.g. Kaban's snipers) and must keep their own rules.
        return Bosses && string.IsNullOrEmpty(wave.TriggerId) && wave.BossName.StartsWith("boss", StringComparison.Ordinal);
    }
}
