using System;
using HarmonyLib;
using TheForest.Utils;

namespace StatsSaveSync;

/// <summary>
/// The on/off switch for all upgrades. Bought levels and points are never touched, so they are still saved and shown while it is off.
/// Only the values handed to the game change, as if every level were 0.
/// </summary>
public static class UpgradeSwitch
{
    private static StatsLinks? _links;

    /// <summary>After a failure the switch steps aside too, so the stats mod works as it does without this one.</summary>
    private static bool On => !StatsSaveSyncMod.Active || Config.UpgradesOn.Value;

    public static float EffectiveLevel(float level) => SyncLogic.EffectiveLevel(level, On);

    public static void Hook(HarmonyLib.Harmony harmony, StatsLinks links)
    {
        _links = links;
        foreach (var setter in links.EffectSetters)
        {
            harmony.Patch(setter, prefix: new HarmonyMethod(typeof(UpgradeSwitch), nameof(BeforeSetEffect)));
        }

        harmony.Patch(links.UpdateSpeed, postfix: new HarmonyMethod(typeof(UpgradeSwitch), nameof(AfterUpdateSpeed)));
    }

    private static void BeforeSetEffect(ref float __0) => __0 = EffectiveLevel(__0);

    /// <summary>The stats mod reads the walk, sprint, jump and swim levels itself, so the normal speeds are put back afterwards.</summary>
    private static void AfterUpdateSpeed()
    {
        if (On)
        {
            return;
        }

        try
        {
            if (LocalPlayer.IsInWorld && _links!.HasOriginalSpeeds)
            {
                _links.RestoreNormalSpeeds();
            }
        }
        catch (Exception ex)
        {
            StatsSaveSyncMod.Fail("switching upgrades off", ex);
        }
    }
}
