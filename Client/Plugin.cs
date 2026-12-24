using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using SPTushonka.Common.Http;

namespace BossForce.Client;

[BepInPlugin("com.local.bossforce", "Boss Force", "1.3.0")]
[BepInDependency("com.sptushonka.core", BepInDependency.DependencyFlags.HardDependency)]
public class Plugin : BasePlugin
{
    internal static new ManualLogSource Log;
    internal static ConfigEntry<bool> NotifyActive;
    internal static ConfigEntry<bool> NotifyNearby;
    internal static ConfigEntry<bool> ShowDistance;
    internal static ConfigEntry<float> NearbyDistance;
    internal static ConfigEntry<string> ForcedMaps;
    internal static ConfigEntry<string> GoonMaps;
    internal static ConfigEntry<string> CultistMaps;

    // The maps the Goons have a spawn on (SPT's goonSpawnSystem.locationPool).
    private static readonly HashSet<string> GoonLocations = new() { "bigmap", "woods", "shoreline", "lighthouse" };

    // The maps with a cultist spawn. Factory only has it at night, Ground Zero only in the high level version.
    private static readonly HashSet<string> CultistLocations = new() { "bigmap", "woods", "shoreline", "factory4", "sandbox" };

    public override void Load()
    {
        Log = base.Log;
        NotifyActive = Config.Bind("Notifications", "Boss active on map", true, "Notify once when a boss is found alive on the map.");
        NotifyNearby = Config.Bind("Notifications", "Boss nearby", true, "Notify when you come within range of a boss.");
        ShowDistance = Config.Bind("Notifications", "Show distance", true, "Include the distance in the nearby notification.");
        NearbyDistance = Config.Bind("Notifications", "Nearby range (m)", 150f,
            new ConfigDescription("How close a boss must be to count as nearby.", new AcceptableValueRange<float>(25f, 500f)));
        ForcedMaps = Config.Bind("Force Boss Spawn", "Forced maps", "",
            "Comma separated maps with Force Bosses ticked. Set by the tick box on the map screen.");
        GoonMaps = Config.Bind("Force Boss Spawn", "Goon maps", "",
            "Comma separated maps with Goons ticked. Only used while Force Bosses is ticked for that map too.");
        CultistMaps = Config.Bind("Force Boss Spawn", "Cultist maps", "",
            "Comma separated maps with Force Cultists ticked. They only spawn at night (22:00 to 07:00) and on night Factory.");

        new PanelSetPatch().Enable();
        new PanelBlockPatch().Enable();
        new MapClockPatch().Enable();
        new RaidStartPatch().Enable();
        new ForceWavesPatch().Enable();
        new CultistNightPatch().Enable();
        new GameStartedPatch().Enable();
        AddComponent<BossTracker>();
#if DIAG
        Diag.Enable();
#endif
#if SELFTEST
        AddComponent<SelfTest>();
#endif
        Log.LogInfo("Boss Force loaded.");
    }

    private static List<string> Maps(ConfigEntry<string> entry)
    {
        return entry.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    /// <summary>Day/night Factory and low/high level Ground Zero are one entry on the map screen.</summary>
    private static string MapKey(string id)
    {
        id = id.ToLowerInvariant();
        return id switch
        {
            "factory4_day" or "factory4_night" => "factory4",
            "sandbox_high" => "sandbox",
            _ => id,
        };
    }

    internal static bool HasGoons(string locationId)
    {
        return !string.IsNullOrEmpty(locationId) && GoonLocations.Contains(MapKey(locationId));
    }

    internal static bool HasCultists(string locationId)
    {
        return !string.IsNullOrEmpty(locationId) && CultistLocations.Contains(MapKey(locationId));
    }

    internal static bool IsTicked(ConfigEntry<string> entry, string locationId)
    {
        return !string.IsNullOrEmpty(locationId) && Maps(entry).Contains(MapKey(locationId));
    }

    internal static void SetTicked(ConfigEntry<string> entry, string locationId, bool ticked)
    {
        if (string.IsNullOrEmpty(locationId) || IsTicked(entry, locationId) == ticked)
        {
            return;
        }

        var maps = Maps(entry);
        if (ticked)
        {
            maps.Add(MapKey(locationId));
        }
        else
        {
            maps.Remove(MapKey(locationId));
        }

        entry.Value = string.Join(",", maps);
    }

    /// <summary>The server's config.json setting, as of the last raid start.</summary>
    internal static bool PartisanForced = true;

    internal static bool LoadSettings()
    {
        try
        {
            var answer = RequestHandler.PostJson("/bossforce/settings", "{}");
            if (answer != null && answer.Contains("\"ok\":true"))
            {
                PartisanForced = answer.Contains("\"partisan\":true");
                return true;
            }

            Log.LogError("The server did not send its settings. Is the server half installed? It answered: " + answer);
        }
        catch (Exception ex)
        {
            Log.LogError("Asking the server for its settings failed: " + ex);
        }

        return false;
    }
}
