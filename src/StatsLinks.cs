using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SUI;

namespace StatsSaveSync;

/// <summary>An upgrade whose effect the stats mod leaves in place when its level returns to 0.</summary>
public sealed class StickyEffect
{
    private readonly FieldInfo _level;
    private readonly MethodInfo[] _setters;

    public StickyEffect(FieldInfo level, params MethodInfo[] setters)
    {
        _level = level;
        _setters = setters;
    }

    public bool Applied { get; set; }

    public float Level => (float)_level.GetValue(null)!;

    /// <summary>The setters ignore exactly 0. The smallest float gets past that check and works out as +0%.</summary>
    public void Undo()
    {
        foreach (MethodInfo setter in _setters)
        {
            setter.Invoke(null, new object[] { float.Epsilon });
        }
    }
}

/// <summary>Reflection access to UpgradeablePlayerStats 1.1.2, which keeps most of its members internal.</summary>
public sealed class StatsLinks
{
    private const string Root = "PlayerUpgradeStats.";
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private readonly FieldInfo[] _state;
    private readonly FieldInfo _saveId;
    private readonly FieldInfo _currentPoints;
    private readonly FieldInfo _pointsUsed;
    private readonly FieldInfo _bowDamageLabel;
    private readonly MethodInfo _displayWarning;
    private readonly FieldInfo _knightLevel;
    private readonly FieldInfo _hasOriginalSpeeds;
    private readonly MethodInfo _updateSpeed;
    private readonly MethodInfo _updateLabels;
    private readonly MethodInfo _updateUpgradeUi;
    private readonly Array _upgradeTypes;

    private StatsLinks(Assembly mod)
    {
        Type functions = Find(mod, "PlayerStatsFunctions");
        Type buy = Find(mod, "BuyUpgrades");
        Type mega = Find(mod, "MegaPoints");
        Type data = Find(mod, "DataHandler");
        Type main = Find(mod, "PlayerUpgradeStats");
        Type stamina = Find(mod, "Stamina");

        _state = Fields(functions, "currentPoints", "pointsUsed", "currentPointsMega", "pointsUsedMega")
            .Concat(Fields(buy, "currentWalkSpeedLevel", "currentSprintSpeedLevel", "currentJumpHeightLevel", "currentSwimSpeedLevel",
                "currentChainsawSpeedLevel", "currentKnightVSpeedLevel", "currentBowDamageLevel"))
            .Concat(Fields(mega, "currentMeleeAndTreeHitStaminaLevel", "currentPlayerStaminaLevel", "currentMaxArrowAmountLevel"))
            .Append(Field(typeof(AimUpgrade), nameof(AimUpgrade.Level)))
            .ToArray();
        _saveId = Field(Find(mod, "PlayerUpgradeStatsPatches"), "postfixSaveID");
        _currentPoints = Field(functions, "currentPoints");
        _pointsUsed = Field(functions, "pointsUsed");
        _bowDamageLabel = Field(Find(mod, "PlayerUpgradeStatsUi"), "BowDamageLvl");
        _displayWarning = Method(buy, "DisplayWarning");
        _knightLevel = Field(buy, "currentKnightVSpeedLevel");
        _hasOriginalSpeeds = Field(main, "hasGottenOriginalValues");
        _updateSpeed = Method(functions, "UpdateSpeed");
        _updateLabels = Method(data, "UpdateDisplayedData");
        _updateUpgradeUi = Method(buy, "UpdateUI");
        _upgradeTypes = Enum.GetValues(_updateUpgradeUi.GetParameters()[0].ParameterType);

        SaveData = Method(data, "SaveData");
        GetData = Method(data, "GetData");
        WriteFile = Method(data, "WriteDynamicJsonObject");
        CreateMenu = Method(Find(mod, "PlayerUpgradeStatsUi"), "Create");
        LoadStats = Method(functions, "LoadStats");
        Quitting = Method(main, "Quitting");
        StickyEffects = new[]
        {
            new StickyEffect(Field(buy, "currentBowDamageLevel"), Method(Find(mod, "Arrows"), "SetBowDamage")),
            new StickyEffect(Field(buy, "currentChainsawSpeedLevel"), Method(Find(mod, "ChainsawMods"), "SetChainSawSpeed")),
            new StickyEffect(Field(mega, "currentMeleeAndTreeHitStaminaLevel"),
                Method(stamina, "SetTreeSwingStamina"), Method(stamina, "SetSetMeleeStamina")),
            new StickyEffect(Field(mega, "currentPlayerStaminaLevel"), Method(stamina, "SetPlayerStamina")),
        };
    }

