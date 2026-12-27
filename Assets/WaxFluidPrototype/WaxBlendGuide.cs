using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxGuideClass { MakeableWithStock, NeedsPurchase, IntegerInexact, OutOfRange }

    internal sealed class WaxGuideStep
    {
        internal long LotId;
        internal string ColourId;
        internal int Pieces;
        internal decimal Grams;
    }

    internal sealed class WaxBlendGuideResult
    {
        internal WaxGuideClass Class;
        internal IReadOnlyList<WaxGuideStep> Steps;
        internal Color PredictedColour;
        internal double ColourDifference;
    }

    internal static class WaxBlendGuide
    {
        internal const double Tolerance = 0.02;
        private const double Epsilon = 1e-12;
        private const double Scale = WaxParticleColor.Units;

        private readonly struct Units
        {
            private readonly double r, g, b;

            internal Units(double r, double g, double b)
            {
                this.r = r;
                this.g = g;
                this.b = b;
            }

            internal Units(Color colour) : this(colour.r * Scale, colour.g * Scale, colour.b * Scale) { }

            public static Units operator +(Units a, Units b) => new(a.r + b.r, a.g + b.g, a.b + b.b);
            public static Units operator -(Units a, Units b) => new(a.r - b.r, a.g - b.g, a.b - b.b);
            public static Units operator *(Units a, double weight) => new(a.r * weight, a.g * weight, a.b * weight);

            internal double Dot(Units other) => r * other.r + g * other.g + b * other.b;
            internal Units Cross(Units other) => new(g * other.b - b * other.g,
                b * other.r - r * other.b, r * other.g - g * other.r);
            internal double Distance(Units other)
            {
                Units delta = this - other;
                return Math.Sqrt(delta.Dot(delta)) / Scale;
            }

            internal Color ToColor() => new((float)(r / Scale), (float)(g / Scale), (float)(b / Scale));
        }

        private sealed class Material
        {
            internal Units Colour;
            internal WaxLot Lot;
            internal string ColourId;
        }

        internal static bool FindGuide(WaxProductState state, Color target, int totalPieces,
            out WaxBlendGuideResult result)
        {
            result = null;
            if (state == null || totalPieces < 1 || !Valid(target.r) || !Valid(target.g) ||
                !Valid(target.b) || !Valid(target.a)) return false;

            var targetUnits = WaxParticleColor.ToUnits(target);
            var goal = new Units(targetUnits.x, targetUnits.y, targetUnits.z);
            var materials = CollectMaterials(state);
            var best = FindClosest(materials, goal, new Units(target), totalPieces);

            var steps = new List<WaxGuideStep>();
            bool needsPurchase = false;
            foreach (var (material, pieces) in best.Allocation)
                needsPurchase |= AddSteps(steps, materials, material, pieces);

            result = new WaxBlendGuideResult
            {
                Class = best.Residual > Tolerance ? WaxGuideClass.OutOfRange
                    : best.Difference > Tolerance ? WaxGuideClass.IntegerInexact
                    : needsPurchase ? WaxGuideClass.NeedsPurchase
                    : WaxGuideClass.MakeableWithStock,
                Steps = steps,
                PredictedColour = best.Colour,
                ColourDifference = best.Difference
            };
            return true;
        }

        private static bool Valid(float value) => value >= 0f && value <= 1f;

        private static List<Material> CollectMaterials(WaxProductState state)
        {
            var materials = new List<Material>();
            // 同じ予測色差なら在庫順、次にパレット順の候補を優先する。
            foreach (var lot in state.Lots)
            {
                if (lot.AmountGrams <= 0m) continue;
                double count = (double)(lot.AmountGrams / WaxBeadMelting.GramsPerParticle);
                var totals = lot.ColourTotals;
                materials.Add(new Material
                {
                    Lot = lot,
                    Colour = new Units(totals.R / count, totals.G / count, totals.B / count)
                });
            }
            foreach (var sku in WaxShopCatalog.Colours)
            {
                if (!state.UnlockedColourIds.Contains(sku.ColourId)) continue;
                var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                materials.Add(new Material { ColourId = sku.ColourId, Colour = new Units(units.x, units.y, units.z) });
            }
            return materials;
        }

        private static ((Material material, int pieces)[] Allocation, Color Colour, double Difference, double Residual)
            FindClosest(List<Material> materials, Units goal, Units target, int totalPieces)
        {
            var fit = new (Material material, double weight)[3];
            var pieces = new int[3];
            var remainders = new double[3];
            var best = (Allocation: Array.Empty<(Material material, int pieces)>(), Colour: default(Color),
                Difference: target.Distance(default), Residual: double.PositiveInfinity);

            void Consider(Units continuous, int count)
            {
                // 到達範囲の判定には、整数化で選ばれた候補にかかわらず最小の連続残差を使う。
                best.Residual = Math.Min(best.Residual, goal.Distance(continuous));
                RoundPieces(fit, count, totalPieces, pieces, remainders);
                Units predicted = default;
                for (int i = 0; i < count; i++)
                    predicted += fit[i].material.Colour * ((double)pieces[i] / totalPieces);

                // 材料数の少ない順に探索し、同じ予測色差なら先の候補を残す。
                Color colour = predicted.ToColor();
                double difference = target.Distance(new Units(colour));
                if (best.Allocation.Length > 0 && difference >= best.Difference) return;
                best.Colour = colour;
                best.Difference = difference;
                best.Allocation = new (Material material, int pieces)[count];
                for (int i = 0; i < count; i++)
                    best.Allocation[i] = (fit[i].material, pieces[i]);
            }

            // 非負制約の境界は単独・2材料の部分集合で評価する。各組では内部の解だけを採る。
            for (int i = 0; i < materials.Count; i++)
            {
                var a = materials[i];
                fit[0] = (a, 1.0);
                Consider(a.Colour, 1);
            }
            if (totalPieces < 2) return best;

            for (int i = 0; i < materials.Count; i++)
            for (int j = i + 1; j < materials.Count; j++)
            {
                var a = materials[i];
                var b = materials[j];
                Units edge = b.Colour - a.Colour;
                double lengthSquared = edge.Dot(edge);
                if (lengthSquared <= Epsilon) continue;
                double v = (goal - a.Colour).Dot(edge) / lengthSquared;
                if (v <= Epsilon || v >= 1.0 - Epsilon) continue;
                fit[0] = (a, 1.0 - v);
                fit[1] = (b, v);
                Consider(a.Colour + edge * v, 2);
            }

            // 21材料以上では探索を単独と2材料で決定的に打ち切る。
            if (totalPieces < 3 || materials.Count >= 21) return best;
            for (int i = 0; i < materials.Count; i++)
            for (int j = i + 1; j < materials.Count; j++)
            for (int k = j + 1; k < materials.Count; k++)
            {
                var a = materials[i];
                var b = materials[j];
                var c = materials[k];
                Units ab = b.Colour - a.Colour;
                Units ac = c.Colour - a.Colour;
                Units normal = ab.Cross(ac);
                double areaSquared = normal.Dot(normal);
                if (areaSquared <= Epsilon) continue;
                Units offset = goal - a.Colour;
                double v = offset.Cross(ac).Dot(normal) / areaSquared;
                double w = ab.Cross(offset).Dot(normal) / areaSquared;
                double u = 1.0 - v - w;
                if (u <= Epsilon || v <= Epsilon || w <= Epsilon) continue;
                fit[0] = (a, u);
                fit[1] = (b, v);
                fit[2] = (c, w);
                Consider(a.Colour + ab * v + ac * w, 3);
            }
            return best;
        }

        private static void RoundPieces((Material material, double weight)[] fit, int count, int totalPieces,
            int[] pieces, double[] remainders)
        {
            int remaining = totalPieces;
            for (int i = 0; i < count; i++)
            {
                double quota = fit[i].weight * totalPieces;
                pieces[i] = Math.Max(1, (int)Math.Floor(quota));
                remainders[i] = quota - pieces[i];
                remaining -= pieces[i];
            }

            // 最低1粒を確保して超過した場合は、1粒を残せる材料のうち剰余が最小のものから戻す。
            while (remaining != 0)
            {
                int change = Math.Sign(remaining);
                int selected = -1;
                for (int i = 0; i < count; i++)
                {
                    if (change < 0 && pieces[i] == 1) continue;
                    if (selected < 0 || change * (remainders[i] - remainders[selected]) > Epsilon)
                        selected = i;
                }
                pieces[selected] += change;
                remainders[selected] -= change;
                remaining -= change;
            }
        }

        private static bool AddSteps(List<WaxGuideStep> steps, List<Material> materials, Material selected, int pieces)
        {
            // 同色の在庫を順に使い、解放済みの基礎色で補える分だけ購入ステップにする。
            WaxGuideStep lastStock = null;
            foreach (var material in materials)
            {
                if (material.Colour.Distance(selected.Colour) > Epsilon) continue;
                if (material.Lot == null)
                {
                    steps.Add(Step(0, material.ColourId, pieces));
                    return true;
                }
                int available = (int)Math.Min(pieces, material.Lot.AmountGrams / WaxBeadMelting.GramsPerBead);
                if (available == 0) continue;
                lastStock = Step(material.Lot.LotId, null, available);
                steps.Add(lastStock);
                pieces -= available;
                if (pieces == 0) return false;
            }

            // 購入できる同色がない場合も、必要なロットの全量を示して在庫不足を判定する。
            if (lastStock == null) steps.Add(Step(selected.Lot.LotId, null, pieces));
            else
            {
                lastStock.Pieces += pieces;
                lastStock.Grams = lastStock.Pieces * WaxBeadMelting.GramsPerBead;
            }
            return true;
        }

        private static WaxGuideStep Step(long lotId, string colourId, int pieces) => new()
        {
            LotId = lotId,
            ColourId = colourId,
            Pieces = pieces,
            Grams = pieces * WaxBeadMelting.GramsPerBead
        };
    }
}
