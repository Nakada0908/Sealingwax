namespace Sealingwax.Prototype
{
    internal static class WaxShopPurchase
    {
        internal static long? PriceFor(string colourId, int pieces)
            => PriceFor(WaxShopCatalog.Find(colourId), pieces);

        private static long? PriceFor(WaxShopCatalog.Sku sku, int pieces)
            => sku == null || pieces < 1 ? null : sku.YenPerPiece * pieces;

        internal static bool TryBuyColour(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string colourId, int pieces)
        {
            var sku = WaxShopCatalog.Find(colourId);
            if (PriceFor(sku, pieces) is not long price) return false;

            // 残高の確認から確定まで、他の取引による状態の変更を防ぐ。
            lock (state)
            {
                if (!state.UnlockedColourIds.Contains(colourId) || price > state.MoneyYen) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.MoneyYen -= price;
                    var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                    var totals = WaxColorTotals.FromUnits(units, (long)WaxBeadMelting.ParticlesPerBead * pieces);
                    var purchase = new WaxLot(state.NextLotId, WaxShopCatalog.ShapeId,
                        WaxBeadMelting.GramsPerBead * pieces, totals, WaxShopCatalog.Kind,
                        WaxShopCatalog.GlitterKind, WaxShopCatalog.GlitterUnits, WaxShopCatalog.IsReuse);

                    foreach (var lot in state.Lots)
                        if (lot.Add(purchase)) return true;

                    state.Lots.Add(purchase);
                    state.NextLotId++;
                    return true;
                });
            }
        }
    }
}
