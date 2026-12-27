using System;
using System.Numerics;
using StatsSaveSync;

int failed = 0;

void Check<T>(string name, T expected, T actual)
{
    bool ok = Equals(expected, actual);
    failed += ok ? 0 : 1;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}{(ok ? "" : $": expected {expected}, got {actual}")}");
}

uint Id(string? folder) => SyncLogic.TryParseSaveId(folder, out uint id) ? id : 0;

Check("save ID from a Windows path", 1234567890u, Id(@"C:\Saves\765\SinglePlayer\1234567890"));
Check("save ID from mixed slashes with one at the end", 1122334455u, Id(@"C:\Saves/MultiplayerClient/1122334455/"));
Check("a folder that is not a number is refused", 0u, Id(@"C:\Saves\SinglePlayer"));
Check("no folder is refused", 0u, Id(null));

Check("file is read in the menu", true, SyncLogic.ShouldReadFile(true, false, false, true));
Check("file is read while a save loads, even in the world", true, SyncLogic.ShouldReadFile(true, true, true, true));
Check("unsaved upgrades are not overwritten mid-session", false, SyncLogic.ShouldReadFile(true, false, true, true));
Check("file is read in the world if it wasn't read before", true, SyncLogic.ShouldReadFile(true, false, true, false));
Check("setting off keeps the mod's own reading", true, SyncLogic.ShouldReadFile(false, false, true, true));

Check("old upgrades are cleared before a load", true, SyncLogic.ShouldClearBeforeRead(true, true, true));
Check("a late first read in the world clears nothing", false, SyncLogic.ShouldClearBeforeRead(true, false, true));
Check("setting off clears nothing", false, SyncLogic.ShouldClearBeforeRead(false, false, false));

Check("a purchase alone is not written", false, SyncLogic.ShouldWriteFile(true, false));
Check("a game save is written", true, SyncLogic.ShouldWriteFile(true, true));
Check("setting off writes every purchase", true, SyncLogic.ShouldWriteFile(false, false));

Check("a loaded world keeps its ID when the game reports 0", 7u, SyncLogic.StartingSaveId(0, 7));
Check("the selected ID wins", 8u, SyncLogic.StartingSaveId(8, 7));
Check("a new world has no ID", 0u, SyncLogic.StartingSaveId(0, 0));
Check("quit state goes to the same world", true, SyncLogic.QuitStateBelongsTo(5, 5));
Check("quit state never goes to another world", false, SyncLogic.QuitStateBelongsTo(5, 6));
Check("quit state of a never saved world is kept", true, SyncLogic.QuitStateBelongsTo(0, 6));

Check("many free points can still be saved", 50, SyncLogic.WritablePoints(110));
Check("negative points can still be saved", 0, SyncLogic.WritablePoints(-4));
Check("normal points are saved as they are", 11, SyncLogic.WritablePoints(11));

Check("first level marks the effect", EffectChange.MarkApplied, SyncLogic.NextEffectChange(1f, false));
Check("back to 0 undoes the effect", EffectChange.Undo, SyncLogic.NextEffectChange(0f, true));
Check("never upgraded is left alone", EffectChange.None, SyncLogic.NextEffectChange(0f, false));

Check("switched on, a level counts in full", 3f, SyncLogic.EffectiveLevel(3f, true));
Check("switched off, a level counts as 0", 0f, SyncLogic.EffectiveLevel(3f, false));
Check("switched off, the undo value still gets through", float.Epsilon, SyncLogic.EffectiveLevel(float.Epsilon, false));
Check("switching off undoes an active effect", EffectChange.Undo, SyncLogic.NextEffectChange(SyncLogic.EffectiveLevel(3f, false), true));
Check("switching on again brings it back", EffectChange.MarkApplied, SyncLogic.NextEffectChange(SyncLogic.EffectiveLevel(3f, true), false));

Check("the first look at a world always updates", true, SyncLogic.StrengthNeedsUpdate(12, 12, false));
Check("a new world at strength 1 drops the last world's 15", true, SyncLogic.StrengthNeedsUpdate(1, 15, true));
Check("an unchanged strength level updates nothing", false, SyncLogic.StrengthNeedsUpdate(12, 12, true));
Check("a strength level of 0 is not loaded yet", false, SyncLogic.StrengthNeedsUpdate(0, 15, false));
Check("special points are hidden at level 9", false, SyncLogic.HasSpecialPoints(9));
Check("special points are shown at level 10", true, SyncLogic.HasSpecialPoints(10));

Check("levels 1 and 2 cost 2 points", (2, 2), (AimRules.Cost(0), AimRules.Cost(1)));
Check("levels 3 to 5 cost 4 points", (4, 4), (AimRules.Cost(2), AimRules.Cost(4)));
Check("level 5 removes 75 percent", 75, (int)MathF.Round(AimRules.Reduction(5) * 100));
Check("old upgrade file has level 0", 0f, AimRules.ParseLevel("""{"WorldID":1,"pointsUsed":10}"""));
Check("level is read back", 3f, AimRules.ParseLevel("""{"aimStabilityLevel":3}"""));
Check("an impossible level is capped", 5f, AimRules.ParseLevel("""{"aimStabilityLevel":99}"""));

Pose Sway(float t, float degrees) => new(
    new Vector3(0.2f + 0.008f * MathF.Sin(t * 1.7f), 1.5f, 0.4f),
    Quaternion.CreateFromYawPitchRoll(0.3f + degrees * MathF.PI / 180f * MathF.Sin(t * 1.7f), 0.1f, 0f));

