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
        internal const string CategoryId = "wax";
        internal static int SlotCount => Math.Max(0, WaxBalance.Current.RandomShopWaxSlotCount);

        private static readonly IReadOnlyList<string> CandidateColourIds = BuildCandidateColourIds();
        private static readonly WaxKind[] Kinds = Array.FindAll(
            (WaxKind[])Enum.GetValues(typeof(WaxKind)), WaxShopPurchase.IsKindForSale);

        private static IReadOnlyList<string> BuildCandidateColourIds()
        {
            var ids = new string[WaxShopCatalog.Colours.Count];
            for (int i = 0; i < WaxShopCatalog.Colours.Count; i++)
                ids[i] = WaxShopCatalog.Colours[i].ColourId;
            return Array.AsReadOnly(ids);
        }

        // 在庫ロット（および工房予約中バッチ）にある代表色 ID を所持済みとして扱う。
        internal static HashSet<string> OwnedColourIds(WaxProductState state)
        {
            var owned = new HashSet<string>(StringComparer.Ordinal);
            if (state == null) return owned;

            for (int i = 0; i < state.Lots.Count; i++)
                AddOwnedColour(owned, state.Lots[i]);
            AddOwnedColour(owned, state.WorkshopBatch);
            return owned;
        }

        private static void AddOwnedColour(HashSet<string> owned, WaxLot lot)
        {
            if (lot == null || lot.AmountGrams <= 0m || lot.ColourTotals.IsZero) return;
            string colourId = WaxRequestCatalog.DominantColourId(lot.ColourTotals);
            if (!string.IsNullOrEmpty(colourId)) owned.Add(colourId);
        }

        internal static List<WaxRandomShopOffer> OffersFor(WaxProductState state)
        {
            lock (state)
            {
                long day = WaxGameClock.DayIndex(state);
                var colourIds = WaxDailyRandomLineup.GetOrCreate(
                    state, CategoryId, CandidateColourIds, OwnedColourIds(state), SlotCount);
                var offers = new List<WaxRandomShopOffer>(colourIds.Count);
                for (int slot = 0; slot < colourIds.Count; slot++)
                {
                    var offer = OfferFor(state, day, slot, colourIds[slot]);
                    if (offer != null) offers.Add(offer);
                }
                return offers;
            }
        }

        private static WaxRandomShopOffer OfferFor(WaxProductState state, long day, int slot, string colourId)
        {
            var sku = WaxShopCatalog.Find(colourId);
            if (sku == null) return null;

            ulong hash = WaxDailyRandomLineup.MixString(
                WaxCustomerVisit.Mix((ulong)day) ^ (ulong)slot, colourId);
            int Next(int count)
            {
                hash = WaxCustomerVisit.Mix(hash);
                return (int)(hash % (ulong)count);
            }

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
            if (slotIndex < 0) return false;

            lock (state)
            {
                long day = WaxGameClock.DayIndex(state);
                var colourIds = WaxDailyRandomLineup.Peek(
                    state, CategoryId, CandidateColourIds, OwnedColourIds(state), SlotCount);
                if (slotIndex >= colourIds.Count) return false;

                var selected = OfferFor(state, day, slotIndex, colourIds[slotIndex]);
                if (selected == null || selected.Sold || selected.PriceYen > state.MoneyYen) return false;

                if (!transactions.TryCommit(transactionId, () =>
                {
                    WaxDailyRandomLineup.EnsureRecordedForDay(state, CategoryId, day, colourIds);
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
