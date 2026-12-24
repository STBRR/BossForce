using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using SPTushonka.Common.Http;

namespace BossForce.Client;

[BepInPlugin("com.local.bossforce", "Boss Force", "1.1.1")]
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

    // The maps the Goons have a spawn on (SPT's goonSpawnSystem.locationPool).
    private static readonly HashSet<string> GoonLocations = new() { "bigmap", "woods", "shoreline", "lighthouse" };

    public override void Load()
    {
        Log = base.Log;
        NotifyActive = Config.Bind("Notifications", "Boss active on map", true, "Notify once when a boss is found alive on the map.");
        NotifyNearby = Config.Bind("Notifications", "Boss nearby", true, "Notify when you come within range of a boss.");
        ShowDistance = Config.Bind("Notifications", "Show distance", true, "Include the distance in the nearby notification.");
        NearbyDistance = Config.Bind("Notifications", "Nearby range (m)", 150f,
            new ConfigDescription("How close a boss must be to count as nearby.", new AcceptableValueRange<float>(25f, 500f)));
        ForcedMaps = Config.Bind("Force Boss Spawn", "Forced maps", "",
            "Comma separated maps with Force Boss Spawn ticked. Set by the tick box on the map screen.");
        GoonMaps = Config.Bind("Force Boss Spawn", "Goon maps", "",
            "Comma separated maps with Spawn Goons ticked. Only used while Force Boss Spawn is ticked for that map too.");

        new PanelSetPatch().Enable();
        new PanelBlockPatch().Enable();
        new RaidStartPatch().Enable();
        new GameStartedPatch().Enable();
        AddComponent<BossTracker>();
#if SELFTEST
        AddComponent<SelfTest>();
#endif
        Log.LogInfo("Boss Force loaded.");
    }

    private static List<string> Maps(ConfigEntry<string> entry)
    {
        return entry.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    // Must group maps the same way as the server's MapKey.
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
        Sync();
    }

    internal static bool Sync()
    {
        try
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, List<string>> 
            {
                ["locations"] = Maps(ForcedMaps),
                ["goons"] = Maps(GoonMaps),
            });
            var answer = RequestHandler.PostJson("/bossforce/set", body);
            if (answer != null && answer.Contains("\"ok\":true"))
            {
                return true;
            }

            Log.LogError("The server did not accept the forced maps. Is the server half installed? It answered: " + answer);
        }
        catch (Exception ex)
        {
            Log.LogError("Sending the forced maps failed: " + ex);
        }

        return false;
    }
}
