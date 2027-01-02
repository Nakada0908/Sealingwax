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
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal static class WaxShopSceneChecks
    {
        private const float Tolerance = 0.05f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("Shop シーンと配置", 0f) == true) yield break;
            string path = WaxShopSceneBuilder.ScenePath;
            Require(AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null, "321 Shop シーンがありません。");
            var scenes = EditorBuildSettings.scenes;
            Require(scenes.Length >= 2 && scenes[0].enabled && scenes[0].path == WaxAtelierSceneChecks.AtelierScenePath
                && scenes[^1].enabled && scenes[^1].path == path && scenes.Count(s => s.path == path) == 1,
                "321 BuildSettings の先頭が Atelier、末尾が Shop になっていません。");
            var scene = EditorSceneManager.OpenPreviewScene(path);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                CheckLayout(room);
                onJudgmentLine?.Invoke("PASS 321 Shop・BuildSettings・内法6.4×7.2m・左鍛冶/右会計・左ひな壇5台・右予備1台・ワックス棚（事前生成・496実モデル袋）・平台・検査ステージ");
                CheckMovementSpeedSettings(room.GetComponent<WaxShopController>());
                onJudgmentLine?.Invoke("PASS 321 ショップ移動速度の既定値（ダッシュ > 歩行 > 共用1200）・SerializeField宣言・初期値一致");
                CheckDisplayRotationSettings(room.GetComponent<WaxShopController>());
                onJudgmentLine?.Invoke("PASS 321 カテゴリ別陳列ヨーオフセットの既定値（炉30°・他0°）・Tooltip・スプーン/ヘラ寝かせ回転定義");
                yield return null;

                if (reportProgress?.Invoke("GLB 陳列プール", 0.3f) == true) yield break;
                var expected = WaxModelCatalog.All.Select(entry => entry.Number);
                var pool = WaxModelCatalog.DisplayPool;
                Require(pool.Count == 495
                    && pool.Select(entry => entry.Number).OrderBy(n => n).SequenceEqual(expected.OrderBy(n => n)),
                    "321 GLB 陳列プールがカタログ全495件と一致しません。");
                foreach (var entry in pool)
                {
                    int number = entry.Number;
                    string filePath = WaxModelCatalog.ModelFilePath(number);
                    Require(WaxModelCatalog.IsInDisplayPool(number)
                        && WaxModelCatalog.HasModelFile(number)
                        && File.Exists(filePath)
                        && new FileInfo(filePath).Length > 0,
                        $"321 {number}番の StreamingAssets GLB が無効です: {filePath}");
                    Require(AssetDatabase.LoadAssetAtPath<GameObject>(
                            $"Assets/WaxFluidPrototype/Resources/ModelCatalog/Models/{number}.glb") == null,
                        $"321 {number}番の GLB が旧 Resources パスに残っています。");
                }
                string waxBagPropPath = WaxShopSceneBuilder.WaxBagPropFilePath;
                Require(File.Exists(waxBagPropPath) && new FileInfo(waxBagPropPath).Length > 0,
                    $"321 ワックス袋プロップ GLB が見つからないか空です: {waxBagPropPath}");
                Require(pool.All(entry => entry.Number != 496 && !string.Equals(entry.Glb, WaxBagPropRelativePath, StringComparison.OrdinalIgnoreCase)),
                    "321 ワックス袋496がカタログ陳列プールに混入しています。");
                Require(pool.Where(entry => entry.Category == WaxModelCategory.Mould)
                    .Select(entry => entry.Number).OrderBy(number => number).SequenceEqual(new[] { 18, 27 }),
                    "321 型の陳列プールが18番・27番と一致しません。");

                var holder = new GameObject("321 glb load check");
                SceneManager.MoveGameObjectToScene(holder, scene);
                try
                {
                    // 全件ファイル実在確認に加え、全8カテゴリの代表点＋27番・304番を実ロード＆キャッシュ検証。
                    var sampleNumbers = new List<int>();
                    foreach (WaxModelCategory category in Enum.GetValues(typeof(WaxModelCategory)))
                    {
                        var firstInCategory = WaxModelCatalog.ByCategory(category).FirstOrDefault();
                        if (firstInCategory != null && !sampleNumbers.Contains(firstInCategory.Number))
                            sampleNumbers.Add(firstInCategory.Number);
                    }
                    if (!sampleNumbers.Contains(27)) sampleNumbers.Add(27);
                    if (!sampleNumbers.Contains(304)) sampleNumbers.Add(304);

                    // 不在番号9999はプール外かつ例外なく null を返すこと。
                    Require(!WaxModelCatalog.IsInDisplayPool(9999), "321 不在番号9999がプールに含まれています。");
                    Task<GameObject> missingTask = WaxModelCatalog.InstantiateModelAsync(9999, holder.transform);
                    while (!missingTask.IsCompleted) yield return null;
                    Require(missingTask.GetAwaiter().GetResult() == null,
                        "321 不在番号9999の読み込みが null 以外を返しました。");

                    foreach (int number in sampleNumbers)
                    {
                        if (reportProgress?.Invoke($"GLB 実ロード検証 ({number})", 0.35f) == true) yield break;
                        Task<GameObject> loadTask = WaxModelCatalog.InstantiateModelAsync(number, holder.transform);
                        while (!loadTask.IsCompleted) yield return null;
                        GameObject instance = loadTask.GetAwaiter().GetResult();
                        try
                        {
                            var filter = instance != null ? instance.GetComponentInChildren<MeshFilter>() : null;
                            Require(instance != null && filter != null && filter.sharedMesh != null
                                && WaxModelCatalog.IsModelCached(number),
                                $"321 {number}番の StreamingAssets GLB 実ロードまたはキャッシュに失敗しました。");
                        }
                        finally
                        {
                            if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
                        }

                        // キャッシュ経由の2回目生成。
                        Task<GameObject> cachedTask = WaxModelCatalog.InstantiateModelAsync(number, holder.transform);
                        while (!cachedTask.IsCompleted) yield return null;
                        GameObject cachedInstance = cachedTask.GetAwaiter().GetResult();
                        try
                        {
                            var cachedFilter = cachedInstance != null ? cachedInstance.GetComponentInChildren<MeshFilter>() : null;
                            Require(cachedInstance != null && cachedFilter != null && cachedFilter.sharedMesh != null,
                                $"321 {number}番のキャッシュ経由再生成に失敗しました。");
                        }
                        finally
                        {
                            if (cachedInstance != null) UnityEngine.Object.DestroyImmediate(cachedInstance);
                        }
                    }
                    onJudgmentLine?.Invoke($"PASS 321 StreamingAssets 全{pool.Count}件実在・旧Resources不在・型18/27番収録・不在9999失敗・代表{sampleNumbers.Count}点実ロード＆キャッシュ");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(holder);
                }
                yield return null;

                if (reportProgress?.Invoke("日替わり品出し", 0.6f) == true) yield break;
                List<string> first = null;
                foreach (var step in CheckStock(room, result => first = result)) yield return step;
                var repeated = EditorSceneManager.NewPreviewScene();
                try
                {
                    Task buildTask = WaxShopSceneBuilder.BuildAsync(repeated, persistAssets: false);
                    while (!buildTask.IsCompleted) yield return null;
                    buildTask.GetAwaiter().GetResult();
                    var rebuilt = repeated.GetRootGameObjects().Single().transform;
                    CheckLayout(rebuilt);
                    CheckMovementSpeedSettings(rebuilt.GetComponent<WaxShopController>());
                    CheckDisplayRotationSettings(rebuilt.GetComponent<WaxShopController>());
                    List<string> second = null;
                    foreach (var step in CheckStock(rebuilt, result => second = result)) yield return step;
                    Require(first != null && second != null && first.SequenceEqual(second), "321 同日の陳列が一致しません。");
                }
                finally
                {
                    EditorSceneManager.ClosePreviewScene(repeated);
                }
                onJudgmentLine?.Invoke("PASS 321 同日再現・5台ひな壇カテゴリ分離（型18番のみ陳列・初期所持27番除外）・スプーン横向き配置・全SKU事前生成ワックス棚（496実モデル・5メッシュ・23224三角・WaxFill色一致）・平台にワックスのみ3×2");
                foreach (var step in CheckToolRotationAndYawOffset()) yield return step;
                onJudgmentLine?.Invoke("PASS 321 ヘラ全件/スプーン水平寝かせバウンズ・炉ヨーオフセット反映（30°→75°）・スプーン回転独立合成");
                foreach (var step in CheckStandCategoryPurity()) yield return step;
                onJudgmentLine?.Invoke("PASS 321 ひな壇カテゴリ純粋性（全5台＋ワックス棚＋予備・旧混在セーブ浄化・枠超過非溢れ・不足時空枠維持・直接配置拒否）");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void CheckLayout(Transform room)
        {
            Require(room.GetComponent<WaxShopController>() != null && room.GetComponentInChildren<Camera>() != null
                && room.GetComponentInChildren<WaxFluidDemo>() == null, "321 ショップの制御またはカメラが不正です。");
            // 床・壁5、カウンター2、道具壇5、予備・ワックス棚・平台・カメラ・照明・検査ステージ各1。
            Require(room.childCount == 18, "321 部屋の構成数が不正です。");
            Require(RoomWidth == 6400f && RoomDepth == 7200f, "321 v10 の内法が不正です。");
            CheckBounds(room, "床", new(0f, -WallThickness / 2, 0f), new(RoomWidth, WallThickness, RoomDepth));
            var left = BoundsOf(room, "左壁");
            var right = BoundsOf(room, "右壁");
            var back = BoundsOf(room, "奥壁");
            var front = BoundsOf(room, "入口側壁");
            Require(Mathf.Abs(right.min.x - left.max.x - RoomWidth) < Tolerance
                && Mathf.Abs(back.min.z - front.max.z - RoomDepth) < Tolerance
                && new[] { left, right, back, front }.All(wall => Mathf.Abs(wall.size.y - RoomHeight) < Tolerance),
                "321 壁の内法が不正です。");
            Require(Counters.Length == 2 && Counters[ForgeCounterIndex] == "鍛冶" && Counters[CheckoutCounterIndex] == "会計",
                "321 カウンターの構成が不正です。");
            for (int i = 0; i < Counters.Length; i++)
                CheckBounds(room, Counters[i], CounterCenter(i), CounterSize(i));
            var forge = BoundsOf(room, "鍛冶");
            var checkout = BoundsOf(room, "会計");
            Require(forge.max.x < 0f && checkout.min.x > 0f && checkout.size.x > forge.size.x
                && Mathf.Abs(forge.max.z - (back.min.z - WallInset)) < Tolerance
                && Mathf.Abs(checkout.max.z - (back.min.z - WallInset)) < Tolerance,
                "321 奥の左に鍛冶、右に長い会計カウンターが必要です。");

            Require(ToolShelves.Length == 5
                && ToolShelves.SequenceEqual(new[] { "炉", "スプーン・ヘラ", "ハンドル", "マット", "型" }),
                "321 ひな壇の台数または名前定義が仕様（炉／スプーン・ヘラ／ハンドル／マット／型）と一致しません。");
            Require(ToolsPerShelf == ToolTierCount * ToolSlotsPerTier, "321 ひな壇のスロット総数定義が不正です。");
            for (int s = 0; s < ToolsPerShelf; s++)
            {
                int tier = s / ToolSlotsPerTier;
                Require(Mathf.Abs(ToolSlot(s).BottomY - ToolTierHeight(tier)) < Tolerance,
                    $"321 ひな壇スロット {s} の高さが段 {tier} の上面と一致しません。");
            }
            Bounds? previousStandBounds = null;
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                var stand = room.Find(ToolShelves[i]);
                Require(stand != null && stand.childCount == ToolTierCount,
                    $"321 ひな壇 {ToolShelves[i]} の構成数（段数）が不正です。");
                for (int tier = 0; tier < ToolTierCount; tier++)
                    CheckBounds(stand, $"段{tier}", ToolTierBoxCenter(tier), ToolTierBoxSize(tier));
                CheckBounds(room, ToolShelves[i], ToolStandOrigin(i) + Vector3.up * (ToolStandHeight / 2f), ToolStandSize);
                var standBounds = BoundsOf(room, ToolShelves[i]);
                Require(Mathf.Abs(standBounds.min.x - (left.max.x + WallInset)) < Tolerance
                    && standBounds.min.z >= -RoomDepth / 2f + WallInset - Tolerance
                    && standBounds.max.z <= RoomDepth / 2f - ShelfBackInset + Tolerance,
                    $"321 ひな壇 {ToolShelves[i]} が左壁の有効範囲に収まっていません。{standBounds}");
                if (previousStandBounds is Bounds prev)
                {
                    Require(prev.min.z - standBounds.max.z >= WallInset - Tolerance,
                        $"321 ひな壇 {ToolShelves[i]} が前の棚と近接または重なっています。");
                }
                previousStandBounds = standBounds;
            }

            Require(room.Find("ワックス壁") == null, "321 廃止済みのワックス壁が残っています。");
            var colours = WaxShopCatalog.Colours;
            Require(WaxShelfSlots == WaxTierCount * WaxSlotsPerTier
                && WaxShelfSlots >= colours.Count,
                "321 ワックス棚のスロット総数定義が不正です。");
            for (int s = 0; s < WaxShelfSlots; s++)
            {
                int tier = s / WaxSlotsPerTier;
                Require(Mathf.Abs(WaxShelfSlot(s).BottomY - WaxTierHeight(tier)) < Tolerance,
                    $"321 ワックス棚スロット {s} の高さが段 {tier} の上面と一致しません。");
            }
            var waxShelf = room.Find(WaxShelfName);
            Require(waxShelf != null && Vector3.Distance(waxShelf.localPosition, WaxShelfOrigin) < Tolerance,
                "321 ワックス棚が存在しないか位置が不正です。");
            Require(waxShelf.childCount == WaxTierCount + colours.Count,
                "321 ワックス棚の子オブジェクト数（段数＋SKU総数）が不正です。");
            for (int tier = 0; tier < WaxTierCount; tier++)
                CheckBounds(waxShelf, $"段{tier}", WaxTierBoxCenter(tier), WaxTierBoxSize(tier));
            var waxShelfBounds = BoundsOf(room, WaxShelfName);
            var spare = room.Find(SpareStandName);
            Require(spare != null && spare.childCount == ToolTierCount, "321 予備の壇の構成が不正です。");
            for (int tier = 0; tier < ToolTierCount; tier++)
                CheckBounds(spare, $"段{tier}", ToolTierBoxCenter(tier), ToolTierBoxSize(tier));
            CheckBounds(room, SpareStandName, SpareStandOrigin + Vector3.up * (ToolStandHeight / 2f), ToolStandSize);
            var spareBounds = BoundsOf(room, SpareStandName);
            Require(Mathf.Abs(spareBounds.max.x - (right.min.x - WallInset)) < Tolerance
                && spareBounds.min.z >= front.max.z + WallInset - Tolerance
                && spareBounds.max.z <= waxShelfBounds.min.z - WallInset + Tolerance
                && spare.Find("段0").position.x < spare.Find("段2").position.x,
                "321 予備の壇が右壁のワックス棚より入口側にありません。");
            Require(waxShelfBounds.min.z >= -RoomDepth / 2f + WallInset - Tolerance
                && waxShelfBounds.max.z <= RoomDepth / 2f - ShelfBackInset + Tolerance
                && waxShelfBounds.max.x <= RoomWidth / 2f - WallInset + Tolerance,
                $"321 ワックス棚が右壁の有効範囲に収まっていません。{waxShelfBounds}");

            int displayedBagCount = 0;
            foreach (Transform child in waxShelf)
            {
                if (IsWaxTierName(child.name)) continue;
                Require(WaxShopCatalog.Find(child.name) != null,
                    $"321 ワックス棚の陳列物 {child.name} から SKU が引けません。");
                displayedBagCount++;
            }
            Require(displayedBagCount == colours.Count,
                $"321 ワックス棚の段上陳列数({displayedBagCount})が SKU 総数({colours.Count})と一致しません。");

            var seenFillMaterials = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < colours.Count; i++)
            {
                var sku = colours[i];
                var bag = waxShelf.Find(sku.ColourId);
                var slot = WaxShelfSlot(i);
                Require(bag != null
                    && Vector3.Distance(bag.localPosition, slot.BottomCenter) < Tolerance
                    && Quaternion.Angle(bag.localRotation, WaxShelfBagRotation) < Tolerance,
                    $"321 ワックス棚の {sku.ColourId} 袋の配置が不正です。");
                var bagBounds = WaxLayoutMarkers.MeasureLocalBounds(bag, waxShelf);
                var slotLimit = new Bounds(slot.Center, slot.Size + Vector3.one * (2 * Tolerance));
                Require(slotLimit.Contains(bagBounds.min) && slotLimit.Contains(bagBounds.max)
                    && Mathf.Abs(bagBounds.min.y - slot.BottomY) < Tolerance,
                    $"321 ワックス棚の {sku.ColourId} 袋がスロットに収まっていないか段上面に着地していません。{bagBounds}");

                Require(bag.Find("袋本体_中央") == null && bag.Find("色ラベル") == null && bag.Find("ワックス粒_0") == null,
                    $"321 ワックス棚の {sku.ColourId} に旧仮袋の部位が残っています。");

                var modelRoot = bag.Find(WaxBagModelRootName);
                Require(modelRoot != null
                    && bag.childCount == 1
                    && modelRoot.childCount == WaxBagExpectedMeshCount
                    && Quaternion.Angle(modelRoot.localRotation, WaxBagModelLocalRotation) < Tolerance,
                    $"321 ワックス棚の {sku.ColourId} が496実モデル構成（{WaxBagModelRootName}/{WaxBagExpectedMeshCount}メッシュ）になっていません。");

                int totalTriangles = 0;
                for (int p = 0; p < WaxBagPartNames.Length; p++)
                {
                    string partName = WaxBagPartNames[p];
                    var part = modelRoot.Find(partName);
                    Require(part != null, $"321 {sku.ColourId} の496部位 {partName} が存在しません。");
                    var filter = part.GetComponent<MeshFilter>();
                    Require(filter != null && filter.sharedMesh != null,
                        $"321 {sku.ColourId} の496部位 {partName} にメッシュがありません。");
                    string expectedMeshPath = WaxShopSceneBuilder.WaxBagMeshAssetPath(partName);
                    string actualMeshPath = AssetDatabase.GetAssetPath(filter.sharedMesh);
                    Require(actualMeshPath == expectedMeshPath,
                        $"321 {sku.ColourId} の496部位 {partName} のメッシュアセットが不正です: {actualMeshPath}");
                    totalTriangles += filter.sharedMesh.triangles.Length / 3;
                }
                Require(totalTriangles == WaxBagExpectedTotalTriangles,
                    $"321 {sku.ColourId} の496三角数合計({totalTriangles})が期待値({WaxBagExpectedTotalTriangles})と一致しません。");

                for (int p = 0; p < WaxBagSharedParts.Length; p++)
                {
                    var spec = WaxBagSharedParts[p];
                    var part = modelRoot.Find(spec.PartName);
                    var renderer = part != null ? part.GetComponent<Renderer>() : null;
                    string expectedMatPath = WaxShopSceneBuilder.WaxBagSharedMaterialPath(spec.MaterialName);
                    Require(renderer != null && renderer.sharedMaterial != null
                        && AssetDatabase.GetAssetPath(renderer.sharedMaterial) == expectedMatPath
                        && !renderer.sharedMaterial.name.StartsWith("ShopWaxFill_", StringComparison.Ordinal),
                        $"321 {sku.ColourId} の共用部位 {spec.PartName} のマテリアルが不正です: {renderer?.sharedMaterial?.name}");
                    if (spec.PartName == WaxBagPaperLabelName)
                    {
                        var baseMap = renderer.sharedMaterial.HasProperty("_BaseMap")
                            ? renderer.sharedMaterial.GetTexture("_BaseMap")
                            : null;
                        Require(baseMap != null && AssetDatabase.GetAssetPath(baseMap) == WaxShopSceneBuilder.WaxBagPaperLabelTexturePath,
                            $"321 {sku.ColourId} の {WaxBagPaperLabelName} のテクスチャ参照が不正です。");
                    }
                }

                var expectedColor = WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb;
                var expectedFillPath = WaxShopSceneBuilder.WaxFillMaterialPath(sku.ColourId);
                CheckMaterialPart(modelRoot.Find(WaxBagWaxBeadsName), expectedFillPath, expectedColor,
                    $"321 {sku.ColourId} の WaxFill（{WaxBagWaxBeadsName}）");
                Require(seenFillMaterials.Add(expectedFillPath),
                    $"321 WaxFill マテリアルが重複しています: {expectedFillPath}");
            }

            CheckBounds(room, TableName, new(0f, TableHeight / 2, TableZ), TableSize);
            Require(Vector3.Distance(room.Find(CameraName).localPosition,
                new Vector3(0f, WaxFirstPersonInteractions.EyeHeightFromFloorMm, SpawnZ)) < Tolerance,
                "321 入口のカメラ位置が不正です。");
            CheckInspectionStage(room);
        }

        private static void CheckInspectionStage(Transform room)
        {
            var stage = room.Find(InspectionStageName);
            Require(stage != null
                && Vector3.Distance(stage.localPosition, InspectionStageOrigin) < Tolerance
                && stage.childCount == 3,
                "321 検査ステージが存在しないか位置・構成数が不正です。");
            CheckBounds(stage, InspectionBackboardName, InspectionBackboardCenter, InspectionBackboardSize);
            var backboard = stage.Find(InspectionBackboardName);
            var backboardRenderer = backboard != null ? backboard.GetComponent<Renderer>() : null;
            Require(backboardRenderer != null && backboardRenderer.sharedMaterial != null
                && AssetDatabase.GetAssetPath(backboardRenderer.sharedMaterial) == WaxShopSceneBuilder.InspectionBackdropMaterialPath
                && backboardRenderer.sharedMaterial.HasProperty("_BaseColor")
                && Vector4.Distance(backboardRenderer.sharedMaterial.GetColor("_BaseColor"), InspectionBackdropColor) < 0.001f,
                "321 検査ステージ背板のマテリアルが不正です。");
            CheckBounds(stage, InspectionPedestalName, InspectionPedestalCenter,
                new(InspectionPedestalDiameter, InspectionPedestalHeight, InspectionPedestalDiameter));
            var spotlight = stage.Find(InspectionSpotlightName);
            var light = spotlight != null ? spotlight.GetComponent<Light>() : null;
            Require(light != null && light.type == LightType.Spot
                && light.range > 0f && light.spotAngle > 0f,
                "321 検査ステージのスポットライトが不正です。");
        }

        private static void CheckMaterialPart(Transform part, string expectedMatPath, Color expectedColor, string label)
        {
            Require(part != null, $"{label} が存在しません。");
            var filter = part.GetComponent<MeshFilter>();
            var renderer = part.GetComponent<Renderer>();
            Require(filter != null && filter.sharedMesh != null
                && renderer != null && renderer.sharedMaterial != null
                && AssetDatabase.GetAssetPath(renderer.sharedMaterial) == expectedMatPath
                && renderer.sharedMaterial.HasProperty("_BaseColor")
                && Vector4.Distance(renderer.sharedMaterial.GetColor("_BaseColor"), expectedColor) < 0.001f,
                $"{label} のメッシュまたはマテリアル（色）が不正です。");
        }

        private static Bounds BoundsOf(Transform room, string name)
        {
            var item = room.Find(name);
            Require(item != null, $"321 {name} がありません。");
            return WaxLayoutMarkers.MeasureLocalBounds(item, room);
        }

        private static void CheckBounds(Transform room, string name, Vector3 center, Vector3 size)
        {
            var bounds = BoundsOf(room, name);
            Require(Vector3.Distance(bounds.center, center) < Tolerance && Vector3.Distance(bounds.size, size) < Tolerance,
                $"321 {name} の位置または寸法が不正です。{bounds}");
        }

        private static IEnumerable<object> CheckStock(Transform room, Action<List<string>> onResult)
        {
            var state = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
            var controller = room.GetComponent<WaxShopController>();
            var waxShelf = room.Find(WaxShelfName);
            var expectedColours = WaxShopCatalog.Colours;
            var preBakedBags = expectedColours.ToDictionary(sku => sku.ColourId, sku => waxShelf.Find(sku.ColourId));
            Task populateTask = controller.PopulateAsync(state);
            while (!populateTask.IsCompleted) yield return null;
            populateTask.GetAwaiter().GetResult();
            WaxModelCategory[] shopCategories =
            {
                WaxModelCategory.Furnace,
                WaxModelCategory.Spoon,
                WaxModelCategory.Spatula,
                WaxModelCategory.Handle,
                WaxModelCategory.Mat,
                WaxModelCategory.Mould,
            };
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                for (int c = 0; c < shopCategories.Length; c++)
                {
                    var cat = shopCategories[c];
                    bool expectedMatch = i switch
                    {
                        0 => cat == WaxModelCategory.Furnace,
                        1 => cat == WaxModelCategory.Spoon || cat == WaxModelCategory.Spatula,
                        2 => cat == WaxModelCategory.Handle,
                        3 => cat == WaxModelCategory.Mat,
                        4 => cat == WaxModelCategory.Mould,
                        _ => false,
                    };
                    Require(WaxShopController.BelongsOnShelf(i, cat) == expectedMatch,
                        $"321 BelongsOnShelf({i}, {cat}) の判定が不正です。");
                }
            }
            var lineup = new List<string>();
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                var shelf = room.Find(ToolShelves[i]);
                int slot = 0;
                foreach (Transform item in shelf)
                {
                    if (!int.TryParse(item.name, out int number)) continue;
                    var entry = WaxModelCatalog.Find(number);
                    Require(entry != null && WaxModelCatalog.IsInDisplayPool(number)
                        && WaxShopController.BelongsOnShelf(i, entry.Category) && !lineup.Contains(item.name),
                        $"321 {shelf.name} の道具が不正です。{number}");
                    if (i == 2)
                        Require(entry.Category == WaxModelCategory.Handle,
                            $"321 ハンドル棚に別カテゴリ {entry.Category}（{number}番）が混入しています。");
                    if (i == 3)
                        Require(entry.Category == WaxModelCategory.Mat,
                            $"321 マット棚に別カテゴリ {entry.Category}（{number}番）が混入しています。");
                    var box = ToolSlot(slot++);
                    var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, shelf);
                    var limit = new Bounds(box.Center, box.Size + Vector3.one * (2 * Tolerance));
                    Require(limit.Contains(bounds.min) && limit.Contains(bounds.max)
                        && Mathf.Abs(bounds.min.y - box.BottomY) < Tolerance,
                        $"321 {number}番がひな壇のスロットに収まっていません。");
                    if (i == 1)
                    {
                        Require(bounds.size.z > bounds.size.y && bounds.size.z > bounds.size.x
                            && Quaternion.Angle(item.localRotation, controller.ToolDisplayRotation(entry.Category)) < Tolerance,
                            $"321 {number}番（{entry.Category}）が横向き水平で配置されていません。size={bounds.size}, rot={item.localRotation.eulerAngles}");
                    }
                    else if (i == 0)
                    {
                        Require(Quaternion.Angle(item.localRotation,
                                Quaternion.Euler(0f, WaxShopController.DefaultFurnaceDisplayYawOffsetDegrees, 0f)) < Tolerance,
                            $"321 炉 {number}番の既定ヨーオフセット（{WaxShopController.DefaultFurnaceDisplayYawOffsetDegrees}°）が反映されていません。rot={item.localRotation.eulerAngles}");
                    }
                    lineup.Add(item.name);
                }
                int expectedCount = i == MouldShelfIndex ? 1 : ToolsPerShelf;
                Require(shelf.childCount == ToolTierCount + expectedCount,
                    $"321 {shelf.name} の構成数が不正です。");
                Require(slot == expectedCount, $"321 {shelf.name} の点数が不正です。");
                if (i == MouldShelfIndex)
                {
                    var testCart = new WaxShopCart();
                    testCart.AddTool(WaxModelCatalog.Find(WaxShopCatalog.DefaultOctagonMouldModelNumber));
                    Require(shelf.Find("018") != null && shelf.Find("027") == null
                        && WaxShopCatalog.IsDefaultOwnedToolNumber(27)
                        && !WaxShopCatalog.IsDefaultOwnedToolNumber(18)
                        && testCart.IsEmpty
                        && WaxBalanceConfig.ToolPriceYen(WaxModelCategory.Mould) == 600,
                        "321 型の陳列（18番のみ・初期所持27番除外）・カート拒否または価格が不正です。");
                }
            }
            Require(room.Find(SpareStandName).childCount == ToolTierCount, "321 予備の壇に商品が陳列されています。");

            Require(waxShelf.childCount == WaxTierCount + expectedColours.Count
                && expectedColours.All(sku =>
                {
                    var bag = waxShelf.Find(sku.ColourId);
                    var collider = bag != null ? bag.GetComponent<Collider>() : null;
                    return ReferenceEquals(bag, preBakedBags[sku.ColourId]) && collider != null && collider.enabled;
                })
                && controller.DisplayedColourIds.OrderBy(id => id)
                    .SequenceEqual(expectedColours.Select(sku => sku.ColourId).OrderBy(id => id)),
                "321 ワックス棚の事前生成インスタンス維持・コライダー付与または購入可能リスト一致が不正です。");
            var table = room.Find(TableName);
            var top = BoundsOf(table, "台").max.y;
            var offers = WaxRandomShop.OffersFor(state);
            Require(offers.Count == 6 && table.childCount == 1 + TableSlots && TableRows == 3 && TableColumns == 2,
                "321 平台の陳列数または行列が不正です。");
            for (int i = 0; i < offers.Count; i++)
            {
                var wax = table.GetChild(i + 1);
                var sku = WaxShopCatalog.Find(wax.name);
                Require(sku != null && wax.name == offers[i].ColourId && wax.childCount == 0
                    && Mathf.Abs(wax.localPosition.y - WaxHeight / 2 - top) < Tolerance
                    && Vector3.Distance(wax.localPosition, TableSlot(i) + Vector3.up * (WaxHeight / 2)) < Tolerance,
                    $"321 平台のスロット {i} が不正です。");
                var properties = new MaterialPropertyBlock();
                wax.GetComponent<Renderer>().GetPropertyBlock(properties);
                Require(Vector4.Distance(properties.GetVector("_BaseColor"),
                    WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb) < 0.001f, $"321 {wax.name} の色が不正です。");
                lineup.Add(wax.name);
            }
            onResult?.Invoke(lineup);
        }

        private static void CheckMovementSpeedSettings(WaxShopController controller)
        {
            Require(controller != null, "321 WaxShopController が見つかりません。");
            Require(Mathf.Approximately(WaxFirstPersonInteractions.FirstPersonMoveSpeedMmPerSecond, 1200f)
                && WaxShopController.DefaultDashSpeedMmPerSecond > WaxShopController.DefaultWalkSpeedMmPerSecond
                && WaxShopController.DefaultWalkSpeedMmPerSecond > WaxFirstPersonInteractions.FirstPersonMoveSpeedMmPerSecond,
                "321 ショップ移動速度の既定値関係（ダッシュ > 歩行 > 共用1200）が不正です。");

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
            CheckSerializedSpeedField(controller, "walkSpeedMmPerSecond", WaxShopController.DefaultWalkSpeedMmPerSecond, flags);
            CheckSerializedSpeedField(controller, "dashSpeedMmPerSecond", WaxShopController.DefaultDashSpeedMmPerSecond, flags);
        }

        private static void CheckSerializedSpeedField(WaxShopController controller, string fieldName,
            float expectedDefault, BindingFlags flags)
        {
            var field = typeof(WaxShopController).GetField(fieldName, flags);
            Require(field != null
                && field.FieldType == typeof(float)
                && Attribute.IsDefined(field, typeof(SerializeField), false),
                $"321 WaxShopController.{fieldName} が SerializeField の float として宣言されていません。");
            Require(Attribute.IsDefined(field, typeof(TooltipAttribute), false),
                $"321 WaxShopController.{fieldName} に Tooltip が付いていません。");
            float value = (float)field.GetValue(controller);
            Require(Mathf.Approximately(value, expectedDefault),
                $"321 WaxShopController.{fieldName} の初期値({value})が既定値({expectedDefault})と一致しません。");
        }

        private static void CheckDisplayRotationSettings(WaxShopController controller)
        {
            Require(controller != null, "321 WaxShopController が見つかりません。");
            Require(Mathf.Approximately(WaxShopController.DefaultFurnaceDisplayYawOffsetDegrees, 30f)
                && Mathf.Approximately(WaxShopController.DefaultSpoonDisplayYawOffsetDegrees, 0f)
                && Mathf.Approximately(WaxShopController.DefaultSpatulaDisplayYawOffsetDegrees, 0f)
                && Mathf.Approximately(WaxShopController.DefaultHandleDisplayYawOffsetDegrees, 0f)
                && Mathf.Approximately(WaxShopController.DefaultMatDisplayYawOffsetDegrees, 0f),
                "321 カテゴリ別陳列ヨーオフセットの既定値定数（炉30°・他0°）が不正です。");

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
            CheckSerializedYawField(controller, "furnaceDisplayYawOffsetDegrees", WaxShopController.DefaultFurnaceDisplayYawOffsetDegrees, flags);
            CheckSerializedYawField(controller, "spoonDisplayYawOffsetDegrees", WaxShopController.DefaultSpoonDisplayYawOffsetDegrees, flags);
            CheckSerializedYawField(controller, "spatulaDisplayYawOffsetDegrees", WaxShopController.DefaultSpatulaDisplayYawOffsetDegrees, flags);
            CheckSerializedYawField(controller, "handleDisplayYawOffsetDegrees", WaxShopController.DefaultHandleDisplayYawOffsetDegrees, flags);
            CheckSerializedYawField(controller, "matDisplayYawOffsetDegrees", WaxShopController.DefaultMatDisplayYawOffsetDegrees, flags);

            Require(Quaternion.Angle(WaxShopController.BaseDisplayRotation(WaxModelCategory.Spoon), WaxShopController.SpoonDisplayBaseRotation) < Tolerance
                && Quaternion.Angle(WaxShopController.BaseDisplayRotation(WaxModelCategory.Spatula), WaxShopController.SpoonDisplayBaseRotation) < Tolerance
                && Quaternion.Angle(WaxShopController.BaseDisplayRotation(WaxModelCategory.Furnace), Quaternion.identity) < Tolerance
                && Quaternion.Angle(WaxShopController.BaseDisplayRotation(WaxModelCategory.Handle), Quaternion.identity) < Tolerance
                && Quaternion.Angle(WaxShopController.BaseDisplayRotation(WaxModelCategory.Mat), Quaternion.identity) < Tolerance,
                "321 BaseDisplayRotation の既定回転が仕様と一致しません。");
        }

        private static void CheckSerializedYawField(WaxShopController controller, string fieldName,
            float expectedDefault, BindingFlags flags)
        {
            var field = typeof(WaxShopController).GetField(fieldName, flags);
            Require(field != null
                && field.FieldType == typeof(float)
                && Attribute.IsDefined(field, typeof(SerializeField), false),
                $"321 WaxShopController.{fieldName} が SerializeField の float として宣言されていません。");
            var tooltip = field.GetCustomAttribute<TooltipAttribute>(false);
            Require(tooltip != null && !string.IsNullOrEmpty(tooltip.tooltip),
                $"321 WaxShopController.{fieldName} に非空の Tooltip が付いていません。");
            float value = (float)field.GetValue(controller);
            Require(Mathf.Approximately(value, expectedDefault),
                $"321 WaxShopController.{fieldName} の初期値({value})が既定値({expectedDefault})と一致しません。");
        }

        private static IEnumerable<object> CheckToolRotationAndYawOffset()
        {
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                Task buildTask = WaxShopSceneBuilder.BuildAsync(preview, persistAssets: false);
                while (!buildTask.IsCompleted) yield return null;
                buildTask.GetAwaiter().GetResult();
                var room = preview.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                var furnaceShelf = room.Find(ToolShelves[0]);
                var spoonShelf = room.Find(ToolShelves[1]);
                var slot = ToolSlot(0);
                var limit = new Bounds(slot.Center, slot.Size + Vector3.one * (2 * Tolerance));

                // ヘラ全件と代表スプーンの水平寝かせ回転・回転後バウンズのフィット検証
                var spatulas = WaxModelCatalog.ByCategory(WaxModelCategory.Spatula)
                    .Where(e => WaxModelCatalog.HasModelFile(e.Number)).ToList();
                var sampleSpoon = WaxModelCatalog.ByCategory(WaxModelCategory.Spoon)
                    .FirstOrDefault(e => WaxModelCatalog.HasModelFile(e.Number));
                Require(spatulas.Count > 0 && sampleSpoon != null, "321 検証用のヘラまたはスプーン GLB が見つかりません。");
                var horizontalTargets = new List<WaxModelEntry>(spatulas) { sampleSpoon };
                foreach (var entry in horizontalTargets)
                {
                    Task<Transform> placeTask = controller.PlaceToolAsync(spoonShelf, entry, slot);
                    while (!placeTask.IsCompleted) yield return null;
                    var item = placeTask.GetAwaiter().GetResult();
                    Require(item != null, $"321 {entry.Number}番（{entry.Category}）の配置に失敗しました。");
                    try
                    {
                        var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, spoonShelf);
                        Require(bounds.size.z > bounds.size.y && bounds.size.z > bounds.size.x,
                            $"321 {entry.Number}番（{entry.Category}）の長い軸が水平になっていません。size={bounds.size}");
                        Require(limit.Contains(bounds.min) && limit.Contains(bounds.max)
                            && Mathf.Abs(bounds.min.y - slot.BottomY) < Tolerance,
                            $"321 {entry.Number}番（{entry.Category}）が回転後バウンズでスロットに収まっていません。");
                        Require(Quaternion.Angle(item.localRotation, WaxShopController.SpoonDisplayBaseRotation) < Tolerance,
                            $"321 {entry.Number}番（{entry.Category}）の回転が SpoonDisplayBaseRotation と一致しません。");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(item.gameObject);
                    }
                }

                // 炉ヨーオフセットの変更が配置回転とフィットに反映されることを確認
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                var furnaceField = typeof(WaxShopController).GetField("furnaceDisplayYawOffsetDegrees", flags);
                var spoonField = typeof(WaxShopController).GetField("spoonDisplayYawOffsetDegrees", flags);
                var sampleFurnace = WaxModelCatalog.ByCategory(WaxModelCategory.Furnace)
                    .FirstOrDefault(e => WaxModelCatalog.HasModelFile(e.Number));
                Require(furnaceField != null && spoonField != null && sampleFurnace != null,
                    "321 ヨーオフセット検証用のフィールドまたは炉 GLB が見つかりません。");

                Task<Transform> defaultFurnaceTask = controller.PlaceToolAsync(furnaceShelf, sampleFurnace, slot);
                while (!defaultFurnaceTask.IsCompleted) yield return null;
                var defaultFurnace = defaultFurnaceTask.GetAwaiter().GetResult();
                Require(defaultFurnace != null, $"321 炉 {sampleFurnace.Number}番の既定配置に失敗しました。");
                Transform rotatedFurnace = null;
                try
                {
                    furnaceField.SetValue(controller, 75f);
                    Task<Transform> rotatedFurnaceTask = controller.PlaceToolAsync(furnaceShelf, sampleFurnace, slot);
                    while (!rotatedFurnaceTask.IsCompleted) yield return null;
                    rotatedFurnace = rotatedFurnaceTask.GetAwaiter().GetResult();
                    Require(rotatedFurnace != null, $"321 炉 {sampleFurnace.Number}番の75°配置に失敗しました。");
                    var bounds = WaxLayoutMarkers.MeasureLocalBounds(rotatedFurnace, furnaceShelf);
                    Require(Mathf.Abs(Quaternion.Angle(defaultFurnace.localRotation, rotatedFurnace.localRotation) - 45f) < Tolerance
                        && Quaternion.Angle(rotatedFurnace.localRotation, Quaternion.Euler(0f, 75f, 0f)) < Tolerance,
                        $"321 炉のヨーオフセット変更（30°→75°）が配置回転に反映されていません。default={defaultFurnace.localRotation.eulerAngles}, rotated={rotatedFurnace.localRotation.eulerAngles}");
                    Require(limit.Contains(bounds.min) && limit.Contains(bounds.max)
                        && Mathf.Abs(bounds.min.y - slot.BottomY) < Tolerance,
                        $"321 炉のヨーオフセット変更（75°）後にスロットへ収まっていません。");
                }
                finally
                {
                    furnaceField.SetValue(controller, WaxShopController.DefaultFurnaceDisplayYawOffsetDegrees);
                    UnityEngine.Object.DestroyImmediate(defaultFurnace.gameObject);
                    if (rotatedFurnace != null) UnityEngine.Object.DestroyImmediate(rotatedFurnace.gameObject);
                }

                // スプーンの寝かせ回転とヨーオフセットが独立合成されることを確認
                try
                {
                    spoonField.SetValue(controller, 15f);
                    Require(Quaternion.Angle(
                            controller.ToolDisplayRotation(WaxModelCategory.Spoon),
                            Quaternion.Euler(0f, 15f, 0f) * WaxShopController.SpoonDisplayBaseRotation) < Tolerance
                        && Quaternion.Angle(
                            controller.ToolDisplayRotation(WaxModelCategory.Spatula),
                            WaxShopController.SpoonDisplayBaseRotation) < Tolerance,
                        "321 スプーンのヨーオフセットが寝かせ回転と独立合成されていません。");
                }
                finally
                {
                    spoonField.SetValue(controller, WaxShopController.DefaultSpoonDisplayYawOffsetDegrees);
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        private static IEnumerable<object> CheckStandCategoryPurity()
        {
            // 1. 全 WaxModelCategory（Head・Other 含む）× 全5台＋範囲外インデックスの担当判定
            foreach (WaxModelCategory cat in Enum.GetValues(typeof(WaxModelCategory)))
            {
                Require(!WaxShopController.BelongsOnShelf(-1, cat)
                    && !WaxShopController.BelongsOnShelf(ToolShelves.Length, cat),
                    $"321 範囲外インデックスで BelongsOnShelf({cat}) が true を返しました。");
                for (int i = 0; i < ToolShelves.Length; i++)
                {
                    bool expected = i switch
                    {
                        0 => cat == WaxModelCategory.Furnace,
                        1 => cat == WaxModelCategory.Spoon || cat == WaxModelCategory.Spatula,
                        2 => cat == WaxModelCategory.Handle,
                        3 => cat == WaxModelCategory.Mat,
                        MouldShelfIndex => cat == WaxModelCategory.Mould,
                        _ => false,
                    };
                    Require(WaxShopController.BelongsOnShelf(i, cat) == expected,
                        $"321 BelongsOnShelf({i}, {cat}) の判定が仕様と一致しません。");
                }
            }

            var pool = WaxModelCatalog.DisplayPool;
            var furnaces = pool.Where(e => e.Category == WaxModelCategory.Furnace && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();
            var spoons = pool.Where(e => e.Category == WaxModelCategory.Spoon && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();
            var spatulas = pool.Where(e => e.Category == WaxModelCategory.Spatula && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();
            var handles = pool.Where(e => e.Category == WaxModelCategory.Handle && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();
            var mats = pool.Where(e => e.Category == WaxModelCategory.Mat && !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)).ToList();
            var moulds = pool.Where(e => e.Category == WaxModelCategory.Mould).ToList();
            Require(furnaces.Count >= 12 && spoons.Count >= 4 && spatulas.Count >= 2
                && handles.Count >= 12 && mats.Count >= 5 && moulds.Any(e => e.Number == 18) && moulds.Any(e => e.Number == 27),
                "321 カテゴリ純粋性検証用のカタログ件数が不足しています。");

            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                Task buildTask = WaxShopSceneBuilder.BuildAsync(preview, persistAssets: false);
                while (!buildTask.IsCompleted) yield return null;
                buildTask.GetAwaiter().GetResult();
                var room = preview.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                var spare = room.Find(SpareStandName);
                var waxShelf = room.Find(WaxShelfName);

                // 2. 旧セーブ由来の混在 DailyLineups 浄化と全台のカテゴリ純粋性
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

                Task contaminatedTask = controller.PopulateAsync(contaminatedState);
                while (!contaminatedTask.IsCompleted) yield return null;
                contaminatedTask.GetAwaiter().GetResult();

                AssertDisplayedShelvesPure(room, spare, waxShelf, "旧混在セーブ浄化");
                for (int i = 0; i < ToolShelves.Length; i++)
                {
                    string key = WaxShopController.ShelfLineupKey(i);
                    var record = contaminatedState.RandomShopState.DailyLineups
                        .SingleOrDefault(r => r.DayIndex == day && r.CategoryId == key);
                    int expectedCount = i == MouldShelfIndex ? 1 : ToolsPerShelf;
                    Require(record != null && record.ItemIds.Count == expectedCount
                        && record.ItemIds.Distinct(StringComparer.Ordinal).Count() == expectedCount
                        && record.ItemIds.All(id => int.TryParse(id, out int num)
                            && !WaxShopCatalog.IsDefaultOwnedToolNumber(num)
                            && WaxModelCatalog.Find(num) is WaxModelEntry entry
                            && WaxShopController.BelongsOnShelf(i, entry.Category)),
                        $"321 旧混在セーブ浄化後の DailyLineups[{key}] が担当カテゴリのみで再保存されていません。");
                }

                // 3. 枠超過レコード（ハンドル12件）の切り詰め＆他台非溢れ・再配置クリア冪等性
                var overflowState = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
                overflowState.RandomShopState.DailyLineups.Add(new WaxDailyLineupRecord
                {
                    CategoryId = WaxShopController.ShelfLineupKey(2),
                    DayIndex = WaxGameClock.DayIndex(overflowState),
                    ItemIds = handles.Take(12).Select(e => e.Number.ToString("D3")).ToList(),
                });

                Task overflowTask = controller.PopulateAsync(overflowState);
                while (!overflowTask.IsCompleted) yield return null;
                overflowTask.GetAwaiter().GetResult();

                AssertDisplayedShelvesPure(room, spare, waxShelf, "枠超過切り詰め");

                // 4. 在庫不足・0件時の空枠維持＆他カテゴリ非流用（ToolsForShelf）
                var shortPool = new List<WaxModelEntry>();
                shortPool.AddRange(furnaces.Take(12));
                shortPool.Add(spoons[0]);
                shortPool.Add(spatulas[0]);
                shortPool.AddRange(handles.Take(2));
                shortPool.AddRange(moulds);
                var shortState = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
                int[] expectedShortCounts = { ToolsPerShelf, 2, 2, 0, 1 };
                for (int i = 0; i < ToolShelves.Length; i++)
                {
                    var selected = WaxShopController.ToolsForShelf(shortState, i, shortPool).ToList();
                    Require(selected.Count == expectedShortCounts[i]
                        && selected.Select(e => e.Number).Distinct().Count() == selected.Count
                        && selected.All(e => !WaxShopCatalog.IsDefaultOwnedToolNumber(e.Number)
                            && WaxShopController.BelongsOnShelf(i, e.Category)),
                        $"321 在庫不足/超過プールでの ToolsForShelf({i}) が不正です。count={selected.Count}");
                    if (i == MouldShelfIndex)
                        Require(selected.Count == 1 && selected[0].Number == 18,
                            "321 型プールの検証で18番のみが返されていません。");
                }

                // 5. 直接配置 PlaceToolAsync の担当外カテゴリ・予備台拒否
                var handleShelf = room.Find(ToolShelves[2]);
                var matShelf = room.Find(ToolShelves[3]);
                int handleCountBefore = handleShelf.childCount;
                int matCountBefore = matShelf.childCount;
                int spareCountBefore = spare.childCount;
                var slot = ToolSlot(0);

                Task<Transform> matOnHandleTask = controller.PlaceToolAsync(handleShelf, mats[0], slot);
                while (!matOnHandleTask.IsCompleted) yield return null;
                Require(matOnHandleTask.GetAwaiter().GetResult() == null && handleShelf.childCount == handleCountBefore,
                    "321 ハンドル台へのマット直接配置が拒否されませんでした。");

                Task<Transform> handleOnMatTask = controller.PlaceToolAsync(matShelf, handles[0], slot);
                while (!handleOnMatTask.IsCompleted) yield return null;
                Require(handleOnMatTask.GetAwaiter().GetResult() == null && matShelf.childCount == matCountBefore,
                    "321 マット台へのハンドル直接配置が拒否されませんでした。");

                Task<Transform> handleOnSpareTask = controller.PlaceToolAsync(spare, handles[0], slot);
                while (!handleOnSpareTask.IsCompleted) yield return null;
                Require(handleOnSpareTask.GetAwaiter().GetResult() == null && spare.childCount == spareCountBefore,
                    "321 予備台への道具直接配置が拒否されませんでした。");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        private static void AssertDisplayedShelvesPure(Transform room, Transform spare, Transform waxShelf, string label)
        {
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                var shelf = room.Find(ToolShelves[i]);
                var seen = new HashSet<int>();
                foreach (Transform child in shelf)
                {
                    if (IsToolTierName(child.name)) continue;
                    Require(int.TryParse(child.name, out int number),
                        $"321 [{label}] {shelf.name} に数値ID以外の子 {child.name} が配置されています。");
                    var entry = WaxModelCatalog.Find(number);
                    Require(entry != null
                        && WaxModelCatalog.IsInDisplayPool(number)
                        && !WaxShopCatalog.IsDefaultOwnedToolNumber(number)
                        && WaxShopController.BelongsOnShelf(i, entry.Category)
                        && seen.Add(number),
                        $"321 [{label}] {shelf.name} に担当外または不正な道具 {number}（{entry?.Category}）が混入しています。");
                }
                int expectedCount = i == MouldShelfIndex ? 1 : ToolsPerShelf;
                Require(seen.Count <= ToolsPerShelf && seen.Count == expectedCount
                    && shelf.childCount == ToolTierCount + expectedCount,
                    $"321 [{label}] {shelf.name} の配置件数が不正です: {seen.Count}");
                if (i == MouldShelfIndex)
                    Require(shelf.Find("018") != null && shelf.Find("027") == null,
                        $"321 [{label}] 型台が18番のみ（27番除外）になっていません。");
            }
            Require(spare.childCount == ToolTierCount,
                $"321 [{label}] 予備台に商品が溢れています。childCount={spare.childCount}");
            Require(waxShelf.childCount == WaxTierCount + WaxShopCatalog.Colours.Count,
                $"321 [{label}] ワックス棚の子数が不正です。childCount={waxShelf.childCount}");
            foreach (Transform child in waxShelf)
            {
                if (IsWaxTierName(child.name)) continue;
                Require(WaxShopCatalog.Find(child.name) != null,
                    $"321 [{label}] ワックス棚にワックスSKU以外 {child.name} が混入しています。");
            }
        }
    }
}
#endif
