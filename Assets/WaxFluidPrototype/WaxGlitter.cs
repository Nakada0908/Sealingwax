using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxGlitterKind { None, Gold, Silver, Aurora }

    [Serializable]
    internal struct WaxGlitterBlend
    {
        [SerializeField] private WaxGlitterKind kind;
        [SerializeField, Range(0f, 10f)] private float percent;

        internal WaxGlitterBlend(WaxGlitterKind kind, float percent)
        {
            this.kind = kind;
            this.percent = percent;
        }

        internal Vector3Int UnitsPerBead => WaxGlitter.Units(kind, (float)WaxBeadMelting.GramsPerBead
            * Mathf.Clamp(percent, 0f, 10f) / 100f);
    }

    internal static class WaxGlitter
    {
        // One unit is 1 ng. Components are gold, silver and aurora throughout the CPU/GPU pipeline.
        private const int UnitsPerGram = 1_000_000_000;
        internal const int BufferStride = sizeof(int) * 3;
        internal const float ParticleMassInverse = 1f / ((float)WaxBeadMelting.GramsPerParticle * UnitsPerGram);
        internal const float DefaultAddedGrams = 0.015f;
        internal const float MaximumAddedGrams = 0.15f;
        internal const float DefaultDiffusion = 0.1f;
        internal const float DefaultStirringExchange = 8f;
        internal const float DefaultBrightness = 0.18f;
        internal const float DefaultTransmissionDepth = 2.4f; // mm
        internal const float MaxTransmissionDepth = 3.2f; // mm, covered by four interior taps
        internal const float DefaultAuroraShift = 1f;
        internal const float ReferenceConcentration = 0.04f;

        internal static Vector3Int Units(WaxGlitterKind kind, float grams)
        {
            if (kind == WaxGlitterKind.None || !(grams > 0f)) return Vector3Int.zero;
            int amount = (int)Math.Round((decimal)grams * UnitsPerGram);
            return kind switch
            {
                WaxGlitterKind.Gold => new Vector3Int(amount, 0, 0),
                WaxGlitterKind.Silver => new Vector3Int(0, amount, 0),
                WaxGlitterKind.Aurora => new Vector3Int(0, 0, amount),
                _ => Vector3Int.zero
            };
        }

        // Difference of cumulative integer shares. Splitting an emission into steps spends the same dose.
        internal static Vector3Int Portion(Vector3Int units, int index, int portions) => new(
            Share(units.x, index, portions), Share(units.y, index, portions), Share(units.z, index, portions));

        private static int Share(int units, int index, int portions)
            => (int)((long)units * (index + 1) / portions - (long)units * index / portions);
    }
}