// Range of the weapon's yaw in degrees over the last 8 of 20 seconds at 60 frames per second.
float YawRange(float reduction, float degrees)
{
    var filter = new AimFilter();
    float min = float.MaxValue, max = float.MinValue;
    for (int frame = 0; frame < 1200; frame++)
    {
        Pose raw = Sway(frame / 60f, degrees);
        Vector3 aim = Vector3.Transform(Vector3.UnitZ, filter.Correction(raw, reduction, 1 / 60f).Times(raw).Rotation);
        if (frame < 720) continue;
        float yaw = MathF.Atan2(aim.X, aim.Z) * 180f / MathF.PI;
        min = MathF.Min(min, yaw);
        max = MathF.Max(max, yaw);
    }

    return max - min;
}

float untouched = YawRange(0f, 0.4f), steadied = YawRange(0.75f, 0.4f);
Console.WriteLine($"     sway {untouched:0.000} becomes {steadied:0.000} degrees at level 5");
Check("level 0 changes nothing", true, MathF.Abs(untouched - 0.8f) < 0.01f);
Check("level 5 removes most of the sway", true, steadied < untouched * 0.4f);

// Largest frame-to-frame jump in the aim direction while the gun swings further than normal sway, as when walking or turning.
(float Raw, float Steadied) LargestJump()
{
    var filter = new AimFilter();
    Vector3 lastRaw = default, lastAim = default;
    float rawJump = 0f, aimJump = 0f;
    for (int frame = 0; frame < 1200; frame++)
    {
        Pose raw = Sway(frame / 60f, 5f);
        Vector3 rawAim = Vector3.Transform(Vector3.UnitZ, raw.Rotation);
        Vector3 aim = Vector3.Transform(Vector3.UnitZ, filter.Correction(raw, 0.75f, 1 / 60f).Times(raw).Rotation);
        if (frame > 60)
        {
            rawJump = MathF.Max(rawJump, Vector3.Distance(rawAim, lastRaw) * 180f / MathF.PI);
            aimJump = MathF.Max(aimJump, Vector3.Distance(aim, lastAim) * 180f / MathF.PI);
        }

        lastRaw = rawAim;
        lastAim = aim;
    }

    return (rawJump, aimJump);
}

var jump = LargestJump();
Console.WriteLine($"     largest jump per frame: {jump.Raw:0.000} without steadying, {jump.Steadied:0.000} with it");
Check("steadying never adds a twitch", true, jump.Steadied <= jump.Raw * 1.05f);

var recoil = new AimFilter();
for (int frame = 0; frame < 300; frame++) recoil.Correction(Sway(frame / 60f, 0.4f), 0.75f, 1 / 60f);
Pose kick = new(new Vector3(0.2f, 1.6f, 0.4f), Quaternion.CreateFromYawPitchRoll(0.3f, -0.15f, 0f));
Pose move = Pose.Identity;
for (int frame = 0; frame < 6; frame++) move = recoil.Correction(kick, 0.75f, 1 / 60f);
Check("a 14 degree kick is held back by about 1 degree at most", true, Pose.DegreesBetween(move.Rotation, Quaternion.Identity) < 1.2f);

// Aim, fire, recover: how far the weapon sits from its raw middle half a second after the kick.
var shooter = new AimFilter();
Pose rest = Sway(0f, 0f);
for (int frame = 0; frame < 300; frame++) shooter.Correction(rest, 0.75f, 1 / 60f);
for (int frame = 0; frame < 18; frame++) shooter.Correction(kick, 0.75f, 1 / 60f);
Pose after = Pose.Identity;
for (int frame = 0; frame < 30; frame++) after = shooter.Correction(rest, 0.75f, 1 / 60f);
float leftOver = Pose.DegreesBetween(after.Rotation, Quaternion.Identity);
Console.WriteLine($"     {leftOver:0.000} degrees off after a shot");
Check("a shot does not leave the gun pointing off", true, leftOver < 0.1f);

// Second aim with the same weapon: 0.4 s of raising it, then sway from the first second on.
var again = new AimFilter();
Pose lowered = new(new Vector3(0.3f, 1.1f, 0.2f), Quaternion.CreateFromYawPitchRoll(0.3f, 0.9f, 0f));
for (int frame = 0; frame < 600; frame++) again.Correction(Sway(frame / 60f, 0.4f), 0.75f, 1 / 60f);
again.Reset();
float low = float.MaxValue, high = float.MinValue;
for (int frame = 0; frame < 300; frame++)
{
    Pose raw = frame < 24 ? lowered : Sway(frame / 60f, 0.4f);
    Vector3 aim = Vector3.Transform(Vector3.UnitZ, again.Correction(raw, 0.75f, 1 / 60f).Times(raw).Rotation);
    if (frame < 60) continue;
    float yaw = MathF.Atan2(aim.X, aim.Z) * 180f / MathF.PI;
    low = MathF.Min(low, yaw);
    high = MathF.Max(high, yaw);
}

Console.WriteLine($"     second aim: {high - low:0.000} degrees of sway left from 0.800");
Check("the second aim is steady from the start", true, high - low < 0.8f * 0.4f);

var paused = new AimFilter();
Pose still = paused.Correction(Sway(0, 0.4f), 0.75f, 0f);
Check("a paused game gives no broken numbers", true, float.IsFinite(still.Position.X) && float.IsFinite(still.Rotation.W));

Console.WriteLine(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;
