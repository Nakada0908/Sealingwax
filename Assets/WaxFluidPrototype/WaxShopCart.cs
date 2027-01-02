using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal sealed class WaxShopCart
    {
        private readonly Dictionary<int, WaxModelEntry> tools = new();
        private readonly Dictionary<string, int> colours = new();
        private readonly Dictionary<int, WaxRandomShopOffer> offers = new();
        private int version;
        private bool totalDirty;
        private long cachedTotalYen;

        internal IReadOnlyDictionary<int, WaxModelEntry> Tools => tools;
        internal IReadOnlyDictionary<string, int> Colours => colours;
        internal IReadOnlyDictionary<int, WaxRandomShopOffer> Offers => offers;
        internal bool IsEmpty => tools.Count == 0 && colours.Count == 0 && offers.Count == 0;
        internal int Version => version;

        internal long TotalYen
        {
            get
            {
                if (totalDirty)
                {
                    cachedTotalYen = ComputeTotalYen();
                    totalDirty = false;
                }
                return cachedTotalYen;
            }
        }

        private long ComputeTotalYen()
        {
            long total = 0;
            foreach (var tool in tools.Values)
                total += WaxBalanceConfig.ToolPriceYen(tool.Category);
            foreach (var pair in colours)
                total += WaxShopPurchase.PriceFor(pair.Key, pair.Value).Value;
            foreach (var offer in offers.Values)
                total += offer.PriceYen;
            return total;
        }

        private void MarkChanged()
        {
            version++;
            totalDirty = true;
        }

        internal void AddTool(WaxModelEntry tool)
        {
            if (tool == null || tool.Category == WaxModelCategory.Head
                || WaxShopCatalog.IsDefaultOwnedToolNumber(tool.Number)) return;
            if (tools.TryGetValue(tool.Number, out var existing) && existing == tool) return;
            tools[tool.Number] = tool;
            MarkChanged();
        }

        internal void RemoveTool(int number)
        {
            if (tools.Remove(number)) MarkChanged();
        }

        internal void AddColour(string colourId)
        {
            if (WaxShopCatalog.Find(colourId) == null) return;
            colours.TryGetValue(colourId, out int pieces);
            colours[colourId] = pieces + 1;
            MarkChanged();
        }

        internal void RemoveColour(string colourId)
        {
            if (!colours.TryGetValue(colourId, out int pieces)) return;
            if (pieces == 1) colours.Remove(colourId);
            else colours[colourId] = pieces - 1;
            MarkChanged();
        }

        internal void AddOffer(WaxRandomShopOffer offer)
        {
            if (offer == null || offer.Sold) return;
            if (offers.TryGetValue(offer.SlotIndex, out var existing) && existing == offer) return;
            offers[offer.SlotIndex] = offer;
            MarkChanged();
        }

        internal void RemoveOffer(int slotIndex)
        {
            if (offers.Remove(slotIndex)) MarkChanged();
        }

        internal bool TryCheckout(WaxProductState state, WaxProductTransactions transactions)
        {
            if (IsEmpty) return false;
            long total = TotalYen;
            lock (state)
            {
                if (total > state.MoneyYen) return false;
                if (!transactions.TryCommitNext(() => ApplyCheckout(state, total))) return false;
            }

            foreach (var offer in offers.Values) offer.Sold = true;
            tools.Clear();
            colours.Clear();
            offers.Clear();
            cachedTotalYen = 0;
            totalDirty = false;
            version++;
            return true;
        }

        private bool ApplyCheckout(WaxProductState state, long total)
        {
            if (total > state.MoneyYen) return false;
            state.MoneyYen -= total;
            foreach (int number in tools.Keys)
                if (!state.OwnedToolNumbers.Add(number)) return false;

            foreach (var pair in colours)
            {
                if (!state.UnlockedColourIds.Contains(pair.Key)) return false;
                WaxShopPurchase.AddColourBagLot(state, pair.Key, WaxShopCatalog.ShapeId, WaxShopCatalog.Kind, pair.Value);
            }

            foreach (var offer in offers.Values)
                if (!WaxRandomShop.TryApplySale(state, offer)) return false;
            return true;
        }
    }
}
