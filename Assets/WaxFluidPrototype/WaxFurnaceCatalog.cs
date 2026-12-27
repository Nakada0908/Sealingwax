using System;
using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal sealed class WaxFurnaceDefinition
    {
        internal string FurnaceId;
        internal string DisplayName;
        internal string ModelKey;
        internal long PriceYen;
        internal bool IsDefaultOwned;
    }

    internal static class WaxFurnaceCatalog
    {
        internal const string DefaultFurnaceId = "wooden-standard";

        internal static WaxFurnaceDefinition Default { get; } = new()
        {
            FurnaceId = DefaultFurnaceId,
            DisplayName = "木製の標準炉",
            ModelKey = "pkg54-wooden",
            PriceYen = 0,
            IsDefaultOwned = true,
        };

        internal static IReadOnlyList<WaxFurnaceDefinition> All { get; } = Array.AsReadOnly(new WaxFurnaceDefinition[]
        {
            Default,
            new()
            {
                FurnaceId = "quiet-kiln",
                DisplayName = "霧青の角丸陶器炉",
                ModelKey = "pkg59-quiet-kiln",
                PriceYen = WaxBalance.Current.FurnacePriceQuietKilnYen,
                IsDefaultOwned = false,
            },
            new()
            {
                FurnaceId = "astral",
                DisplayName = "星環の封蝋炉",
                ModelKey = "pkg48-astral",
                PriceYen = WaxBalance.Current.FurnacePriceAstralYen,
                IsDefaultOwned = false,
            },
        });

        internal static WaxFurnaceDefinition Find(string furnaceId)
        {
            if (string.IsNullOrEmpty(furnaceId)) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i].FurnaceId == furnaceId) return All[i];
            return null;
        }

        internal static bool IsOwned(WaxProductState state, string furnaceId)
            => state != null && IsOwned(state, Find(furnaceId));

        private static bool IsOwned(WaxProductState state, WaxFurnaceDefinition furnace)
            => furnace != null && (furnace.IsDefaultOwned
                || (state.OwnedFurnaceIds != null && state.OwnedFurnaceIds.Contains(furnace.FurnaceId)));

        internal static WaxFurnaceDefinition EquippedDefinition(WaxProductState state)
        {
            if (state == null) return Default;
            var equipped = Find(state.EquippedFurnaceId);
            return IsOwned(state, equipped) ? equipped : Default;
        }
    }
}
