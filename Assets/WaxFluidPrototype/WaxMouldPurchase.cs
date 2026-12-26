namespace Sealingwax.Prototype
{
    internal static class WaxMouldPurchase
    {
        internal static bool TryBuyMould(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string mouldId)
        {
            var mould = WaxShopCatalog.FindMould(mouldId);
            if (mould == null || mould.IsDefaultOwned) return false;

            lock (state)
            {
                if (state.OwnedMouldIds.Contains(mouldId) || mould.PriceYen > state.MoneyYen) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.MoneyYen -= mould.PriceYen;
                    return state.OwnedMouldIds.Add(mouldId);
                });
            }
        }
    }
}
