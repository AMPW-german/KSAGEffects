using Brutal.Numerics;
using Core;
using HarmonyLib;
using KSA;
using RenderCore;
using RenderCore.Animation;
using System.Runtime.CompilerServices;

namespace KSAGEffects;

[HarmonyPatch]
internal static class IvaConditionPoses
{
    private const double DegradedPoseOnset = 0.65;
    private const float StockPoseHalfLife = 0.5f;
    private const double UnfocusedGazeOnset = 0.45;
    private const float RecoveryGazeSeconds = 2f;
    private const float HeadLagHalfLife = 0.18f;
    private static readonly ConditionalWeakTable<CatEyeAnim, GazeState> GazeStates = new();
    private static readonly ConditionalWeakTable<CatEyeAnim, HeadLagState> HeadLagStates = new();

    private sealed class HeadLagState(int head, int neck)
    {
        public readonly int Head = head;
        public readonly int Neck = neck;
        public float3 Offset;
    }

    private sealed class GazeState
    {
        public bool WasUnconscious;
        public float RecoveryRemaining;
        public float TimeUntilShift;
        public float2 Offset;
        public float2 Target;
        public float Weight;
    }

    [ThreadStatic]
    private static IVASeat? _renderingSeat;

    [HarmonyPatch(typeof(IVASeat), nameof(IVASeat.UpdateSeatedRenderable)), HarmonyPrefix]
    private static void EnterSeat(IVASeat __instance, out IVASeat? __state)
    {
        __state = _renderingSeat;
        _renderingSeat = __instance;
    }

    [HarmonyPatch(typeof(IVASeat), nameof(IVASeat.UpdateSeatedRenderable)), HarmonyFinalizer]
    private static void LeaveSeat(IVASeat? __state) => _renderingSeat = __state;

    [HarmonyPatch(typeof(KittenRenderable), "UpdateConditionPose"), HarmonyPostfix]
    private static void BlendGEffectPose(
        KittenRenderable __instance, CatConditionAnim ____catConditionAnim, CatEyeAnim ____catEyeAnim, float dt)
    {
        if (dt <= 0f || _renderingSeat is not { } seat || seat.AssignedKittenHash == KeyHash.Zero)
            return;

        KittenRosterEntryData? kitten = Universe.KittenRoster.Find(seat.AssignedKittenHash);
        if (kitten == null || kitten.Kia || !kitten.AssignedToVehicle ||
            !KSAGEffects.GEffectsInstances.TryGetValue(kitten.Name, out KSAGEffectsLogicInstance? instance) ||
            !instance.PhysiologyEnabled || !KSAGEffects.AreVisualEffectsEnabled(instance.VesselId) ||
            __instance.ConditionRung >= LifeSupportRung.Incapacitated)
        {
            GazeStates.Remove(____catEyeAnim);
            HeadLagStates.Remove(____catEyeAnim);
            return;
        }

        bool unconscious = instance.IsUnconscious;
        double consciousness = instance.ConsciousnessLevel;

        // The stock update already applied damping toward its own targets.
        // Add only the damped target difference, so it remains one smoothing step.
        if (unconscious)
        {
            ____catConditionAnim.UnconsciousWeight += AnimationUtils.DampingExact(0f, 1f, StockPoseHalfLife, dt);
        }
        else if (__instance.ConditionRung != LifeSupportRung.Degraded && consciousness < DegradedPoseOnset)
        {
            float weight = (float)Math.Clamp(1.0 - consciousness / DegradedPoseOnset, 0.0, 1.0);
            ____catConditionAnim.DegradedWeight += AnimationUtils.DampingExact(0f, weight, StockPoseHalfLife, dt);
        }

        UpdateGaze(____catEyeAnim, unconscious, consciousness, ____catConditionAnim.UnconsciousWeight, dt);
        UpdateHeadLag(__instance, ____catEyeAnim, instance, unconscious, consciousness, dt);
    }

    private static void UpdateHeadLag(
        KittenRenderable renderable, CatEyeAnim eyes, KSAGEffectsLogicInstance instance,
        bool unconscious, double consciousness, float dt)
    {
        float weight = unconscious ? 1f : (float)Math.Clamp(1.0 - consciousness / DegradedPoseOnset, 0.0, 1.0);
        if (!HeadLagStates.TryGetValue(eyes, out HeadLagState? state))
        {
            if (weight == 0f ||
                !renderable.TryFindBoneIndex("Head_M", out int head) ||
                !renderable.TryFindBoneIndex("Neck_M", out int neck))
                return;

            state = HeadLagStates.GetValue(eyes, _ => new HeadLagState(head, neck));
        }

        float3 target = HeadLagTarget(instance.LastGx, instance.LastGy, instance.LastGz) * weight;
        state.Offset = new float3(
            AnimationUtils.DampingExact(state.Offset.X, target.X, HeadLagHalfLife, dt),
            AnimationUtils.DampingExact(state.Offset.Y, target.Y, HeadLagHalfLife, dt),
            AnimationUtils.DampingExact(state.Offset.Z, target.Z, HeadLagHalfLife, dt));
        if (weight == 0f && state.Offset.LengthSquared() < 1e-6f)
            HeadLagStates.Remove(eyes);
    }

