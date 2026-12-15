using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxPatternFormingOutcome { None, Formed, InsufficientWax, PressNotCompleted, Invalidated, NotApplicable }

    internal sealed class WaxFormedStamp
    {
        internal Texture2D Heightfield { get; }
        internal uint HeightfieldRevision { get; }
        // X offset, center height, slope, forming radius. Y is the surface, including no collision offset.
        internal Vector4 Plane { get; }

        internal WaxFormedStamp(Texture2D heightfield, float height, float slope, float offset)
        {
            Heightfield = heightfield;
            HeightfieldRevision = heightfield.updateCount;
            Plane = new Vector4(offset, height, slope, WaxStampHeightfield.FormingRadius);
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
        private WaxFormedStamp formedStamp;
        internal WaxFormedStamp FormedStamp => formedStamp != null && formedStamp.Heightfield != null && ActiveStampHead != null
            && formedStamp.Heightfield == ActiveStampHead.Heightfield
            && formedStamp.HeightfieldRevision == formedStamp.Heightfield.updateCount ? formedStamp : null;
        internal WaxPatternFormingResult? PatternFormingResult { get; private set; }
        internal WaxPatternFormingOutcome PatternFormingOutcome { get; private set; }
        internal string FormingInvalidator { get; private set; }
        internal float ParticleVolume => ParticleSpacing * ParticleSpacing * ParticleSpacing;

        internal void InvalidateFormedStamp(string reason = "不明")
        {
            formedStamp = null;
            if (PatternFormingResult.HasValue
                && (PatternFormingOutcome == WaxPatternFormingOutcome.Formed || PatternFormingOutcome == WaxPatternFormingOutcome.InsufficientWax))
            {
                PatternFormingOutcome = WaxPatternFormingOutcome.Invalidated;
                FormingInvalidator = reason;
            }
        }

        private void ResetPatternForming()
        {
            formedStamp = null;
            PatternFormingResult = null;
            PatternFormingOutcome = WaxPatternFormingOutcome.None;
            FormingInvalidator = null;
        }

        internal void InvalidateFormedPose(float slope, float offset)
        {
            if (formedStamp is { } stamp && (stamp.Plane.x != offset || stamp.Plane.z != slope))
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
            const float radius = WaxStampHeightfield.FormingRadius;
            float floor = DomainMin.y;
            float slope = previousStampSlope;
            float offset = previousStampOffset;
            Texture2D texture = ActiveStampHeightfield;
            var pixels = texture.GetPixelData<ushort>(0);
            double sum = 0;
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                Vector2 local = WaxStampHeightfield.TexelCenter(x, z);
                if (local.sqrMagnitude >= radius * radius) continue;
                float top = targetHeight + slope * local.x + pixels[z * size + x] * WaxStampHeightfield.DepthUnit;
                sum += Mathf.Max(0f, top - floor);
            }
            float volume = (float)(sum * WaxStampHeightfield.Pitch * WaxStampHeightfield.Pitch);
            int liquid = 0, retainedSolid = 0;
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
                    var local = new Vector2(particle.x - offset, particle.z);
                    // v1 uses poured wax inside the head footprint as a proxy for pool membership.
                    // The spoon-active path is excluded above. Separated droplets can fall inside this radius.
                    if (thermal.y < 0.5f || local.sqrMagnitude > StampRadius * StampRadius) continue;
                    if (thermal.z <= 0.5f)
                    {
                        liquid++;
                        continue;
                    }
                    if (local.sqrMagnitude >= radius * radius || particle.y < floor) continue;
                    float top = targetHeight + slope * local.x + WaxStampHeightfield.Sample(texture, local);
                    if (particle.y + CollisionRadius <= top) retainedSolid++;
                }
                // The scratch arrays also serve release-contact measurement. Invalidate any previous pose.
                headContactPose = null;
            }

            float credit = Mathf.Min(volume, retainedSolid * ParticleVolume);
            var result = new WaxPatternFormingResult(volume - credit, liquid * ParticleVolume, credit);
            PatternFormingResult = result;
            PatternFormingOutcome = result.Formed ? WaxPatternFormingOutcome.Formed : WaxPatternFormingOutcome.InsufficientWax;
            if (result.Formed) formedStamp = new WaxFormedStamp(texture, targetHeight, slope, offset);
            Debug.Log($"[製品柄の押し切り] {result}{(result.Formed ? "" : " 理由=蝋量不足")}");
        }
    }
}
