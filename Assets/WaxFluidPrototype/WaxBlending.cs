using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxBlendInput
    {
        internal long LotId;
        internal decimal Grams;
    }

    internal sealed class WaxBlendPreview
    {
        internal string ShapeId;
        internal decimal TotalGrams;
        internal WaxColorTotals ColourTotals;
        internal Color PredictedColor;
        internal IReadOnlyDictionary<WaxKind, decimal> KindRatios;
        internal WaxGlitterKind GlitterKind;
        internal long GlitterUnits;
        internal bool IsReuse;
    }

    internal static class WaxBlending
    {
        internal static bool TryBlend(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, IReadOnlyList<WaxBlendInput> inputs, string shapeId, out long resultLotId)
        {
            resultLotId = 0;
            lock (state)
            {
                if (!TryValidateInputs(state, inputs, shapeId, out var portions)) return false;

                long storedId = 0;
                if (!transactions.TryCommit(transactionId, () =>
                {
                    foreach (var (lot, _) in portions)
                        lot.LastUsedSeq = ++state.LotUseCounter;
                    var mixed = Mix(state, portions, shapeId);
                    storedId = state.AddOrMergeLot(mixed);
                    return true;
                })) return false;

                resultLotId = storedId;
                return true;
            }
        }

        internal static bool TryPreviewBlend(WaxProductState state, IReadOnlyList<WaxBlendInput> inputs,
            string shapeId, out WaxBlendPreview preview)
        {
            preview = null;
            if (state == null) return false;
            lock (state)
            {
                if (!TryValidateInputs(state, inputs, shapeId, out var portions)) return false;

                decimal totalGrams = 0m;
                var colours = WaxColorTotals.Zero;
                var kindGrams = new Dictionary<WaxKind, decimal>();
                long gold = 0, silver = 0, aurora = 0;
                bool isReuse = false;
                foreach (var (lot, grams) in portions)
                {
                    if (!lot.TryPreviewSplit(grams, out WaxColorTotals portionColour, out long portionGlitter))
                        return false;

                    totalGrams += grams;
                    colours += portionColour;
                    isReuse |= lot.IsReuse;
                    foreach (var pair in lot.KindRatios)
                    {
                        kindGrams.TryGetValue(pair.Key, out decimal current);
                        kindGrams[pair.Key] = current + grams * pair.Value;
                    }

                    switch (lot.GlitterKind)
                    {
                        case WaxGlitterKind.Gold: gold = checked(gold + portionGlitter); break;
                        case WaxGlitterKind.Silver: silver = checked(silver + portionGlitter); break;
                        case WaxGlitterKind.Aurora: aurora = checked(aurora + portionGlitter); break;
                    }
                }

                var ratios = new Dictionary<WaxKind, decimal>(kindGrams.Count);
                foreach (var pair in kindGrams)
                    ratios[pair.Key] = pair.Value / totalGrams;
                long glitterUnits = checked(gold + silver + aurora);
                WaxGlitterKind glitterKind = WaxFinishedPiece.DominantGlitterKind(gold, silver, aurora);

                preview = new WaxBlendPreview
                {
                    ShapeId = shapeId,
                    TotalGrams = totalGrams,
                    ColourTotals = colours,
                    PredictedColor = WaxLot.ComputeMeanColor(totalGrams, colours),
                    KindRatios = ratios,
                    GlitterKind = glitterKind,
                    GlitterUnits = glitterUnits,
                    IsReuse = isReuse,
                };
                return true;
            }
        }

        private static bool TryValidateInputs(WaxProductState state, IReadOnlyList<WaxBlendInput> inputs,
            string shapeId, out List<(WaxLot Lot, decimal Grams)> portions)
        {
            portions = null;
            if (inputs == null || inputs.Count == 0) return false;
            if (shapeId != WaxShopCatalog.ShapeId && !state.OwnedMouldIds.Contains(shapeId)) return false;

            var seen = new HashSet<long>();
            var list = new List<(WaxLot Lot, decimal Grams)>(inputs.Count);
            foreach (var input in inputs)
            {
                if (input == null || input.Grams <= 0m || !seen.Add(input.LotId)) return false;
                var lot = state.FindLot(input.LotId);
                if (lot == null || input.Grams > lot.AmountGrams) return false;
                list.Add((lot, input.Grams));
            }
            portions = list;
            return true;
        }

        private static WaxLot Mix(WaxProductState state, List<(WaxLot Lot, decimal Grams)> portions,
            string shapeId)
        {
            decimal totalGrams = 0m;
            var colours = WaxColorTotals.Zero;
            var kindGrams = new Dictionary<WaxKind, decimal>();
            long gold = 0, silver = 0, aurora = 0;
            bool isReuse = false;
            foreach (var (lot, grams) in portions)
            {
                var portion = lot;
                if (grams == lot.AmountGrams) state.Lots.Remove(lot);
                else portion = lot.Split(state.NextLotId++, grams);

                totalGrams += portion.AmountGrams;
                colours += portion.ColourTotals;
                isReuse |= portion.IsReuse;
                foreach (var pair in portion.KindRatios)
                {
                    kindGrams.TryGetValue(pair.Key, out decimal current);
                    kindGrams[pair.Key] = current + portion.AmountGrams * pair.Value;
                }

                switch (portion.GlitterKind)
                {
                    case WaxGlitterKind.Gold: gold = checked(gold + portion.GlitterUnits); break;
                    case WaxGlitterKind.Silver: silver = checked(silver + portion.GlitterUnits); break;
                    case WaxGlitterKind.Aurora: aurora = checked(aurora + portion.GlitterUnits); break;
                }
            }

            var ratios = new Dictionary<WaxKind, decimal>(kindGrams.Count);
            foreach (var pair in kindGrams)
                ratios[pair.Key] = pair.Value / totalGrams;
            long glitterUnits = checked(gold + silver + aurora);
            WaxGlitterKind glitterKind = WaxFinishedPiece.DominantGlitterKind(gold, silver, aurora);

            return WaxLot.CreateMixed(state.NextLotId++, shapeId, totalGrams, colours, ratios,
                glitterKind, glitterUnits, isReuse);
        }
    }
}
