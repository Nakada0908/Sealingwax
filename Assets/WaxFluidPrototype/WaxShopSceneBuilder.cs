#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GLTFast;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal static class WaxShopSceneBuilder
    {
        internal const string ScenePath = "Assets/_Sealingwax/Scenes/Shop.unity";
        internal const string WaxMaterialsFolder = "Assets/WaxFluidPrototype/ShopMaterials";
        /// <summary>袋の底面と棚上面の重なりによるチラつき（Zファイティング）防止の浮かせ量（m）。</summary>
        internal const float WaxBagGroundClearance = 0.0001f;
        internal const string WaxBagMeshesFolder = WaxMaterialsFolder + "/WaxBag496";
        internal const string WaxBagPaperLabelTexturePath = WaxBagMeshesFolder + "/PaperLabel.png";
        internal const string InspectionBackdropMaterialPath = WaxMaterialsFolder + "/ShopInspection_Backdrop.mat";
        private const string Materials = "Assets/WaxFluidPrototype/LayoutMarkers/";

        // Application.streamingAssetsPath は静的初期化子から参照せず、呼び出し時に解決する。
        internal static string WaxBagPropFilePath => Path.Combine(Application.streamingAssetsPath, "ShopProps", "wax_bag.glb");
        internal static string WaxFillMaterialPath(string colourId) => $"{WaxMaterialsFolder}/ShopWaxFill_{colourId}.mat";
        internal static string WaxBagMeshAssetPath(string partName) => $"{WaxBagMeshesFolder}/{partName}.asset";
        internal static string WaxBagSharedMaterialPath(string materialName) => $"{WaxBagMeshesFolder}/{materialName}.mat";

        internal sealed class WaxBagBakedAssets
        {
            internal readonly Dictionary<string, Mesh> Meshes;
            internal readonly Dictionary<string, Material> SharedMaterials;
            internal readonly float FillMetallic;
            internal readonly float FillSmoothness;

            internal WaxBagBakedAssets(
                Dictionary<string, Mesh> meshes,
                Dictionary<string, Material> sharedMaterials,
                float fillMetallic,
                float fillSmoothness)
            {
                Meshes = meshes;
                SharedMaterials = sharedMaterials;
                FillMetallic = fillMetallic;
                FillSmoothness = fillSmoothness;
            }
        }

        [MenuItem("シーリングワックス/レイアウト/ショップを再生成")]
        private static async void Rebuild()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            try
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                await BuildAsync(scene, persistAssets: true);
                AssetDatabase.SaveAssets();
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                    throw new InvalidOperationException("Shop シーンを保存できません。");

                EditorBuildSettings.scenes = EditorBuildSettings.scenes
                    .Where(item => item.path != ScenePath)
                    .Append(new EditorBuildSettingsScene(ScenePath, true)).ToArray();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
        }

        internal static async Task BuildAsync(Scene scene, bool persistAssets = false)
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

            await BuildFurnitureAsync(scene, room, wood, persistAssets);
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

        private static async Task BuildFurnitureAsync(Scene scene, Transform room, Material wood, bool persistAssets)
        {
            for (int i = 0; i < Counters.Length; i++)
                Counter(room, Counters[i], CounterOrigin(i), CounterSize(i), wood);
            for (int i = 0; i < ToolShelves.Length; i++)
                ToolStand(room, ToolShelves[i], ToolStandOrigin(i), wood);
            await WaxShelfAsync(scene, room, wood, persistAssets);

            var table = Child(room, TableName, new(0f, 0f, TableZ));
            Box(table, "台", Vector3.up * (TableHeight / 2), TableSize, wood);
        }

        private static Transform Counter(Transform room, string name, Vector3 origin, Vector3 size, Material wood)
        {
            var counter = Child(room, name, origin);
            Box(counter, CounterFallbackName, Vector3.up * (size.y / 2f), size, wood);
            return counter;
        }

        private static Transform ToolStand(Transform room, string name, Vector3 origin, Material wood)
        {
            var stand = Child(room, name, origin);
            for (int tier = 0; tier < ToolTierCount; tier++)
                Box(stand, $"段{tier}", ToolTierBoxCenter(tier), ToolTierBoxSize(tier), wood);
            return stand;
        }

        private static async Task WaxShelfAsync(Scene scene, Transform room, Material wood, bool persistAssets)
        {
            var shelf = Child(room, WaxShelfName, WaxShelfOrigin);
            for (int tier = 0; tier < WaxTierCount; tier++)
                Box(shelf, $"段{tier}", WaxTierBoxCenter(tier), WaxTierBoxSize(tier), wood);

            var assets = await LoadAndPrepareWaxBagAssetsAsync(scene, wood, persistAssets);
            for (int i = 0; i < WaxShelfSlots; i++)
            {
                var sku = WaxShopCatalog.Find(WaxShelfSlotColourId(i));
                if (sku == null) continue;
                var waxFillMaterial = GetOrCreateWaxFillMaterial(sku, wood, assets.FillMetallic, assets.FillSmoothness, persistAssets);
                var slot = WaxShelfSlot(i);
                BuildWaxBag(shelf, sku.ColourId, slot, WaxShelfBagRotation, assets, waxFillMaterial);
            }
        }

        // 496 実モデル GLB（StreamingAssets/ShopProps/wax_bag.glb）を glTFast で読み込み、
        // 5メッシュ・ラベルテクスチャ・4共用マテリアルを永続化／再利用する。
        internal static async Task<WaxBagBakedAssets> LoadAndPrepareWaxBagAssetsAsync(
            Scene targetScene,
            Material template,
            bool persistAssets)
        {
            string glbPath = WaxBagPropFilePath;
            if (!File.Exists(glbPath))
                throw new FileNotFoundException($"ワックス袋 GLB が見つかりません: {glbPath}", glbPath);

            byte[] bytes = File.ReadAllBytes(glbPath);
            if (bytes.Length == 0)
                throw new InvalidDataException($"ワックス袋 GLB が空です: {glbPath}");

            GltfImport gltf = null;
            GameObject templateRoot = null;
            try
            {
                // EditMode では DontDestroyOnLoad の既定 DeferAgent が停止し得るため UninterruptedDeferAgent を使う。
                IDeferAgent deferAgent = Application.isPlaying ? null : new UninterruptedDeferAgent();
                gltf = new GltfImport(deferAgent: deferAgent);
                bool loaded = await gltf.LoadGltfBinary(bytes, new Uri(Path.GetFullPath(glbPath)));
                if (!loaded || !gltf.LoadingDone)
                    throw new InvalidOperationException($"ワックス袋 GLB の glTFast 読み込みに失敗しました: {glbPath}");

                templateRoot = new GameObject("WaxBag496Template");
                SceneManager.MoveGameObjectToScene(templateRoot, targetScene);
                bool instantiated = await gltf.InstantiateMainSceneAsync(templateRoot.transform);
                if (!instantiated)
                    throw new InvalidOperationException($"ワックス袋 GLB のシーン生成に失敗しました: {glbPath}");

                var sourceFilters = new Dictionary<string, MeshFilter>(WaxBagPartNames.Length);
                var sourceRenderers = new Dictionary<string, Renderer>(WaxBagPartNames.Length);
                var filters = templateRoot.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < filters.Length; i++)
                {
                    var filter = filters[i];
                    if (filter == null || filter.sharedMesh == null) continue;
                    var renderer = filter.GetComponent<Renderer>();
                    if (renderer == null) continue;
                    sourceFilters[filter.gameObject.name] = filter;
                    sourceRenderers[filter.gameObject.name] = renderer;
                }

                for (int i = 0; i < WaxBagPartNames.Length; i++)
                {
                    string partName = WaxBagPartNames[i];
                    if (!sourceFilters.ContainsKey(partName))
                        throw new InvalidOperationException($"ワックス袋496に必須部位 {partName} がありません。");
                }

                var fillSourceMat = sourceRenderers[WaxBagWaxBeadsName].sharedMaterial;
                if (fillSourceMat == null || !string.Equals(fillSourceMat.name, WaxBagFillMaterialName, StringComparison.Ordinal))
                    throw new InvalidOperationException($"ワックス袋496の {WaxBagWaxBeadsName} マテリアルが {WaxBagFillMaterialName} ではありません: {fillSourceMat?.name}");

                float fillMetallic = ReadGltfMetallic(fillSourceMat, 0.005f);
                float fillSmoothness = ReadGltfSmoothness(fillSourceMat, 0.665f);

                if (persistAssets) EnsureFolder(WaxBagMeshesFolder);

                var meshes = new Dictionary<string, Mesh>(WaxBagPartNames.Length);
                for (int i = 0; i < WaxBagPartNames.Length; i++)
                {
                    string partName = WaxBagPartNames[i];
                    meshes[partName] = GetOrCreateMeshAsset(partName, sourceFilters[partName].sharedMesh, persistAssets);
                }

                var sharedMaterials = new Dictionary<string, Material>(WaxBagSharedParts.Length);
                for (int i = 0; i < WaxBagSharedParts.Length; i++)
                {
                    var spec = WaxBagSharedParts[i];
                    var srcMat = sourceRenderers[spec.PartName].sharedMaterial;
                    Texture2D baseMap = spec.PartName == WaxBagPaperLabelName
                        ? GetOrCreatePaperLabelTexture(ReadGltfBaseMap(srcMat), persistAssets)
                        : null;
                    sharedMaterials[spec.PartName] = GetOrCreateSharedMaterial(spec.MaterialName, srcMat, template, baseMap, persistAssets);
                }

                return new WaxBagBakedAssets(meshes, sharedMaterials, fillMetallic, fillSmoothness);
            }
            finally
            {
                if (templateRoot != null) UnityEngine.Object.DestroyImmediate(templateRoot);
                gltf?.Dispose();
            }
        }

        // 単一のワックス袋ビルダー（345 の仮袋から 496 実モデルへ差し替え）。
        // ルート名に SKU の ColourId を保持し、検査ビュー（339）の対象解決を維持する。
        internal static Transform BuildWaxBag(
            Transform parent,
            string colourId,
            WaxLayoutMarkerBox slot,
            Quaternion rotation,
            WaxBagBakedAssets assets,
            Material waxFillMaterial)
        {
            var bag = Child(parent, colourId, slot.BottomCenter);
            bag.localRotation = rotation;

            var modelRoot = Child(bag, WaxBagModelRootName, Vector3.zero);
            modelRoot.localRotation = WaxBagModelLocalRotation;
            modelRoot.localScale = Vector3.one * WaxFurnaceModelCatalog.ModelScale;

            for (int i = 0; i < WaxBagPartNames.Length; i++)
            {
                string partName = WaxBagPartNames[i];
                var part = Child(modelRoot, partName, Vector3.zero);
                var filter = part.gameObject.AddComponent<MeshFilter>();
                filter.sharedMesh = assets.Meshes[partName];
                var renderer = part.gameObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = partName == WaxBagWaxBeadsName
                    ? waxFillMaterial
                    : assets.SharedMaterials[partName];
            }

            // 実寸（75×100×35mm）を基準に WaxLayoutBoxFit でスロット内へ均一スケール＆段上面接地させる。
            var rawBounds = WaxLayoutMarkers.MeasureLocalBounds(modelRoot, parent);
            var fit = WaxLayoutBoxFit.Compute(rawBounds, slot);
            modelRoot.localScale *= fit.Scale;
            var scaledBounds = WaxLayoutMarkers.MeasureLocalBounds(modelRoot, parent);
            Vector3 shelfDelta = new(
                slot.Center.x - scaledBounds.center.x,
                slot.BottomY - scaledBounds.min.y + WaxBagGroundClearance,
                slot.Center.z - scaledBounds.center.z);
            modelRoot.localPosition += Quaternion.Inverse(rotation) * shelfDelta;

            return bag;
        }

        private static Mesh GetOrCreateMeshAsset(string partName, Mesh sourceMesh, bool persistAssets)
        {
            string path = WaxBagMeshAssetPath(partName);
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null) return existing;

            var copy = UnityEngine.Object.Instantiate(sourceMesh);
            copy.name = partName;
            if (persistAssets)
            {
                AssetDatabase.CreateAsset(copy, path);
                return copy;
            }
            return copy;
        }

        private static Texture2D GetOrCreatePaperLabelTexture(Texture sourceTexture, bool persistAssets)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(WaxBagPaperLabelTexturePath);
            if (existing != null) return existing;
            if (!persistAssets || sourceTexture == null) return sourceTexture as Texture2D;

            int width = Mathf.Max(1, sourceTexture.width);
            int height = Mathf.Max(1, sourceTexture.height);
            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prevActive = RenderTexture.active;
            Texture2D readable = null;
            try
            {
                Graphics.Blit(sourceTexture, rt);
                RenderTexture.active = rt;
                readable = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                readable.Apply();
                byte[] png = readable.EncodeToPNG();
                EnsureFolder(WaxBagMeshesFolder);
                File.WriteAllBytes(WaxBagPaperLabelTexturePath, png);
            }
            finally
            {
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
                if (readable != null) UnityEngine.Object.DestroyImmediate(readable);
            }

            AssetDatabase.ImportAsset(WaxBagPaperLabelTexturePath, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(WaxBagPaperLabelTexturePath);
        }

        private static Material GetOrCreateSharedMaterial(
            string materialName,
            Material sourceMat,
            Material template,
            Texture2D baseMap,
            bool persistAssets)
        {
            string path = WaxBagSharedMaterialPath(materialName);
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            Color baseColor = ReadGltfBaseColor(sourceMat, Color.white);
            float metallic = ReadGltfMetallic(sourceMat, 0f);
            float smoothness = ReadGltfSmoothness(sourceMat, 0.5f);
            bool transparent = IsGltfTransparent(sourceMat);

            if (existing != null)
            {
                if (persistAssets)
                {
                    bool dirty = ApplyUrpLitProperties(existing, baseColor, metallic, smoothness, transparent, doubleSided: true, baseMap);
                    if (dirty) EditorUtility.SetDirty(existing);
                }
                return existing;
            }

            var created = CreateUrpLitMaterial(template, materialName);
            ApplyUrpLitProperties(created, baseColor, metallic, smoothness, transparent, doubleSided: true, baseMap);
            if (persistAssets)
                AssetDatabase.CreateAsset(created, path);
            return created;
        }

        private static Material GetOrCreateWaxFillMaterial(
            WaxShopCatalog.Sku sku,
            Material template,
            float metallic,
            float smoothness,
            bool persistAssets)
        {
            string path = WaxFillMaterialPath(sku.ColourId);
            Color color = WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb;
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                if (persistAssets)
                {
                    bool dirty = ApplyUrpLitProperties(existing, color, metallic, smoothness, transparent: false, doubleSided: true, baseMap: null);
                    if (dirty) EditorUtility.SetDirty(existing);
                }
                return existing;
            }

            if (persistAssets) EnsureFolder(WaxMaterialsFolder);
            var created = CreateUrpLitMaterial(template, $"ShopWaxFill_{sku.ColourId}");
            ApplyUrpLitProperties(created, color, metallic, smoothness, transparent: false, doubleSided: true, baseMap: null);
            if (persistAssets)
                AssetDatabase.CreateAsset(created, path);
            return created;
        }

        private static Material CreateUrpLitMaterial(Material template, string name)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var created = shader != null
                ? new Material(shader)
                : template != null ? new Material(template) : new Material(Shader.Find("Standard"));
            created.name = name;
            return created;
        }

        private static bool ApplyUrpLitProperties(
            Material mat,
            Color baseColor,
            float metallic,
            float smoothness,
            bool transparent,
            bool doubleSided,
            Texture2D baseMap)
        {
            bool dirty = false;
            if (mat.HasProperty("_BaseColor") && mat.GetColor("_BaseColor") != baseColor)
            {
                mat.SetColor("_BaseColor", baseColor);
                dirty = true;
            }
            if (mat.HasProperty("_Color") && mat.GetColor("_Color") != baseColor)
            {
                mat.SetColor("_Color", baseColor);
                dirty = true;
            }
            if (mat.HasProperty("_Metallic") && !Mathf.Approximately(mat.GetFloat("_Metallic"), metallic))
            {
                mat.SetFloat("_Metallic", metallic);
                dirty = true;
            }
            if (mat.HasProperty("_Smoothness") && !Mathf.Approximately(mat.GetFloat("_Smoothness"), smoothness))
            {
                mat.SetFloat("_Smoothness", smoothness);
                dirty = true;
            }
            float cull = doubleSided ? (float)CullMode.Off : (float)CullMode.Back;
            if (mat.HasProperty("_Cull") && !Mathf.Approximately(mat.GetFloat("_Cull"), cull))
            {
                mat.SetFloat("_Cull", cull);
                dirty = true;
            }
            if (baseMap != null)
            {
                if (mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != baseMap)
                {
                    mat.SetTexture("_BaseMap", baseMap);
                    dirty = true;
                }
                if (mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex") != baseMap)
                {
                    mat.SetTexture("_MainTex", baseMap);
                    dirty = true;
                }
            }

            if (transparent)
            {
                SetFloatIfChanged(mat, "_Surface", 1f, ref dirty);
                SetFloatIfChanged(mat, "_Blend", 0f, ref dirty);
                SetFloatIfChanged(mat, "_SrcBlend", (float)BlendMode.SrcAlpha, ref dirty);
                SetFloatIfChanged(mat, "_DstBlend", (float)BlendMode.OneMinusSrcAlpha, ref dirty);
                SetFloatIfChanged(mat, "_SrcBlendAlpha", (float)BlendMode.One, ref dirty);
                SetFloatIfChanged(mat, "_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha, ref dirty);
                SetFloatIfChanged(mat, "_ZWrite", 0f, ref dirty);
                if (!mat.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
                {
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    dirty = true;
                }
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.SetShaderPassEnabled("DepthOnly", false);
                mat.SetShaderPassEnabled("SHADOWCASTER", false);
                mat.SetShaderPassEnabled("MOTIONVECTORS", false);
                if (mat.renderQueue != (int)RenderQueue.Transparent)
                {
                    mat.renderQueue = (int)RenderQueue.Transparent;
                    dirty = true;
                }
            }
            else
            {
                SetFloatIfChanged(mat, "_Surface", 0f, ref dirty);
                SetFloatIfChanged(mat, "_SrcBlend", (float)BlendMode.One, ref dirty);
                SetFloatIfChanged(mat, "_DstBlend", (float)BlendMode.Zero, ref dirty);
                SetFloatIfChanged(mat, "_SrcBlendAlpha", (float)BlendMode.One, ref dirty);
                SetFloatIfChanged(mat, "_DstBlendAlpha", (float)BlendMode.Zero, ref dirty);
                SetFloatIfChanged(mat, "_ZWrite", 1f, ref dirty);
                if (mat.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
                {
                    mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    dirty = true;
                }
                mat.SetOverrideTag("RenderType", "Opaque");
                mat.SetShaderPassEnabled("MOTIONVECTORS", false);
                if (mat.renderQueue != (int)RenderQueue.Geometry)
                {
                    mat.renderQueue = (int)RenderQueue.Geometry;
                    dirty = true;
                }
            }

            return dirty;
        }

        private static void SetFloatIfChanged(Material mat, string property, float value, ref bool dirty)
        {
            if (mat.HasProperty(property) && !Mathf.Approximately(mat.GetFloat(property), value))
            {
                mat.SetFloat(property, value);
                dirty = true;
            }
        }

        private static Color ReadGltfBaseColor(Material mat, Color fallback)
        {
            if (mat == null) return fallback;
            if (mat.HasProperty("baseColorFactor")) return mat.GetColor("baseColorFactor");
            if (mat.HasProperty("_BaseColor")) return mat.GetColor("_BaseColor");
            if (mat.HasProperty("_Color")) return mat.GetColor("_Color");
            return fallback;
        }

        private static float ReadGltfMetallic(Material mat, float fallback)
        {
            if (mat == null) return fallback;
            if (mat.HasProperty("metallicFactor")) return mat.GetFloat("metallicFactor");
            if (mat.HasProperty("_Metallic")) return mat.GetFloat("_Metallic");
            return fallback;
        }

        private static float ReadGltfSmoothness(Material mat, float fallback)
        {
            if (mat == null) return fallback;
            if (mat.HasProperty("roughnessFactor")) return Mathf.Clamp01(1f - mat.GetFloat("roughnessFactor"));
            if (mat.HasProperty("_Smoothness")) return mat.GetFloat("_Smoothness");
            return fallback;
        }

        private static Texture ReadGltfBaseMap(Material mat)
        {
            if (mat == null) return null;
            if (mat.HasProperty("baseColorTexture")) return mat.GetTexture("baseColorTexture");
            if (mat.HasProperty("_BaseMap")) return mat.GetTexture("_BaseMap");
            if (mat.HasProperty("_MainTex")) return mat.GetTexture("_MainTex");
            return null;
        }

        private static bool IsGltfTransparent(Material mat)
        {
            if (mat == null) return false;
            if (mat.renderQueue >= (int)RenderQueue.Transparent) return true;
            string renderType = mat.GetTag("RenderType", false, string.Empty);
            if (string.Equals(renderType, "Transparent", StringComparison.OrdinalIgnoreCase)) return true;
            return ReadGltfBaseColor(mat, Color.white).a < 0.999f;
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
    }
}
#endif
