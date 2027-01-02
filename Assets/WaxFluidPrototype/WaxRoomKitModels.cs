using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Rendering;
using static Sealingwax.Prototype.WaxRoomLayout;

namespace Sealingwax.Prototype
{
    // 項目380：部屋内装（499）と壁パーツキット（528〜534）を
    // StreamingAssets/RoomProps から glTFast で非同期読み込み・キャッシュ・組み立てする。
    internal static class WaxRoomKitModels
    {
        internal const string ShopInterior499Key = "shop_interior_499";
        internal const string WallPlain528Key = "wall_panel_plain_528";
        internal const string WallWindow529Key = "wall_panel_window_529";
        internal const string DoorUnit530Key = "door_unit_530";
        internal const string TimberPost531Key = "timber_post_531";
        internal const string TimberBeam532Key = "timber_beam_532";
        internal const string FloorPanel533Key = "floor_panel_533";
        internal const string CeilingPanel534Key = "ceiling_panel_534";

        internal static readonly IReadOnlyDictionary<string, string> Files =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [ShopInterior499Key] = "shop_interior_499.glb",
                [WallPlain528Key] = "wall_panel_plain_528.glb",
                [WallWindow529Key] = "wall_panel_window_529.glb",
                [DoorUnit530Key] = "door_unit_530.glb",
                [TimberPost531Key] = "timber_post_531.glb",
                [TimberBeam532Key] = "timber_beam_532.glb",
                [FloorPanel533Key] = "floor_panel_533.glb",
                [CeilingPanel534Key] = "ceiling_panel_534.glb",
            };

        private static readonly string[] WorkshopPreloadKeys =
        {
            WallPlain528Key,
            WallWindow529Key,
            DoorUnit530Key,
            TimberPost531Key,
            TimberBeam532Key,
            FloorPanel533Key,
            CeilingPanel534Key,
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
            return $"RoomProps/{file}";
        }

