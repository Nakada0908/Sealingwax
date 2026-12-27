using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal readonly struct WaxSpoonFilmColor
    {
        internal readonly Vector3Int Units;
        internal readonly float Fraction;

        internal WaxSpoonFilmColor(Vector3Int units, float fraction)
        {
            Units = units;
            Fraction = fraction;
        }
    }

    // One completed pour generates one sheet directly from the spoon residue particle count.
    // Sheet thickness is uniform (WaxSpoonFilmGrade abolished in item 185).
    internal sealed class WaxSpoonFilm
    {
        // 暫定値（項目185）: 1バッチ＝5ビーズ×1000粒子（Standard）に対し、
        // 膜状に残る量は数十〜数百粒子のオーダーという見積もり。
        // 実プレイで残量デバッグ表示を確認しながら調整する。
        internal const int MinResidueParticles = 40;
        internal const int MediumSizeMinParticles = 150;
        internal const int LargeSizeMinParticles = 400;
        private const float MarbleBlendHalfWidth = 0.015f;

        private static readonly IReadOnlyDictionary<WaxKind, int> EmptyKindCounts = new Dictionary<WaxKind, int>();
        private static readonly IReadOnlyDictionary<WaxKind, decimal> EmptyKindRatios = new Dictionary<WaxKind, decimal>();

        internal readonly WaxSpoonFilmColor[] Colors;
        internal readonly int MarbleSeed;
        internal readonly WaxSheetSize Size;
        internal readonly int ResidueParticleCount;
        internal readonly DateTime CreatedAtUtc;
        internal readonly Vector3Int GlitterUnits;
        internal readonly IReadOnlyDictionary<WaxKind, int> KindCounts;
        internal readonly IReadOnlyDictionary<WaxKind, decimal> KindRatios;

        private WaxSpoonFilm(WaxSpoonFilmColor[] colors, int marbleSeed, WaxSheetSize size,
            int residueParticleCount, DateTime createdAtUtc,
            IReadOnlyDictionary<WaxKind, int> kindCounts,
            IReadOnlyDictionary<WaxKind, decimal> kindRatios,
            Vector3Int glitterUnits)
        {
            Colors = colors;
            MarbleSeed = marbleSeed;
            Size = size;
            ResidueParticleCount = residueParticleCount;
            CreatedAtUtc = createdAtUtc;
            KindCounts = kindCounts;
            KindRatios = kindRatios;
            GlitterUnits = glitterUnits;
        }

        internal static bool TryResolveSize(int residueParticleCount, int portionsPerBead, out WaxSheetSize size)
        {
            // Compare exact Standard-equivalent mass using integer products, without
            // rounding one Fine particle across a size boundary.
            long standardUnits = (long)residueParticleCount * WaxBeadMelting.ParticlesPerBead;
            if (standardUnits < (long)MinResidueParticles * portionsPerBead)
            {
                size = WaxSheetSize.Small;
                return false;
            }
            if (standardUnits >= (long)LargeSizeMinParticles * portionsPerBead)
                size = WaxSheetSize.Large;
            else if (standardUnits >= (long)MediumSizeMinParticles * portionsPerBead)
                size = WaxSheetSize.Medium;
            else
                size = WaxSheetSize.Small;
            return true;
        }

        internal static WaxSpoonFilm TryCreate(WaxBeadMelting batch, IReadOnlyDictionary<Vector3Int, int> residueColors,
            int marbleSeed, DateTime createdAtUtc,
            IReadOnlyDictionary<WaxKind, int> residueKinds = null,
            Vector3Int residueGlitter = default)
        {
            if (batch == null || !batch.HasBatch || residueColors == null) return null;
            int residueParticleCount = 0;
            foreach (int count in residueColors.Values)
                residueParticleCount += count;
            if (!TryResolveSize(residueParticleCount, batch.PortionsPerBead, out WaxSheetSize size)) return null;

            // ExchangeColors can give every remaining particle a different linear RGB value.
            var colors = new WaxSpoonFilmColor[residueColors.Count];
            int index = 0;
            foreach (var color in residueColors)
                colors[index++] = new WaxSpoonFilmColor(color.Key,
                    color.Value / (float)residueParticleCount);

            IReadOnlyDictionary<WaxKind, int> kindCounts = EmptyKindCounts;
            IReadOnlyDictionary<WaxKind, decimal> kindRatios = EmptyKindRatios;
            if (residueKinds != null)
            {
                long kindTotal = 0;
                foreach (var pair in residueKinds)
                {
                    if (pair.Value > 0 && Enum.IsDefined(typeof(WaxKind), pair.Key))
                        kindTotal += pair.Value;
                }
                if (kindTotal > 0)
                {
                    var counts = new Dictionary<WaxKind, int>();
                    var ratios = new Dictionary<WaxKind, decimal>();
                    foreach (var pair in residueKinds)
                    {
                        if (pair.Value <= 0 || !Enum.IsDefined(typeof(WaxKind), pair.Key)) continue;
                        counts[pair.Key] = pair.Value;
                        ratios[pair.Key] = pair.Value / (decimal)kindTotal;
                    }
                    kindCounts = counts;
                    kindRatios = ratios;
                }
            }

            return new WaxSpoonFilm(colors, marbleSeed, size, residueParticleCount, createdAtUtc,
                kindCounts, kindRatios, residueGlitter);
        }

        internal static WaxSpoonFilm CreateForDebug(int paletteIndex, int marbleSeed, DateTime createdAtUtc,
            WaxSheetSize size = WaxSheetSize.Medium)
        {
            int index = WaxParticleColor.ClampPaletteIndex(paletteIndex);
            var colors = new[] { new WaxSpoonFilmColor(WaxParticleColor.PaletteUnits(index), 1f) };
            int sampleResidue = size switch
            {
                WaxSheetSize.Small => MinResidueParticles,
                WaxSheetSize.Large => LargeSizeMinParticles,
                _ => MediumSizeMinParticles
            };
            return new WaxSpoonFilm(colors, marbleSeed, size, sampleResidue, createdAtUtc,
                EmptyKindCounts, EmptyKindRatios, Vector3Int.zero);
        }

        private readonly struct MarbleParameters
        {
            public readonly float Phase;
            public readonly float Cos;
            public readonly float Sin;
            public readonly float FreqScale;
            public readonly float WarpScale;

            public MarbleParameters(int seed)
            {
                Phase = unchecked((uint)seed * 0x9e3779b9u) / (float)uint.MaxValue * 2f * Mathf.PI;
                float u0 = WaxSheetSizes.NormalizeSeed(seed) / 100f;
                float angle = Frac(u0 * 5.399f) * Mathf.PI;
                Cos = Mathf.Cos(angle);
                Sin = Mathf.Sin(angle);
                FreqScale = Mathf.Lerp(0.6f, 1.4f, Frac(u0 * 3.771f));
                WarpScale = Mathf.Lerp(0.5f, 1.6f, Frac(u0 * 7.913f));
            }

            private static float Frac(float value) => value - Mathf.Floor(value);
        }

        private static float MarbleValue(float x, float z, MarbleParameters parameters)
        {
            float phase = parameters.Phase;
            float xr = parameters.Cos * x - parameters.Sin * z;
            float zr = parameters.Sin * x + parameters.Cos * z;
            float warp = parameters.WarpScale * (0.18f * Mathf.Sin(7f * zr + phase)
                + 0.07f * Mathf.Sin(11f * zr - 3f * xr + 1.7f * phase));
            return Mathf.Sin(parameters.FreqScale * 8f * (xr + warp) + phase)
                + 0.22f * Mathf.Sin(5f * zr + 4f * xr - 0.6f * phase);
        }

        internal static float[] BuildMarbleSamples(int seed)
        {
            const int grid = 64;
            var parameters = new MarbleParameters(seed);
            var samples = new List<float>();
            for (int row = 0; row < grid; row++)
            for (int column = 0; column < grid; column++)
            {
                float x = (column + 0.5f) * 2f / grid - 1f;
                float z = (row + 0.5f) * 2f / grid - 1f;
                if (x * x + z * z <= 1f) samples.Add(MarbleValue(x, z, parameters));
            }
            samples.Sort();
            return samples.ToArray();
        }

        // For icon generation, cache the color at every possible sample rank.
        // As the cumulative boundary increases, the range of partially blended
        // ranks moves forward. Earlier ranks no longer change and later ranks
        // share the exact sequence of fully saturated Color.Lerp operations.
        internal static Color[] BuildMarbleRankColors(WaxSpoonFilm film, int sampleCount)
        {
            var rankColors = new Color[sampleCount + 1];
            Color saturatedColor = WaxParticleColor.ToColor(film.Colors[0].Units);
            int firstBlendRank = 0;
            int firstUnassignedRank = 0;
            float boundary = 0f;
            for (int i = 0; i < film.Colors.Length - 1; i++)
            {
                boundary = AdvanceMarbleBoundary(boundary, film.Colors[i].Fraction);
                Color nextColor = WaxParticleColor.ToColor(film.Colors[i + 1].Units);
                // Initialize ranks leaving the fully saturated range to the color
                // they had after the preceding boundary, including Lerp rounding.
                while (firstUnassignedRank < rankColors.Length)
                {
                    if (ComputeMarbleBlendT(firstUnassignedRank, sampleCount, boundary) >= 1f) break;
                    rankColors[firstUnassignedRank++] = saturatedColor;
                }
                while (firstBlendRank < firstUnassignedRank)
                {
                    if (ComputeMarbleBlendT(firstBlendRank, sampleCount, boundary) > 0f) break;
                    firstBlendRank++;
                }
                for (int rank = firstBlendRank; rank < firstUnassignedRank; rank++)
                {
                    float t = ComputeMarbleBlendT(rank, sampleCount, boundary);
                    rankColors[rank] = BlendMarbleColor(rankColors[rank], nextColor, t);
                }
                saturatedColor = BlendMarbleColor(saturatedColor, nextColor, 1f);
            }
            for (int rank = firstUnassignedRank; rank < rankColors.Length; rank++)
                rankColors[rank] = saturatedColor;
            return rankColors;
        }

        internal static Color SampleMarbleLinearColor(WaxSpoonFilm film, float x, float z, float[] samples,
            Color[] rankColors = null)
        {
            if (film == null || film.Colors == null || film.Colors.Length == 0) return Color.black;
            Color color = WaxParticleColor.ToColor(film.Colors[0].Units);
            if (samples == null || film.Colors.Length <= 1) return color;
            var parameters = new MarbleParameters(film.MarbleSeed);
            float value = MarbleValue(x, z, parameters);
            int rank = Array.BinarySearch(samples, value);
            if (rank < 0) rank = ~rank;
            if (rankColors != null) return rankColors[rank];
            float boundary = 0f;
            for (int i = 0; i < film.Colors.Length - 1; i++)
            {
                boundary = AdvanceMarbleBoundary(boundary, film.Colors[i].Fraction);
                float t = ComputeMarbleBlendT(rank, samples.Length, boundary);
                if (t > 0f) color = BlendMarbleColor(color, WaxParticleColor.ToColor(film.Colors[i + 1].Units), t);
            }
            return color;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float AdvanceMarbleBoundary(float boundary, float fraction)
            => boundary + fraction;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ComputeMarbleFraction(int rank, int sampleCount)
            => rank / (float)sampleCount;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ComputeMarbleBlendT(int rank, int sampleCount, float boundary)
        {
            float fraction = ComputeMarbleFraction(rank, sampleCount);
            return Mathf.Clamp01((fraction - boundary + MarbleBlendHalfWidth) / (2f * MarbleBlendHalfWidth));
        }

        // Keep the saturated t = 1 call and the per-sample calls in one method.
        // Inlining could let the JIT fold the constant and change the rounding.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Color BlendMarbleColor(Color color, Color nextColor, float t)
        {
            float blend = t * t * (3f - 2f * t);
            return Color.Lerp(color, nextColor, blend);
        }
    }

    internal sealed class WaxSpoonFilmStock
    {
        internal const int Capacity = 10;
        private readonly List<WaxSpoonFilm> sheets = new();

        internal int Count => sheets.Count;
        internal IReadOnlyList<WaxSpoonFilm> Sheets => sheets;

        internal bool Contains(WaxSpoonFilm film) => film != null && sheets.Contains(film);

        internal bool TryAdd(WaxSpoonFilm film)
        {
            if (film == null || sheets.Count >= Capacity) return false;
            sheets.Add(film);
            return true;
        }

        internal bool TryTake(out WaxSpoonFilm film)
        {
            if (sheets.Count == 0)
            {
                film = null;
                return false;
            }
            film = sheets[0];
            sheets.RemoveAt(0);
            return true;
        }

        internal bool TryTake(WaxSpoonFilm target)
        {
            if (target == null) return false;
            return sheets.Remove(target);
        }

        internal bool TryReturn(WaxSpoonFilm film)
        {
            if (film == null || sheets.Count >= Capacity) return false;
            sheets.Insert(0, film);
            return true;
        }
    }

    // Stacked inventory of owned wax beads by WaxKind (provisional initial counts for prototype).
    internal sealed class WaxKindStock
    {
        // 暫定初期所持数（項目185）: 試作段階のインベントリ表示用。購入・消費バランスは未確定。
        internal const int DefaultInitialBeadsPerKind = 50;

        internal static readonly WaxKind[] AllKinds =
        {
            WaxKind.Runny,
            WaxKind.Tenacious,
            WaxKind.GlitterTenacious,
            WaxKind.Sunflower,
            WaxKind.GlueGun,
        };

        // Inventory is stored in integer solver portions so a partly melted
        // bead can be returned without rounding it to a whole bead.
        private readonly int[] counts = new int[AllKinds.Length];
        private readonly int portionsPerBead;

        internal WaxKindStock(int initialBeadsPerKind = DefaultInitialBeadsPerKind,
            int portionsPerBead = WaxBeadMelting.ParticlesPerBead)
        {
            this.portionsPerBead = portionsPerBead;
            int clamped = Math.Max(0, initialBeadsPerKind) * portionsPerBead;
            for (int i = 0; i < counts.Length; i++) counts[i] = clamped;
        }

        private static int IndexOf(WaxKind kind)
        {
            int index = (int)kind;
            return index >= 0 && index < AllKinds.Length ? index : 0;
        }

        internal int CountOf(WaxKind kind) => counts[IndexOf(kind)] / portionsPerBead;
        internal decimal BeadEquivalents(WaxKind kind) => (decimal)counts[IndexOf(kind)] / portionsPerBead;
        internal decimal GramsOf(WaxKind kind) => WaxBeadMelting.GramsPerBead * counts[IndexOf(kind)] / portionsPerBead;

        internal void ReturnPortions(WaxKind kind, int portions)
        {
            if (portions > 0) counts[IndexOf(kind)] += portions;
        }

        internal bool CanConsume(WaxKind kind, int beads) => beads > 0 && CountOf(kind) >= beads;

        internal void Consume(WaxKind kind, int beads)
        {
            if (beads <= 0) return;
            int index = IndexOf(kind);
            counts[index] = Math.Max(0, counts[index] - beads * portionsPerBead);
        }

        internal void Add(WaxKind kind, int beads)
        {
            if (beads <= 0) return;
            int index = IndexOf(kind);
            counts[index] += beads * portionsPerBead;
        }
    }
}
