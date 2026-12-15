using UnityEngine;

namespace Sealingwax.Prototype
{
    // Red is an integer fraction; gold is its complement. Color never affects the fluid's properties.
    internal static class WaxParticleColor
    {
        // 24 fraction bits also let the very weak idle diffusion exchange sub-visible amounts.
        // Individual values are exactly representable as floats; CPU totals use long.
        internal const int Units = 1 << 24;
        // 仮: 静止時の拡散と、棒の付近で加算する交換速度 (/秒)。
        internal const float DefaultDiffusion = 0.005f;
        internal const float DefaultStirringExchange = 6f;
        // 仮: 表示・検証の許容差 (g)。交換自体は整数の加減算で総量を厳密に保存する。
        internal const decimal ToleranceGrams = 0.000001m;
        // 仮の表示色（赤／金）。
        internal static readonly Color Red = new(0.55f, 0.024f, 0.085f);
        internal static readonly Color Gold = new(0.83f, 0.51f, 0.08f);

        // Fixed recipe: two adjacent red beads, then three gold beads around the spoon.
        internal static int BeadRedUnits(int bead) => bead < 2 ? Units : 0;
        internal const long BatchRedUnits = 2L * WaxBeadMelting.ParticlesPerBead * Units;

        internal static decimal Grams(long units, decimal particleGrams = WaxBeadMelting.GramsPerParticle)
            => units * particleGrams / Units;
    }
}
