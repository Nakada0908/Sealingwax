#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    // 項目387：ショップ陳列の統一（全正面・ハンドルはヘッドなし・平台は四角机に9袋・ワックス棚18枠埋め）の検証。
    internal static class WaxShopDisplayUnifyChecks
    {
        private const float Tolerance = 0.05f;
        private const float FitToleranceMm = 0.5f;
        private const float LayoutToleranceMm = 1f;

        private static readonly int[] DetachableHeadHandleNumbers =
        {
            113, 119, 144, 150, 156, 168, 174, 180, 186, 192, 204, 222, 264, 414, 426,
        };

        private static readonly int[] PreviewSampleHandleNumbers = { 113, 168, 264 };

        private static readonly int[] NoPedestalSampleHandleNumbers = { 3, 20, 50, 288, 492 };

        private static readonly int[] FusedExceptionHandleNumbers = { 132, 138, 162, 258, 408, 420 };

        private static readonly string[] RemovedYawFieldNames =
        {
            "furnaceDisplayYawOffsetDegrees",
            "spoonDisplayYawOffsetDegrees",
            "spatulaDisplayYawOffsetDegrees",
            "handleDisplayYawOffsetDegrees",
            "matDisplayYawOffsetDegrees",
        };

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("387 全陳列品の正面統一（yaw 0）", 0f) == true) yield break;
            foreach (var step in CheckFrontFacingDisplay()) yield return step;
            onJudgmentLine?.Invoke("PASS 387 全陳列品が正面基準（yaw 0）・項目343個別yawフィールド撤去・左ひな壇/ワックス棚18袋/平台9袋の向き一致");

            if (reportProgress?.Invoke("387 ハンドル陳列・検査プレビューでのヘッド非表示", 0.3f) == true) yield break;
            foreach (var step in CheckHandleHeadHiding()) yield return step;
            onJudgmentLine?.Invoke("PASS 387 ハンドル台座非表示（15モデル分離・検査プレビュー一致・台座なし5件＆融合例外6件維持・カタログ/図鑑不変）");

            if (reportProgress?.Invoke("387 平台（正方形机・3×3・9袋・全正面）", 0.65f) == true) yield break;
            foreach (var step in CheckSquarePlatformNineBags()) yield return step;
            onJudgmentLine?.Invoke("PASS 387 平台1500×800×1500mm正方形・3×3全9袋正面・非干渉・スロット接地・50gロット購入");

            if (reportProgress?.Invoke("387 ワックス棚18枠埋め（17色＋赤もう1袋）", 0.85f) == true) yield break;
            foreach (var step in CheckWaxShelfFullEighteenSlots()) yield return step;
            onJudgmentLine?.Invoke("PASS 387 ワックス棚18枠全埋め（17色＋18枠目red）・再生成一致・接地/コライダー/検査解決・購入リスト17色重複なし");
        }

        private static IEnumerable<object> CheckFrontFacingDisplay()
        {
            Require(Mathf.Approximately(WaxShopController.DefaultFurnaceDisplayYawOffsetDegrees, 0f)
                && Mathf.Approximately(WaxShopController.DefaultSpoonDisplayYawOffsetDegrees, 0f)
                && Mathf.Approximately(WaxShopController.DefaultSpatulaDisplayYawOffsetDegrees, 0f)
                && Mathf.Approximately(WaxShopController.DefaultHandleDisplayYawOffsetDegrees, 0f)
                && Mathf.Approximately(WaxShopController.DefaultMatDisplayYawOffsetDegrees, 0f),
                "387 カテゴリ別陳列ヨーオフセット既定値がすべて 0° ではありません。");

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
            for (int i = 0; i < RemovedYawFieldNames.Length; i++)
            {
                string fieldName = RemovedYawFieldNames[i];
                Require(typeof(WaxShopController).GetField(fieldName, flags) == null,
                    $"387 撤去対象のシリアライズフィールド WaxShopController.{fieldName} が残っています。");
            }

            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                Require(controller != null, "387 WaxShopController が見つかりません。");

                foreach (WaxModelCategory category in Enum.GetValues(typeof(WaxModelCategory)))
                {
                    Require(Mathf.Approximately(controller.DisplayYawOffsetDegrees(category), 0f),
                        $"387 DisplayYawOffsetDegrees({category}) が 0° ではありません。");
                    Require(Quaternion.Angle(controller.ToolDisplayRotation(category),
                            WaxShopController.BaseDisplayRotation(category)) < Tolerance,
                        $"387 ToolDisplayRotation({category}) が BaseDisplayRotation と一致しません。");
                }

                var state = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
                Task populateTask = controller.PopulateAsync(state);
                while (!populateTask.IsCompleted) yield return null;
                populateTask.GetAwaiter().GetResult();

                // 左ひな壇5台の全陳列道具が BaseDisplayRotation 一致（炉・ハンドル・マット・型＝identity、スプーン・ヘラ＝横置き正面）。
                for (int i = 0; i < ToolShelves.Length; i++)
                {
                    var shelf = room.Find(ToolShelves[i]);
                    Require(shelf != null, $"387 ひな壇 {ToolShelves[i]} がありません。");
                    foreach (Transform item in shelf)
                    {
                        if (!int.TryParse(item.name, out int number)) continue;
                        var entry = WaxModelCatalog.Find(number);
                        Require(entry != null, $"387 道具 {number} がカタログに見つかりません。");
                        Quaternion expected = WaxShopController.BaseDisplayRotation(entry.Category);
                        Require(Quaternion.Angle(item.localRotation, expected) < Tolerance,
                            $"387 {shelf.name} の {number}番（{entry.Category}）が正面基準と一致しません: actual={item.localRotation.eulerAngles}, expected={expected.eulerAngles}");
                    }
                }

                // ワックス棚全18袋が WaxShelfBagRotation＋WaxBagModelLocalRotation。
                var waxShelf = room.Find(WaxShelfName);
                Require(waxShelf != null, "387 ワックス棚がありません。");
                int waxBagCount = 0;
                for (int i = 0; i < waxShelf.childCount; i++)
                {
                    var bag = waxShelf.GetChild(i);
                    if (IsWaxTierName(bag.name) || IsFurnitureVisualName(bag.name)) continue;
                    waxBagCount++;
                    Require(Quaternion.Angle(bag.localRotation, WaxShelfBagRotation) < Tolerance,
                        $"387 ワックス棚の袋 {bag.name}（index={i}）が棚正面を向いていません。");
                    var modelRoot = bag.Find(WaxBagModelRootName);
                    Require(modelRoot != null
                        && Quaternion.Angle(modelRoot.localRotation, WaxBagModelLocalRotation) < Tolerance,
                        $"387 ワックス棚の袋 {bag.name} のモデル向きが正面基準と一致しません。");
                }
                Require(waxBagCount == WaxShelfSlots,
                    $"387 ワックス棚の袋数({waxBagCount})が {WaxShelfSlots} ではありません。");

                // 平台全9袋が TableBagRotation（Quaternion.identity）＋WaxBagModelLocalRotation。
                var table = room.Find(TableName);
                Require(table != null, "387 平台がありません。");
                int offerBagCount = 0;
                for (int i = 0; i < table.childCount; i++)
                {
                    var bag = table.GetChild(i);
                    if (bag.name == "台") continue;
                    offerBagCount++;
                    Require(Quaternion.Angle(bag.localRotation, Quaternion.identity) < Tolerance
                        && Quaternion.Angle(bag.localRotation, TableBagRotation) < Tolerance,
                        $"387 平台の袋 {bag.name}（index={i}）が正面（identity）を向いていません。");
                    if (bag.childCount > 0 && bag.GetChild(0).name.StartsWith("WaxBag", StringComparison.Ordinal))
                    {
                        Require(Quaternion.Angle(bag.GetChild(0).localRotation, WaxBagModelLocalRotation) < Tolerance,
                            $"387 平台の袋 {bag.name} のモデル向きが正面基準と一致しません。");
                    }
                }
                Require(offerBagCount == TableSlots,
                    $"387 平台の袋数({offerBagCount})が {TableSlots} ではありません。");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static IEnumerable<object> CheckHandleHeadHiding()
        {
            // 名前判定の単体確認。
            Require(WaxShopHandleDisplay.IsPedestalBaseNodeName("Turned brass foot")
                && WaxShopHandleDisplay.IsPedestalBaseNodeName("Integral spun brass heel")
                && WaxShopHandleDisplay.IsPedestalBaseNodeName("Turned brass ferrule")
                && WaxShopHandleDisplay.IsPedestalBaseNodeName("Foliate ferrule")
                && WaxShopHandleDisplay.IsPedestalBaseNodeName("Brass heel | short conical foot"),
                "387 IsPedestalBaseNodeName が台座ノード名を正しく判定できていません。");
            Require(!WaxShopHandleDisplay.IsPedestalBaseNodeName("Brass crown ferrule")
                && !WaxShopHandleDisplay.IsPedestalBaseNodeName("Wrist ferrule")
                && !WaxShopHandleDisplay.IsPedestalBaseNodeName("Walnut | heel")
                && !WaxShopHandleDisplay.IsPedestalBaseNodeName("Smooth connector stud 5.30 by 4.00")
                && !WaxShopHandleDisplay.IsPedestalBaseNodeName("Integral brass heel ring")
                && !WaxShopHandleDisplay.IsPedestalBaseNodeName("Brass heel bead")
                && !WaxShopHandleDisplay.IsPedestalBaseNodeName("Brass heel molding")
                && !WaxShopHandleDisplay.IsPedestalBaseNodeName("Grip casing"),
                "387 IsPedestalBaseNodeName が除外対象ノード名を誤って台座と判定しています。");

            // カタログ・サムネイル・装備ハンドル定義の不変確認。
            var catalog = WaxModelCatalog.All;
            var handleEntries = WaxModelCatalog.ByCategory(WaxModelCategory.Handle);
            Require(catalog.Count == 495 && handleEntries.Count == 84,
                $"387 カタログ件数またはハンドル件数が変化しています: catalog={catalog.Count}, handles={handleEntries.Count}");
            Require(WaxHandleModelCatalog.All.Count == 8,
                $"387 装備ハンドル定義数が変化しています: {WaxHandleModelCatalog.All.Count}");
            foreach (int num in PreviewSampleHandleNumbers)
                Require(WaxModelCatalog.LoadThumbnail(num) != null, $"387 ハンドル {num}番のサムネイルが取得できません。");

            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                var handleShelf = room.Find(ToolShelves[2]);
                Require(controller != null && handleShelf != null, "387 ハンドル棚検証の前提オブジェクトがありません。");

                var slot = ToolSlot(0);
                var limit = new Bounds(slot.Center, slot.Size + Vector3.one * (2f * FitToleranceMm));

                // 1. 分離可能な15モデル：台座が非表示化され、残余可視メッシュ接地・スロット収まり・有効コライダー（非表示部位に無し）。
                for (int i = 0; i < DetachableHeadHandleNumbers.Length; i++)
                {
                    int number = DetachableHeadHandleNumbers[i];
                    var entry = WaxModelCatalog.Find(number);
                    Require(entry != null && entry.Category == WaxModelCategory.Handle,
                        $"387 ハンドル {number}番がカタログに見つかりません。");

                    Task<Transform> placeTask = controller.PlaceToolAsync(handleShelf, entry, slot);
                    while (!placeTask.IsCompleted) yield return null;
                    var item = placeTask.GetAwaiter().GetResult();
                    Require(item != null, $"387 ハンドル {number}番の陳列配置に失敗しました。");
                    try
                    {
                        var allFilters = item.GetComponentsInChildren<MeshFilter>(includeInactive: true)
                            .Where(f => f != null && f.sharedMesh != null).ToList();
                        var activeFilters = allFilters.Where(f => f.gameObject.activeInHierarchy).ToList();
                        var hiddenFilters = allFilters.Where(f => !f.gameObject.activeInHierarchy).ToList();
                        Require(hiddenFilters.Count >= 1 && activeFilters.Count >= 1,
                            $"387 ハンドル {number}番で台座ノードが非表示になっていません: active={activeFilters.Count}, hidden={hiddenFilters.Count}");
                        Require(hiddenFilters.All(f => f.GetComponent<Collider>() == null),
                            $"387 ハンドル {number}番の非表示ノードにコライダーが付いています。");
                        Require(activeFilters.Any(f => f.GetComponent<Collider>() is Collider c && c.enabled),
                            $"387 ハンドル {number}番の可視メッシュに有効コライダーがありません。");

                        var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, handleShelf, includeInactive: false);
                        Require(limit.Contains(bounds.min) && limit.Contains(bounds.max)
                            && Mathf.Abs(bounds.min.y - slot.BottomY) < FitToleranceMm,
                            $"387 ハンドル {number}番の台座非表示後バウンズがスロット接地・収まりを満たしません: bounds={bounds}, slotBottom={slot.BottomY}");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(item.gameObject);
                    }
                }

                // 2. 検査プレビューでも代表ハンドルの台座が非表示になり、中央・指定サイズ内に収まる。
                var waxShelf = room.Find(WaxShelfName);
                var previewRig = new GameObject("387 preview rig").transform;
                previewRig.SetParent(room, false);
                try
                {
                    foreach (int number in PreviewSampleHandleNumbers)
                    {
                        var entry = WaxModelCatalog.Find(number);
                        var target = WaxShopInspectTarget.ForTool(entry, null);
                        Task<Transform> previewTask = WaxShopInspection.SpawnPreviewCloneAsync(
                            previewRig, waxShelf, target, WaxShopController.DefaultInspectModelSizeMm);
                        while (!previewTask.IsCompleted) yield return null;
                        var pivot = previewTask.GetAwaiter().GetResult();
                        Require(pivot != null, $"387 ハンドル {number}番の検査プレビュー生成に失敗しました。");
                        try
                        {
                            var allFilters = pivot.GetComponentsInChildren<MeshFilter>(includeInactive: true)
                                .Where(f => f != null && f.sharedMesh != null).ToList();
                            int activeCount = allFilters.Count(f => f.gameObject.activeInHierarchy);
                            int hiddenCount = allFilters.Count(f => !f.gameObject.activeInHierarchy);
                            Require(hiddenCount >= 1 && activeCount >= 1,
                                $"387 検査プレビューでハンドル {number}番の台座が非表示になっていません: active={activeCount}, hidden={hiddenCount}");
                            var bounds = WaxLayoutMarkers.MeasureLocalBounds(pivot, previewRig, includeInactive: false);
                            float maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                            Require(maxExtent > 1f && maxExtent <= WaxShopController.DefaultInspectModelSizeMm + 1f
                                && bounds.center.magnitude < 1f,
                                $"387 検査プレビューのハンドル {number}番フィットが不正です: bounds={bounds}");
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(pivot.gameObject);
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(previewRig.gameObject);
                }

                // 3. 台座なし代表5件と融合例外6件は非表示化されず全メッシュ維持される。
                foreach (int number in NoPedestalSampleHandleNumbers.Concat(FusedExceptionHandleNumbers))
                {
                    var entry = WaxModelCatalog.Find(number);
                    Require(entry != null && entry.Category == WaxModelCategory.Handle,
                        $"387 維持対象ハンドル {number}番がカタログに見つかりません。");
                    Task<Transform> placeTask = controller.PlaceToolAsync(handleShelf, entry, slot);
                    while (!placeTask.IsCompleted) yield return null;
                    var item = placeTask.GetAwaiter().GetResult();
                    Require(item != null, $"387 維持対象ハンドル {number}番の配置に失敗しました。");
                    try
                    {
                        var allFilters = item.GetComponentsInChildren<MeshFilter>(includeInactive: true)
                            .Where(f => f != null && f.sharedMesh != null).ToList();
                        int hiddenCount = allFilters.Count(f => !f.gameObject.activeInHierarchy);
                        Require(allFilters.Count >= 1 && hiddenCount == 0,
                            $"387 維持対象ハンドル {number}番が誤って非表示化されています: total={allFilters.Count}, hidden={hiddenCount}");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(item.gameObject);
                    }
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static IEnumerable<object> CheckSquarePlatformNineBags()
        {
            Require(TableRows == 3 && TableColumns == 3 && TableSlots == 9
                && Mathf.Approximately(TableWidth, 1500f)
                && Mathf.Approximately(TableDepth, 1500f)
                && Mathf.Approximately(TableWidth, TableDepth)
                && Quaternion.Angle(TableBagRotation, Quaternion.identity) < Tolerance,
                $"387 平台定数が3×3正方形（1500×1500mm・9枠・正面identity）ではありません: {TableRows}x{TableColumns}, {TableWidth}x{TableDepth}");

            var defaults = ScriptableObject.CreateInstance<WaxBalanceConfig>();
            try
            {
                Require(defaults.RandomShopWaxSlotCount == 9,
                    $"387 WaxBalanceConfig 既定値の RandomShopWaxSlotCount({defaults.RandomShopWaxSlotCount})が 9 ではありません。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(defaults);
            }
            Require(WaxBalance.Current.RandomShopWaxSlotCount == 9 && WaxRandomShop.SlotCount == 9,
                $"387 現行 WaxBalanceConfig アセットの RandomShopWaxSlotCount({WaxBalance.Current.RandomShopWaxSlotCount})が 9 ではありません。");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                var table = room.Find(TableName);
                Require(controller != null && table != null, "387 平台または WaxShopController が見つかりません。");

                var tableBaseBounds = WaxLayoutMarkers.MeasureLocalBounds(table.Find("台"), room);
                Require(Vector3.Distance(tableBaseBounds.size, new Vector3(1500f, 800f, 1500f)) < Tolerance
                    && Vector3.Distance(tableBaseBounds.center, new Vector3(0f, TableHeight / 2f, TableZ)) < Tolerance,
                    $"387 平台/台の寸法または位置が不正です: {tableBaseBounds}");

                // 部屋内法・スポーン・他家具との平面非干渉。
                float halfW = RoomWidth * 0.5f;
                float halfD = RoomDepth * 0.5f;
                Require(tableBaseBounds.min.x >= -halfW + WallInset - LayoutToleranceMm
                    && tableBaseBounds.max.x <= halfW - WallInset + LayoutToleranceMm
                    && tableBaseBounds.min.z >= -halfD + WallInset - LayoutToleranceMm
                    && tableBaseBounds.max.z <= halfD - WallInset + LayoutToleranceMm,
                    $"387 正方形平台が部屋内法からはみ出しています: {tableBaseBounds}");
                Vector3 spawnPoint = new(0f, WaxFirstPersonInteractions.EyeHeightFromFloorMm, SpawnZ);
                bool overlapsSpawn = spawnPoint.x >= tableBaseBounds.min.x && spawnPoint.x <= tableBaseBounds.max.x
                    && spawnPoint.z >= tableBaseBounds.min.z && spawnPoint.z <= tableBaseBounds.max.z;
                Require(!overlapsSpawn, $"387 正方形平台がスポーン位置と重なっています: {tableBaseBounds}");

                var state = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay, MoneyYen = 10_000 };
                Task populateTask = controller.PopulateAsync(state);
                while (!populateTask.IsCompleted) yield return null;
                populateTask.GetAwaiter().GetResult();

                foreach (string otherName in Counters.Concat(ToolShelves).Append(WaxShelfName))
                {
                    var other = room.Find(otherName);
                    if (other == null) continue;
                    var ob = WaxLayoutMarkers.MeasureLocalBounds(other, room);
                    bool overlapX = tableBaseBounds.min.x < ob.max.x - LayoutToleranceMm
                        && tableBaseBounds.max.x > ob.min.x + LayoutToleranceMm;
                    bool overlapZ = tableBaseBounds.min.z < ob.max.z - LayoutToleranceMm
                        && tableBaseBounds.max.z > ob.min.z + LayoutToleranceMm;
                    Require(!(overlapX && overlapZ),
                        $"387 正方形平台と {otherName} が平面上で干渉しています: table={tableBaseBounds}, other={ob}");
                }

                var offers = WaxRandomShop.OffersFor(state);
                Require(offers.Count == 9 && table.childCount == 1 + 9,
                    $"387 平台の陳列数が9袋ではありません: offers={offers.Count}, children={table.childCount}");

                for (int i = 0; i < offers.Count; i++)
                {
                    var offer = offers[i];
                    var bag = table.GetChild(i + 1);
                    var slotBox = TableOfferSlotBox(i);
                    var bagBounds = WaxLayoutMarkers.MeasureLocalBounds(bag, table);
                    var limit = new Bounds(slotBox.Center, slotBox.Size + Vector3.one * (2f * FitToleranceMm));
                    Require(bag.name == offer.ColourId
                        && Quaternion.Angle(bag.localRotation, Quaternion.identity) < Tolerance
                        && limit.Contains(bagBounds.min) && limit.Contains(bagBounds.max)
                        && Mathf.Abs(bagBounds.min.y - TableHeight) < FitToleranceMm,
                        $"387 平台スロット {i} の袋配置または向きが不正です: bounds={bagBounds}, rot={bag.localRotation.eulerAngles}");
                    var collider = bag.GetComponent<Collider>();
                    Require(collider != null && collider.enabled,
                        $"387 平台スロット {i} の袋に有効なコライダーがありません。");
                    Require(controller.TryResolveHit(bag, out var target)
                        && target.IsValid
                        && target.Kind == WaxShopInspectKind.Offer
                        && target.Offer.SlotIndex == offer.SlotIndex,
                        $"387 平台スロット {i} の検査対象解決が不正です。");
                }

                // 9枠目（index 8）も含めて形つき50gロット購入できること。
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var tx = new WaxProductTransactions(state, save);
                var ninth = offers[8];
                Require(WaxRandomShop.TryBuySlot(state, tx, 1, 8, out var bought)
                    && bought.Sold
                    && state.Lots.Count == 1
                    && state.Lots[0].AmountGrams == WaxShopCatalog.BagGrams
                    && state.Lots[0].ShapeId == ninth.ShapeId,
                    "387 平台9枠目（index 8）の形つき50gロット購入に失敗しました。");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        private static IEnumerable<object> CheckWaxShelfFullEighteenSlots()
        {
            Require(WaxShelfSlots == 18
                && WaxShelfExtraColourId == "red"
                && WaxShelfSlotColourId(17) == "red",
                "387 ワックス棚18枠目（赤）の定数または解決が不正です。");

            var colours = WaxShopCatalog.Colours;
            Require(colours.Count == 17, $"387 基礎色数が17ではありません: {colours.Count}");

            // Shop.unity 初期状態の確認＋PopulateAsync 後の接地・コライダー・検査解決。
            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                var waxShelf = room.Find(WaxShelfName);
                Require(controller != null && waxShelf != null, "387 ワックス棚または WaxShopController が見つかりません。");
                Require(waxShelf.childCount == WaxTierCount + WaxShelfSlots,
                    $"387 Shop.unity のワックス棚子数({waxShelf.childCount})が段3＋袋18={WaxTierCount + WaxShelfSlots}ではありません。");

                var state = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
                Task populateTask = controller.PopulateAsync(state);
                while (!populateTask.IsCompleted) yield return null;
                populateTask.GetAwaiter().GetResult();

                float[] waxHeights = WaxShopFurnitureModels.MeasureStandTierHeights(waxShelf);
                var bags = new List<Transform>(WaxShelfSlots);
                for (int i = 0; i < waxShelf.childCount; i++)
                {
                    var child = waxShelf.GetChild(i);
                    if (IsWaxTierName(child.name) || IsFurnitureVisualName(child.name)) continue;
                    bags.Add(child);
                }
                Require(bags.Count == 18, $"387 ワックス棚の袋数({bags.Count})が 18 ではありません。");

                for (int i = 0; i < bags.Count; i++)
                {
                    var bag = bags[i];
                    string expectedColourId = WaxShelfSlotColourId(i);
                    var sku = WaxShopCatalog.Find(expectedColourId);
                    var slot = WaxShelfSlot(i, waxHeights);
                    Require(bag.name == expectedColourId && sku != null,
                        $"387 ワックス棚スロット {i} の袋名({bag.name})が期待値({expectedColourId})と一致しません。");

                    var bagBounds = WaxLayoutMarkers.MeasureLocalBounds(bag, waxShelf);
                    var limit = new Bounds(slot.Center, slot.Size + Vector3.one * (2f * FitToleranceMm));
                    Require(limit.Contains(bagBounds.min) && limit.Contains(bagBounds.max)
                        && Mathf.Abs(bagBounds.min.y - slot.BottomY) < FitToleranceMm,
                        $"387 ワックス棚スロット {i}（{bag.name}）が棚面に接地していないか枠外です: bounds={bagBounds}, slotBottom={slot.BottomY}");

                    var collider = bag.GetComponent<Collider>();
                    Require(collider != null && collider.enabled,
                        $"387 ワックス棚スロット {i}（{bag.name}）に有効コライダーがありません。");

                    var beads = bag.Find(WaxBagModelRootName)?.Find(WaxBagWaxBeadsName);
                    var beadsRenderer = beads != null ? beads.GetComponent<Renderer>() : null;
                    Require(beadsRenderer != null && beadsRenderer.sharedMaterial != null
                        && beadsRenderer.sharedMaterial.name == $"ShopWaxFill_{expectedColourId}",
                        $"387 ワックス棚スロット {i} の WaxFill マテリアル名が ShopWaxFill_{expectedColourId} ではありません。");

                    Require(controller.TryResolveHit(bag, out var target)
                        && target.IsValid
                        && target.Kind == WaxShopInspectKind.Colour
                        && target.ColourSku.ColourId == expectedColourId,
                        $"387 ワックス棚スロット {i}（{bag.name}）の検査対象解決が不正です。");
                }

                // 購入可能リストは17色ユニーク（18枠目の赤が重複登録されないこと）。
                Require(controller.DisplayedColourIds.Count == colours.Count
                    && controller.DisplayedColourIds.Distinct(StringComparer.Ordinal).Count() == colours.Count
                    && controller.DisplayedColourIds.OrderBy(id => id, StringComparer.Ordinal)
                        .SequenceEqual(colours.Select(s => s.ColourId).OrderBy(id => id, StringComparer.Ordinal)),
                    "387 DisplayedColourIds が17色ユニークと一致しません。");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }

            // WaxShopSceneBuilder.BuildAsync による再生成でも18枠埋まること。
            var rebuiltScene = EditorSceneManager.NewPreviewScene();
            try
            {
                Task buildTask = WaxShopSceneBuilder.BuildAsync(rebuiltScene, persistAssets: false);
                while (!buildTask.IsCompleted) yield return null;
                buildTask.GetAwaiter().GetResult();

                var rebuiltRoom = rebuiltScene.GetRootGameObjects().Single().transform;
                var rebuiltShelf = rebuiltRoom.Find(WaxShelfName);
                Require(rebuiltShelf != null && rebuiltShelf.childCount == WaxTierCount + WaxShelfSlots,
                    $"387 再生成後のワックス棚子数({rebuiltShelf?.childCount})が {WaxTierCount + WaxShelfSlots} ではありません。");

                var lastBag = rebuiltShelf.GetChild(rebuiltShelf.childCount - 1);
                Require(lastBag.name == WaxShelfExtraColourId
                    && Vector3.Distance(lastBag.localPosition, WaxShelfSlot(17).BottomCenter) < Tolerance,
                    $"387 再生成後の18枠目が赤（{WaxShelfExtraColourId}）またはスロット17位置に配置されていません。");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(rebuiltScene);
            }
        }
    }
}
#endif
