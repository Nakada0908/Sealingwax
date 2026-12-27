using System.Collections.Generic;
using System.Linq;

namespace Sealingwax.Prototype
{
    internal sealed class WaxBlendInput
    {
        internal long LotId;
        internal decimal Grams;
    }

    internal static class WaxBlending
    {
        internal static bool TryBlend(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, IReadOnlyList<WaxBlendInput> inputs, string shapeId, out long resultLotId)
        {
            resultLotId = 0;
            lock (state)
            {
                if (inputs == null || inputs.Count == 0) return false;
                if (shapeId != "octagon" && !state.OwnedMouldIds.Contains(shapeId)) return false;

                var seen = new HashSet<long>();
                var portions = new List<(WaxLot Lot, decimal Grams)>(inputs.Count);
                foreach (var input in inputs)
                {
                    if (input == null || input.Grams <= 0m || !seen.Add(input.LotId)) return false;
                    var lot = state.Lots.Find(item => item.LotId == input.LotId);
                    if (lot == null || input.Grams > lot.AmountGrams) return false;
                    portions.Add((lot, input.Grams));
                }

                long storedId = 0;
                if (!transactions.TryCommit(transactionId, () =>
                {
                    foreach (var (lot, _) in portions)
                        lot.LastUsedSeq = ++state.LotUseCounter;
                    var mixed = Mix(state, portions, shapeId);
                    foreach (var lot in state.Lots)
                    {
                        if (!lot.Add(mixed)) continue;
                        storedId = lot.LotId;
                        return true;
                    }
                    state.Lots.Add(mixed);
                    storedId = mixed.LotId;
                    return true;
                })) return false;

                resultLotId = storedId;
                return true;
            }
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

            var ratios = kindGrams.ToDictionary(pair => pair.Key, pair => pair.Value / totalGrams);
            long glitterUnits = checked(gold + silver + aurora);
            WaxGlitterKind glitterKind;
            if (glitterUnits == 0) glitterKind = WaxGlitterKind.None;
            else if (gold >= silver && gold >= aurora) glitterKind = WaxGlitterKind.Gold;
            else if (silver >= aurora) glitterKind = WaxGlitterKind.Silver;
            else glitterKind = WaxGlitterKind.Aurora;

            return WaxLot.CreateMixed(state.NextLotId++, shapeId, totalGrams, colours, ratios,
                glitterKind, glitterUnits, isReuse);
        }
    }
}
