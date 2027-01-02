using UnityEngine;

namespace Sealingwax.Prototype
{
    internal static class WaxShopPurchase
    {
        // ワックス注文・販売の対象種類（IsKindForSale が true を返す4種。GlitterTenacious は対象外）。
        internal static readonly WaxKind[] OrderableKinds =
        {
            WaxKind.Runny,
            WaxKind.Tenacious,
            WaxKind.Sunflower,
            WaxKind.GlueGun,
        };

        internal static long? PriceFor(string colourId, int pieces)
            => PriceFor(WaxShopCatalog.Find(colourId), pieces);

        internal static long? PriceFor(string colourId, WaxKind kind, int pieces)
            => !IsKindForSale(kind) ? null : PriceFor(WaxShopCatalog.Find(colourId), pieces);

        private static long? PriceFor(WaxShopCatalog.Sku sku, int pieces)
            => sku == null || pieces < 1 || sku.YenPerPiece <= 0 || pieces > long.MaxValue / sku.YenPerPiece
                ? null
                : sku.YenPerPiece * pieces;

        internal static bool TryBuyColour(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string colourId, int pieces)
            => TryBuyColourKind(state, transactions, transactionId, colourId, WaxKind.Tenacious, pieces);

        internal static bool IsKindForSale(WaxKind kind)
            => kind is WaxKind.Runny or WaxKind.Tenacious or WaxKind.Sunflower or WaxKind.GlueGun;

        internal static bool TryOrderWax(WaxProductState state, WaxProductTransactions transactions,
            string colourId, WaxKind kind, int pieces)
        {
            if (state == null || transactions == null || !IsKindForSale(kind)) return false;
            var sku = WaxShopCatalog.Find(colourId);
            if (PriceFor(sku, pieces) is not long price) return false;

            lock (state)
            {
                if (!state.UnlockedColourIds.Contains(colourId) || price > state.MoneyYen) return false;
                var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                return transactions.TryCommitNext(() =>
                {
                    if (!state.UnlockedColourIds.Contains(colourId) || price > state.MoneyYen) return false;
                    state.MoneyYen -= price;
                    AddLot(state, units, WaxShopCatalog.ShapeId, kind, pieces);
                    return true;
                });
            }
        }

        internal static bool TryBuyColourKind(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string colourId, WaxKind kind, int pieces)
        {
            if (!IsKindForSale(kind)) return false;
            var sku = WaxShopCatalog.Find(colourId);
            if (PriceFor(sku, pieces) is not long price) return false;

            lock (state)
            {
                if (!state.UnlockedColourIds.Contains(colourId)) return false;
                var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                return TryBuyWax(state, transactions, transactionId, units, kind, pieces, price);
            }
        }

        // 呼び出し元で state をロックし、残高確認から取引確定までを一続きに行う。
        internal static bool TryBuyWax(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, Vector3Int units, WaxKind kind, int pieces, long price)
        {
            if (price > state.MoneyYen) return false;

            return transactions.TryCommit(transactionId, () =>
            {
                state.MoneyYen -= price;
                AddLot(state, units, WaxShopCatalog.ShapeId, kind, pieces);
                return true;
            });
        }

        internal static void AddColourLot(WaxProductState state, string colourId, string shapeId, WaxKind kind, int pieces)
        {
            var sku = WaxShopCatalog.Find(colourId);
            var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
            AddLot(state, units, shapeId, kind, pieces);
        }

        internal static void AddLot(WaxProductState state, Vector3Int units, string shapeId, WaxKind kind, int pieces)
        {
            var totals = WaxColorTotals.FromUnits(units, (long)WaxBeadMelting.ParticlesPerBead * pieces);
            var purchase = new WaxLot(state.NextLotId, shapeId, WaxBeadMelting.GramsPerBead * pieces, totals, kind,
                WaxShopCatalog.GlitterKind, WaxShopCatalog.GlitterUnits, WaxShopCatalog.IsReuse);
            state.AddOrMergeNewLot(purchase);
        }
    }
}