    private static float3 HeadLagTarget(double gx, double gy, double gz)
    {
        // Apparent seat load is (-Gx, Gy, Gz) after undoing the adapter's Y/Z flips.
        // KSA's model axes are left, up, forward; X/Z tilt, while Y translates the head.
        return new float3(
            (float)Math.Clamp(-gy * 0.045, -0.20, 0.20),
            (float)Math.Clamp(-gz * 0.45, -2.0, 2.0),
            (float)Math.Clamp(-gx * 0.045, -0.20, 0.20));
    }

    [HarmonyPatch(typeof(CatEyeAnim), nameof(CatEyeAnim.UpdateSkeleton)), HarmonyPrefix]
    private static void ApplyHeadLag(CatEyeAnim __instance, Skeleton skeleton)
    {
        if (_renderingSeat == null || !HeadLagStates.TryGetValue(__instance, out HeadLagState? state))
            return;

        float3 pivot = skeleton.WorldTransforms[state.Neck].Translation;
        float3 offset = state.Offset;
        float4x4 head = skeleton.WorldTransforms[state.Head]
            * float4x4.CreateRotationX(offset.Z, pivot)
            * float4x4.CreateRotationZ(-offset.X, pivot)
            * float4x4.CreateTranslation(new float3(0f, offset.Y, 0f));
        skeleton.SetWorldTransform(state.Head, head);
    }

    private static void UpdateGaze(CatEyeAnim eyes, bool unconscious, double consciousness, float eyesClosedWeight, float dt)
    {
        if (!GazeStates.TryGetValue(eyes, out GazeState? gaze))
        {
            if (!unconscious && consciousness >= UnfocusedGazeOnset) return;
            gaze = GazeStates.GetValue(eyes, static _ => new GazeState());
        }

        if (unconscious)
        {
            gaze.WasUnconscious = true;
            gaze.TimeUntilShift = 0f;
            gaze.Offset = float2.Zero;
            gaze.Weight = 0f;
            return;
        }

        gaze.RecoveryRemaining = gaze.WasUnconscious
            ? RecoveryGazeSeconds
            : MathF.Max(0f, gaze.RecoveryRemaining - dt);
        gaze.WasUnconscious = false;
        float impairment = (float)Math.Clamp((UnfocusedGazeOnset - consciousness) / 0.2, 0.0, 1.0);
        float intensity = MathF.Max(impairment, gaze.RecoveryRemaining / RecoveryGazeSeconds);
        if (intensity == 0f)
        {
            GazeStates.Remove(eyes);
            return;
        }

        gaze.TimeUntilShift -= dt;
        if (gaze.TimeUntilShift <= 0f)
        {
            Random random = Random.Shared;
            gaze.Target = new float2(
                0.17f * (2f * random.NextSingle() - 1f),
                0.08f * (2f * random.NextSingle() - 1f));
            gaze.TimeUntilShift = 0.15f + 0.45f * random.NextSingle();
        }
        gaze.Offset = new float2(
            AnimationUtils.DampingExact(gaze.Offset.X, gaze.Target.X, 0.06f, dt),
            AnimationUtils.DampingExact(gaze.Offset.Y, gaze.Target.Y, 0.06f, dt));
        gaze.Weight = intensity * (1f - Math.Clamp(eyesClosedWeight, 0f, 1f));
    }

    [HarmonyPatch(typeof(CatEyeAnim), nameof(CatEyeAnim.UpdateSkeleton)), HarmonyPostfix]
    private static void ApplyUnfocusedGaze(CatEyeAnim __instance, Skeleton skeleton)
    {
        if (_renderingSeat == null ||
            !GazeStates.TryGetValue(__instance, out GazeState? gaze) || gaze.Weight <= 0f)
            return;

        float yaw = gaze.Weight * gaze.Offset.X;
        float pitch = gaze.Weight * gaze.Offset.Y;
        OffsetEye(skeleton, __instance.CharacterAvatar.Core.LeftEyeIndex, yaw, pitch);
        OffsetEye(skeleton, __instance.CharacterAvatar.Core.RightEyeIndex, yaw, pitch);
    }

    private static void OffsetEye(Skeleton skeleton, int index, float yaw, float pitch)
    {
        float4x4 eye = skeleton.WorldTransforms[index];
        float3 pivot = eye.Translation;
        skeleton.SetWorldTransform(index, eye * float4x4.CreateRotationY(yaw, pivot) *
            float4x4.CreateRotationX(pitch, pivot));
    }
}
