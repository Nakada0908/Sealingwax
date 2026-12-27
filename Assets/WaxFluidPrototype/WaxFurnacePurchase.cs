using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal static class WaxFurnacePurchase
    {
        internal static bool TryBuyFurnace(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string furnaceId)
        {
            if (state == null || transactions == null) return false;
            var furnace = WaxFurnaceCatalog.Find(furnaceId);
            if (furnace == null || furnace.IsDefaultOwned) return false;

            lock (state)
            {
                if (WaxFurnaceCatalog.IsOwned(state, furnace.FurnaceId) || furnace.PriceYen > state.MoneyYen)
                    return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.MoneyYen -= furnace.PriceYen;
                    state.OwnedFurnaceIds ??= new HashSet<string>();
                    state.OwnedFurnaceIds.Add(WaxFurnaceCatalog.DefaultFurnaceId);
                    return state.OwnedFurnaceIds.Add(furnace.FurnaceId);
                });
            }
        }

        internal static bool TryEquipFurnace(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string furnaceId)
        {
            if (state == null || transactions == null) return false;
            var furnace = WaxFurnaceCatalog.Find(furnaceId);
            if (furnace == null) return false;

            lock (state)
            {
                if (!WaxFurnaceCatalog.IsOwned(state, furnace.FurnaceId)) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.EquippedFurnaceId = furnace.FurnaceId;
                    return true;
                });
            }
        }
    }
}
