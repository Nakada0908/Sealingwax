using System.Collections.Generic;
using System.Linq;

namespace Sealingwax.Prototype
{
    internal static class WaxBlendExecution
    {
        internal static bool TryExecuteGuide(WaxProductState state, WaxProductTransactions transactions,
            long purchaseTransactionIdBase, long blendTransactionId,
            IReadOnlyList<WaxGuideStep> steps, string shapeId, out long resultLotId)
        {
            resultLotId = 0;
            if (steps == null || steps.Count == 0) return false;

            lock (state)
            {
                var inputs = new Dictionary<long, WaxBlendInput>();
                long remainingYen = state.MoneyYen;
                foreach (var step in steps)
                {
                    if (step == null || step.Pieces < 1 || step.LotId < 0) return false;
                    if (step.LotId > 0)
                    {
                        AddInput(inputs, step.LotId, step.Pieces * WaxBeadMelting.GramsPerBead);
                        continue;
                    }

                    if (WaxShopPurchase.PriceFor(step.ColourId, step.Pieces) is not long price ||
                        !state.UnlockedColourIds.Contains(step.ColourId) || price > remainingYen) return false;
                    remainingYen -= price;
                }
                if (!HasEnoughStock(state, inputs)) return false;

                int purchaseIndex = 0;
                foreach (var step in steps)
                {
                    if (step.LotId != 0) continue;
                    // 購入ごとに増えた量だけを使い、同色の別ロットや既存の残量を巻き込まない。
                    var before = state.Lots.ToDictionary(lot => lot.LotId, lot => lot.AmountGrams);
                    if (!WaxShopPurchase.TryBuyColour(state, transactions,
                        purchaseTransactionIdBase + purchaseIndex++, step.ColourId, step.Pieces)) return false;

                    decimal purchased = 0m;
                    foreach (var lot in state.Lots)
                    {
                        before.TryGetValue(lot.LotId, out decimal previous);
                        decimal increase = lot.AmountGrams - previous;
                        if (increase <= 0m) continue;
                        AddInput(inputs, lot.LotId, increase);
                        purchased += increase;
                    }
                    if (purchased != step.Pieces * WaxBeadMelting.GramsPerBead) return false;
                }

                if (!HasEnoughStock(state, inputs)) return false;
                return WaxBlending.TryBlend(state, transactions, blendTransactionId,
                    inputs.Values.ToList(), shapeId, out resultLotId);
            }
        }

        private static void AddInput(Dictionary<long, WaxBlendInput> inputs, long lotId, decimal grams)
        {
            if (!inputs.TryGetValue(lotId, out var input))
            {
                input = new WaxBlendInput { LotId = lotId };
                inputs.Add(lotId, input);
            }
            input.Grams += grams;
        }

        private static bool HasEnoughStock(WaxProductState state, Dictionary<long, WaxBlendInput> inputs)
        {
            foreach (var input in inputs.Values)
            {
                var lot = state.Lots.Find(item => item.LotId == input.LotId);
                if (lot == null || input.Grams > lot.AmountGrams) return false;
            }
            return true;
        }
    }
}