    public MethodInfo SaveData { get; }

    public MethodInfo GetData { get; }

    public MethodInfo WriteFile { get; }

    public MethodInfo CreateMenu { get; }

    public MethodInfo LoadStats { get; }

    public MethodInfo Quitting { get; }

    public IReadOnlyList<StickyEffect> StickyEffects { get; }

    public uint SaveId
    {
        get => (uint)_saveId.GetValue(null)!;
        set => _saveId.SetValue(null, value);
    }

    public int PointsUsed => (int)_pointsUsed.GetValue(null)!;

    public int CurrentPoints
    {
        get => (int)_currentPoints.GetValue(null)!;
        set => _currentPoints.SetValue(null, value);
    }

    /// <summary>Null until the stats mod has built its menu.</summary>
    public SUiElement? BowDamageLabel => (SUiElement?)_bowDamageLabel.GetValue(null);

    /// <summary>The stats mod's own path, relative to the game folder.</summary>
    public string UpgradeFile => $"PlayerUpgradeStatsData/{SaveId}.json";

    public float KnightVLevel => (float)_knightLevel.GetValue(null)!;

    /// <summary>False until the stats mod has read the player's normal speeds. Updating speeds before that would set them to 0.</summary>
    public bool HasOriginalSpeeds => (bool)_hasOriginalSpeeds.GetValue(null)!;

    /// <summary>Null when the stats mod is not loaded.</summary>
    public static StatsLinks? Resolve()
    {
        Assembly? mod = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "PlayerUpgradeStats");
        return mod == null ? null : new StatsLinks(mod);
    }

    public object[] CaptureState() => _state.Select(f => f.GetValue(null)!).ToArray();

    public void RestoreState(object[] values)
    {
        for (int i = 0; i < _state.Length; i++)
        {
            _state[i].SetValue(null, values[i]);
        }
    }

    /// <summary>All levels and used points to 0. LoadStats works out the available points from the strength level.</summary>
    public void ClearState()
    {
        foreach (FieldInfo field in _state)
        {
            field.SetValue(null, Activator.CreateInstance(field.FieldType));
        }
    }

    public void ApplyAll()
    {
        _updateSpeed.Invoke(null, null);
        // Twice: the stats mod writes the point labels before it works out the points.
        LoadStats.Invoke(null, null);
        LoadStats.Invoke(null, null);
        RefreshMenu();
    }

    public void SpendPoints(int cost)
    {
        CurrentPoints -= cost;
        _pointsUsed.SetValue(null, (int)_pointsUsed.GetValue(null)! + cost);
    }

    /// <summary>LoadStats works the points out from scratch each time, so the extra ones never add up.</summary>
    public void AddFreePoints(int extra)
    {
        CurrentPoints += extra;
        _updateLabels.Invoke(null, null);
        _updateUpgradeUi.Invoke(null, new[] { _upgradeTypes.GetValue(0) });
    }

    public void ShowPurchaseWarning(bool atMaximum) => _displayWarning.Invoke(null, new object[] { atMaximum });

    public void RefreshMenu()
    {
        foreach (object type in _upgradeTypes)
        {
            _updateUpgradeUi.Invoke(null, new[] { type });
        }

        _updateLabels.Invoke(null, null);
        AimUpgrade.RefreshRow();
    }

    private static Type Find(Assembly mod, string name) => mod.GetType(Root + name, throwOnError: true)!;

    private static IEnumerable<FieldInfo> Fields(Type type, params string[] names) => names.Select(n => Field(type, n));

    private static FieldInfo Field(Type type, string name) =>
        type.GetField(name, AnyStatic) ?? throw new MissingFieldException(type.FullName, name);

    private static MethodInfo Method(Type type, string name) =>
        type.GetMethod(name, AnyStatic) ?? throw new MissingMethodException(type.FullName, name);
}
