using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal enum WaxPatternFormingOutcome { None, Formed, InsufficientWax, PressNotCompleted, Invalidated, NotApplicable }

    internal sealed class WaxFormedStamp
    {
        internal Texture2D Heightfield { get; }
        internal Texture2D LocalFill { get; }
        internal uint HeightfieldRevision { get; }
        internal WaxHeadOutline Outline { get; }
        internal float FormingDiameter { get; }
        // X offset (world X), center height, slope, forming radius. Y is the surface, including no collision offset.
        internal Vector4 Plane { get; }
        internal float CenterZ { get; }
        // 押印後に枠を外しても、その時点の壁を越えて肩の体積を移さない。
        internal Vector4 FrameWall { get; }

        internal WaxFormedStamp(Texture2D heightfield, Texture2D localFill, float height, float slope, float offset,
            WaxHeadOutline outline = null, float centerZ = 0f, FrameDescriptor? frame = null)
        {
            Heightfield = heightfield;
            LocalFill = localFill;
            HeightfieldRevision = heightfield.updateCount;
            Outline = outline ?? WaxHeadOutline.DefaultCircle;
            bool defaultCircle = Outline.IsCircle && Mathf.Approximately(Outline.MaxRadius, WaxStampHeightfield.FormingRadius);
            float formingRadius = defaultCircle
                ? WaxStampHeightfield.FormingRadius
                : Mathf.Max(WaxStampHeightfield.FormingRadius, Outline.MaxRadius);
            FormingDiameter = defaultCircle ? WaxStampHeightfield.Diameter : formingRadius * 2f;
            Plane = new Vector4(offset, height, slope, formingRadius);
            CenterZ = centerZ;
            FrameWall = frame?.Wall ?? Vector4.zero;
        }
    }

    internal readonly struct WaxPatternFormingResult
    {
        internal readonly float Required, Supply, SolidCredit;
        internal float Difference => Supply - Required;
        internal float Shortfall => Mathf.Max(0f, -Difference);
        internal bool Formed => Difference >= 0f;

        internal WaxPatternFormingResult(float required, float supply, float solidCredit)
        {
            Required = required;
            Supply = supply;
            SolidCredit = solidCredit;
        }

        public override string ToString() => FormattableString.Invariant(
            $"必要={Required:F2} mm³ 供給={Supply:F2} mm³ 差分={Difference:F2} mm³ 不足={Shortfall:F2} mm³ 固化分={SolidCredit:F2} mm³ 成形={Formed}");
    }

    internal sealed partial class WaxFluidSimulation
    {
        internal const float FormedStampBlendSeconds = 0.35f;
        private double simulationClockSeconds;
        private double? formedStampCreatedAtSeconds;
        private WaxFormedStamp formedStamp;
        internal WaxFormedStamp FormedStamp => formedStamp != null && formedStamp.Heightfield != null && ActiveStampHead != null
            && formedStamp.Heightfield == ActiveStampHead.Heightfield
            && formedStamp.HeightfieldRevision == formedStamp.Heightfield.updateCount ? formedStamp : null;
        internal float FormedStampBlend
        {
            get
            {
                if (FormedStamp == null || !formedStampCreatedAtSeconds.HasValue) return 0f;
                double elapsed = simulationClockSeconds - formedStampCreatedAtSeconds.Value;
                if (elapsed <= 0d) return 0f;
                if (FormedStampBlendSeconds <= 0f || elapsed >= FormedStampBlendSeconds) return 1f;
                float u = Mathf.Clamp01((float)(elapsed / FormedStampBlendSeconds));
                return u * u * (3f - 2f * u);
            }
        }
        internal WaxPatternFormingResult? PatternFormingResult { get; private set; }
        internal WaxPatternFormingOutcome PatternFormingOutcome { get; private set; }
        internal string FormingInvalidator { get; private set; }
        internal float ParticleVolume => ParticleSpacing * ParticleSpacing * ParticleSpacing;

        internal void InvalidateFormedStamp(string reason = "不明")
        {
            if (formedStamp?.LocalFill != null) CoreUtils.Destroy(formedStamp.LocalFill);
            formedStamp = null;
            formedStampCreatedAtSeconds = null;
            if (PatternFormingResult.HasValue
                && (PatternFormingOutcome == WaxPatternFormingOutcome.Formed || PatternFormingOutcome == WaxPatternFormingOutcome.InsufficientWax))
            {
                PatternFormingOutcome = WaxPatternFormingOutcome.Invalidated;
                FormingInvalidator = reason;
            }
        }

        private void ResetPatternForming()
        {
            if (formedStamp?.LocalFill != null) CoreUtils.Destroy(formedStamp.LocalFill);
            formedStamp = null;
            formedStampCreatedAtSeconds = null;
            PatternFormingResult = null;
            PatternFormingOutcome = WaxPatternFormingOutcome.None;
            FormingInvalidator = null;
        }

        internal void InvalidateFormedPose(float slope, float offset)
        {
            float worldOffsetX = workMatCenterXZ.x + offset;
            if (formedStamp is { } stamp && (stamp.Plane.x != worldOffsetX || stamp.CenterZ != workMatCenterXZ.y || stamp.Plane.z != slope))
                InvalidateFormedStamp("姿勢変更");
        }

        internal void RecordSkippedPatternForming(bool notApplicable)
        {
            if (!PatternFormingResult.HasValue)
                PatternFormingOutcome = notApplicable ? WaxPatternFormingOutcome.NotApplicable : WaxPatternFormingOutcome.PressNotCompleted;
        }

        // Call at the ordinary press endpoint, after Step has applied the solid stop height.
        internal void EvaluateProductForming(float targetHeight)
        {
            if (StampMode != WaxStampMode.Product || PatternFormingResult.HasValue || spoonActive
                || DoublePressSource != null || !previousStampActive || wasReleasing || previousStampHeight != targetHeight)
            {
                RecordSkippedPatternForming(StampMode != WaxStampMode.Product || DoublePressSource != null);
                return;
            }

            const int size = WaxStampHeightfield.Size;
            WaxHeadOutline outline = ActiveStampOutline;
            bool defaultCircle = outline.IsCircle && Mathf.Approximately(outline.MaxRadius, WaxStampHeightfield.FormingRadius);
            float formingRadius = defaultCircle
                ? WaxStampHeightfield.FormingRadius
                : Mathf.Max(WaxStampHeightfield.FormingRadius, outline.MaxRadius);
            float formingDiameter = defaultCircle ? WaxStampHeightfield.Diameter : formingRadius * 2f;
            float pitch = formingDiameter / size;
            float floor = activeDomainMin.y;
            float slope = previousStampSlope;
            float offset = workMatCenterXZ.x + previousStampOffset;
            float centerZ = workMatCenterXZ.y;
            Texture2D texture = ActiveStampHeightfield;
            var pixels = texture.GetPixelData<ushort>(0);
            double sum = 0;
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                Vector2 local = new Vector2(x + 0.5f - size * 0.5f, z + 0.5f - size * 0.5f) * pitch;
                float rLimit = outline.Sample(local);
                if (local.sqrMagnitude >= rLimit * rLimit) continue;
                float recess = defaultCircle ? pixels[z * size + x] * WaxStampHeightfield.DepthUnit
                    : WaxStampHeightfield.Sample(texture, local);
                float top = targetHeight + slope * local.x + recess;
                sum += Mathf.Max(0f, top - floor);
            }
            float volume = (float)(sum * pitch * pitch);
            int liquid = 0, retainedSolid = 0;
            // A particle represents a finite horizontal patch. Spread its volume evenly over
            // that patch, then divide each texel's accumulated volume by its area.
            var localHeight = new float[size * size];
            float footprint = ParticleSpacing * 0.75f;
            float footprintSquared = footprint * footprint;
            // Only part of each contacting particle fills the stamped relief locally;
            // the rest stays in the surrounding wax. Sparse columns should not reach full depth alone.
            const float localFillEfficiency = 0.40f;
            float texelArea = pitch * pitch;
            if (Count > 0)
            {
                // One endpoint snapshot. The current stop test returns only a scalar height.
                headContactPositions ??= new Vector4[Capacity];
                using (ThermalReadbackWait.Auto())
                {
                    Positions.GetData(headContactPositions, 0, 0, Count);
                    ThermalState.GetData(thermalReadback, 0, 0, Count);
                }
                for (int i = 0; i < Count; i++)
                {
                    Vector4 particle = headContactPositions[i];
                    Vector4 thermal = thermalReadback[i];
                    var local = new Vector2(particle.x - offset, particle.z - centerZ);
                    float rLimit = outline.Sample(local);
                    // v1 uses poured wax inside the head footprint as a proxy for pool membership.
                    // The spoon-active path is excluded above. Separated droplets can fall inside this radius.
                    if (thermal.y < 0.5f || local.sqrMagnitude > rLimit * rLimit) continue;
                    bool inFormingDisk = local.sqrMagnitude < rLimit * rLimit && particle.y >= floor;
                    float idealTop = 0f;
                    if (inFormingDisk)
                    {
                        idealTop = targetHeight + slope * local.x + WaxStampHeightfield.Sample(texture, local);
                        if (particle.y - CollisionRadius <= idealTop)
                        {
                            int minX = Mathf.Max(0, Mathf.FloorToInt((local.x - footprint) / pitch + size * 0.5f));
                            int maxX = Mathf.Min(size - 1, Mathf.FloorToInt((local.x + footprint) / pitch + size * 0.5f));
                            int minZ = Mathf.Max(0, Mathf.FloorToInt((local.y - footprint) / pitch + size * 0.5f));
                            int maxZ = Mathf.Min(size - 1, Mathf.FloorToInt((local.y + footprint) / pitch + size * 0.5f));
                            float weightSum = 0f;
                            for (int z = minZ; z <= maxZ; z++)
                            for (int x = minX; x <= maxX; x++)
                            {
                                Vector2 center = new Vector2(x + 0.5f - size * 0.5f, z + 0.5f - size * 0.5f) * pitch;
                                float distSq = (center - local).sqrMagnitude;
                                if (distSq < footprintSquared) weightSum += 1f - distSq / footprintSquared;
                            }
                            if (weightSum > 0f)
                            {
                                float scale = localFillEfficiency * ParticleVolume / (weightSum * texelArea);
                                for (int z = minZ; z <= maxZ; z++)
                                for (int x = minX; x <= maxX; x++)
                                {
                                    Vector2 center = new Vector2(x + 0.5f - size * 0.5f, z + 0.5f - size * 0.5f) * pitch;
                                    float distSq = (center - local).sqrMagnitude;
                                    if (distSq < footprintSquared)
                                        localHeight[z * size + x] += scale * (1f - distSq / footprintSquared);
                                }
                            }
                        }
                    }
                    if (thermal.z <= 0.5f)
                    {
                        liquid++;
                        continue;
                    }
                    if (!inFormingDisk) continue;
                    if (particle.y + CollisionRadius <= idealTop) retainedSolid++;
                }
                // The scratch arrays also serve release-contact measurement. Invalidate any previous pose.
                headContactPose = null;
            }

            float credit = Mathf.Min(volume, retainedSolid * ParticleVolume);
            var result = new WaxPatternFormingResult(volume - credit, liquid * ParticleVolume, credit);
            PatternFormingResult = result;
            PatternFormingOutcome = result.Formed ? WaxPatternFormingOutcome.Formed : WaxPatternFormingOutcome.InsufficientWax;
            var fillPixels = new ushort[size * size];
            bool hasFill = false;
            for (int i = 0; i < fillPixels.Length; i++)
            {
                ushort fill = (ushort)Mathf.RoundToInt(Mathf.Clamp01(localHeight[i] / WaxStampHeightfield.DepthRange) * ushort.MaxValue);
                fillPixels[i] = fill;
                if (fill != 0) hasFill = true;
            }
            if (hasFill)
            {
                formedStamp = new WaxFormedStamp(texture,
                    WaxStampHeightfield.CreateTexture(fillPixels, "Formed stamp local fill"), targetHeight, slope, offset,
                    outline, centerZ, PressFrame);
                formedStampCreatedAtSeconds = simulationClockSeconds;
            }
            Debug.Log($"[製品柄の押し切り] {result}{(result.Formed ? "" : " 理由=蝋量不足")}");
        }
    }
}
