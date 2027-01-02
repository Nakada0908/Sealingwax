using System;
using System.Collections.Generic;
using System.Linq;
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

        // 各ビーズ内で同じ種類の粒子を連続させ、放出済みの先頭から残量を減らす。
        private sealed class KindPortions
        {
            internal readonly WaxKind? Kind;
            internal readonly int[] End;
            internal readonly int[] Remaining;
            internal readonly float[] MeltCredit;

            internal KindPortions(WaxKind? kind, int beads)
            {
                Kind = kind;
                End = new int[beads];
                Remaining = new int[beads];
                MeltCredit = new float[beads];
            }
        }

        private KindPortions[] portionsByKind = Array.Empty<KindPortions>();
        private readonly Vector3Int[] addedGlitterByBead = new Vector3Int[MaximumBeads];
        private readonly int[] beadPaletteIndices = new int[MaximumBeads];
        private readonly string[] beadShapeIds = new string[MaximumBeads];
        private readonly Vector3Int?[] beadLotColors = new Vector3Int?[MaximumBeads];
        private readonly WaxLot[] trayBeads = new WaxLot[MaximumBeads];
        private readonly IReadOnlyDictionary<WaxKind, decimal>[] beadKindRatios =
            new IReadOnlyDictionary<WaxKind, decimal>[MaximumBeads];
        private readonly Vector2?[] beadEmissionOrigins = new Vector2?[MaximumBeads];
        internal int ActiveBeadCount { get; private set; } = BeadsPerBatch;
        internal int LoadedBeadCount => HasBatch ? ActiveBeadCount : 0;
        internal int DemoBeadCount { get; private set; }
        internal bool HasTrayBeads => LoadedBeadCount > DemoBeadCount;
        private Vector3Int builtInGlitterPerBead;

        internal bool HasBatch { get; private set; }
        internal bool IsMixed => portionsByKind.Length > 1;
        internal bool Heating { get; set; }
        internal float TemperatureLimit { get; set; } = WaxThermalModel.DefaultTemperatureLimit;
        internal float HeatingExchange { get; set; } = WaxThermalModel.DefaultSpoonHeatingExchange;
        internal float Temperature { get; private set; } = AmbientTemperature;
        internal float SpoonTemperature { get; private set; } = AmbientTemperature;
        private double mixedSpoonTemperature;
        internal Vector3Int? MixedColorUnits { get; private set; }
        internal WaxColorTotals InputColorUnits
        {
            get
            {
                if (!HasBatch) return WaxColorTotals.Zero;
                WaxColorTotals total = WaxColorTotals.Zero;
                for (int bead = 0; bead < ActiveBeadCount; bead++)
                    total += WaxColorTotals.FromUnits(ColorUnitsForBead(bead), PortionsPerBead);
                return total;
            }
        }
        internal decimal InputGrams => HasBatch ? ActiveBeadCount * GramsPerBead : 0m;
        internal int RemainingPortions
        {
            get
            {
                int portions = 0;
                for (int bead = 0; bead < ActiveBeadCount; bead++) portions += RemainingParticles(bead);
                return portions;
            }
        }
        internal decimal SolidGrams => GramsPerBead * RemainingPortions / PortionsPerBead;

        // Each remaining range is removed only after it has been appended to the solver.
        internal bool ReleaseRemaining(Func<int, int, int, bool> emit)
        {
            for (int bead = 0; bead < ActiveBeadCount; bead++)
            {
                foreach (var portions in portionsByKind)
                {
                    int count = portions.Remaining[bead];
                    if (count == 0) continue;
                    if (!emit(bead, portions.End[bead] - count, count)) return false;
                    portions.Remaining[bead] = 0;
                    portions.MeltCredit[bead] = 0f;
                }
            }
            return true;
        }

        internal int RemainingParticles(int bead)
        {
            if (bead >= ActiveBeadCount) return 0;
            int count = 0;
            foreach (var portions in portionsByKind) count += portions.Remaining[bead];
            return count;
        }

        internal int RemainingForKind(WaxKind kind)
        {
            foreach (var portions in portionsByKind)
                if (portions.Kind == kind) return portions.Remaining.Sum();
            return 0;
        }

        internal WaxKind KindForPortion(int bead, int portion, WaxKind fallback)
        {
            foreach (var portions in portionsByKind)
                if (portion < portions.End[bead]) return portions.Kind ?? fallback;
            throw new ArgumentOutOfRangeException(nameof(portion));
        }
        internal int BeadPaletteIndex(int bead) => beadPaletteIndices[bead];
        internal string ShapeIdForBead(int bead) => WaxShopCatalog.NormalizeShapeId(beadShapeIds[bead]);
        internal IReadOnlyDictionary<WaxKind, decimal> KindRatiosForBead(int bead) => beadKindRatios[bead];
        internal Vector2? BeadEmissionOrigin(int bead) => beadEmissionOrigins[bead];
        internal bool TrySetBeadEmissionOrigin(int bead, Vector2 localXZ)
        {
            if (!HasBatch || bead < 0 || bead >= ActiveBeadCount) return false;
            if (RemainingParticles(bead) < PortionsPerBead) return false;
            if (!WaxMeltingStage.IsWithinSpoonBowl(localXZ)) return false;
            beadEmissionOrigins[bead] = WaxMeltingStage.ClampDropPoint(localXZ);
            return true;
        }
        internal Vector3Int ColorUnitsForBead(int bead)
            => beadLotColors[bead] ?? MixedColorUnits ?? WaxParticleColor.PaletteUnits(beadPaletteIndices[bead]);

        internal bool AddBatch(WaxGlitterBlend blend = default, WaxGlitterKind addedKind = WaxGlitterKind.None,
            float addedGrams = 0f, Vector3Int? mixedColorUnits = null, int[] paletteIndices = null,
            Vector2?[] emissionOrigins = null, IReadOnlyDictionary<WaxKind, decimal> kindRatios = null,
            string[] shapeIds = null)
        {
            if (HasBatch)
            {
                return false;
            }
            int beads = paletteIndices?.Length ?? BeadsPerBatch;
            if (beads < 1 || beads > MaximumBeads) return false;
            var allocation = AllocateKinds(kindRatios, beads);
            if (allocation == null) return false;
            portionsByKind = allocation;
            mixedSpoonTemperature = SpoonTemperature;
            ActiveBeadCount = beads;
            DemoBeadCount = beads;
            Array.Fill(beadKindRatios, kindRatios, 0, beads);
            if (paletteIndices != null)
            {
                for (int i = 0; i < ActiveBeadCount; i++)
                    beadPaletteIndices[i] = WaxParticleColor.ClampPaletteIndex(paletteIndices[i]);
            }
            Array.Clear(beadShapeIds, 0, beadShapeIds.Length);
            if (shapeIds != null)
                Array.Copy(shapeIds, beadShapeIds, Math.Min(ActiveBeadCount, shapeIds.Length));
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
                addedGlitterByBead[bead] = WaxGlitter.Portion(added, bead, ActiveBeadCount);
            }
            return true;
        }

        internal bool TryAddLot(WaxLot lot, int count, WaxKind fallback, Func<WaxLot[]> consume)
        {
            int start = LoadedBeadCount;
            if (count < 1 || count > MaximumBeads - start) return false;
            var added = AllocateKinds(lot.KindRatios, count);
            if (added == null) return false;
            Vector3Int color = WaxParticleColor.ToUnits(lot.MeanColor);

            // 保存前に追加分を準備し、既存の粒の残量と融解の端数を引き継ぐ。
            var combined = new Dictionary<WaxKind, KindPortions>();
            void CopyPortions(KindPortions[] source, int offset)
            {
                foreach (var portions in source)
                {
                    WaxKind kind = portions.Kind ?? fallback;
                    if (!combined.TryGetValue(kind, out var target))
                    {
                        target = new KindPortions(kind, start + count);
                        combined.Add(kind, target);
                    }
                    Array.Copy(portions.End, 0, target.End, offset, portions.End.Length);
                    Array.Copy(portions.Remaining, 0, target.Remaining, offset, portions.Remaining.Length);
                    Array.Copy(portions.MeltCredit, 0, target.MeltCredit, offset, portions.MeltCredit.Length);
                }
            }
            CopyPortions(portionsByKind, 0);
            CopyPortions(added, start);
            var allocation = combined.Values.OrderBy(portions => portions.Kind).ToArray();
            var beads = consume();
            if (beads == null) return false;

            if (!IsMixed) mixedSpoonTemperature = SpoonTemperature;
            portionsByKind = allocation;
            ActiveBeadCount = start + count;
            HasBatch = true;
            Array.Copy(beads, 0, trayBeads, start, count);
            Array.Fill(beadShapeIds, lot.ShapeId, start, count);
            Array.Fill(beadLotColors, color, start, count);
            Array.Fill(beadKindRatios, lot.KindRatios, start, count);
            return true;
        }

        internal bool TryReturnTrayBeads(Func<IReadOnlyList<WaxLot>, bool> returnToStock)
        {
            if (!HasTrayBeads) return true;
            var unmelted = new List<WaxLot>();
            for (int bead = DemoBeadCount; bead < LoadedBeadCount; bead++)
            {
                if (trayBeads[bead] != null && RemainingParticles(bead) == PortionsPerBead)
                    unmelted.Add(trayBeads[bead]);
            }
            if (unmelted.Count == 0) return true;
            if (!returnToStock(unmelted)) return false;
            Array.Clear(trayBeads, 0, trayBeads.Length);
            return true;
        }

        private KindPortions[] AllocateKinds(IReadOnlyDictionary<WaxKind, decimal> ratios, int beads)
        {
            int total = beads * PortionsPerBead;
            if (ratios == null)
            {
                var single = new KindPortions(null, beads);
                Array.Fill(single.End, PortionsPerBead);
                Array.Fill(single.Remaining, PortionsPerBead);
                return new[] { single };
            }

            if (ratios.Any(pair => pair.Value < 0m || !Enum.IsDefined(typeof(WaxKind), pair.Key))) return null;
            decimal sum = ratios.Values.Sum();
            if (sum == 0m) return null;
            var quotas = ratios.Where(pair => pair.Value > 0m)
                .Select(pair => (Kind: pair.Key, Exact: pair.Value * total / sum))
                .OrderByDescending(item => item.Exact - decimal.Truncate(item.Exact))
                .ThenBy(item => item.Kind).ToArray();
            int extra = total - quotas.Sum(item => (int)item.Exact);
            var counts = quotas.Select((item, index) =>
                (item.Kind, Count: (int)item.Exact + (index < extra ? 1 : 0)));

            // 累計をビーズ数で割り、端数も含めて各ビーズの容量を揃える。
            var result = new List<KindPortions>();
            int assigned = 0;
            foreach (var item in counts.OrderBy(item => item.Kind))
            {
                if (item.Count == 0) continue;
                var portions = new KindPortions(item.Kind, beads);
                for (int bead = 0; bead < beads; bead++)
                {
                    int start = (assigned + bead) / beads;
                    portions.End[bead] = (assigned + item.Count + bead) / beads;
                    portions.Remaining[bead] = portions.End[bead] - start;
                }
                assigned += item.Count;
                result.Add(portions);
            }
            return result.ToArray();
        }

        internal Vector3Int GlitterForPortion(int bead, int portion, int? emittedPortion = null)
        {
            if (bead >= DemoBeadCount) return Vector3Int.zero;
            Vector3Int units = WaxGlitter.Portion(builtInGlitterPerBead, portion, PortionsPerBead);
            int pickup = IsMixed ? emittedPortion ?? portion : portion;
            if (pickup < PortionsPickingUpAddedGlitter)
                units += WaxGlitter.Portion(addedGlitterByBead[bead], pickup, PortionsPickingUpAddedGlitter);
            return units;
        }

        internal void Reset()
        {
            HasBatch = false;
            ActiveBeadCount = BeadsPerBatch;
            DemoBeadCount = 0;
            MixedColorUnits = null;
            Heating = false;
            Temperature = AmbientTemperature;
            SpoonTemperature = AmbientTemperature;
            portionsByKind = Array.Empty<KindPortions>();
            Array.Clear(addedGlitterByBead, 0, addedGlitterByBead.Length);
            Array.Clear(beadShapeIds, 0, beadShapeIds.Length);
            Array.Clear(beadLotColors, 0, beadLotColors.Length);
            Array.Clear(trayBeads, 0, trayBeads.Length);
            Array.Clear(beadKindRatios, 0, beadKindRatios.Length);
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
            if (IsMixed)
            {
                // 固定ステップの丸めで、上限と同じ融点の直前に温度が停滞するのを防ぐ。
                mixedSpoonTemperature = Math.Min(TemperatureLimit,
                    target + (mixedSpoonTemperature - target) * Math.Exp(-rate * seconds));
                SpoonTemperature = (float)mixedSpoonTemperature;
            }
            else
            {
                SpoonTemperature = Math.Min(TemperatureLimit,
                    target + (SpoonTemperature - target) * (float)Math.Exp(-rate * seconds));
            }
            Temperature = Math.Min(TemperatureLimit,
                WaxThermalModel.Exchange(Temperature, SpoonTemperature, WaxThermalModel.SpoonExchange, seconds));
            if (!HasBatch || !Heating) return;

            // 単一種は従来のビーズ温度、混合時はスプーン温度で種類ごとに判定する。
            float gateTemperature = IsMixed ? SpoonTemperature : Temperature;
            for (int bead = 0; bead < ActiveBeadCount; bead++)
            {
                int eligible = 0;
                foreach (var portions in portionsByKind)
                {
                    if (portions.Remaining[bead] > 0 &&
                        gateTemperature >= WaxThermalModel.MeltingTemperature(portions.Kind ?? kind))
                        eligible += portions.Remaining[bead];
                }
                if (eligible == 0) continue;

                // 融点に達した種類でビーズの融解速度を共有する。
                float budget = MeltParticlesPerSecond * seconds;
                foreach (var portions in portionsByKind)
                {
                    int remaining = portions.Remaining[bead];
                    if (remaining == 0 ||
                        gateTemperature < WaxThermalModel.MeltingTemperature(portions.Kind ?? kind)) continue;
                    float share = remaining == eligible ? budget : budget * remaining / eligible;
                    float credit = Math.Min(remaining, portions.MeltCredit[bead] + share);
                    int count = (int)credit;
                    if (count > 0 && emit(bead, portions.End[bead] - remaining, count))
                    {
                        portions.Remaining[bead] -= count;
                        credit -= count;
                    }
                    portions.MeltCredit[bead] = credit;
                }
            }
        }
    }
}
