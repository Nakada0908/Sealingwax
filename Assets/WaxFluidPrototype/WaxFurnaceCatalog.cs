using System;
using System.Collections.Generic;
using System.Linq;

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

        internal static IReadOnlyList<WaxFurnaceDefinition> Original { get; } = Array.AsReadOnly(new WaxFurnaceDefinition[]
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

        // 試験導入の暫定価格。キャンドル炉は800円、電気炉は1,500円。
        internal static IReadOnlyList<WaxFurnaceDefinition> All { get; } = Array.AsReadOnly(Original.Concat(new WaxFurnaceDefinition[]
        {
            new() { FurnaceId = "bridge-warmer", DisplayName = "橋型ウォーマー", ModelKey = "pkg60-001", PriceYen = 800 },
            new() { FurnaceId = "telescoping-warmer", DisplayName = "伸縮ウォーマー", ModelKey = "pkg60-007", PriceYen = 800 },
            new() { FurnaceId = "divided-dual-warmer", DisplayName = "二連ウォーマー", ModelKey = "pkg60-013", PriceYen = 800 },
            new() { FurnaceId = "cast-iron-arch-furnace", DisplayName = "鋳鉄アーチ炉", ModelKey = "pkg60-019", PriceYen = 800 },
            new() { FurnaceId = "airplane-furnace", DisplayName = "飛行機のキャンドル炉", ModelKey = "pkg60-030", PriceYen = 800 },
            new() { FurnaceId = "airplane-electric", DisplayName = "飛行機の電気炉", ModelKey = "pkg60-031", PriceYen = 1_500 },
            new() { FurnaceId = "gear-furnace", DisplayName = "歯車のキャンドル炉", ModelKey = "pkg60-036", PriceYen = 800 },
            new() { FurnaceId = "gear-electric", DisplayName = "歯車の電気炉", ModelKey = "pkg60-037", PriceYen = 1_500 },
            new() { FurnaceId = "gothic-electric", DisplayName = "ゴシックの電気炉", ModelKey = "pkg60-043", PriceYen = 1_500 },
            new() { FurnaceId = "celadon-furnace", DisplayName = "青磁のキャンドル炉", ModelKey = "pkg60-048", PriceYen = 800 },
            new() { FurnaceId = "celadon-electric", DisplayName = "青磁の電気炉", ModelKey = "pkg60-049", PriceYen = 1_500 },
        }).ToArray());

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
