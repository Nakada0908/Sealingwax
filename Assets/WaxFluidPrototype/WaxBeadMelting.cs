using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // CPU phase state. Integer portions prevent fractional particles or accumulated mass drift.
    internal sealed class WaxBeadMelting
    {
        internal const int BeadsPerBatch = 5;
        internal const int MaximumBeads = 8;
        // 0.75 mm 格子で1粒子 = 0.0003 g、既定の1シール = 5,000粒子。
        internal const int ParticlesPerBead = 1000;
        internal const int FineParticlesPerBead = 3375;
        internal const int DefaultBatchParticles = BeadsPerBatch * ParticlesPerBead;
        internal const int MaximumParticles = MaximumBeads * ParticlesPerBead;
        // 実測は六角形0.3g、ヒマワリ0.25g。試作は全種類とも1封1.5gを5等分する。
        internal const decimal GramsPerBead = 0.3m;
        internal const decimal GramsPerParticle = GramsPerBead / ParticlesPerBead;
        internal const decimal BatchGrams = BeadsPerBatch * GramsPerBead;

        // 仮の温度 (℃)、融解速度 (粒子/ビーズ/秒)。実物の物性ではない。
        internal const float AmbientTemperature = WaxThermalModel.AmbientTemperature;
        private float MeltParticlesPerSecond => PortionsPerBead / 10f;
        // The loose dose is already in the spoon at preparation. The first 20% of
        // each bead picks up its share as wax melts.
        private int PortionsPickingUpAddedGlitter => PortionsPerBead / 5;
        internal int PortionsPerBead { get; }
        internal int BatchParticleCount => PortionsPerBead * ActiveBeadCount;

        internal WaxBeadMelting(int portionsPerBead = ParticlesPerBead)
        {
            PortionsPerBead = portionsPerBead;
            Array.Copy(WaxParticleColor.DefaultBeadPaletteIndices, beadPaletteIndices, BeadsPerBatch);
        }

        private readonly int[] remaining = new int[MaximumBeads];
        private readonly float[] meltCredit = new float[MaximumBeads];
        private readonly Vector3Int[] addedGlitterByBead = new Vector3Int[MaximumBeads];
        private readonly int[] beadPaletteIndices = new int[MaximumBeads];
        private readonly Vector2?[] beadEmissionOrigins = new Vector2?[MaximumBeads];
        internal int ActiveBeadCount { get; private set; } = BeadsPerBatch;
        private Vector3Int builtInGlitterPerBead;

        internal bool HasBatch { get; private set; }
        internal bool Heating { get; set; }
        internal float TemperatureLimit { get; set; } = WaxThermalModel.DefaultTemperatureLimit;
        internal float HeatingExchange { get; set; } = WaxThermalModel.DefaultSpoonHeatingExchange;
        internal float Temperature { get; private set; } = AmbientTemperature;
        internal float SpoonTemperature { get; private set; } = AmbientTemperature;
        internal Vector3Int? MixedColorUnits { get; private set; }
        internal WaxColorTotals InputColorUnits
        {
            get
            {
                if (!HasBatch) return WaxColorTotals.Zero;
                if (MixedColorUnits is Vector3Int mixed)
                    return WaxColorTotals.FromUnits(mixed, BatchParticleCount);
                WaxColorTotals total = WaxColorTotals.Zero;
                for (int bead = 0; bead < ActiveBeadCount; bead++)
                    total += WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(beadPaletteIndices[bead]), PortionsPerBead);
                return total;
            }
        }
        internal decimal InputGrams => HasBatch ? ActiveBeadCount * GramsPerBead : 0m;
        internal int RemainingPortions
        {
            get
            {
                int portions = 0;
                foreach (int amount in remaining) portions += amount;
                return portions;
            }
        }
        internal decimal SolidGrams => GramsPerBead * RemainingPortions / PortionsPerBead;

        // Each bead is removed from the CPU phase only after its whole remainder
        // has been appended to the solver, as with ordinary melt emission.
        internal bool ReleaseRemaining(Func<int, int, int, bool> emit)
        {
            for (int bead = 0; bead < ActiveBeadCount; bead++)
            {
                int count = remaining[bead];
                if (count == 0) continue;
                if (!emit(bead, PortionsPerBead - count, count)) return false;
                remaining[bead] = 0;
                meltCredit[bead] = 0f;
            }
            return true;
        }

        internal int RemainingParticles(int bead) => remaining[bead];
        internal int BeadPaletteIndex(int bead) => beadPaletteIndices[bead];
        internal Vector2? BeadEmissionOrigin(int bead) => beadEmissionOrigins[bead];
        internal void SetBeadPaletteIndex(int bead, int paletteIndex)
            => beadPaletteIndices[bead] = WaxParticleColor.ClampPaletteIndex(paletteIndex);
        internal Vector3Int ColorUnitsForBead(int bead)
            => MixedColorUnits ?? WaxParticleColor.PaletteUnits(beadPaletteIndices[bead]);

        internal bool AddBatch(WaxGlitterBlend blend = default, WaxGlitterKind addedKind = WaxGlitterKind.None,
            float addedGrams = 0f, Vector3Int? mixedColorUnits = null, int[] paletteIndices = null,
            Vector2?[] emissionOrigins = null)
        {
            if (HasBatch)
            {
                return false;
            }
            if (paletteIndices != null)
            {
                if (paletteIndices.Length < 1 || paletteIndices.Length > MaximumBeads) return false;
                ActiveBeadCount = paletteIndices.Length;
                for (int i = 0; i < ActiveBeadCount; i++)
                    beadPaletteIndices[i] = WaxParticleColor.ClampPaletteIndex(paletteIndices[i]);
            }
            else
            {
                ActiveBeadCount = BeadsPerBatch;
            }
            Array.Clear(beadEmissionOrigins, 0, beadEmissionOrigins.Length);
            if (emissionOrigins != null)
            {
                int count = Math.Min(ActiveBeadCount, emissionOrigins.Length);
                for (int i = 0; i < count; i++)
                {
                    if (emissionOrigins[i] is Vector2 origin)
                        beadEmissionOrigins[i] = WaxMeltingStage.ClampDropPoint(origin);
                }
            }
            HasBatch = true;
            MixedColorUnits = mixedColorUnits;
            builtInGlitterPerBead = blend.UnitsPerBead;
            Vector3Int added = WaxGlitter.Units(addedKind, Mathf.Clamp(addedGrams, 0f, WaxGlitter.MaximumAddedGrams));
            for (int bead = 0; bead < ActiveBeadCount; bead++)
            {
                remaining[bead] = PortionsPerBead;
                addedGlitterByBead[bead] = WaxGlitter.Portion(added, bead, ActiveBeadCount);
            }
            return true;
        }

        internal Vector3Int GlitterForPortion(int bead, int portion)
        {
            Vector3Int units = WaxGlitter.Portion(builtInGlitterPerBead, portion, PortionsPerBead);
            if (portion < PortionsPickingUpAddedGlitter)
                units += WaxGlitter.Portion(addedGlitterByBead[bead], portion, PortionsPickingUpAddedGlitter);
            return units;
        }

        internal void Reset()
        {
            HasBatch = false;
            ActiveBeadCount = BeadsPerBatch;
            MixedColorUnits = null;
            Heating = false;
            Temperature = AmbientTemperature;
            SpoonTemperature = AmbientTemperature;
            Array.Clear(remaining, 0, remaining.Length);
            Array.Clear(meltCredit, 0, meltCredit.Length);
            Array.Clear(addedGlitterByBead, 0, addedGlitterByBead.Length);
            Array.Clear(beadEmissionOrigins, 0, beadEmissionOrigins.Length);
            builtInGlitterPerBead = Vector3Int.zero;
        }

        // emit(bead, first portion, count) commits particles to the actual solver before solid is removed.
        internal void Step(float seconds, WaxKind kind, Func<int, int, int, bool> emit)
        {
            if (seconds <= 0f)
            {
                return;
            }
            // 仮: ヒーター→スプーン→ビーズ。スプーンを加熱・冷却してから接触熱を伝える。
            float target = Heating ? TemperatureLimit : AmbientTemperature;
            float rate = Heating ? HeatingExchange : WaxThermalModel.SpoonCoolingExchange;
            SpoonTemperature = Math.Min(TemperatureLimit,
                target + (SpoonTemperature - target) * (float)Math.Exp(-rate * seconds));
            Temperature = Math.Min(TemperatureLimit,
                WaxThermalModel.Exchange(Temperature, SpoonTemperature, WaxThermalModel.SpoonExchange, seconds));
            // 加熱中にビーズが選択中の蝋の融点に達したら粒子を放出する。
            if (!HasBatch || !Heating || Temperature < WaxThermalModel.MeltingTemperature(kind))
            {
                return;
            }

            for (int bead = 0; bead < ActiveBeadCount; bead++)
            {
                if (remaining[bead] == 0)
                {
                    continue;
                }
                meltCredit[bead] = Math.Min(remaining[bead], meltCredit[bead] + MeltParticlesPerSecond * seconds);
                int count = (int)meltCredit[bead];
                if (count == 0 || !emit(bead, PortionsPerBead - remaining[bead], count))
                {
                    continue;
                }
                remaining[bead] -= count;
                meltCredit[bead] -= count;
            }
        }
    }
}
