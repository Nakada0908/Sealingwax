using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal readonly struct WaxPaletteEntry
    {
        internal readonly string Name;
        internal readonly Color LinearRgb;
        internal readonly Vector3Int Units;

        internal WaxPaletteEntry(string name, Color linearRgb)
        {
            Name = name;
            LinearRgb = linearRgb;
            Units = WaxParticleColor.ToUnits(linearRgb);
        }
    }

    internal readonly struct WaxColorTotals : IEquatable<WaxColorTotals>
    {
        internal readonly long R;
        internal readonly long G;
        internal readonly long B;

        internal WaxColorTotals(long r, long g, long b)
        {
            R = r;
            G = g;
            B = b;
        }

        internal static WaxColorTotals Zero => default;

        internal bool IsZero => R == 0L && G == 0L && B == 0L;

        internal static WaxColorTotals FromUnits(Vector3Int units, long count = 1L)
            => new(units.x * count, units.y * count, units.z * count);

        internal Color MeanColor(long particleCount)
        {
            if (particleCount <= 0L) return Color.black;
            double scale = 1.0 / (particleCount * (double)WaxParticleColor.Units);
            return new Color(
                (float)(R * scale),
                (float)(G * scale),
                (float)(B * scale));
        }

        public static WaxColorTotals operator +(WaxColorTotals a, WaxColorTotals b)
            => new(a.R + b.R, a.G + b.G, a.B + b.B);

        public static WaxColorTotals operator -(WaxColorTotals a, WaxColorTotals b)
            => new(a.R - b.R, a.G - b.G, a.B - b.B);

        public static WaxColorTotals operator +(WaxColorTotals a, Vector3Int b)
            => new(a.R + b.x, a.G + b.y, a.B + b.z);

        public static WaxColorTotals operator *(WaxColorTotals a, long scale)
            => new(a.R * scale, a.G * scale, a.B * scale);

        public static WaxColorTotals operator /(WaxColorTotals a, long divisor)
            => new(a.R / divisor, a.G / divisor, a.B / divisor);

        public bool Equals(WaxColorTotals other) => R == other.R && G == other.G && B == other.B;
        public override bool Equals(object obj) => obj is WaxColorTotals other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(R, G, B);
        public static bool operator ==(WaxColorTotals a, WaxColorTotals b) => a.Equals(b);
        public static bool operator !=(WaxColorTotals a, WaxColorTotals b) => !a.Equals(b);
        public override string ToString() => $"({R}, {G}, {B})";
    }

    // Mirrors int4 in the solver and render shaders. Zero in the fourth channel means
    // another wax kind; 1 means clear glue, and (value - 1) / Units is its cloudiness.
    internal readonly struct WaxColorState
    {
        internal readonly Vector3Int Units;
        internal readonly int GlueCloudiness;

        internal WaxColorState(Vector3Int units, WaxKind kind)
        {
            Units = units;
            GlueCloudiness = kind == WaxKind.GlueGun ? 1 : 0;
        }
    }

    // Linear RGB integer fractions (0..2^24 per channel). Color never affects the fluid's physical properties.
    internal static class WaxParticleColor
    {
        // 24 fraction bits also let weak diffusion exchange sub-visible amounts.
        // Individual values are exactly representable as floats; CPU totals use long per channel.
        internal const int Units = 1 << 24;
        internal const int BufferStride = sizeof(int) * 4;
        // 仮: 静止時の拡散と、棒の付近で加算する交換速度 (/秒)。
        internal const float DefaultDiffusion = 0.005f;
        internal const float DefaultStirringExchange = 6f;
        // 項目176／179: マーブル混ざり具合の分離調整倍率（スプーン内／注ぎ・池）。
        internal const float DefaultStirMixScale = 1.0f;
        internal const float DefaultPourMixScale = 0.5f;
        internal const float MinMixScale = 0f;
        internal const float MaxMixScale = 3f;
        internal const float MixScaleStep = 0.05f;
        // 仮: 表示・検証の許容差 (g)。交換自体は整数の加減算で総量を厳密に保存する。
        internal const decimal ToleranceGrams = 0.000001m;

        // パレットの線形RGB。既存の色番号を維持するため、新色は末尾に追加する。
        internal static readonly Color Red = new(0.55f, 0.024f, 0.085f);
        internal static readonly Color Gold = new(0.83f, 0.51f, 0.08f);
        internal static readonly Color White = new(0.85f, 0.83f, 0.78f);
        internal static readonly Color Blue = new(0.04f, 0.10f, 0.55f);
        internal static readonly Color Green = new(0.06f, 0.45f, 0.12f);
        internal static readonly Color Black = new(0.02f, 0.02f, 0.02f);
        internal static readonly Color Pink = new(1.00f, 0.48f, 0.67f);
        internal static readonly Color Purple = new(0.55f, 0.35f, 0.85f);
        internal static readonly Color Orange = new(1.00f, 0.55f, 0.15f);
        internal static readonly Color Brown = new(0.45f, 0.28f, 0.15f);
        internal static readonly Color Yellow = new(0.95f, 0.82f, 0.04f);
        internal static readonly Color LightBlue = new(0.28f, 0.72f, 0.95f);
        internal static readonly Color YellowGreen = new(0.45f, 0.82f, 0.08f);
        internal static readonly Color Mint = new(0.26f, 0.85f, 0.62f);
        internal static readonly Color Gray = new(0.24f, 0.25f, 0.27f);
        internal static readonly Color Cream = new(0.96f, 0.88f, 0.60f);
        internal static readonly Color Navy = new(0.02f, 0.04f, 0.16f);

        internal const int RedIndex = 0;
        internal const int GoldIndex = 1;
        internal const int BlackIndex = 5;

        internal static readonly WaxPaletteEntry[] Palette =
        {
            new("赤", Red),
            new("金", Gold),
            new("白", White),
            new("青", Blue),
            new("緑", Green),
            new("黒", Black),
            new("ピンク", Pink),
            new("紫", Purple),
            new("オレンジ", Orange),
            new("茶", Brown),
            new("黄", Yellow),
            new("水色", LightBlue),
            new("黄緑", YellowGreen),
            new("ミント", Mint),
            new("グレー", Gray),
            new("クリーム", Cream),
            new("紺", Navy),
        };

        internal static int PaletteCount => Palette.Length;
        internal static Vector3Int RedUnits => Palette[RedIndex].Units;
        internal static Vector3Int GoldUnits => Palette[GoldIndex].Units;

        internal static int ClampPaletteIndex(int index)
            => index < 0 ? 0 : index >= Palette.Length ? Palette.Length - 1 : index;

        internal static WaxPaletteEntry Entry(int paletteIndex) => Palette[ClampPaletteIndex(paletteIndex)];

        internal static Vector3Int PaletteUnits(int paletteIndex) => Entry(paletteIndex).Units;

        internal static Color PaletteColor(int paletteIndex) => Entry(paletteIndex).LinearRgb;

        internal static string PaletteName(int paletteIndex) => Entry(paletteIndex).Name;

        internal static Vector3Int ToUnits(Color linearRgb) => new(
            (int)Math.Round(Units * (double)Mathf.Clamp01(linearRgb.r)),
            (int)Math.Round(Units * (double)Mathf.Clamp01(linearRgb.g)),
            (int)Math.Round(Units * (double)Mathf.Clamp01(linearRgb.b)));

        internal static Color ToColor(Vector3Int units) => new(
            units.x / (float)Units,
            units.y / (float)Units,
            units.z / (float)Units);

        internal static bool IsValidUnits(Vector3Int units)
            => units.x >= 0 && units.x <= Units
            && units.y >= 0 && units.y <= Units
            && units.z >= 0 && units.z <= Units;

        // Default recipe: two adjacent red beads, then three gold beads around the spoon.
        internal static readonly int[] DefaultBeadPaletteIndices =
            { RedIndex, RedIndex, GoldIndex, GoldIndex, GoldIndex };

        internal static int DefaultBeadPaletteIndex(int bead) => DefaultBeadPaletteIndices[bead];

        internal static Vector3Int BeadColorUnits(int bead) => Palette[DefaultBeadPaletteIndex(bead)].Units;

        internal static WaxColorTotals BatchColorUnits =>
            WaxColorTotals.FromUnits(RedUnits, 2L * WaxBeadMelting.ParticlesPerBead)
            + WaxColorTotals.FromUnits(GoldUnits, 3L * WaxBeadMelting.ParticlesPerBead);

        internal static int FarthestPaletteIndex(Color meanColor)
        {
            int best = 0;
            float bestDistanceSquared = -1f;
            for (int i = 0; i < Palette.Length; i++)
            {
                Color c = Palette[i].LinearRgb;
                float dr = c.r - meanColor.r;
                float dg = c.g - meanColor.g;
                float db = c.b - meanColor.b;
                float d2 = dr * dr + dg * dg + db * db;
                if (d2 > bestDistanceSquared)
                {
                    bestDistanceSquared = d2;
                    best = i;
                }
            }
            return best;
        }

        internal static float ProjectRedGoldFraction(Color linearRgb)
        {
            Vector3 axis = new(Red.r - Gold.r, Red.g - Gold.g, Red.b - Gold.b);
            Vector3 offset = new(linearRgb.r - Gold.r, linearRgb.g - Gold.g, linearRgb.b - Gold.b);
            return Mathf.Clamp01(Vector3.Dot(offset, axis) / Vector3.Dot(axis, axis));
        }

        internal static decimal Grams(long units, decimal particleGrams = WaxBeadMelting.GramsPerParticle)
            => units * particleGrams / Units;
    }
}
