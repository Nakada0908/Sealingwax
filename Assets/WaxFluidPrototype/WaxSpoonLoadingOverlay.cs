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
        internal const float DefaultModelSizeMm = 360f;
        internal static readonly Vector3 PivotLocalOffset = new(-190f, -15f, 0f);
        internal static readonly Quaternion PivotLocalRotation = Quaternion.Euler(42f, -26f, 0f);
        internal const string StageObjectName = "拡大スプーンステージ";
        internal const string SpoonVisualObjectName = "拡大スプーン本体";

        private readonly Transform parent;
        private readonly Shader litShader;
        private WaxPreviewOverlay overlay;

        private Material spoonMaterial;
        private Material ferruleMaterial;
        private Material woodMaterial;
        private Material beadMaterial;

        private Transform spoonStageRoot;
        private GameObject spoonVisualRoot;
        private readonly GameObject[] beadObjects = new GameObject[WaxBeadMelting.MaximumBeads];
        private readonly MeshFilter[] beadFilters = new MeshFilter[WaxBeadMelting.MaximumBeads];
        private readonly MeshRenderer[] beadRenderers = new MeshRenderer[WaxBeadMelting.MaximumBeads];
        private readonly MaterialPropertyBlock[] beadProperties = new MaterialPropertyBlock[WaxBeadMelting.MaximumBeads];
        private readonly bool[] beadDisplayed = new bool[WaxBeadMelting.MaximumBeads];
        private readonly string[] beadShapeIds = new string[WaxBeadMelting.MaximumBeads];

        private string equippedSpoonId;
        private int displayedBeadCount;
        private bool disposed;

        internal bool IsVisible => overlay != null && overlay.IsVisible;
        internal Transform RigRoot => overlay?.RigRoot;
        internal Camera OverlayCamera => overlay?.OverlayCamera;
        internal Renderer BackdropRenderer => overlay?.BackdropRenderer;
        internal Transform PreviewPivot => overlay?.PreviewPivot;
        internal string EquippedSpoonId => equippedSpoonId;
        internal int DisplayedBeadCount => displayedBeadCount;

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
            overlay ??= new WaxPreviewOverlay(parent, OverlayOrigin);

            bool needsShow = !overlay.IsVisible
                || overlay.PreviewPivot == null
                || spoonStageRoot == null
                || overlay.AttachedBaseCamera != baseCamera;
            if (needsShow)
                overlay.Show(baseCamera, DefaultModelSizeMm);

            if (overlay.PreviewPivot == null || spoonStageRoot == null)
                BuildPivotHierarchy();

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

            WaxShopInspection.StripColliders(spoonVisualRoot);

            // ビーズの有無でスプーンがガタつかないよう、スプーン本体のみの境界から倍率・中心を決める。
            spoonStageRoot.localPosition = Vector3.zero;
            spoonStageRoot.localRotation = Quaternion.identity;
            spoonStageRoot.localScale = Vector3.one;

            Bounds bounds = WaxLayoutMarkers.MeasureLocalBounds(spoonVisualRoot.transform, overlay.PreviewPivot);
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
                target.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
                target.localScale = source.localScale;

                Mesh sourceMesh = meltingStage.BeadMesh(i);
                if (sourceMesh != null && beadFilters[i].sharedMesh != sourceMesh)
                    beadFilters[i].sharedMesh = sourceMesh;

                beadShapeIds[i] = beadMelting.ShapeIdForBead(i);
                beadProperties[i].SetColor(BaseColorId, WaxParticleColor.ToColor(beadMelting.ColorUnitsForBead(i)));
                beadRenderers[i].SetPropertyBlock(beadProperties[i]);
            }
            displayedBeadCount = count;

            if (overlay?.PreviewPivot != null)
                WaxPreviewOverlay.SetLayerRecursively(overlay.PreviewPivot, WaxPreviewOverlay.PreviewLayer);
        }

        private void ClearCachedHierarchyReferences()
        {
            spoonStageRoot = null;
            spoonVisualRoot = null;
            equippedSpoonId = null;
            displayedBeadCount = 0;
            for (int i = 0; i < beadObjects.Length; i++)
            {
                beadObjects[i] = null;
                beadFilters[i] = null;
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
