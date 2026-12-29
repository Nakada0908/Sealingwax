using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Trial initial states, reset/capture and active-particle emission.
    internal sealed partial class WaxFluidSimulation
    {
        internal bool IsPresetWax { get; private set; }
        internal int LooseBeadStart { get; private set; } = int.MaxValue;

        internal void Reset(bool lowAmount = false, bool usePresetAmount = false, int? presetParticleLimit = null,
            int? requestedParticleCount = null)
        {
            ResetDoublePress();
            SetReheating(0);
            SetEmbossHeating(false);
#if !UNITY_EDITOR
            usePresetAmount = false;
#endif
            if (usePresetAmount)
            {
                IsSolidificationTrial = false;
                IsTrappedAirTrial = false;
                ClearPouredInitialState();
            }
            spoonActive = false;
            spoonLevel = true;
            stirrerActive = false;
            stirrerSpeedSq = 0f;
            solver.SetInt("_SpoonActive", 0);
            solver.SetInt("_StirrerActive", 0);
            UpdateSpillEnabledUniform();
            ResetPourCount();
            ResetBaseTemperature(HasPouredInitialState ? pouredBaseRise : null);
            if (HasPouredInitialState)
            {
                SetActiveCount(pouredInitialPositions.Length);
                SetParticleKinds(0, Count, pouredInitialKinds);
                Positions.SetData(pouredInitialPositions);
                float floor = DomainMin.y + CollisionRadius + 0.001f;
                groundedPoolGateSample = (stateVersion, simulationClockSeconds,
                    Array.Exists(pouredInitialPositions, position => position.w >= 0.5f
                        && position.w < OutsideTrayParticle && position.y <= floor));
                velocities.SetData(pouredInitialVelocities);
                SetInitialColors(pouredInitialColors);
                SetInitialGlitter(pouredInitialGlitter);
                Array.Copy(pouredInitialThermalState, thermalReadback, Count);
                for (int i = 0; i < Count; i++)
                {
                    thermalReadback[i].x = Mathf.Min(thermalReadback[i].x, TemperatureLimit);
                    UpdateParticlePhase(i);
                }
                ThermalState.SetData(thermalReadback, 0, 0, Count);
            }
            else
            {
#if UNITY_EDITOR
                IsPresetWax = true;
                CreateInitialState(lowAmount, presetParticleLimit, requestedParticleCount);
                SetActiveCount(initialPositions.Length);
                SetParticleKinds(0, Count);
                Positions.SetData(initialPositions);
                velocities.SetData(initialVelocities);
                var colors = new WaxColorState[Count];
                for (int i = 0; i < Count; i++)
                {
                    colors[i] = new WaxColorState(initialPositions[i].x < workMatCenterXZ.x ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits, Kind);
                }
                SetInitialColors(colors);
                SetInitialGlitter(null);
                SetInitialTemperature();
#else
                IsPresetWax = false;
                SetActiveCount(0);
                ExpectedColorUnits = WaxColorTotals.Zero;
                ColorErrorUnits = WaxColorTotals.Zero;
                HasGlitter = false;
                HasGlue = false;
                colorIsUniform = true;
                uniformColor = null;
                colorUnitsDirty = false;
                nextColorReadbackTime = 0f;
#endif
            }
            SummarizeThermalState(Count);
            nextThermalReadbackTime = 0f;
            ResetBubbles(HasPouredInitialState ? pouredInitialBubbles : null);
        }

        internal void ResetMelting(bool keepBaseHeat = false)
        {
            if (BatchParticleCount > Capacity)
            {
                throw new InvalidOperationException("The melting batch exceeds the fixed fluid capacity.");
            }
            ResetDoublePress();
            SetReheating(0);
            SetEmbossHeating(false);
            IsSolidificationTrial = false;
            IsTrappedAirTrial = false;
            spoonActive = true;
            spoonLevel = true;
            stirrerActive = false;
            stirrerSpeedSq = 0f;
            solver.SetInt("_SpoonActive", 1);
            solver.SetInt("_StirrerActive", 0);
            UpdateSpillEnabledUniform();
            ClearPouredInitialState();
            IsPresetWax = false;
            pouredBaseRise = null;
            if (!keepBaseHeat) ResetBaseTemperature();
            SetActiveCount(0);
            HasGlitter = false;
            HasGlue = false;
            ExpectedColorUnits = WaxColorTotals.Zero;
            ColorErrorUnits = WaxColorTotals.Zero;
            colorIsUniform = true;
            uniformColor = null;
            colorUnitsDirty = false;
            nextColorReadbackTime = 0f;
            ResetPourCount();
            SetSpoonPose(0f, 0f, 0f, new Vector3(workMatCenterXZ.x, 0f, workMatCenterXZ.y));
            SetSpoonTemperature(WaxThermalModel.AmbientTemperature);
            SummarizeThermalState(0);
            nextThermalReadbackTime = 0f;
            ResetBubbles();
        }

        // 05-2 の単色試験。元の円盤の厚さを目安に6層、1.5g。R で同じ配置に戻す。
#if UNITY_EDITOR
        internal void ResetSolidificationTrial()
        {
            pouredInitialBubbles = null;
            pouredInitialGlitter = null;
            int layers = Mathf.Max(1, Mathf.RoundToInt(6f * Spacing / ParticleSpacing));
            int perLayer = (BatchParticleCount + layers - 1) / layers;
            var candidates = new System.Collections.Generic.List<Vector3>();
            int extent = Mathf.CeilToInt(Mathf.Sqrt(perLayer / Mathf.PI));
            for (int z = -extent; z <= extent; z++)
            for (int x = -extent; x <= extent; x++) candidates.Add(new Vector3(x, 0f, z));
            candidates.Sort((a, b) =>
            {
                int radius = a.sqrMagnitude.CompareTo(b.sqrMagnitude);
                int z = a.z.CompareTo(b.z);
                return radius != 0 ? radius : z != 0 ? z : a.x.CompareTo(b.x);
            });
            int count = BatchParticleCount;
            pouredInitialPositions = new Vector4[count];
            pouredInitialVelocities = new Vector4[count];
            pouredInitialColors = new WaxColorState[count];
            pouredInitialKinds = new uint[count];
            Array.Fill(pouredInitialKinds, (uint)Kind);
            pouredInitialThermalState = new Vector4[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 point = candidates[i % perLayer] * ParticleSpacing;
                pouredInitialPositions[i] = new Vector4(
                    workMatCenterXZ.x + point.x,
                    CollisionRadius + i / perLayer * ParticleSpacing,
                    workMatCenterXZ.y + point.z,
                    1f);
                pouredInitialColors[i] = new WaxColorState(WaxParticleColor.RedUnits, Kind);
                pouredInitialThermalState[i] = new Vector4(WaxThermalModel.AmbientTemperature, 1f, 1f, 0f);
            }
            pouredBaseRise = null;
            pouredPoolCaptured = false;
            IsPresetWax = true;
            IsSolidificationTrial = true;
            IsTrappedAirTrial = false;
            Reset();
        }
#endif

        private void SetInitialTemperature()
        {
            for (int i = 0; i < Count; i++)
            {
                thermalReadback[i] = new Vector4(WaxThermalModel.InitialWaxTemperature, 1f, 0f, 0f);
            }
            ThermalState.SetData(thermalReadback, 0, 0, Count);
        }

        internal void SetAllParticleTemperaturesForDebug(float temperature)
        {
            if (Count == 0 || !float.IsFinite(temperature)) return;
            RefreshParticlePhases(temperature);
            solver.SetInt("_DebugHotParticleCount", temperature > TemperatureLimit ? Count : 0);
        }

        internal void InstantEmbossMeltForDebug()
        {
            if (Count == 0) return;
            InvalidateSolidStampSample();
            fixedPoolSurface = null;
            InvalidateFormedStamp("エンボス即時加熱（デバッグ）");
            if (!EmbossHeaterUsed) SetEmbossHeaterUsedForGate(true);
            SetEmbossHeating(false);
            ReadThermalState(measureHeadContact: false);
            float meltTemperature = Mathf.Clamp(
                Mathf.Max(TemperatureLimit, RemeltingTemperature + 10f),
                RemeltingTemperature + 1f,
                WaxThermalModel.MaximumTemperatureLimit);
            for (int i = 0; i < Count; i++)
            {
                thermalReadback[i].x = Mathf.Max(thermalReadback[i].x, meltTemperature);
                UpdateParticlePhase(i);
            }
            ThermalState.SetData(thermalReadback, 0, 0, Count);
            solver.SetInt("_DebugHotParticleCount", meltTemperature > TemperatureLimit ? Count : 0);
            SummarizeThermalState(Count);
        }

        internal void InstantCoolPressedWaxForDebug()
        {
            if (spoonActive || Count == 0) return;
            InvalidateSolidStampSample();
            if (ReheatSide != 0) SetReheating(0);
            if (embossHeatingActive) SetEmbossHeating(false);
            if (RimEmbossHeaterActive) SetRimEmbossHeater(false);
            bool measureHeadContact = previousStampActive && !wasReleasing;
            ReadThermalState(measureHeadContact: measureHeadContact);
            for (int i = 0; i < Count; i++)
            {
                if (thermalReadback[i].y < 0.5f) continue;
                thermalReadback[i].x = WaxThermalModel.AmbientTemperature;
                UpdateParticlePhase(i);
            }
            ThermalState.SetData(thermalReadback, 0, 0, Count);
            solver.SetInt("_DebugHotParticleCount", 0);
            SummarizeThermalState(Count);
            if (measureHeadContact && CurrentHeadContactPose is { } pose)
                SummarizeHeadContact(Count, pose);
        }

        private void RefreshParticlePhases(float? temperature = null)
        {
            InvalidateSolidStampSample();
            fixedPoolSurface = null;
            InvalidateFormedStamp("粒子の再設定");
            // 注ぎ済みの印と露出度を保つ。固化・再流動のしきい値の間では直前の相も保つ。
            ReadThermalState(measureHeadContact: false);
            for (int i = 0; i < Count; i++)
            {
                if (temperature.HasValue) thermalReadback[i].x = temperature.Value;
                UpdateParticlePhase(i);
            }
            ThermalState.SetData(thermalReadback, 0, 0, Count);
            SummarizeThermalState(Count);
        }

        // WaxFluid.compute の UpdateTemperature と同じ境界条件で判定する。
        private void UpdateParticlePhase(int index)
        {
            ref Vector4 state = ref thermalReadback[index];
            state.z = index >= MountedPartCount
                && WaxKindAggregation.IsLiquid(particleKinds[index], state.x, state.z <= 0.5f) ? 0f : 1f;
        }

        private void SetInitialColors(WaxColorState[] colors, bool trackUniformity = true)
        {
            if (colors.Length > 0) ColorUnits.SetData(colors);
            long sumR = 0L, sumG = 0L, sumB = 0L;
            bool uniform = trackUniformity;
            Vector3Int? first = null;
            HasGlue = false;
            foreach (WaxColorState state in colors)
            {
                HasGlue |= state.GlueCloudiness > 0;
                Vector3Int color = state.Units;
                sumR += color.x;
                sumG += color.y;
                sumB += color.z;
                if (uniform)
                {
                    if (!first.HasValue) first = color;
                    else if (first.Value != color) uniform = false;
                }
            }
            ExpectedColorUnits = new WaxColorTotals(sumR, sumG, sumB);
            ColorErrorUnits = WaxColorTotals.Zero;
            colorIsUniform = uniform;
            uniformColor = uniform ? first : null;
            colorUnitsDirty = false;
            nextColorReadbackTime = 0f;
        }

        private void SetInitialGlitter(Vector3Int[] units)
        {
            if (Count > 0) GlitterUnits.SetData(units ?? zeroGlitter, 0, 0, Count);
            HasGlitter = units != null && Array.Exists(units, static amount => amount != Vector3Int.zero);
        }

        private Vector3Int[] CaptureGlitter()
        {
            if (!HasGlitter) return null;
            var units = new Vector3Int[Count];
            GlitterUnits.GetData(units, 0, 0, Count);
            return units;
        }

        private (Vector4[] positions, Vector4[] speeds, WaxColorState[] colors, Vector3Int[] glitter,
            Vector4[] thermal) CaptureParticleBuffers()
        {
            var positions = new Vector4[Count];
            var speeds = new Vector4[Count];
            var colors = new WaxColorState[Count];
            var glitter = CaptureGlitter();
            var thermal = new Vector4[Count];
            Positions.GetData(positions, 0, 0, Count);
            velocities.GetData(speeds, 0, 0, Count);
            ColorUnits.GetData(colors, 0, 0, Count);
            ThermalState.GetData(thermal, 0, 0, Count);
            return (positions, speeds, colors, glitter, thermal);
        }

        internal bool CapturePouredWax() => CapturePouredWax(false, 0, out _, out _, out _);

        internal bool CapturePouredWax(out int residuePortions, out Dictionary<Vector3Int, int> residueColors)
        {
            residueColors = new Dictionary<Vector3Int, int>();
            return CapturePouredWax(false, 0, out residuePortions, out _, out _, residueColors);
        }

        internal bool CapturePouredWax(out int residuePortions, out Dictionary<Vector3Int, int> residueColors,
            out Dictionary<WaxKind, int> residueKinds, out Vector3Int residueGlitter)
        {
            residueColors = new Dictionary<Vector3Int, int>();
            residueKinds = new Dictionary<WaxKind, int>();
            return CapturePouredWax(false, 0, out residuePortions, out _, out residueGlitter, residueColors, residueKinds);
        }

        internal bool TryCaptureSpoonPeel(out int portions, out WaxColorTotals colorUnits, int maxPeelPortions = int.MaxValue)
            => CapturePouredWax(true, maxPeelPortions, out portions, out colorUnits, out _);

        private bool CapturePouredWax(bool peelSpoon, int maxPeelPortions, out int residuePortions,
            out WaxColorTotals peeledColorUnits, out Vector3Int residueGlitter,
            Dictionary<Vector3Int, int> residueColors = null, Dictionary<WaxKind, int> residueKinds = null)
        {
            residuePortions = 0;
            peeledColorUnits = WaxColorTotals.Zero;
            residueGlitter = Vector3Int.zero;
            if (!spoonActive || Count == 0)
            {
                return false;
            }
            // A one-time readback on mode change preserves the actual pool, including falling droplets.
            var (positions, speeds, colors, glitter, thermal) = CaptureParticleBuffers();
            var kinds = new uint[Count];
            int poured = 0;
            int residue = 0;
            long residueR = 0L, residueG = 0L, residueB = 0L;
            Vector3Int residueGlitterSum = Vector3Int.zero;
            var oldToNew = new int[Count];
            Array.Fill(oldToNew, -1);
            bool anyOnTray = false;
            float trayBandTop = DomainMin.y + CollisionRadius + ParticleSpacing;
            for (int i = 0; i < Count; i++)
            {
                if (positions[i].w >= OutsideTrayParticle) continue;
                if (positions[i].w < 0.5f)
                {
                    residue++;
                    if (peelSpoon)
                    {
                        // All wax still in the spoon must be solid before peeling it away.
                        if (IsParticleLiquid(i, thermal[i])) return false;
                        residueR += colors[i].Units.x;
                        residueG += colors[i].Units.y;
                        residueB += colors[i].Units.z;
                    }
                    if (residueColors != null)
                    {
                        Vector3Int units = colors[i].Units;
                        residueColors.TryGetValue(units, out int count);
                        residueColors[units] = count + 1;
                    }
                    if (residueKinds != null && WaxKindAggregation.IsValidKind(particleKinds[i]))
                    {
                        var kind = (WaxKind)particleKinds[i];
                        residueKinds.TryGetValue(kind, out int count);
                        residueKinds[kind] = count + 1;
                    }
                    if (glitter != null)
                    {
                        residueGlitterSum += glitter[i];
                    }
                    continue;
                }
                if (positions[i].y <= trayBandTop) anyOnTray = true;
                positions[poured] = positions[i];
                oldToNew[i] = poured;
                speeds[poured] = speeds[i];
                colors[poured] = colors[i];
                kinds[poured] = particleKinds[i];
                if (glitter != null) glitter[poured] = glitter[i];
                thermal[poured++] = thermal[i];
            }
            if (peelSpoon)
            {
                if (residue == 0 || residue > maxPeelPortions) return false;
                peeledColorUnits = new WaxColorTotals(residueR, residueG, residueB);
            }
            residuePortions = residue;
            residueGlitter = residueGlitterSum;
            // A spoon peel can be collected from a batch that was never poured.
            if (poured == 0) return peelSpoon;
            CapturePouredBubbles(oldToNew);
            Array.Resize(ref positions, poured);
            Array.Resize(ref speeds, poured);
            Array.Resize(ref colors, poured);
            Array.Resize(ref kinds, poured);
            if (glitter != null) Array.Resize(ref glitter, poured);
            Array.Resize(ref thermal, poured);
            pouredInitialPositions = positions;
            pouredInitialVelocities = speeds;
            pouredInitialColors = colors;
            pouredInitialKinds = kinds;
            pouredInitialGlitter = glitter;
            pouredInitialThermalState = thermal;
            // Replay the warmed base at the same instant as the captured wax.
            ReadBaseTemperature();
            pouredBaseRise = baseRiseReadback[0];
            pouredPoolCaptured = anyOnTray && ReadPouredCount() > 0;
            IsSolidificationTrial = false;
            IsTrappedAirTrial = false;
            return true;
        }

        private Vector4[] groundedPoolReadback;
        private int[] groundedPoolNext;
        private int[] groundedPoolQueue;
        private readonly Dictionary<Vector3Int, int> groundedPoolCells = new();
        private (int version, double clock, Vector2? center)? groundedPoolSample;

        // On actual placement, use the current snapshot and the original largest
        // connected component rule, even if the asynchronous display gate has lagged.
        internal Vector2? GroundedPouredCenterXZ
        {
            get
            {
                if (!CanSampleGroundedPool) return null;
                if (groundedPoolSample is { } sample && sample.version == stateVersion
                    && sample.clock == simulationClockSeconds) return sample.center;

                groundedPoolReadback ??= new Vector4[Capacity];
                Positions.GetData(groundedPoolReadback, 0, 0, Count);
                Vector2? center = FindGroundedPoolCenter();
                groundedPoolSample = (stateVersion, simulationClockSeconds, center);
                groundedPoolGateSample = (stateVersion, simulationClockSeconds, center.HasValue);
                return center;
            }
        }

        // Use the largest connected component touching the tray. Cell links and the
        // traversal queue are reused across samples and require no further GPU readback.
        private Vector2? FindGroundedPoolCenter()
        {
            groundedPoolNext ??= new int[Capacity];
            groundedPoolQueue ??= new int[Capacity];
            groundedPoolCells.Clear();
            float distance = NeighborSupport;
            float distanceSquared = distance * distance;
            float floor = DomainMin.y + CollisionRadius + 0.001f;
            for (int i = 0; i < Count; i++)
            {
                Vector4 position = groundedPoolReadback[i];
                if (position.w < 0.5f || position.w >= OutsideTrayParticle)
                {
                    groundedPoolNext[i] = -2;
                    continue;
                }
                Vector3Int cell = Vector3Int.FloorToInt((Vector3)position / distance);
                groundedPoolNext[i] = groundedPoolCells.TryGetValue(cell, out int head) ? head : -1;
                groundedPoolCells[cell] = i;
            }

            // This readback is private scratch; w = 0 marks a visited node until the next GetData.
            int largest = 0;
            Vector2? center = null;
            for (int seed = 0; seed < Count; seed++)
            {
                Vector4 point = groundedPoolReadback[seed];
                if (groundedPoolNext[seed] == -2 || point.w < 0.5f || point.y > floor) continue;
                int length = 1;
                groundedPoolQueue[0] = seed;
                groundedPoolReadback[seed].w = 0f;
                Vector2 min = new(point.x, point.z);
                Vector2 max = min;
                for (int cursor = 0; cursor < length; cursor++)
                {
                    Vector3 position = groundedPoolReadback[groundedPoolQueue[cursor]];
                    Vector3Int cell = Vector3Int.FloorToInt(position / distance);
                    for (int z = -1; z <= 1; z++)
                    for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        if (!groundedPoolCells.TryGetValue(cell + new Vector3Int(x, y, z), out int neighbor)) continue;
                        for (; neighbor >= 0; neighbor = groundedPoolNext[neighbor])
                        {
                            Vector4 other = groundedPoolReadback[neighbor];
                            if (other.w < 0.5f || ((Vector3)other - position).sqrMagnitude >= distanceSquared) continue;
                            groundedPoolReadback[neighbor].w = 0f;
                            groundedPoolQueue[length++] = neighbor;
                            Vector2 xz = new(other.x, other.z);
                            min = Vector2.Min(min, xz);
                            max = Vector2.Max(max, xz);
                        }
                    }
                }
                if (length <= largest) continue;
                largest = length;
                center = (min + max) * 0.5f;
            }
            return center;
        }

        internal Vector2 ReadPouredCenterXZ()
        {
            if (Count <= 0) return Vector2.zero;
            // One readback on placement to align the sheet with the actual pool, including an offset pour.
            var positions = new Vector4[Count];
            Positions.GetData(positions, 0, 0, Count);
            float minX = positions[0].x;
            float maxX = minX;
            float minZ = positions[0].z;
            float maxZ = minZ;
            foreach (Vector4 position in positions)
            {
                minX = Mathf.Min(minX, position.x);
                maxX = Mathf.Max(maxX, position.x);
                minZ = Mathf.Min(minZ, position.z);
                maxZ = Mathf.Max(maxZ, position.z);
            }
            return new Vector2((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f);
        }

        internal float ReadPouredMidpointX() => ReadPouredCenterXZ().x;

        private void ResetPourCount()
        {
            ClearMouldCavityState();
            fixedPoolSurface = null;
            LastStepUsedFixedPoolSurface = false;
            LastStepCheckedSolidStampHeight = false;
#if UNITY_EDITOR
            freezeThermalForMeasurement = false;
#endif
            ResetPatternForming();
            stateVersion++;
            LooseBeadStart = int.MaxValue;
            solver.SetInt("_LooseBeadStart", LooseBeadStart);
            solver.SetInt("_DebugHotParticleCount", 0);
            TrappedAir.Reset();
            previousStampActive = false;
            wasReleasing = false;
            releasedHeadContactSolid = false;
            headReleaseTravel = 0f;
            ResetPressWindowBoostState();
            ResetWettingPhaseState();
            ResetCoolingHoldState();
            PouredCount = 0;
            NormalPouredCount = 0;
            SpilledCount = 0;
            OutsideTrayCount = DiscardedCount = 0;
            Array.Clear(countReadback, 0, countReadback.Length);
            pourCount.SetData(countReadback);
            nextPourReadbackTime = 0f;
        }

        internal bool TryAppendParticles(Vector4[] positions, int count, Vector3Int[] colors = null,
            float temperature = WaxThermalModel.InitialWaxTemperature, Vector3Int[] glitter = null,
            bool looseSolidBead = false, uint[] kinds = null)
        {
            if (!spoonActive || count <= 0 || count > positions.Length || Count + count > Capacity
                || count > zeroVelocities.Length || float.IsNaN(temperature) || float.IsInfinity(temperature))
            {
                return false;
            }
            if ((colors != null && count > colors.Length) || (glitter != null && count > glitter.Length)
                || (kinds != null && count > kinds.Length))
            {
                return false;
            }
            temperature = Mathf.Min(temperature, TemperatureLimit);
            bool containsGlitter = false;
            bool containsGlue = false;
            for (int i = 0; i < count; i++)
            {
                WaxKind kind = kinds == null ? Kind : (WaxKind)kinds[i];
                float solid = looseSolidBead || temperature <= WaxThermalModel.SolidificationTemperature(kind) ? 1f : 0f;
                Vector3Int color = colors != null ? colors[i]
                    : (positions[i].x < workMatCenterXZ.x ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits);
                if (!WaxParticleColor.IsValidUnits(color))
                {
                    return false;
                }
                colorReadback[i] = new WaxColorState(color, kind);
                containsGlue |= kind == WaxKind.GlueGun;
                if (glitter != null)
                {
                    Vector3Int units = glitter[i];
                    if (units.x < 0 || units.y < 0 || units.z < 0) return false;
                    containsGlitter |= units != Vector3Int.zero;
                }
                thermalEmission[i] = new Vector4(temperature, positions[i].w, solid, 0f);
            }

            // Write only the new tail: moving liquid is never read back or overwritten.
            Positions.SetData(positions, 0, Count, count);
            velocities.SetData(zeroVelocities, 0, Count, count);
            ColorUnits.SetData(colorReadback, 0, Count, count);
            GlitterUnits.SetData(glitter ?? zeroGlitter, 0, Count, count);
            ThermalState.SetData(thermalEmission, 0, Count, count);
            SetParticleKinds(Count, count, kinds);
            long addR = 0L, addG = 0L, addB = 0L;
            for (int i = 0; i < count; i++)
            {
                Vector3Int color = colorReadback[i].Units;
                addR += color.x;
                addG += color.y;
                addB += color.z;
                TrackUniformColor(color);
            }
            ExpectedColorUnits += new WaxColorTotals(addR, addG, addB);
            if (looseSolidBead && LooseBeadStart == int.MaxValue)
            {
                LooseBeadStart = Count;
                solver.SetInt("_LooseBeadStart", LooseBeadStart);
            }
            SetActiveCount(Count + count, append: true);
            HasGlitter |= containsGlitter;
            HasGlue |= containsGlue;
            return true;
        }

        private void ClearPouredInitialState()
        {
            pouredInitialPositions = null;
            pouredInitialVelocities = null;
            pouredInitialColors = null;
            pouredInitialKinds = null;
            pouredInitialGlitter = null;
            pouredInitialThermalState = null;
            pouredInitialBubbles = null;
            pouredPoolCaptured = false;
        }

        private void TrackUniformColor(Vector3Int color)
        {
            if (!colorIsUniform) return;
            if (!uniformColor.HasValue) uniformColor = color;
            else if (uniformColor.Value != color)
            {
                colorIsUniform = false;
                uniformColor = null;
            }
        }

        private void SetParticleKinds(int start, int count, uint[] source = null)
        {
            if (source == null) Array.Fill(particleKinds, (uint)Kind, start, count);
            else Array.Copy(source, 0, particleKinds, start, count);
            particleKindsBuffer.SetData(particleKinds, start, start, count);
        }

        private void SetActiveCount(int count, bool append = false)
        {
            gridAppendPending = append && (surfaceGridCurrent || gridAppendPending);
            Count = count;
            particleGroups = (count + ThreadsPerGroup - 1) / ThreadsPerGroup;
            solver.SetInt("_ParticleCount", count);
            surfaceGridCurrent = surfaceAnisotropyCurrent = false;
            supportGridValid = false;
        }

#if UNITY_EDITOR
        private void CreateInitialState(bool lowAmount, int? presetParticleLimit, int? requestedParticleCount)
        {
            // Keep the previous drop proportions and choose the exact mass on the finer grid.
            int count = lowAmount ? ScaleParticleCount(1710) : BatchParticleCount;
            if (presetParticleLimit.HasValue) count = Mathf.Clamp(presetParticleLimit.Value, 1, count);
            if (requestedParticleCount.HasValue) count = Mathf.Clamp(requestedParticleCount.Value, 1, Capacity);
            float horizontalRadius = (lowAmount ? 4 : 7) * PreviousSpacing;
            float verticalRadius = 8f * PreviousSpacing;
            var candidates = new System.Collections.Generic.List<(Vector3 position, float distance)>();
            while (true)
            {
                candidates.Clear();
                int horizontalExtent = Mathf.CeilToInt(horizontalRadius / ParticleSpacing) + 1;
                int verticalExtent = Mathf.CeilToInt(verticalRadius / ParticleSpacing) + 1;
                int insideEllipsoid = 0;
                for (int y = -verticalExtent; y <= verticalExtent; y++)
                for (int z = -horizontalExtent; z <= horizontalExtent; z++)
                for (int x = -horizontalExtent; x <= horizontalExtent; x++)
                {
                    var position = new Vector3(x, y, z) * ParticleSpacing;
                    float distance = (position.x * position.x + position.z * position.z) / (horizontalRadius * horizontalRadius)
                        + position.y * position.y / (verticalRadius * verticalRadius);
                    candidates.Add((position, distance));
                    if (requestedParticleCount.HasValue && distance <= 1f) insideEllipsoid++;
                }
                if (!requestedParticleCount.HasValue || insideEllipsoid >= count) break;
                // Scale all axes by the cube root of the missing volume. The small margin
                // covers lattice rounding; repeat if the next grid still has too few points.
                float scale = Mathf.Pow(count / (float)insideEllipsoid, 1f / 3f) * 1.02f;
                horizontalRadius *= scale;
                verticalRadius *= scale;
            }
            // Break ties deterministically so a reset always creates the same trial.
            candidates.Sort((a, b) =>
            {
                int distance = a.distance.CompareTo(b.distance);
                if (distance != 0) return distance;
                int y = a.position.y.CompareTo(b.position.y);
                if (y != 0) return y;
                int z = a.position.z.CompareTo(b.position.z);
                return z != 0 ? z : a.position.x.CompareTo(b.position.x);
            });
            var random = new System.Random(165);
            initialPositions = new Vector4[count];
            initialVelocities = new Vector4[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 position = candidates[i].position;
                float dx = ((float)random.NextDouble() - 0.5f) * (0.14f / PreviousSpacing) * ParticleSpacing;
                float dz = ((float)random.NextDouble() - 0.5f) * (0.14f / PreviousSpacing) * ParticleSpacing;
                initialPositions[i] = new Vector4(
                    workMatCenterXZ.x + position.x + dx,
                    15f + position.y,
                    workMatCenterXZ.y + position.z + dz,
                    0f);
            }
        }
#endif
    }
}
