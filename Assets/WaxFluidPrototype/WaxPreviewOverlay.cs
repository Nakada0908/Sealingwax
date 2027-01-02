using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    // 項目360：339（ショップ検査ビュー）と344（図鑑3Dプレビュー）共通のその場オーバーレイリグ。
    // メインカメラを動かさず、専用レイヤー＋Overlayカメラ＋半透明黒背景＋スポットライトを重ねる。
    // 静的初期化子／静的コンストラクタから Resources.Load は呼ばないこと。
    internal sealed class WaxPreviewOverlay : IDisposable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int SurfaceId = Shader.PropertyToID("_Surface");
        private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
        private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");

        internal const int PreviewLayer = 30;
        internal const string RigName = "プレビューオーバーレイ";
        internal const string CameraName = "プレビューカメラ";
        internal const string BackdropName = "半透明背景";
        internal const string KeyLightName = "プレビュー照明";
        internal const string PivotName = "プレビューモデル";
        internal const string DragHintLabel = "ドラッグで回転";
        internal const string BackdropShaderResourcePath = "WaxPreviewBackdrop";
        internal const float OverlayBackdropAlpha = 0.6f;
        internal static readonly Color OverlayBackdropColor = new(0f, 0f, 0f, OverlayBackdropAlpha);
        internal const float CameraFieldOfViewDegrees = 50f;

        private readonly Transform parent;
        private readonly Vector3 localOrigin;
        private readonly Color backdropColor;
        private Material backdropMaterial;
        private Transform backdropTransform;
        private Camera attachedBaseCamera;
        private bool savedBaseCameraHadPreviewLayer;

        internal Transform RigRoot { get; private set; }
        internal Camera OverlayCamera { get; private set; }
        internal Renderer BackdropRenderer { get; private set; }
        internal Light KeyLight { get; private set; }
        internal Transform PreviewPivot { get; private set; }
        internal Camera AttachedBaseCamera => attachedBaseCamera;
        internal bool IsVisible => RigRoot != null && RigRoot.gameObject.activeSelf && OverlayCamera != null && OverlayCamera.enabled;

        internal WaxPreviewOverlay(Transform parent, Vector3 localOrigin, Color? backdropColor = null)
        {
            this.parent = parent;
            this.localOrigin = localOrigin;
            this.backdropColor = backdropColor ?? OverlayBackdropColor;
        }

        internal static float ComputeCameraDistance(float modelSizeMm)
            => Mathf.Max(500f, Mathf.Max(1f, modelSizeMm) * 2.25f);

        internal static void SetLayerRecursively(Transform root, int layer)
        {
            if (root == null) return;
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++)
                SetLayerRecursively(root.GetChild(i), layer);
        }

        internal static void AccumulateFreeDrag(
            Vector2 mouseDelta,
            ref float yawDegrees,
            ref float pitchDegrees,
            ref Quaternion rotation)
        {
            float deltaYaw = -mouseDelta.x * WaxShopInspection.DragSensitivityDegreesPerPixel;
            float deltaPitch = mouseDelta.y * WaxShopInspection.DragSensitivityDegreesPerPixel;
            yawDegrees += deltaYaw;
            pitchDegrees += deltaPitch;
            Quaternion yawStep = Quaternion.AngleAxis(deltaYaw, Vector3.up);
            Quaternion pitchStep = Quaternion.AngleAxis(deltaPitch, Vector3.right);
            rotation = (pitchStep * yawStep * rotation).normalized;
        }

        private static Shader LoadBackdropShader() => Resources.Load<Shader>(BackdropShaderResourcePath);

        private Material CreateBackdropMaterial()
        {
            Shader shader = LoadBackdropShader();
            bool usedFallback = false;
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Unlit");
                usedFallback = true;
            }
            if (shader == null)
            {
                shader = Shader.Find("Unlit/Color");
                usedFallback = true;
            }

            var material = new Material(shader)
            {
                name = "PreviewOverlay_Backdrop",
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = (int)RenderQueue.Background,
            };
            if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, backdropColor);
            if (material.HasProperty(ColorId)) material.SetColor(ColorId, backdropColor);

            if (usedFallback)
            {
                if (material.HasProperty(SurfaceId)) material.SetFloat(SurfaceId, 1f);
                if (material.HasProperty(SrcBlendId)) material.SetFloat(SrcBlendId, (float)BlendMode.SrcAlpha);
                if (material.HasProperty(DstBlendId)) material.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
                if (material.HasProperty(ZWriteId)) material.SetFloat(ZWriteId, 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.SetOverrideTag("RenderType", "Transparent");
            }
            return material;
        }

        private void EnsureRig()
        {
            if (RigRoot != null) return;

            var rigObject = new GameObject(RigName);
            RigRoot = rigObject.transform;
            if (parent != null) RigRoot.SetParent(parent, false);
            RigRoot.localPosition = localOrigin;
            RigRoot.localRotation = Quaternion.identity;
            rigObject.layer = PreviewLayer;

            var cameraObject = new GameObject(CameraName);
            cameraObject.layer = PreviewLayer;
            cameraObject.transform.SetParent(RigRoot, false);
            OverlayCamera = cameraObject.AddComponent<Camera>();
            OverlayCamera.orthographic = false;
            OverlayCamera.fieldOfView = CameraFieldOfViewDegrees;
            OverlayCamera.nearClipPlane = 10f;
            OverlayCamera.farClipPlane = 3000f;
            OverlayCamera.cullingMask = 1 << PreviewLayer;
            OverlayCamera.clearFlags = CameraClearFlags.Depth;
            OverlayCamera.useOcclusionCulling = false;
            OverlayCamera.enabled = false;
            var cameraData = OverlayCamera.GetUniversalAdditionalCameraData();
            cameraData.renderType = CameraRenderType.Overlay;
            cameraData.renderPostProcessing = false;

            backdropMaterial = CreateBackdropMaterial();
            var backdropObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            backdropObject.name = BackdropName;
            backdropObject.layer = PreviewLayer;
            backdropTransform = backdropObject.transform;
            backdropTransform.SetParent(OverlayCamera.transform, false);
            WaxShopInspection.DestroyObject(backdropObject.GetComponent<Collider>());
            BackdropRenderer = backdropObject.GetComponent<Renderer>();
            BackdropRenderer.shadowCastingMode = ShadowCastingMode.Off;
            BackdropRenderer.receiveShadows = false;
            BackdropRenderer.sharedMaterial = backdropMaterial;

            var lightObject = new GameObject(KeyLightName);
            lightObject.layer = PreviewLayer;
            lightObject.transform.SetParent(RigRoot, false);
            lightObject.transform.localPosition = new Vector3(0f, 550f, -550f);
            lightObject.transform.localRotation = Quaternion.Euler(45f, 0f, 0f);
            KeyLight = lightObject.AddComponent<Light>();
            KeyLight.type = LightType.Spot;
            KeyLight.color = InspectionSpotlightColor;
            KeyLight.intensity = InspectionSpotlightIntensity;
            KeyLight.range = InspectionSpotlightRangeMm;
            KeyLight.spotAngle = InspectionSpotlightAngle;
            KeyLight.innerSpotAngle = InspectionSpotlightInnerAngle;
            KeyLight.shadows = LightShadows.None;
            KeyLight.cullingMask = 1 << PreviewLayer;

            RigRoot.gameObject.SetActive(false);
        }

        internal void Show(Camera baseCamera, float modelSizeMm, float? cameraDistanceMm = null)
        {
            EnsureRig();
            float clampedSize = Mathf.Max(10f, modelSizeMm);
            float distance = cameraDistanceMm ?? ComputeCameraDistance(clampedSize);

            OverlayCamera.transform.localPosition = new Vector3(0f, -clampedSize * 0.08f, -distance);
            OverlayCamera.transform.localRotation = Quaternion.identity;
            OverlayCamera.farClipPlane = Mathf.Max(3000f, distance * 4f);
            backdropTransform.localPosition = new Vector3(0f, 0f, distance);
            backdropTransform.localScale = new Vector3(distance * 4f, distance * 4f, 1f);

            RigRoot.gameObject.SetActive(true);
            OverlayCamera.enabled = true;
            AttachToBaseCamera(baseCamera);
        }

        internal void SetModelPivot(Transform pivot)
        {
            if (PreviewPivot != null && PreviewPivot != pivot)
                WaxShopInspection.DestroyObject(PreviewPivot.gameObject);
            PreviewPivot = pivot;
            if (PreviewPivot != null)
                SetLayerRecursively(PreviewPivot, PreviewLayer);
        }

        internal void ClearModel()
        {
            if (PreviewPivot != null)
            {
                WaxShopInspection.DestroyObject(PreviewPivot.gameObject);
                PreviewPivot = null;
            }
            if (RigRoot == null) return;
            for (int i = RigRoot.childCount - 1; i >= 0; i--)
            {
                Transform child = RigRoot.GetChild(i);
                if (child.name == PivotName || child.name == InspectionPivotName)
                    WaxShopInspection.DestroyObject(child.gameObject);
            }
        }

        internal void Hide()
        {
            ClearModel();
            DetachFromBaseCamera();
            if (OverlayCamera != null) OverlayCamera.enabled = false;
            if (RigRoot != null) RigRoot.gameObject.SetActive(false);
        }

        private void AttachToBaseCamera(Camera baseCamera)
        {
            if (attachedBaseCamera == baseCamera)
            {
                if (baseCamera != null && baseCamera != OverlayCamera)
                    EnsureInCameraStack(baseCamera);
                return;
            }

            DetachFromBaseCamera();
            if (baseCamera == null || baseCamera == OverlayCamera) return;

            int maskBit = 1 << PreviewLayer;
            savedBaseCameraHadPreviewLayer = (baseCamera.cullingMask & maskBit) != 0;
            baseCamera.cullingMask &= ~maskBit;
            attachedBaseCamera = baseCamera;
            EnsureInCameraStack(baseCamera);
        }

        private void EnsureInCameraStack(Camera baseCamera)
        {
            var baseData = baseCamera.GetUniversalAdditionalCameraData();
            if (baseData != null && baseData.renderType == CameraRenderType.Base
                && !baseData.cameraStack.Contains(OverlayCamera))
            {
                baseData.cameraStack.Add(OverlayCamera);
            }
        }

        private void DetachFromBaseCamera()
        {
            if (attachedBaseCamera != null)
            {
                int maskBit = 1 << PreviewLayer;
                if (savedBaseCameraHadPreviewLayer)
                    attachedBaseCamera.cullingMask |= maskBit;
                else
                    attachedBaseCamera.cullingMask &= ~maskBit;

                if (OverlayCamera != null)
                {
                    var baseData = attachedBaseCamera.GetUniversalAdditionalCameraData();
                    if (baseData != null && baseData.renderType == CameraRenderType.Base)
                        baseData.cameraStack.Remove(OverlayCamera);
                }
                attachedBaseCamera = null;
                savedBaseCameraHadPreviewLayer = false;
            }
        }

        public void Dispose()
        {
            Hide();
            if (RigRoot != null)
            {
                WaxShopInspection.DestroyObject(RigRoot.gameObject);
                RigRoot = null;
                OverlayCamera = null;
                BackdropRenderer = null;
                backdropTransform = null;
                KeyLight = null;
            }
            if (backdropMaterial != null)
            {
                WaxShopInspection.DestroyObject(backdropMaterial);
                backdropMaterial = null;
            }
        }
    }
}
