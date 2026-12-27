using System;
using System.Collections.Generic;
using System.Linq;

namespace Sealingwax.Prototype
{
    internal sealed class WaxHeadDefinition
    {
        internal string HeadId;
        internal string DisplayName;
        internal string PatternResource;
        internal float RadiusMm;
        internal float DiameterMm => RadiusMm * 2f;
        internal long PriceYen;
        internal bool IsDefaultOwned;
    }

    internal static class WaxHeadCatalog
    {
        internal static WaxHeadDefinition Default { get; } = new()
        {
            HeadId = "default",
            DisplayName = "既定ヘッド",
            PatternResource = null,
            RadiusMm = 12.5f,
            PriceYen = 0,
            IsDefaultOwned = true,
        };

        internal static IReadOnlyList<WaxHeadDefinition> All { get; } = Array.AsReadOnly(new WaxHeadDefinition[]
        {
            Default,
            new() { HeadId = "small", DisplayName = "小ヘッド", PatternResource = null, RadiusMm = 10.0f, PriceYen = WaxBalance.Current.HeadPriceSmallYen, IsDefaultOwned = false },
            new() { HeadId = "large", DisplayName = "大ヘッド", PatternResource = null, RadiusMm = 15.0f, PriceYen = WaxBalance.Current.HeadPriceLargeYen, IsDefaultOwned = false },
            new() { HeadId = "pattern-hoshimachi-tsuki", DisplayName = "星待ち月", PatternResource = "hoshimachi-tsuki", RadiusMm = 12.5f, PriceYen = WaxBalance.Current.PatternHeadPriceYen, IsDefaultOwned = false },
            new() { HeadId = "pattern-goben-no-ume", DisplayName = "五弁の梅", PatternResource = "goben-no-ume", RadiusMm = 12.5f, PriceYen = WaxBalance.Current.PatternHeadPriceYen, IsDefaultOwned = false },
            new() { HeadId = "pattern-tabibito-no-rashinban", DisplayName = "旅人の羅針盤", PatternResource = "tabibito-no-rashinban", RadiusMm = 12.5f, PriceYen = WaxBalance.Current.PatternHeadPriceYen, IsDefaultOwned = false },
        }.Concat(WaxHeadPatternCatalog.All).ToArray());

        internal static WaxHeadDefinition Find(string headId)
        {
            if (string.IsNullOrEmpty(headId)) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i].HeadId == headId) return All[i];
            return null;
        }

        internal static WaxHeadDefinition EquippedDefinition(WaxProductState state)
            => state == null ? Default : Find(state.EquippedHeadId) ?? Default;
    }
}
