using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 図鑑3Dプレビュー（項目344/360）：339と同じその場オーバーレイ方式の純粋ヘルパと定数。
    // 静的初期化子から Resources.Load は呼ばないこと。
    internal static class WaxEncyclopediaPreview
    {
        internal const float OverlayOriginY = -4000f;
        internal static readonly Vector3 OverlayOrigin = new(0f, OverlayOriginY, 0f);
        internal const float DefaultModelSizeMm = WaxShopController.DefaultInspectModelSizeMm;

        internal const string OpenButtonLabel = "3Dで見る";
        internal const string CloseButtonLabel = "戻る（Esc）";
        internal const string DragHintLabel = WaxPreviewOverlay.DragHintLabel;
        internal const string LoadFailedMessage = "モデルを読み込めませんでした";

        internal static string FormatItemLabel(WaxModelEntry entry)
            => entry == null ? "" : $"{entry.Number:D3}　{entry.Series} ／ {entry.Name}";

        internal static void StripColliders(GameObject root) => WaxShopInspection.StripColliders(root);

        internal static Transform FitModelInstance(
            Transform overlayRigRoot,
            WaxModelEntry entry,
            GameObject instance,
            float modelSizeMm)
        {
            if (overlayRigRoot == null || entry == null || instance == null) return null;

            float clampedSize = Mathf.Max(10f, modelSizeMm);
            var pivot = new GameObject(WaxPreviewOverlay.PivotName).transform;
            pivot.SetParent(overlayRigRoot, false);
            pivot.localPosition = Vector3.zero;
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
            WaxPreviewOverlay.SetLayerRecursively(pivot, WaxPreviewOverlay.PreviewLayer);
            return pivot;
        }
    }

    internal sealed class WaxEncyclopediaPreviewSession : IDisposable
    {
        private WaxPreviewOverlay overlay;
        private int openRequestId;
        private CancellationTokenSource activeLoadCts;
        private float modelYawDegrees;
        private float modelPitchDegrees;
        private Quaternion modelRotation = Quaternion.identity;

        internal WaxShopInspectionPhase Phase { get; private set; } = WaxShopInspectionPhase.Idle;
        internal bool IsLoading { get; private set; }
        internal bool IsActive => Phase == WaxShopInspectionPhase.Inspecting;
        internal bool IsInspecting => IsActive;

        internal WaxModelEntry ActiveEntry { get; private set; }
        internal string ErrorMessage { get; private set; }
        internal Transform OverlayRoot => overlay?.RigRoot;
        internal Camera OverlayCamera => overlay?.OverlayCamera;
        internal Renderer BackdropRenderer => overlay?.BackdropRenderer;
        internal Transform PreviewPivot => overlay?.PreviewPivot;
        internal float ModelYawDegrees => modelYawDegrees;
        internal float ModelPitchDegrees => modelPitchDegrees;
        internal Quaternion ModelRotation => modelRotation;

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
            overlay ??= new WaxPreviewOverlay(parent, WaxEncyclopediaPreview.OverlayOrigin);
            overlay.ClearModel();
            overlay.Show(camera, modelSizeMm);

            Transform pivot = WaxEncyclopediaPreview.FitModelInstance(overlay.RigRoot, entry, instance, modelSizeMm);
            if (pivot == null)
            {
                WaxShopInspection.DestroyObject(instance);
                ErrorMessage = WaxEncyclopediaPreview.LoadFailedMessage;
                if (!IsActive) overlay.Hide();
                return false;
            }

            overlay.SetModelPivot(pivot);
            ActiveEntry = entry;
            modelYawDegrees = 0f;
            modelPitchDegrees = 0f;
            modelRotation = Quaternion.identity;
            pivot.localRotation = modelRotation;
            Phase = WaxShopInspectionPhase.Inspecting;
            return true;
        }

        internal void ApplyDrag(Vector2 mouseDelta)
        {
            if (!IsInspecting) return;
            WaxPreviewOverlay.AccumulateFreeDrag(
                mouseDelta,
                ref modelYawDegrees,
                ref modelPitchDegrees,
                ref modelRotation);
            if (PreviewPivot != null) PreviewPivot.localRotation = modelRotation;
        }

        internal void Close()
        {
            CancelPendingLoad();
            if (!IsActive) return;

            Phase = WaxShopInspectionPhase.Idle;
            ActiveEntry = null;
            modelYawDegrees = 0f;
            modelPitchDegrees = 0f;
            modelRotation = Quaternion.identity;
            overlay?.Hide();
        }

        internal void CancelImmediate() => Close();

        public void Dispose()
        {
            CancelPendingLoad();
            if (IsActive) Close();
            overlay?.Dispose();
            overlay = null;
        }
    }
}
