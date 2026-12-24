using System;
using System.Reflection;
using BepInEx.Configuration;
using EFT;
using EFT.Communications;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BossForce.Client;

/// <summary>Runs whenever a map is picked.</summary>
internal class PanelSetPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocationInfoPanel), nameof(LocationInfoPanel.Set));

    [PatchPostfix, HarmonyPriority(Priority.Last)]
    private static void Postfix(LocationInfoPanel __instance) => ForceToggle.Show(__instance);
}

/// <summary>SPT hides the "Play on BSG servers" box here, which can also happen after Set.</summary>
internal class PanelBlockPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocationInfoPanel), nameof(LocationInfoPanel.HandlePveServerModeBlock));

    [PatchPostfix, HarmonyPriority(Priority.Last)]
    private static void Postfix(LocationInfoPanel __instance) => ForceToggle.Show(__instance);
}

internal class RaidStartPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TarkovApplication), nameof(TarkovApplication.LocalGameMatching));

    [PatchPrefix]
    private static void Prefix(TarkovApplication __instance)
    {
        try
        {
            CultistNightPatch.Map = null;
            ForceWavesPatch.Map = null;
            ForceWavesPatch.Restore();
#if DIAG
            Diag.Reset();
#endif
            var settings = __instance._raidSettings;
            var map = settings?.SelectedLocation?.Id;
            var bosses = Plugin.IsTicked(Plugin.ForcedMaps, map);
            var cultists = Plugin.HasCultists(map) && Plugin.IsTicked(Plugin.CultistMaps, map)
                && (MapClock.Panel == null || MapClock.IsNight(map, settings.SelectedDateTime));
            if (!bosses && !cultists)
            {
                return;
            }

            ForceWavesPatch.Map = map;
            ForceWavesPatch.Bosses = bosses;
            ForceWavesPatch.Cultists = cultists;
            CultistNightPatch.Map = cultists ? map : null;

            // The raid settings screen has its own "enable bosses" option, which would win over the spawn chance.
            var waves = settings.WavesSettings;
            waves.IsBosses = true;
            settings.WavesSettings = waves;

            if (bosses && !Plugin.LoadSettings())
            {
                NotificationManager.DisplayWarningNotification("Boss Force: the server mod did not respond, its settings are not used", ENotificationDurationType.Long);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("Preparing forced bosses failed: " + ex);
        }
    }
}

/// <summary>
/// The game keeps cultists out of every zone from about 06:00 to 23:00, going by the raid clock. While cultists are
/// forced they may spawn from 22:00 to 07:00, and always on night Factory.
/// </summary>
internal class CultistNightPatch : ModulePatch
{
    /// <summary>The raid's map while cultists are forced on it, otherwise null.</summary>
    internal static string Map;

    private static string _logged;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotZonesLeaveController), nameof(BotZonesLeaveController.IsDayByHour));

    [PatchPostfix]
    private static void Postfix(Il2CppSystem.DateTime __0, ref bool __result)
    {
        if (Map == null)
        {
            return;
        }

        var hour = __0.Hour;
        var gameSaysDay = __result;
        if (MapClock.IsNightHour(hour) || Map.Equals("factory4_night", StringComparison.OrdinalIgnoreCase))
        {
            __result = false;
        }

        var state = $"{Map}, raid clock hour {hour}: game says {(gameSaysDay ? "day" : "night")}, cultists {(__result ? "blocked until night" : "allowed")}";
        if (state != _logged)
        {
            _logged = state;
            Plugin.Log.LogInfo(state);
        }
    }
}

internal static class ForceToggle
{
    private const string CloneName = "BossForceToggle";
    private const string BoxesName = "Boxes";
    private const string BossName = "ForceBossBox";
    private const string CultistsName = "ForceCultistsBox";
    private const string GoonsName = "SpawnGoonsBox";

    private static LocationInfoPanel _panel;
    private static GameObject _cultists;

    public static void Show(LocationInfoPanel panel)
    {
        try
        {
            var original = panel._onlineModeToggle;
            if (original == null || panel._location == null)
            {
                return;
            }

            // The original row stays hidden and off; we show a copy, so the game's online-raid logic is never touched.
            var row = original.transform.parent;
            var existing = row.parent.Find(CloneName);
            var clone = existing != null ? existing.gameObject : Create(panel, row);
            row.gameObject.SetActive(false);
            clone.SetActive(true);

            var gamePanel = panel._pveServerModePanel;
            if (gamePanel != null && gamePanel.transform != row && clone.transform.IsChildOf(gamePanel.transform))
            {
                gamePanel.SetActive(true);
            }

            _panel = panel;
            _cultists = clone.transform.Find(BoxesName).Find(CultistsName).gameObject;
            Refresh(clone.transform, panel._location.Id);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("The Force Boss Spawn box could not be shown: " + ex);
        }
    }

