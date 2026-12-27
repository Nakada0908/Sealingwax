using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal static class WaxGlitterPurchase
    {
        internal static decimal PacketGrams => (decimal)WaxBalance.Current.GlitterPacketGrams;
        internal static long PriceYenPerPacket => WaxBalance.Current.GlitterPacketPriceYen;

        internal static bool IsValidKind(WaxGlitterKind kind)
            => kind is WaxGlitterKind.Gold or WaxGlitterKind.Silver or WaxGlitterKind.Aurora;

        internal static bool TryBuyGlitter(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, WaxGlitterKind kind, int packets)
        {
            if (state == null || transactions == null || !IsValidKind(kind) || packets < 1)
                return false;

            long totalPrice = PriceYenPerPacket * packets;
            decimal addedGrams = PacketGrams * packets;
            lock (state)
            {
                if (state.MoneyYen < totalPrice) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.MoneyYen -= totalPrice;
                    state.GlitterStockGrams ??= new Dictionary<WaxGlitterKind, decimal>();
                    state.GlitterStockGrams[kind] = state.GetGlitterStockGrams(kind) + addedGrams;
                    return true;
                });
            }
        }
    }

    internal static class WaxGlitterApplication
    {
        internal const decimal MaxConcentrationRatio = 0.1m;
        private const decimal UnitsPerGram = 1_000_000_000m;

        internal static bool TryApplyGlitter(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long lotId, WaxGlitterKind kind, decimal grams)
        {
            if (state == null || transactions == null || grams <= 0m || !WaxGlitterPurchase.IsValidKind(kind))
                return false;

            lock (state)
            {
                var lot = state.FindLot(lotId);
                if (lot == null) return false;

                decimal stock = state.GetGlitterStockGrams(kind);
                if (stock < grams) return false;

                // v1 では別種類のラメが既に入ったロットへの追加適用を許さない。
                if (lot.GlitterUnits > 0 && lot.GlitterKind != kind) return false;

                decimal existingGrams = lot.GlitterUnits / UnitsPerGram;
                if (existingGrams + grams > lot.AmountGrams * MaxConcentrationRatio) return false;

                decimal scaledUnits = grams * UnitsPerGram;
                if (scaledUnits < 1m || scaledUnits > long.MaxValue) return false;
                long addedUnits = (long)scaledUnits;
                if (addedUnits > long.MaxValue - lot.GlitterUnits) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.GlitterStockGrams ??= new Dictionary<WaxGlitterKind, decimal>();
                    decimal remaining = state.GetGlitterStockGrams(kind) - grams;
                    if (remaining == 0m) state.GlitterStockGrams.Remove(kind);
                    else state.GlitterStockGrams[kind] = remaining;
                    return lot.TryAddGlitter(kind, addedUnits);
                });
            }
        }
    }
}
