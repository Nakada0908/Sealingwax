using System.Collections.Generic;
using System.Linq;

namespace Sealingwax.Prototype
{
    internal sealed class WaxShopCart
    {
        private readonly Dictionary<int, WaxModelEntry> tools = new();
        private readonly Dictionary<string, int> colours = new();
        private readonly Dictionary<int, WaxRandomShopOffer> offers = new();

        internal IReadOnlyDictionary<int, WaxModelEntry> Tools => tools;
        internal IReadOnlyDictionary<string, int> Colours => colours;
        internal IReadOnlyDictionary<int, WaxRandomShopOffer> Offers => offers;
        internal bool IsEmpty => tools.Count == 0 && colours.Count == 0 && offers.Count == 0;

        internal long TotalYen =>
            tools.Values.Sum(tool => WaxBalanceConfig.ToolPriceYen(tool.Category))
            + colours.Sum(pair => WaxShopPurchase.PriceFor(pair.Key, pair.Value).Value)
            + offers.Values.Sum(offer => offer.PriceYen);

        internal void AddTool(WaxModelEntry tool)
        {
            if (tool != null && tool.Category != WaxModelCategory.Head) tools[tool.Number] = tool;
        }

        internal void RemoveTool(int number) => tools.Remove(number);

        internal void AddColour(string colourId)
        {
            if (WaxShopCatalog.Find(colourId) == null) return;
            colours.TryGetValue(colourId, out int pieces);
            colours[colourId] = pieces + 1;
        }

        internal void RemoveColour(string colourId)
        {
            if (!colours.TryGetValue(colourId, out int pieces)) return;
            if (pieces == 1) colours.Remove(colourId);
            else colours[colourId] = pieces - 1;
        }

        internal void AddOffer(WaxRandomShopOffer offer)
        {
            if (offer != null && !offer.Sold) offers[offer.SlotIndex] = offer;
        }

        internal void RemoveOffer(int slotIndex) => offers.Remove(slotIndex);

        internal bool TryCheckout(WaxProductState state, WaxProductTransactions transactions)
        {
            if (IsEmpty) return false;
            long total = TotalYen;
            if (!transactions.TryCommitNext(() =>
            {
                if (total > state.MoneyYen) return false;
                state.MoneyYen -= total;
                foreach (int number in tools.Keys)
                    if (!state.OwnedToolNumbers.Add(number)) return false;

                foreach (var pair in colours)
                {
                    if (!state.UnlockedColourIds.Contains(pair.Key)) return false;
                    var sku = WaxShopCatalog.Find(pair.Key);
                    var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                    WaxShopPurchase.AddLot(state, units, WaxShopCatalog.ShapeId, WaxShopCatalog.Kind, pair.Value);
                }

                foreach (var offer in offers.Values)
                    if (!WaxRandomShop.TryApplySale(state, offer)) return false;
                return true;
            })) return false;

            foreach (var offer in offers.Values) offer.Sold = true;
            tools.Clear();
            colours.Clear();
            offers.Clear();
            return true;
        }
    }
}
