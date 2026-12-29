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

        internal static bool BeginPourCast(WaxProductState state, WaxProductTransactions transactions,
            long txId, string shapeId)
        {
            lock (state)
            {
                if (state.CastSession != null) return false;
                if (shapeId != WaxShopCatalog.ShapeId &&
                    (!state.OwnedMouldIds.Contains(shapeId) || WaxShopCatalog.FindMould(shapeId) == null))
                    return false;

                return transactions.TryCommit(txId, () =>
                {
                    state.CastSession = new WaxMouldCastSession
                    {
                        ShapeId = shapeId,
                        AmountGrams = 0m,
                        ColourTotals = WaxColorTotals.Zero,
                        KindRatios = new Dictionary<WaxKind, decimal>(),
                        GlitterKind = WaxGlitterKind.None,
                        GlitterUnits = 0,
                        PieceCount = 0
                    };
                    return true;
                });
            }
        }

        internal static bool UpdateCastSession(WaxProductState state, WaxProductTransactions transactions,
            long txId, decimal grams, WaxColorTotals colourTotals,
            IReadOnlyDictionary<WaxKind, decimal> kindRatios, WaxGlitterKind glitterKind, long glitterUnits)
        {
            lock (state)
            {
                var session = state.CastSession;
                if (session == null || kindRatios == null || grams <= 0m) return false;

                return transactions.TryCommit(txId, () =>
                {
                    session.AmountGrams = grams;
                    session.ColourTotals = colourTotals;
                    session.KindRatios = new Dictionary<WaxKind, decimal>(kindRatios);
                    session.GlitterKind = glitterKind;
                    session.GlitterUnits = glitterUnits;
                    session.PieceCount = (int)decimal.Truncate(grams / WaxBeadMelting.GramsPerBead);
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
                if (!isReuse && session.AmountGrams <= 0m) return false;

                return transactions.TryCommit(txId, () =>
                {
                    if (session.AmountGrams > 0m)
                    {
                        string shapeId = isReuse ? WaxShopCatalog.ShapeId : session.ShapeId;
                        var lot = WaxLot.CreateMixed(state.NextLotId++, shapeId, session.AmountGrams,
                            session.ColourTotals, session.KindRatios, session.GlitterKind, session.GlitterUnits, isReuse);
                        state.Lots.Add(lot);
                    }
                    state.CastSession = null;
                    return true;
                });
            }
        }
    }
}