        internal static string FilePath(string key)
        {
            if (string.IsNullOrEmpty(key) || !Files.TryGetValue(key, out string file))
                return null;
            return Path.Combine(Application.streamingAssetsPath, "RoomProps", file);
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
                    Debug.LogWarning($"[部屋パーツ] {relativePath} の読み込みに失敗しました: {error.Message}");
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
                Debug.LogWarning($"[部屋パーツ] {relativePath} の読み込みに失敗しました: {error.Message}");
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
                    WaxShopInspection.StripColliders(container);
                    var renderers = container.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        if (renderers[i] != null)
                            renderers[i].shadowCastingMode = ShadowCastingMode.Off;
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
                    Debug.LogWarning($"[部屋パーツ] {key} の生成に失敗しました: {error.Message}");
                    WaxShopInspection.DestroyObject(container);
                    return null;
                }
            }
            finally
            {
                if (ownsGltf) gltf?.Dispose();
            }
        }

        internal static async Task<bool> ApplyWorkshopRoomAsync(
            Transform roomHost,
            GameObject fallbackPlainRoom,
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
        {
            if (roomHost == null || cancellationToken.IsCancellationRequested) return false;

            if (loader == null && HasValidVisualRoot(roomHost, WorkshopRoomModelRootName))
            {
                if (fallbackPlainRoom != null) fallbackPlainRoom.SetActive(false);
                return true;
            }

            RemoveExistingChild(roomHost, WorkshopRoomModelRootName);

            if (loader == null)
            {
                var preloadTasks = new Task<GltfImport>[WorkshopPreloadKeys.Length];
                for (int i = 0; i < WorkshopPreloadKeys.Length; i++)
                    preloadTasks[i] = LoadModelAsync(WorkshopPreloadKeys[i], cancellationToken);
                await Task.WhenAll(preloadTasks);
                if (roomHost == null || cancellationToken.IsCancellationRequested) return false;
            }

            var kitRoot = new GameObject(WorkshopRoomModelRootName);
            kitRoot.transform.SetParent(roomHost, false);
            kitRoot.transform.localPosition = Vector3.zero;
            kitRoot.transform.localRotation = Quaternion.identity;
            kitRoot.transform.localScale = Vector3.one;

            float modelScale = WaxFurnaceModelCatalog.ModelScale;
            Vector3 uniformScale = Vector3.one * modelScale;
            float cx = WaxEnvironmentLayout.RoomCenterXZ.x;
            float cz = WaxEnvironmentLayout.RoomCenterXZ.y;
            float floorY = WaxEnvironmentLayout.FloorY;

            // 4面壁（窓529・ドア530は開口部が歪まないよう引き伸ばさず等倍個数配置）
            for (int i = 0; i < WorkshopModulesX; i++)
            {
                float x = cx + (i - (WorkshopModulesX - 1) * 0.5f) * ModuleWidthMm;
                if (!await PlacePartAsync(KeyForPanel(WorkshopNorthWallPanels[i]), kitRoot.transform, $"Wall_N_{i}",
                        new Vector3(x, floorY, cz + WorkshopHalfSpanZ), Quaternion.Euler(0f, 180f, 0f), uniformScale,
                        cancellationToken, loader))
                    return FailAndRestoreFallback(kitRoot, fallbackPlainRoom);

                if (!await PlacePartAsync(KeyForPanel(WorkshopSouthWallPanels[i]), kitRoot.transform, $"Wall_S_{i}",
                        new Vector3(x, floorY, cz - WorkshopHalfSpanZ), Quaternion.identity, uniformScale,
                        cancellationToken, loader))
                    return FailAndRestoreFallback(kitRoot, fallbackPlainRoom);
            }

            for (int i = 0; i < WorkshopModulesZ; i++)
            {
                float z = cz + (i - (WorkshopModulesZ - 1) * 0.5f) * ModuleWidthMm;
                if (!await PlacePartAsync(KeyForPanel(WorkshopWestWallPanels[i]), kitRoot.transform, $"Wall_W_{i}",
                        new Vector3(cx - WorkshopHalfSpanX, floorY, z), Quaternion.Euler(0f, 90f, 0f), uniformScale,
                        cancellationToken, loader))
                    return FailAndRestoreFallback(kitRoot, fallbackPlainRoom);

                if (!await PlacePartAsync(KeyForPanel(WorkshopEastWallPanels[i]), kitRoot.transform, $"Wall_E_{i}",
                        new Vector3(cx + WorkshopHalfSpanX, floorY, z), Quaternion.Euler(0f, -90f, 0f), uniformScale,
                        cancellationToken, loader))
                    return FailAndRestoreFallback(kitRoot, fallbackPlainRoom);
            }

            // 四隅の柱（531）
            Vector3[] cornerPositions =
            {
                new(cx - WorkshopHalfSpanX, floorY, cz - WorkshopHalfSpanZ),
                new(cx + WorkshopHalfSpanX, floorY, cz - WorkshopHalfSpanZ),
                new(cx - WorkshopHalfSpanX, floorY, cz + WorkshopHalfSpanZ),
                new(cx + WorkshopHalfSpanX, floorY, cz + WorkshopHalfSpanZ),
            };
            for (int i = 0; i < cornerPositions.Length; i++)
            {
                if (!await PlacePartAsync(TimberPost531Key, kitRoot.transform, $"Post_{i}",
                        cornerPositions[i], Quaternion.identity, uniformScale, cancellationToken, loader))
                    return FailAndRestoreFallback(kitRoot, fallbackPlainRoom);
            }

            // 天井梁（532：柱・梁はスケール可、X方向に3600mmスパン）
            float beamY = floorY + ModuleHeightMm - BeamHeightMm;
            Vector3 beamScale = new(2f * modelScale, modelScale, modelScale);
            float[] beamZOffsets = { -ModuleWidthMm, ModuleWidthMm };
            for (int i = 0; i < beamZOffsets.Length; i++)
            {
                if (!await PlacePartAsync(TimberBeam532Key, kitRoot.transform, $"Beam_{i}",
                        new Vector3(cx, beamY, cz + beamZOffsets[i]), Quaternion.identity, beamScale,
                        cancellationToken, loader))
                    return FailAndRestoreFallback(kitRoot, fallbackPlainRoom);
            }

            // 床（533：上面が厳密に FloorY = -752 に一致）
            float floorBaseY = floorY - FloorPanelHeightMm;
            for (int iz = 0; iz < WorkshopModulesZ; iz++)
            {
                float z = cz + (iz - (WorkshopModulesZ - 1) * 0.5f) * ModuleWidthMm;
                for (int ix = 0; ix < WorkshopModulesX; ix++)
                {
                    float x = cx + (ix - (WorkshopModulesX - 1) * 0.5f) * ModuleWidthMm;
                    if (!await PlacePartAsync(FloorPanel533Key, kitRoot.transform, $"Floor_{ix}_{iz}",
                            new Vector3(x, floorBaseY, z), Quaternion.identity, uniformScale, cancellationToken, loader))
                        return FailAndRestoreFallback(kitRoot, fallbackPlainRoom);
                }
            }

            // 天井（534）
            float ceilingY = floorY + ModuleHeightMm;
            for (int iz = 0; iz < WorkshopModulesZ; iz++)
            {
                float z = cz + (iz - (WorkshopModulesZ - 1) * 0.5f) * ModuleWidthMm;
                for (int ix = 0; ix < WorkshopModulesX; ix++)
                {
                    float x = cx + (ix - (WorkshopModulesX - 1) * 0.5f) * ModuleWidthMm;
                    if (!await PlacePartAsync(CeilingPanel534Key, kitRoot.transform, $"Ceiling_{ix}_{iz}",
                            new Vector3(x, ceilingY, z), Quaternion.identity, uniformScale, cancellationToken, loader))
                        return FailAndRestoreFallback(kitRoot, fallbackPlainRoom);
                }
            }

            if (fallbackPlainRoom != null) fallbackPlainRoom.SetActive(false);
            return true;
        }

        internal static async Task<bool> ApplySalesFloorRoomAsync(
            Transform roomHost,
            GameObject fallbackRoom,
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
        {
            if (roomHost == null || cancellationToken.IsCancellationRequested) return false;

            if (loader == null && HasValidVisualRoot(roomHost, SalesFloorModelRootName))
            {
                if (fallbackRoom != null) fallbackRoom.SetActive(false);
                return true;
            }

            RemoveExistingChild(roomHost, SalesFloorModelRootName);

            if (loader == null)
            {
                await Task.WhenAll(
                    LoadModelAsync(ShopInterior499Key, cancellationToken),
                    LoadModelAsync(CeilingPanel534Key, cancellationToken),
                    LoadModelAsync(TimberBeam532Key, cancellationToken));
                if (roomHost == null || cancellationToken.IsCancellationRequested) return false;
            }

            var modelRoot = new GameObject(SalesFloorModelRootName);
            modelRoot.transform.SetParent(roomHost, false);
            modelRoot.transform.localPosition = Vector3.zero;
            modelRoot.transform.localRotation = Quaternion.identity;
            modelRoot.transform.localScale = Vector3.one;

            float modelScale = WaxFurnaceModelCatalog.ModelScale;
            Vector3 uniformScale = Vector3.one * modelScale;

            // 499 本体（床上面 Y=0、外寸 4500×3600、壁高 2700、右壁中央に Door ノード）
            if (!await PlacePartAsync(ShopInterior499Key, modelRoot.transform, "Interior499",
                    Vector3.zero, Quaternion.identity, uniformScale, cancellationToken, loader))
                return FailAndRestoreFallback(modelRoot, fallbackRoom);

            // 499 には天井が無いため 534（5×4枚）と梁 532（2本）で天井を補完する。
            for (int iz = 0; iz < SalesFloorCeilingModulesZ; iz++)
            {
                float z = (iz - (SalesFloorCeilingModulesZ - 1) * 0.5f) * ModuleWidthMm;
                for (int ix = 0; ix < SalesFloorCeilingModulesX; ix++)
                {
                    float x = (ix - (SalesFloorCeilingModulesX - 1) * 0.5f) * ModuleWidthMm;
                    if (!await PlacePartAsync(CeilingPanel534Key, modelRoot.transform, $"Ceiling_{ix}_{iz}",
                            new Vector3(x, SalesFloorHeightMm, z), Quaternion.identity, uniformScale, cancellationToken, loader))
                        return FailAndRestoreFallback(modelRoot, fallbackRoom);
                }
            }

            float beamY = SalesFloorHeightMm - BeamHeightMm;
            Vector3 beamScale = new(2.5f * modelScale, modelScale, modelScale);
            float[] beamZOffsets = { -ModuleWidthMm, ModuleWidthMm };
            for (int i = 0; i < beamZOffsets.Length; i++)
            {
                if (!await PlacePartAsync(TimberBeam532Key, modelRoot.transform, $"Beam_{i}",
                        new Vector3(0f, beamY, beamZOffsets[i]), Quaternion.identity, beamScale, cancellationToken, loader))
                    return FailAndRestoreFallback(modelRoot, fallbackRoom);
            }

            if (fallbackRoom != null) fallbackRoom.SetActive(false);
            return true;
        }

        internal static Transform FindDoorNode(Transform roomModelRoot)
        {
            if (roomModelRoot == null) return null;
            if (string.Equals(roomModelRoot.name, DoorNodeName, StringComparison.Ordinal))
                return roomModelRoot;

            for (int i = 0; i < roomModelRoot.childCount; i++)
            {
                Transform found = FindDoorNode(roomModelRoot.GetChild(i));
                if (found != null) return found;
            }
            return null;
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

        private static string KeyForPanel(WaxWallPanelKind kind) => kind switch
        {
            WaxWallPanelKind.Window => WallWindow529Key,
            WaxWallPanelKind.Door => DoorUnit530Key,
            _ => WallPlain528Key,
        };

        private static async Task<bool> PlacePartAsync(
            string key,
            Transform parent,
            string instanceName,
            Vector3 localPosition,
            Quaternion localRotation,
            Vector3 localScale,
            CancellationToken cancellationToken,
            Func<string, Task<GltfImport>> loader)
        {
            GameObject instance = await InstantiateModelAsync(key, parent, instanceName, cancellationToken, loader);
            if (instance == null || cancellationToken.IsCancellationRequested || parent == null)
            {
                if (instance != null) WaxShopInspection.DestroyObject(instance);
                return false;
            }
            Transform t = instance.transform;
            t.localPosition = localPosition;
            t.localRotation = localRotation;
            t.localScale = localScale;
            return true;
        }

        private static bool FailAndRestoreFallback(GameObject partialRoot, GameObject fallbackRoom)
        {
            if (partialRoot != null)
            {
                partialRoot.transform.SetParent(null, false);
                WaxShopInspection.DestroyObject(partialRoot);
            }
            if (fallbackRoom != null) fallbackRoom.SetActive(true);
            return false;
        }

        private static void RemoveExistingChild(Transform owner, string childName)
        {
            var existing = owner.Find(childName);
            if (existing == null) return;
            existing.SetParent(null, false);
            WaxShopInspection.DestroyObject(existing.gameObject);
        }
    }
}
