using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal static class WaxMouldCasting
    {
        internal static bool StartCast(WaxProductState state, WaxProductTransactions transactions,
            long txId, string shapeId, decimal grams, WaxColorTotals colourTotals,
            IReadOnlyDictionary<WaxKind, decimal> kindRatios, WaxGlitterKind glitterKind, long glitterUnits)
        {
            lock (state)
            {
                if (state.CastSession != null || kindRatios == null) return false;
                if (shapeId != WaxShopCatalog.ShapeId &&
                    (!state.OwnedMouldIds.Contains(shapeId) || WaxShopCatalog.FindMould(shapeId) == null))
                    return false;
                if (grams <= 0m || grams > int.MaxValue * WaxBeadMelting.GramsPerBead ||
                    grams % WaxBeadMelting.GramsPerBead != 0m) return false;

                return transactions.TryCommit(txId, () =>
                {
                    state.CastSession = new WaxMouldCastSession
                    {
                        ShapeId = shapeId,
                        AmountGrams = grams,
                        ColourTotals = colourTotals,
                        KindRatios = new Dictionary<WaxKind, decimal>(kindRatios),
                        GlitterKind = glitterKind,
                        GlitterUnits = glitterUnits,
                        PieceCount = (int)(grams / WaxBeadMelting.GramsPerBead)
                    };
                    return true;
                });
            }
        }

        internal static bool CompleteCast(WaxProductState state, WaxProductTransactions transactions, long txId)
            => FinishCast(state, transactions, txId, isReuse: false);

        internal static bool CancelCast(WaxProductState state, WaxProductTransactions transactions, long txId)
            => FinishCast(state, transactions, txId, isReuse: true);

        private static bool FinishCast(WaxProductState state, WaxProductTransactions transactions,
            long txId, bool isReuse)
        {
            lock (state)
            {
                var session = state.CastSession;
                if (session == null) return false;

                return transactions.TryCommit(txId, () =>
                {
                    string shapeId = isReuse ? WaxShopCatalog.ShapeId : session.ShapeId;
                    var lot = WaxLot.CreateMixed(state.NextLotId++, shapeId, session.AmountGrams,
                        session.ColourTotals, session.KindRatios, session.GlitterKind, session.GlitterUnits, isReuse);
                    state.Lots.Add(lot);
                    state.CastSession = null;
                    return true;
                });
            }
        }
    }
}
