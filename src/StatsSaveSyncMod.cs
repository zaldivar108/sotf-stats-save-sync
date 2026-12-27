using System;
using System.Reflection;
using System.Text.Json.Nodes;
using HarmonyLib;
using RedLoader;
using Sons.Gameplay;
using Sons.Gameplay.GameSetup;
using Sons.Save;
using SonsSdk;
using SUI;
using TheForest.Utils;

namespace StatsSaveSync;

/// <summary>
/// Makes UpgradeablePlayerStats 1.1.2 write its upgrade file only when the game itself saves, and adds a reset to the settings
/// and an Aim Stability upgrade to its menu.
/// Undo: delete StatsSaveSync.dll and the StatsSaveSync folder from Mods. The upgrade files stay readable for the stats mod.
/// </summary>
public class StatsSaveSyncMod : SonsMod
{
    /// <summary>The stats mod's own normal Knight V speed.</summary>
    private const float NormalKnightVSpeed = 20f;

    private static StatsLinks? _links;
    private static bool _failed;
    private static bool _gameIsLoading;
    private static bool _gameIsSaving;
    private static bool _readThisSession;
    private static bool _fileIsRead;
    private static bool _applyPending;
    private static bool _resetPending;
    private static bool _knightVApplied;
    private static bool _isGuest;
    private static uint _saveIdAtQuit;
    private static uint _loadedSaveId;
    private static object[]? _stateAtQuit;

    public StatsSaveSyncMod()
    {
        OnUpdateCallback = OnUpdate;
        OnLateUpdateCallback = AimSteadier.OnLateUpdate;
    }

    internal static bool Active => _links != null && !_failed;

    /// <summary>Not for guests: it is unknown whether the game's save event runs for them, and a missed one would lose upgrades.</summary>
    private static bool WithGameSave => Config.WithGameSave.Value && !_isGuest;

    protected override void OnInitializeMod()
    {
        Config.Init();
        Config.ResetUpgrades.Value = false;
        Config.MaxStrength.Value = false;
        Config.MaxStrength.OnValueChanged.Subscribe((_, wanted) =>
        {
            if (wanted)
            {
                StrengthWatch.RequestMax();
            }
        });
        Config.ResetUpgrades.OnValueChanged.Subscribe((_, wanted) => _resetPending |= wanted);
        Config.UpgradesOn.OnValueChanged.Subscribe((_, on) => AfterSwitched(on));
        Config.DebugPoints.OnValueChanged.Subscribe((_, _) => _applyPending = true);
        Config.WithGameSave.OnValueChanged.Subscribe((_, enabled) => AfterModeChanged(enabled));
        TryLink();
    }

    protected override void OnSdkInitialized()
    {
        SettingsRegistry.CreateSettings(this, null, typeof(Config));
        SdkEvents.OnWorldExited.Subscribe(() => _loadedSaveId = 0);
        TryLink();
        if (_links == null && !_failed)
        {
            RLog.Warning("[StatsSaveSync] UpgradeablePlayerStats is not loaded. Doing nothing.");
        }
    }

    /// <summary>Every world starts from its own file, whatever was read in the menu or left over from the last world.</summary>
    protected override void OnGameStart()
    {
        _stateAtQuit = null;
        if (!Active)
        {
            return;
        }

        try
        {
            _isGuest = GameSetupManager.GetSaveGameType() == SaveGameType.MultiplayerClient;
            // Also right when every purchase is written at once: the file is then up to date.
            uint selectedId = GameSetupManager.GetSelectedSaveId();
            uint saveId = SyncLogic.StartingSaveId(selectedId, _loadedSaveId);
            if (saveId == 0 && GameSetupManager.GameLoadedFromSave())
            {
                RLog.Warning("[StatsSaveSync] World started from a save without a known ID, so its upgrades were left alone.");
                return;
            }

            ReadUpgrades(saveId);
            RLog.Msg($"[StatsSaveSync] World started: save {saveId} (selected {selectedId}, loaded {_loadedSaveId}), "
                + $"points used {_links!.PointsUsed}, Aim Stability level {AimUpgrade.Level}.");
        }
        catch (Exception ex)
        {
            Fail("starting a world", ex);
        }
        finally
        {
            _gameIsLoading = false;
        }
    }

