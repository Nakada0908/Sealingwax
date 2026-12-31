using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace Sealingwax.Prototype
{
    internal enum WaxLayoutStation
    {
        Furnace,
        WorkMat,
        WaxTray,
        MouldPlate,
        HeadStand,
        FinishedTray,
        ResetStation,
        Viewpoint,
    }

    internal readonly struct WaxLayoutMarkerDefinition
    {
        internal readonly WaxLayoutStation Station;
        internal readonly string MarkerName;
        internal readonly string AssetKey;
        internal readonly Vector3 DefaultBasePosition;
        internal readonly Vector3 DefaultSize;
        internal readonly Color Color;

        internal Vector3 DefaultCenter => DefaultBasePosition + Vector3.up * (DefaultSize.y * 0.5f);

        internal WaxLayoutMarkerDefinition(
            WaxLayoutStation station,
            string markerName,
            string assetKey,
            Vector3 defaultBasePosition,
            Vector3 defaultSize,
            Color color)
        {
            Station = station;
            MarkerName = markerName;
            AssetKey = assetKey;
            DefaultBasePosition = defaultBasePosition;
            DefaultSize = defaultSize;
            Color = color;
        }
    }

    internal readonly struct WaxLayoutMarkerBox
    {
        internal readonly Vector3 Center;
        internal readonly Vector3 Size;

        internal float BottomY => Center.y - Size.y * 0.5f;
        internal float TopY => Center.y + Size.y * 0.5f;
        internal Vector3 BottomCenter => new(Center.x, BottomY, Center.z);
        internal bool IsValid =>
            IsFinite(Center) && IsFinite(Size) && Size.x > 1e-4f && Size.y > 1e-4f && Size.z > 1e-4f;

        internal WaxLayoutMarkerBox(Vector3 center, Vector3 size)
        {
            Center = center;
            Size = size;
        }

        private static bool IsFinite(Vector3 v)
            => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }

    internal readonly struct WaxLayoutStationPlacement
    {
        internal readonly bool HasMarker;
        internal readonly WaxLayoutMarkerBox Box;
        internal readonly Vector3 BasePosition;

        internal WaxLayoutStationPlacement(bool hasMarker, WaxLayoutMarkerBox box, Vector3 basePosition)
        {
            HasMarker = hasMarker;
            Box = box;
            BasePosition = basePosition;
        }
    }

    internal readonly struct WaxLayoutBoxFit
    {
        internal readonly float Scale;
        internal readonly Vector3 Position;

        internal WaxLayoutBoxFit(float scale, Vector3 position)
        {
            Scale = scale;
            Position = position;
        }

        // Fit modelLocalBounds uniformly into box (preserving aspect ratio), centered in XZ and seated on box.BottomY.
        internal static WaxLayoutBoxFit Compute(Bounds modelLocalBounds, WaxLayoutMarkerBox box)
        {
            if (!box.IsValid)
                return new WaxLayoutBoxFit(1f, Vector3.zero);

            float scale = ComputeContainScale(modelLocalBounds.size, box.Size);
            return BuildGroundedFit(modelLocalBounds, box, scale);
        }

        // Proportional XZ scaling relative to referenceBoxSize: matches legacy contain-fit exactly at default box size,
        // and scales uniformly by min(box.Size.x / ref.x, box.Size.z / ref.z) when XZ size changes.
        internal static WaxLayoutBoxFit Compute(
            Bounds modelLocalBounds,
            WaxLayoutMarkerBox box,
            Vector3 referenceBoxSize)
        {
            if (!box.IsValid)
                return new WaxLayoutBoxFit(1f, Vector3.zero);

            bool validReference = float.IsFinite(referenceBoxSize.x)
                && float.IsFinite(referenceBoxSize.y)
                && float.IsFinite(referenceBoxSize.z)
                && referenceBoxSize.x > 1e-4f
                && referenceBoxSize.y > 1e-4f
                && referenceBoxSize.z > 1e-4f;
            if (!validReference)
                return Compute(modelLocalBounds, box);

            float baseScale = ComputeContainScale(modelLocalBounds.size, referenceBoxSize);
            float xzScaleFactor = Mathf.Min(
                box.Size.x / referenceBoxSize.x,
                box.Size.z / referenceBoxSize.z);
            float scale = baseScale * xzScaleFactor;
            if (!float.IsFinite(scale) || scale <= 0f)
                scale = 1f;

            return BuildGroundedFit(modelLocalBounds, box, scale);
        }

        internal static WaxLayoutBoxFit Compute(
            Bounds modelLocalBounds,
            WaxLayoutMarkerBox box,
            WaxLayoutStation station)
            => Compute(modelLocalBounds, box, WaxLayoutMarkers.DefinitionFor(station).DefaultSize);

        private static float ComputeContainScale(Vector3 size, Vector3 boxSize)
        {
            float scale = float.PositiveInfinity;
            if (size.x > 1e-5f) scale = Mathf.Min(scale, boxSize.x / size.x);
            if (size.y > 1e-5f) scale = Mathf.Min(scale, boxSize.y / size.y);
            if (size.z > 1e-5f) scale = Mathf.Min(scale, boxSize.z / size.z);
            if (!float.IsFinite(scale) || scale <= 0f)
                scale = 1f;
            return scale;
        }

        private static WaxLayoutBoxFit BuildGroundedFit(Bounds modelLocalBounds, WaxLayoutMarkerBox box, float scale)
        {
            Vector3 position = new(
                box.Center.x - modelLocalBounds.center.x * scale,
                box.BottomY - modelLocalBounds.min.y * scale,
                box.Center.z - modelLocalBounds.center.z * scale);
            return new WaxLayoutBoxFit(scale, position);
        }
    }

    internal sealed class WaxLayoutSnapshot
    {
        private readonly WaxLayoutStationPlacement[] placements;
        internal readonly Renderer[] MarkerRenderers;

        internal static readonly WaxLayoutSnapshot Default = CreateDefault();

        internal WaxLayoutStationPlacement Furnace => placements[(int)WaxLayoutStation.Furnace];
        internal WaxLayoutStationPlacement WorkMat => placements[(int)WaxLayoutStation.WorkMat];
        internal WaxLayoutStationPlacement WaxTray => placements[(int)WaxLayoutStation.WaxTray];
        internal WaxLayoutStationPlacement MouldPlate => placements[(int)WaxLayoutStation.MouldPlate];
        internal WaxLayoutStationPlacement HeadStand => placements[(int)WaxLayoutStation.HeadStand];
        internal WaxLayoutStationPlacement FinishedTray => placements[(int)WaxLayoutStation.FinishedTray];
        internal WaxLayoutStationPlacement ResetStation => placements[(int)WaxLayoutStation.ResetStation];
        internal WaxLayoutStationPlacement Viewpoint => placements[(int)WaxLayoutStation.Viewpoint];

        internal bool HasAnyMarker { get; }
        internal bool HasAnyFunctionalMarker => Furnace.HasMarker || WorkMat.HasMarker || MouldPlate.HasMarker;
        internal bool HasViewpointMarker => Viewpoint.HasMarker;
        internal Vector3 SeatedEyePosition => Viewpoint.HasMarker
            ? Viewpoint.Box.Center
            : WaxEnvironmentLayout.SeatedEyeWorldPosition;

        internal Vector3 FurnacePosition => Furnace.HasMarker ? Furnace.Box.BottomCenter : WaxWorkbenchStage.FurnaceSidePosition;
        internal Vector3 MouldPosition => MouldPlate.HasMarker ? MouldPlate.Box.BottomCenter : WaxWorkbenchStage.MouldCenter;
        internal Vector3 WorkMatCenter => WorkMat.HasMarker
            ? new Vector3(WorkMat.Box.Center.x, WaxEnvironmentLayout.WorkSurfaceY, WorkMat.Box.Center.z)
            : new Vector3(0f, WaxEnvironmentLayout.WorkSurfaceY, 0f);
        internal Vector2 WorkMatCenterXZ => new(WorkMatCenter.x, WorkMatCenter.z);
        internal Vector3 WaxTrayPosition => WaxTray.HasMarker ? WaxTray.Box.BottomCenter : WaxWorkbenchStage.TrayPosition;
        internal Vector3 HeadStandPosition => HeadStand.HasMarker ? HeadStand.Box.BottomCenter : WaxWorkbenchStage.HeadStandPosition;
        internal Vector3 FinishedTrayPosition => FinishedTray.HasMarker ? FinishedTray.Box.BottomCenter : WaxWorkbenchStage.FinishedTrayPosition;
        internal Vector3 ResetStationPosition => ResetStation.HasMarker ? ResetStation.Box.BottomCenter : WaxWorkbenchStage.ResetStationPosition;

        internal WaxLayoutSnapshot(WaxLayoutStationPlacement[] placements, Renderer[] markerRenderers = null)
        {
            if (placements == null || placements.Length != WaxLayoutMarkers.Definitions.Length)
                throw new ArgumentException("レイアウトマーカー配置配列の長さが不正です。", nameof(placements));

            this.placements = placements;
            MarkerRenderers = markerRenderers ?? Array.Empty<Renderer>();
            bool any = false;
            for (int i = 0; i < placements.Length; i++)
            {
                if (placements[i].HasMarker)
                {
                    any = true;
                    break;
                }
            }
            HasAnyMarker = any;
        }

        internal WaxLayoutStationPlacement Get(WaxLayoutStation station) => placements[(int)station];

        private static WaxLayoutSnapshot CreateDefault()
        {
            WaxLayoutMarkerDefinition[] defs = WaxLayoutMarkers.Definitions;
            var arr = new WaxLayoutStationPlacement[defs.Length];
            for (int i = 0; i < defs.Length; i++)
            {
                var def = defs[i];
                var box = new WaxLayoutMarkerBox(def.DefaultCenter, def.DefaultSize);
                arr[i] = new WaxLayoutStationPlacement(hasMarker: false, box, def.DefaultBasePosition);
            }
            return new WaxLayoutSnapshot(arr, Array.Empty<Renderer>());
        }
    }

    internal static class WaxLayoutMarkers
    {
        internal const string RootObjectName = "レイアウトマーカー";
        internal const string DeskReferenceName = "机リファレンス";
        internal const string FloorReferenceName = "床リファレンス";
        internal static readonly string[] EditorReferenceObjectNames =
        {
            DeskReferenceName,
            FloorReferenceName,
        };
        internal const string GenerateMenuPath = "シーリングワックス/レイアウト/マーカーを生成";
        internal const string MarkerMaterialFolder = "Assets/WaxFluidPrototype/LayoutMarkers";

        internal const string FurnaceMarkerName = "炉マーカー";
        internal const string WorkMatMarkerName = "作業マットマーカー";
        internal const string WaxTrayMarkerName = "ワックス皿マーカー";
        internal const string MouldPlateMarkerName = "型プレートマーカー";
        internal const string HeadStandMarkerName = "ヘッド置き場マーカー";
        internal const string FinishedTrayMarkerName = "完成品トレイマーカー";
        internal const string ResetStationMarkerName = "リセット台マーカー";
        internal const string ViewpointMarkerName = "視点マーカー";
        internal static readonly Vector3 ViewpointMarkerDefaultSize = new(40f, 40f, 40f);

        internal static readonly WaxLayoutMarkerDefinition[] Definitions =
        {
            new(
                WaxLayoutStation.Furnace,
                FurnaceMarkerName,
                "Furnace",
                WaxWorkbenchStage.FurnaceSidePosition,
                new Vector3(75f, 38f, 75f),
                new Color(1.00f, 0.45f, 0.15f, 0.28f)),
            new(
                WaxLayoutStation.WorkMat,
                WorkMatMarkerName,
                "WorkMat",
                new Vector3(0f, WaxWorkbenchStage.DeskTopY, 0f),
                new Vector3(72f, 2f, 70f),
                new Color(0.20f, 0.72f, 0.72f, 0.28f)),
            new(
                WaxLayoutStation.WaxTray,
                WaxTrayMarkerName,
                "WaxTray",
                WaxEnvironmentLayout.TrayPosition,
                new Vector3(16f, 1.2f, 16f),
                new Color(0.85f, 0.75f, 0.35f, 0.28f)),
            new(
                WaxLayoutStation.MouldPlate,
                MouldPlateMarkerName,
                "MouldPlate",
                WaxWorkbenchStage.MouldCenter,
                new Vector3(WaxWorkbenchStage.MouldSize.x, 0.2f, WaxWorkbenchStage.MouldSize.y),
                new Color(0.65f, 0.50f, 0.90f, 0.28f)),
            new(
                WaxLayoutStation.HeadStand,
                HeadStandMarkerName,
                "HeadStand",
                WaxEnvironmentLayout.HeadStandPosition,
                new Vector3(76f, 9f, 36f),
                new Color(0.75f, 0.55f, 0.30f, 0.28f)),
            new(
                WaxLayoutStation.FinishedTray,
                FinishedTrayMarkerName,
                "FinishedTray",
                WaxEnvironmentLayout.FinishedTrayPosition,
                new Vector3(84f, 5f, 50f),
                new Color(0.45f, 0.80f, 0.45f, 0.28f)),
            new(
                WaxLayoutStation.ResetStation,
                ResetStationMarkerName,
                "ResetStation",
                WaxEnvironmentLayout.ResetStationPosition,
                new Vector3(14f, 1.4f, 10f),
                new Color(0.85f, 0.35f, 0.35f, 0.28f)),
            new(
                WaxLayoutStation.Viewpoint,
                ViewpointMarkerName,
                "Viewpoint",
                WaxEnvironmentLayout.SeatedEyeWorldPosition - Vector3.up * (ViewpointMarkerDefaultSize.y * 0.5f),
                ViewpointMarkerDefaultSize,
                new Color(0.25f, 0.60f, 1.00f, 0.28f)),
        };

        internal static WaxLayoutMarkerDefinition DefinitionFor(WaxLayoutStation station)
            => Definitions[(int)station];

        internal static WaxLayoutSnapshot ResolveFromScene(Transform stageParent = null)
        {
            Scene scene = stageParent != null && stageParent.gameObject.scene.IsValid()
                ? stageParent.gameObject.scene
                : SceneManager.GetActiveScene();
            return ResolveFromScene(scene, stageParent);
        }

        internal static WaxLayoutSnapshot ResolveFromScene(Scene scene, Transform stageParent = null)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return WaxLayoutSnapshot.Default;

            GameObject[] rootObjects = scene.GetRootGameObjects();
            Transform markerRoot = FindActiveRootByName(rootObjects, RootObjectName);

            var placements = new WaxLayoutStationPlacement[Definitions.Length];
            var renderers = new System.Collections.Generic.List<Renderer>(Definitions.Length);
            bool anyFound = false;

            for (int i = 0; i < Definitions.Length; i++)
            {
                WaxLayoutMarkerDefinition def = Definitions[i];
                Transform marker = FindActiveMarker(markerRoot, rootObjects, def.MarkerName);
                if (marker != null && TryExtractLocalBox(marker, stageParent, out WaxLayoutMarkerBox box))
                {
                    placements[i] = new WaxLayoutStationPlacement(hasMarker: true, box, box.BottomCenter);
                    anyFound = true;
                    Renderer renderer = marker.GetComponent<Renderer>();
                    if (renderer != null) renderers.Add(renderer);
                }
                else
                {
                    var fallbackBox = new WaxLayoutMarkerBox(def.DefaultCenter, def.DefaultSize);
                    placements[i] = new WaxLayoutStationPlacement(hasMarker: false, fallbackBox, def.DefaultBasePosition);
                }
            }

            return anyFound
                ? new WaxLayoutSnapshot(placements, renderers.ToArray())
                : WaxLayoutSnapshot.Default;
        }

        internal static Renderer[] CollectEditorReferenceRenderers(Transform stageParent = null)
        {
            Scene scene = stageParent != null && stageParent.gameObject.scene.IsValid()
                ? stageParent.gameObject.scene
                : SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
                return Array.Empty<Renderer>();

            GameObject[] rootObjects = scene.GetRootGameObjects();
            var unique = new System.Collections.Generic.HashSet<Renderer>();
            for (int i = 0; i < rootObjects.Length; i++)
            {
                GameObject go = rootObjects[i];
                if (go == null || !go.activeInHierarchy) continue;
                CollectEditorReferenceRenderersRecursive(go.transform, unique);
            }

            if (unique.Count == 0)
                return Array.Empty<Renderer>();

            var result = new Renderer[unique.Count];
            unique.CopyTo(result);
            return result;
        }

        private static void CollectEditorReferenceRenderersRecursive(
            Transform current, System.Collections.Generic.HashSet<Renderer> collected)
        {
            if (current == null || !current.gameObject.activeInHierarchy) return;
            if (IsEditorReferenceObjectName(current.name))
            {
                Renderer[] renderers = current.GetComponentsInChildren<Renderer>(includeInactive: false);
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] != null) collected.Add(renderers[i]);
                }
                return;
            }

            int childCount = current.childCount;
            for (int i = 0; i < childCount; i++)
                CollectEditorReferenceRenderersRecursive(current.GetChild(i), collected);
        }

        private static bool IsEditorReferenceObjectName(string name)
        {
            for (int i = 0; i < EditorReferenceObjectNames.Length; i++)
            {
                if (name == EditorReferenceObjectNames[i])
                    return true;
            }
            return false;
        }

        private static Transform FindActiveRootByName(GameObject[] rootObjects, string name)
        {
            for (int i = 0; i < rootObjects.Length; i++)
            {
                GameObject go = rootObjects[i];
                if (go != null && go.activeInHierarchy && go.name == name)
                    return go.transform;
            }
            return null;
        }

        private static Transform FindActiveMarker(Transform markerRoot, GameObject[] rootObjects, string markerName)
        {
            if (markerRoot != null)
            {
                Transform found = FindActiveChildByName(markerRoot, markerName);
                if (found != null) return found;
            }

            for (int i = 0; i < rootObjects.Length; i++)
            {
                GameObject go = rootObjects[i];
                if (go == null || !go.activeInHierarchy) continue;
                Transform found = FindActiveChildByName(go.transform, markerName);
                if (found != null) return found;
            }
            return null;
        }

        private static Transform FindActiveChildByName(Transform current, string targetName)
        {
            if (!current.gameObject.activeInHierarchy) return null;
            if (current.name == targetName) return current;
            int childCount = current.childCount;
            for (int i = 0; i < childCount; i++)
            {
                Transform found = FindActiveChildByName(current.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static bool TryExtractLocalBox(Transform marker, Transform stageParent, out WaxLayoutMarkerBox box)
        {
            Vector3 lossy = marker.lossyScale;
            Vector3 absScale = new(Mathf.Abs(lossy.x), Mathf.Abs(lossy.y), Mathf.Abs(lossy.z));
            if (stageParent != null)
            {
                Vector3 parentLossy = stageParent.lossyScale;
                Vector3 center = stageParent.InverseTransformPoint(marker.position);
                Vector3 size = new(
                    Mathf.Abs(parentLossy.x) > 1e-6f ? absScale.x / Mathf.Abs(parentLossy.x) : absScale.x,
                    Mathf.Abs(parentLossy.y) > 1e-6f ? absScale.y / Mathf.Abs(parentLossy.y) : absScale.y,
                    Mathf.Abs(parentLossy.z) > 1e-6f ? absScale.z / Mathf.Abs(parentLossy.z) : absScale.z);
                box = new WaxLayoutMarkerBox(center, size);
                return box.IsValid;
            }

            box = new WaxLayoutMarkerBox(marker.position, absScale);
            return box.IsValid;
        }

        internal static Bounds MeasureLocalBounds(Transform target, Transform relativeTo, bool includeInactive = false)
        {
            if (target == null)
                return new Bounds(Vector3.zero, Vector3.zero);

            MeshFilter[] filters = target.GetComponentsInChildren<MeshFilter>(includeInactive);
            Matrix4x4 worldToRelative = relativeTo != null ? relativeTo.worldToLocalMatrix : Matrix4x4.identity;
            bool hasBounds = false;
            Bounds result = default;

            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter filter = filters[i];
                if (filter == null || filter.sharedMesh == null) continue;
                Bounds meshBounds = filter.sharedMesh.bounds;
                Matrix4x4 toRelative = worldToRelative * filter.transform.localToWorldMatrix;
                Vector3 min = meshBounds.min;
                Vector3 max = meshBounds.max;

                for (int ix = 0; ix <= 1; ix++)
                {
                    float x = ix == 0 ? min.x : max.x;
                    for (int iy = 0; iy <= 1; iy++)
                    {
                        float y = iy == 0 ? min.y : max.y;
                        for (int iz = 0; iz <= 1; iz++)
                        {
                            float z = iz == 0 ? min.z : max.z;
                            Vector3 point = toRelative.MultiplyPoint3x4(new Vector3(x, y, z));
                            if (!hasBounds)
                            {
                                result = new Bounds(point, Vector3.zero);
                                hasBounds = true;
                            }
                            else
                            {
                                result.Encapsulate(point);
                            }
                        }
                    }
                }
            }

            return hasBounds ? result : new Bounds(Vector3.zero, Vector3.zero);
        }

#if UNITY_EDITOR
        [MenuItem(GenerateMenuPath)]
        private static void GenerateMarkersMenu()
        {
            GameObject root = EnsureMarkersInActiveScene(persistMaterialAsset: true, selectRoot: true, out int created, out int existing);
            Debug.Log($"[レイアウトマーカー] 確認完了: 新規作成={created} / 既存保持={existing}", root);
        }

        internal static GameObject EnsureMarkersInActiveScene(bool persistMaterialAsset = true, bool selectRoot = false)
            => EnsureMarkersInActiveScene(persistMaterialAsset, selectRoot, out _, out _);

        internal static GameObject EnsureMarkersInActiveScene(
            bool persistMaterialAsset,
            bool selectRoot,
            out int createdCount,
            out int existingCount)
            => EnsureMarkersInScene(
                SceneManager.GetActiveScene(),
                persistMaterialAsset,
                selectRoot,
                out createdCount,
                out existingCount,
                recordUndo: true,
                markSceneDirty: true);

        internal static GameObject EnsureMarkersInScene(
            Scene scene,
            bool persistMaterialAsset,
            bool selectRoot,
            out int createdCount,
            out int existingCount,
            bool recordUndo = true,
            bool markSceneDirty = true)
        {
            createdCount = 0;
            existingCount = 0;

            if (!scene.IsValid() || !scene.isLoaded)
                throw new InvalidOperationException("対象シーンが無効なためレイアウトマーカーを生成できません。");

            GameObject[] rootObjects = scene.GetRootGameObjects();
            GameObject root = null;
            for (int i = 0; i < rootObjects.Length; i++)
            {
                if (rootObjects[i] != null && rootObjects[i].name == RootObjectName)
                {
                    root = rootObjects[i];
                    break;
                }
            }

            bool dirty = false;
            if (root == null)
            {
                root = new GameObject(RootObjectName);
                SceneManager.MoveGameObjectToScene(root, scene);
                root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                root.transform.localScale = Vector3.one;
                if (recordUndo)
                    Undo.RegisterCreatedObjectUndo(root, "レイアウトマーカー作成");
                dirty = true;
            }

            for (int i = 0; i < Definitions.Length; i++)
            {
                WaxLayoutMarkerDefinition def = Definitions[i];
                Transform existing = FindAnyChildByName(root.transform, def.MarkerName);
                if (existing == null)
                {
                    for (int r = 0; r < rootObjects.Length; r++)
                    {
                        if (rootObjects[r] == null || rootObjects[r] == root) continue;
                        existing = FindAnyChildByName(rootObjects[r].transform, def.MarkerName);
                        if (existing != null) break;
                    }
                }

                if (existing != null)
                {
                    existingCount++;
                    continue;
                }

                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = def.MarkerName;
                cube.transform.SetParent(root.transform, false);
                cube.transform.localPosition = def.DefaultCenter;
                cube.transform.localRotation = Quaternion.identity;
                cube.transform.localScale = def.DefaultSize;

                Collider collider = cube.GetComponent<Collider>();
                if (collider != null) collider.enabled = false;

                MeshRenderer renderer = cube.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderer.sharedMaterial = persistMaterialAsset
                        ? GetOrCreatePersistentMaterial(def)
                        : CreateTranslucentMaterial(def.Color);
                }

                if (recordUndo)
                    Undo.RegisterCreatedObjectUndo(cube, $"{def.MarkerName}作成");
                createdCount++;
                dirty = true;
            }

            if (dirty && markSceneDirty)
                EditorSceneManager.MarkSceneDirty(scene);
            if (selectRoot && root != null)
                Selection.activeGameObject = root;
            return root;
        }

        private static Transform FindAnyChildByName(Transform current, string targetName)
        {
            if (current.name == targetName) return current;
            int childCount = current.childCount;
            for (int i = 0; i < childCount; i++)
            {
                Transform found = FindAnyChildByName(current.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static Material GetOrCreatePersistentMaterial(WaxLayoutMarkerDefinition def)
        {
            EnsureAssetFolder(MarkerMaterialFolder);
            string assetPath = $"{MarkerMaterialFolder}/LayoutMarker_{def.AssetKey}.mat";
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existing != null)
                return existing;

            Material created = CreateTranslucentMaterial(def.Color);
            created.name = $"LayoutMarker_{def.AssetKey}";
            AssetDatabase.CreateAsset(created, assetPath);
            return created;
        }

        private static void EnsureAssetFolder(string folderPath)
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

        internal static Material CreateTranslucentMaterial(Color color)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit != null)
            {
                var mat = new Material(urpLit);
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_AlphaClip", 0f);
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetFloat("_Cull", (float)CullMode.Back);
                mat.SetColor("_BaseColor", color);
                mat.SetFloat("_Smoothness", 0.2f);
                mat.SetFloat("_Metallic", 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.renderQueue = (int)RenderQueue.Transparent;
                return mat;
            }

            Shader standard = Shader.Find("Standard");
            var fallback = new Material(standard != null ? standard : Shader.Find("Sprites/Default"));
            if (fallback.HasProperty("_Mode")) fallback.SetFloat("_Mode", 3f);
            if (fallback.HasProperty("_SrcBlend")) fallback.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (fallback.HasProperty("_DstBlend")) fallback.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (fallback.HasProperty("_ZWrite")) fallback.SetFloat("_ZWrite", 0f);
            if (fallback.HasProperty("_Color")) fallback.SetColor("_Color", color);
            fallback.EnableKeyword("_ALPHABLEND_ON");
            fallback.renderQueue = (int)RenderQueue.Transparent;
            return fallback;
        }
#endif
    }
}
