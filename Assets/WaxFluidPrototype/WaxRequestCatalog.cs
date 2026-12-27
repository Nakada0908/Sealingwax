using System;
using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal sealed class WaxRequestDefinition
    {
        internal string Id;
        internal string RequiredColourId;
        internal string UnlockFeatureId;
        internal string StoryId;
    }

    internal static class WaxRequestCatalog
    {
        internal static readonly IReadOnlyList<WaxRequestDefinition> All = Array.AsReadOnly(new WaxRequestDefinition[]
        {
            new() { Id = "req-001", RequiredColourId = "red", UnlockFeatureId = "feature:glitter", StoryId = "story-001" },
            new() { Id = "req-002", RequiredColourId = "gold", UnlockFeatureId = "feature:mould", StoryId = "story-002" },
            new() { Id = "req-003", RequiredColourId = "blue", UnlockFeatureId = "", StoryId = "story-003" },
            new() { Id = "req-004", RequiredColourId = "white", UnlockFeatureId = "", StoryId = "story-004" },
            new() { Id = "req-005", RequiredColourId = "green", UnlockFeatureId = "", StoryId = "story-005" },
            new() { Id = "req-006", RequiredColourId = "black", UnlockFeatureId = "", StoryId = "story-006" },
        });

        internal static WaxRequestDefinition Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i].Id == id) return All[i];
            return null;
        }

        internal static WaxRequestDefinition Current(WaxProductState state)
        {
            var progress = state.RequestProgress;
            var current = Find(progress.CurrentRequestId);
            if (current != null && !progress.ClearedRequestIds.Contains(current.Id)) return current;

            for (int i = 0; i < All.Count; i++)
                if (!progress.ClearedRequestIds.Contains(All[i].Id)) return All[i];
            return null;
        }

        internal static string DominantColourId(WaxColorTotals totals)
        {
            if (totals.IsZero) return null;
            var direction = Normalize(totals.R, totals.G, totals.B);
            double bestDistance = double.PositiveInfinity;
            string bestColourId = null;
            // SKU はパレット順。同距離なら先に見つかった色を残す。
            for (int i = 0; i < WaxShopCatalog.Colours.Count; i++)
            {
                var sku = WaxShopCatalog.Colours[i];
                var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                var colour = Normalize(units.x, units.y, units.z);
                double dr = direction.r - colour.r;
                double dg = direction.g - colour.g;
                double db = direction.b - colour.b;
                double distance = dr * dr + dg * dg + db * db;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                bestColourId = sku.ColourId;
            }
            return bestColourId;
        }

        private static (double r, double g, double b) Normalize(double r, double g, double b)
        {
            double length = Math.Sqrt(r * r + g * g + b * b);
            return (r / length, g / length, b / length);
        }
    }
}
