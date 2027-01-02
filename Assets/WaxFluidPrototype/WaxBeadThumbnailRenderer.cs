using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sealingwax.Prototype
{
    // 項目388：投入パネルのロットカードに表示する粒3Dモデルのオフスクリーンサムネイル生成器。
    // 項目381 のマスター粒（WaxBeadModels）と同一のメッシュ・質感・_BaseColor（MaterialPropertyBlock）経路で描画し、
    // (形, 量子化sRGB色, 縦横比) をキーに LRU キャッシュする。
    // 静的初期化子／静的コンストラクタから Resources.Load は呼ばないこと。
    internal sealed class WaxBeadThumbnailRenderer : IDisposable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

        internal const int ThumbnailResolution = 128;
        internal const int ThumbnailLayer = 31;
        internal const int MaxCachedThumbnails = 128;

        private const string StudioRootName = "粒サムネイルスタジオ";
        private static readonly Vector3 StudioOrigin = new(0f, -6000f, 0f);
        private static readonly Vector3 CameraLocalPosition = new(0.45f, 2.35f, -1.75f);
        private const float CameraFieldOfViewDegrees = 26f;

        internal readonly struct ThumbnailKey : IEquatable<ThumbnailKey>
        {
            internal readonly string ShapeId;
            internal readonly int ColorKey;
            internal readonly int ScaleKey;

            internal ThumbnailKey(string shapeId, int colorKey, int scaleKey)
            {
                ShapeId = shapeId;
                ColorKey = colorKey;
                ScaleKey = scaleKey;
            }

            public bool Equals(ThumbnailKey other)
                => ColorKey == other.ColorKey
                    && ScaleKey == other.ScaleKey
                    && string.Equals(ShapeId, other.ShapeId, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is ThumbnailKey other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(ShapeId, ColorKey, ScaleKey);
        }

        internal readonly struct ThumbnailResult
        {
            internal readonly Texture2D Texture;
            internal readonly string ShapeId;
            internal readonly Mesh SourceMesh;
            internal readonly Color AppliedLinearColor;
            internal readonly float AppliedSmoothness;

            internal ThumbnailResult(
                Texture2D texture,
                string shapeId,
                Mesh sourceMesh,
                Color appliedLinearColor,
                float appliedSmoothness)
            {
                Texture = texture;
                ShapeId = shapeId;
                SourceMesh = sourceMesh;
                AppliedLinearColor = appliedLinearColor;
                AppliedSmoothness = appliedSmoothness;
            }
        }

        private sealed class CacheEntry
        {
            internal readonly ThumbnailKey Key;
            internal readonly ThumbnailResult Result;
            internal LinkedListNode<ThumbnailKey> LruNode;

            internal CacheEntry(ThumbnailKey key, ThumbnailResult result, LinkedListNode<ThumbnailKey> lruNode)
            {
                Key = key;
                Result = result;
                LruNode = lruNode;
            }
        }

        private readonly Transform parent;
        private readonly Shader litShader;
        private readonly WaxBeadModels beadModels;
        private readonly Dictionary<ThumbnailKey, CacheEntry> cache = new();
        private readonly LinkedList<ThumbnailKey> lruOrder = new();
        private readonly MaterialPropertyBlock beadProperties = new();

        private Transform rigRoot;
        private Camera studioCamera;
        private RenderTexture studioTarget;
        private Material beadMaterial;
        private GameObject beadObject;
        private MeshFilter beadFilter;
        private MeshRenderer beadRenderer;
        private bool studioUnavailable;
        private bool warnedStudioFailure;
        private bool disposed;

        internal WaxBeadModels BeadModels => beadModels;
        internal int CachedCount => cache.Count;
        internal int RenderCount { get; private set; }
        internal int CacheHitCount { get; private set; }

        internal WaxBeadThumbnailRenderer(Transform parent, Shader litShader, WaxBeadModels beadModels)
        {
            this.parent = parent;
            this.litShader = litShader;
            this.beadModels = beadModels;
        }

        internal static int ComputeColorKey(Color linearColor)
        {
            Color clamped = new(
                Mathf.Clamp01(linearColor.r),
                Mathf.Clamp01(linearColor.g),
                Mathf.Clamp01(linearColor.b),
                1f);
            Color32 srgb = clamped.gamma;
            return (srgb.r << 16) | (srgb.g << 8) | srgb.b;
        }

        internal static float ResolveHeightRatio(string normalizedShapeId)
        {
            WaxBalanceConfig balance = WaxBalance.Current;
            Vector3 visualScale = balance != null
                ? balance.ResolveBeadVisualScale(Vector3.one, normalizedShapeId)
                : WaxBeadShapeMeshes.ApplyVisualScale(Vector3.one);
            float width = Mathf.Max(visualScale.x, visualScale.z);
            float ratio = width > 1e-4f ? visualScale.y / width : WaxBeadShapeMeshes.VisualThicknessScale;
            return Mathf.Clamp(ratio, 0.25f, 1.2f);
        }

        private static int QuantizeHeightRatio(float heightRatio) => Mathf.RoundToInt(heightRatio * 1000f);

        internal bool TryGetThumbnail(
            string shapeId,
            Color linearColor,
            out ThumbnailResult result,
            bool allowRender = true)
        {
            result = default;
            if (disposed || beadModels == null) return false;

            string normalizedShape = WaxShopCatalog.NormalizeShapeId(shapeId);
            var master = beadModels.Get(normalizedShape);
            if (master.Mesh == null) return false;

            float heightRatio = ResolveHeightRatio(normalizedShape);
            var key = new ThumbnailKey(normalizedShape, ComputeColorKey(linearColor), QuantizeHeightRatio(heightRatio));

            if (cache.TryGetValue(key, out CacheEntry existing))
            {
                if (existing.Result.Texture != null && existing.Result.SourceMesh == master.Mesh)
                {
                    TouchLru(existing);
                    CacheHitCount++;
                    result = existing.Result;
                    return true;
                }
                RemoveEntry(existing);
            }

            if (!allowRender || studioUnavailable) return false;

            Color appliedColor = new(linearColor.r, linearColor.g, linearColor.b, 1f);
            if (!TryRenderThumbnail(normalizedShape, master.Mesh, appliedColor, master.Smoothness, heightRatio, out Texture2D texture))
                return false;

            result = new ThumbnailResult(texture, normalizedShape, master.Mesh, appliedColor, master.Smoothness);
            InsertCache(key, result);
            RenderCount++;
            return true;
        }

        private void TouchLru(CacheEntry entry)
        {
            if (entry.LruNode == null || entry.LruNode == lruOrder.First) return;
            lruOrder.Remove(entry.LruNode);
            lruOrder.AddFirst(entry.LruNode);
        }

        private void InsertCache(ThumbnailKey key, ThumbnailResult result)
        {
            while (cache.Count >= MaxCachedThumbnails && lruOrder.Last != null)
            {
                ThumbnailKey oldestKey = lruOrder.Last.Value;
                if (cache.TryGetValue(oldestKey, out CacheEntry oldest))
                    RemoveEntry(oldest);
                else
                    lruOrder.RemoveLast();
            }

            LinkedListNode<ThumbnailKey> node = lruOrder.AddFirst(key);
            cache[key] = new CacheEntry(key, result, node);
        }

        private void RemoveEntry(CacheEntry entry)
        {
            cache.Remove(entry.Key);
            if (entry.LruNode != null && entry.LruNode.List == lruOrder)
                lruOrder.Remove(entry.LruNode);
            if (entry.Result.Texture != null)
                CoreUtils.Destroy(entry.Result.Texture);
        }

        private bool EnsureStudio()
        {
            if (studioUnavailable) return false;
            if (rigRoot != null && studioCamera != null && studioTarget != null && beadRenderer != null && beadMaterial != null)
                return true;

            try
            {
                Shader resolvedShader = litShader != null
                    ? litShader
                    : Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (resolvedShader == null)
                {
                    MarkStudioUnavailable("シェーダーが見つかりません。");
                    return false;
                }

                beadMaterial = new Material(resolvedShader)
                {
                    name = "BeadThumbnail_Material",
                    hideFlags = HideFlags.HideAndDontSave,
                };
                beadMaterial.SetColor(BaseColorId, Color.white);
                beadMaterial.SetFloat(SmoothnessId, 0.3f);

                var rigObject = new GameObject(StudioRootName)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    layer = ThumbnailLayer,
                };
                rigRoot = rigObject.transform;
                if (parent != null)
                    rigRoot.SetParent(parent, false);
                rigRoot.localPosition = StudioOrigin;
                rigRoot.localRotation = Quaternion.identity;
                rigRoot.localScale = Vector3.one;

                beadObject = new GameObject("サムネイル粒モデル", typeof(MeshFilter), typeof(MeshRenderer))
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    layer = ThumbnailLayer,
                };
                beadObject.transform.SetParent(rigRoot, false);
                beadObject.transform.localPosition = Vector3.zero;
                beadObject.transform.localRotation = Quaternion.Euler(0f, -20f, 0f);
                beadObject.transform.localScale = Vector3.one;
                beadFilter = beadObject.GetComponent<MeshFilter>();
                beadRenderer = beadObject.GetComponent<MeshRenderer>();
                beadRenderer.sharedMaterial = beadMaterial;
                beadRenderer.shadowCastingMode = ShadowCastingMode.Off;
                beadRenderer.receiveShadows = false;

                CreatePointLight("サムネイルキーライト", new Vector3(1.8f, 2.8f, -2.0f), new Color(1f, 0.98f, 0.95f), 26f, 12f);
                CreatePointLight("サムネイルフィルライト", new Vector3(-2.0f, 1.4f, 1.6f), new Color(0.90f, 0.94f, 1.0f), 16f, 12f);

                var cameraObject = new GameObject("サムネイルカメラ", typeof(Camera))
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    layer = ThumbnailLayer,
                };
                cameraObject.transform.SetParent(rigRoot, false);
                cameraObject.transform.localPosition = CameraLocalPosition;
                cameraObject.transform.LookAt(rigRoot.position, Vector3.up);

                studioCamera = cameraObject.GetComponent<Camera>();
                studioCamera.enabled = false;
                studioCamera.orthographic = false;
                studioCamera.fieldOfView = CameraFieldOfViewDegrees;
                studioCamera.nearClipPlane = 0.1f;
                studioCamera.farClipPlane = 20f;
                studioCamera.cullingMask = 1 << ThumbnailLayer;
                studioCamera.clearFlags = CameraClearFlags.SolidColor;
                studioCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
                studioCamera.allowHDR = false;
                studioCamera.allowMSAA = false;
                studioCamera.useOcclusionCulling = false;
                if (rigRoot.gameObject.scene.IsValid())
                    studioCamera.scene = rigRoot.gameObject.scene;

                var cameraData = studioCamera.GetUniversalAdditionalCameraData();
                if (cameraData != null)
                {
                    cameraData.renderType = CameraRenderType.Base;
                    cameraData.renderPostProcessing = false;
                    cameraData.renderShadows = false;
                }

                studioTarget = new RenderTexture(
                    ThumbnailResolution,
                    ThumbnailResolution,
                    24,
                    RenderTextureFormat.ARGB32,
                    RenderTextureReadWrite.sRGB)
                {
                    name = "BeadThumbnail_RT",
                    hideFlags = HideFlags.HideAndDontSave,
                    useMipMap = false,
                    autoGenerateMips = false,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                studioTarget.Create();

                rigRoot.gameObject.SetActive(false);
                return true;
            }
            catch (Exception error)
            {
                MarkStudioUnavailable(error.Message);
                DisposeStudio();
                return false;
            }
        }

        private void CreatePointLight(string name, Vector3 localPosition, Color color, float intensity, float range)
        {
            var lightObject = new GameObject(name, typeof(Light))
            {
                hideFlags = HideFlags.HideAndDontSave,
                layer = ThumbnailLayer,
            };
            lightObject.transform.SetParent(rigRoot, false);
            lightObject.transform.localPosition = localPosition;
            var light = lightObject.GetComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
            light.cullingMask = 1 << ThumbnailLayer;
        }

        private bool TryRenderThumbnail(
            string shapeId,
            Mesh mesh,
            Color linearColor,
            float smoothness,
            float heightRatio,
            out Texture2D texture)
        {
            texture = null;
            if (!EnsureStudio()) return false;

            RenderTexture previousActive = RenderTexture.active;
            bool wasActive = rigRoot.gameObject.activeSelf;
            try
            {
                beadFilter.sharedMesh = mesh;
                beadObject.transform.localScale = new Vector3(1f, heightRatio, 1f);
                beadObject.transform.localRotation = Quaternion.Euler(0f, -20f, 0f);
                beadProperties.Clear();
                beadProperties.SetColor(BaseColorId, linearColor);
                beadProperties.SetFloat(SmoothnessId, smoothness);
                beadRenderer.SetPropertyBlock(beadProperties);

                studioCamera.aspect = 1f;
                studioCamera.targetTexture = studioTarget;
                studioCamera.transform.localPosition = CameraLocalPosition;
                studioCamera.transform.LookAt(rigRoot.position, Vector3.up);

                var request = new UniversalRenderPipeline.SingleCameraRequest
                {
                    destination = studioTarget,
                };
                if (!RenderPipeline.SupportsRenderRequest(studioCamera, request))
                {
                    MarkStudioUnavailable("URP の SingleCameraRequest に対応していません。");
                    return false;
                }

                rigRoot.gameObject.SetActive(true);
                RenderPipeline.SubmitRenderRequest(studioCamera, request);

                RenderTexture.active = studioTarget;
                texture = new Texture2D(
                    ThumbnailResolution,
                    ThumbnailResolution,
                    TextureFormat.RGBA32,
                    mipChain: false,
                    linear: false)
                {
                    name = $"BeadThumb_{shapeId}",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                texture.ReadPixels(new Rect(0f, 0f, ThumbnailResolution, ThumbnailResolution), 0, 0, recalculateMipMaps: false);
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                return true;
            }
            catch (Exception error)
            {
                if (texture != null)
                {
                    CoreUtils.Destroy(texture);
                    texture = null;
                }
                if (!warnedStudioFailure)
                {
                    warnedStudioFailure = true;
                    Debug.LogWarning($"[粒サムネイル] 描画に失敗したため色スウォッチへフォールバックします。{error.Message}");
                }
                return false;
            }
            finally
            {
                if (studioCamera != null)
                    studioCamera.targetTexture = null;
                RenderTexture.active = previousActive;
                if (rigRoot != null)
                    rigRoot.gameObject.SetActive(wasActive);
            }
        }

        private void MarkStudioUnavailable(string reason)
        {
            studioUnavailable = true;
            if (!warnedStudioFailure)
            {
                warnedStudioFailure = true;
                Debug.LogWarning($"[粒サムネイル] スタジオを初期化できないため色スウォッチへフォールバックします。{reason}");
            }
        }

        private void DisposeStudio()
        {
            if (studioCamera != null)
                studioCamera.targetTexture = null;
            if (rigRoot != null)
            {
                CoreUtils.Destroy(rigRoot.gameObject);
                rigRoot = null;
            }
            studioCamera = null;
            beadObject = null;
            beadFilter = null;
            beadRenderer = null;
            if (studioTarget != null)
            {
                studioTarget.Release();
                CoreUtils.Destroy(studioTarget);
                studioTarget = null;
            }
            if (beadMaterial != null)
            {
                CoreUtils.Destroy(beadMaterial);
                beadMaterial = null;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;

            foreach (CacheEntry entry in cache.Values)
            {
                if (entry.Result.Texture != null)
                    CoreUtils.Destroy(entry.Result.Texture);
            }
            cache.Clear();
            lruOrder.Clear();
            DisposeStudio();
        }
    }
}
