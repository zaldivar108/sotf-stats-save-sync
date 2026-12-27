using System;
using System.Collections.Generic;
using HarmonyLib;
using RedLoader;
using Sons.Weapon;
using TheForest.Utils;
using UnityEngine;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace StatsSaveSync;

/// <summary>
/// Moves both shoulders so the held weapon sways less. Shots leave along the weapon, so they get steadier too.
/// The game tilts the spine after this runs, so everything is measured against the player's body and not the camera.
/// </summary>
public static class AimSteadier
{
    private static readonly Shoulder Left = new();
    private static readonly Shoulder Right = new();
    private static readonly Dictionary<int, AimFilter> FilterPerWeapon = new();
    private static readonly SwayRange RawSway = new();
    private static readonly SwayRange SteadiedSway = new();
    private static readonly SwayRange DrawnSway = new();
    private static readonly LargestTwitch RawTwitch = new();
    private static readonly LargestTwitch SteadiedTwitch = new();

    /// <summary>An arrow can leave a moment after the bow stops counting as drawn.</summary>
    private const float BowReleaseSeconds = 0.3f;

    private static RangedWeapon? _weapon;
    private static int _aimFrame = -10;
    private static float _releaseUntil;
    private static IntPtr _lookedUpWeapon;
    private static float _nextLookup;
    private static RangedWeaponController? _lookedUpController;
    private static AimFilter _filter = new();
    private static bool _aiming;
    private static bool _failed;
    private static Pose _correction = Pose.Identity;

    public static void Hook(HarmonyLib.Harmony harmony)
    {
        Guard(() =>
        {
            harmony.Patch(AccessTools.Method(typeof(RangedWeapon), nameof(RangedWeapon.LateUpdate)),
                postfix: new HarmonyMethod(typeof(AimSteadier), nameof(AfterWeaponLateUpdate)));
            harmony.Patch(AccessTools.Method(typeof(RangedWeapon), nameof(RangedWeapon.Shoot), Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(AimSteadier), nameof(BeforeShoot)));
        });
    }

    /// <summary>A failure here only stops the steadying. Saving and resetting upgrades keep working.</summary>
    private static void Guard(Action step)
    {
        if (_failed)
        {
            return;
        }

        try
        {
            step();
        }
        catch (Exception ex)
        {
            _failed = true;
            RLog.Error($"[StatsSaveSync] Aim Stability stopped working: {ex}");
            Left.Restore();
            Right.Restore();
        }
    }

    private static void AfterWeaponLateUpdate(RangedWeapon __instance) => Guard(() =>
    {
        if (!__instance._isLocalPlayer || __instance._controlledByAI)
        {
            return;
        }

        RangedWeaponController? controller = ControllerOf(__instance);
        bool drawn = IsDrawn(controller);
        if (drawn || __instance.IsAiming || (controller != null && controller.IsAiming))
        {
            _weapon = __instance;
            _aimFrame = Time.frameCount;
            _releaseUntil = drawn ? Time.time + BowReleaseSeconds : 0f;
        }
    });

    /// <summary>Bows leave their own controller link empty, so it is looked up through the held item.</summary>
    private static RangedWeaponController? ControllerOf(RangedWeapon weapon)
    {
        if (weapon._rangedWeaponController != null)
        {
            return weapon._rangedWeaponController;
        }

        bool sameWeapon = _lookedUpWeapon == weapon.Pointer;
        if (sameWeapon && (_lookedUpController != null || Time.time < _nextLookup))
        {
            return _lookedUpController;
        }

        _lookedUpWeapon = weapon.Pointer;
        _nextLookup = Time.time + 0.25f;
        GameObject? held = LocalPlayer.Inventory?.RightHandItem?.ItemObject;
        _lookedUpController = held == null ? null : held.GetComponentInChildren<RangedWeaponController>(true);
        return _lookedUpController;
    }

