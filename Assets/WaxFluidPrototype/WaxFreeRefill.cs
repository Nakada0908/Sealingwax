namespace Sealingwax.Prototype
{
    internal static class WaxFreeRefill
    {
        internal static long MoneyThresholdYen => WaxBalance.Current.FreeRefillMoneyThresholdYen;
        internal static int WorkPieces => WaxBalance.Current.FreeRefillWorkPieces;

        internal static bool TryRefill(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string colourId)
        {
            if (colourId != "red" && colourId != "gold") return false;
            var sku = WaxShopCatalog.Find(colourId);
            if (sku == null) return false;

            lock (state)
            {
                if (state.MoneyYen >= MoneyThresholdYen || !state.UnlockedColourIds.Contains(colourId))
                    return false;

                var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                decimal stockGrams = 0m;
                foreach (var lot in state.Lots)
                {
                    // 分割時に整数へ丸めたRGBの合計を、単色の理論値と1単位未満の差で照合する。
                    var totals = lot.ColourTotals;
                    if (totals.IsZero) continue;
                    decimal count = lot.AmountGrams / WaxBeadMelting.GramsPerParticle;
                    if (System.Math.Abs(totals.R - units.x * count) < 1m &&
                        System.Math.Abs(totals.G - units.y * count) < 1m &&
                        System.Math.Abs(totals.B - units.z * count) < 1m)
                        stockGrams += lot.AmountGrams;
                }

                decimal targetGrams = WaxBeadMelting.GramsPerBead * WorkPieces;
                if (stockGrams >= targetGrams) return false;
                decimal missingGrams = targetGrams - stockGrams;
                long particles = (long)decimal.Round(missingGrams / WaxBeadMelting.GramsPerParticle, 0);
                if (particles <= 0) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    var totals = WaxColorTotals.FromUnits(units, particles);
                    var refill = new WaxLot(state.NextLotId, WaxShopCatalog.ShapeId,
                        particles * WaxBeadMelting.GramsPerParticle, totals, WaxShopCatalog.Kind,
                        WaxShopCatalog.GlitterKind, WaxShopCatalog.GlitterUnits, WaxShopCatalog.IsReuse);

                    state.AddOrMergeNewLot(refill);
                    return true;
                });
            }
        }
    }
}
