using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxThinSheetColor { Gold, Red }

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

        private readonly int[] sheets = new int[2];
        private long batchResiduePortions;
        private int mixedPortions;

        internal int Count => sheets[0] + sheets[1];
        internal int CountOf(WaxThinSheetColor color) => sheets[(int)color];
        internal decimal BatchResidueGrams => Grams(batchResiduePortions);
        internal decimal MixedGrams => Grams(mixedPortions);
        // One red–gold color. Gold is the complement of this red fraction.
        internal decimal MixedRedFraction { get; private set; }
        internal decimal MixedRedGrams => decimal.Round(MixedGrams * MixedRedFraction, 20);
        internal bool CanPrepareMixedBatch => mixedPortions >= BatchPortions;

        internal bool CanMake(int beads) => beads >= 1 && beads - 1 <= Capacity - Count
            && CanAddMixed(portionsPerBead);

        internal bool TryMake(WaxThinSheetColor color, int beads)
        {
            // Keep the batch atomic when its full yield will not fit.
            if (!CanMake(beads)) return false;
            sheets[(int)color] += beads - 1;
            int residue = portionsPerBead;
            batchResiduePortions += residue;
            AddSpoonPeel(residue, color == WaxThinSheetColor.Red ? (long)residue * WaxParticleColor.Units : 0);
            return true;
        }

        internal bool TryTake(WaxThinSheetColor color)
        {
            if (CountOf(color) == 0) return false;
            sheets[(int)color]--;
            return true;
        }

        internal bool TryCollectSpoonPeel(WaxFluidSimulation fluid, out int portions)
        {
            return fluid.TryCaptureSpoonPeel(out portions, out long redUnits, MixedCapacityPortions - mixedPortions)
                && AddSpoonPeel(portions, redUnits);
        }

        internal bool AddSpoonPeel(int portions, long redUnits)
            => portions > 0 && TryAddMixed(portions, redUnits / ((decimal)portions * WaxParticleColor.Units));

        private static int SealReturnBeads(bool fluorineCoated) => WaxBeadMelting.BeadsPerBatch - (fluorineCoated ? 0 : 1);

        internal static decimal SealReturnGrams(bool fluorineCoated)
            => SealReturnBeads(fluorineCoated) * WaxBeadMelting.GramsPerBead;

        internal decimal MeltUnsoldSeal(long sealRedUnits, bool fluorineCoated)
        {
            int portions = SealReturnBeads(fluorineCoated) * portionsPerBead;
            decimal sealColor = sealRedUnits / ((decimal)BatchPortions * WaxParticleColor.Units);
            return TryAddMixed(portions, sealColor) ? Grams(portions) : 0m;
        }

        internal bool TryPrepareMixedBatch(WaxBeadMelting batch, WaxGlitterKind addedKind = WaxGlitterKind.None,
            float addedGrams = 0f)
        {
            if (!CanPrepareMixedBatch) return false;
            int redUnits = (int)decimal.Round(MixedRedFraction * WaxParticleColor.Units);
            if (!batch.AddBatch(addedKind: addedKind, addedGrams: addedGrams, mixedRedUnits: redUnits)) return false;
            mixedPortions -= BatchPortions;
            if (mixedPortions == 0) MixedRedFraction = 0m;
            return true;
        }

        private bool CanAddMixed(int portions) => portions > 0 && portions <= MixedCapacityPortions - mixedPortions;

        private bool TryAddMixed(int portions, decimal redFraction)
        {
            if (!CanAddMixed(portions)) return false;
            MixedRedFraction = (MixedRedFraction * mixedPortions + redFraction * portions) / (mixedPortions + portions);
            mixedPortions += portions;
            return true;
        }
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

        internal WaxThinSheetColor Color { get; }
        internal float SplitX { get; }
        internal float Thickness { get; }
        internal float HeatingSeconds { get; }
        internal float ElapsedSeconds => heatingSteps * WaxFluidSimulation.StepSeconds;
        internal bool IsHeating { get; private set; }
        internal bool ReadyToPress => heatingSteps >= requiredHeatingSteps;

        internal WaxThinSheetPlacement(WaxThinSheetColor color, float splitX, float thickness, float heatingSeconds)
        {
            Color = color;
            SplitX = splitX;
            Thickness = Mathf.Clamp(thickness, MinThickness, MaxThickness);
            HeatingSeconds = Mathf.Clamp(heatingSeconds, MinHeatingSeconds, MaxHeatingSeconds);
            requiredHeatingSteps = Mathf.CeilToInt(HeatingSeconds / WaxFluidSimulation.StepSeconds);
        }

        internal bool TryStartHeating(WaxFluidSimulation fluid)
        {
            if (IsHeating || ReadyToPress) return false;
            fluid.SetEmbossHeating(true, SplitX);
            IsHeating = true;
            return true;
        }

        // Call after each completed fluid step so the last interval receives heat.
        internal void AdvanceHeating(WaxFluidSimulation fluid)
        {
            if (!IsHeating || ++heatingSteps < requiredHeatingSteps) return;
            fluid.SetEmbossHeating(false);
            IsHeating = false;
        }

        internal Vector4 ShaderShape => new(SplitX, Thickness, Color == WaxThinSheetColor.Red ? 1f : 0f, ReadyToPress ? 1f : 0f);
    }
}
