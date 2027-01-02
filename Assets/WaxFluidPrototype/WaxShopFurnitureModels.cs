using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    // 項目378：ショップ家具実モデル（陳列段526・カウンター527）を
    // StreamingAssets/ShopProps から glTFast で非同期読み込み・キャッシュ・適用する。
    internal static class WaxShopFurnitureModels
    {
        internal const string DisplayStandKey = "display_stand_526";
        internal const string CounterKey = "shop_counter_527";

        internal static readonly IReadOnlyDictionary<string, string> Files =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [DisplayStandKey] = DisplayStandModelFileName,
                [CounterKey] = CounterModelFileName,
            };

        private static readonly Dictionary<string, GltfImport> loadedModels = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, Task<GltfImport>> pendingLoads = new(StringComparer.Ordinal);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            ClearCache();
            pendingLoads.Clear();
        }

        internal static string RelativePath(string key)
        {
            if (string.IsNullOrEmpty(key) || !Files.TryGetValue(key, out string file))
                return null;
            return $"ShopProps/{file}";
        }

        internal static string FilePath(string key)
        {
            if (string.IsNullOrEmpty(key) || !Files.TryGetValue(key, out string file))
                return null;
            return Path.Combine(Application.streamingAssetsPath, "ShopProps", file);
        }

        internal static bool HasModelFile(string key)
        {
            if (string.IsNullOrEmpty(key) || !Files.ContainsKey(key)) return false;
            if (WaxModelCatalog.IsStreamingAssetsUriBased()) return true;
            string path = FilePath(key);
            return !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        internal static bool IsCached(string key)
            => !string.IsNullOrEmpty(key)
                && loadedModels.TryGetValue(key, out var gltf)
                && gltf != null
                && gltf.LoadingDone;

        internal static void ClearCache()
        {
            foreach (var pair in loadedModels)
                pair.Value?.Dispose();
            loadedModels.Clear();
        }

        internal static async Task<GltfImport> LoadModelAsync(
            string key,
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
        {
            string relativePath = RelativePath(key);
            if (string.IsNullOrEmpty(relativePath) || cancellationToken.IsCancellationRequested)
                return null;

            if (loader != null)
            {
                try
                {
                    var injected = await loader(relativePath);
                    return cancellationToken.IsCancellationRequested ? null : injected;
                }
                catch (Exception error)
                {
                    Debug.LogWarning($"[ショップ家具] {relativePath} の読み込みに失敗しました: {error.Message}");
                    return null;
                }
            }

            if (loadedModels.TryGetValue(key, out var cached) && cached != null && cached.LoadingDone)
                return cached;

            if (pendingLoads.TryGetValue(key, out var existingTask))
            {
                var shared = await existingTask;
                return cancellationToken.IsCancellationRequested ? null : shared;
            }

            Task<GltfImport> loadTask = WaxModelCatalog.LoadGltfFromStreamingAssetsAsync(relativePath);
            pendingLoads[key] = loadTask;
            try
            {
                GltfImport loadedGltf = await loadTask;
                if (loadedGltf != null && loadedGltf.LoadingDone)
                {
                    if (loadedModels.TryGetValue(key, out var prev) && !ReferenceEquals(prev, loadedGltf))
                        prev?.Dispose();
                    loadedModels[key] = loadedGltf;
                }
                return cancellationToken.IsCancellationRequested ? null : loadedGltf;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[ショップ家具] {relativePath} の読み込みに失敗しました: {error.Message}");
                return null;
            }
            finally
            {
                if (pendingLoads.TryGetValue(key, out var current) && ReferenceEquals(current, loadTask))
                    pendingLoads.Remove(key);
            }
        }

        internal static async Task<GameObject> InstantiateModelAsync(
            string key,
            Transform parent,
            string instanceName,
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
        {
            bool hadParent = parent != null;
            GltfImport gltf = await LoadModelAsync(key, cancellationToken, loader);
            bool ownsGltf = loader != null;
            try
            {
                if (gltf == null || cancellationToken.IsCancellationRequested || (hadParent && parent == null))
                    return null;

                var container = new GameObject(instanceName);
                if (parent != null) container.transform.SetParent(parent, false);
                try
                {
                    bool ok = await gltf.InstantiateMainSceneAsync(container.transform, cancellationToken);
                    if (!ok || cancellationToken.IsCancellationRequested || (hadParent && parent == null))
                    {
                        WaxShopInspection.DestroyObject(container);
                        return null;
                    }
                    // 商品のレイキャスト対象解決を家具コライダーが遮らないように除去する。
                    WaxShopInspection.StripColliders(container);
                    return container;
                }
                catch (OperationCanceledException)
                {
                    WaxShopInspection.DestroyObject(container);
                    return null;
                }
                catch (Exception error)
                {
                    Debug.LogWarning($"[ショップ家具] {key} の生成に失敗しました: {error.Message}");
                    WaxShopInspection.DestroyObject(container);
                    return null;
                }
            }
            finally
            {
                if (ownsGltf) gltf?.Dispose();
            }
        }

        internal static async Task<bool> ApplyAllShopFurnitureAsync(
            Transform room,
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
        {
            if (room == null || cancellationToken.IsCancellationRequested) return false;

            if (loader == null)
            {
                var preloadStand = LoadModelAsync(DisplayStandKey, cancellationToken);
                var preloadCounter = LoadModelAsync(CounterKey, cancellationToken);
                await Task.WhenAll(preloadStand, preloadCounter);
                if (room == null || cancellationToken.IsCancellationRequested) return false;
            }

            bool allOk = true;
            for (int i = 0; i < Counters.Length; i++)
            {
                var counter = room.Find(Counters[i]);
                if (counter == null) continue;
                bool ok = await ApplyCounterModelAsync(counter, i, cancellationToken, loader);
                allOk &= ok;
                if (room == null || cancellationToken.IsCancellationRequested) return false;
            }

            for (int i = 0; i < ToolShelves.Length; i++)
            {
                var stand = room.Find(ToolShelves[i]);
                if (stand == null) continue;
                bool ok = await ApplyToolStandModelAsync(stand, cancellationToken, loader);
                allOk &= ok;
                if (room == null || cancellationToken.IsCancellationRequested) return false;
            }

            var waxShelf = room.Find(WaxShelfName);
            if (waxShelf != null)
            {
                bool ok = await ApplyWaxShelfModelAsync(waxShelf, cancellationToken, loader);
                allOk &= ok;
            }

            return allOk;
        }

        internal static async Task<bool> ApplyToolStandModelAsync(
            Transform stand,
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
        {
            if (stand == null || cancellationToken.IsCancellationRequested) return false;

            if (loader == null && HasValidVisualRoot(stand, DisplayStandModelRootName))
            {
                SetTierFallbacksActive(stand, active: false);
                return true;
            }

            RemoveExistingChild(stand, DisplayStandModelRootName);
            var instance = await InstantiateModelAsync(
                DisplayStandKey, stand, DisplayStandModelRootName, cancellationToken, loader);
            if (cancellationToken.IsCancellationRequested || stand == null)
            {
                if (instance != null) WaxShopInspection.DestroyObject(instance);
                return false;
            }

            if (instance == null)
            {
                SetTierFallbacksActive(stand, active: true);
                return false;
            }

            var t = instance.transform;
            t.localPosition = Vector3.zero;
            t.localRotation = ToolStandModelLocalRotation;
            float modelScale = WaxFurnaceModelCatalog.ModelScale;
            t.localScale = new Vector3(ToolStandWidthScale * modelScale, modelScale, modelScale);
            SetTierFallbacksActive(stand, active: false);
            return true;
        }

        internal static async Task<bool> ApplyWaxShelfModelAsync(
            Transform waxShelf,
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
        {
            if (waxShelf == null || cancellationToken.IsCancellationRequested) return false;

            if (loader == null && HasValidVisualRoot(waxShelf, DisplayStandModelRootName))
            {
                SetTierFallbacksActive(waxShelf, active: false);
                return true;
            }

            RemoveExistingChild(waxShelf, DisplayStandModelRootName);
            var root = new GameObject(DisplayStandModelRootName);
            root.transform.SetParent(waxShelf, false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            float modelScale = WaxFurnaceModelCatalog.ModelScale;
            for (int u = 0; u < WaxShelfUnitCount; u++)
            {
                var unit = await InstantiateModelAsync(
                    DisplayStandKey, root.transform, $"Unit{u}", cancellationToken, loader);
                if (cancellationToken.IsCancellationRequested || waxShelf == null || root == null)
                {
                    if (unit != null) WaxShopInspection.DestroyObject(unit);
                    if (root != null) WaxShopInspection.DestroyObject(root);
                    return false;
                }
                if (unit == null)
                {
                    WaxShopInspection.DestroyObject(root);
                    SetTierFallbacksActive(waxShelf, active: true);
                    return false;
                }

                var t = unit.transform;
                t.localPosition = new Vector3(0f, 0f, WaxShelfUnitOffsetZ(u));
                t.localRotation = WaxShelfModelLocalRotation;
                t.localScale = Vector3.one * modelScale;
            }

            SetTierFallbacksActive(waxShelf, active: false);
            return true;
        }

        internal static async Task<bool> ApplyCounterModelAsync(
            Transform counter,
            int counterIndex,
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
        {
            if (counter == null || cancellationToken.IsCancellationRequested) return false;

            if (loader == null && HasValidVisualRoot(counter, CounterModelRootName))
            {
                SetChildActive(counter, CounterFallbackName, active: false);
                return true;
            }

            RemoveExistingChild(counter, CounterModelRootName);
            var root = new GameObject(CounterModelRootName);
            root.transform.SetParent(counter, false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            int unitCount = CounterUnitCount(counterIndex);
            float unitWidth = CounterUnitWidth(counterIndex);
            float modelScale = WaxFurnaceModelCatalog.ModelScale;
            float widthScale = unitWidth / CounterModelWidthMm * modelScale;
            for (int u = 0; u < unitCount; u++)
            {
                var unit = await InstantiateModelAsync(
                    CounterKey, root.transform, $"Unit{u}", cancellationToken, loader);
                if (cancellationToken.IsCancellationRequested || counter == null || root == null)
                {
                    if (unit != null) WaxShopInspection.DestroyObject(unit);
                    if (root != null) WaxShopInspection.DestroyObject(root);
                    return false;
                }
                if (unit == null)
                {
                    WaxShopInspection.DestroyObject(root);
                    SetChildActive(counter, CounterFallbackName, active: true);
                    return false;
                }

                float offsetX = (u - (unitCount - 1) / 2f) * unitWidth;
                var t = unit.transform;
                t.localPosition = new Vector3(offsetX, 0f, 0f);
                t.localRotation = CounterModelLocalRotation;
                t.localScale = new Vector3(widthScale, modelScale, modelScale);
            }

            SetChildActive(counter, CounterFallbackName, active: false);
            return true;
        }

        internal static float[] MeasureStandTierHeights(Transform stand)
        {
            var heights = new float[DisplayStandTierHeightsMm.Length];
            for (int i = 0; i < heights.Length; i++)
                heights[i] = DisplayStandTierHeightsMm[i];

            if (stand == null) return heights;
            var modelRoot = stand.Find(DisplayStandModelRootName);
            if (modelRoot == null || !modelRoot.gameObject.activeInHierarchy) return heights;

            var filters = modelRoot.GetComponentsInChildren<MeshFilter>(includeInactive: false);
            for (int tier = 0; tier < DisplayStandTreadNodeNames.Length; tier++)
            {
                string treadName = DisplayStandTreadNodeNames[tier];
                bool found = false;
                float maxY = float.NegativeInfinity;
                for (int i = 0; i < filters.Length; i++)
                {
                    var filter = filters[i];
                    if (filter == null || filter.sharedMesh == null) continue;
                    if (!string.Equals(filter.gameObject.name, treadName, StringComparison.Ordinal)) continue;
                    Bounds bounds = WaxLayoutMarkers.MeasureLocalBounds(filter.transform, stand);
                    if (!found || bounds.max.y > maxY)
                    {
                        maxY = bounds.max.y;
                        found = true;
                    }
                }
                if (found && float.IsFinite(maxY))
                    heights[tier] = maxY;
            }
            return heights;
        }

        internal static float MeasureCounterTopHeight(Transform counter)
        {
            if (counter == null) return CounterHeight;
            var modelRoot = counter.Find(CounterModelRootName);
            if (modelRoot != null && modelRoot.gameObject.activeInHierarchy)
            {
                var filters = modelRoot.GetComponentsInChildren<MeshFilter>(includeInactive: false);
                bool found = false;
                float maxY = float.NegativeInfinity;
                for (int i = 0; i < filters.Length; i++)
                {
                    var filter = filters[i];
                    if (filter == null || filter.sharedMesh == null) continue;
                    if (!string.Equals(filter.gameObject.name, CounterTopNodeName, StringComparison.Ordinal)) continue;
                    Bounds bounds = WaxLayoutMarkers.MeasureLocalBounds(filter.transform, counter);
                    if (!found || bounds.max.y > maxY)
                    {
                        maxY = bounds.max.y;
                        found = true;
                    }
                }
                if (found && float.IsFinite(maxY)) return maxY;
            }

            var fallback = counter.Find(CounterFallbackName);
            if (fallback != null && fallback.gameObject.activeInHierarchy)
            {
                Bounds bounds = WaxLayoutMarkers.MeasureLocalBounds(fallback, counter);
                if (bounds.size.sqrMagnitude > 1e-6f) return bounds.max.y;
            }
            return CounterHeight;
        }

        internal static bool HasValidVisualRoot(Transform owner, string childName)
        {
            if (owner == null) return false;
            var root = owner.Find(childName);
            if (root == null || !root.gameObject.activeSelf) return false;
            var filters = root.GetComponentsInChildren<MeshFilter>(includeInactive: false);
            for (int i = 0; i < filters.Length; i++)
            {
                if (filters[i] != null && filters[i].sharedMesh != null)
                    return true;
            }
            return false;
        }

        private static void RemoveExistingChild(Transform owner, string childName)
        {
            var existing = owner.Find(childName);
            if (existing == null) return;
            existing.SetParent(null, false);
            WaxShopInspection.DestroyObject(existing.gameObject);
        }

        private static void SetTierFallbacksActive(Transform stand, bool active)
        {
            for (int tier = 0; tier < ToolTierCount; tier++)
                SetChildActive(stand, $"段{tier}", active);
        }

        private static void SetChildActive(Transform owner, string childName, bool active)
        {
            var child = owner.Find(childName);
            if (child != null && child.gameObject.activeSelf != active)
                child.gameObject.SetActive(active);
        }
    }
}
