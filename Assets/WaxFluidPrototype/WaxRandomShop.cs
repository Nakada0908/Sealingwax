using System;
using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal sealed class WaxRandomShopOffer
    {
        internal int SlotIndex;
        internal string ColourId;
        internal string ShapeId;
        internal WaxKind Kind;
        internal int Pieces;
        internal long PriceYen;
        internal bool Sold;
    }

    internal static class WaxRandomShop
    {
        internal const int SlotCount = 3;
        private static readonly WaxKind[] Kinds = Array.FindAll(
            (WaxKind[])Enum.GetValues(typeof(WaxKind)), WaxShopPurchase.IsKindForSale);

        internal static List<WaxRandomShopOffer> OffersFor(WaxProductState state)
        {
            lock (state)
            {
                long day = WaxGameClock.DayIndex(state);
                var offers = new List<WaxRandomShopOffer>(SlotCount);
                for (int slot = 0; slot < SlotCount; slot++)
                    offers.Add(OfferFor(state, day, slot));
                return offers;
            }
        }

        private static WaxRandomShopOffer OfferFor(WaxProductState state, long day, int slot)
        {
            ulong hash = WaxCustomerVisit.Mix((ulong)day) ^ (ulong)slot;
            int Next(int count)
            {
                hash = WaxCustomerVisit.Mix(hash);
                return (int)(hash % (ulong)count);
            }

            var sku = WaxShopCatalog.Colours[Next(WaxShopCatalog.Colours.Count)];
            var mould = WaxShopCatalog.AllMoulds[Next(WaxShopCatalog.AllMoulds.Count)];
            var kind = Kinds[Next(Kinds.Length)];
            int pieces = 1 + Next(10);
            decimal min = (decimal)WaxBalance.Current.RandomShopMinFactor;
            decimal max = (decimal)WaxBalance.Current.RandomShopMaxFactor;
            decimal multiplier = min + (max - min) / 10 * Next(11);
            long price = (long)Math.Round(sku.YenPerPiece * pieces * multiplier, MidpointRounding.AwayFromZero);
            return new WaxRandomShopOffer
            {
                SlotIndex = slot,
                ColourId = sku.ColourId,
                ShapeId = mould.MouldId,
                Kind = kind,
                Pieces = pieces,
                PriceYen = Math.Max(1, price),
                Sold = IsSlotSold(state.RandomShopState.Slots, day, slot),
            };
        }

        private static bool IsSlotSold(List<WaxRandomShopSlotState> slots, long day, int slot)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                var entry = slots[i];
                if (entry.DayIndex == day && entry.SlotIndex == slot && entry.Sold) return true;
            }
            return false;
        }

        internal static bool TryBuySlot(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, int slotIndex, out WaxRandomShopOffer offer)
        {
            offer = null;
            if (slotIndex < 0 || slotIndex >= SlotCount) return false;

            lock (state)
            {
                long day = WaxGameClock.DayIndex(state);
                var selected = OfferFor(state, day, slotIndex);
                if (selected.Sold || selected.PriceYen > state.MoneyYen) return false;

                if (!transactions.TryCommit(transactionId, () =>
                {
                    state.MoneyYen -= selected.PriceYen;
                    AddLot(state, selected);
                    var slots = state.RandomShopState.Slots;
                    slots.RemoveAll(entry => entry.DayIndex != day);
                    slots.Add(new WaxRandomShopSlotState { DayIndex = day, SlotIndex = slotIndex, Sold = true });
                    return true;
                })) return false;

                selected.Sold = true;
                offer = selected;
                return true;
            }
        }

        private static void AddLot(WaxProductState state, WaxRandomShopOffer offer)
        {
            var sku = WaxShopCatalog.Find(offer.ColourId);
            var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
            var totals = WaxColorTotals.FromUnits(units, (long)WaxBeadMelting.ParticlesPerBead * offer.Pieces);
            var purchase = new WaxLot(state.NextLotId, offer.ShapeId,
                WaxBeadMelting.GramsPerBead * offer.Pieces, totals, offer.Kind,
                WaxShopCatalog.GlitterKind, WaxShopCatalog.GlitterUnits, WaxShopCatalog.IsReuse);

            state.AddOrMergeNewLot(purchase);
        }
    }
}