    /// <summary>Shows the cultist box only while the picked raid time is one they can spawn at. The tick is remembered.</summary>
    internal static void UpdateCultists()
    {
        if (_cultists == null || _panel == null)
        {
            return;
        }

        var map = _panel._location?.Id;
        var show = Plugin.HasCultists(map) && MapClock.Panel != null && MapClock.IsNight(map, MapClock.Panel.SelectedDateTime);
        if (_cultists.activeSelf != show)
        {
            _cultists.SetActive(show);
        }
    }

    internal static void Refresh(Transform clone, string locationId)
    {
        var boxes = clone.Find(BoxesName);
        var forced = Plugin.IsTicked(Plugin.ForcedMaps, locationId);
        boxes.Find(BossName).GetComponent<UpdatableToggle>().SetIsOnWithoutNotify(forced);

        var cultists = boxes.Find(CultistsName);
        cultists.GetComponent<UpdatableToggle>().SetIsOnWithoutNotify(Plugin.IsTicked(Plugin.CultistMaps, locationId));
        UpdateCultists();

        var goons = boxes.Find(GoonsName);
        goons.GetComponent<UpdatableToggle>().SetIsOnWithoutNotify(Plugin.IsTicked(Plugin.GoonMaps, locationId));
        goons.gameObject.SetActive(forced && Plugin.HasGoons(locationId));
    }

    internal static GameObject Create(LocationInfoPanel panel, Transform row)
    {
        var clone = UnityEngine.Object.Instantiate(row.gameObject, row.parent, false);
        clone.name = CloneName;
        clone.transform.SetSiblingIndex(row.GetSiblingIndex() + 1);

        var toggle = clone.GetComponentInChildren<UpdatableToggle>(true);

        // The game may have greyed the original out for maps that are "BSG servers only".
        foreach (var blocker in clone.GetComponentsInChildren<UiElementBlocker>(true))
        {
            var graphic = blocker.Graphic;
            if (graphic != null && !graphic.transform.IsChildOf(toggle.transform))
            {
                graphic.raycastTarget = false;
            }

            blocker.enabled = false;
        }

        foreach (var group in clone.GetComponentsInChildren<CanvasGroup>(true))
        {
            group.alpha = 1f;
            group.interactable = true;
            group.blocksRaycasts = true;
        }

        foreach (var tooltip in clone.GetComponentsInChildren<HoverTooltipAreaBase>(true))
        {
            tooltip.enabled = false;
        }

        foreach (var localized in clone.GetComponentsInChildren<LocalizedText>(true))
        {
            UnityEngine.Object.DestroyImmediate(localized);
        }

        // The text outside the toggle is the "Server settings" header above the box, which doesn't apply here.
        // Invisible rather than blank or hidden: its height keeps the box exactly where the original was.
        foreach (var text in clone.GetComponentsInChildren<TMP_Text>(true))
        {
            if (!text.transform.IsChildOf(toggle.transform))
            {
                text.alpha = 0f;
            }
        }

        // The game stretches its single box over the whole row, so our boxes go in a left aligned line of their own.
        var boxes = new GameObject(BoxesName);
        boxes.AddComponent<RectTransform>();
        boxes.transform.SetParent(toggle.transform.parent, false);
        boxes.transform.SetSiblingIndex(toggle.transform.GetSiblingIndex());
        var line = boxes.AddComponent<HorizontalLayoutGroup>();
        line.childAlignment = TextAnchor.MiddleLeft;
        line.spacing = 20f; // three boxes only just fit
        line.childControlWidth = true;
        line.childControlHeight = true;
        line.childForceExpandWidth = false;
        line.childForceExpandHeight = false;

        toggle.transform.SetParent(boxes.transform, false);
        var cultists = UnityEngine.Object.Instantiate(toggle.gameObject, boxes.transform, false).GetComponent<UpdatableToggle>();
        var goons = UnityEngine.Object.Instantiate(toggle.gameObject, boxes.transform, false).GetComponent<UpdatableToggle>();

        Setup(toggle, BossName, "Force Bosses", panel, clone.transform, Plugin.ForcedMaps);
        Setup(cultists, CultistsName, "Force Cultists", panel, clone.transform, Plugin.CultistMaps);
        Setup(goons, GoonsName, "Goons", panel, clone.transform, Plugin.GoonMaps);
        Plugin.Log.LogInfo("Force Boss Spawn boxes added to the map screen.");
        return clone;
    }

    private static void Setup(UpdatableToggle toggle, string name, string label, LocationInfoPanel panel, Transform clone, ConfigEntry<string> entry)
    {
        toggle.name = name;

        // Reusing the game's own label keeps its font, size and place.
        var text = toggle.GetComponentInChildren<TMP_Text>(true);
        text.text = label;
        text.textWrappingMode = TextWrappingModes.NoWrap;

        Action<bool> changed = on =>
        {
            try
            {
                var id = panel._location?.Id;
                Plugin.SetTicked(entry, id, on);
                Refresh(clone, id);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Changing " + label + " failed: " + ex);
            }
        };
        toggle.interactable = true;
        toggle.onValueChanged = new Toggle.ToggleEvent();
        toggle.onValueChanged.AddListener(changed);
        toggle.Bind(changed); // its own Awake may run later and forwards to this
    }
}