    private static void ReadUpgrades(uint saveId)
    {
        StatsLinks links = _links!;
        _gameIsLoading = true;
        links.ClearState();
        links.SaveId = saveId;
        links.GetData.Invoke(null, null);
        _readThisSession = saveId != 0;
        _applyPending = true;
    }

    private static void AfterSwitched(bool on)
    {
        _applyPending = true;
        RLog.Msg($"[StatsSaveSync] Upgrades switched {(on ? "on" : "off")}.");
    }

    /// <summary>Without this, the stats mod could re-read its older file and drop upgrades bought before the switch.</summary>
    private static void AfterModeChanged(bool withGameSave)
    {
        if (withGameSave || !Active)
        {
            return;
        }

        try
        {
            if (LocalPlayer.IsInWorld)
            {
                _links!.SaveData.Invoke(null, null);
            }
        }
        catch (Exception ex)
        {
            Fail("switching modes", ex);
        }
    }

    private void TryLink()
    {
        if (_links != null || _failed)
        {
            return;
        }

        try
        {
            StatsLinks? links = StatsLinks.Resolve();
            if (links == null)
            {
                return;
            }

            // On its own and before everything else: the crash fix must work even if a later hook fails.
            StrengthWatch.Hook(HarmonyInstance, links);
            // Then the save hooks. If one is missing, the stats mod must keep writing its file by itself.
            HarmonyInstance.Patch(
                AccessTools.Method(typeof(SaveGameManager), nameof(SaveGameManager.Save), new[] { typeof(string), typeof(string), typeof(bool) }),
                postfix: Hook(nameof(AfterGameSave)));
            HarmonyInstance.Patch(
                AccessTools.Method(typeof(SaveGameManager), nameof(SaveGameManager.Load), new[] { typeof(string), typeof(SaveGameType) }),
                prefix: Hook(nameof(BeforeGameLoad), HarmonyLib.Priority.First), postfix: Hook(nameof(AfterGameLoad)));
            HarmonyInstance.Patch(AccessTools.Method(typeof(PlayerKnightVAction), nameof(PlayerKnightVAction.StartRiding)),
                postfix: Hook(nameof(AfterStartRiding), HarmonyLib.Priority.Last));
            // Before LoadStats, which calls the setters: a method patched later may already be built into its caller.
            UpgradeSwitch.Hook(HarmonyInstance, links);
            HarmonyInstance.Patch(links.LoadStats, postfix: Hook(nameof(AfterLoadStats)));
            HarmonyInstance.Patch(links.Quitting, prefix: Hook(nameof(BeforeQuitting)), postfix: Hook(nameof(AfterQuitting)));
            HarmonyInstance.Patch(links.WriteFile, prefix: Hook(nameof(BeforeWriteJson)));
            HarmonyInstance.Patch(links.CreateMenu, postfix: Hook(nameof(AfterCreateMenu)));
            HarmonyInstance.Patch(links.GetData, prefix: Hook(nameof(BeforeReadFile)), postfix: Hook(nameof(AfterReadFile)));
            HarmonyInstance.Patch(links.SaveData, prefix: Hook(nameof(BeforeWriteFile)), postfix: Hook(nameof(AfterWriteFile)));
            _links = links;
            RLog.Msg("[StatsSaveSync] Linked UpgradeablePlayerStats.");
            AfterCreateMenu();
            AimSteadier.Hook(HarmonyInstance);
        }
        catch (Exception ex)
        {
            Fail("linking", ex);
        }
    }

    private static HarmonyMethod Hook(string name, int priority = HarmonyLib.Priority.Normal) =>
        new(typeof(StatsSaveSyncMod).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!) { priority = priority };

    /// <summary>After a failure every hook steps aside, so the stats mod works as it does without this one.</summary>
    internal static void Fail(string step, Exception ex)
    {
        _failed = true;
        RLog.Error($"[StatsSaveSync] Failed while {step}, so upgrades are saved on every purchase again: {ex}");
    }

