using System;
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

        internal static WaxColorTotals TotalsForGrams(Vector3Int units, decimal grams)
        {
            decimal particles = grams / WaxBeadMelting.GramsPerParticle;
            return new WaxColorTotals(
                (long)Math.Round(units.x * particles),
                (long)Math.Round(units.y * particles),
                (long)Math.Round(units.z * particles));
        }

        internal static long? PriceFor(string colourId, int bags)
            => PriceForBags(WaxShopCatalog.Find(colourId), bags);

        internal static long? PriceFor(string colourId, WaxKind kind, int bags)
            => !IsKindForSale(kind) ? null : PriceForBags(WaxShopCatalog.Find(colourId), bags);

        internal static long? PriceForPieces(string colourId, int pieces)
            => PriceForPieces(WaxShopCatalog.Find(colourId), pieces);

        private static long? PriceForBags(WaxShopCatalog.Sku sku, int bags)
            => sku == null || bags < 1 || sku.YenPerBag <= 0 || bags > long.MaxValue / sku.YenPerBag
                ? null
                : sku.YenPerBag * bags;

        private static long? PriceForPieces(WaxShopCatalog.Sku sku, int pieces)
            => sku == null || pieces < 1 || sku.YenPerPiece <= 0 || pieces > long.MaxValue / sku.YenPerPiece
                ? null
                : sku.YenPerPiece * pieces;

        internal static bool TryBuyColour(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string colourId, int bags)
            => TryBuyColourKind(state, transactions, transactionId, colourId, WaxKind.Tenacious, bags);

        internal static bool TryBuyColourPieces(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string colourId, int pieces)
        {
            var sku = WaxShopCatalog.Find(colourId);
            if (PriceForPieces(sku, pieces) is not long price) return false;

            lock (state)
            {
                if (!state.UnlockedColourIds.Contains(colourId)) return false;
                var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                return TryBuyWax(state, transactions, transactionId, units, WaxKind.Tenacious, pieces, price);
            }
        }

        internal static bool IsKindForSale(WaxKind kind)
            => kind is WaxKind.Runny or WaxKind.Tenacious or WaxKind.Sunflower or WaxKind.GlueGun;

        internal static bool TryOrderWax(WaxProductState state, WaxProductTransactions transactions,
            string colourId, WaxKind kind, int bags)
        {
            if (state == null || transactions == null || !IsKindForSale(kind)) return false;
            var sku = WaxShopCatalog.Find(colourId);
            if (PriceForBags(sku, bags) is not long price) return false;

            lock (state)
            {
                if (!state.UnlockedColourIds.Contains(colourId) || price > state.MoneyYen) return false;
                var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                return transactions.TryCommitNext(() =>
                {
                    if (!state.UnlockedColourIds.Contains(colourId) || price > state.MoneyYen) return false;
                    state.MoneyYen -= price;
                    AddBagLot(state, units, WaxShopCatalog.ShapeId, kind, bags);
                    return true;
                });
            }
        }

        internal static bool TryBuyColourKind(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string colourId, WaxKind kind, int bags)
        {
            if (!IsKindForSale(kind)) return false;
            var sku = WaxShopCatalog.Find(colourId);
            if (PriceForBags(sku, bags) is not long price) return false;

            lock (state)
            {
                if (!state.UnlockedColourIds.Contains(colourId)) return false;
                var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                return TryBuyWaxBag(state, transactions, transactionId, units, kind, bags, price);
            }
        }

        // 呼び出し元で state をロックし、残高確認から取引確定までを一続きに行う。
        internal static bool TryBuyWaxBag(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, Vector3Int units, WaxKind kind, int bags, long price)
        {
            if (price > state.MoneyYen) return false;

            return transactions.TryCommit(transactionId, () =>
            {
                state.MoneyYen -= price;
                AddBagLot(state, units, WaxShopCatalog.ShapeId, kind, bags);
                return true;
            });
        }

        // 呼び出し元で state をロックし、残高確認から取引確定までを一続きに行う（粒単位経路用）。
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

        internal static void AddColourBagLot(WaxProductState state, string colourId, string shapeId, WaxKind kind, int bags)
        {
            var sku = WaxShopCatalog.Find(colourId);
            var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
            AddBagLot(state, units, shapeId, kind, bags);
        }

        internal static void AddBagLot(WaxProductState state, Vector3Int units, string shapeId, WaxKind kind, int bags)
        {
            decimal grams = WaxShopCatalog.BagGrams * bags;
            var totals = TotalsForGrams(units, grams);
            var purchase = new WaxLot(state.NextLotId, shapeId, grams, totals, kind,
                WaxShopCatalog.GlitterKind, WaxShopCatalog.GlitterUnits, WaxShopCatalog.IsReuse);
            state.AddOrMergeNewLot(purchase);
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
