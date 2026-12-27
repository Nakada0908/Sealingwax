using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal static class WaxPieceReuse
    {
        internal const decimal RetentionRatio = 0.8m;   // 10g→8g（20%ロス、2026-12-08 決定）
        internal const decimal ReuseStockCapGrams = 100m;

        internal static bool TryMeltBackPiece(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long pieceId, out long resultLotId)
        {
            resultLotId = 0;
            lock (state)
            {
                var piece = state.FinishedPieces.Find(candidate => candidate.PieceId == pieceId);
                if (piece == null || piece.Location != WaxPieceLocation.Hand) return false;

                // 完成品の質量は色合計が表す粒子数から求める（1粒子の色単位は合計で Units）。
                long sourceParticles = (piece.ColourTotals.R + piece.ColourTotals.G + piece.ColourTotals.B)
                    / WaxParticleColor.Units;
                if (sourceParticles <= 0) return false;
                long resultParticles = (long)(sourceParticles * RetentionRatio);
                if (resultParticles <= 0) return false;

                decimal resultGrams = resultParticles * WaxBeadMelting.GramsPerParticle;
                decimal reuseTotal = 0m;
                foreach (var lot in state.Lots)
                    if (lot.IsReuse) reuseTotal += lot.AmountGrams;
                if (reuseTotal + resultGrams > ReuseStockCapGrams) return false;

                var scaledTotals = ScaleTotals(piece.ColourTotals, resultParticles * WaxParticleColor.Units);
                long glitterUnits = (long)(piece.GlitterUnits * RetentionRatio);
                var glitterKind = glitterUnits > 0 ? piece.GlitterKind : WaxGlitterKind.None;
                var ratios = piece.KindRatios != null
                    ? new Dictionary<WaxKind, decimal>(piece.KindRatios)
                    : new Dictionary<WaxKind, decimal>();

                long createdLotId = 0;
                bool committed = transactions.TryCommit(transactionId, () =>
                {
                    state.FinishedPieces.Remove(piece);
                    var lot = WaxLot.CreateMixed(state.NextLotId++, "octagon", resultGrams,
                        scaledTotals, ratios, glitterKind, glitterUnits, true);
                    foreach (var existing in state.Lots)
                    {
                        if (existing.Add(lot))
                        {
                            createdLotId = existing.LotId;
                            return true;
                        }
                    }
                    state.Lots.Add(lot);
                    createdLotId = lot.LotId;
                    return true;
                });
                if (!committed) return false;
                resultLotId = createdLotId;
                return true;
            }
        }

        // 色合計を目標の総和に合わせ、元の比率に最大剰余法で決定的に配分する（同率は R→G→B 優先）。
        private static WaxColorTotals ScaleTotals(WaxColorTotals totals, long targetSum)
        {
            long sum = totals.R + totals.G + totals.B;
            if (sum <= 0 || targetSum <= 0) return WaxColorTotals.Zero;

            var source = new[] { totals.R, totals.G, totals.B };
            var scaled = new long[3];
            var fractions = new decimal[3];
            long assigned = 0;
            for (int i = 0; i < 3; i++)
            {
                decimal exact = (decimal)source[i] * targetSum / sum;
                scaled[i] = (long)exact;
                fractions[i] = exact - scaled[i];
                assigned += scaled[i];
            }
            long remainder = targetSum - assigned;
            while (remainder > 0)
            {
                int best = 0;
                for (int i = 1; i < 3; i++)
                    if (fractions[i] > fractions[best]) best = i;
                scaled[best]++;
                fractions[best] = -1m;
                remainder--;
            }
            return new WaxColorTotals(scaled[0], scaled[1], scaled[2]);
        }
    }
}