    private static void BeforeGameLoad()
    {
        _gameIsLoading = true;
        _stateAtQuit = null;
    }

    private static void AfterGameLoad(string __0, SaveGameType __1)
    {
        try
        {
            _isGuest = __1 == SaveGameType.MultiplayerClient;
            if (!SyncLogic.TryParseSaveId(__0, out uint saveId))
            {
                saveId = GameSetupManager.GetSelectedSaveId();
            }

            _loadedSaveId = saveId;
            if (Active && WithGameSave && saveId != 0)
            {
                ReadUpgrades(saveId);
            }
        }
        catch (Exception ex)
        {
            Fail("loading upgrades", ex);
        }
        finally
        {
            _gameIsLoading = false;
        }
    }

    private static void AfterGameSave(string __0)
    {
        if (!Active || !WithGameSave)
        {
            return;
        }

        if (!SyncLogic.TryParseSaveId(__0, out uint saveId))
        {
            RLog.Warning($"[StatsSaveSync] Game saved to an unexpected folder, so upgrades were not saved: {__0}");
            return;
        }

        if (_stateAtQuit != null && !SyncLogic.QuitStateBelongsTo(_saveIdAtQuit, saveId))
        {
            RLog.Warning($"[StatsSaveSync] Save {saveId} is not the world that was quit, so its upgrades were left alone.");
            return;
        }

        StatsLinks links = _links!;
        try
        {
            _gameIsSaving = true;
            uint previousId = links.SaveId;
            links.SaveId = saveId;
            if (_stateAtQuit == null)
            {
                links.SaveData.Invoke(null, null);
            }
            else
            {
                // The game saved while quitting, after the stats mod had already cleared its values.
                links.RestoreState(_stateAtQuit);
                links.SaveData.Invoke(null, null);
                links.ClearState();
                links.SaveId = previousId;
            }

            RLog.Msg($"[StatsSaveSync] Game saved, upgrades saved with it (save {saveId}).");
        }
        catch (Exception ex)
        {
            Fail("saving upgrades", ex);
        }
        finally
        {
            _gameIsSaving = false;
        }
    }

    private static void BeforeQuitting()
    {
        if (!Active)
        {
            return;
        }

        try
        {
            _stateAtQuit = _links!.CaptureState();
            _saveIdAtQuit = _links.SaveId;
        }
        catch (Exception ex)
        {
            Fail("quitting", ex);
        }
    }

    /// <summary>The stats mod clears its own levels when quitting, but doesn't know about this one.</summary>
    private static void AfterQuitting()
    {
        AimUpgrade.Level = 0f;
        AimUpgrade.RefreshRow();
    }

    private static void BeforeWriteJson(JsonObject __0) => AimUpgrade.WriteTo(__0);

    private static void AfterCreateMenu()
    {
        if (!Active)
        {
            return;
        }

        try
        {
            AimUpgrade.AddRow(_links!);
        }
        catch (Exception ex)
        {
            // Only the menu row is lost, so saving and resetting carry on.
            RLog.Error($"[StatsSaveSync] Could not add Aim Stability to the menu: {ex}");
        }
    }

    private static bool BeforeReadFile() => _fileIsRead = MayReadFile();

    /// <summary>
    /// Runs even after a failure. The level is still written then, so it has to be read too, or the next purchase would erase it.
    /// </summary>
    private static void AfterReadFile()
    {
        if (!_fileIsRead || _links == null)
        {
            return;
        }

        try
        {
            if (_links.SaveId != 0)
            {
                AimUpgrade.ReadFrom(_links.UpgradeFile);
            }
        }
        catch (Exception ex)
        {
            RLog.Error($"[StatsSaveSync] Could not read the Aim Stability level: {ex}");
        }
    }

    private static bool MayReadFile()
    {
        if (!Active)
        {
            return true;
        }

        try
        {
            StatsLinks links = _links!;
            bool inWorld = LocalPlayer.IsInWorld;
            if (!SyncLogic.ShouldReadFile(WithGameSave, _gameIsLoading, inWorld, _readThisSession))
            {
                return false;
            }

            if (SyncLogic.ShouldClearBeforeRead(WithGameSave, _gameIsLoading, inWorld))
            {
                links.ClearState();
            }

            _readThisSession |= links.SaveId != 0;
        }
        catch (Exception ex)
        {
            Fail("reading upgrades", ex);
        }

        return true;
    }

