using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 項目367：アトリエ実プレイの「入れる」工程中に、装備中のスプーンと載っている粒を
    // 項目360 の WaxPreviewOverlay（専用レイヤー＋Overlayカメラ）で大きく表示するオーバーレイ。
    // 静的初期化子／静的コンストラクタから Resources.Load は呼ばないこと。
    internal sealed class WaxSpoonLoadingOverlay : IDisposable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

        internal const float OverlayOriginY = -5000f;
        internal static readonly Vector3 OverlayOrigin = new(0f, OverlayOriginY, 0f);
        internal const float DefaultModelSizeMm = 280f;
        private const float CameraDistanceMm = 510f;
        private const float CameraFieldOfViewDegrees = 36f;
        internal static readonly Vector3 PivotLocalOffset = new(-60f, 0f, 0f);
        // カメラは -Z 側にある。内面の法線をカメラへ向け、柄を右奥に置く。
        internal static readonly Quaternion PivotLocalRotation = Quaternion.Euler(-58f, -18f, 0f);
        internal const string StageObjectName = "拡大スプーンステージ";
        internal const string SpoonVisualObjectName = "拡大スプーン本体";

        private readonly Transform parent;
        private readonly Shader litShader;
        private WaxPreviewOverlay overlay;

        private Material spoonMaterial;
        private Material ferruleMaterial;
        private Material woodMaterial;
        private Material beadMaterial;
        private Material dragPreviewMaterial;

        private Transform spoonStageRoot;
        private GameObject spoonVisualRoot;
        private readonly GameObject[] beadObjects = new GameObject[WaxBeadMelting.MaximumBeads];
        private readonly MeshFilter[] beadFilters = new MeshFilter[WaxBeadMelting.MaximumBeads];
        private readonly MeshRenderer[] beadRenderers = new MeshRenderer[WaxBeadMelting.MaximumBeads];
        private readonly bool[] beadDisplayed = new bool[WaxBeadMelting.MaximumBeads];
        private readonly string[] beadShapeIds = new string[WaxBeadMelting.MaximumBeads];
        private readonly Vector3[][] beadVertices = new Vector3[WaxBeadMelting.MaximumBeads][];
        private GameObject dragPreviewObject;
        private MeshFilter dragPreviewFilter;
        private MeshRenderer dragPreviewRenderer;
        private readonly MaterialPropertyBlock dragPreviewProperties = new();
        private Vector3[] dragPreviewVertices;
        private bool dragPreviewVisible;
        private Vector2 dragPreviewSpoonXZ;
        private float beadFitScale;
        private readonly Vector3[] sourcePositions = new Vector3[WaxBeadMelting.MaximumBeads];
        private WaxSpoonSurface customFloor;

        private string equippedSpoonId;
        private int displayedBeadCount;
        private bool disposed;

        internal bool IsVisible => overlay != null && overlay.IsVisible;
        internal Transform RigRoot => overlay?.RigRoot;
        internal Camera OverlayCamera => overlay?.OverlayCamera;
        internal Renderer BackdropRenderer => overlay?.BackdropRenderer;
        internal Transform PreviewPivot => overlay?.PreviewPivot;
        internal Transform SpoonStageRoot => spoonStageRoot;
        internal Matrix4x4 SpoonStageLocalToWorld => spoonStageRoot != null ? spoonStageRoot.localToWorldMatrix : Matrix4x4.identity;
        internal string EquippedSpoonId => equippedSpoonId;
        internal int DisplayedBeadCount => displayedBeadCount;
        internal bool IsDragPreviewVisible => dragPreviewVisible && dragPreviewObject != null && dragPreviewObject.activeSelf;
        internal Vector2 DragPreviewSpoonXZ => dragPreviewSpoonXZ;
        internal Transform DragPreviewTransform => dragPreviewObject != null ? dragPreviewObject.transform : null;
        internal Transform DisplayedBeadTransform(int index) => beadObjects[index].transform;

        internal bool IsBeadDisplayed(int index)
            => index >= 0 && index < beadDisplayed.Length && beadDisplayed[index];

        internal Mesh DisplayedBeadMesh(int index)
            => index >= 0 && index < beadFilters.Length && beadFilters[index] != null
                ? beadFilters[index].sharedMesh
                : null;

        internal string DisplayedBeadShapeId(int index)
            => index >= 0 && index < beadShapeIds.Length ? beadShapeIds[index] : null;

        internal WaxSpoonLoadingOverlay(Transform parent, Shader litShader)
        {
            this.parent = parent;
            this.litShader = litShader;
        }

        internal void ShowAndSync(
            Camera baseCamera,
            WaxSpoonModelDefinition equippedModel,
            WaxMeltingStage meltingStage,
            WaxBeadMelting beadMelting)
        {
            if (disposed || baseCamera == null || meltingStage == null || beadMelting == null)
            {
                Hide();
                return;
            }

            EnsureMaterials();
            overlay ??= new WaxPreviewOverlay(parent, OverlayOrigin, Color.black);

            bool needsShow = !overlay.IsVisible
                || overlay.PreviewPivot == null
                || spoonStageRoot == null
                || overlay.AttachedBaseCamera != baseCamera;
            if (needsShow)
            {
                overlay.Show(baseCamera, DefaultModelSizeMm, CameraDistanceMm);
                overlay.OverlayCamera.fieldOfView = CameraFieldOfViewDegrees;
            }

            if (overlay.PreviewPivot == null || spoonStageRoot == null)
            {
                BuildPivotHierarchy();
                Mesh defaultMesh = meltingStage.ResolveBeadMeshForShape(WaxShopCatalog.ShapeId, out _);
                if (defaultMesh != null)
                {
                    Vector3[] defaultVertices = defaultMesh.vertices;
                    for (int i = 0; i < beadObjects.Length; i++)
                    {
                        beadFilters[i].sharedMesh = defaultMesh;
                        beadVertices[i] = defaultVertices;
                    }
                    dragPreviewFilter.sharedMesh = defaultMesh;
                    dragPreviewVertices = defaultVertices;
                }
            }

            overlay.PreviewPivot.localPosition = PivotLocalOffset;

            WaxSpoonModelDefinition resolvedModel = equippedModel ?? WaxSpoonModelCatalog.Default;
            if (!string.Equals(equippedSpoonId, resolvedModel.Id, StringComparison.Ordinal))
                RebuildSpoonVisual(resolvedModel, meltingStage);

            SyncBeads(meltingStage, beadMelting);
        }

        internal void Hide()
        {
            ClearCachedHierarchyReferences();
            overlay?.Hide();
        }

        private void EnsureMaterials()
        {
            Shader resolvedShader = litShader != null
                ? litShader
                : Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            if (spoonMaterial == null)
            {
                spoonMaterial = new Material(resolvedShader) { hideFlags = HideFlags.HideAndDontSave };
                spoonMaterial.SetColor(BaseColorId, new Color(0.64f, 0.68f, 0.72f));
                spoonMaterial.SetFloat(MetallicId, 0.68f);
                spoonMaterial.SetFloat(SmoothnessId, 0.62f);
            }
            if (ferruleMaterial == null)
            {
                ferruleMaterial = new Material(resolvedShader) { hideFlags = HideFlags.HideAndDontSave };
                ferruleMaterial.SetColor(BaseColorId, new Color(0.80f, 0.58f, 0.26f));
                ferruleMaterial.SetFloat(MetallicId, 0.55f);
                ferruleMaterial.SetFloat(SmoothnessId, 0.55f);
            }
            if (woodMaterial == null)
            {
                woodMaterial = new Material(resolvedShader) { hideFlags = HideFlags.HideAndDontSave };
                woodMaterial.SetColor(BaseColorId, new Color(0.46f, 0.26f, 0.14f));
                woodMaterial.SetFloat(MetallicId, 0.0f);
                woodMaterial.SetFloat(SmoothnessId, 0.35f);
            }
            if (beadMaterial == null)
            {
                beadMaterial = new Material(resolvedShader) { hideFlags = HideFlags.HideAndDontSave };
                beadMaterial.SetColor(BaseColorId, Color.white);
                beadMaterial.SetFloat(SmoothnessId, 0.3f);
            }
            if (dragPreviewMaterial == null)
            {
                dragPreviewMaterial = new Material(resolvedShader) { hideFlags = HideFlags.HideAndDontSave };
                dragPreviewMaterial.SetColor(BaseColorId, Color.white);
                dragPreviewMaterial.SetFloat(SmoothnessId, 0.35f);
            }
        }

        private void BuildPivotHierarchy()
        {
            ClearCachedHierarchyReferences();
            Transform rigRoot = overlay.RigRoot;
            var pivot = new GameObject(WaxPreviewOverlay.PivotName).transform;
            pivot.SetParent(rigRoot, false);
            pivot.localPosition = PivotLocalOffset;
            pivot.localRotation = PivotLocalRotation;
            pivot.localScale = Vector3.one;

            var stageObject = new GameObject(StageObjectName);
            spoonStageRoot = stageObject.transform;
            spoonStageRoot.SetParent(pivot, false);
            spoonStageRoot.localPosition = Vector3.zero;
            spoonStageRoot.localRotation = Quaternion.identity;
            spoonStageRoot.localScale = Vector3.one;

            spoonVisualRoot = new GameObject(SpoonVisualObjectName);
            spoonVisualRoot.transform.SetParent(spoonStageRoot, false);
            spoonVisualRoot.transform.localPosition = Vector3.zero;
            spoonVisualRoot.transform.localRotation = Quaternion.identity;
            spoonVisualRoot.transform.localScale = Vector3.one;

            for (int i = 0; i < beadObjects.Length; i++)
            {
                GameObject bead = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                bead.name = $"拡大ビーズ {i + 1}";
                WaxShopInspection.DestroyObject(bead.GetComponent<Collider>());
                bead.transform.SetParent(spoonStageRoot, false);
                var renderer = bead.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = beadMaterial;
                bead.SetActive(false);

                beadObjects[i] = bead;
                beadFilters[i] = bead.GetComponent<MeshFilter>();
                beadRenderers[i] = renderer;
                beadDisplayed[i] = false;
                beadShapeIds[i] = null;
            }

            dragPreviewObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dragPreviewObject.name = "ドラッグ配置プレビュー粒";
            WaxShopInspection.DestroyObject(dragPreviewObject.GetComponent<Collider>());
            dragPreviewObject.transform.SetParent(spoonStageRoot, false);
            dragPreviewFilter = dragPreviewObject.GetComponent<MeshFilter>();
            dragPreviewRenderer = dragPreviewObject.GetComponent<MeshRenderer>();
            dragPreviewRenderer.sharedMaterial = dragPreviewMaterial;
            dragPreviewObject.SetActive(false);

            overlay.SetModelPivot(pivot);
        }

        private void RebuildSpoonVisual(WaxSpoonModelDefinition model, WaxMeltingStage meltingStage)
        {
            if (spoonVisualRoot == null || spoonStageRoot == null || overlay?.PreviewPivot == null) return;

            for (int i = spoonVisualRoot.transform.childCount - 1; i >= 0; i--)
                WaxShopInspection.DestroyObject(spoonVisualRoot.transform.GetChild(i).gameObject);

            GameObject customModel = model != WaxSpoonModelCatalog.Default
                ? WaxMeltingStage.TryInstantiateModel(model, spoonVisualRoot.transform)
                : null;
            if (customModel == null)
            {
                WaxMeltingStage.CreateStandardSpoonVisual(
                    spoonVisualRoot.transform,
                    meltingStage.SpoonMesh,
                    spoonMaterial,
                    ferruleMaterial,
                    woodMaterial);
            }

            // 小型のボウルにも8粒が収まるよう、投入表示では粒と配置半径を同じ比率で縮める。
            beadFitScale = customModel == null ? 1f : model.Id switch
            {
                "008" => 0.85f,
                "014" => 0.60f,
                "033" or "045" => 0.95f,
                _ => 1f,
            };
            customFloor = customModel == null ? null : WaxSpoonSurface.Measure(spoonStageRoot, customModel);
            Array.Clear(beadShapeIds, 0, beadShapeIds.Length);

            WaxShopInspection.StripColliders(spoonVisualRoot);

            // ビーズの有無でスプーンがガタつかないよう、スプーン本体のみの境界から倍率・中心を決める。
            spoonStageRoot.localPosition = Vector3.zero;
            spoonStageRoot.localRotation = Quaternion.identity;
            spoonStageRoot.localScale = Vector3.one;

            Bounds bounds = WaxLayoutMarkers.MeasureLocalBounds(spoonVisualRoot.transform, overlay.PreviewPivot);
            // 装備時の注ぎ口の向きにより、柄が Z 軸に沿うモデルもある。
            overlay.PreviewPivot.localRotation = bounds.size.z > bounds.size.x
                ? PivotLocalRotation * Quaternion.Euler(0f, -90f, 0f)
                : PivotLocalRotation;
            float maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            float fitScale = maxExtent > 1e-4f ? DefaultModelSizeMm / maxExtent : 6f;
            spoonStageRoot.localScale = Vector3.one * fitScale;
            spoonStageRoot.localPosition = -bounds.center * fitScale;

            equippedSpoonId = model.Id;
            WaxPreviewOverlay.SetLayerRecursively(overlay.PreviewPivot, WaxPreviewOverlay.PreviewLayer);
        }

        private void SyncBeads(WaxMeltingStage meltingStage, WaxBeadMelting beadMelting)
        {
            int count = 0;
            int loadedCount = beadMelting.LoadedBeadCount;
            for (int i = 0; i < beadObjects.Length; i++)
            {
                GameObject beadObject = beadObjects[i];
                if (beadObject == null) continue;

                bool active = i < loadedCount && beadMelting.RemainingParticles(i) > 0;
                if (beadObject.activeSelf != active)
                    beadObject.SetActive(active);
                beadDisplayed[i] = active;

                if (!active)
                {
                    beadShapeIds[i] = null;
                    continue;
                }

                count++;
                Transform source = meltingStage.BeadTransform(i);
                Transform target = beadObject.transform;
                Mesh sourceMesh = meltingStage.BeadMesh(i);
                bool meshChanged = beadFilters[i].sharedMesh != sourceMesh || beadVertices[i] == null;
                if (meshChanged)
                {
                    beadFilters[i].sharedMesh = sourceMesh;
                    beadVertices[i] = sourceMesh.vertices;
                }

                Vector3 position = source.localPosition;
                Vector3 scale = source.localScale * beadFitScale;
                if (customFloor != null)
                {
                    // 装備モデルの小さい内径に合わせ、拡大後の粒幅分だけ配置半径を内側へ収める。
                    float maxRadial = ResolveCustomFloorMaxRadial(source.localScale);
                    Vector2 radial = Vector2.ClampMagnitude(new Vector2(position.x, position.z), maxRadial) * beadFitScale;
                    position.x = radial.x;
                    position.z = radial.y;
                }
                if (meshChanged || !sourcePositions[i].Equals(source.localPosition) || !target.localScale.Equals(scale)
                    || !target.localRotation.Equals(source.localRotation) || beadShapeIds[i] != beadMelting.ShapeIdForBead(i))
                {
                    sourcePositions[i] = source.localPosition;
                    target.localScale = scale;
                    target.SetLocalPositionAndRotation(position, source.localRotation);
                    SeatBead(target, beadVertices[i], source);
                }

                beadShapeIds[i] = beadMelting.ShapeIdForBead(i);
                meltingStage.ApplyBeadProperties(i, beadRenderers[i]);
            }
            displayedBeadCount = count;

            if (overlay?.PreviewPivot != null)
                WaxPreviewOverlay.SetLayerRecursively(overlay.PreviewPivot, WaxPreviewOverlay.PreviewLayer);
        }

        private void SeatBead(Transform target, Vector3[] vertices, Transform source)
        {
            // 実物の中心直下でなく、粒の輪郭全体で最も高い接地点を採用する。
            Vector3 center = target.localPosition;
            float seat = float.NegativeInfinity;
            foreach (Vector3 vertex in vertices)
            {
                Vector3 offset = target.localRotation * Vector3.Scale(vertex, target.localScale);
                float x = center.x + offset.x;
                float z = center.z + offset.z;
                float floor = customFloor?.TopAt(x, z) ?? WaxMeltingStage.Floor(x, z);
                if (!float.IsFinite(floor)) floor = WaxMeltingStage.Floor(x, z);
                seat = Mathf.Max(seat, floor - offset.y);
            }
            Vector3 original = source.localPosition;
            float stack = original.y - WaxMeltingStage.Floor(original.x, original.z) - source.localScale.y * 0.5f;
            center.y = seat + 0.04f + Mathf.Max(0f, stack) * beadFitScale;
            target.localPosition = center;
        }

        private static float ResolveCustomFloorMaxRadial(Vector3 sourceScale)
        {
            float baseWidth = WaxMeltingStage.BeadBaseDiameterMm * WaxBeadShapeMeshes.VisualWidthScale;
            float extraHalfWidth = Mathf.Max(0f, (Mathf.Max(sourceScale.x, sourceScale.z) - baseWidth) * 0.5f);
            return Mathf.Max(0f, 11f - extraHalfWidth);
        }

        private float SurfaceScale => customFloor != null && beadFitScale > 1e-4f ? beadFitScale : 1f;

        private float SurfaceBaseY
        {
            get
            {
                if (customFloor != null)
                {
                    float baseY = customFloor.TopAt(0f, 0f);
                    if (float.IsFinite(baseY)) return baseY;
                }
                return WaxFluidSimulation.SpoonBaseHeight;
            }
        }

        internal void SetDragPreview(bool visible, Vector2 spoonLocalXZ, Mesh mesh, Color linearColor,
            float smoothness = 0.3f, string shapeId = WaxShopCatalog.ShapeId)
        {
            if (dragPreviewObject == null || dragPreviewFilter == null || dragPreviewRenderer == null)
            {
                dragPreviewVisible = false;
                return;
            }
            if (!visible || !IsVisible || !WaxMeltingStage.IsWithinSpoonBowl(spoonLocalXZ))
            {
                if (dragPreviewObject.activeSelf) dragPreviewObject.SetActive(false);
                dragPreviewVisible = false;
                return;
            }

            if (mesh != null && (dragPreviewFilter.sharedMesh != mesh || dragPreviewVertices == null))
            {
                dragPreviewFilter.sharedMesh = mesh;
                dragPreviewVertices = mesh.vertices;
            }
            else if (dragPreviewVertices == null && dragPreviewFilter.sharedMesh != null)
            {
                dragPreviewVertices = dragPreviewFilter.sharedMesh.vertices;
            }

            string normalizedShape = WaxShopCatalog.NormalizeShapeId(shapeId);
            Vector2 clamped = WaxMeltingStage.ClampDropPoint(spoonLocalXZ);
            dragPreviewSpoonXZ = clamped;
            float fit = SurfaceScale;
            Vector3 baseVisualScale = WaxBalance.Current.ResolveBeadVisualScale(
                Vector3.one * WaxMeltingStage.BeadBaseDiameterMm, normalizedShape);
            Vector3 scale = baseVisualScale * fit;
            Vector2 surfaceXZ;
            if (customFloor != null)
            {
                surfaceXZ = Vector2.ClampMagnitude(clamped, ResolveCustomFloorMaxRadial(baseVisualScale)) * fit;
            }
            else
            {
                float maxDisplayRadius = Mathf.Max(0f,
                    WaxFluidSimulation.SpoonRadius - Mathf.Max(baseVisualScale.x, baseVisualScale.z) * 0.5f - 0.5f);
                surfaceXZ = Vector2.ClampMagnitude(clamped, maxDisplayRadius);
            }
            Transform previewTransform = dragPreviewObject.transform;
            previewTransform.localScale = scale;
            previewTransform.localRotation = Quaternion.identity;

            float seat = float.NegativeInfinity;
            if (dragPreviewVertices != null)
            {
                for (int i = 0; i < dragPreviewVertices.Length; i++)
                {
                    Vector3 offset = Vector3.Scale(dragPreviewVertices[i], scale);
                    float x = surfaceXZ.x + offset.x;
                    float z = surfaceXZ.y + offset.z;
                    float floor = customFloor?.TopAt(x, z) ?? WaxMeltingStage.Floor(x, z);
                    if (!float.IsFinite(floor)) floor = WaxMeltingStage.Floor(x, z);
                    seat = Mathf.Max(seat, floor - offset.y);
                }
            }
            if (!float.IsFinite(seat))
            {
                float floor = customFloor?.TopAt(surfaceXZ.x, surfaceXZ.y) ?? WaxMeltingStage.Floor(surfaceXZ.x, surfaceXZ.y);
                if (!float.IsFinite(floor)) floor = WaxMeltingStage.Floor(surfaceXZ.x, surfaceXZ.y);
                seat = floor + scale.y * 0.5f;
            }
            previewTransform.localPosition = new Vector3(surfaceXZ.x, seat + 0.25f, surfaceXZ.y);

            dragPreviewProperties.SetColor(BaseColorId, linearColor);
            dragPreviewProperties.SetFloat(SmoothnessId, smoothness);
            dragPreviewRenderer.SetPropertyBlock(dragPreviewProperties);
            dragPreviewObject.layer = WaxPreviewOverlay.PreviewLayer;
            if (!dragPreviewObject.activeSelf) dragPreviewObject.SetActive(true);
            dragPreviewVisible = true;
        }

        internal bool TryProjectScreenToSpoonXZ(Vector2 screenPosition, out Vector2 spoonLocalXZ)
        {
            spoonLocalXZ = default;
            if (!IsVisible || overlay?.OverlayCamera == null || spoonStageRoot == null)
                return false;

            Ray worldRay = overlay.OverlayCamera.ScreenPointToRay(screenPosition);
            Vector3 origin = spoonStageRoot.InverseTransformPoint(worldRay.origin);
            Vector3 dir = spoonStageRoot.InverseTransformDirection(worldRay.direction);
            float scale = SurfaceScale;
            float baseY = SurfaceBaseY;
            float k = WaxFluidSimulation.SpoonCurvature / (scale * scale);

            float a = k * (dir.x * dir.x + dir.z * dir.z);
            float b = 2f * k * (origin.x * dir.x + origin.z * dir.z) - dir.y;
            float c = k * (origin.x * origin.x + origin.z * origin.z) + baseY - origin.y;

            float t;
            if (Mathf.Abs(a) <= 1e-7f)
            {
                if (Mathf.Abs(b) <= 1e-7f) return false;
                t = -c / b;
                if (t < 0f) return false;
            }
            else
            {
                float disc = b * b - 4f * a * c;
                if (disc < 0f) return false;
                float sqrtDisc = Mathf.Sqrt(disc);
                float t0 = (-b - sqrtDisc) / (2f * a);
                float t1 = (-b + sqrtDisc) / (2f * a);
                if (t1 >= 0f) t = t1;
                else if (t0 >= 0f) t = t0;
                else return false;
            }

            Vector3 hit = origin + dir * t;
            spoonLocalXZ = new Vector2(hit.x / scale, hit.z / scale);
            return float.IsFinite(spoonLocalXZ.x) && float.IsFinite(spoonLocalXZ.y);
        }

        internal bool TryProjectSpoonXZToScreen(Vector2 spoonLocalXZ, out Vector2 screenPosition)
        {
            screenPosition = default;
            if (!IsVisible || overlay?.OverlayCamera == null || spoonStageRoot == null)
                return false;
            if (!float.IsFinite(spoonLocalXZ.x) || !float.IsFinite(spoonLocalXZ.y))
                return false;

            float scale = SurfaceScale;
            float baseY = SurfaceBaseY;
            float sx = spoonLocalXZ.x * scale;
            float sz = spoonLocalXZ.y * scale;
            float k = WaxFluidSimulation.SpoonCurvature / (scale * scale);
            Vector3 localPos = new(sx, baseY + k * (sx * sx + sz * sz), sz);
            Vector3 worldPos = spoonStageRoot.TransformPoint(localPos);
            Vector3 screen = overlay.OverlayCamera.WorldToScreenPoint(worldPos);
            if (screen.z <= 0f) return false;
            screenPosition = new Vector2(screen.x, screen.y);
            return true;
        }

        internal bool TryProjectDisplayedBeadToScreen(int index, out Vector2 screenPosition)
        {
            screenPosition = default;
            if (!IsVisible || overlay?.OverlayCamera == null || !IsBeadDisplayed(index) || beadObjects[index] == null)
                return false;

            Vector3 screen = overlay.OverlayCamera.WorldToScreenPoint(beadObjects[index].transform.position);
            if (screen.z <= 0f) return false;
            screenPosition = new Vector2(screen.x, screen.y);
            return true;
        }

        internal bool TryPickDisplayedBead(Vector2 screenPosition, out int beadIndex)
        {
            beadIndex = -1;
            if (!IsVisible || overlay?.OverlayCamera == null || spoonStageRoot == null)
                return false;

            Ray worldRay = overlay.OverlayCamera.ScreenPointToRay(screenPosition);
            Vector3 origin = spoonStageRoot.InverseTransformPoint(worldRay.origin);
            Vector3 dir = spoonStageRoot.InverseTransformDirection(worldRay.direction);
            float dirLenSq = dir.sqrMagnitude;
            if (dirLenSq <= 1e-8f) return false;

            float bestT = float.PositiveInfinity;
            for (int i = 0; i < beadObjects.Length; i++)
            {
                if (!beadDisplayed[i] || beadObjects[i] == null) continue;
                Transform beadTransform = beadObjects[i].transform;
                Vector3 center = beadTransform.localPosition;
                Vector3 scale = beadTransform.localScale;
                float radius = Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z)) * 0.55f;
                Vector3 oc = origin - center;
                float b = Vector3.Dot(oc, dir);
                float c = oc.sqrMagnitude - radius * radius;
                float disc = b * b - dirLenSq * c;
                if (disc < 0f) continue;
                float sqrtDisc = Mathf.Sqrt(disc);
                float t = (-b - sqrtDisc) / dirLenSq;
                if (t < 0f) t = (-b + sqrtDisc) / dirLenSq;
                if (t < 0f || t >= bestT) continue;
                bestT = t;
                beadIndex = i;
            }
            return beadIndex >= 0;
        }

        private void ClearCachedHierarchyReferences()
        {
            spoonStageRoot = null;
            spoonVisualRoot = null;
            customFloor = null;
            equippedSpoonId = null;
            displayedBeadCount = 0;
            dragPreviewObject = null;
            dragPreviewFilter = null;
            dragPreviewRenderer = null;
            dragPreviewVertices = null;
            dragPreviewVisible = false;
            dragPreviewSpoonXZ = default;
            for (int i = 0; i < beadObjects.Length; i++)
            {
                beadObjects[i] = null;
                beadFilters[i] = null;
                beadVertices[i] = null;
                beadRenderers[i] = null;
                beadDisplayed[i] = false;
                beadShapeIds[i] = null;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;

            Hide();
            overlay?.Dispose();
            overlay = null;

            WaxShopInspection.DestroyObject(spoonMaterial);
            spoonMaterial = null;
            WaxShopInspection.DestroyObject(ferruleMaterial);
            ferruleMaterial = null;
            WaxShopInspection.DestroyObject(woodMaterial);
            woodMaterial = null;
            WaxShopInspection.DestroyObject(beadMaterial);
            beadMaterial = null;
            WaxShopInspection.DestroyObject(dragPreviewMaterial);
            dragPreviewMaterial = null;
        }
    }
}
