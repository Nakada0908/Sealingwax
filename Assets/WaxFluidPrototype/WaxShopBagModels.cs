using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 平台のランダム袋で使う全7形の袋 GLB（496＋pkg224 の 520〜525）を
    // StreamingAssets/ShopProps から glTFast で非同期読み込み・キャッシュする。
    internal static class WaxShopBagModels
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int BaseColorFactorId = Shader.PropertyToID("baseColorFactor");
        private static readonly int LegacyColorId = Shader.PropertyToID("_Color");

        internal static readonly string[] ShapeIds =
        {
            WaxShopCatalog.ShapeId,
            "sphere",
            "heart",
            "star",
            "sunflower",
            "duck",
            "paw",
        };

        internal static readonly IReadOnlyDictionary<string, string> Files =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [WaxShopCatalog.ShapeId] = "wax_bag.glb",
                ["sphere"] = "wax_bag_sphere_520.glb",
                ["heart"] = "wax_bag_heart_521.glb",
                ["star"] = "wax_bag_star_522.glb",
                ["sunflower"] = "wax_bag_sunflower_523.glb",
                ["duck"] = "wax_bag_duck_524.glb",
                ["paw"] = "wax_bag_paw_525.glb",
            };

        internal static readonly IReadOnlyDictionary<string, string> ModelRootNames =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [WaxShopCatalog.ShapeId] = WaxShopLayout.WaxBagModelRootName,
                ["sphere"] = "WaxBag520",
                ["heart"] = "WaxBag521",
                ["star"] = "WaxBag522",
                ["sunflower"] = "WaxBag523",
                ["duck"] = "WaxBag524",
                ["paw"] = "WaxBag525",
            };

        private static readonly Dictionary<string, GltfImport> loadedModels = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, Task<GltfImport>> pendingLoads = new(StringComparer.Ordinal);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            ClearCache();
            pendingLoads.Clear();
        }

        internal static string RelativePath(string shapeId)
        {
            if (string.IsNullOrEmpty(shapeId) || !Files.TryGetValue(shapeId, out string file))
                return null;
            return $"ShopProps/{file}";
        }

        internal static string FilePath(string shapeId)
        {
            if (string.IsNullOrEmpty(shapeId) || !Files.TryGetValue(shapeId, out string file))
                return null;
            return Path.Combine(Application.streamingAssetsPath, "ShopProps", file);
        }

        internal static string ModelRootName(string shapeId)
        {
            if (!string.IsNullOrEmpty(shapeId) && ModelRootNames.TryGetValue(shapeId, out string rootName))
                return rootName;
            return WaxShopLayout.WaxBagModelRootName;
        }

        internal static bool HasModelFile(string shapeId)
        {
            if (string.IsNullOrEmpty(shapeId) || !Files.ContainsKey(shapeId)) return false;
            if (WaxModelCatalog.IsStreamingAssetsUriBased()) return true;
            string path = FilePath(shapeId);
            return !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        internal static bool IsCached(string shapeId)
            => !string.IsNullOrEmpty(shapeId)
                && loadedModels.TryGetValue(shapeId, out var gltf)
                && gltf != null
                && gltf.LoadingDone;

        internal static void ClearCache()
        {
            foreach (var pair in loadedModels)
                pair.Value?.Dispose();
            loadedModels.Clear();
        }

        internal static async Task<GltfImport> LoadModelAsync(
            string shapeId,
            CancellationToken cancellationToken = default)
        {
            string relativePath = RelativePath(shapeId);
            if (string.IsNullOrEmpty(relativePath) || cancellationToken.IsCancellationRequested)
                return null;

            if (loadedModels.TryGetValue(shapeId, out var cached) && cached != null && cached.LoadingDone)
                return cached;

            if (pendingLoads.TryGetValue(shapeId, out var existingTask))
            {
                var shared = await existingTask;
                return cancellationToken.IsCancellationRequested ? null : shared;
            }

            Task<GltfImport> loadTask = WaxModelCatalog.LoadGltfFromStreamingAssetsAsync(relativePath);
            pendingLoads[shapeId] = loadTask;
            try
            {
                GltfImport loadedGltf = await loadTask;
                if (loadedGltf != null && loadedGltf.LoadingDone)
                {
                    if (loadedModels.TryGetValue(shapeId, out var prev) && !ReferenceEquals(prev, loadedGltf))
                        prev?.Dispose();
                    loadedModels[shapeId] = loadedGltf;
                }
                return cancellationToken.IsCancellationRequested ? null : loadedGltf;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[ワックス袋] {relativePath} の読み込みに失敗しました: {error.Message}");
                return null;
            }
            finally
            {
                if (pendingLoads.TryGetValue(shapeId, out var current) && ReferenceEquals(current, loadTask))
                    pendingLoads.Remove(shapeId);
            }
        }

        internal static async Task<GameObject> InstantiateBagModelAsync(
            string shapeId,
            Transform parent,
            CancellationToken cancellationToken = default)
        {
            bool hadParent = parent != null;
            GltfImport gltf = await LoadModelAsync(shapeId, cancellationToken);
            if (gltf == null || cancellationToken.IsCancellationRequested || (hadParent && parent == null))
                return null;

            var container = new GameObject(ModelRootName(shapeId));
            if (parent != null) container.transform.SetParent(parent, false);
            try
            {
                bool ok = await gltf.InstantiateMainSceneAsync(container.transform, cancellationToken);
                if (!ok || cancellationToken.IsCancellationRequested || (hadParent && parent == null))
                {
                    WaxShopInspection.DestroyObject(container);
                    return null;
                }
                return container;
            }
            catch (OperationCanceledException)
            {
                WaxShopInspection.DestroyObject(container);
                return null;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[ワックス袋] {shapeId} の生成に失敗しました: {error.Message}");
                WaxShopInspection.DestroyObject(container);
                return null;
            }
        }

        internal static void ApplyBagMaterials(GameObject modelRoot, WaxShopCatalog.Sku sku, Transform waxShelf)
        {
            if (modelRoot == null) return;

            Transform colourBag = null;
            Material fillMat = null;
            Dictionary<string, Material> sharedMaterials = null;

            if (waxShelf != null)
            {
                colourBag = sku != null ? waxShelf.Find(sku.ColourId) : null;
                fillMat = WaxShopInspection.FindWaxMaterialInBag(colourBag, sku?.ColourId);
                sharedMaterials = CollectSharedPartMaterials(colourBag ?? FindFirstBagOnShelf(waxShelf));
            }

            MaterialPropertyBlock fallbackProperties = null;
            var renderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null) continue;
                string partName = renderer.gameObject.name;
                bool isFill = string.Equals(partName, WaxShopLayout.WaxBagWaxBeadsName, StringComparison.Ordinal)
                    || (renderer.sharedMaterial != null
                        && string.Equals(renderer.sharedMaterial.name, WaxShopLayout.WaxBagFillMaterialName, StringComparison.Ordinal));
                if (isFill)
                {
                    if (fillMat != null)
                    {
                        renderer.sharedMaterial = fillMat;
                        renderer.SetPropertyBlock(null);
                    }
                    else if (sku != null)
                    {
                        fallbackProperties ??= new MaterialPropertyBlock();
                        fallbackProperties.Clear();
                        Vector4 color = WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb;
                        fallbackProperties.SetVector(BaseColorId, color);
                        fallbackProperties.SetVector(BaseColorFactorId, color);
                        fallbackProperties.SetVector(LegacyColorId, color);
                        renderer.SetPropertyBlock(fallbackProperties);
                    }
                }
                else if (sharedMaterials != null
                    && sharedMaterials.TryGetValue(partName, out var sharedMat)
                    && sharedMat != null)
                {
                    renderer.sharedMaterial = sharedMat;
                }
            }
        }

        private static Transform FindFirstBagOnShelf(Transform waxShelf)
        {
            if (waxShelf == null) return null;
            for (int i = 0; i < waxShelf.childCount; i++)
            {
                var child = waxShelf.GetChild(i);
                if (!WaxShopLayout.IsWaxTierName(child.name) && !WaxShopLayout.IsFurnitureVisualName(child.name)) return child;
            }
            return null;
        }

        private static Dictionary<string, Material> CollectSharedPartMaterials(Transform sourceBag)
        {
            if (sourceBag == null) return null;
            var partNames = WaxShopLayout.WaxBagNonFillPartNames;
            var result = new Dictionary<string, Material>(partNames.Length, StringComparer.Ordinal);
            var renderers = sourceBag.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || renderer.sharedMaterial == null) continue;
                string partName = renderer.gameObject.name;
                for (int p = 0; p < partNames.Length; p++)
                {
                    if (string.Equals(partName, partNames[p], StringComparison.Ordinal))
                    {
                        if (!result.ContainsKey(partName))
                            result.Add(partName, renderer.sharedMaterial);
                        break;
                    }
                }
            }
            return result.Count > 0 ? result : null;
        }
    }
}
