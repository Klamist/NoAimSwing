using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using EFT.Animations;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace NoAimSwing;

[BepInPlugin("ciallo.noaimswing", "No Aim OverSwing", "1.4.0")]
public sealed class Plugin : BasePlugin
{
    internal static ConfigEntry<float> AimSwayValue;
    internal static ConfigEntry<float> BreathSwayMultiplier;

    public override void Load()
    {
        AimSwayValue = Config.Bind(
            "General",
            "Aim Overswing Strength",
            0.1f,
            new ConfigDescription(
                "Set the percentage of start-aiming overswing, when weapon has high weight and low ergo",
                new AcceptableValueRange<float>(0f, 1f)));

        BreathSwayMultiplier = Config.Bind(
            "General",
            "Holding Breath Sway Multiplier",
            0.2f,
            new ConfigDescription(
                "Multiplier for sway and hand tremor while holding breath",
                new AcceptableValueRange<float>(0f, 1f)));

        new IsAimingPatch().Enable();
        new BreathEffectorProcessPatch().Enable();
        new BreathProcessorPatch().Enable();
    }
}

internal sealed class IsAimingPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.DeclaredMethod(
                   typeof(ProceduralWeaponAnimation),
                   "set_IsAiming",
                   new[] { typeof(bool) })
               ?? throw new MissingMethodException(
                   typeof(ProceduralWeaponAnimation).FullName,
                   "set_IsAiming(Boolean)");
    }

    [PatchPostfix]
    private static void Postfix(ProceduralWeaponAnimation __instance, bool value)
    {
        if (!value)
            return;

        if (__instance._aimSwayStrength <= 0f)
            return;

        var swayBlender = __instance._aimSwayBlender;
        if (swayBlender == null)
            return;

        swayBlender.Value = Plugin.AimSwayValue.Value;
    }
}

internal sealed class BreathEffectorProcessPatch : ModulePatch
{
    private struct ProcessState
    {
        public BreathEffector PreviousEffector;
        public Spring HandsSpring;
        public Vector3 OriginalForceAccumulator;
        public float PreviousMultiplier;
        public float Multiplier;
        public bool IsHoldingBreath;
    }

    [ThreadStatic]
    private static BreathEffector _activeEffector;

    [ThreadStatic]
    private static float _activeMultiplier;

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.DeclaredMethod(
                   typeof(BreathEffector),
                   nameof(BreathEffector.Process),
                   new[] { typeof(float) })
               ?? throw new MissingMethodException(
                   typeof(BreathEffector).FullName,
                   "Process(Single)");
    }

    [PatchPrefix]
    private static void Prefix(BreathEffector __instance, out ProcessState __state)
    {
        var physical = __instance.Physical;
        var spring = __instance._handsRotationSpring;
        var isHoldingBreath = physical != null && physical.HoldingBreath;
        __state = new ProcessState
        {
            PreviousEffector = _activeEffector,
            HandsSpring = isHoldingBreath ? spring : null,
            OriginalForceAccumulator = isHoldingBreath && spring != null
                ? spring.ForceAccumulator
                : default,
            PreviousMultiplier = _activeMultiplier,
            Multiplier = isHoldingBreath ? Plugin.BreathSwayMultiplier.Value : 1f,
            IsHoldingBreath = isHoldingBreath
        };
        _activeEffector = isHoldingBreath ? __instance : null;
        _activeMultiplier = __state.Multiplier;
    }

    [PatchFinalizer]
    private static Exception Finalizer(
        BreathEffector __instance,
        ProcessState __state,
        Exception __exception)
    {
        if (__state.IsHoldingBreath)
        {
            var spring = __state.HandsSpring;
            if (spring != null)
            {
                var original = __state.OriginalForceAccumulator;
                var current = spring.ForceAccumulator;
                var multiplier = __state.Multiplier;
                spring.ForceAccumulator = new Vector3
                {
                    x = original.x + (current.x - original.x) * multiplier,
                    y = original.y + (current.y - original.y) * multiplier,
                    z = original.z + (current.z - original.z) * multiplier
                };
            }

            __instance._breathIntensity *= __state.Multiplier;
            __instance._shakeIntensity *= __state.Multiplier;
        }

        _activeEffector = __state.PreviousEffector;
        _activeMultiplier = __state.PreviousMultiplier;
        return __exception;
    }

    internal static bool IsProcessingCurrent => _activeEffector != null;
    internal static float ActiveMultiplier => _activeMultiplier;
}

internal sealed class BreathProcessorPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.DeclaredMethod(
                   typeof(AnimValProcessor),
                   nameof(AnimValProcessor.ProcessRaw),
                   new[] { typeof(float), typeof(float) })
               ?? throw new MissingMethodException(
                   typeof(AnimValProcessor).FullName,
                   "ProcessRaw(Single, Single)");
    }

    [PatchPrefix]
    private static void Prefix(ref float intensity)
    {
        if (BreathEffectorProcessPatch.IsProcessingCurrent)
            intensity *= BreathEffectorProcessPatch.ActiveMultiplier;
    }
}
