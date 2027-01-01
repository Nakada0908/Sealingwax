#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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
                onJudgmentLine?.Invoke("PASS 321 Shop・BuildSettings・部屋・カウンター2台・ひな壇3台・ワックス壁（事前生成）・平台・検査ステージ");
                CheckMovementSpeedSettings(room.GetComponent<WaxShopController>());
                onJudgmentLine?.Invoke("PASS 321 ショップ移動速度の既定値（ダッシュ > 歩行 > 共用1200）・SerializeField宣言・初期値一致");
                yield return null;

                if (reportProgress?.Invoke("GLB 陳列プール", 0.3f) == true) yield break;
                var expected = WaxModelCatalog.All.Select(entry => entry.Number);
                var pool = WaxModelCatalog.DisplayPool;
                Require(pool.Select(entry => entry.Number).OrderBy(n => n).SequenceEqual(expected.OrderBy(n => n)),
                    "321 GLB 陳列プールがカタログ全件と一致しません。");
                foreach (var entry in pool)
                {
                    int number = entry.Number;
                    var prefab = WaxModelCatalog.LoadModel(number);
                    Require(WaxModelCatalog.IsInDisplayPool(number)
                        && AssetDatabase.GetAssetPath(prefab) == $"Assets/WaxFluidPrototype/Resources/ModelCatalog/Models/{number}.glb"
                        && prefab.GetComponentInChildren<MeshFilter>() != null, $"321 {number}番の GLB が無効です。");
                }
                Require(!WaxModelCatalog.IsInDisplayPool(27),
                    "321 カタログに無い番号がプールに入っています。");
                onJudgmentLine?.Invoke($"PASS 321 カタログ全{pool.Count}件の GLB・欠番27の除外");
                yield return null;

                if (reportProgress?.Invoke("日替わり品出し", 0.6f) == true) yield break;
                var first = CheckStock(room);
                var repeated = EditorSceneManager.NewPreviewScene();
                try
                {
                    WaxShopSceneBuilder.Build(repeated);
                    var rebuilt = repeated.GetRootGameObjects().Single().transform;
                    CheckLayout(rebuilt);
                    CheckMovementSpeedSettings(rebuilt.GetComponent<WaxShopController>());
                    var second = CheckStock(rebuilt);
                    Require(first.SequenceEqual(second), "321 同日の陳列が一致しません。");
                }
                finally
                {
                    EditorSceneManager.ClosePreviewScene(repeated);
                }
                onJudgmentLine?.Invoke("PASS 321 同日再現・カテゴリ別の道具とひな壇スロット内収まり・全SKU事前生成ワックス壁・平台にワックスのみ3×2");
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
            Require(room.childCount == 5 + Counters.Length + ToolShelves.Length + 1 + 1 + 2 + 1, "321 部屋の構成数が不正です。");
            CheckBounds(room, "床", new(0f, -WallThickness / 2, 0f), new(RoomWidth, WallThickness, RoomDepth));
            var left = BoundsOf(room, "左壁");
            var right = BoundsOf(room, "右壁");
            var back = BoundsOf(room, "奥壁");
            var front = BoundsOf(room, "入口側壁");
            Require(Mathf.Abs(right.min.x - left.max.x - RoomWidth) < Tolerance
                && Mathf.Abs(back.min.z - front.max.z - RoomDepth) < Tolerance
                && new[] { left, right, back, front }.All(wall => Mathf.Abs(wall.size.y - RoomHeight) < Tolerance),
                "321 壁の内法が不正です。");
            for (int i = 0; i < Counters.Length; i++)
                CheckBounds(room, Counters[i], CounterCenter(i), CounterSize);

            Require(ToolsPerShelf == ToolTierCount * ToolSlotsPerTier, "321 ひな壇のスロット総数定義が不正です。");
            for (int s = 0; s < ToolsPerShelf; s++)
            {
                int tier = s / ToolSlotsPerTier;
                Require(Mathf.Abs(ToolSlot(s).BottomY - ToolTierHeight(tier)) < Tolerance,
                    $"321 ひな壇スロット {s} の高さが段 {tier} の上面と一致しません。");
            }
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                var stand = room.Find(ToolShelves[i]);
                Require(stand != null && stand.childCount == ToolTierCount,
                    $"321 ひな壇 {ToolShelves[i]} の構成数（段数）が不正です。");
                for (int tier = 0; tier < ToolTierCount; tier++)
                    CheckBounds(stand, $"段{tier}", ToolTierBoxCenter(tier), ToolTierBoxSize(tier));
                CheckBounds(room, ToolShelves[i], ToolStandOrigin(i) + Vector3.up * (ToolStandHeight / 2f), ToolStandSize);
            }

            var waxWall = room.Find(WaxWallName);
            Require(waxWall != null && Vector3.Distance(waxWall.localPosition, WaxWallOrigin) < Tolerance,
                "321 ワックス壁が存在しないか位置が不正です。");
            CheckBounds(waxWall, WaxWallBackboardName, WaxWallBackboardCenter, WaxWallBackboardSize);
            var colours = WaxShopCatalog.Colours;
            Require(waxWall.childCount == 1 + colours.Count
                && WaxWallRows(colours.Count) * WaxWallColumns >= colours.Count
                && (WaxWallRows(colours.Count) - 1) * WaxWallColumns < colours.Count,
                "321 ワックス壁の子オブジェクト数または格子行数が不正です。");
            for (int i = 0; i < colours.Count; i++)
            {
                var sku = colours[i];
                var packet = waxWall.Find(sku.ColourId);
                Require(packet != null
                    && Vector3.Distance(packet.localPosition, WaxWallSlot(i, colours.Count)) < Tolerance
                    && Quaternion.Angle(packet.localRotation, WaxWallPacketRotation) < Tolerance,
                    $"321 ワックス壁の {sku.ColourId} の配置が不正です。");
                var filter = packet.GetComponent<MeshFilter>();
                var renderer = packet.GetComponent<Renderer>();
                var expectedColor = WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb;
                var expectedMatPath = WaxShopSceneBuilder.WaxMaterialPath(sku.ColourId);
                Require(filter != null && filter.sharedMesh != null
                    && renderer != null && renderer.sharedMaterial != null
                    && AssetDatabase.GetAssetPath(renderer.sharedMaterial) == expectedMatPath
                    && renderer.sharedMaterial.HasProperty("_BaseColor")
                    && Vector4.Distance(renderer.sharedMaterial.GetColor("_BaseColor"), expectedColor) < 0.001f,
                    $"321 ワックス壁の {sku.ColourId} のメッシュまたは焼き込みマテリアルが不正です。");
            }

            CheckBounds(room, TableName, new(0f, TableHeight / 2, TableZ), TableSize);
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

        private static List<string> CheckStock(Transform room)
        {
            var state = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
            var controller = room.GetComponent<WaxShopController>();
            var waxWall = room.Find(WaxWallName);
            var expectedColours = WaxShopCatalog.Colours;
            var preBakedPackets = expectedColours.ToDictionary(sku => sku.ColourId, sku => waxWall.Find(sku.ColourId));
            controller.Populate(state);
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
                    var box = ToolSlot(slot++);
                    var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, shelf);
                    var limit = new Bounds(box.Center, box.Size + Vector3.one * (2 * Tolerance));
                    Require(limit.Contains(bounds.min) && limit.Contains(bounds.max)
                        && Mathf.Abs(bounds.min.y - box.BottomY) < Tolerance,
                        $"321 {number}番がひな壇のスロットに収まっていません。");
                    lineup.Add(item.name);
                }
                Require(shelf.childCount == ToolTierCount + ToolsPerShelf,
                    $"321 {shelf.name} の構成数が不正です。");
                Require(slot == ToolsPerShelf, $"321 {shelf.name} の点数が不正です。");
            }

            Require(waxWall.childCount == 1 + expectedColours.Count
                && expectedColours.All(sku => ReferenceEquals(waxWall.Find(sku.ColourId), preBakedPackets[sku.ColourId]))
                && controller.DisplayedColourIds.OrderBy(id => id)
                    .SequenceEqual(expectedColours.Select(sku => sku.ColourId).OrderBy(id => id)),
                "321 ワックス壁の事前生成インスタンス維持または購入可能リスト一致が不正です。");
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
            return lineup;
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
    }
}
#endif
