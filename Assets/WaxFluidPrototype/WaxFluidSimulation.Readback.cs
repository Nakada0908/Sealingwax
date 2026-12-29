using System.Collections.Generic;
using System.Globalization;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // Asynchronous display samples and synchronous verification reads; preserve snapshot/version handling.
    internal sealed partial class WaxFluidSimulation
    {
        private static readonly ProfilerMarker ThermalReadbackWait = new("Wax fluid: sync readback (temperature)");
        private static readonly ProfilerMarker PourReadbackWait = new("Wax fluid: sync readback (poured count)");
        private static readonly ProfilerMarker ColorReadbackWait = new("Wax fluid: sync readback (color totals)");
        private ComputeBuffer groundedPoolFlag;
        private int findGroundedPool;
        private readonly uint[] groundedPoolFlagReadback = new uint[1];
        private AsyncGPUReadbackRequest groundedPoolReadbackRequest;
        private bool groundedPoolReadbackPending;
        private (int version, double clock) groundedPoolReadbackState;
        private (int version, double clock, bool grounded)? groundedPoolGateSample;
        // FindSolidStampHeight rounds up to a 0.1 mm bin. Allow for float roundoff as well.
        private const float SolidStampProjectionClearance = SolidStampZoneDepth - 0.1001f;
        private const float MaxSolidStampHoldSampleAge = 4 * StepSeconds;
        private AsyncGPUReadbackRequest solidStampHeightRequest;
        private bool solidStampHeightPending;
        private (double clock, float appliedHeight)? solidStampHeightSubmission;
        private (double clock, float appliedHeight, float limit)? solidStampSample;
        private (int version, int count, int mountedCount) solidStampReadbackState;
        private AsyncGPUReadbackRequest headContactReadbackRequest;
        private Vector4[] headContactPositions;
        private bool positionsReadbackRequested;
        private bool thermalPositionsValid;
        private readonly WaxKindAggregation kindAggregation = new();
        private (float height, float slope, float offset, float width)? headContactReadbackPose;
        private (float height, float slope, float offset, float width)? headContactPose;
        private int headContactVersion;

        private (float height, float slope, float offset, float width)? CurrentHeadContactPose =>
            previousStampActive && !wasReleasing
                ? (previousStampHeight, previousStampSlope, previousStampOffset, GrooveWidth) : null;

        private bool HasHeadContactSample => headContactVersion == stateVersion && thermalSummaryCount == Count
            && headContactPose.HasValue && headContactPose == CurrentHeadContactPose;
        internal int HeadContactCount { get; private set; }
        internal int HeadContactSolidCount { get; private set; }
        internal int HeadFootprintCount { get; private set; }
        internal int HeadFootprintSolidCount { get; private set; }
        // Informational only since item 130: every particle under the head is solid.
        // Lifting itself is never gated on this (the release guide may accept 98%).
        internal bool CanLiftHead => Count > 0 && HasHeadContactSample
            && HeadFootprintSolidCount == HeadFootprintCount;
        internal float? HeadContactSolidFraction => HasHeadContactSample && HeadContactCount > 0
            ? HeadContactSolidCount / (float)HeadContactCount : null;

        // Positions and thermal state are float4 buffers with spare double-press capacity.
        // Use the submitted count for both the transfer and the copy, even during emission.
        private static AsyncGPUReadbackRequest RequestParticleVectors(ComputeBuffer buffer, int count)
            => AsyncGPUReadback.Request(buffer, count * 4 * sizeof(float), 0);

        private static void CopyParticleVectors(AsyncGPUReadbackRequest request, Vector4[] destination, int count)
            => NativeArray<Vector4>.Copy(request.GetData<Vector4>(), destination, count);

        private bool CanSampleGroundedPool => !spoonActive && HasPouredInitialState && Count > 0;

        internal bool HasGroundedPouredPool => CanSampleGroundedPool
            && groundedPoolGateSample is { } sample && sample.version == stateVersion && sample.grounded;

        // The display gate only needs the existence of a floor-connected particle.
        // Poll once per frame, keeping one request in flight and discarding pre-reset samples.
        internal void UpdateGroundedPoolGate(bool sampleNeeded)
        {
            if (groundedPoolReadbackPending)
            {
                if (!groundedPoolReadbackRequest.done) return;
                groundedPoolReadbackPending = false;
                if (groundedPoolReadbackState.version == stateVersion
                    && (groundedPoolGateSample is not { } latest || latest.version != stateVersion
                        || latest.clock < groundedPoolReadbackState.clock))
                {
                    if (groundedPoolReadbackRequest.hasError)
                    {
                        if (sampleNeeded) ReadGroundedPoolGate();
                    }
                    else
                        groundedPoolGateSample = (stateVersion, groundedPoolReadbackState.clock,
                            groundedPoolReadbackRequest.GetData<uint>()[0] != 0);
                }
            }
            if (!sampleNeeded || !CanSampleGroundedPool) return;
            if (groundedPoolGateSample is { } sample && sample.version == stateVersion
                && sample.clock == simulationClockSeconds) return;

            if (SystemInfo.supportsAsyncGPUReadback)
            {
                solver.Dispatch(findGroundedPool, 1, 1, 1);
                groundedPoolReadbackState = (stateVersion, simulationClockSeconds);
                groundedPoolReadbackRequest = AsyncGPUReadback.Request(groundedPoolFlag);
                groundedPoolReadbackPending = true;
            }
            else ReadGroundedPoolGate();
        }

        // For immediate verification and platforms without asynchronous readback: one uint.
        internal void ReadGroundedPoolGate()
        {
            if (!CanSampleGroundedPool) return;
            solver.Dispatch(findGroundedPool, 1, 1, 1);
            groundedPoolFlag.GetData(groundedPoolFlagReadback);
            groundedPoolGateSample = (stateVersion, simulationClockSeconds, groundedPoolFlagReadback[0] != 0);
        }

        private void InvalidateSolidStampSample()
        {
            solidStampSample = null;
            solidStampHeightSubmission = null;
        }

        private void UpdateSolidStampReadbackState(bool continuousPress)
        {
            var state = (stateVersion, Count, MountedPartCount);
            if (!continuousPress || state != solidStampReadbackState) InvalidateSolidStampSample();
            solidStampReadbackState = state;
        }

        private void PollSolidStampHeight()
        {
            if (!solidStampHeightPending || !solidStampHeightRequest.done) return;
            solidStampHeightPending = false;
            var submission = solidStampHeightSubmission;
            solidStampHeightSubmission = null;
            // An exact read at contact may have superseded a request still in flight.
            if (submission is not { } sent || (solidStampSample is { } latest && sent.clock <= latest.clock)) return;
            if (solidStampHeightRequest.hasError) solidStampSample = null;
            else solidStampSample = (sent.clock, sent.appliedHeight, solidStampHeightRequest.GetData<float>()[0]);
        }

        private float ReadSolidStampHeight()
        {
            using (StampHeightWait.Auto()) solidStampHeight.GetData(solidStampReadback);
            return solidStampReadback[0];
        }

        private float ResolveSolidStampHeight(float candidate, float slope)
        {
            solver.Dispatch(findSolidStampHeight, 1, 1, 1);
            PollSolidStampHeight();
            bool supportsAsync = SystemInfo.supportsAsyncGPUReadback;
            if (supportsAsync && solidStampSample is { } sample)
            {
                float age = (float)(simulationClockSeconds - sample.clock);
                float descentSpeed = Mathf.Max(0f, previousStampHeight - candidate) / StepSeconds;
                float sweptHeight = Mathf.Max(sample.appliedHeight, candidate + descentSpeed * age);

                // At the same footprint, stationary solids already contributed to the sample.
                // Since then, moving and newly frozen particles come from positions projected
                // under the highest intervening face, or up to the tray floor at the low edge.
                float floorLimit = DomainMin.y + 2f * CollisionRadius
                    + Mathf.Abs(slope) * (ActiveStampOutline.MaxRadius + CollisionRadius) - SolidStampProjectionClearance;
                float possibleStop = Mathf.Max(sample.limit,
                    Mathf.Max(floorLimit, sweptHeight - SolidStampProjectionClearance));
                bool clearToDescend = candidate >= possibleStop;
                // Keep a confirmed stop briefly while the next result is in flight. Solids
                // can lose support, so refresh promptly even when the head stays at one height.
                bool holdingConfirmedStop = candidate < sample.limit && previousStampHeight == sample.limit
                    && Mathf.Max(floorLimit, sample.appliedHeight - SolidStampProjectionClearance) <= sample.limit
                    && age <= MaxSolidStampHoldSampleAge;
                if (clearToDescend || holdingConfirmedStop)
                {
                    float height = Mathf.Max(candidate, sample.limit);
                    if (!solidStampHeightPending)
                    {
                        solidStampHeightRequest = AsyncGPUReadback.Request(solidStampHeight);
                        solidStampHeightSubmission = (simulationClockSeconds, height);
                        solidStampHeightPending = true;
                    }
                    solidStampReadback[0] = sample.limit;
                    return height;
                }
            }

            // Resolve uncertain contact at the original histogram height, including at target gap.
            float limit = ReadSolidStampHeight();
            float exactHeight = Mathf.Max(candidate, limit);
            if (supportsAsync) solidStampSample = (simulationClockSeconds, exactHeight, limit);
            return exactHeight;
        }

        // Like color totals, sample the active prefix without synchronizing the running GPU each frame.
        internal void UpdateThermalSummary(bool measureHeadContact = false)
        {
            if (thermalReadbackPending)
            {
                if (!baseReadbackRequest.done || (thermalReadbackCount > 0 && !thermalReadbackRequest.done)
                    || (positionsReadbackRequested && !headContactReadbackRequest.done))
                    return;
                if (thermalReadbackVersion == stateVersion)
                {
                    if (baseReadbackRequest.hasError || (thermalReadbackCount > 0 && thermalReadbackRequest.hasError)
                        || (positionsReadbackRequested && headContactReadbackRequest.hasError))
                    {
                        ReadThermalSummary(measureHeadContact);
                    }
                    else
                    {
                        baseRiseReadback[0] = baseReadbackRequest.GetData<float>()[0];
                        if (thermalReadbackCount > 0)
                            CopyParticleVectors(thermalReadbackRequest, thermalReadback, thermalReadbackCount);
                        thermalPositionsValid = positionsReadbackRequested;
                        if (positionsReadbackRequested)
                            CopyParticleVectors(headContactReadbackRequest, headContactPositions, thermalReadbackCount);
                        SummarizeThermalState(thermalReadbackCount);
                        headContactPose = null;
                        if (measureHeadContact && headContactReadbackPose.HasValue
                            && headContactReadbackPose == CurrentHeadContactPose)
                        {
                            SummarizeHeadContact(thermalReadbackCount, headContactReadbackPose.Value);
                        }
                    }
                }
                thermalReadbackPending = false;
                positionsReadbackRequested = false;
            }
            // 仮の表示更新間隔 (秒)。リセット前の要求は stateVersion で破棄する。
            if (Time.unscaledTime < nextThermalReadbackTime) return;
            nextThermalReadbackTime = Time.unscaledTime + SummaryReadbackInterval;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                thermalReadbackCount = Count;
                thermalReadbackVersion = stateVersion;
                baseReadbackRequest = AsyncGPUReadback.Request(baseTemperatureRise);
                if (Count > 0) thermalReadbackRequest = RequestParticleVectors(ThermalState, thermalReadbackCount);
                headContactReadbackPose = Count > 0 && measureHeadContact ? CurrentHeadContactPose : null;
                positionsReadbackRequested = Count > 0 && (headContactReadbackPose.HasValue || ActiveMouldCavity != null);
                if (positionsReadbackRequested)
                {
                    // Queue the pose, positions and phase data at the same solver step.
                    headContactPositions ??= new Vector4[Capacity];
                    headContactReadbackRequest = RequestParticleVectors(Positions, thermalReadbackCount);
                }
                thermalReadbackPending = true;
            }
            else
            {
                ReadThermalSummary(measureHeadContact);
            }
        }

        internal void ReadThermalSummary(bool measureHeadContact = false)
        {
            ReadThermalState(measureHeadContact);
            SummarizeThermalState(Count);
        }

        // Call immediately after a synchronous thermal summary, before stepping the solver again.
        internal void ReadParticleSnapshot(Vector4[] positions, Vector4[] thermal)
        {
            if (Count == 0) return;
            Positions.GetData(positions, 0, 0, Count);
            System.Array.Copy(thermalReadback, thermal, Count);
        }

        internal Dictionary<WaxKind, int> ReadKindCounts()
        {
            var counts = new Dictionary<WaxKind, int>();
            for (int i = 0; i < Count; i++)
            {
                uint kindId = particleKinds[i];
                if (!WaxKindAggregation.IsValidKind(kindId)) continue;
                var kind = (WaxKind)kindId;
                counts.TryGetValue(kind, out int count);
                counts[kind] = count + 1;
            }
            return counts;
        }

