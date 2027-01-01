using System.Collections.Concurrent;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using EFT.Animations;
using HarmonyLib;

namespace NoAimSwing;

[BepInPlugin("ciallo.noaimswing", "No Aim Swing", "1.3.0")]
public sealed class Plugin : BasePlugin
{
    public static ConfigEntry<float> AimSwayValue;
    public static ConfigEntry<float> BreathSwayMultiplier;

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
                "Multiplier for crosshair sway while holding breath",
                new AcceptableValueRange<float>(0f, 1f)));

        new Harmony("ciallo.noaimswing").PatchAll(typeof(Plugin).Assembly);
    }
}

[HarmonyPatch(typeof(ProceduralWeaponAnimation), "set_IsAiming")]
internal static class PatchIsAiming
{
    private static void Postfix(ProceduralWeaponAnimation __instance, bool value)
    {
        if (!value || __instance.AimSwayStrength <= 0f)
        {
            return;
        }

        var swayBlender = __instance._aimSwayBlender;
        if (swayBlender != null)
        {
            swayBlender.Value = Plugin.AimSwayValue.Value;
        }
    }
}

[HarmonyPatch(typeof(BreathEffector), nameof(BreathEffector.Process))]
internal static class PatchBreathSway
{
    private static void Prefix(BreathEffector __instance)
    {
        var physical = __instance.Physical;
        bool isHoldingBreath = physical != null && physical.HoldingBreath;
        BreathSwayTracker.Update(__instance.XRandom, isHoldingBreath);
        BreathSwayTracker.Update(__instance.YRandom, isHoldingBreath);
    }
}

[HarmonyPatch(typeof(CW2.Animations.SmoothRandom), nameof(CW2.Animations.SmoothRandom.GetValue))]
internal static class PatchBreathSwayOutput
{
    private static void Postfix(CW2.Animations.SmoothRandom __instance, ref float __result)
    {
        if (BreathSwayTracker.IsHoldingBreath(__instance))
        {
            __result *= Plugin.BreathSwayMultiplier.Value;
        }
    }
}

internal static class BreathSwayTracker
{
    private static readonly ConcurrentDictionary<IntPtr, bool> HoldingBreathSway = new();

    internal static void Update(CW2.Animations.SmoothRandom sway, bool isHoldingBreath)
    {
        if (sway != null)
        {
            HoldingBreathSway[sway.Pointer] = isHoldingBreath;
        }
    }

    internal static bool IsHoldingBreath(CW2.Animations.SmoothRandom sway)
    {
        return sway != null &&
               HoldingBreathSway.TryGetValue(sway.Pointer, out bool isHoldingBreath) &&
               isHoldingBreath;
    }
}


