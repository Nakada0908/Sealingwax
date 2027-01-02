using System;
using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal sealed class WaxHeadDefinition
    {
        internal string HeadId;
        internal string DisplayName;
        internal string PatternResource;
        internal bool HasPattern => !string.IsNullOrEmpty(PatternResource);
        internal string ModelKey;
        internal WaxHeadOutline Outline;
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

        // 価格は WaxBalance（Resources.Load を伴う）から読むため、静的初期化子では構築せず初回アクセス時に遅延させる。
        private static bool loaded;
        private static IReadOnlyList<WaxHeadDefinition> original;
        private static IReadOnlyList<WaxHeadDefinition> all;
        private static Dictionary<string, WaxHeadDefinition> byId;

        // 241b・241c の対象は従来の193件。試験導入分は278で検証する。
        internal static IReadOnlyList<WaxHeadDefinition> Original
        {
            get { EnsureLoaded(); return original; }
        }

        internal static IReadOnlyList<WaxHeadDefinition> All
        {
            get { EnsureLoaded(); return all; }
        }

        private static void EnsureLoaded()
        {
            if (loaded) return;

            var patterns = WaxHeadPatternCatalog.All;
            var originalList = new List<WaxHeadDefinition>(6 + patterns.Count)
            {
                Default,
                new() { HeadId = "small", DisplayName = "小ヘッド", PatternResource = null, RadiusMm = 10.0f, PriceYen = WaxBalance.Current.HeadPriceSmallYen, IsDefaultOwned = false },
                new() { HeadId = "large", DisplayName = "大ヘッド", PatternResource = null, RadiusMm = 15.0f, PriceYen = WaxBalance.Current.HeadPriceLargeYen, IsDefaultOwned = false },
                new() { HeadId = "pattern-hoshimachi-tsuki", DisplayName = "星待ち月", PatternResource = "hoshimachi-tsuki", RadiusMm = 12.5f, PriceYen = WaxBalance.Current.PatternHeadPriceYen, IsDefaultOwned = false },
                new() { HeadId = "pattern-goben-no-ume", DisplayName = "五弁の梅", PatternResource = "goben-no-ume", RadiusMm = 12.5f, PriceYen = WaxBalance.Current.PatternHeadPriceYen, IsDefaultOwned = false },
                new() { HeadId = "pattern-tabibito-no-rashinban", DisplayName = "旅人の羅針盤", PatternResource = "tabibito-no-rashinban", RadiusMm = 12.5f, PriceYen = WaxBalance.Current.PatternHeadPriceYen, IsDefaultOwned = false },
            };
            for (int i = 0; i < patterns.Count; i++)
                originalList.Add(patterns[i]);

            var allList = new List<WaxHeadDefinition>(originalList.Count + 6);
            allList.AddRange(originalList);
            allList.Add(CreateModelHead("model-029", "蜂"));
            allList.Add(CreateModelHead("model-035", "ペガサス"));
            allList.Add(CreateModelHead("model-047", "バラ窓"));
            allList.Add(CreateBlankShapeHead("blank-004", "楕円ヘッド（無地）", 12.5f, WaxHeadOutline.Ellipse(14.5f, 10.75f)));
            allList.Add(CreateBlankShapeHead("blank-010", "四角ヘッド（無地）", 10.0f, WaxHeadOutline.RoundedSquare(10.0f, 0.7f)));
            allList.Add(CreateBlankShapeHead("blank-016", "六角ヘッド（無地）", 11.5f, WaxHeadOutline.RegularHexagon(11.5f)));

            var index = new Dictionary<string, WaxHeadDefinition>(allList.Count, StringComparer.Ordinal);
            for (int i = 0; i < allList.Count; i++)
            {
                var head = allList[i];
                if (!index.ContainsKey(head.HeadId)) index.Add(head.HeadId, head);
            }

            original = originalList.AsReadOnly();
            all = allList.AsReadOnly();
            byId = index;
            loaded = true;
        }

        private static WaxHeadDefinition CreateModelHead(string id, string displayName) => new()
        {
            HeadId = id,
            DisplayName = displayName,
            PatternResource = id,
            ModelKey = id,
            RadiusMm = 12.5f,
            PriceYen = WaxBalanceConfig.ForgeHeadPriceYen,
            IsDefaultOwned = false,
        };

        private static WaxHeadDefinition CreateBlankShapeHead(string id, string displayName, float radiusMm, WaxHeadOutline outline) => new()
        {
            HeadId = id,
            DisplayName = displayName,
            PatternResource = null,
            ModelKey = id,
            Outline = outline,
            RadiusMm = radiusMm,
            PriceYen = WaxBalanceConfig.ForgeHeadPriceYen,
            IsDefaultOwned = false,
        };

        internal static WaxHeadDefinition Find(string headId)
        {
            if (string.IsNullOrEmpty(headId)) return null;
            EnsureLoaded();
            return byId.TryGetValue(headId, out var head) ? head : null;
        }

        internal static WaxHeadDefinition EquippedDefinition(WaxProductState state)
            => state == null ? Default : Find(state.EquippedHeadId) ?? Default;
    }
}
