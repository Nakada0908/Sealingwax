#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal static class WaxShopSceneBuilder
    {
        internal const string ScenePath = "Assets/_Sealingwax/Scenes/Shop.unity";
        internal const string WaxMaterialsFolder = "Assets/WaxFluidPrototype/ShopMaterials";
        internal const string InspectionBackdropMaterialPath = WaxMaterialsFolder + "/ShopInspection_Backdrop.mat";
        internal const string WaxBagMaterialPath = WaxMaterialsFolder + "/ShopWax_Bag.mat";
        private const string Materials = "Assets/WaxFluidPrototype/LayoutMarkers/";

        internal static string WaxMaterialPath(string colourId) => $"{WaxMaterialsFolder}/ShopWax_{colourId}.mat";

        [MenuItem("シーリングワックス/レイアウト/ショップを再生成")]
        private static void Rebuild()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Build(scene);
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Shop シーンを保存できません。");

            EditorBuildSettings.scenes = EditorBuildSettings.scenes
                .Where(item => item.path != ScenePath)
                .Append(new EditorBuildSettingsScene(ScenePath, true)).ToArray();
        }

        internal static void Build(Scene scene)
        {
            var floor = AssetDatabase.LoadAssetAtPath<Material>(Materials + "LayoutReference_Floor.mat");
            var wood = AssetDatabase.LoadAssetAtPath<Material>(Materials + "LayoutReference_Desk.mat");
            var root = new GameObject("Shop");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.AddComponent<WaxShopController>();
            var room = root.transform;
            Box(room, "床", new(0f, -WallThickness / 2, 0f), new(RoomWidth, WallThickness, RoomDepth), floor);
            float y = RoomHeight / 2;
            float x = (RoomWidth + WallThickness) / 2;
            float z = (RoomDepth + WallThickness) / 2;
            Vector3 side = new(WallThickness, RoomHeight, RoomDepth);
            Vector3 end = new(RoomWidth + 2 * WallThickness, RoomHeight, WallThickness);
            Box(room, "左壁", new(-x, y, 0f), side, floor);
            Box(room, "右壁", new(x, y, 0f), side, floor);
            Box(room, "奥壁", new(0f, y, z), end, floor);
            Box(room, "入口側壁", new(0f, y, -z), end, floor);

            for (int i = 0; i < Counters.Length; i++)
                Box(room, Counters[i], CounterCenter(i), CounterSize, wood);
            for (int i = 0; i < ToolShelves.Length; i++)
                ToolStand(room, ToolShelves[i], i, wood);
            WaxShelf(room, wood);

            var table = Child(room, TableName, new(0f, 0f, TableZ));
            Box(table, "台", Vector3.up * (TableHeight / 2), TableSize, wood);
            var camera = Child(room, CameraName, new(0f, WaxFirstPersonInteractions.EyeHeightFromFloorMm, SpawnZ));
            camera.gameObject.tag = "MainCamera";
            camera.localRotation = Quaternion.Euler(InitialPitch, 0f, 0f);
            var view = camera.gameObject.AddComponent<Camera>();
            view.nearClipPlane = WaxFirstPersonInteractions.FirstPersonNearClipMm;
            view.farClipPlane = WaxFirstPersonInteractions.FirstPersonFarClipMm;
            view.fieldOfView = WaxFirstPersonInteractions.FirstPersonFovDegrees;
            var light = Child(room, "店内照明", Vector3.zero);
            light.localRotation = Quaternion.Euler(55f, -30f, 0f);
            var source = light.gameObject.AddComponent<Light>();
            source.type = LightType.Directional;
            source.intensity = 1.2f;
            InspectionStage(room, floor, wood);
        }

        private static void InspectionStage(Transform room, Material floor, Material wood)
        {
            var stage = Child(room, InspectionStageName, InspectionStageOrigin);
            var backdrop = GetOrCreateBackdropMaterial(floor);
            Box(stage, InspectionBackboardName, InspectionBackboardCenter, InspectionBackboardSize, backdrop);

            var pedestal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pedestal.name = InspectionPedestalName;
            pedestal.transform.SetParent(stage, false);
            pedestal.transform.localPosition = InspectionPedestalCenter;
            pedestal.transform.localScale = InspectionPedestalScale;
            pedestal.GetComponent<Renderer>().sharedMaterial = wood;
            UnityEngine.Object.DestroyImmediate(pedestal.GetComponent<Collider>());

            var spot = Child(stage, InspectionSpotlightName, InspectionSpotlightLocalPosition);
            spot.localRotation = InspectionSpotlightLocalRotation;
            var light = spot.gameObject.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = InspectionSpotlightColor;
            light.intensity = InspectionSpotlightIntensity;
            light.range = InspectionSpotlightRangeMm;
            light.spotAngle = InspectionSpotlightAngle;
            light.innerSpotAngle = InspectionSpotlightInnerAngle;
        }

        private static Material GetOrCreateBackdropMaterial(Material template)
        {
            EnsureFolder(WaxMaterialsFolder);
            var existing = AssetDatabase.LoadAssetAtPath<Material>(InspectionBackdropMaterialPath);
            if (existing != null)
            {
                bool dirty = false;
                if (existing.HasProperty("_BaseColor") && existing.GetColor("_BaseColor") != InspectionBackdropColor)
                {
                    existing.SetColor("_BaseColor", InspectionBackdropColor);
                    dirty = true;
                }
                if (existing.HasProperty("_Color") && existing.GetColor("_Color") != InspectionBackdropColor)
                {
                    existing.SetColor("_Color", InspectionBackdropColor);
                    dirty = true;
                }
                if (existing.HasProperty("_Smoothness")
                    && !Mathf.Approximately(existing.GetFloat("_Smoothness"), InspectionBackdropSmoothness))
                {
                    existing.SetFloat("_Smoothness", InspectionBackdropSmoothness);
                    dirty = true;
                }
                if (dirty) EditorUtility.SetDirty(existing);
                return existing;
            }

            var created = template != null
                ? new Material(template)
                : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            created.name = "ShopInspection_Backdrop";
            if (created.HasProperty("_BaseColor")) created.SetColor("_BaseColor", InspectionBackdropColor);
            if (created.HasProperty("_Color")) created.SetColor("_Color", InspectionBackdropColor);
            if (created.HasProperty("_Smoothness")) created.SetFloat("_Smoothness", InspectionBackdropSmoothness);
            AssetDatabase.CreateAsset(created, InspectionBackdropMaterialPath);
            return created;
        }

        private static void ToolStand(Transform room, string name, int index, Material wood)
        {
            var stand = Child(room, name, ToolStandOrigin(index));
            for (int tier = 0; tier < ToolTierCount; tier++)
                Box(stand, $"段{tier}", ToolTierBoxCenter(tier), ToolTierBoxSize(tier), wood);
        }

        private static void WaxShelf(Transform room, Material wood)
        {
            var shelf = Child(room, WaxShelfName, WaxShelfOrigin);
            for (int tier = 0; tier < WaxTierCount; tier++)
                Box(shelf, $"段{tier}", WaxTierBoxCenter(tier), WaxTierBoxSize(tier), wood);

            var bagMaterial = GetOrCreateBagMaterial(wood);
            var colours = WaxShopCatalog.Colours;
            for (int i = 0; i < colours.Count; i++)
            {
                var sku = colours[i];
                var waxMaterial = GetOrCreateWaxMaterial(sku, wood);
                var slot = WaxShelfSlot(i);
                BuildWaxBagPlaceholder(shelf, sku.ColourId, slot.BottomCenter, WaxShelfBagRotation, bagMaterial, waxMaterial);
            }
        }

        // 単一の仮袋ビルダー（実モデル GLB 到着時はこのメソッド内を差し替える）。
        // ルート名に SKU の ColourId を保持し、検査ビュー（339）の対象解決を維持する。
        internal static Transform BuildWaxBagPlaceholder(
            Transform parent,
            string colourId,
            Vector3 bottomCenter,
            Quaternion rotation,
            Material bagMaterial,
            Material waxMaterial)
        {
            var bag = Child(parent, colourId, bottomCenter);
            bag.localRotation = rotation;

            // 袋本体（角の丸い袋状、無彩色クラフト／クリーム系マテリアル）。
            Box(bag, WaxBagBodyCenterName, new(0f, 80f, 0f), new(90f, 160f, 80f), bagMaterial);
            Cylinder(bag, WaxBagBodyLeftName, new(-45f, 80f, 0f), new(80f, 80f, 80f), bagMaterial);
            Cylinder(bag, WaxBagBodyRightName, new(45f, 80f, 0f), new(80f, 80f, 80f), bagMaterial);
            Box(bag, WaxBagMouthBackName, new(0f, 185f, 26f), new(146f, 50f, 14f), bagMaterial);

            // 前面の色ラベル板（SKU 色マテリアル）。
            Box(bag, WaxBagLabelName, new(0f, 48f, -42f), new(96f, 38f, 6f), waxMaterial);

            // 中身の八角形ワックス粒（4直方体を45°刻みで重ねた八角柱、SKU 色マテリアル）。
            float slabWidth = WaxBagBeadDiameter * (Mathf.Sqrt(2f) - 1f);
            for (int k = 0; k < WaxBagBeadPlacements.Length; k++)
            {
                var placement = WaxBagBeadPlacements[k];
                var bead = Child(bag, $"{WaxBagBeadPrefix}{k}", placement.Position);
                bead.localRotation = Quaternion.Euler(placement.EulerDegrees);
                for (int s = 0; s < WaxBagOctagonSlabCount; s++)
                {
                    var slab = Box(
                        bead,
                        $"{WaxBagOctagonSlabPrefix}{s}",
                        Vector3.zero,
                        new(slabWidth, WaxBagBeadThickness * (1f - WaxBagOctagonSlabHeightStep * s), WaxBagBeadDiameter),
                        waxMaterial);
                    slab.localRotation = Quaternion.Euler(0f, 45f * s, 0f);
                }
            }

            return bag;
        }

        private static Material GetOrCreateBagMaterial(Material template)
        {
            EnsureFolder(WaxMaterialsFolder);
            var existing = AssetDatabase.LoadAssetAtPath<Material>(WaxBagMaterialPath);
            if (existing != null)
            {
                bool dirty = false;
                if (existing.HasProperty("_BaseColor") && existing.GetColor("_BaseColor") != WaxBagColor)
                {
                    existing.SetColor("_BaseColor", WaxBagColor);
                    dirty = true;
                }
                if (existing.HasProperty("_Color") && existing.GetColor("_Color") != WaxBagColor)
                {
                    existing.SetColor("_Color", WaxBagColor);
                    dirty = true;
                }
                if (existing.HasProperty("_Smoothness")
                    && !Mathf.Approximately(existing.GetFloat("_Smoothness"), WaxBagSmoothness))
                {
                    existing.SetFloat("_Smoothness", WaxBagSmoothness);
                    dirty = true;
                }
                if (dirty) EditorUtility.SetDirty(existing);
                return existing;
            }

            var created = template != null
                ? new Material(template)
                : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            created.name = "ShopWax_Bag";
            if (created.HasProperty("_BaseColor")) created.SetColor("_BaseColor", WaxBagColor);
            if (created.HasProperty("_Color")) created.SetColor("_Color", WaxBagColor);
            if (created.HasProperty("_Smoothness")) created.SetFloat("_Smoothness", WaxBagSmoothness);
            AssetDatabase.CreateAsset(created, WaxBagMaterialPath);
            return created;
        }

        private static Material GetOrCreateWaxMaterial(WaxShopCatalog.Sku sku, Material template)
        {
            EnsureFolder(WaxMaterialsFolder);
            string path = WaxMaterialPath(sku.ColourId);
            Color color = WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb;
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                if (existing.HasProperty("_BaseColor") && existing.GetColor("_BaseColor") != color)
                {
                    existing.SetColor("_BaseColor", color);
                    if (existing.HasProperty("_Color")) existing.SetColor("_Color", color);
                    EditorUtility.SetDirty(existing);
                }
                return existing;
            }

            var created = template != null
                ? new Material(template)
                : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            created.name = $"ShopWax_{sku.ColourId}";
            if (created.HasProperty("_BaseColor")) created.SetColor("_BaseColor", color);
            if (created.HasProperty("_Color")) created.SetColor("_Color", color);
            AssetDatabase.CreateAsset(created, path);
            return created;
        }

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath)) return;
            string[] parts = folderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static Transform Child(Transform parent, string name, Vector3 position)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = position;
            return child;
        }

        private static Transform Box(Transform parent, string name, Vector3 center, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = center;
            box.transform.localScale = size;
            box.GetComponent<Renderer>().sharedMaterial = material;
            UnityEngine.Object.DestroyImmediate(box.GetComponent<Collider>());
            return box.transform;
        }

        private static Transform Cylinder(Transform parent, string name, Vector3 center, Vector3 size, Material material)
        {
            var cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cylinder.name = name;
            cylinder.transform.SetParent(parent, false);
            cylinder.transform.localPosition = center;
            cylinder.transform.localScale = size;
            cylinder.GetComponent<Renderer>().sharedMaterial = material;
            UnityEngine.Object.DestroyImmediate(cylinder.GetComponent<Collider>());
            return cylinder.transform;
        }
    }
}
#endif
