using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.InRaid;
using SPTarkov.Server.Core.Utils;

namespace BossForce.Server;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.local.bossforce";
    public string Name { get; init; } = "Boss Force";
    public string Author { get; init; } = "Local";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.1.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}

public record ForcedMapsRequest : IRequestData
{
    [JsonPropertyName("locations")]
    public List<string>? Locations { get; set; }

    [JsonPropertyName("goons")]
    public List<string>? Goons { get; set; }
}

public class ForceConfig
{
    public bool ForcePartisan { get; set; } = true;
    public bool ForceCultists { get; set; }
}

[Injectable(InjectionType.Singleton)]
public class BossForcer(ISptLogger<BossForcer> logger)
{
    private readonly ConcurrentDictionary<string, (HashSet<string> Maps, HashSet<string> Goons)> _forced = new();
    private ForceConfig _config = new();

    public void LoadConfig()
    {
        var path = Path.Combine(Path.GetDirectoryName(typeof(BossForcer).Assembly.Location)!, "config.json");
        try
        {
            if (File.Exists(path))
            {
                _config = JsonSerializer.Deserialize<ForceConfig>(File.ReadAllText(path)) ?? new ForceConfig();
            }
            else
            {
                File.WriteAllText(path, JsonSerializer.Serialize(_config, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch (Exception ex)
        {
            logger.Error($"[Boss Force] config.json could not be used, using defaults: {ex.Message}");
        }
    }

    public void SetForced(MongoId sessionId, ForcedMapsRequest request)
    {
        _forced[sessionId.ToString()] = (MapKeys(request.Locations), MapKeys(request.Goons));
    }

    private static HashSet<string> MapKeys(List<string>? locations) => (locations ?? []).Select(MapKey).ToHashSet();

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

    /// <summary>Edits the raid's own copy of the map, so the database and later raids are unaffected.</summary>
    public void Apply(MongoId sessionId, string name, LocationBase? map)
    {
        if (map?.BossLocationSpawn == null
            || !_forced.TryGetValue(sessionId.ToString(), out var forced)
            || !forced.Maps.Contains(MapKey(name)))
        {
            return;
        }

        var goons = forced.Goons.Contains(MapKey(name));
        var names = new List<string>();
        foreach (var group in map.BossLocationSpawn.Where(wave => ShouldForce(wave, goons)).GroupBy(wave => wave.BossName!))
        {
            names.Add(group.Key);

            // Several waves for one boss are alternatives; forcing them all would spawn duplicates.
            var wave = group.MaxBy(w => w.BossChance ?? 0)!;
            wave.BossChance = 100;
            if (wave.BossName == "bossPartisan")
            {
                wave.DependKarma = false;
                wave.DependKarmaPVE = false;
            }
        }

        logger.Info(names.Count > 0
            ? $"[Boss Force] {name}: forced {string.Join(", ", names)}"
            : $"[Boss Force] {name}: this map has no bosses to force");
    }

    private bool ShouldForce(BossLocationSpawn wave, bool goons)
    {
        switch (wave.BossName)
        {
            case null:
                return false;
            case "bossPartisan": // always trigger based
                return _config.ForcePartisan;
            case "bossKnight" when !goons: // keeps its normal chance
                return false;
            case "sectantPriest" when !_config.ForceCultists:
                return false;
        }

        // Other triggered waves are scripted events (e.g. Kaban's snipers) and must keep their own rules.
        return string.IsNullOrEmpty(wave.TriggerId)
            && (wave.BossName.StartsWith("boss", StringComparison.Ordinal) || wave.BossName == "sectantPriest");
    }
}

[Injectable]
public class BossForceRouter(JsonUtil json, BossForcer forcer) : StaticRouter(json,
[
    new RouteAction<ForcedMapsRequest>("/bossforce/set", (_, info, sessionId, _, _) =>
    {
        forcer.SetForced(sessionId, info);
        return new ValueTask<string>("{\"ok\":true}");
    }),
]);

public class GenerateLocationPatch : AbstractPatch
{
    private static BossForcer _forcer = null!;
    private static ISptLogger<BossForceMod> _logger = null!;

    public GenerateLocationPatch(BossForcer forcer, ISptLogger<BossForceMod> logger)
    {
        _forcer = forcer;
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(LocationLifecycleService), nameof(LocationLifecycleService.GenerateLocationAndLoot));
    }

    [PatchPostfix]
    private static void Postfix(MongoId sessionId, string name, LocationBase __result)
    {
        try
        {
            _forcer.Apply(sessionId, name, __result);
        }
        catch (Exception ex)
        {
            _logger.Error($"[Boss Force] could not force bosses, raid continues as normal: {ex}");
        }
    }
}

[Injectable]
public class BossForceMod(ISptLogger<BossForceMod> logger, BossForcer forcer) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        forcer.LoadConfig();
        new GenerateLocationPatch(forcer, logger).Enable();
        logger.Info("[Boss Force] loaded");
        return Task.CompletedTask;
    }
}