    private static bool BeforeWriteFile(out int? __state)
    {
        __state = null;
        if (!Active)
        {
            return true;
        }

        try
        {
            TrackStickyEffects(_links!);
        }
        catch (Exception ex)
        {
            Fail("tracking upgrades", ex);
            return true;
        }

        if (!SyncLogic.ShouldWriteFile(WithGameSave, _gameIsSaving))
        {
            return false;
        }

        __state = _links!.CurrentPoints;
        _links.CurrentPoints = SyncLogic.WritablePoints(__state.Value);
        return true;
    }

    private static void AfterWriteFile(int? __state)
    {
        if (__state != null)
        {
            _links!.CurrentPoints = __state.Value;
        }
    }

    private static void AfterLoadStats()
    {
        if (!Active)
        {
            return;
        }

        try
        {
            TrackStickyEffects(_links!);
            if (Config.DebugPoints.Value > 0)
            {
                _links!.AddFreePoints(Config.DebugPoints.Value);
            }
        }
        catch (Exception ex)
        {
            Fail("tracking upgrades", ex);
        }
    }

    /// <summary>Item values stay changed until the game restarts, so an upgrade that was undone has to be taken back out.</summary>
    private static void TrackStickyEffects(StatsLinks links)
    {
        if (!LocalPlayer.IsInWorld)
        {
            return;
        }

        foreach (StickyEffect effect in links.StickyEffects)
        {
            EffectChange change = SyncLogic.NextEffectChange(UpgradeSwitch.EffectiveLevel(effect.Level), effect.Applied);
            if (change == EffectChange.None)
            {
                continue;
            }

            if (change == EffectChange.Undo)
            {
                effect.Undo();
            }

            effect.Applied = change == EffectChange.MarkApplied;
        }
    }

    private static void AfterStartRiding(PlayerKnightVAction __instance)
    {
        if (!Active)
        {
            return;
        }

        try
        {
            float level = _links!.KnightVLevel;
            float effective = UpgradeSwitch.EffectiveLevel(level);
            // Switched off, the stats mod has still just set the upgraded speed, so that always has to be undone.
            bool applied = _knightVApplied || effective < level;
            EffectChange change = SyncLogic.NextEffectChange(effective, applied);
            if (change == EffectChange.Undo)
            {
                __instance._controlDefinition.MaxVelocity = NormalKnightVSpeed;
            }

            if (change != EffectChange.None)
            {
                _knightVApplied = change == EffectChange.MarkApplied;
            }
        }
        catch (Exception ex)
        {
            Fail("setting the Knight V speed", ex);
        }
    }

    private static void OnUpdate()
    {
        AimSteadier.OnUpdate();
        StrengthWatch.OnUpdate();
        if (_resetPending)
        {
            _resetPending = false;
            Config.ResetUpgrades.Value = false;
            ResetUpgrades();
        }

        if (!_applyPending || !Active || !LocalPlayer.IsInWorld)
        {
            return;
        }

        try
        {
            if (!_links!.HasOriginalSpeeds)
            {
                return;
            }

            _applyPending = false;
            _links.ApplyAll();
        }
        catch (Exception ex)
        {
            Fail("applying upgrades", ex);
        }
    }

    private static void ResetUpgrades()
    {
        try
        {
            if (!Active || !LocalPlayer.IsInWorld || !_links!.HasOriginalSpeeds)
            {
                SonsTools.ShowMessage("Load a game first, then reset the upgrades.");
                return;
            }

            _links.ClearState();
            _links.ApplyAll();
            _links.SaveData.Invoke(null, null);
            RLog.Msg("[StatsSaveSync] Upgrades reset.");
            SonsTools.ShowMessage(WithGameSave ? "Upgrades reset. Save the game to keep it." : "Upgrades reset.");
        }
        catch (Exception ex)
        {
            Fail("resetting upgrades", ex);
        }
    }
}
