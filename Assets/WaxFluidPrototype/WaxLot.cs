using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace Sealingwax.Prototype
{
    [JsonObject(MemberSerialization.OptIn, ItemRequired = Required.Always)]
    internal sealed class WaxLot
    {
        [JsonProperty] internal long LotId { get; private set; }
        [JsonProperty(Required = Required.Default)] internal long LastUsedSeq { get; set; }
        [JsonProperty] internal string ShapeId { get; private set; }
        [JsonProperty] internal decimal AmountGrams { get; private set; }
        [JsonProperty] internal WaxColorTotals ColourTotals { get; private set; }
        [JsonProperty] internal WaxGlitterKind GlitterKind { get; private set; }
        [JsonProperty] internal long GlitterUnits { get; private set; }
        [JsonProperty] internal bool IsReuse { get; private set; }
        [JsonProperty("KindRatios")] private Dictionary<WaxKind, decimal> kindRatios;

        internal IReadOnlyDictionary<WaxKind, decimal> KindRatios => kindRatios;
        private decimal ParticleCount => AmountGrams / WaxBeadMelting.GramsPerParticle;
        internal static Color ComputeMeanColor(decimal amountGrams, WaxColorTotals colourTotals)
        {
            if (amountGrams <= 0m) return Color.black;
            decimal count = amountGrams / WaxBeadMelting.GramsPerParticle;
            if (count == Math.Truncate(count)) return colourTotals.MeanColor((long)count);

            // 分割で粒子換算量に端数が出た場合も、平均色の分母には実際の量を使う。
            double scale = 1.0 / ((double)count * WaxParticleColor.Units);
            return new Color((float)(colourTotals.R * scale), (float)(colourTotals.G * scale),
                (float)(colourTotals.B * scale));
        }

        internal Color MeanColor => ComputeMeanColor(AmountGrams, ColourTotals);

        internal decimal GlitterConcentration => AmountGrams == 0m ? 0m : GlitterUnits / ParticleCount;

        internal WaxLot(long lotId, string shapeId, decimal amountGrams, WaxColorTotals colourTotals,
            WaxKind kind, WaxGlitterKind glitterKind, long glitterUnits, bool isReuse)
        {
            LotId = lotId;
            ShapeId = shapeId;
            AmountGrams = amountGrams;
            ColourTotals = colourTotals;
            kindRatios = new Dictionary<WaxKind, decimal> { [kind] = 1m };
            GlitterKind = glitterKind;
            GlitterUnits = glitterUnits;
            IsReuse = isReuse;
        }

        internal static WaxLot CreateMixed(long lotId, string shapeId, decimal amountGrams,
            WaxColorTotals colourTotals, IReadOnlyDictionary<WaxKind, decimal> kindRatios,
            WaxGlitterKind glitterKind, long glitterUnits, bool isReuse)
            => new WaxLot
            {
                LotId = lotId,
                ShapeId = shapeId,
                AmountGrams = amountGrams,
                ColourTotals = colourTotals,
                kindRatios = new Dictionary<WaxKind, decimal>(kindRatios),
                GlitterKind = glitterKind,
                GlitterUnits = glitterUnits,
                IsReuse = isReuse
            };

        [JsonConstructor]
        private WaxLot() { }

        internal bool Add(WaxLot other)
        {
            if (ShapeId != other.ShapeId || ColourTotals != other.ColourTotals ||
                GlitterKind != other.GlitterKind || IsReuse != other.IsReuse ||
                kindRatios.Count != other.kindRatios.Count) return false;

            foreach (var pair in kindRatios)
            {
                if (!other.kindRatios.TryGetValue(pair.Key, out decimal ratio) || ratio != pair.Value)
                    return false;
            }

            AddAmounts(other);
            return true;
        }

        // 同じロットから取り分けた粒の返却では、分割後の色合計が異なっていても加算する。
        internal void AddAmounts(WaxLot other)
        {
            decimal amount = AmountGrams + other.AmountGrams;
            long glitter = checked(GlitterUnits + other.GlitterUnits);
            ColourTotals = new WaxColorTotals(
                checked(ColourTotals.R + other.ColourTotals.R),
                checked(ColourTotals.G + other.ColourTotals.G),
                checked(ColourTotals.B + other.ColourTotals.B));
            AmountGrams = amount;
            GlitterUnits = glitter;
        }

        internal bool TryAddGlitter(WaxGlitterKind kind, long units)
        {
            if (kind == WaxGlitterKind.None || units <= 0) return false;
            if (GlitterUnits > 0 && GlitterKind != kind) return false;
            GlitterUnits = checked(GlitterUnits + units);
            GlitterKind = kind;
            return true;
        }

        internal bool TryConsume(decimal amountGrams)
            => Split(amountGrams, out _, out _);

        internal WaxLot Split(long newLotId, decimal amountGrams)
        {
            if (!Split(amountGrams, out WaxColorTotals colour, out long glitter)) return null;
            return CreateMixed(newLotId, ShapeId, amountGrams, colour, kindRatios, GlitterKind, glitter, IsReuse);
        }

        internal bool TryPreviewSplit(decimal amountGrams, out WaxColorTotals colour, out long glitter)
        {
            colour = default;
            glitter = 0;
            if (amountGrams <= 0m || amountGrams > AmountGrams) return false;
            if (amountGrams == AmountGrams)
            {
                colour = ColourTotals;
                glitter = GlitterUnits;
                return true;
            }

            decimal fraction = amountGrams / AmountGrams;
            colour = new WaxColorTotals(
                (long)Math.Round(ColourTotals.R * fraction),
                (long)Math.Round(ColourTotals.G * fraction),
                (long)Math.Round(ColourTotals.B * fraction));
            glitter = (long)Math.Round(GlitterUnits * fraction);
            return true;
        }

        // 取り分だけを整数に丸め、残りは差分で求めて色とラメの総量を保つ。
        private bool Split(decimal amountGrams, out WaxColorTotals colour, out long glitter)
        {
            if (!TryPreviewSplit(amountGrams, out colour, out glitter)) return false;
            AmountGrams -= amountGrams;
            ColourTotals -= colour;
            GlitterUnits -= glitter;
            return true;
        }
    }
}