#if UNITY_EDITOR
        internal void ReadParticleKinds(uint[] kinds)
        {
            particleKindsBuffer.GetData(kinds, 0, 0, Count);
        }
#endif

        // For trial snapshots and diagnostics only. Solver steps read the GPU buffer directly.
        internal float ReadBaseTemperature()
        {
            thermalReadbackVersion = -1;
            baseTemperatureRise.GetData(baseRiseReadback);
            return BaseTemperature;
        }

        private void ReadThermalState(bool measureHeadContact)
        {
            ReadBaseTemperature();
            headContactPose = null;
            thermalPositionsValid = false;
            if (Count > 0)
            {
                using var scope = ThermalReadbackWait.Auto();
                ThermalState.GetData(thermalReadback, 0, 0, Count);
                var pose = measureHeadContact ? CurrentHeadContactPose : null;
                bool readPositions = pose.HasValue || ActiveMouldCavity != null;
                if (readPositions)
                {
                    headContactPositions ??= new Vector4[Capacity];
                    Positions.GetData(headContactPositions, 0, 0, Count);
                    thermalPositionsValid = true;
                    if (pose.HasValue)
                        SummarizeHeadContact(Count, pose.Value);
                }
            }
        }

        private bool IsParticleLiquid(int index, Vector4 thermal)
        {
            // UpdateTemperature は装着パーツを固体に固定し、台の外では相を更新しない。
            if (index < MountedPartCount) return false;
            bool wasLiquid = thermal.z <= 0.5f;
            return thermal.y < 0f ? wasLiquid
                : WaxKindAggregation.IsLiquid(particleKinds[index], thermal.x, wasLiquid);
        }

        private void SummarizeHeadContact(int count, (float height, float slope, float offset, float width) pose)
        {
            headContactPose = pose;
            headContactVersion = stateVersion;
            HeadContactCount = HeadContactSolidCount = 0;
            HeadFootprintCount = HeadFootprintSolidCount = 0;
            WaxHeadOutline outline = ActiveStampOutline;
            float circleRadiusSquared = outline.MaxRadius * outline.MaxRadius;
            float collisionRadius = CollisionRadius;
            float spacing = ParticleSpacing;
            float halfWidth = pose.width * 0.5f;
            bool usesPatternStamp = UsesPatternStamp;
            NativeArray<ushort> heightfieldPixels = usesPatternStamp ? ActiveStampHeightfield.GetPixelData<ushort>(0) : default;
            float centerX = workMatCenterXZ.x + pose.offset;
            float centerZ = workMatCenterXZ.y;
            for (int i = 0; i < count; i++)
            {
                Vector4 position = headContactPositions[i];
                float x = position.x - centerX;
                float z = position.z - centerZ;
                float rSq = x * x + z * z;
                if (outline.IsCircle)
                {
                    if (!(rSq < circleRadiusSquared)) continue;
                }
                else
                {
                    float rLimit = outline.Sample(new Vector2(x, z));
                    if (!(rSq < rLimit * rLimit)) continue;
                }
                if (!WaxKindAggregation.IsValidKind(particleKinds[i])) continue;
                Vector4 thermal = thermalReadback[i];
                bool solid = !IsParticleLiquid(i, thermal);
                HeadFootprintCount++;
                if (solid && thermal.x <= WaxThermalModel.SolidificationTemperature((WaxKind)particleKinds[i]))
                    HeadFootprintSolidCount++;

                float depth = usesPatternStamp
                    ? SampleHeightfield(heightfieldPixels, x, z)
                    : Mathf.Abs(x) < halfWidth ? GrooveDepth : 0f;
                float ceiling = pose.height + pose.slope * x - collisionRadius + depth;
                if (!(Mathf.Abs(ceiling - position.y) < spacing)) continue;
                HeadContactCount++;
                if (solid) HeadContactSolidCount++;
            }
        }

        private static float SampleHeightfield(NativeArray<ushort> pixels, float localX, float localZ)
        {
            // Matches WaxStampHeightfield.Sample for points already verified inside StampRadius.
            const int size = WaxStampHeightfield.Size;
            Vector2 texel = (new Vector2(localX, localZ) / WaxStampHeightfield.Diameter + Vector2.one * 0.5f) * size
                - Vector2.one * 0.5f;
            int x = Mathf.FloorToInt(texel.x);
            int z = Mathf.FloorToInt(texel.y);
            int x0 = Mathf.Clamp(x, 0, size - 1);
            int x1 = Mathf.Clamp(x + 1, 0, size - 1);
            int row0 = Mathf.Clamp(z, 0, size - 1) * size;
            int row1 = Mathf.Clamp(z + 1, 0, size - 1) * size;
            float bottom = Mathf.Lerp(pixels[row0 + x0], pixels[row0 + x1], texel.x - x);
            float top = Mathf.Lerp(pixels[row1 + x0], pixels[row1 + x1], texel.x - x);
            return Mathf.Lerp(bottom, top, texel.y - z) * WaxStampHeightfield.DepthUnit;
        }

        private void SummarizeThermalState(int count)
        {
            thermalSummaryCount = count;
            double temperature = 0;
            double coefficient = 0;
            double poured = 0;
            ThermalPouredCount = 0;
            SpoonLiquidCount = MouldSolidCount = 0;
            var cavity = ActiveMouldCavity;
            bool sampleCavity = cavity != null && thermalPositionsValid;
            if (sampleCavity) MouldParticleCount = 0;
            kindAggregation.Clear();
            for (int i = 0; i < count; i++)
            {
                Vector4 thermal = thermalReadback[i];
                uint kindId = particleKinds[i];
                if (thermal.y < -1.5f || !WaxKindAggregation.IsValidKind(kindId)) continue;
                bool liquid = IsParticleLiquid(i, thermal);
                kindAggregation.Add(kindId, liquid);
                if (spoonActive && thermal.y == 0f && liquid) SpoonLiquidCount++;
                if (sampleCavity && cavity.ContainsParticle(headContactPositions[i]))
                {
                    MouldParticleCount++;
                    if (!liquid) MouldSolidCount++;
                }
                temperature += thermal.x;
                coefficient += WaxThermalModel.ViscosityAt(thermal.x, (WaxKind)kindId);
                if (thermal.y >= 0.5f)
                {
                    poured += thermal.x;
                    ThermalPouredCount++;
                }
            }
            int activeCount = kindAggregation.ParticleCount;
            SolidCount = activeCount - kindAggregation.LiquidCount;
            Temperature = activeCount > 0 ? (float)(temperature / activeCount) : WaxThermalModel.AmbientTemperature;
            AverageViscosity = activeCount > 0 ? (float)(coefficient / activeCount) : 0f;
            PouredTemperature = ThermalPouredCount > 0 ? (float)(poured / ThermalPouredCount) : WaxThermalModel.AmbientTemperature;
        }

        // Poll the GPU counters without stalling the running trial. The displayed split can lag briefly;
        // tray outflow, outside releases and discard counts are sampled together.
        internal void UpdatePouredCount()
        {
            if (pourReadbackPending)
            {
                if (!pourReadback.done)
                {
                    return;
                }
                if (pourReadbackVersion == stateVersion)
                {
                    if (pourReadback.hasError)
                    {
                        ReadPouredCount();
                    }
                    else
                    {
                        var counts = pourReadback.GetData<int>();
                        PouredCount = Mathf.Clamp(Mathf.Max(PouredCount, counts[0]), 0, Count);
                        NormalPouredCount = Mathf.Clamp(Mathf.Max(NormalPouredCount, counts[1]), 0, Count);
                        SpilledCount = Mathf.Clamp(Mathf.Max(SpilledCount, counts[2]), 0, Count);
                        OutsideTrayCount = Mathf.Clamp(Mathf.Max(OutsideTrayCount, counts[3]), 0, Count);
                        DiscardedCount = Mathf.Clamp(Mathf.Max(DiscardedCount, counts[4]), 0, OutsideTrayCount);
                    }
                }
                pourReadbackPending = false;
            }
            if (!spoonActive || Time.unscaledTime < nextPourReadbackTime)
            {
                return;
            }
            nextPourReadbackTime = Time.unscaledTime + PourReadbackInterval;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                pourReadback = AsyncGPUReadback.Request(pourCount, PourCountBufferLength * sizeof(int), 0);
                pourReadbackVersion = stateVersion;
                pourReadbackPending = true;
            }
            else
            {
                ReadPouredCount();
            }
        }

        internal int ReadPouredCount()
        {
            using (PourReadbackWait.Auto()) pourCount.GetData(countReadback);
            PouredCount = countReadback[0];
            NormalPouredCount = countReadback[1];
            SpilledCount = countReadback[2];
            OutsideTrayCount = countReadback[3];
            DiscardedCount = countReadback[4];
            return PouredCount;
        }

        internal void UpdateColorTotals()
        {
            if (colorReadbackPending)
            {
                if (!colorReadbackRequest.done)
                {
                    return;
                }
                if (colorReadbackVersion == stateVersion)
                {
                    if (colorReadbackRequest.hasError)
                    {
                        ReadColorTotals();
                    }
                    else
                    {
                        var colors = colorReadbackRequest.GetData<WaxColorState>();
                        long sumR = 0L, sumG = 0L, sumB = 0L;
                        for (int i = 0; i < colorReadbackCount; i++)
                        {
                            Vector3Int c = colors[i].Units;
                            sumR += c.x;
                            sumG += c.y;
                            sumB += c.z;
                        }
                        ColorErrorUnits = new WaxColorTotals(sumR, sumG, sumB) - colorReadbackExpected;
                    }
                }
                colorReadbackPending = false;
            }
            if (Count == 0 || (!colorUnitsDirty && !DisableS4Optimizations) || Time.unscaledTime < nextColorReadbackTime)
            {
                return;
            }
            // 仮: 色の総量の計測間隔 (秒)。非同期の結果と同時点の投入量を比較する。
            nextColorReadbackTime = Time.unscaledTime + SummaryReadbackInterval;
            colorUnitsDirty = false;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                colorReadbackCount = Count;
                colorReadbackExpected = ExpectedColorUnits;
                colorReadbackVersion = stateVersion;
                colorReadbackRequest = AsyncGPUReadback.Request(ColorUnits, colorReadbackCount * WaxParticleColor.BufferStride, 0);
                colorReadbackPending = true;
            }
            else
            {
                ReadColorTotals();
            }
        }

        // RGB-only readback for existing color conservation and palette consumers.
        internal void ReadParticleColors(Vector3Int[] colors, int count)
        {
            if (count == 0) return;
            ColorUnits.GetData(colorReadback, 0, 0, count);
            for (int i = 0; i < count; i++) colors[i] = colorReadback[i].Units;
        }

        internal WaxColorTotals ReadColorTotals()
        {
            long sumR = 0L, sumG = 0L, sumB = 0L;
            if (Count > 0)
            {
                using (ColorReadbackWait.Auto()) ColorUnits.GetData(colorReadback, 0, 0, Count);
                for (int i = 0; i < Count; i++)
                {
                    Vector3Int c = colorReadback[i].Units;
                    sumR += c.x;
                    sumG += c.y;
                    sumB += c.z;
                }
            }
            var sum = new WaxColorTotals(sumR, sumG, sumB);
            ColorErrorUnits = sum - ExpectedColorUnits;
            return sum;
        }

        // 項目136：ヘッド停止時の内訳スナップショット（計測専用・物理挙動やシェーダーは不変）。
        internal readonly struct HeadStopBreakdown
        {
            internal readonly float CandidateHeight;
            internal readonly float StampHeight;
            internal readonly float PreviewLimit;
            internal readonly bool BlockedBySolid;
            internal readonly bool UsedFixedPoolSurface;
            internal readonly float? MaxSolidTop;
            internal readonly float? MaxSolidRadius;
            internal readonly float? MaxAnyTop;
            internal readonly int FootprintSolidCount;
            internal readonly int FootprintLiquidCount;
            internal readonly float? FootprintMeanTemperature;
            internal readonly float? HeadContactSolidFraction;

            internal HeadStopBreakdown(
                float candidateHeight,
                float stampHeight,
                float previewLimit,
                bool blockedBySolid,
                bool usedFixedPoolSurface,
                float? maxSolidTop,
                float? maxSolidRadius,
                float? maxAnyTop,
                int footprintSolidCount,
                int footprintLiquidCount,
                float? footprintMeanTemperature,
                float? headContactSolidFraction)
            {
                CandidateHeight = candidateHeight;
                StampHeight = stampHeight;
                PreviewLimit = previewLimit;
                BlockedBySolid = blockedBySolid;
                UsedFixedPoolSurface = usedFixedPoolSurface;
                MaxSolidTop = maxSolidTop;
                MaxSolidRadius = maxSolidRadius;
                MaxAnyTop = maxAnyTop;
                FootprintSolidCount = footprintSolidCount;
                FootprintLiquidCount = footprintLiquidCount;
                FootprintMeanTemperature = footprintMeanTemperature;
                HeadContactSolidFraction = headContactSolidFraction;
            }

            internal string FormatLine(string prefix = "[136 ヘッド停止の内訳]")
            {
                string candidateText = CandidateHeight.ToString("F4", CultureInfo.InvariantCulture);
                string stampHeightText = StampHeight.ToString("F4", CultureInfo.InvariantCulture);
                string previewLimitText = PreviewLimit.ToString("F4", CultureInfo.InvariantCulture);
                string maxSolidTopText = MaxSolidTop.HasValue
                    ? MaxSolidTop.Value.ToString("F4", CultureInfo.InvariantCulture) + "mm"
                    : "NA";
                string maxSolidRadiusText = MaxSolidRadius.HasValue
                    ? MaxSolidRadius.Value.ToString("F3", CultureInfo.InvariantCulture) + "mm"
                    : "NA";
                string maxAnyTopText = MaxAnyTop.HasValue
                    ? MaxAnyTop.Value.ToString("F4", CultureInfo.InvariantCulture) + "mm"
                    : "NA";
                string meanTempText = FootprintMeanTemperature.HasValue
                    ? FootprintMeanTemperature.Value.ToString("F2", CultureInfo.InvariantCulture) + "℃"
                    : "NA";
                string headContactSolidText = HeadContactSolidFraction.HasValue
                    ? HeadContactSolidFraction.Value.ToString("F4", CultureInfo.InvariantCulture)
                    : "NA";
                return $"{prefix} candidate={candidateText}mm stampHeight={stampHeightText}mm "
                    + $"previewLimit={previewLimitText}mm blockedBySolid={BlockedBySolid} "
                    + $"fixedPoolSurface={UsedFixedPoolSurface} "
                    + $"maxSolidTop={maxSolidTopText}(r={maxSolidRadiusText}) "
                    + $"maxAnyTop={maxAnyTopText} "
                    + $"footprintSolid={FootprintSolidCount} footprintLiquid={FootprintLiquidCount} "
                    + $"footprintMeanTemp={meanTempText} "
                    + $"headContactSolidFraction={headContactSolidText}";
            }
        }

        internal HeadStopBreakdown CaptureHeadStopBreakdown(
            float candidateHeight, float actualStampHeight, float minimumStampHeight,
            float tiltRadians, float offset, bool blockedBySolid)
        {
            bool usedFixedPoolSurface = LastStepUsedFixedPoolSurface;
            float previewLimit = PreviewStampHeight(minimumStampHeight, tiltRadians, offset);
            ReadThermalSummary(measureHeadContact: true);

            float? maxSolidTop = null;
            float? maxSolidRadius = null;
            float? maxAnyTop = null;
            int footprintSolidCount = 0;
            int footprintLiquidCount = 0;
            double footprintTempSum = 0.0;

            if (Count > 0)
            {
                if (!headContactPose.HasValue)
                {
                    headContactPositions ??= new Vector4[Capacity];
                    using (ThermalReadbackWait.Auto()) Positions.GetData(headContactPositions, 0, 0, Count);
                }

                float radius = CollisionRadius;
                float footprintLimit = StampRadius + radius;
                float footprintLimitSq = footprintLimit * footprintLimit;
                int startIndex = Mathf.Clamp(MountedPartCount, 0, Count);

                for (int i = startIndex; i < Count; i++)
                {
                    Vector4 p = headContactPositions[i];
                    float dx = p.x - (workMatCenterXZ.x + offset);
                    float dz = p.z - workMatCenterXZ.y;
                    float rSq = dx * dx + dz * dz;
                    if (rSq >= footprintLimitSq) continue;

                    float top = p.y + radius;
                    if (!maxAnyTop.HasValue || top > maxAnyTop.Value) maxAnyTop = top;

                    Vector4 thermal = thermalReadback[i];
                    footprintTempSum += thermal.x;
                    if (!IsParticleLiquid(i, thermal))
                    {
                        footprintSolidCount++;
                        if (!maxSolidTop.HasValue || top > maxSolidTop.Value)
                        {
                            maxSolidTop = top;
                            maxSolidRadius = Mathf.Sqrt(rSq);
                        }
                    }
                    else
                    {
                        footprintLiquidCount++;
                    }
                }
            }

            int footprintTotal = footprintSolidCount + footprintLiquidCount;
            float? footprintMeanTemp = footprintTotal > 0 ? (float)(footprintTempSum / footprintTotal) : (float?)null;

            return new HeadStopBreakdown(
                candidateHeight,
                actualStampHeight,
                previewLimit,
                blockedBySolid,
                usedFixedPoolSurface,
                maxSolidTop,
                maxSolidRadius,
                maxAnyTop,
                footprintSolidCount,
                footprintLiquidCount,
                footprintMeanTemp,
                HeadContactSolidFraction);
        }
    }
}
