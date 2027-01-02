#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目338：炉一覧と図鑑のアイコン化（グリッド項目数・サムネイル解決と名前セルフォールバック・絞り込み一致）。
    internal static class WaxIconGridChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("サムネイル遅延読み込みとキャッシュ", 0f) == true) yield break;
            CheckLazyThumbnailCache();
            onJudgmentLine?.Invoke("PASS 338 サムネイル遅延読み込み・ヒット/欠番キャッシュ");

            if (reportProgress?.Invoke("炉一覧グリッドとフォールバック", 0.3f) == true) yield break;
            CheckFurnaceGrid();
            onJudgmentLine?.Invoke("PASS 338 炉一覧17件一致・状態判定・pkg60 14件解決・当初3炉および欠番の名前セルフォールバック");
            yield return null;

            if (reportProgress?.Invoke("図鑑グリッドと絞り込み一致", 0.65f) == true) yield break;
            CheckEncyclopediaGrid();
            onJudgmentLine?.Invoke("PASS 338 図鑑絞り込み件数一致（494/6/1/136/0）・詳細選択・サンプル解決・欠番名前セルフォールバック");

            if (reportProgress?.Invoke("可視行計算", 0.9f) == true) yield break;
            CheckVisibleRowRange();
            onJudgmentLine?.Invoke("PASS 338 可視行計算（空・17件5列・494件4列・スクロール上下端クランプ）");
        }

        private static void CheckLazyThumbnailCache()
        {
            var dummy = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                int loadCalls = 0;
                var cache = new WaxModelThumbnailCache(number =>
                {
                    loadCalls++;
                    return number == 1 ? dummy : null;
                });

                Require(loadCalls == 0 && !cache.ContainsCached(1),
                    "338 サムネイルキャッシュ生成直後にローダが呼ばれています。");

                Texture2D first = cache.Get(1);
                Require(ReferenceEquals(first, dummy) && loadCalls == 1 && cache.ContainsCached(1),
                    "338 初回 Get(1) が期待したテクスチャを返しません。");

                Texture2D second = cache.Get(1);
                Require(ReferenceEquals(second, dummy) && loadCalls == 1,
                    "338 2回目の Get(1) がキャッシュを使用していません。");

                Texture2D missingFirst = cache.Get(999);
                Texture2D missingSecond = cache.Get(999);
                Require(missingFirst == null && missingSecond == null && loadCalls == 2 && cache.ContainsCached(999),
                    "338 欠番999の null 結果がキャッシュされていません。");

                Require(cache.Get(0) == null && cache.Get(-5) == null && loadCalls == 2,
                    "338 不正なカタログ番号でローダが呼ばれました。");

                cache.Clear();
                Require(!cache.ContainsCached(1) && !cache.ContainsCached(999),
                    "338 Clear 後にキャッシュが残っています。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(dummy);
            }
        }

        private static void CheckFurnaceGrid()
        {
            var allFurnaces = WaxFurnaceCatalog.All;
            Require(allFurnaces.Count == 17, $"338 炉一覧の総数が17件ではありません: {allFurnaces.Count}");

            // 初期状態（標準炉のみ所持・装備、所持金0）
            var initialState = new WaxProductState { MoneyYen = 0 };
            List<WaxFurnaceGridItem> initialItems = WaxIconGrid.BuildFurnaceItems(initialState);
            Require(initialItems.Count == allFurnaces.Count
                && initialItems.Select(item => item.Furnace).SequenceEqual(allFurnaces),
                "338 初期状態の炉グリッド項目数または順序が WaxFurnaceCatalog.All と一致しません。");

            WaxFurnaceDefinition initialEquipped = WaxFurnaceCatalog.EquippedDefinition(initialState);
            foreach (WaxFurnaceGridItem item in initialItems)
            {
                bool expectedEquipped = item.Furnace == initialEquipped;
                bool expectedOwned = WaxFurnaceCatalog.IsOwned(initialState, item.Furnace.FurnaceId);
                bool expectedInteract = !expectedEquipped
                    && (expectedOwned || item.Furnace.PriceYen <= initialState.MoneyYen);
                Require(item.IsEquipped == expectedEquipped
                    && item.IsOwned == expectedOwned
                    && item.CanInteract == expectedInteract
                    && !string.IsNullOrEmpty(item.Label)
                    && item.Label.Contains(item.Furnace.DisplayName, StringComparison.Ordinal),
                    $"338 初期状態の炉セル判定が不正です: {item.Furnace.FurnaceId}");
            }

            // 購入済み・装備変更状態（bridge-warmer 所持・装備、所持金10,000円）
            var equippedState = new WaxProductState
            {
                MoneyYen = 10_000,
                EquippedFurnaceId = "bridge-warmer",
            };
            equippedState.OwnedFurnaceIds.Add("bridge-warmer");
            List<WaxFurnaceGridItem> equippedItems = WaxIconGrid.BuildFurnaceItems(equippedState);
            Require(equippedItems.Count == allFurnaces.Count,
                "338 装備変更後の炉グリッド項目数が WaxFurnaceCatalog.All と一致しません。");

            WaxFurnaceDefinition activeEquipped = WaxFurnaceCatalog.EquippedDefinition(equippedState);
            foreach (WaxFurnaceGridItem item in equippedItems)
            {
                bool expectedEquipped = item.Furnace == activeEquipped;
                bool expectedOwned = WaxFurnaceCatalog.IsOwned(equippedState, item.Furnace.FurnaceId);
                bool expectedInteract = !expectedEquipped
                    && (expectedOwned || item.Furnace.PriceYen <= equippedState.MoneyYen);
                Require(item.IsEquipped == expectedEquipped
                    && item.IsOwned == expectedOwned
                    && item.CanInteract == expectedInteract,
                    $"338 装備変更後の炉セル判定が不正です: {item.Furnace.FurnaceId}");
            }

            // 実ローダで全17炉のサムネイル解決と当初3炉の名前セルフォールバックを確認
            var realCache = new WaxModelThumbnailCache();
            var originalIds = new HashSet<string>(WaxFurnaceCatalog.Original.Select(f => f.FurnaceId), StringComparer.Ordinal);
            int resolvedCount = 0;
            int fallbackCount = 0;
            foreach (WaxFurnaceGridItem item in initialItems)
            {
                if (originalIds.Contains(item.Furnace.FurnaceId))
                {
                    Require(!item.CatalogNumber.HasValue
                        && item.ResolveThumbnail(realCache) == null
                        && item.UsesNameFallback(realCache)
                        && !string.IsNullOrEmpty(item.Label)
                        && item.Label.Contains(item.Furnace.DisplayName, StringComparison.Ordinal),
                        $"338 当初炉が名前セルフォールバックになっていません: {item.Furnace.FurnaceId}");
                    fallbackCount++;
                }
                else
                {
                    Require(item.CatalogNumber.HasValue
                        && item.ResolveThumbnail(realCache) != null
                        && !item.UsesNameFallback(realCache),
                        $"338 試験導入炉のサムネイルが解決できません: {item.Furnace.FurnaceId} ({item.Furnace.ModelKey})");
                    resolvedCount++;
                }
            }
            Require(resolvedCount == 14 && fallbackCount == 3,
                $"338 炉サムネイル集計が想定外です: resolved={resolvedCount} fallback={fallbackCount}");

            // 欠番999を持つ仮炉（実ローダ）で名前セルフォールバック
            var missingFurnace = new WaxFurnaceDefinition
            {
                FurnaceId = "missing-furnace-338",
                DisplayName = "欠番検証炉",
                ModelKey = "pkg60-999",
                PriceYen = 800,
            };
            List<WaxFurnaceGridItem> missingItems = WaxIconGrid.BuildFurnaceItems(new[] { missingFurnace }, initialState);
            Require(missingItems.Count == 1
                && missingItems[0].CatalogNumber == 999
                && missingItems[0].ResolveThumbnail(realCache) == null
                && missingItems[0].UsesNameFallback(realCache)
                && missingItems[0].Label.Contains("欠番検証炉", StringComparison.Ordinal),
                "338 欠番999炉の実ローダフォールバックが不正です。");

            // 実在炉に null 返却ローダを渡したケースでも名前セルフォールバック
            var nullCache = new WaxModelThumbnailCache(_ => null);
            var bridgeFurnace = WaxFurnaceCatalog.Find("bridge-warmer");
            List<WaxFurnaceGridItem> nullLoadedItems = WaxIconGrid.BuildFurnaceItems(new[] { bridgeFurnace }, initialState);
            Require(nullLoadedItems.Count == 1
                && nullLoadedItems[0].CatalogNumber == 1
                && nullLoadedItems[0].ResolveThumbnail(nullCache) == null
                && nullLoadedItems[0].UsesNameFallback(nullCache)
                && nullLoadedItems[0].Label.Contains(bridgeFurnace.DisplayName, StringComparison.Ordinal),
                "338 null返却ローダ時の炉名前セルフォールバックが不正です。");
        }

        private static void CheckEncyclopediaGrid()
        {
            var encyclopedia = new WaxModelEncyclopedia();
            AssertEncyclopediaGridMatches(encyclopedia, 494, "全件");

            encyclopedia.Filter("万華鏡", null);
            var kaleidoItems = AssertEncyclopediaGridMatches(encyclopedia, 6, "万華鏡");
            Require(kaleidoItems.Select(item => item.CatalogNumber).SequenceEqual(Enumerable.Range(304, 6)),
                "338 万華鏡のグリッド番号が304～309番と一致しません。");

            encyclopedia.Filter("万華鏡", WaxModelCategory.Furnace);
            var filteredItems = AssertEncyclopediaGridMatches(encyclopedia, 1, "万華鏡+炉");
            Require(filteredItems[0].CatalogNumber == 304,
                "338 万華鏡+炉のグリッド項目が304番ではありません。");
            encyclopedia.Select(filteredItems[0].CatalogNumber);
            Require(encyclopedia.Selected == WaxModelCatalog.Find(304),
                "338 グリッド項目からの詳細選択が304番と一致しません。");

            encyclopedia.Filter("", WaxModelCategory.Furnace);
            AssertEncyclopediaGridMatches(encyclopedia, 136, "炉");

            encyclopedia.Filter("存在しない検索語XYZ338", null);
            AssertEncyclopediaGridMatches(encyclopedia, 0, "不一致検索");

            // 実在サンプル項目（1, 304, 429, 495）でサムネイル解決を確認
            var realCache = new WaxModelThumbnailCache();
            foreach (int number in new[] { 1, 304, 429, 495 })
            {
                WaxModelEntry entry = WaxModelCatalog.Find(number);
                Require(entry != null, $"338 サンプル項目 {number} がカタログに見つかりません。");
                List<WaxEncyclopediaGridItem> items = WaxIconGrid.BuildEncyclopediaItems(new[] { entry });
                Require(items.Count == 1
                    && items[0].CatalogNumber == number
                    && items[0].ResolveThumbnail(realCache) != null
                    && !items[0].UsesNameFallback(realCache)
                    && !string.IsNullOrEmpty(items[0].Label),
                    $"338 図鑑サンプル項目 {number} のサムネイルが解決できません。");
            }

            // 欠番999の仮エントリ（実ローダ）で名前セルフォールバック
            var missingEntry = new WaxModelEntry(
                999, "欠番確認", "存在しないモデル", WaxModelCategory.Other, "missing/999.glb", null);
            List<WaxEncyclopediaGridItem> missingItems = WaxIconGrid.BuildEncyclopediaItems(new[] { missingEntry });
            Require(missingItems.Count == 1
                && missingItems[0].CatalogNumber == 999
                && missingItems[0].ResolveThumbnail(realCache) == null
                && missingItems[0].UsesNameFallback(realCache)
                && missingItems[0].Label.Contains("存在しないモデル", StringComparison.Ordinal),
                "338 欠番999図鑑項目の実ローダフォールバックが不正です。");

            // 実在304に null 返却ローダを渡したケースでも名前セルフォールバック
            var nullCache = new WaxModelThumbnailCache(_ => null);
            var validEntry = WaxModelCatalog.Find(304);
            List<WaxEncyclopediaGridItem> nullItems = WaxIconGrid.BuildEncyclopediaItems(new[] { validEntry });
            Require(nullItems.Count == 1
                && nullItems[0].CatalogNumber == 304
                && nullItems[0].ResolveThumbnail(nullCache) == null
                && nullItems[0].UsesNameFallback(nullCache)
                && nullItems[0].Label.Contains(validEntry.Name, StringComparison.Ordinal),
                "338 null返却ローダ時の図鑑名前セルフォールバックが不正です。");
        }

        private static List<WaxEncyclopediaGridItem> AssertEncyclopediaGridMatches(
            WaxModelEncyclopedia encyclopedia, int expectedCount, string label)
        {
            List<WaxEncyclopediaGridItem> items = WaxIconGrid.BuildEncyclopediaItems(encyclopedia.Results);
            Require(encyclopedia.Results.Count == expectedCount
                && items.Count == encyclopedia.Results.Count
                && items.Select(item => item.Entry).SequenceEqual(encyclopedia.Results),
                $"338 図鑑絞り込み「{label}」でグリッド項目数または項目列が一致しません。");
            return items;
        }

        private static void CheckVisibleRowRange()
        {
            Require(WaxIconGrid.ComputeVisibleRowRange(0, 5, 0f, 580f, 180f) == (0, 0, 0),
                "338 空リストの可視行範囲が (0, 0, 0) ではありません。");

            var (f1, l1, t1) = WaxIconGrid.ComputeVisibleRowRange(17, 5, 0f, 580f, 180f);
            Require(t1 == 4 && f1 == 0 && l1 == 4,
                $"338 17件5列の可視行範囲が不正です: ({f1}, {l1}, {t1})");

            var (f2, l2, t2) = WaxIconGrid.ComputeVisibleRowRange(494, 4, 0f, 410f, 152f);
            Require(t2 == 124 && f2 == 0 && l2 == 3,
                $"338 494件4列先頭の可視行範囲が不正です: ({f2}, {l2}, {t2})");

            var (f3, l3, t3) = WaxIconGrid.ComputeVisibleRowRange(494, 4, -50f, 410f, 152f);
            Require(t3 == 124 && f3 == 0 && l3 == 3,
                $"338 負スクロール時のクランプが不正です: ({f3}, {l3}, {t3})");

            var (f4, l4, t4) = WaxIconGrid.ComputeVisibleRowRange(494, 4, 999999f, 410f, 152f);
            Require(t4 == 124 && f4 == 124 && l4 == 124,
                $"338 末尾超えスクロール時のクランプが不正です: ({f4}, {l4}, {t4})");
        }
    }
}
#endif
