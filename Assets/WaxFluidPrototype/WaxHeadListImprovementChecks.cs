#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadListImprovementChecks
    {
        private const int IconSize = WaxHeadPreviewData.PreviewSize;
        private const int IconByteLength = IconSize * IconSize * 4;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("全ヘッドの日本語名検証", 0f) == true) yield break;
            CheckJapaneseDisplayNames();
            onJudgmentLine?.Invoke($"PASS 289 全{WaxHeadCatalog.All.Count}件の表示名が日本語名かつ重複なし");

            if (reportProgress?.Invoke("検索・並び替え・絞り込み検証", 0.25f) == true) yield break;
            CheckSearchSortAndFilter();
            onJudgmentLine?.Invoke("PASS 289 名前検索・名前順/既定順・未所持表示対象・サイズ/形絞り込み・データ駆動拡張");

            if (reportProgress?.Invoke("全ヘッドの形アイコン生成とキャッシュ検証", 0.5f) == true) yield break;
            foreach (var step in CheckIcons(reportProgress)) yield return step;
            onJudgmentLine?.Invoke($"PASS 289 全{WaxHeadCatalog.All.Count}件の形アイコン生成・形状差異・キャッシュ・フォールバック");
        }

        private static void CheckJapaneseDisplayNames()
        {
            var heads = WaxHeadCatalog.All;
            Require(heads.Count == 199, $"289 ヘッド総数が想定外です: {heads.Count}");
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var head in heads)
            {
                Require(!string.IsNullOrWhiteSpace(head.DisplayName),
                    $"289 表示名が空です: {head.HeadId}");
                Require(!WaxHeadListQuery.ContainsAsciiLetter(head.DisplayName),
                    $"289 表示名に英語文字が残っています: {head.HeadId} => {head.DisplayName}");
                Require(!string.Equals(head.DisplayName, head.HeadId, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(head.PatternResource)
                        || !string.Equals(head.DisplayName, head.PatternResource, StringComparison.OrdinalIgnoreCase)),
                    $"289 表示名がスラッグのままです: {head.HeadId} => {head.DisplayName}");
                Require(names.Add(head.DisplayName),
                    $"289 表示名が重複しています: {head.HeadId} => {head.DisplayName}");
            }
        }

        private static void CheckSearchSortAndFilter()
        {
            var heads = WaxHeadCatalog.All;
            var state = new WaxProductState { EquippedHeadId = "pattern-002" };
            state.OwnedHeadIds.Add("pattern-002");
            state.OwnedHeadIds.Add("small");

            // 未所持も一覧に含まれること＋既定順（装備中→所持→未所持）
            var defaultList = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter());
            Require(defaultList.Count == heads.Count
                && defaultList[0].HeadId == "pattern-002"
                && defaultList.Any(h => !WaxHeadListOrder.IsOwned(h, state)),
                "289 既定一覧に未所持ヘッドが含まれないか装備中が先頭ではありません。");

            // 名前検索
            var searchAsanagi = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(searchText: "朝凪"));
            Require(searchAsanagi.Count == 1 && searchAsanagi[0].HeadId == "pattern-002",
                "289 日本語検索「朝凪」が pattern-002 に一致しません。");

            var searchSkate = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(searchText: "スケート"));
            Require(searchSkate.Count == 1 && searchSkate[0].HeadId == "pattern-190",
                "289 日本語検索「スケート」が pattern-190 に一致しません。");

            var searchHeart = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(searchText: "ハート"));
            Require(searchHeart.Any(h => h.HeadId == "pattern-121")
                && searchHeart.Any(h => h.HeadId == "pattern-156"),
                "289 日本語検索「ハート」が期待する柄に一致しません。");

            var searchEllipse = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(searchText: "楕円"));
            Require(searchEllipse.Any(h => h.HeadId == "blank-004"),
                "289 日本語検索「楕円」が blank-004 に一致しません。");

            var searchNone = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(searchText: "存在しない名前XYZ"));
            Require(searchNone.Count == 0, "289 不一致検索が空になりません。");

            var searchBlank = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(searchText: "   "));
            Require(searchBlank.Count == heads.Count, "289 空白のみ検索で全件になりません。");

            // 名前順ソート
            var byName = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(sortMode: WaxHeadListSort.Name));
            Require(byName.Count == heads.Count, "289 名前順ソートで件数が変わりました。");
            for (int i = 1; i < byName.Count; i++)
            {
                int cmp = string.CompareOrdinal(byName[i - 1].DisplayName, byName[i].DisplayName);
                Require(cmp < 0 || (cmp == 0 && string.CompareOrdinal(byName[i - 1].HeadId, byName[i].HeadId) <= 0),
                    $"289 名前順ソートが壊れています: {byName[i - 1].DisplayName} > {byName[i].DisplayName}");
            }

            // サイズ絞り込み（既定3区分が全件を過不足なく分割）
            var smallHeads = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(sizeCategoryId: "small"));
            var mediumHeads = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(sizeCategoryId: "medium"));
            var largeHeads = WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(sizeCategoryId: "large"));
            Require(smallHeads.Any(h => h.HeadId == "small") && smallHeads.Any(h => h.HeadId == "blank-010"),
                "289 サイズ「小」に small / blank-010 が含まれません。");
            Require(mediumHeads.Any(h => h.HeadId == "default") && mediumHeads.Any(h => h.HeadId == "blank-004")
                && mediumHeads.Any(h => h.HeadId == "blank-016"),
                "289 サイズ「中」に default / blank-004 / blank-016 が含まれません。");
            Require(largeHeads.Count == 1 && largeHeads[0].HeadId == "large",
                "289 サイズ「大」が large の1件ではありません。");
            Require(smallHeads.Count + mediumHeads.Count + largeHeads.Count == heads.Count,
                "289 サイズ区分合計が全件数と一致しません。");

            // データ駆動拡張（4区分テーブル）
            var customSizes = new[]
            {
                new WaxHeadSizeCategory("xs", "極小", 0f, 21f),
                new WaxHeadSizeCategory("s", "やや小", 21f, 24f),
                new WaxHeadSizeCategory("m", "標準", 24f, 28f),
                new WaxHeadSizeCategory("xl", "特大", 28f, float.PositiveInfinity),
            };
            var customS = WaxHeadListQuery.FilterAndSort(heads, state,
                new WaxHeadListFilter(sizeCategoryId: "s"), sizeCategories: customSizes);
            Require(customS.Count == 1 && customS[0].HeadId == "blank-016",
                "289 カスタム4区分テーブルでの絞り込みが不一致です。");

            // 形絞り込み
            var circles = WaxHeadListQuery.FilterAndSort(heads, state,
                new WaxHeadListFilter(shapeCategoryId: WaxHeadListQuery.CircleShapeId));
            var nonCircles = WaxHeadListQuery.FilterAndSort(heads, state,
                new WaxHeadListFilter(shapeCategoryId: WaxHeadListQuery.NonCircleShapeId));
            Require(circles.Count == 196 && nonCircles.Count == 3,
                $"289 形絞り込みの円/非円形件数が不一致です: circle={circles.Count} nonCircle={nonCircles.Count}");
            Require(WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(shapeCategoryId: "ellipse"))
                .Select(h => h.HeadId).SequenceEqual(new[] { "blank-004" }), "289 形「楕円」が不一致です。");
            Require(WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(shapeCategoryId: "square"))
                .Select(h => h.HeadId).SequenceEqual(new[] { "blank-010" }), "289 形「四角」が不一致です。");
            Require(WaxHeadListQuery.FilterAndSort(heads, state, new WaxHeadListFilter(shapeCategoryId: "hexagon"))
                .Select(h => h.HeadId).SequenceEqual(new[] { "blank-016" }), "289 形「六角」が不一致です。");

            // 複合絞り込み
            var combined = WaxHeadListQuery.FilterAndSort(heads, state,
                new WaxHeadListFilter(searchText: "ヘッド", sizeCategoryId: "small",
                    shapeCategoryId: WaxHeadListQuery.NonCircleShapeId));
            Require(combined.Count == 1 && combined[0].HeadId == "blank-010",
                "289 複合絞り込み（名前＋サイズ＋形）が不一致です。");

            // 未知IDは空
            Require(WaxHeadListQuery.FilterAndSort(heads, state,
                new WaxHeadListFilter(sizeCategoryId: "unknown-size")).Count == 0,
                "289 未知サイズIDが空になりません。");
            Require(WaxHeadListQuery.FilterAndSort(heads, state,
                new WaxHeadListFilter(shapeCategoryId: "unknown-shape")).Count == 0,
                "289 未知形IDが空になりません。");
        }

        private static IEnumerable<object> CheckIcons(Func<string, float, bool> reportProgress)
        {
            var heads = WaxHeadCatalog.All;
            var cache = new WaxHeadPreviewCache();
            try
            {
                for (int i = 0; i < heads.Count; i++)
                {
                    var head = heads[i];
                    if (reportProgress?.Invoke(head.DisplayName, 0.5f + 0.45f * i / heads.Count) == true) yield break;

                    byte[] rgba = WaxHeadPreviewCache.BuildIconOrFallback(head, out bool usedFallback);
                    Require(!usedFallback, $"289 アイコン生成がフォールバックしました: {head.HeadId}");
                    Require(rgba != null && rgba.Length == IconByteLength,
                        $"289 アイコンRGBA長さが不一致です: {head.HeadId}");
                    int opaque = CountOpaquePixels(rgba);
                    int transparent = CountTransparentPixels(rgba);
                    Require(opaque > 0 && transparent > 0,
                        $"289 アイコンの透明/不透明領域が不正です: {head.HeadId} opaque={opaque} transparent={transparent}");
                    yield return null;
                }

                // キャッシュ動作
                var defaultHead = WaxHeadCatalog.Find("default");
                var tex1 = cache.Get(defaultHead);
                var tex2 = cache.Get(defaultHead);
                Require(tex1 != null && tex1.width == IconSize && tex1.height == IconSize
                    && ReferenceEquals(tex1, tex2) && cache.ContainsCached(defaultHead.HeadId),
                    "289 アイコンキャッシュが同一Texture2Dを返しません。");

                // サイズによる不透明面積の単調増加（小 < 中 < 大）
                int smallArea = CountOpaquePixels(WaxHeadPreviewCache.BuildIconOrFallback(WaxHeadCatalog.Find("small"), out _));
                int mediumArea = CountOpaquePixels(WaxHeadPreviewCache.BuildIconOrFallback(defaultHead, out _));
                int largeArea = CountOpaquePixels(WaxHeadPreviewCache.BuildIconOrFallback(WaxHeadCatalog.Find("large"), out _));
                Require(smallArea < mediumArea && mediumArea < largeArea,
                    $"289 サイズ別アイコン面積が単調増加ではありません: small={smallArea} medium={mediumArea} large={largeArea}");

                // 非円形3種が円と別画像
                byte[] defaultIcon = WaxHeadPreviewCache.BuildIconOrFallback(defaultHead, out _);
                foreach (var blankId in new[] { "blank-004", "blank-010", "blank-016" })
                {
                    byte[] blankIcon = WaxHeadPreviewCache.BuildIconOrFallback(WaxHeadCatalog.Find(blankId), out bool fb);
                    Require(!fb && !blankIcon.SequenceEqual(defaultIcon),
                        $"289 非円形アイコンが円と同じです: {blankId}");
                }

                // 柄ありと無地円が別画像
                byte[] patternIcon = WaxHeadPreviewCache.BuildIconOrFallback(WaxHeadCatalog.Find("pattern-121"), out bool patFb);
                Require(!patFb && !patternIcon.SequenceEqual(defaultIcon),
                    "289 柄アイコンが無地円と同じです: pattern-121");

                // 将来のシルエット＋柄合成ヘッド
                var silhouette = new WaxHeadDefinition
                {
                    HeadId = "check-silhouette-289",
                    DisplayName = "検証シルエット",
                    PatternResource = "pattern-121",
                    Outline = WaxHeadOutline.Ellipse(14.5f, 10.75f),
                    RadiusMm = 12.5f,
                };
                byte[] ovalIcon = WaxHeadPreviewCache.BuildIconOrFallback(WaxHeadCatalog.Find("blank-004"), out _);
                byte[] silIcon = WaxHeadPreviewCache.BuildIconOrFallback(silhouette, out bool silFb);
                Require(!silFb && !silIcon.SequenceEqual(patternIcon) && !silIcon.SequenceEqual(ovalIcon),
                    "289 シルエット＋柄のアイコンが円柄/無地楕円と区別できません。");

                // 欠損リソースでのフォールバック
                var missing = new WaxHeadDefinition
                {
                    HeadId = "missing-pattern-289",
                    DisplayName = "欠損柄テスト",
                    PatternResource = "does-not-exist-289",
                    RadiusMm = 12.5f,
                };
                byte[] fallbackIcon = WaxHeadPreviewCache.BuildIconOrFallback(missing, out bool usedMissingFallback);
                Require(usedMissingFallback && fallbackIcon != null && fallbackIcon.Length == IconByteLength,
                    "289 欠損リソースのフォールバックが有効な画像を返しません。");
                var fallbackTex = cache.Get(missing);
                Require(fallbackTex != null && fallbackTex.width == IconSize && fallbackTex.height == IconSize,
                    "289 欠損リソースのフォールバックTexture2Dが無効です。");
            }
            finally
            {
                cache.Clear();
            }
        }

        private static int CountOpaquePixels(byte[] rgba)
        {
            int count = 0;
            for (int i = 3; i < rgba.Length; i += 4)
                if (rgba[i] >= 200) count++;
            return count;
        }

        private static int CountTransparentPixels(byte[] rgba)
        {
            int count = 0;
            for (int i = 3; i < rgba.Length; i += 4)
                if (rgba[i] == 0) count++;
            return count;
        }
    }
}
#endif
