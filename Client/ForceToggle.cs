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
            var synced = Plugin.Sync();
            var settings = __instance._raidSettings;
            if (!Plugin.IsTicked(Plugin.ForcedMaps, settings?.SelectedLocation?.Id))
            {
                return;
            }

            // The raid settings screen has its own "enable bosses" option, which would win over the spawn chance.
            var waves = settings.WavesSettings;
            waves.IsBosses = true;
            settings.WavesSettings = waves;

            if (!synced)
            {
                NotificationManager.DisplayWarningNotification("Force Boss Spawn: the server mod did not respond", ENotificationDurationType.Long);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("Preparing forced bosses failed: " + ex);
        }
    }
}

internal static class ForceToggle
{
    private const string CloneName = "BossForceToggle";
    private const string BoxesName = "Boxes";
    private const string BossName = "ForceBossBox";
    private const string GoonsName = "SpawnGoonsBox";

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

            Refresh(clone.transform, panel._location.Id);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("The Force Boss Spawn box could not be shown: " + ex);
        }
    }

    internal static void Refresh(Transform clone, string locationId)
    {
        var boxes = clone.Find(BoxesName);
        var forced = Plugin.IsTicked(Plugin.ForcedMaps, locationId);
        boxes.Find(BossName).GetComponent<UpdatableToggle>().SetIsOnWithoutNotify(forced);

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

        // The game stretches its single box over the whole row, so both boxes go in a left aligned line of their own.
        var boxes = new GameObject(BoxesName);
        boxes.AddComponent<RectTransform>();
        boxes.transform.SetParent(toggle.transform.parent, false);
        boxes.transform.SetSiblingIndex(toggle.transform.GetSiblingIndex());
        var line = boxes.AddComponent<HorizontalLayoutGroup>();
        line.childAlignment = TextAnchor.MiddleLeft;
        line.spacing = 30f;
        line.childControlWidth = true;
        line.childControlHeight = true;
        line.childForceExpandWidth = false;
        line.childForceExpandHeight = false;

        toggle.transform.SetParent(boxes.transform, false);
        var goons = UnityEngine.Object.Instantiate(toggle.gameObject, boxes.transform, false).GetComponent<UpdatableToggle>();

        Setup(toggle, BossName, "Force Boss Spawn", panel, clone.transform, Plugin.ForcedMaps);
        Setup(goons, GoonsName, "Spawn Goons", panel, clone.transform, Plugin.GoonMaps);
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
