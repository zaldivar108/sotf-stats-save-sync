using System;
using HarmonyLib;
using RedLoader;
using Sons.Gameplay.GameSetup;
using Sons.Save;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;

namespace StatsSaveSync;

/// <summary>
/// Reads the strength level for the stats mod, which gives one point per level. The stats mod's own check waits in a
/// background thread while the level is 1. If the player leaves the world during that wait, it crashes the game.
/// It also kept the last world's level in a new world, so that world started with points it had not earned.
/// </summary>
public static class StrengthWatch
{
    private const float SecondsBetweenChecks = 0.5f;

    private static StatsLinks? _links;
    private static bool _stopped;
    private static bool _shown;
    private static bool _maxPending;
    private static float _nextCheck;

    public static void Hook(HarmonyLib.Harmony harmony, StatsLinks links)
    {
        _links = links;
        harmony.Patch(links.CheckStrength, prefix: new HarmonyMethod(typeof(StrengthWatch), nameof(BeforeCheckStrength)));
    }

    public static void RequestMax() => _maxPending = true;

    /// <summary>Always replaces the stats mod's check, even after a failure in this mod: that check can crash the game.</summary>
    private static bool BeforeCheckStrength()
    {
        _nextCheck = 0f;
        return false;
    }

    public static void OnUpdate()
    {
        if (_links == null || _stopped)
        {
            return;
        }

        try
        {
            if (_maxPending)
            {
                _maxPending = false;
                Config.MaxStrength.Value = false;
                SetToMax();
            }

            CheckLevel();
        }
        catch (Exception ex)
        {
            _stopped = true;
            RLog.Error($"[StatsSaveSync] Failed while reading the strength level, so new points are not added until a restart: {ex}");
        }
    }

    private static void CheckLevel()
    {
        if (!LocalPlayer.IsInWorld || !_links!.HasOriginalSpeeds)
        {
            _shown = false;
            _nextCheck = 0f;
            return;
        }

        if (Time.unscaledTime < _nextCheck)
        {
            return;
        }

        _nextCheck = Time.unscaledTime + SecondsBetweenChecks;
        Vitals vitals = LocalPlayer.Vitals;
        if (vitals == null)
        {
            return;
        }

        int level = vitals.CurrentStrengthLevel;
        if (!SyncLogic.StrengthNeedsUpdate(level, _links.StrengthLevel, _shown))
        {
            return;
        }

        _links.ShowStrength(level);
        _shown = true;
    }

    /// <summary>Uses the game's own debug command and its own maximum. Guests are refused, because reloading may not undo it there.</summary>
    private static void SetToMax()
    {
        // Asked here, because the mod's own guest flag is no longer kept up to date after a failure.
        bool isGuest = GameSetupManager.GetSaveGameType() == SaveGameType.MultiplayerClient;
        Vitals? vitals = LocalPlayer.IsInWorld ? LocalPlayer.Vitals : null;
        if (vitals == null || isGuest)
        {
            SonsTools.ShowMessage(isGuest ? "Max strength only works in your own games." : "Load a game first, then set the strength.");
            return;
        }

        int before = vitals.CurrentStrengthLevel;
        int maximum = vitals._maxStrengthLevel;
        vitals.SetStrengthLevel(maximum.ToString());
        int after = vitals.CurrentStrengthLevel;
        _nextCheck = 0f;
        RLog.Msg($"[StatsSaveSync] Max strength asked: level {before} became {after}, the game's maximum is {maximum}.");
        SonsTools.ShowMessage(after == maximum
            ? $"Strength is now {after}. Saving the game keeps it."
            : $"The game did not accept strength {maximum}. It is {after}.");
    }
}
