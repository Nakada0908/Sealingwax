using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal static class WaxPieceReuse
    {
        internal static decimal RetentionRatio => (decimal)WaxBalance.Current.ReuseRetentionRatio;
        internal static decimal ReuseStockCapGrams => (decimal)WaxBalance.Current.ReuseStockCapGrams;

        internal static bool TryMeltBackPiece(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long pieceId, out long resultLotId)
        {
            resultLotId = 0;
            lock (state)
            {
                var piece = state.FindPiece(pieceId);
                if (piece == null || piece.Location != WaxPieceLocation.Hand) return false;

                long sourceParticles = piece.ParticleCount;
                // 粒子数を記録していない旧セーブ（0）のみ、従来の色合計による推定に戻す。
                if (sourceParticles == 0)
                    sourceParticles = (piece.ColourTotals.R + piece.ColourTotals.G + piece.ColourTotals.B)
                        / WaxParticleColor.Units;
                if (sourceParticles <= 0 || piece.PortionsPerBead <= 0) return false;
                long resultParticles = (long)(sourceParticles * RetentionRatio);
                if (resultParticles <= 0) return false;

                decimal resultGrams = resultParticles * WaxBeadMelting.GramsPerBead / piece.PortionsPerBead;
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
                    var lot = WaxLot.CreateMixed(state.NextLotId++, WaxShopCatalog.ShapeId, resultGrams,
                        scaledTotals, ratios, glitterKind, glitterUnits, true);
                    createdLotId = state.AddOrMergeLot(lot);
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
