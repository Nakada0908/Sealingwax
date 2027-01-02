using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal readonly struct WaxEncyclopediaCameraState
    {
        internal readonly Vector3 Position;
        internal readonly Quaternion Rotation;
        internal readonly bool Orthographic;
        internal readonly float OrthographicSize;
        internal readonly float FieldOfView;
        internal readonly float NearClipPlane;
        internal readonly float FarClipPlane;

        internal WaxEncyclopediaCameraState(
            Vector3 position,
            Quaternion rotation,
            bool orthographic,
            float orthographicSize,
            float fieldOfView,
            float nearClipPlane,
            float farClipPlane)
        {
            Position = position;
            Rotation = rotation;
            Orthographic = orthographic;
            OrthographicSize = orthographicSize;
            FieldOfView = fieldOfView;
            NearClipPlane = nearClipPlane;
            FarClipPlane = farClipPlane;
        }

        internal static WaxEncyclopediaCameraState Capture(Camera camera)
        {
            if (camera == null) return default;
            Transform t = camera.transform;
            return new WaxEncyclopediaCameraState(
                t.position,
                t.rotation,
                camera.orthographic,
                camera.orthographicSize,
                camera.fieldOfView,
                camera.nearClipPlane,
                camera.farClipPlane);
        }

        internal void ApplyFull(Camera camera)
        {
            if (camera == null) return;
            camera.orthographic = Orthographic;
            camera.orthographicSize = OrthographicSize;
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = NearClipPlane;
            camera.farClipPlane = FarClipPlane;
            camera.transform.SetPositionAndRotation(Position, Rotation);
        }

        internal static void ApplyPreviewProjection(Camera camera)
        {
            if (camera == null) return;
            camera.orthographic = false;
            camera.fieldOfView = WaxFirstPersonInteractions.FirstPersonFovDegrees;
            camera.nearClipPlane = WaxFirstPersonInteractions.FirstPersonNearClipMm;
            camera.farClipPlane = WaxFirstPersonInteractions.FirstPersonFarClipMm;
        }
    }

    // 図鑑3Dプレビュー（項目344）：339と同じ検査ステージ方式の純粋ヘルパと定数。
    // 静的初期化子から Resources.Load は呼ばないこと。
    internal static class WaxEncyclopediaPreview
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

        internal const string StageName = "図鑑プレビューステージ";
        internal const string BackboardName = "背板";
        internal const string PedestalName = "台座";
        internal const string SpotlightName = "スポットライト";
        internal const string PivotName = "プレビューモデル";
        internal const float StageOriginY = -4000f;
        internal static readonly Vector3 StageOrigin = new(0f, StageOriginY, 0f);
        internal const float DefaultTransitionSeconds = WaxShopController.DefaultInspectTransitionSeconds;
        internal const float DefaultModelSizeMm = WaxShopController.DefaultInspectModelSizeMm;

        internal const string OpenButtonLabel = "3Dで見る";
        internal const string CloseButtonLabel = "戻る（Esc）";
        internal const string DragHintLabel = "ドラッグで回転（上下±60°）";
        internal const string LoadFailedMessage = "モデルを読み込めませんでした";

        internal static readonly Color PedestalColor = new(0.24f, 0.19f, 0.15f, 1f);
        internal const float PedestalSmoothness = 0.25f;

        internal static string FormatItemLabel(WaxModelEntry entry)
            => entry == null ? "" : $"{entry.Number:D3}　{entry.Series} ／ {entry.Name}";

        internal static (Vector3 position, Quaternion rotation) InterpolateTransform(
            Vector3 startPos,
            Quaternion startRot,
            Vector3 endPos,
            Quaternion endRot,
            float t)
        {
            float s = WaxShopInspection.SmoothStep01(t);
            if (s <= 0f) return (startPos, startRot);
            if (s >= 1f) return (endPos, endRot);
            return (
                Vector3.LerpUnclamped(startPos, endPos, s),
                Quaternion.SlerpUnclamped(startRot, endRot, s));
        }

        internal static (Vector3 position, Quaternion rotation) ComputeStageCameraWorldTransform(
            Transform stageParent,
            float modelSizeMm)
        {
            WaxShopCameraPose localPose = WaxShopInspection.ComputeStageCameraPose(StageOrigin, modelSizeMm);
            if (stageParent == null) return (localPose.Position, localPose.Rotation);
            return (
                stageParent.TransformPoint(localPose.Position),
                stageParent.rotation * localPose.Rotation);
        }

        internal static Material CreateRuntimeMaterial(
            Shader litShader,
            Color color,
            float smoothness,
            string materialName)
        {
            Shader shader = litShader
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard");
            var material = new Material(shader)
            {
                name = materialName,
                hideFlags = HideFlags.HideAndDontSave,
            };
            if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, color);
            if (material.HasProperty(ColorId)) material.SetColor(ColorId, color);
            if (material.HasProperty(SmoothnessId)) material.SetFloat(SmoothnessId, smoothness);
            return material;
        }

        internal static void StripColliders(GameObject root) => WaxShopInspection.StripColliders(root);

        internal static Transform FitModelInstance(
            Transform stageRoot,
            WaxModelEntry entry,
            GameObject instance,
            float modelSizeMm)
        {
            if (stageRoot == null || entry == null || instance == null) return null;

            float clampedSize = Mathf.Max(10f, modelSizeMm);
            var pivot = new GameObject(PivotName).transform;
            pivot.SetParent(stageRoot, false);
            pivot.localPosition = new Vector3(0f, WaxShopInspection.ComputePivotLocalY(clampedSize), 0f);
            pivot.localRotation = Quaternion.identity;

            instance.name = entry.Number.ToString("D3");
            var item = instance.transform;
            item.SetParent(pivot, false);
            item.localPosition = Vector3.zero;
            item.localRotation = Quaternion.identity;
            item.localScale = Vector3.one;
            StripColliders(instance);

            item.localScale *= WaxFurnaceModelCatalog.ModelScale;
            var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, pivot);
            float maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            float scale = maxExtent > 1e-5f ? clampedSize / maxExtent : 1f;
            item.localScale *= scale;
            item.localPosition = item.localPosition * scale - bounds.center * scale;
            return pivot;
        }
    }

    internal sealed class WaxEncyclopediaPreviewSession : IDisposable
    {
        private Camera targetCamera;
        private Material backdropMaterial;
        private Material pedestalMaterial;
        private Vector3 startCameraPosition;
        private Quaternion startCameraRotation = Quaternion.identity;
        private Vector3 endCameraPosition;
        private Quaternion endCameraRotation = Quaternion.identity;
        private float elapsed;
        private float duration;
        private int openRequestId;
        private CancellationTokenSource activeLoadCts;

        internal WaxShopInspectionPhase Phase { get; private set; } = WaxShopInspectionPhase.Idle;
        internal bool IsLoading { get; private set; }
        internal bool IsActive => Phase != WaxShopInspectionPhase.Idle;
        internal bool IsInspecting => Phase == WaxShopInspectionPhase.Inspecting;
        internal bool IsTransitioning =>
            Phase == WaxShopInspectionPhase.Entering || Phase == WaxShopInspectionPhase.Exiting;

        internal WaxModelEntry ActiveEntry { get; private set; }
        internal string ErrorMessage { get; private set; }
        internal WaxEncyclopediaCameraState SavedCameraState { get; private set; }
        internal Vector3 StageCameraPosition { get; private set; }
        internal Quaternion StageCameraRotation { get; private set; } = Quaternion.identity;
        internal Vector3 CurrentCameraPosition { get; private set; }
        internal Quaternion CurrentCameraRotation { get; private set; } = Quaternion.identity;
        internal Transform StageRoot { get; private set; }
        internal Transform PreviewPivot { get; private set; }
        internal float ModelYawDegrees { get; private set; }
        internal float ModelPitchDegrees { get; private set; }
        internal Quaternion ModelRotation =>
            Quaternion.AngleAxis(ModelPitchDegrees, Vector3.right)
            * Quaternion.AngleAxis(ModelYawDegrees, Vector3.up);

        internal void CancelPendingLoad()
        {
            openRequestId++;
            if (activeLoadCts != null)
            {
                activeLoadCts.Cancel();
                activeLoadCts.Dispose();
                activeLoadCts = null;
            }
            IsLoading = false;
        }

        internal async Task<bool> TryOpenAsync(
            WaxModelEntry entry,
            Transform parent,
            Camera camera,
            Shader litShader = null,
            float transitionSeconds = WaxEncyclopediaPreview.DefaultTransitionSeconds,
            float modelSizeMm = WaxEncyclopediaPreview.DefaultModelSizeMm,
            Func<int, Transform, CancellationToken, Task<GameObject>> modelLoader = null,
            CancellationToken cancellationToken = default)
        {
            CancelPendingLoad();
            if (entry == null || parent == null || camera == null)
            {
                ErrorMessage = WaxEncyclopediaPreview.LoadFailedMessage;
                return false;
            }

            int requestId = ++openRequestId;
            var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            activeLoadCts = linkedCts;
            CancellationToken linkedToken = linkedCts.Token;
            IsLoading = true;
            ErrorMessage = null;

            Func<int, Transform, CancellationToken, Task<GameObject>> loader =
                modelLoader ?? WaxModelCatalog.InstantiateModelAsync;
            GameObject instance = null;
            try
            {
                instance = await loader(entry.Number, parent, linkedToken);
            }
            catch (OperationCanceledException)
            {
                if (instance != null) WaxShopInspection.DestroyObject(instance);
                return false;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[図鑑プレビュー] {entry.Number}.glb の読み込み中に例外が発生しました: {error.Message}");
                if (instance != null) WaxShopInspection.DestroyObject(instance);
                instance = null;
            }
            finally
            {
                if (ReferenceEquals(activeLoadCts, linkedCts))
                    activeLoadCts = null;
                linkedCts.Dispose();
                if (requestId == openRequestId)
                    IsLoading = false;
            }

            if (requestId != openRequestId || linkedToken.IsCancellationRequested || parent == null || camera == null)
            {
                if (instance != null) WaxShopInspection.DestroyObject(instance);
                return false;
            }

            if (instance == null)
            {
                ErrorMessage = WaxEncyclopediaPreview.LoadFailedMessage;
                return false;
            }

            ErrorMessage = null;
            EnsureStage(parent, litShader);
            StageRoot.gameObject.SetActive(true);

            DestroyPreviewPivot();
            PreviewPivot = WaxEncyclopediaPreview.FitModelInstance(StageRoot, entry, instance, modelSizeMm);
            if (PreviewPivot == null)
            {
                WaxShopInspection.DestroyObject(instance);
                ErrorMessage = WaxEncyclopediaPreview.LoadFailedMessage;
                if (!IsActive) StageRoot.gameObject.SetActive(false);
                return false;
            }

            if (Phase == WaxShopInspectionPhase.Idle)
            {
                SavedCameraState = WaxEncyclopediaCameraState.Capture(camera);
            }
            targetCamera = camera;
            WaxEncyclopediaCameraState.ApplyPreviewProjection(camera);

            var (stagePos, stageRot) = WaxEncyclopediaPreview.ComputeStageCameraWorldTransform(parent, modelSizeMm);
            StageCameraPosition = stagePos;
            StageCameraRotation = stageRot;
            ActiveEntry = entry;
            ModelYawDegrees = 0f;
            ModelPitchDegrees = 0f;
            PreviewPivot.localRotation = ModelRotation;

            elapsed = 0f;
            duration = Mathf.Max(0f, transitionSeconds);
            if (duration <= 0f)
            {
                Phase = WaxShopInspectionPhase.Inspecting;
                CurrentCameraPosition = stagePos;
                CurrentCameraRotation = stageRot;
                ApplyCurrentCameraTransform();
                return true;
            }

            startCameraPosition = camera.transform.position;
            startCameraRotation = camera.transform.rotation;
            endCameraPosition = stagePos;
            endCameraRotation = stageRot;
            CurrentCameraPosition = startCameraPosition;
            CurrentCameraRotation = startCameraRotation;
            Phase = WaxShopInspectionPhase.Entering;
            ApplyCurrentCameraTransform();
            return true;
        }

        internal void ApplyDrag(Vector2 mouseDelta)
        {
            if (Phase != WaxShopInspectionPhase.Inspecting) return;
            ModelYawDegrees -= mouseDelta.x * WaxShopInspection.DragSensitivityDegreesPerPixel;
            ModelPitchDegrees = Mathf.Clamp(
                ModelPitchDegrees + mouseDelta.y * WaxShopInspection.DragSensitivityDegreesPerPixel,
                WaxShopInspection.MinInspectPitchDegrees,
                WaxShopInspection.MaxInspectPitchDegrees);
            if (PreviewPivot != null) PreviewPivot.localRotation = ModelRotation;
        }

        internal void BeginExit(float transitionSeconds = WaxEncyclopediaPreview.DefaultTransitionSeconds)
        {
            CancelPendingLoad();
            if (Phase == WaxShopInspectionPhase.Idle) return;

            elapsed = 0f;
            duration = Mathf.Max(0f, transitionSeconds);
            if (duration <= 0f)
            {
                CompleteExit();
                return;
            }

            startCameraPosition = CurrentCameraPosition;
            startCameraRotation = CurrentCameraRotation;
            endCameraPosition = SavedCameraState.Position;
            endCameraRotation = SavedCameraState.Rotation;
            Phase = WaxShopInspectionPhase.Exiting;
        }

        // Exiting が完了して Idle へ戻った瞬間のみ true を返す。
        internal bool Advance(float deltaSeconds)
        {
            if (!IsTransitioning) return false;
            if (deltaSeconds > 0f) elapsed += deltaSeconds;

            float t = duration > 0f ? elapsed / duration : 1f;
            if (t >= 1f)
            {
                if (Phase == WaxShopInspectionPhase.Entering)
                {
                    Phase = WaxShopInspectionPhase.Inspecting;
                    CurrentCameraPosition = StageCameraPosition;
                    CurrentCameraRotation = StageCameraRotation;
                    ApplyCurrentCameraTransform();
                    return false;
                }

                CompleteExit();
                return true;
            }

            (CurrentCameraPosition, CurrentCameraRotation) = WaxEncyclopediaPreview.InterpolateTransform(
                startCameraPosition, startCameraRotation, endCameraPosition, endCameraRotation, t);
            ApplyCurrentCameraTransform();
            return false;
        }

        internal void CancelImmediate()
        {
            CancelPendingLoad();
            if (!IsActive) return;
            CompleteExit();
        }

        private void CompleteExit()
        {
            Phase = WaxShopInspectionPhase.Idle;
            elapsed = 0f;
            duration = 0f;
            CurrentCameraPosition = SavedCameraState.Position;
            CurrentCameraRotation = SavedCameraState.Rotation;
            if (targetCamera != null)
            {
                SavedCameraState.ApplyFull(targetCamera);
                targetCamera = null;
            }
            ActiveEntry = null;
            ModelYawDegrees = 0f;
            ModelPitchDegrees = 0f;
            DestroyPreviewPivot();
            if (StageRoot != null) StageRoot.gameObject.SetActive(false);
        }

        private void ApplyCurrentCameraTransform()
        {
            if (targetCamera == null) return;
            targetCamera.transform.SetPositionAndRotation(CurrentCameraPosition, CurrentCameraRotation);
        }

        private void EnsureStage(Transform parent, Shader litShader)
        {
            if (StageRoot != null) return;

            var stageObject = new GameObject(WaxEncyclopediaPreview.StageName);
            StageRoot = stageObject.transform;
            StageRoot.SetParent(parent, false);
            StageRoot.localPosition = WaxEncyclopediaPreview.StageOrigin;
            StageRoot.localRotation = Quaternion.identity;

            backdropMaterial = WaxEncyclopediaPreview.CreateRuntimeMaterial(
                litShader,
                InspectionBackdropColor,
                InspectionBackdropSmoothness,
                "EncyclopediaPreview_Backdrop");
            pedestalMaterial = WaxEncyclopediaPreview.CreateRuntimeMaterial(
                litShader,
                WaxEncyclopediaPreview.PedestalColor,
                WaxEncyclopediaPreview.PedestalSmoothness,
                "EncyclopediaPreview_Pedestal");

            var backboard = GameObject.CreatePrimitive(PrimitiveType.Cube);
            backboard.name = WaxEncyclopediaPreview.BackboardName;
            backboard.transform.SetParent(StageRoot, false);
            backboard.transform.localPosition = InspectionBackboardCenter;
            backboard.transform.localScale = InspectionBackboardSize;
            backboard.GetComponent<Renderer>().sharedMaterial = backdropMaterial;
            WaxEncyclopediaPreview.StripColliders(backboard);

            var pedestal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pedestal.name = WaxEncyclopediaPreview.PedestalName;
            pedestal.transform.SetParent(StageRoot, false);
            pedestal.transform.localPosition = InspectionPedestalCenter;
            pedestal.transform.localScale = InspectionPedestalScale;
            pedestal.GetComponent<Renderer>().sharedMaterial = pedestalMaterial;
            WaxEncyclopediaPreview.StripColliders(pedestal);

            var spotObject = new GameObject(WaxEncyclopediaPreview.SpotlightName);
            spotObject.transform.SetParent(StageRoot, false);
            spotObject.transform.localPosition = InspectionSpotlightLocalPosition;
            spotObject.transform.localRotation = InspectionSpotlightLocalRotation;
            var light = spotObject.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = InspectionSpotlightColor;
            light.intensity = InspectionSpotlightIntensity;
            light.range = InspectionSpotlightRangeMm;
            light.spotAngle = InspectionSpotlightAngle;
            light.innerSpotAngle = InspectionSpotlightInnerAngle;
        }

        private void DestroyPreviewPivot()
        {
            if (PreviewPivot != null)
            {
                WaxShopInspection.DestroyObject(PreviewPivot.gameObject);
                PreviewPivot = null;
            }
            if (StageRoot == null) return;
            for (int i = StageRoot.childCount - 1; i >= 0; i--)
            {
                Transform child = StageRoot.GetChild(i);
                if (child.name == WaxEncyclopediaPreview.PivotName)
                    WaxShopInspection.DestroyObject(child.gameObject);
            }
        }

        public void Dispose()
        {
            CancelPendingLoad();
            if (IsActive) CompleteExit();
            DestroyPreviewPivot();
            if (StageRoot != null)
            {
                WaxShopInspection.DestroyObject(StageRoot.gameObject);
                StageRoot = null;
            }
            if (backdropMaterial != null)
            {
                WaxShopInspection.DestroyObject(backdropMaterial);
                backdropMaterial = null;
            }
            if (pedestalMaterial != null)
            {
                WaxShopInspection.DestroyObject(pedestalMaterial);
                pedestalMaterial = null;
            }
        }
    }
}
