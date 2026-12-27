using System;
using System.IO;
using System.Text.Json.Nodes;
using RedLoader;
using SUI;
using TMPro;
using UnityEngine;

namespace StatsSaveSync;

/// <summary>The Aim Stability row in the stats mod's menu. It shares that mod's points and upgrade file.</summary>
public static class AimUpgrade
{
    private const int FontSize = 32;

    /// <summary>A field, so it is captured, restored and cleared together with the stats mod's own levels.</summary>
    public static float Level;

    /// <summary>0 while all upgrades are switched off.</summary>
    public static float EffectiveLevel => UpgradeSwitch.EffectiveLevel(Level);

    private static StatsLinks? _links;
    private static SLabelOptions? _levelLabel;
    private static SLabelOptions? _bonusLabel;
    private static SLabelOptions? _costLabel;

    /// <summary>Adds the row below Bow Damage. Does nothing until the stats mod has built its menu.</summary>
    public static void AddRow(StatsLinks links)
    {
        SUiElement? bowLabel = links.BowDamageLabel;
        if (_levelLabel != null || bowLabel == null)
        {
            return;
        }

        _links = links;
        Transform bowRow = bowLabel.RectTransform.parent;
        SContainerOptions row = SUI.SUI.SContainer.Dock(EDockType.Fill).Horizontal(0f, "EE")
            .Background(new Color(0f, 0f, 0f, 0.6f)).Height(50f);
        row.SetParent(bowRow.parent);
        row.RectTransform.SetSiblingIndex(bowRow.GetSiblingIndex() + 1);

        Label("Aim Stability").Alignment(TextAlignmentOptions.MidlineLeft).Margin(50).SetParent(row);
        _levelLabel = Label("");
        _levelLabel.SetParent(row);
        _bonusLabel = Label("").Alignment(TextAlignmentOptions.Midline);
        _bonusLabel.SetParent(row);
        _costLabel = Label("");
        _costLabel.SetParent(row);
        SLabelOptions buy = Label("Upgrade").Alignment(TextAlignmentOptions.MidlineRight).Margin(50);
        buy.OnClick((Action)Buy);
        buy.SetParent(row);
        RefreshRow();
        RLog.Msg("[StatsSaveSync] Added Aim Stability to the upgrade menu.");
    }

    public static void RefreshRow()
    {
        _levelLabel?.Text($"Lvl: {Level}/{AimRules.MaxLevel}");
        _bonusLabel?.Text($"Sway: -{Mathf.RoundToInt(AimRules.Reduction(Level) * 100f)}%");
        _costLabel?.Text($"Cost: {AimRules.Cost((int)Math.Min(Level, AimRules.MaxLevel - 1))}");
    }

    public static void ReadFrom(string upgradeFile)
    {
        if (File.Exists(upgradeFile))
        {
            Level = AimRules.ParseLevel(File.ReadAllText(upgradeFile));
        }

        RefreshRow();
    }

    public static void WriteTo(JsonObject upgradeFile) => upgradeFile[AimRules.JsonKey] = (int)Level;

    private static SLabelOptions Label(string text) =>
        SUI.SUI.SLabel.Text(text).FontColor(Color.white).Font(SUI.SUI.EFont.RobotoRegular).FontSize(FontSize).PHeight(10f);

    private static void Buy()
    {
        try
        {
            StatsLinks links = _links!;
            links.LoadStats.Invoke(null, null);
            bool atMaximum = Level >= AimRules.MaxLevel;
            int cost = AimRules.Cost((int)Level);
            if (atMaximum || links.CurrentPoints < cost)
            {
                links.ShowPurchaseWarning(atMaximum);
                return;
            }

            links.SpendPoints(cost);
            Level++;
            links.RefreshMenu();
            links.SaveData.Invoke(null, null);
        }
        catch (Exception ex)
        {
            RLog.Error($"[StatsSaveSync] Could not buy Aim Stability: {ex}");
        }
    }
}
