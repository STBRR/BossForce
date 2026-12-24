using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace BossForce.Server;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.local.bossforce";
    public string Name { get; init; } = "Boss Force";
    public string Author { get; init; } = "Local";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.3.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}

public record SettingsRequest : IRequestData;

public class ForceConfig
{
    public bool ForcePartisan { get; set; } = true;
}

/// <summary>
/// Holds config.json. The forcing itself is in the client: the game takes its boss waves from the map list it loaded
/// at login, so changing the map the server sends at raid start has no effect on them.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class ForceSettings(ISptLogger<ForceSettings> logger)
{
    private ForceConfig _config = new();

    public void LoadConfig()
    {
        var path = Path.Combine(Path.GetDirectoryName(typeof(ForceSettings).Assembly.Location)!, "config.json");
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
            logger.Error($"[Boss Force] config.json could not be read, keeping ForcePartisan={_config.ForcePartisan}: {ex.Message}");
        }
    }

    /// <summary>Asked for at every raid start, so edits work without a server restart.</summary>
    public string Answer()
    {
        LoadConfig();
        return JsonSerializer.Serialize(new { ok = true, partisan = _config.ForcePartisan });
    }
}

[Injectable]
public class BossForceRouter(JsonUtil json, ForceSettings settings) : StaticRouter(json,
[
    new RouteAction<SettingsRequest>("/bossforce/settings", (_, _, _, _, _) => new ValueTask<string>(settings.Answer())),
]);

[Injectable]
public class BossForceMod(ISptLogger<BossForceMod> logger, ForceSettings settings) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        settings.LoadConfig();
        logger.Info("[Boss Force] loaded");
        return Task.CompletedTask;
    }
}
