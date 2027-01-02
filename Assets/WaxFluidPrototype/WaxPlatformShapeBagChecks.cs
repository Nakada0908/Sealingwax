#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor.SceneManagement;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    // 項目365：平台のランダム袋に形のランダム（496＋pkg224 の 520〜525）を組み込んだ検証。
    internal static class WaxPlatformShapeBagChecks
    {
        private const float Tolerance = 0.05f;
        private const int DrawDaysToCoverAllShapes = 60;

        private static readonly (string ShapeId, string FileName, string RootName, int WaxBeadsTriangles)[] ExpectedShapeBags =
        {
            (WaxShopCatalog.ShapeId, "wax_bag.glb", "WaxBag496", 15000),
            ("sphere", "wax_bag_sphere_520.glb", "WaxBag520", 68200),
            ("heart", "wax_bag_heart_521.glb", "WaxBag521", 54744),
            ("star", "wax_bag_star_522.glb", "WaxBag522", 45310),
            ("sunflower", "wax_bag_sunflower_523.glb", "WaxBag523", 71736),
            ("duck", "wax_bag_duck_524.glb", "WaxBag524", 66600),
            ("paw", "wax_bag_paw_525.glb", "WaxBag525", 68984),
        };

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("7形の袋GLB定義とカタログ非混入", 0f) == true) yield break;
            CheckShapeDefinitionsAndCatalogIsolation();
            onJudgmentLine?.Invoke("PASS 365 全7形（496＋520〜525）の定義・StreamingAssets実在・カタログ非混入");

            if (reportProgress?.Invoke("平台抽選の7形網羅と袋単位価格", 0.2f) == true) yield break;
            CheckRandomDrawCoversAllShapes();
            onJudgmentLine?.Invoke($"PASS 365 平台抽選{DrawDaysToCoverAllShapes}日分で全7形網羅・1袋価格範囲・同日再現・日替わり更新");

            if (reportProgress?.Invoke("形と表示袋モデルの対応・WaxFill色一致", 0.4f) == true) yield break;
            foreach (var step in CheckDisplayedShapeModelsAndColors()) yield return step;
            onJudgmentLine?.Invoke("PASS 365 平台6枠と全7形の袋モデル実ロード（5メッシュ・固有三角数・WaxFill色・外装非上書き・検査対象解決）");

            if (reportProgress?.Invoke("購入で形つき50gロット増加", 0.8f) == true) yield break;
            CheckPurchaseAddsShapedBagLots();
            onJudgmentLine?.Invoke("PASS 365 TryBuySlot/カート両経路で全7形の形つき50gロット増加・売約・保存復元");
        }

        private static void CheckShapeDefinitionsAndCatalogIsolation()
        {
            var expectedIds = ExpectedShapeBags.Select(entry => entry.ShapeId).ToArray();
            Require(WaxShopBagModels.ShapeIds.Length == ExpectedShapeBags.Length
                && WaxShopBagModels.ShapeIds.OrderBy(id => id, StringComparer.Ordinal)
                    .SequenceEqual(expectedIds.OrderBy(id => id, StringComparer.Ordinal))
                && WaxRandomShop.CandidateShapeIds.OrderBy(id => id, StringComparer.Ordinal)
                    .SequenceEqual(expectedIds.OrderBy(id => id, StringComparer.Ordinal)),
                "365 WaxShopBagModels.ShapeIds または WaxRandomShop.CandidateShapeIds が全7形と一致しません。");

            for (int i = 0; i < ExpectedShapeBags.Length; i++)
            {
                var spec = ExpectedShapeBags[i];
                Require(WaxShopCatalog.FindMould(spec.ShapeId) != null,
                    $"365 形 {spec.ShapeId} が WaxShopCatalog.AllMoulds に存在しません。");
                Require(WaxShopBagModels.Files.TryGetValue(spec.ShapeId, out string file)
                    && file == spec.FileName
                    && WaxShopBagModels.ModelRootName(spec.ShapeId) == spec.RootName,
                    $"365 形 {spec.ShapeId} のファイル名またはルート名定義が不正です。");
                string fullPath = WaxShopBagModels.FilePath(spec.ShapeId);
                Require(WaxShopBagModels.HasModelFile(spec.ShapeId)
                    && !string.IsNullOrEmpty(fullPath)
                    && File.Exists(fullPath)
                    && new FileInfo(fullPath).Length > 0,
                    $"365 形 {spec.ShapeId} の袋GLBが StreamingAssets に実在しません: {fullPath}");
            }

            var catalog = WaxModelCatalog.All;
            var pool = WaxModelCatalog.DisplayPool;
            Require(catalog.Count == 495 && pool.Count == 495,
                $"365 カタログ件数または陳列プール件数が495から変化しています: catalog={catalog.Count}, pool={pool.Count}");
            var excludedNumbers = new HashSet<int> { 496, 520, 521, 522, 523, 524, 525 };
            Require(catalog.All(entry => !excludedNumbers.Contains(entry.Number)
                    && (entry.Glb == null || !entry.Glb.StartsWith("ShopProps/", StringComparison.OrdinalIgnoreCase))),
                "365 袋GLB（496/520〜525 または ShopProps/）がモデルカタログに混入しています。");
        }

        private static void CheckRandomDrawCoversAllShapes()
        {
            var expectedShapeSet = new HashSet<string>(
                ExpectedShapeBags.Select(entry => entry.ShapeId), StringComparer.Ordinal);
            var seenShapes = new HashSet<string>(StringComparer.Ordinal);

            int expectedSlotCount = WaxRandomShop.SlotCount;
            List<WaxRandomShopOffer> day1Offers = null;
            List<WaxRandomShopOffer> day2Offers = null;

            for (int day = 0; day < DrawDaysToCoverAllShapes; day++)
            {
                var state = new WaxProductState { GameTimeSeconds = day * WaxGameClock.SecondsPerGameDay };
                var offers = WaxRandomShop.OffersFor(state);
                Require(offers.Count == expectedSlotCount,
                    $"365 Day {day} の平台枠数({offers.Count})が設定値({expectedSlotCount})と一致しません。");

                if (day == 0)
                {
                    day1Offers = offers;
                    var repeated = WaxRandomShop.OffersFor(state);
                    Require(SameOffers(day1Offers, repeated), "365 同日内の平台オファーが一致しません。");
                }
                else if (day == 1)
                {
                    day2Offers = offers;
                }

                for (int i = 0; i < offers.Count; i++)
                {
                    var offer = offers[i];
                    var sku = WaxShopCatalog.Find(offer.ColourId);
                    Require(offer.SlotIndex == i && !offer.Sold && sku != null
                        && expectedShapeSet.Contains(offer.ShapeId)
                        && WaxShopPurchase.IsKindForSale(offer.Kind)
                        && offer.Bags == 1
                        && offer.Pieces == WaxShopCatalog.BagBeadEquivalent * offer.Bags
                        && offer.PriceYen >= 1,
                        $"365 Day {day} スロット {i} のオファー属性が不正です: colour={offer.ColourId}, shape={offer.ShapeId}, bags={offer.Bags}");

                    decimal min = (decimal)WaxBalance.Current.RandomShopMinFactor;
                    decimal max = (decimal)WaxBalance.Current.RandomShopMaxFactor;
                    bool validPrice = Enumerable.Range(0, 11).Any(step =>
                    {
                        decimal multiplier = min + (max - min) / 10m * step;
                        long expectedPrice = Math.Max(1L,
                            (long)Math.Round(sku.YenPerBag * offer.Bags * multiplier, MidpointRounding.AwayFromZero));
                        return offer.PriceYen == expectedPrice;
                    });
                    Require(validPrice,
                        $"365 Day {day} スロット {i} の袋価格({offer.PriceYen})が YenPerBag×倍率範囲外です。");

                    seenShapes.Add(offer.ShapeId);
                }
            }

            Require(seenShapes.SetEquals(expectedShapeSet),
                $"365 平台抽選{DrawDaysToCoverAllShapes}日分で全7形が出現しませんでした: seen=[{string.Join(",", seenShapes)}]");
            Require(day1Offers != null && day2Offers != null
                && day1Offers.Zip(day2Offers, (a, b) => !SameOfferContent(a, b)).Any(changed => changed),
                "365 日替わりで平台オファーが更新されていません。");
        }

        private static IEnumerable<object> CheckDisplayedShapeModelsAndColors()
        {
            var expectedByShape = ExpectedShapeBags.ToDictionary(entry => entry.ShapeId, StringComparer.Ordinal);
            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                Require(controller != null, "365 WaxShopController が見つかりません。");

                var state = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
                Task populateTask = controller.PopulateAsync(state);
                while (!populateTask.IsCompleted) yield return null;
                populateTask.GetAwaiter().GetResult();

                var table = room.Find(TableName);
                var waxShelf = room.Find(WaxShelfName);
                Require(table != null && waxShelf != null, "365 平台またはワックス棚が見つかりません。");

                var offers = WaxRandomShop.OffersFor(state);
                Require(offers.Count == TableSlots && table.childCount == 1 + TableSlots,
                    $"365 平台の陳列数が不正です: offers={offers.Count}, children={table.childCount}");

                for (int i = 0; i < offers.Count; i++)
                {
                    var offer = offers[i];
                    var sku = WaxShopCatalog.Find(offer.ColourId);
                    var spec = expectedByShape[offer.ShapeId];
                    var bag = table.GetChild(i + 1);
                    Require(bag.name == offer.ColourId,
                        $"365 平台スロット {i} の袋名({bag.name})が色ID({offer.ColourId})と一致しません。");
                    var collider = bag.GetComponent<Collider>();
                    Require(collider != null && collider.enabled,
                        $"365 平台スロット {i} に有効なコライダーがありません。");

                    var slotBox = TableOfferSlotBox(i);
                    var bagBounds = WaxLayoutMarkers.MeasureLocalBounds(bag, table);
                    var limit = new Bounds(slotBox.Center, slotBox.Size + Vector3.one * (2 * Tolerance));
                    Require(limit.Contains(bagBounds.min) && limit.Contains(bagBounds.max)
                        && Mathf.Abs(bagBounds.min.y - TableHeight) < Tolerance,
                        $"365 平台スロット {i} の袋がスロット枠外または天板未接地です: bounds={bagBounds}, slot={slotBox.Center}/{slotBox.Size}");

                    VerifyBagModelStructure(bag, spec.RootName, spec.WaxBeadsTriangles, sku, $"平台スロット{i}({offer.ShapeId})");

                    Require(controller.TryResolveHit(bag, out var target)
                        && target.IsValid
                        && target.Kind == WaxShopInspectKind.Offer
                        && target.Offer.SlotIndex == offer.SlotIndex
                        && target.Offer.ShapeId == offer.ShapeId
                        && target.Offer.ColourId == offer.ColourId
                        && target.PriceYen == offer.PriceYen,
                        $"365 平台スロット {i} の検査対象解決が不正です。");
                }

                // 全7形すべての GLB を明示的にロード・生成し、形ごとの WaxBeads 三角数と WaxFill 色適用を検証する。
                var probeRoot = new GameObject("365 全7形袋検証").transform;
                probeRoot.SetParent(table, false);
                try
                {
                    var tableRenderer = table.GetComponentInChildren<Renderer>();
                    var tableMaterial = tableRenderer != null ? tableRenderer.sharedMaterial : null;
                    var properties = new MaterialPropertyBlock();
                    var colours = WaxShopCatalog.Colours;
                    for (int i = 0; i < ExpectedShapeBags.Length; i++)
                    {
                        var spec = ExpectedShapeBags[i];
                        var sku = colours[i % colours.Count];
                        var testOffer = new WaxRandomShopOffer
                        {
                            DayIndex = 0,
                            SlotIndex = 0,
                            ColourId = sku.ColourId,
                            ShapeId = spec.ShapeId,
                            Kind = WaxKind.Tenacious,
                            Bags = 1,
                            Pieces = WaxShopCatalog.BagBeadEquivalent,
                            PriceYen = sku.YenPerBag,
                        };
                        var bag = new GameObject(sku.ColourId).transform;
                        bag.SetParent(probeRoot, false);
                        bag.localPosition = TableSlot(0);
                        bag.localRotation = TableBagRotation;

                        Task<Transform> placeTask = controller.PlaceOfferBagAsync(
                            table, waxShelf, bag, sku, testOffer, TableOfferSlotBox(0), tableMaterial, properties);
                        while (!placeTask.IsCompleted) yield return null;
                        var placed = placeTask.GetAwaiter().GetResult();
                        Require(placed != null, $"365 形 {spec.ShapeId} の袋モデル生成に失敗しました。");

                        VerifyBagModelStructure(bag, spec.RootName, spec.WaxBeadsTriangles, sku, $"全形検証({spec.ShapeId})");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(probeRoot.gameObject);
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void VerifyBagModelStructure(Transform bag, string expectedRootName,
            int expectedWaxBeadsTriangles, WaxShopCatalog.Sku sku, string label)
        {
            var modelRoot = bag.Find(expectedRootName);
            Require(modelRoot != null && bag.childCount == 1,
                $"365 {label} に期待ルート {expectedRootName} がありません。");

            var foundByName = new Dictionary<string, MeshFilter>(StringComparer.Ordinal);
            var filters = modelRoot.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                if (filter == null || filter.sharedMesh == null) continue;
                foundByName[filter.gameObject.name] = filter;
            }
            Require(foundByName.Count == WaxBagExpectedMeshCount,
                $"365 {label} のメッシュ数({foundByName.Count})が期待値({WaxBagExpectedMeshCount})と一致しません。");

            for (int i = 0; i < WaxBagPartNames.Length; i++)
            {
                string partName = WaxBagPartNames[i];
                Require(foundByName.ContainsKey(partName),
                    $"365 {label} に必須部位 {partName} がありません。");
            }

            int actualBeadTris = foundByName[WaxBagWaxBeadsName].sharedMesh.triangles.Length / 3;
            Require(actualBeadTris == expectedWaxBeadsTriangles,
                $"365 {label} の {WaxBagWaxBeadsName} 三角数({actualBeadTris})が期待値({expectedWaxBeadsTriangles})と一致しません。");

            var expectedFillName = $"ShopWaxFill_{sku.ColourId}";
            var expectedColor = WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb;
            var beadsRenderer = foundByName[WaxBagWaxBeadsName].GetComponent<Renderer>();
            Require(beadsRenderer != null && beadsRenderer.sharedMaterial != null
                && beadsRenderer.sharedMaterial.name == expectedFillName
                && beadsRenderer.sharedMaterial.HasProperty("_BaseColor")
                && Vector4.Distance(beadsRenderer.sharedMaterial.GetColor("_BaseColor"), expectedColor) < 0.001f,
                $"365 {label} の {WaxBagWaxBeadsName} マテリアル({beadsRenderer?.sharedMaterial?.name})が {expectedFillName} 色一致を満たしていません。");

            for (int i = 0; i < WaxBagNonFillPartNames.Length; i++)
            {
                string partName = WaxBagNonFillPartNames[i];
                var renderer = foundByName[partName].GetComponent<Renderer>();
                Require(renderer != null && renderer.sharedMaterial != null
                    && !renderer.sharedMaterial.name.StartsWith("ShopWaxFill_", StringComparison.Ordinal),
                    $"365 {label} の外装部位 {partName} に WaxFill マテリアルが誤適用されています: {renderer?.sharedMaterial?.name}");
            }
        }

        private static void CheckPurchaseAddsShapedBagLots()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                // 1. TryBuySlot 経路
                string savePath1 = Path.Combine(directory, "direct-buy.json");
                var save1 = new WaxProductSave(savePath1);
                var state1 = new WaxProductState { MoneyYen = 10_000 };
                var tx1 = new WaxProductTransactions(state1, save1);
                var offers1 = WaxRandomShop.OffersFor(state1);
                var first = offers1[0];
                Require(WaxRandomShop.TryBuySlot(state1, tx1, 1, 0, out var bought) && bought.Sold
                    && state1.MoneyYen == 10_000 - first.PriceYen
                    && state1.Lots.Count == 1,
                    "365 TryBuySlot での袋購入または残高・ロット件数が不正です。");
                VerifyShapedBagLot(state1.Lots[0], first, "TryBuySlot");

                var loaded1 = save1.Load();
                Require(loaded1.Lots.Count == 1 && WaxRandomShop.OffersFor(loaded1)[0].Sold,
                    "365 TryBuySlot 購入後の保存・再読込が不正です。");
                VerifyShapedBagLot(loaded1.Lots[0], first, "TryBuySlot(再読込)");

                // 2. カート（WaxShopCart.AddOffer＋TryCheckout）経路
                string savePath2 = Path.Combine(directory, "cart-buy.json");
                var save2 = new WaxProductSave(savePath2);
                var state2 = new WaxProductState { MoneyYen = 10_000 };
                var tx2 = new WaxProductTransactions(state2, save2);
                var offers2 = WaxRandomShop.OffersFor(state2);
                var second = offers2[1];
                var cart = new WaxShopCart();
                cart.AddOffer(second);
                Require(cart.TotalYen == second.PriceYen && cart.TryCheckout(state2, tx2)
                    && second.Sold && state2.MoneyYen == 10_000 - second.PriceYen
                    && state2.Lots.Count == 1,
                    "365 カート経由での平台袋購入が不正です。");
                VerifyShapedBagLot(state2.Lots[0], second, "CartCheckout");

                // 3. 全7形それぞれについて、別日のオファー購入で形つき50gロットが増えることを確認
                var purchasedShapes = new HashSet<string>(StringComparer.Ordinal);
                long txId = 1;
                string savePath3 = Path.Combine(directory, "all-shapes.json");
                var save3 = new WaxProductSave(savePath3);
                var state3 = new WaxProductState { MoneyYen = 100_000 };
                var tx3 = new WaxProductTransactions(state3, save3);
                for (int day = 0; day < DrawDaysToCoverAllShapes && purchasedShapes.Count < ExpectedShapeBags.Length; day++)
                {
                    state3.GameTimeSeconds = day * WaxGameClock.SecondsPerGameDay;
                    var dayOffers = WaxRandomShop.OffersFor(state3);
                    for (int i = 0; i < dayOffers.Count; i++)
                    {
                        var offer = dayOffers[i];
                        if (purchasedShapes.Contains(offer.ShapeId)) continue;
                        int prevLotCount = state3.Lots.Count;
                        decimal prevTotalGrams = state3.Lots.Sum(l => l.AmountGrams);
                        var sku = WaxShopCatalog.Find(offer.ColourId);
                        var expectedUnits = WaxParticleColor.Palette[sku.PaletteIndex].Units;
                        var expectedTotals = WaxShopPurchase.TotalsForGrams(expectedUnits, WaxShopCatalog.BagGrams);

                        Require(WaxRandomShop.TryBuySlot(state3, tx3, txId++, offer.SlotIndex, out var soldOffer)
                            && soldOffer.Sold
                            && state3.Lots.Sum(l => l.AmountGrams) == prevTotalGrams + WaxShopCatalog.BagGrams,
                            $"365 全形購入検証で形 {offer.ShapeId}（Day {day} スロット {offer.SlotIndex}）の50g増加に失敗しました。");
                        Require(state3.Lots.Count >= prevLotCount
                            && state3.Lots.Any(lot => lot.ShapeId == offer.ShapeId
                                && lot.KindRatios.Count == 1
                                && lot.KindRatios.TryGetValue(offer.Kind, out decimal ratio) && ratio == 1m
                                && lot.AmountGrams >= WaxShopCatalog.BagGrams
                                && lot.ColourTotals.R >= expectedTotals.R
                                && lot.ColourTotals.G >= expectedTotals.G
                                && lot.ColourTotals.B >= expectedTotals.B),
                            $"365 形 {offer.ShapeId} の購入後に形つき50gロットが在庫に反映されていません。");
                        purchasedShapes.Add(offer.ShapeId);
                    }
                }
                Require(purchasedShapes.Count == ExpectedShapeBags.Length,
                    $"365 全7形の購入検証が完了しませんでした: {purchasedShapes.Count}/{ExpectedShapeBags.Length}");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void VerifyShapedBagLot(WaxLot lot, WaxRandomShopOffer offer, string label)
        {
            var sku = WaxShopCatalog.Find(offer.ColourId);
            var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
            var expectedTotals = WaxShopPurchase.TotalsForGrams(units, WaxShopCatalog.BagGrams);
            Require(lot != null
                && lot.ShapeId == offer.ShapeId
                && lot.KindRatios.Count == 1
                && lot.KindRatios.TryGetValue(offer.Kind, out decimal ratio) && ratio == 1m
                && lot.AmountGrams == WaxShopCatalog.BagGrams
                && lot.ColourTotals == expectedTotals
                && lot.GlitterKind == WaxGlitterKind.None
                && lot.GlitterUnits == 0
                && !lot.IsReuse,
                $"365 {label} の購入ロットが形つき50g仕様と一致しません: shape={lot?.ShapeId}/{offer.ShapeId}, grams={lot?.AmountGrams}");
        }

        private static bool SameOfferContent(WaxRandomShopOffer a, WaxRandomShopOffer b)
            => a.SlotIndex == b.SlotIndex && a.ColourId == b.ColourId && a.ShapeId == b.ShapeId
                && a.Kind == b.Kind && a.Bags == b.Bags && a.Pieces == b.Pieces && a.PriceYen == b.PriceYen;

        private static bool SameOffers(List<WaxRandomShopOffer> a, List<WaxRandomShopOffer> b)
            => a.Count == b.Count && a.Zip(b, (x, y) => SameOfferContent(x, y) && x.Sold == y.Sold).All(same => same);
    }
}
#endif
