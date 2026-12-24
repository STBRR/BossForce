using System;
using System.Collections.Generic;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Communications;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace BossForce.Client;

internal class GameStartedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorld), nameof(GameWorld.OnGameStarted));

    [PatchPostfix]
    private static void Postfix() => BossTracker.RaidStarted();
}

/// <summary>Checks living bots once a second and reports bosses through the game's own notifications.</summary>
public class BossTracker : MonoBehaviour
{
    private const float StartDelay = 5f;
    private const float Interval = 1f;
    private const float LeaveFactor = 1.4f; // must move this much further away before it can alert again
    private const float RepeatDelay = 60f;

    private static readonly Dictionary<WildSpawnType, string> Bosses = new()
    {
        [WildSpawnType.bossBully] = "Reshala",
        [WildSpawnType.bossKilla] = "Killa",
        [WildSpawnType.bossKojaniy] = "Shturman",
        [WildSpawnType.bossGluhar] = "Glukhar",
        [WildSpawnType.bossSanitar] = "Sanitar",
        [WildSpawnType.bossTagilla] = "Tagilla",
        [WildSpawnType.bossZryachiy] = "Zryachiy",
        [WildSpawnType.bossBoar] = "Kaban",
        [WildSpawnType.bossKolontay] = "Kolontay",
        [WildSpawnType.bossPartisan] = "Partisan",
        [WildSpawnType.bossKnight] = "The Goons",
        [WildSpawnType.followerBigPipe] = "The Goons",
        [WildSpawnType.followerBirdEye] = "The Goons",
        [WildSpawnType.sectantPriest] = "Cultists",
        [WildSpawnType.bossTagillaAgro] = "Shadow of Tagilla",
        [WildSpawnType.bossKillaAgro] = "Shadow of Killa",
        [WildSpawnType.infectedTagilla] = "Infected Tagilla",
        [WildSpawnType.bossWedge] = "Wedge",
        [WildSpawnType.bossWedgeLab] = "Wedge",
        [WildSpawnType.bossBullyBlackDiv] = "Black Division boss",
        [WildSpawnType.bossScourgeEventLab] = "Scourge",
    };

    private static readonly HashSet<string> Seen = new();
    private static readonly HashSet<string> Near = new();
    private static readonly Dictionary<string, float> LastAlert = new();
    private static readonly Dictionary<string, float> Distances = new();
    private static bool _inRaid;
    private static bool _failed;
    private static float _next;

    public BossTracker(IntPtr pointer) : base(pointer)
    {
    }

    internal static void RaidStarted()
    {
        Seen.Clear();
        Near.Clear();
        LastAlert.Clear();
        _failed = false;
        _inRaid = true;
        _next = Time.time + StartDelay;
    }

    private void Update()
    {
        if (!_inRaid || Time.time < _next)
        {
            return;
        }

        _next = Time.time + Interval;
        try
        {
            Scan();
        }
        catch (Exception ex)
        {
            if (!_failed)
            {
                _failed = true;
                Plugin.Log.LogError("Boss detection failed (reported once per raid): " + ex);
            }
        }
    }

    private static void Scan()
    {
        var world = Singleton<GameWorld>.Instance;
        if (world == null)
        {
            _inRaid = false;
            return;
        }

        var me = world.MainPlayer;
        var players = world.AllAlivePlayersList;
        if (me == null || players == null || me.HealthController == null || !me.HealthController.IsAlive)
        {
            return;
        }

        Distances.Clear();
        var position = me.Position;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (player == null || !player.IsAI || player.HealthController == null || !player.HealthController.IsAlive)
            {
                continue;
            }

            var settings = player.Profile?.Info?.Settings;
            if (settings == null || !Bosses.TryGetValue(settings.Role, out var name))
            {
                continue;
            }

            var distance = Vector3.Distance(position, player.Position);
            if (!Distances.TryGetValue(name, out var nearest) || distance < nearest)
            {
                Distances[name] = distance;
            }
        }

        Near.RemoveWhere(name => !Distances.TryGetValue(name, out var d) || d > Plugin.NearbyDistance.Value * LeaveFactor);

        foreach (var (name, distance) in Distances)
        {
            if (Seen.Add(name) && Plugin.NotifyActive.Value)
            {
                Plugin.Log.LogInfo($"Alert: {name} is active, {distance:0}m away");
                NotificationManager.DisplayMessageNotification("Boss active on this map: " + name, ENotificationDurationType.Long,
                    ENotificationIconType.Alert, new Il2CppSystem.Nullable<Color>(new Color(1f, 0.75f, 0.3f)));
            }

            if (distance > Plugin.NearbyDistance.Value || !Near.Add(name))
            {
                continue;
            }

            if (!Plugin.NotifyNearby.Value || (LastAlert.TryGetValue(name, out var last) && Time.time - last < RepeatDelay))
            {
                continue;
            }

            LastAlert[name] = Time.time;
            Plugin.Log.LogInfo($"Alert: {name} is nearby, {distance:0}m away");
            var suffix = Plugin.ShowDistance.Value ? $" (~{Mathf.RoundToInt(distance)}m)" : "";
            NotificationManager.DisplayWarningNotification("Boss nearby: " + name + suffix, ENotificationDurationType.Long);
        }
    }
}
