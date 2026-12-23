using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxThinSheetStock
    {
        internal const int Capacity = 10;
        internal const int DefaultBeads = WaxBeadMelting.BeadsPerBatch;
        internal const int MaxBeads = Capacity + 1;
        internal const decimal MixedCapacityGrams = 15m;
        private int MixedCapacityPortions => (int)(MixedCapacityGrams * portionsPerBead / WaxBeadMelting.GramsPerBead);
        private int BatchPortions => WaxBeadMelting.BeadsPerBatch * portionsPerBead;
        private readonly int portionsPerBead;

        internal WaxThinSheetStock(int portionsPerBead = WaxBeadMelting.ParticlesPerBead)
        {
            this.portionsPerBead = portionsPerBead;
        }

        private decimal Grams(long portions) => WaxBeadMelting.GramsPerBead * portions / portionsPerBead;

        private readonly int[] sheets = new int[WaxParticleColor.PaletteCount];
        private long batchResiduePortions;
        private int mixedPortions;
        private int reservedReturnPortions;

        internal int Count
        {
            get
            {
                int total = 0;
                for (int i = 0; i < sheets.Length; i++) total += sheets[i];
                return total;
            }
        }

        internal int CountOf(int paletteIndex) => sheets[WaxParticleColor.ClampPaletteIndex(paletteIndex)];
        internal decimal BatchResidueGrams => Grams(batchResiduePortions);
        internal decimal MixedGrams => Grams(mixedPortions);
        // Single linear RGB weighted average across all wax returned to the mixed stock.
        internal decimal MixedR { get; private set; }
        internal decimal MixedG { get; private set; }
        internal decimal MixedB { get; private set; }
        internal Vector3Int MixedColorUnits => new(
            (int)decimal.Round(MixedR * WaxParticleColor.Units),
            (int)decimal.Round(MixedG * WaxParticleColor.Units),
            (int)decimal.Round(MixedB * WaxParticleColor.Units));
        internal bool CanPrepareMixedBatch => mixedPortions >= BatchPortions;

        internal bool CanMake(int beads) => beads >= 1 && beads - 1 <= Capacity - Count
            && CanAddMixed(portionsPerBead);

        internal bool TryMake(int paletteIndex, int beads)
        {
            // Keep the batch atomic when its full yield will not fit.
            if (!CanMake(beads)) return false;
            int index = WaxParticleColor.ClampPaletteIndex(paletteIndex);
            sheets[index] += beads - 1;
            int residue = portionsPerBead;
            batchResiduePortions += residue;
            AddSpoonPeel(residue, WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(index), residue));
            return true;
        }

        internal bool TryTake(int paletteIndex)
        {
            int index = WaxParticleColor.ClampPaletteIndex(paletteIndex);
            if (sheets[index] == 0) return false;
            sheets[index]--;
            return true;
        }

        internal bool TryReturn(int paletteIndex)
        {
            if (Count >= Capacity) return false;
            sheets[WaxParticleColor.ClampPaletteIndex(paletteIndex)]++;
            return true;
        }

        internal bool TryCollectSpoonPeel(WaxFluidSimulation fluid, out int portions)
        {
            if (fluid.IsPresetWax)
            {
                portions = 0;
                return false;
            }
            // A successful peel closes the batch, freeing its return reservation.
            if (!fluid.TryCaptureSpoonPeel(out portions, out WaxColorTotals colorUnits, MixedCapacityPortions - mixedPortions))
                return false;
            reservedReturnPortions = 0;
            return AddSpoonPeel(portions, colorUnits);
        }

        internal bool AddSpoonPeel(int portions, WaxColorTotals colorUnits)
        {
            if (portions <= 0) return false;
            decimal denom = (decimal)portions * WaxParticleColor.Units;
            return TryAddMixed(portions, colorUnits.R / denom, colorUnits.G / denom, colorUnits.B / denom);
        }

        private static int SealReturnBeads(bool fluorineCoated) => WaxBeadMelting.BeadsPerBatch - (fluorineCoated ? 0 : 1);

        internal static decimal SealReturnGrams(bool fluorineCoated)
            => SealReturnBeads(fluorineCoated) * WaxBeadMelting.GramsPerBead;

        internal decimal MeltUnsoldSeal(WaxColorTotals sealColorUnits, bool fluorineCoated)
        {
            int portions = SealReturnBeads(fluorineCoated) * portionsPerBead;
            decimal denom = (decimal)BatchPortions * WaxParticleColor.Units;
            return TryAddMixed(portions, sealColorUnits.R / denom, sealColorUnits.G / denom, sealColorUnits.B / denom)
                ? Grams(portions) : 0m;
        }

        internal bool TryPrepareMixedBatch(WaxBeadMelting batch, WaxGlitterKind addedKind = WaxGlitterKind.None,
            float addedGrams = 0f, bool reserveReturn = false)
        {
            if (!CanPrepareMixedBatch) return false;
            Vector3Int colorUnits = MixedColorUnits;
            if (!batch.AddBatch(addedKind: addedKind, addedGrams: addedGrams, mixedColorUnits: colorUnits)) return false;
            mixedPortions -= BatchPortions;
            if (reserveReturn) reservedReturnPortions = BatchPortions;
            if (mixedPortions == 0) MixedR = MixedG = MixedB = 0m;
            return true;
        }

        internal void ReturnMixedBatchRemainder(int portions, Vector3Int colorUnits)
        {
            reservedReturnPortions = 0;
            if (portions == 0) return;
            if (!AddSpoonPeel(portions, WaxColorTotals.FromUnits(colorUnits, portions)))
                throw new InvalidOperationException("The reserved mixed wax return does not fit.");
        }

        private bool CanAddMixed(int portions)
            => portions > 0 && portions <= MixedCapacityPortions - mixedPortions - reservedReturnPortions;

        private bool TryAddMixed(int portions, decimal r, decimal g, decimal b)
        {
            if (!CanAddMixed(portions)) return false;
            int total = mixedPortions + portions;
            MixedR = (MixedR * mixedPortions + r * portions) / total;
            MixedG = (MixedG * mixedPortions + g * portions) / total;
            MixedB = (MixedB * mixedPortions + b * portions) / total;
            mixedPortions = total;
            return true;
        }
    }

    internal enum WaxSheetSize { Small, Medium, Large }

    internal static class WaxSheetSizes
    {
        internal static float DiameterMm(WaxSheetSize size) => size switch
        {
            WaxSheetSize.Small => 16f,
            WaxSheetSize.Large => 28f,
            _ => 22f
        };

        internal static float RadiusMm(WaxSheetSize size) => DiameterMm(size) * 0.5f;

        internal static string Label(WaxSheetSize size) => size switch
        {
            WaxSheetSize.Small => "小",
            WaxSheetSize.Large => "大",
            _ => "中"
        };

        internal static float NormalizeSeed(int seed)
            => unchecked((uint)seed * 0x9e3779b9u) / (float)uint.MaxValue * 100f;
    }

    internal readonly struct WaxThinSheetShaderData : IEquatable<WaxThinSheetShaderData>
    {
        internal readonly Vector4 Shape;
        internal readonly Vector4 Color;
        internal readonly Vector4 Contour;
        internal readonly Vector4 Style;
        // Immutable per placement: linear RGB and the cumulative end of each color band.
        internal readonly Vector4[] MarbleColors;
        internal int MarbleColorCount => MarbleColors?.Length ?? 0;
        internal Vector4 MarbleA => MarbleColorCount >= 2 ? MarbleColors[0] : Vector4.zero;
        internal Vector4 MarbleB => MarbleColorCount >= 2 ? MarbleColors[1] : Vector4.zero;
        internal Vector4 MarbleC => MarbleColorCount >= 3 ? MarbleColors[2] : Vector4.zero;

        internal WaxThinSheetShaderData(Vector4 shape, Vector4 color, Vector4 contour, Vector4 style,
            Vector4[] marbleColors = null)
        {
            Shape = shape;
            Color = color;
            Contour = contour;
            Style = style;
            MarbleColors = marbleColors;
        }

        public bool Equals(WaxThinSheetShaderData other)
            => Shape.Equals(other.Shape)
            && Color.Equals(other.Color)
            && Contour.Equals(other.Contour)
            && Style.Equals(other.Style)
            && ReferenceEquals(MarbleColors, other.MarbleColors);

        public override bool Equals(object obj) => obj is WaxThinSheetShaderData other && Equals(other);

        public override int GetHashCode()
            => HashCode.Combine(Shape, Color, Contour, Style, MarbleColors);
    }

    internal sealed class WaxThinSheetPlacement
    {
        internal const float MinThickness = 0.10f; // mm
        internal const float MaxThickness = 0.30f;
        internal const float DefaultThickness = 0.20f;
        internal const float MinHeatingSeconds = 0.5f;
        internal const float MaxHeatingSeconds = 3f;
        internal const float DefaultHeatingSeconds = 1f;

        private int heatingSteps;
        private readonly int requiredHeatingSteps;

        internal int PaletteIndex { get; }
        internal Color LinearColor => WaxParticleColor.PaletteColor(PaletteIndex);
        internal float SplitX { get; }
        internal float CenterZ { get; }
        internal WaxSheetSize? Size { get; set; }
        internal int Seed { get; }
        internal float Thickness { get; }
        internal float HeatingSeconds { get; }
        internal float ElapsedSeconds => heatingSteps * WaxFluidSimulation.StepSeconds;
        internal bool IsHeating { get; private set; }
        internal bool ReadyToPress => heatingSteps >= requiredHeatingSteps;

        internal WaxThinSheetPlacement(int paletteIndex, float splitX, float thickness, float heatingSeconds)
            : this(paletteIndex, splitX, thickness, heatingSeconds, 0f, null, 0)
        {
        }

        internal WaxThinSheetPlacement(int paletteIndex, float splitX, float thickness, float heatingSeconds,
            float centerZ, WaxSheetSize? size, int seed)
        {
            PaletteIndex = WaxParticleColor.ClampPaletteIndex(paletteIndex);
            SplitX = splitX;
            CenterZ = centerZ;
            Size = size;
            Seed = seed;
            Thickness = Mathf.Clamp(thickness, MinThickness, MaxThickness);
            HeatingSeconds = Mathf.Clamp(heatingSeconds, MinHeatingSeconds, MaxHeatingSeconds);
            requiredHeatingSteps = Mathf.CeilToInt(HeatingSeconds / WaxFluidSimulation.StepSeconds);
        }

        internal bool TryStartHeating(WaxFluidSimulation fluid)
        {
            if (IsHeating || ReadyToPress) return false;
            fluid.SetEmbossHeating(true);
            IsHeating = true;
            return true;
        }

        internal void CompleteHeatingInstantlyForDebug(WaxFluidSimulation fluid)
        {
            fluid.InstantEmbossMeltForDebug();
            heatingSteps = requiredHeatingSteps;
            IsHeating = false;
        }

        // Call after each completed fluid step so the last interval receives heat.
        internal void AdvanceHeating(WaxFluidSimulation fluid)
        {
            if (!IsHeating || ++heatingSteps < requiredHeatingSteps) return;
            fluid.SetEmbossHeating(false);
            IsHeating = false;
        }

        internal Vector4 ShaderShape => new(SplitX, Thickness, 1f, ReadyToPress ? 1f : 0f);
        internal Vector4 ShaderColor => new(LinearColor.r, LinearColor.g, LinearColor.b, 1f);
        internal WaxThinSheetShaderData ShaderData
        {
            get
            {
                if (Size is WaxSheetSize activeSize)
                {
                    var contour = new Vector4(SplitX, CenterZ, WaxSheetSizes.RadiusMm(activeSize),
                        WaxSheetSizes.NormalizeSeed(Seed));
                    var style = new Vector4(WaxPoolFilmPlacement.NormalCoverage, 0f, 0f, 0f);
                    return new WaxThinSheetShaderData(ShaderShape, ShaderColor, contour, style);
                }
                return new WaxThinSheetShaderData(ShaderShape, ShaderColor, Vector4.zero,
                    new Vector4(1f, 0f, 0f, 0f));
            }
        }
    }
}