    /// <summary>Bows never set IsAiming. A drawn bow is a charging weapon in the middle of its attack.</summary>
    private static bool IsDrawn(RangedWeaponController? controller) =>
        controller != null && controller._isCharging && !controller._isReloading
            && controller._attackState == RangedWeaponController.AttackState.MidAttack;

    public static void OnLateUpdate() => Guard(() =>
    {
        Left.Restore();
        Right.Restore();

        // The weapon's own LateUpdate can run before or after this one, so one frame old still counts.
        Transform? muzzle = _weapon == null || (Time.frameCount - _aimFrame > 1 && Time.time > _releaseUntil)
            ? null
            : Muzzle(_weapon);
        if (muzzle == null)
        {
            StopAiming();
            return;
        }

        if (!_aiming)
        {
            _aiming = true;
            int item = _weapon!._weaponItemId;
            if (!FilterPerWeapon.TryGetValue(item, out AimFilter? known))
            {
                FilterPerWeapon[item] = known = new AimFilter();
            }

            _filter = known;
        }

        Pose body = BodyPose();
        Pose raw = body.Inverse().Times(ToPose(muzzle));
        float reduction = AimRules.Reduction(AimUpgrade.EffectiveLevel);
        _correction = _filter.Correction(raw, reduction, Time.deltaTime);
        if (_filter.Settled)
        {
            RawSway.Add(raw.Rotation);
            SteadiedSway.Add(_correction.Times(raw).Rotation);
            RawTwitch.Add(raw.Rotation);
            SteadiedTwitch.Add(_correction.Times(raw).Rotation);
        }

        if (reduction > 0f)
        {
            Apply(body);
        }
    });

    /// <summary>Runs before the animator, so it sees the pose that was drawn last frame.</summary>
    public static void OnUpdate() => Guard(() =>
    {
        Transform? muzzle = !_aiming || _weapon == null || !_filter.Settled ? null : Muzzle(_weapon);
        if (muzzle != null)
        {
            DrawnSway.Add(ToPose(LocalPlayer.MainCamTr).Inverse().Times(ToPose(muzzle)).Rotation);
        }
    });

    /// <summary>Some shots are fired from the animation, after the animator has replaced the steadied arms.</summary>
    private static void BeforeShoot(RangedWeapon __instance) => Guard(() =>
    {
        if (!__instance._isLocalPlayer || __instance._controlledByAI)
        {
            return;
        }

        bool steadied = _aiming && AimUpgrade.EffectiveLevel > 0f && _weapon != null && __instance.Pointer == _weapon.Pointer;
        if (Config.LogAim.Value)
        {
            RLog.Msg($"[StatsSaveSync] Shot with item {__instance._weaponItemId}, steadied: {steadied}.");
        }

        if (steadied)
        {
            Left.Restore();
            Right.Restore();
            Apply(BodyPose());
        }
    });

    private static void Apply(Pose body)
    {
        Pose move = body.Times(_correction).Times(body.Inverse());
        Left.Move(LocalPlayer.ScriptSetup.leftArm.parent, move);
        Right.Move(LocalPlayer.ScriptSetup.rightArm.parent, move);
    }

    private static void StopAiming()
    {
        if (!_aiming)
        {
            return;
        }

        _aiming = false;
        _weapon = null;
        _filter.Reset();
        if (Config.LogAim.Value && RawSway.Samples > 30)
        {
            RLog.Msg($"[StatsSaveSync] Aim Stability level {AimUpgrade.EffectiveLevel}: sway without it {RawSway}, with it {SteadiedSway}, "
                + $"as drawn {DrawnSway}. "
                + $"Largest twitch: {RawTwitch} without it, {SteadiedTwitch} with it.");
        }

        RawSway.Clear();
        SteadiedSway.Clear();
        DrawnSway.Clear();
        RawTwitch.Clear();
        SteadiedTwitch.Clear();
    }

    private static Transform? Muzzle(RangedWeapon weapon) =>
        weapon._aimTransform != null ? weapon._aimTransform : weapon._projectileTransform;

