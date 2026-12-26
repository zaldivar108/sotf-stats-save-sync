using System;
using System.Numerics;
using System.Text.Json;

namespace StatsSaveSync;

/// <summary>Price and strength of the Aim Stability upgrade, and its place in the stats mod's upgrade file.</summary>
public static class AimRules
{
    public const int MaxLevel = 5;
    public const float ReductionPerLevel = 0.15f;
    public const string JsonKey = "aimStabilityLevel";

    /// <summary>Same prices as the stats mod's own upgrades: 2 points for the first two levels, then 4.</summary>
    public static int Cost(int currentLevel) => currentLevel + 1 > 2 ? 4 : 2;

    public static float Reduction(float level) => Math.Clamp(level, 0f, MaxLevel) * ReductionPerLevel;

    /// <summary>0 for files written before this upgrade existed.</summary>
    public static float ParseLevel(string json)
    {
        using JsonDocument file = JsonDocument.Parse(json);
        return file.RootElement.TryGetProperty(JsonKey, out JsonElement level) && level.TryGetInt32(out int value)
            ? Math.Clamp(value, 0, MaxLevel)
            : 0f;
    }
}

public readonly record struct Pose(Vector3 Position, Quaternion Rotation)
{
    public static readonly Pose Identity = new(Vector3.Zero, Quaternion.Identity);

    /// <summary>This pose applied to a child pose.</summary>
    public Pose Times(Pose child) =>
        new(Position + Vector3.Transform(child.Position, Rotation), Quaternion.Normalize(Rotation * child.Rotation));

    public Pose Inverse()
    {
        Quaternion back = Quaternion.Inverse(Rotation);
        return new Pose(Vector3.Transform(-Position, back), back);
    }

    public static float DegreesBetween(Quaternion a, Quaternion b) =>
        2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0f, 1f)) * 180f / MathF.PI;
}

/// <summary>
/// Pulls the weapon toward its own average pose. The pull levels off as the weapon moves further away, so recoil,
/// reloading and walking pass through with a small constant offset. The average ignores short trips such as recoil, and is
/// kept between aims, so use one filter per weapon. There is no on/off limit, because crossing one is felt as a twitch.
/// </summary>
public sealed class AimFilter
{
    /// <summary>Distances where the pull levels off. Measured pistol sway stays well inside: 0.5 degrees and 1 cm from its middle.</summary>
    private const float SoftDegrees = 1.5f;
    private const float SoftDistance = 0.025f;
    private const float AverageSeconds = 6f;
    private const float SettledSeconds = 1f;
    private const float AwaySeconds = 0.7f;
    private const float RelearnFrom = 0.5f;
    private const float CatchUpPerSecond = 4f;
    private const float MaxCatchUpPerSecond = 20f;

    private Pose _average;
    private bool _started;
    private float _averagedFor;
    private float _awayFor;

    /// <summary>The weapon rests near its known pose, so what still moves is sway.</summary>
    public bool Settled => _started && _awayFor <= 0f && _averagedFor >= SettledSeconds;

    /// <summary>Call when aiming ends. The learned pose stays for the next aim.</summary>
    public void Reset() => _awayFor = 0f;

    /// <summary>Returns the movement that takes the raw weapon pose to the steadied one.</summary>
    public Pose Correction(Pose raw, float reduction, float deltaTime)
    {
        if (!_started)
        {
            _average = raw;
            _averagedFor = 0f;
            _started = true;
        }

        Learn(raw, DistanceFromAverage(raw), deltaTime);

        float distance = DistanceFromAverage(raw);
        float pull = distance < 0.001f ? 1f : MathF.Tanh(distance) / distance;
        return Blend(raw, _average, reduction * pull).Times(raw.Inverse());
    }

    private void Learn(Pose raw, float distance, float deltaTime)
    {
        _awayFor = distance > 1f ? _awayFor + deltaTime : 0f;
        if (_awayFor > 0f && _awayFor < AwaySeconds)
        {
            return;
        }

        // Away for longer: the weapon is held differently now, so the pose has to be learned again.
        _averagedFor = _awayFor > 0f ? RelearnFrom : _averagedFor + deltaTime;
        _average = Blend(_average, raw, Math.Clamp(deltaTime * FollowRate(distance), 0f, 1f));
    }

    /// <summary>1 is where the pull starts to level off.</summary>
    private float DistanceFromAverage(Pose raw) => MathF.Max(
        Pose.DegreesBetween(raw.Rotation, _average.Rotation) / SoftDegrees,
        Vector3.Distance(raw.Position, _average.Position) / SoftDistance);

    /// <summary>A plain average at first, then a slow one. It catches up faster the further the weapon really moved.</summary>
    private float FollowRate(float distance)
    {
        float beyond = MathF.Max(0f, distance - 1f);
        float slow = 1f / Math.Clamp(_averagedFor, 0.001f, AverageSeconds);
        return MathF.Max(slow, MathF.Min(CatchUpPerSecond * beyond * beyond, MaxCatchUpPerSecond));
    }

    private static Pose Blend(Pose a, Pose b, float share) =>
        new(Vector3.Lerp(a.Position, b.Position, share), Quaternion.Normalize(Quaternion.Slerp(a.Rotation, b.Rotation, share)));
}
