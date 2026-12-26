namespace Sealingwax.Prototype
{
    internal static class WaxHeadPurchase
    {
        internal static bool TryBuyHead(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string headId)
        {
            var head = WaxHeadCatalog.Find(headId);
            if (head == null || head.IsDefaultOwned) return false;

            lock (state)
            {
                if (state.OwnedHeadIds.Contains(headId) || head.PriceYen > state.MoneyYen) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.MoneyYen -= head.PriceYen;
                    return state.OwnedHeadIds.Add(headId);
                });
            }
        }

        internal static bool TryEquipHead(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string headId)
        {
            var head = WaxHeadCatalog.Find(headId);
            if (head == null) return false;

            lock (state)
            {
                if (!head.IsDefaultOwned && !state.OwnedHeadIds.Contains(headId)) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.EquippedHeadId = head.HeadId;
                    return true;
                });
            }
        }
    }
}
