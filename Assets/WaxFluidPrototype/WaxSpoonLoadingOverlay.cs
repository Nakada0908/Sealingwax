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
        internal static readonly Vector3 MeltPivotLocalOffset = new(40f, 0f, 0f);
        // カメラは -Z 側にある。内面の法線をカメラへ向け、柄を右奥に置く。
        internal static readonly Quaternion PivotLocalRotation = Quaternion.Euler(-58f, -18f, 0f);
        internal const string StageObjectName = "拡大スプーンステージ";
        internal const string SpoonVisualObjectName = "拡大スプーン本体";
        internal const string StirrerVisualObjectName = "拡大混ぜ道具";

        private readonly Transform parent;
        private readonly Shader litShader;
        private WaxPreviewOverlay overlay;

        private Material spoonMaterial;
        private Material ferruleMaterial;
        private Material woodMaterial;
        private Material beadMaterial;

        private Transform spoonStageRoot;
        private GameObject spoonVisualRoot;
        private Transform stirrerVisualRoot;
        private GameObject stirrerRodVisual;
        private GameObject stirrerSpatulaVisual;
        private GameObject stirrerSpatulaModel;
        private WaxStirrerShape? displayedStirrerShape;
        private readonly GameObject[] beadObjects = new GameObject[WaxBeadMelting.MaximumBeads];
        private readonly MeshFilter[] beadFilters = new MeshFilter[WaxBeadMelting.MaximumBeads];
        private readonly MeshRenderer[] beadRenderers = new MeshRenderer[WaxBeadMelting.MaximumBeads];
        private readonly MaterialPropertyBlock[] beadProperties = new MaterialPropertyBlock[WaxBeadMelting.MaximumBeads];
        private readonly bool[] beadDisplayed = new bool[WaxBeadMelting.MaximumBeads];
        private readonly string[] beadShapeIds = new string[WaxBeadMelting.MaximumBeads];
        private readonly Vector3[][] beadVertices = new Vector3[WaxBeadMelting.MaximumBeads][];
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
        internal bool IsStirrerVisible => IsVisible && stirrerVisualRoot != null && stirrerVisualRoot.gameObject.activeSelf;
        internal Vector3 DisplayedStirrerLocalPosition => stirrerVisualRoot != null ? stirrerVisualRoot.localPosition : Vector3.zero;
        internal string EquippedSpoonId => equippedSpoonId;
        internal int DisplayedBeadCount => displayedBeadCount;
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

        internal bool TryProjectScreenPointToStirrerPlane(Vector2 screenPosition, float planeLocalY, out Vector2 localXZ)
        {
            if (!IsVisible || overlay?.OverlayCamera == null || spoonStageRoot == null)
            {
                localXZ = default;
                return false;
            }
            Ray ray = overlay.OverlayCamera.ScreenPointToRay(screenPosition);
            return TryProjectRayToLocalPlane(spoonStageRoot, ray, planeLocalY, out localXZ);
        }

        internal static bool TryProjectRayToLocalPlane(Transform stageRoot, Ray worldRay, float planeLocalY, out Vector2 localXZ)
        {
            if (stageRoot == null)
            {
                localXZ = default;
                return false;
            }
            Vector3 origin = stageRoot.InverseTransformPoint(worldRay.origin);
            // spoonStageRoot には fitScale がかかっているため InverseTransformVector を使う。
            Vector3 direction = stageRoot.InverseTransformVector(worldRay.direction);
            if (Mathf.Abs(direction.y) <= 1e-6f)
            {
                localXZ = default;
                return false;
            }
            float distance = (planeLocalY - origin.y) / direction.y;
            if (distance < 0f)
            {
                localXZ = default;
                return false;
            }
            Vector3 hit = origin + direction * distance;
            localXZ = new Vector2(hit.x, hit.z);
            return true;
        }

        internal bool TryProjectLocalPointToScreen(Vector3 spoonLocalPosition, out Vector2 screenPosition)
        {
            if (!IsVisible || overlay?.OverlayCamera == null || spoonStageRoot == null)
            {
                screenPosition = default;
                return false;
            }
            Vector3 worldPos = spoonStageRoot.TransformPoint(spoonLocalPosition);
            Vector3 screen = overlay.OverlayCamera.WorldToScreenPoint(worldPos);
            if (screen.z <= 0f)
            {
                screenPosition = default;
                return false;
            }
            screenPosition = new Vector2(screen.x, screen.y);
            return true;
        }

        internal void ShowAndSync(
            Camera baseCamera,
            WaxSpoonModelDefinition equippedModel,
            WaxMeltingStage meltingStage,
            WaxBeadMelting beadMelting,
            bool showStirrer = false,
            WaxStirrerShape stirrerShape = WaxStirrerShape.Rod,
            bool meltViewLayout = false)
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
                BuildPivotHierarchy();

            overlay.PreviewPivot.localPosition = meltViewLayout ? MeltPivotLocalOffset : PivotLocalOffset;

            WaxSpoonModelDefinition resolvedModel = equippedModel ?? WaxSpoonModelCatalog.Default;
            if (!string.Equals(equippedSpoonId, resolvedModel.Id, StringComparison.Ordinal))
                RebuildSpoonVisual(resolvedModel, meltingStage);

            SyncBeads(meltingStage, beadMelting);
            SyncStirrer(meltingStage, showStirrer, stirrerShape);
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
                beadProperties[i] ??= new MaterialPropertyBlock();
                beadDisplayed[i] = false;
                beadShapeIds[i] = null;
            }

            var stirrerObject = new GameObject(StirrerVisualObjectName);
            stirrerVisualRoot = stirrerObject.transform;
            stirrerVisualRoot.SetParent(spoonStageRoot, false);
            stirrerVisualRoot.localPosition = Vector3.zero;
            stirrerVisualRoot.localRotation = Quaternion.identity;
            stirrerVisualRoot.localScale = Vector3.one;

            stirrerRodVisual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            stirrerRodVisual.name = "拡大かき混ぜ棒";
            WaxShopInspection.DestroyObject(stirrerRodVisual.GetComponent<Collider>());
            stirrerRodVisual.transform.SetParent(stirrerVisualRoot, false);
            stirrerRodVisual.transform.localScale = new Vector3(2.1f, WaxFluidSimulation.StirrerLength * 0.5f, 2.1f);
            stirrerRodVisual.GetComponent<MeshRenderer>().sharedMaterial = spoonMaterial;

            stirrerSpatulaVisual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stirrerSpatulaVisual.name = "拡大へら";
            WaxShopInspection.DestroyObject(stirrerSpatulaVisual.GetComponent<Collider>());
            stirrerSpatulaVisual.transform.SetParent(stirrerVisualRoot, false);
            stirrerSpatulaVisual.transform.localScale = new Vector3(
                WaxFluidSimulation.SpatulaFlatRadius * 2f,
                WaxFluidSimulation.StirrerLength,
                WaxFluidSimulation.SpatulaSideRadius * 2f);
            stirrerSpatulaVisual.GetComponent<MeshRenderer>().sharedMaterial = spoonMaterial;
            stirrerSpatulaVisual.SetActive(false);

            stirrerVisualRoot.gameObject.SetActive(false);
            displayedStirrerShape = null;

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
                if (beadFilters[i].sharedMesh != sourceMesh || beadVertices[i] == null)
                {
                    beadFilters[i].sharedMesh = sourceMesh;
                    beadVertices[i] = sourceMesh.vertices;
                }

                Vector3 position = source.localPosition;
                Vector3 scale = source.localScale * beadFitScale;
                if (customFloor != null)
                {
                    // 装備モデルの小さい内径に合わせ、実スプーン上の粒の方位を保つ。
                    Vector2 radial = Vector2.ClampMagnitude(new Vector2(position.x, position.z), 11f) * beadFitScale;
                    position.x = radial.x;
                    position.z = radial.y;
                }
                if (!sourcePositions[i].Equals(source.localPosition) || !target.localScale.Equals(scale)
                    || !target.localRotation.Equals(source.localRotation) || beadShapeIds[i] != beadMelting.ShapeIdForBead(i))
                {
                    sourcePositions[i] = source.localPosition;
                    target.localScale = scale;
                    target.SetLocalPositionAndRotation(position, source.localRotation);
                    SeatBead(target, beadVertices[i], source);
                }

                beadShapeIds[i] = beadMelting.ShapeIdForBead(i);
                beadProperties[i].SetColor(BaseColorId, WaxParticleColor.ToColor(beadMelting.ColorUnitsForBead(i)));
                beadRenderers[i].SetPropertyBlock(beadProperties[i]);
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

        private void SyncStirrer(WaxMeltingStage meltingStage, bool showStirrer, WaxStirrerShape stirrerShape)
        {
            if (stirrerVisualRoot == null) return;
            if (stirrerVisualRoot.gameObject.activeSelf != showStirrer)
                stirrerVisualRoot.gameObject.SetActive(showStirrer);
            if (!showStirrer) return;

            if (!displayedStirrerShape.HasValue || displayedStirrerShape.Value != stirrerShape)
            {
                bool spatula = stirrerShape == WaxStirrerShape.Spatula;
                if (stirrerRodVisual != null) stirrerRodVisual.SetActive(!spatula);
                if (spatula && stirrerSpatulaModel == null)
                {
                    stirrerSpatulaModel = WaxMeltingStage.TryInstantiateModel(WaxSpoonModelCatalog.Spatula, stirrerVisualRoot);
                    if (stirrerSpatulaModel != null)
                        WaxShopInspection.StripColliders(stirrerSpatulaModel);
                }
                if (stirrerSpatulaModel != null) stirrerSpatulaModel.SetActive(spatula);
                if (stirrerSpatulaVisual != null) stirrerSpatulaVisual.SetActive(spatula && stirrerSpatulaModel == null);
                displayedStirrerShape = stirrerShape;
            }

            stirrerVisualRoot.localPosition = meltingStage.StirrerTipLocal + Vector3.up * (WaxFluidSimulation.StirrerLength * 0.5f);

            if (overlay?.PreviewPivot != null)
                WaxPreviewOverlay.SetLayerRecursively(overlay.PreviewPivot, WaxPreviewOverlay.PreviewLayer);
        }

        private void ClearCachedHierarchyReferences()
        {
            spoonStageRoot = null;
            spoonVisualRoot = null;
            stirrerVisualRoot = null;
            stirrerRodVisual = null;
            stirrerSpatulaVisual = null;
            stirrerSpatulaModel = null;
            displayedStirrerShape = null;
            customFloor = null;
            equippedSpoonId = null;
            displayedBeadCount = 0;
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
        }
    }
}