    /// <summary>The animated body, not LocalPlayer.Transform: the body can trail behind while turning, and that is not sway.</summary>
    private static Pose BodyPose() => ToPose(LocalPlayer.Animator.transform);

    private static Pose ToPose(Transform t)
    {
        Vector3 p = t.position;
        Quaternion r = t.rotation;
        return new Pose(new NVector3(p.x, p.y, p.z), new NQuaternion(r.x, r.y, r.z, r.w));
    }

    /// <summary>
    /// One moved shoulder. The animator may not write every value each frame, so whatever it left alone has to be
    /// put back first. Otherwise the corrections would add up and the arms would drift.
    /// </summary>
    private sealed class Shoulder
    {
        private Transform? _bone;
        private Vector3 _rawPosition, _setPosition;
        private Quaternion _rawRotation, _setRotation;

        public void Move(Transform bone, Pose move)
        {
            _bone = bone;
            _rawPosition = bone.localPosition;
            _rawRotation = bone.localRotation;
            Pose moved = move.Times(ToPose(bone));
            bone.position = new Vector3(moved.Position.X, moved.Position.Y, moved.Position.Z);
            bone.rotation = new Quaternion(moved.Rotation.X, moved.Rotation.Y, moved.Rotation.Z, moved.Rotation.W);
            _setPosition = bone.localPosition;
            _setRotation = bone.localRotation;
        }

        public void Restore()
        {
            if (_bone == null)
            {
                _bone = null;
                return;
            }

            // Exact comparison on purpose: Unity's == treats rotations up to 0.1 degrees apart as equal.
            if (_bone.localPosition.Equals(_setPosition))
            {
                _bone.localPosition = _rawPosition;
            }

            if (_bone.localRotation.Equals(_setRotation))
            {
                _bone.localRotation = _rawRotation;
            }

            _bone = null;
        }
    }

    /// <summary>The largest change of speed between two frames, in degrees. Smooth movement stays near 0. For the log.</summary>
    private sealed class LargestTwitch
    {
        private NVector3 _last, _lastStep;
        private int _samples;
        private float _largest;

        public void Clear()
        {
            _samples = 0;
            _largest = 0f;
        }

        public void Add(NQuaternion rotation)
        {
            NVector3 direction = NVector3.Transform(NVector3.UnitZ, rotation);
            NVector3 step = direction - _last;
            if (_samples >= 2)
            {
                _largest = MathF.Max(_largest, NVector3.Distance(step, _lastStep) * Mathf.Rad2Deg);
            }

            _samples++;
            _last = direction;
            _lastStep = step;
        }

        public override string ToString() => $"{_largest:0.000}";
    }

    /// <summary>How far the weapon's direction moved during one aim, for the log.</summary>
    private sealed class SwayRange
    {
        private float _minYaw, _maxYaw, _minPitch, _maxPitch;

        public int Samples { get; private set; }

        public void Clear()
        {
            Samples = 0;
            _minYaw = _minPitch = float.MaxValue;
            _maxYaw = _maxPitch = float.MinValue;
        }

        public void Add(NQuaternion rotation)
        {
            if (Samples++ == 0)
            {
                Clear();
                Samples = 1;
            }

            NVector3 direction = NVector3.Transform(NVector3.UnitZ, rotation);
            float yaw = MathF.Atan2(direction.X, direction.Z) * Mathf.Rad2Deg;
            float pitch = MathF.Asin(Math.Clamp(direction.Y, -1f, 1f)) * Mathf.Rad2Deg;
            _minYaw = MathF.Min(_minYaw, yaw);
            _maxYaw = MathF.Max(_maxYaw, yaw);
            _minPitch = MathF.Min(_minPitch, pitch);
            _maxPitch = MathF.Max(_maxPitch, pitch);
        }

        public override string ToString() =>
            Samples == 0 ? "not measured" : $"{_maxYaw - _minYaw:0.00} sideways and {_maxPitch - _minPitch:0.00} degrees up and down";
    }
}
