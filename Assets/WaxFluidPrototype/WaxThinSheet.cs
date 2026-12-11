using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxThinSheetColor { Gold, Red }

    internal sealed class WaxThinSheetStock
    {
        internal const int Capacity = 10;
        internal const int DefaultBeads = WaxBeadMelting.BeadsPerBatch;
        internal const int MaxBeads = Capacity + 1;

        private readonly int[] sheets = new int[2];
        private long batchResiduePortions;
        private long mixedPortions;
        private long mixedRedUnits;

        internal int Count => sheets[0] + sheets[1];
        internal int CountOf(WaxThinSheetColor color) => sheets[(int)color];
        internal decimal BatchResidueGrams => batchResiduePortions * WaxBeadMelting.GramsPerParticle;
        internal decimal MixedGrams => mixedPortions * WaxBeadMelting.GramsPerParticle;
        internal decimal MixedRedGrams => WaxParticleColor.Grams(mixedRedUnits);

        internal bool CanMake(int beads) => beads >= 1 && beads - 1 <= Capacity - Count;

        internal bool TryMake(WaxThinSheetColor color, int beads)
        {
            // Keep the batch atomic when its full yield will not fit.
            if (!CanMake(beads)) return false;
            sheets[(int)color] += beads - 1;
            const int residue = WaxBeadMelting.ParticlesPerBead;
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

        internal void AddSpoonPeel(int portions, long redUnits)
        {
            // Both red and its gold complement join the same mixed stock.
            mixedPortions += portions;
            mixedRedUnits += redUnits;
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
