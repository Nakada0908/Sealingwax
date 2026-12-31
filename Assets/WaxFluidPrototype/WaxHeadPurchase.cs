namespace Sealingwax.Prototype
{
    internal static class WaxHeadPurchase
    {
        internal static bool TryForge(WaxProductState state, WaxProductTransactions transactions, string headId)
        {
            var head = WaxHeadCatalog.Find(headId);
            if (head == null || !head.HasPattern) return false;
            lock (state)
            {
                if (!CanAcquire(state, head, WaxBalanceConfig.ForgeHeadPriceYen)) return false;
                return transactions.TryCommitNext(() => Acquire(state, head, WaxBalanceConfig.ForgeHeadPriceYen));
            }
        }

        private static bool CanAcquire(WaxProductState state, WaxHeadDefinition head, long price)
            => price <= state.MoneyYen && !WaxHeadListOrder.IsOwned(head, state);

        private static bool Acquire(WaxProductState state, WaxHeadDefinition head, long price)
        {
            if (!CanAcquire(state, head, price)) return false;
            state.MoneyYen -= price;
            return state.OwnedHeadIds.Add(head.HeadId);
        }

        internal static bool TryBuyHead(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string headId)
        {
            var head = WaxHeadCatalog.Find(headId);
            if (head == null || head.IsDefaultOwned) return false;

            lock (state)
            {
                if (!CanAcquire(state, head, head.PriceYen)) return false;

                return transactions.TryCommit(transactionId, () => Acquire(state, head, head.PriceYen));
            }
        }

        internal static bool TryEquipHead(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string headId)
        {
            var head = WaxHeadCatalog.Find(headId);
            if (head == null) return false;

            lock (state)
            {
                if (!WaxHeadListOrder.IsOwned(head, state)) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.EquippedHeadId = head.HeadId;
                    return true;
                });
            }
        }
    }
}
