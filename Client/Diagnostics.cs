#if DIAG
using System.Collections.Generic;
using System.Reflection;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace BossForce.Client;

/// <summary>Test builds only (-p:DefineConstants=DIAG): logs what the game decides about each boss wave.</summary>
internal static class Diag
{
    private static readonly HashSet<string> Seen = new();

    public static void Enable()
    {
        new RunPatch().Enable();
        new SpawnPatch().Enable();
        new TryPatch().Enable();
        new DelayPatch().Enable();
        new GroupPatch().Enable();
        new BlockPatch().Enable();
        new RemovePatch().Enable();
    }

    public static void Reset() => Seen.Clear();

    /// <summary>Retries repeat every few seconds, so each distinct line is logged once.</summary>
    public static void Log(string text)
    {
        if (Seen.Add(text))
        {
            Plugin.Log.LogInfo($"[DIAG {Time.time:F1}s] {text}");
        }
    }

    public static string Name(BossLocationSpawn w) => w == null
        ? "null wave"
        : $"{w.BossName} type={w.BossType} escorts={w.EscortCount} chance={w.BossChance} shall={w.ShallSpawn} force={w.ForceSpawn} ignoreMax={w.IgnoreMaxBots} zone=[{w.BossZone}]";

    private class RunPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BossSpawnScenario), nameof(BossSpawnScenario.Run));

        [PatchPrefix]
        private static void Prefix(BossSpawnScenario __instance, EBotsSpawnMode __2)
        {
            Log($"scenario run mode={__2} haveSectants={__instance.HaveSectants}");
            foreach (var wave in __instance.BossSpawnWaves)
            {
                Log($"  mode={__2} wave {Name(wave)}");
            }
        }
    }

    private class SpawnPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotBossSpawn), nameof(BotBossSpawn.Spawn));

        [PatchPrefix]
        private static void Prefix(BossLocationSpawn __0, BotCreationData __2) => Log($"spawn asked, has bot data={__2 != null}: {Name(__0)}");
    }

    private class TryPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotBossSpawn), nameof(BotBossSpawn.TrySpawn));

        [PatchPostfix]
        private static void Postfix(BossLocationSpawn __0, bool __result) => Log($"TrySpawn {(__result ? "ACCEPTED" : "REFUSED")}: {Name(__0)}");
    }

    private class DelayPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotBossSpawn), nameof(BotBossSpawn.DelayBossSpawn));

        [PatchPrefix]
        private static void Prefix(BossLocationSpawn __0) => Log($"queued for retry: {Name(__0)}");
    }

    private class GroupPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotBossSpawn), nameof(BotBossSpawn.SpawnBossAndFollowers));

        [PatchPrefix]
        private static void Prefix(BossLocationSpawn __1, int __3) => Log($"placing boss with {__3} followers: {Name(__1)}");
    }

    private class BlockPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotZonesLeaveController), nameof(BotZonesLeaveController.IsZoneBlockFor));

        [PatchPostfix]
        private static void Postfix(WildSpawnType __1, bool __result)
        {
            if (__1 is WildSpawnType.sectantPriest or WildSpawnType.sectantWarrior)
            {
                Log($"zone blocked for {__1}: {__result}");
            }
        }
    }

    private class RemovePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(SpawnDelaysService), nameof(SpawnDelaysService.Remove));

        [PatchPrefix]
        private static void Prefix(ISpawnDelayModel __0, SpawnDelaysService.ERemoveDelayReason __1) => Log($"dropped from retry queue, reason={__1}: {__0?.ToString()}");
    }
}
#endif
