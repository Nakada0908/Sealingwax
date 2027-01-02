#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GLTFast;
using UnityEditor.SceneManagement;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    // 項目378：家具実モデル（陳列段526・カウンター527）のショップ組み込み検証。
    internal static class WaxShopFurnitureChecks
    {
        private const float HeightToleranceMm = 2f;
        private const float FitToleranceMm = 0.5f;
        private const float LayoutToleranceMm = 1f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("家具GLB実在とカタログ非混入", 0f) == true) yield break;
            CheckAssetsAndConstants();
            onJudgmentLine?.Invoke("PASS 378 526/527 GLB実在・非空・カタログ495件非混入・部屋6.4×7.2m不変・実測棚面高758/986/1212mm＆天面高900mm定義");

            if (reportProgress?.Invoke("実モデル配置・棚面接地・干渉・近接", 0.25f) == true) yield break;
            foreach (var step in CheckRealModelPlacementAndGrounding()) yield return step;
            onJudgmentLine?.Invoke("PASS 378 全ひな壇5台・ワックス棚(2基)・会計(2基)・鍛冶(1基)の実モデル配置、コライダー除去、棚面接地、非干渉・通路・近接判定維持");

            if (reportProgress?.Invoke("カテゴリ純度（項目361）維持", 0.6f) == true) yield break;
            foreach (var step in CheckCategoryPurityOnRealModels()) yield return step;
            onJudgmentLine?.Invoke("PASS 378 実モデル化後もカテゴリ純度（全5台＋ワックス棚・旧混在浄化・担当外拒否・型18番のみ/27番除外・予備廃止）を維持");

            if (reportProgress?.Invoke("読み込み失敗フォールバック", 0.85f) == true) yield break;
            foreach (var step in CheckFallbackAndRecovery()) yield return step;
            onJudgmentLine?.Invoke("PASS 378 GLB読み込み失敗時に生成形状フォールバック（段0..2・仮カウンター）へ戻り接地維持、再読み込みで実モデル復帰");
        }

        private static void CheckAssetsAndConstants()
        {
            Require(RoomWidth == 6400f && RoomDepth == 7200f,
                $"378 部屋内法が 6400×7200mm から変化しています: {RoomWidth}×{RoomDepth}");
            Require(Mathf.Abs(DisplayStandTierHeightsMm[0] - 758f) < 0.01f
                && Mathf.Abs(DisplayStandTierHeightsMm[1] - 986f) < 0.01f
                && Mathf.Abs(DisplayStandTierHeightsMm[2] - 1212f) < 0.01f
                && Mathf.Abs(CounterHeight - 900f) < 0.01f,
                "378 棚面高（758/986/1212mm）またはカウンター天面高（900mm）の定義が実測と一致しません。");

            string[] keys =
            {
                WaxShopFurnitureModels.DisplayStandKey,
                WaxShopFurnitureModels.CounterKey,
            };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                string filePath = WaxShopFurnitureModels.FilePath(key);
                Require(WaxShopFurnitureModels.HasModelFile(key)
                    && !string.IsNullOrEmpty(filePath)
                    && File.Exists(filePath)
                    && new FileInfo(filePath).Length > 0,
                    $"378 家具 GLB ({key}) が StreamingAssets/ShopProps に実在しないか空です: {filePath}");
            }

            var catalog = WaxModelCatalog.All;
            var pool = WaxModelCatalog.DisplayPool;
            Require(catalog.Count == 495 && pool.Count == 495,
                $"378 カタログ件数が495から変化しています: catalog={catalog.Count}, pool={pool.Count}");
            var excludedNumbers = new HashSet<int> { 526, 527 };
            Require(catalog.All(entry => !excludedNumbers.Contains(entry.Number)
                    && (entry.Glb == null || !entry.Glb.StartsWith("ShopProps/", StringComparison.OrdinalIgnoreCase))),
                "378 家具GLB（526/527 または ShopProps/）がモデルカタログに混入しています。");
        }

        private static IEnumerable<object> CheckRealModelPlacementAndGrounding()
        {
            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                Require(controller != null, "378 WaxShopController が見つかりません。");

                var state = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
                Task populateTask = controller.PopulateAsync(state);
                while (!populateTask.IsCompleted) yield return null;
                populateTask.GetAwaiter().GetResult();

                // カウンター2基（右＝会計 2ユニット連結・左＝鍛冶 1ユニット）
                for (int i = 0; i < Counters.Length; i++)
                {
                    var counter = room.Find(Counters[i]);
                    Require(counter != null, $"378 カウンター {Counters[i]} がありません。");
                    var modelRoot = counter.Find(CounterModelRootName);
                    var fallback = counter.Find(CounterFallbackName);
                    Require(modelRoot != null && modelRoot.gameObject.activeInHierarchy
                        && modelRoot.childCount == CounterUnitCount(i)
                        && modelRoot.GetComponentsInChildren<MeshFilter>(false).Any(f => f.sharedMesh != null)
                        && modelRoot.GetComponentsInChildren<Collider>(true).Length == 0
                        && (fallback == null || !fallback.gameObject.activeSelf),
                        $"378 カウンター {Counters[i]} が527実モデル経路で正しく配置されていません。");

                    float topY = WaxShopFurnitureModels.MeasureCounterTopHeight(counter);
                    Require(Mathf.Abs(topY - CounterHeight) < HeightToleranceMm,
                        $"378 カウンター {Counters[i]} の実測天面高({topY:F1}mm)が {CounterHeight}mm と一致しません。");
                }

                // 道具ひな壇5台（526実モデル・段0..2非アクティブ・棚面実測一致・商品接地）
                var allFurnitureBounds = new List<(string Name, Bounds Bounds)>();
                for (int i = 0; i < Counters.Length; i++)
                {
                    var counter = room.Find(Counters[i]);
                    var cBounds = WaxLayoutMarkers.MeasureLocalBounds(counter.Find(CounterModelRootName), room);
                    allFurnitureBounds.Add((Counters[i], cBounds));
                }

                for (int i = 0; i < ToolShelves.Length; i++)
                {
                    var stand = room.Find(ToolShelves[i]);
                    Require(stand != null, $"378 ひな壇 {ToolShelves[i]} がありません。");
                    var modelRoot = stand.Find(DisplayStandModelRootName);
                    Require(modelRoot != null && modelRoot.gameObject.activeInHierarchy
                        && modelRoot.GetComponentsInChildren<MeshFilter>(false).Any(f => f.sharedMesh != null)
                        && modelRoot.GetComponentsInChildren<Collider>(true).Length == 0,
                        $"378 ひな壇 {ToolShelves[i]} が526実モデル経路で配置されていません。");
                    for (int tier = 0; tier < ToolTierCount; tier++)
                    {
                        var fb = stand.Find($"段{tier}");
                        Require(fb == null || !fb.gameObject.activeSelf,
                            $"378 ひな壇 {ToolShelves[i]} のフォールバック段{tier}が非表示になっていません。");
                    }

                    float[] heights = WaxShopFurnitureModels.MeasureStandTierHeights(stand);
                    for (int tier = 0; tier < ToolTierCount; tier++)
                    {
                        Require(Mathf.Abs(heights[tier] - DisplayStandTierHeightsMm[tier]) < HeightToleranceMm,
                            $"378 ひな壇 {ToolShelves[i]} 段{tier}の実測棚面高({heights[tier]:F1}mm)が期待値({DisplayStandTierHeightsMm[tier]}mm)と一致しません。");
                    }

                    // 家具本体は検査対象として拒否されること。
                    WaxShopInspectTarget dummyTarget;
                    bool hitFurniture = controller.TryResolveHit(modelRoot, out dummyTarget);
                    Require(!hitFurniture,
                        $"378 ひな壇 {ToolShelves[i]} の家具本体が検査対象に誤解決されました。");

                    int slotIndex = 0;
                    foreach (Transform item in stand)
                    {
                        if (IsToolTierName(item.name) || IsFurnitureVisualName(item.name)) continue;
                        var slot = ToolSlot(slotIndex++, heights);
                        var itemBounds = WaxLayoutMarkers.MeasureLocalBounds(item, stand);
                        var limit = new Bounds(slot.Center, slot.Size + Vector3.one * (2f * FitToleranceMm));
                        Require(limit.Contains(itemBounds.min) && limit.Contains(itemBounds.max)
                            && Mathf.Abs(itemBounds.min.y - slot.BottomY) < FitToleranceMm,
                            $"378 ひな壇 {ToolShelves[i]} の {item.name} が実測棚面に接地していないか枠外です: bounds={itemBounds}, slotBottom={slot.BottomY}");
                        Require(item.GetComponentsInChildren<Collider>(true).Any(c => c.enabled),
                            $"378 ひな壇 {ToolShelves[i]} の {item.name} に有効なコライダーがありません。");
                        WaxShopInspectTarget resolvedTarget;
                        bool resolvedOk = controller.TryResolveHit(item, out resolvedTarget);
                        Require(resolvedOk && resolvedTarget.Kind == WaxShopInspectKind.Tool,
                            $"378 ひな壇 {ToolShelves[i]} の {item.name} が検査対象として解決できません。");
                    }

                    allFurnitureBounds.Add((ToolShelves[i], WaxLayoutMarkers.MeasureLocalBounds(modelRoot, room)));
                }

                // ワックス棚（526×2基連結・17袋接地・コライダー・検査解決）
                var waxShelf = room.Find(WaxShelfName);
                Require(waxShelf != null, "378 ワックス棚がありません。");
                var waxModelRoot = waxShelf.Find(DisplayStandModelRootName);
                Require(waxModelRoot != null && waxModelRoot.gameObject.activeInHierarchy
                    && waxModelRoot.childCount == WaxShelfUnitCount
                    && waxModelRoot.GetComponentsInChildren<MeshFilter>(false).Any(f => f.sharedMesh != null)
                    && waxModelRoot.GetComponentsInChildren<Collider>(true).Length == 0,
                    "378 ワックス棚が526実モデル×2基連結で配置されていません。");
                for (int tier = 0; tier < WaxTierCount; tier++)
                {
                    var fb = waxShelf.Find($"段{tier}");
                    Require(fb == null || !fb.gameObject.activeSelf,
                        $"378 ワックス棚のフォールバック段{tier}が非表示になっていません。");
                }
                float[] waxHeights = WaxShopFurnitureModels.MeasureStandTierHeights(waxShelf);
                for (int tier = 0; tier < WaxTierCount; tier++)
                {
                    Require(Mathf.Abs(waxHeights[tier] - DisplayStandTierHeightsMm[tier]) < HeightToleranceMm,
                        $"378 ワックス棚段{tier}の実測棚面高({waxHeights[tier]:F1}mm)が期待値({DisplayStandTierHeightsMm[tier]}mm)と一致しません。");
                }
                WaxShopInspectTarget waxFurnitureTarget;
                bool hitWaxFurniture = controller.TryResolveHit(waxModelRoot, out waxFurnitureTarget);
                Require(!hitWaxFurniture,
                    "378 ワックス棚の家具本体が検査対象に誤解決されました。");

                var colours = WaxShopCatalog.Colours;
                for (int i = 0; i < colours.Count; i++)
                {
                    var sku = colours[i];
                    var bag = waxShelf.Find(sku.ColourId);
                    var slot = WaxShelfSlot(i, waxHeights);
                    Require(bag != null, $"378 ワックス棚の {sku.ColourId} 袋がありません。");
                    var bagBounds = WaxLayoutMarkers.MeasureLocalBounds(bag, waxShelf);
                    var limit = new Bounds(slot.Center, slot.Size + Vector3.one * (2f * FitToleranceMm));
                    Require(limit.Contains(bagBounds.min) && limit.Contains(bagBounds.max)
                        && Mathf.Abs(bagBounds.min.y - slot.BottomY) < FitToleranceMm,
                        $"378 ワックス棚の {sku.ColourId} 袋が実測棚面に接地していないか枠外です: bounds={bagBounds}, slotBottom={slot.BottomY}");
                    var collider = bag.GetComponent<Collider>();
                    Require(collider != null && collider.enabled,
                        $"378 ワックス棚の {sku.ColourId} 袋に有効なコライダーがありません。");
                    WaxShopInspectTarget bagTarget;
                    bool bagResolved = controller.TryResolveHit(bag, out bagTarget);
                    Require(bagResolved
                        && bagTarget.Kind == WaxShopInspectKind.Colour
                        && bagTarget.ColourSku.ColourId == sku.ColourId,
                        $"378 ワックス棚の {sku.ColourId} 袋が検査対象として解決できません。");
                }
                allFurnitureBounds.Add((WaxShelfName, WaxLayoutMarkers.MeasureLocalBounds(waxModelRoot, room)));

                // 平台も含めて部屋内法・相互非干渉・スポーン点非干渉・カウンター近接判定を検証
                var table = room.Find(TableName);
                Require(table != null, "378 平台がありません。");
                allFurnitureBounds.Add((TableName, WaxLayoutMarkers.MeasureLocalBounds(table.Find("台"), room)));

                float halfW = RoomWidth * 0.5f;
                float halfD = RoomDepth * 0.5f;
                Vector3 spawnPoint = new(0f, WaxFirstPersonInteractions.EyeHeightFromFloorMm, SpawnZ);
                for (int i = 0; i < allFurnitureBounds.Count; i++)
                {
                    var (name, b) = allFurnitureBounds[i];
                    Require(b.min.x >= -halfW + WallInset - LayoutToleranceMm
                        && b.max.x <= halfW - WallInset + LayoutToleranceMm
                        && b.min.z >= -halfD + WallInset - LayoutToleranceMm
                        && b.max.z <= halfD - WallInset + LayoutToleranceMm,
                        $"378 家具 {name} が部屋内法＋壁余白からはみ出しています: {b}");

                    bool overlapsSpawnXZ = spawnPoint.x >= b.min.x && spawnPoint.x <= b.max.x
                        && spawnPoint.z >= b.min.z && spawnPoint.z <= b.max.z;
                    Require(!overlapsSpawnXZ, $"378 家具 {name} が入口スポーン位置と重なっています: {b}");

                    for (int j = i + 1; j < allFurnitureBounds.Count; j++)
                    {
                        var (otherName, ob) = allFurnitureBounds[j];
                        bool overlapX = b.min.x < ob.max.x - LayoutToleranceMm && b.max.x > ob.min.x + LayoutToleranceMm;
                        bool overlapZ = b.min.z < ob.max.z - LayoutToleranceMm && b.max.z > ob.min.z + LayoutToleranceMm;
                        Require(!(overlapX && overlapZ),
                            $"378 家具 {name} と {otherName} が平面上で干渉しています: {b} / {ob}");
                    }
                }

                // カウンター機能分割と近接判定（右＝会計・買い取り・ワックス注文／左＝鍛冶）
                var checkoutFront = new Vector3(1600f, 1600f, 2100f);
                var forgeFront = new Vector3(-1950f, 1600f, 2100f);
                Require(IsNearCounter(checkoutFront, CheckoutCounterIndex)
                    && IsNearCounter(checkoutFront, BuybackCounterIndex)
                    && IsNearCounter(checkoutFront, WaxOrderCounterIndex)
                    && !IsNearCounter(checkoutFront, ForgeCounterIndex)
                    && IsNearCounter(forgeFront, ForgeCounterIndex)
                    && !IsNearCounter(forgeFront, CheckoutCounterIndex),
                    "378 カウンターの近接判定・機能分割が維持されていません。");

                var forgeBounds = allFurnitureBounds.First(e => e.Name == Counters[ForgeCounterIndex]).Bounds;
                var checkoutBounds = allFurnitureBounds.First(e => e.Name == Counters[CheckoutCounterIndex]).Bounds;
                Require(forgeBounds.max.x < 0f && checkoutBounds.min.x > 0f
                    && checkoutBounds.size.x > forgeBounds.size.x
                    && checkoutBounds.min.x - forgeBounds.max.x >= 1000f,
                    $"378 カウンターの左右配置・長さ関係・中央通路幅が不正です: forge={forgeBounds}, checkout={checkoutBounds}");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static IEnumerable<object> CheckCategoryPurityOnRealModels()
        {
            var pool = WaxModelCatalog.DisplayPool;
            var furnaces = pool.Where(e => e.Category == WaxModelCategory.Furnace && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();
            var spoons = pool.Where(e => e.Category == WaxModelCategory.Spoon && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();
            var spatulas = pool.Where(e => e.Category == WaxModelCategory.Spatula && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();
            var handles = pool.Where(e => e.Category == WaxModelCategory.Handle && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();
            var mats = pool.Where(e => e.Category == WaxModelCategory.Mat && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();

            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                var waxShelf = room.Find(WaxShelfName);
                Require(controller != null && waxShelf != null && room.Find("予備") == null,
                    "378 カテゴリ純度検証の前提オブジェクトが不正です。");

                var contaminatedState = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
                long day = WaxGameClock.DayIndex(contaminatedState);
                contaminatedState.RandomShopState.DailyLineups.Add(new WaxDailyLineupRecord
                {
                    CategoryId = WaxShopController.ShelfLineupKey(0),
                    DayIndex = day,
                    ItemIds = furnaces.Take(5).Concat(spoons.Take(2)).Concat(mats.Take(2)).Select(e => e.Number.ToString("D3")).ToList(),
                });
                contaminatedState.RandomShopState.DailyLineups.Add(new WaxDailyLineupRecord
                {
                    CategoryId = WaxShopController.ShelfLineupKey(1),
                    DayIndex = day,
                    ItemIds = spoons.Take(4).Concat(spatulas.Take(2)).Concat(handles.Take(3)).Select(e => e.Number.ToString("D3")).ToList(),
                });
                contaminatedState.RandomShopState.DailyLineups.Add(new WaxDailyLineupRecord
                {
                    CategoryId = WaxShopController.ShelfLineupKey(2),
                    DayIndex = day,
                    ItemIds = handles.Take(5).Concat(mats.Take(4)).Select(e => e.Number.ToString("D3")).ToList(),
                });
                contaminatedState.RandomShopState.DailyLineups.Add(new WaxDailyLineupRecord
                {
                    CategoryId = WaxShopController.ShelfLineupKey(3),
                    DayIndex = day,
                    ItemIds = mats.Take(5).Concat(handles.Take(4)).Select(e => e.Number.ToString("D3")).ToList(),
                });
                contaminatedState.RandomShopState.DailyLineups.Add(new WaxDailyLineupRecord
                {
                    CategoryId = WaxShopController.ShelfLineupKey(MouldShelfIndex),
                    DayIndex = day,
                    ItemIds = new List<string> { "018", "027", handles[0].Number.ToString("D3"), mats[0].Number.ToString("D3") },
                });

                Task populateTask = controller.PopulateAsync(contaminatedState);
                while (!populateTask.IsCompleted) yield return null;
                populateTask.GetAwaiter().GetResult();

                for (int i = 0; i < ToolShelves.Length; i++)
                {
                    var shelf = room.Find(ToolShelves[i]);
                    Require(shelf != null && shelf.Find(DisplayStandModelRootName) != null,
                        $"378 再Populate後に {ToolShelves[i]} の実モデルが維持されていません。");
                    var seen = new HashSet<int>();
                    foreach (Transform child in shelf)
                    {
                        if (IsToolTierName(child.name) || IsFurnitureVisualName(child.name)) continue;
                        int number;
                        bool parsed = int.TryParse(child.name, out number);
                        Require(parsed,
                            $"378 {shelf.name} に数値ID以外の子 {child.name} が配置されています。");
                        var entry = WaxModelCatalog.Find(number);
                        Require(entry != null
                            && WaxModelCatalog.IsInDisplayPool(number)
                            && !WaxShopCatalog.IsDefaultOwnedToolNumber(number)
                            && WaxShopController.BelongsOnShelf(i, entry.Category)
                            && seen.Add(number),
                            $"378 {shelf.name} に担当外の道具 {number}（{entry?.Category}）が混入しています。");
                    }
                    int expectedCount = i == MouldShelfIndex ? 1 : ToolsPerShelf;
                    Require(seen.Count == expectedCount,
                        $"378 {shelf.name} の配置件数({seen.Count})が期待値({expectedCount})と一致しません。");
                    if (i == MouldShelfIndex)
                    {
                        Require(shelf.Find("018") != null && shelf.Find("027") == null,
                            "378 型ひな壇が18番のみ（27番除外）になっていません。");
                    }
                }

                int waxCount = 0;
                foreach (Transform child in waxShelf)
                {
                    if (IsWaxTierName(child.name) || IsFurnitureVisualName(child.name)) continue;
                    Require(WaxShopCatalog.Find(child.name) != null,
                        $"378 ワックス棚にワックスSKU以外 {child.name} が混入しています。");
                    waxCount++;
                }
                Require(waxCount == WaxShopCatalog.Colours.Count,
                    $"378 ワックス棚のSKU件数({waxCount})が {WaxShopCatalog.Colours.Count} と一致しません。");

                var handleShelf = room.Find(ToolShelves[2]);
                var matShelf = room.Find(ToolShelves[3]);
                int handleBefore = handleShelf.childCount;
                int matBefore = matShelf.childCount;
                int waxBefore = waxShelf.childCount;
                var slot = ToolSlot(0);

                Task<Transform> deny1 = controller.PlaceToolAsync(handleShelf, mats[0], slot);
                while (!deny1.IsCompleted) yield return null;
                Require(deny1.GetAwaiter().GetResult() == null && handleShelf.childCount == handleBefore,
                    "378 ハンドル台へのマット直接配置が拒否されませんでした。");

                Task<Transform> deny2 = controller.PlaceToolAsync(matShelf, handles[0], slot);
                while (!deny2.IsCompleted) yield return null;
                Require(deny2.GetAwaiter().GetResult() == null && matShelf.childCount == matBefore,
                    "378 マット台へのハンドル直接配置が拒否されませんでした。");

                Task<Transform> deny3 = controller.PlaceToolAsync(waxShelf, handles[0], slot);
                while (!deny3.IsCompleted) yield return null;
                Require(deny3.GetAwaiter().GetResult() == null && waxShelf.childCount == waxBefore,
                    "378 ワックス棚への道具直接配置が拒否されませんでした。");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static IEnumerable<object> CheckFallbackAndRecovery()
        {
            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                Func<string, Task<GltfImport>> failingLoader = _ => Task.FromResult<GltfImport>(null);

                // 失敗ローダ注入時は全家具が生成形状フォールバックへ戻る。
                Task<bool> failTask = WaxShopFurnitureModels.ApplyAllShopFurnitureAsync(room, default, failingLoader);
                while (!failTask.IsCompleted) yield return null;
                Require(!failTask.GetAwaiter().GetResult(),
                    "378 失敗ローダ注入時に ApplyAllShopFurnitureAsync が true を返しました。");

                for (int i = 0; i < Counters.Length; i++)
                {
                    var counter = room.Find(Counters[i]);
                    var fallback = counter.Find(CounterFallbackName);
                    Require(counter.Find(CounterModelRootName) == null
                        && fallback != null && fallback.gameObject.activeSelf
                        && Mathf.Abs(WaxShopFurnitureModels.MeasureCounterTopHeight(counter) - CounterHeight) < HeightToleranceMm,
                        $"378 カウンター {Counters[i]} の失敗時フォールバックが不正です。");
                }

                for (int i = 0; i < ToolShelves.Length; i++)
                {
                    var stand = room.Find(ToolShelves[i]);
                    Require(stand.Find(DisplayStandModelRootName) == null,
                        $"378 ひな壇 {ToolShelves[i]} の失敗時に実モデルが残っています。");
                    for (int tier = 0; tier < ToolTierCount; tier++)
                    {
                        var fb = stand.Find($"段{tier}");
                        Require(fb != null && fb.gameObject.activeSelf,
                            $"378 ひな壇 {ToolShelves[i]} の失敗時に段{tier}フォールバックが表示されていません。");
                    }
                    float[] heights = WaxShopFurnitureModels.MeasureStandTierHeights(stand);
                    for (int tier = 0; tier < ToolTierCount; tier++)
                    {
                        Require(Mathf.Abs(heights[tier] - DisplayStandTierHeightsMm[tier]) < HeightToleranceMm,
                            $"378 ひな壇 {ToolShelves[i]} フォールバック時の棚面高({heights[tier]:F1}mm)が期待値と一致しません。");
                    }
                }

                var waxShelf = room.Find(WaxShelfName);
                Require(waxShelf.Find(DisplayStandModelRootName) == null,
                    "378 ワックス棚の失敗時に実モデルが残っています。");
                for (int tier = 0; tier < WaxTierCount; tier++)
                {
                    var fb = waxShelf.Find($"段{tier}");
                    Require(fb != null && fb.gameObject.activeSelf,
                        $"378 ワックス棚の失敗時に段{tier}フォールバックが表示されていません。");
                }

                // 通常ロード復帰時は実モデルへ切り替わりフォールバックが再び非アクティブになる。
                Task<bool> recoverTask = WaxShopFurnitureModels.ApplyAllShopFurnitureAsync(room);
                while (!recoverTask.IsCompleted) yield return null;
                Require(recoverTask.GetAwaiter().GetResult(),
                    "378 通常ロードでの実モデル復帰に失敗しました。");

                for (int i = 0; i < Counters.Length; i++)
                {
                    var counter = room.Find(Counters[i]);
                    Require(WaxShopFurnitureModels.HasValidVisualRoot(counter, CounterModelRootName)
                        && !counter.Find(CounterFallbackName).gameObject.activeSelf,
                        $"378 カウンター {Counters[i]} の実モデル復帰が不正です。");
                }
                for (int i = 0; i < ToolShelves.Length; i++)
                {
                    var stand = room.Find(ToolShelves[i]);
                    Require(WaxShopFurnitureModels.HasValidVisualRoot(stand, DisplayStandModelRootName)
                        && !stand.Find("段0").gameObject.activeSelf,
                        $"378 ひな壇 {ToolShelves[i]} の実モデル復帰が不正です。");
                }
                Require(WaxShopFurnitureModels.HasValidVisualRoot(waxShelf, DisplayStandModelRootName)
                    && !waxShelf.Find("段0").gameObject.activeSelf,
                    "378 ワックス棚の実モデル復帰が不正です。");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
#endif
