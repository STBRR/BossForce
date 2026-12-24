using System;
using System.Reflection;
using EFT.UI.Matchmaker;
using HarmonyLib;
using JsonType;
using SPTushonka.Reflection.Patching;

namespace BossForce.Client;

/// <summary>The raid clock as the map screen shows it, to tell whether the picked time is one cultists can spawn at.</summary>
internal static class MapClock
{
    /// <summary>The game's panel with the two raid times. Kept after the screen closes, its clock keeps running.</summary>
    internal static LocationConditionsPanel Panel;

    internal static bool IsNightHour(int hour) => hour >= 22 || hour < 7;

    internal static bool IsNight(string map, EDateTime picked)
    {
        // Factory's day and night are separate maps with a fixed time.
        switch (map.ToLowerInvariant())
        {
            case "factory4_night":
                return true;
            case "factory4_day":
                return false;
        }

        // The second time on offer is always 12 hours from the first.
        var hour = Panel.GetCurrentLocationTime.Hour + (picked == EDateTime.PAST ? 12 : 0);
        return IsNightHour(hour % 24);
    }
}

/// <summary>Runs every frame while the raid times are on screen.</summary>
internal class MapClockPatch : ModulePatch
{
    private static bool _failed;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocationConditionsPanel), nameof(LocationConditionsPanel.UpdateConditions));

    [PatchPostfix]
    private static void Postfix(LocationConditionsPanel __instance)
    {
        if (_failed)
        {
            return;
        }

        try
        {
            MapClock.Panel = __instance;
            ForceToggle.UpdateCultists();
        }
        catch (Exception ex)
        {
            _failed = true;
            Plugin.Log.LogError("Following the raid time failed: " + ex);
        }
    }
}
