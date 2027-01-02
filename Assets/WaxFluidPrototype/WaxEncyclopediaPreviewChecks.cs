#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目344/360：図鑑3Dプレビュー（その場オーバーレイ生成・モデル配置・無制限ドラッグ回転・カメラ不変・読み込み失敗案内）。
    internal static class WaxEncyclopediaPreviewChecks
    {
        private const float PoseTolerance = 1e-4f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("図鑑3Dプレビュー", 0f) == true) yield break;

            Scene previewScene = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            WaxEncyclopediaPreviewSession session = null;
            try
            {
                Require(previewScene.IsValid() && previewScene.isLoaded,
                    "344 検証用の一時プレビューシーンを作成できませんでした。");

                root = new GameObject("344 encyclopedia preview check");
                SceneManager.MoveGameObjectToScene(root, previewScene);

                var cameraObject = new GameObject("344 Test Camera", typeof(Camera));
                cameraObject.transform.SetParent(root.transform, false);
                var camera = cameraObject.GetComponent<Camera>();

                session = new WaxEncyclopediaPreviewSession();

                foreach (var step in CheckOpenFitAndOverlay(root.transform, camera, session, onJudgmentLine))
                    yield return step;
                yield return null;

                if (reportProgress?.Invoke("無制限ドラッグ回転・カメラ不変", 0.45f) == true) yield break;
                foreach (var step in CheckRotationAndOrthoPreservation(root.transform, camera, session, onJudgmentLine))
                    yield return step;
                yield return null;

                if (reportProgress?.Invoke("読み込み失敗時の案内表示", 0.8f) == true) yield break;
                foreach (var step in CheckLoadFailureHandling(root.transform, camera, session, onJudgmentLine))
                    yield return step;
            }
            finally
            {
                session?.Dispose();
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                if (previewScene.IsValid()) EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        private static IEnumerable<object> CheckOpenFitAndOverlay(
            Transform parent,
            Camera camera,
            WaxEncyclopediaPreviewSession session,
            Action<string> onJudgmentLine)
        {
            var entry = WaxModelCatalog.Find(304);
            Require(entry != null, "344 サンプル項目304（万華鏡・炉）が見つかりません。");

            Vector3 initialPos = new(120f, 380f, -640f);
            Quaternion initialRot = Quaternion.Euler(24f, -15f, 0f);
            int initialMask = camera.cullingMask;
            camera.orthographic = false;
            camera.fieldOfView = 58f;
            camera.nearClipPlane = 5f;
            camera.farClipPlane = 10000f;
            camera.transform.SetPositionAndRotation(initialPos, initialRot);

            Task<bool> openTask = session.TryOpenAsync(entry, parent, camera);
            while (!openTask.IsCompleted) yield return null;
            Require(openTask.GetAwaiter().GetResult(),
                "344 サンプル項目304のプレビュー開始に失敗しました。");
            Require(WaxModelCatalog.IsModelCached(304),
                "344 サンプル項目304がモデルキャッシュに保持されていません。");
            Require(session.Phase == WaxShopInspectionPhase.Inspecting && session.IsActive && session.IsInspecting,
                "344 プレビュー開始直後が Inspecting 状態になっていません。");
            Require(session.ActiveEntry == entry,
                "344 ActiveEntry が選択項目304と一致しません。");

            // カメラが移動・回転・投影変更されていないこと。
            Require(Vector3.Distance(camera.transform.position, initialPos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, initialRot) < 0.05f
                && !camera.orthographic
                && Mathf.Abs(camera.fieldOfView - 58f) < PoseTolerance
                && Mathf.Abs(camera.nearClipPlane - 5f) < PoseTolerance
                && Mathf.Abs(camera.farClipPlane - 10000f) < PoseTolerance,
                "344 プレビュー開始後にメインカメラの位置・向き・投影が変化しています。");

            // オーバーレイ構成（URP Overlayカメラ・半透明黒背景・スポットライト・コライダー無し）。
            Transform overlayRoot = session.OverlayRoot;
            Camera overlayCamera = session.OverlayCamera;
            Renderer backdrop = session.BackdropRenderer;
            Require(overlayRoot != null && overlayRoot.gameObject.activeSelf && overlayCamera != null && backdrop != null,
                "344 実行時プレビューオーバーレイが生成または有効化されていません。");
            var overlayData = overlayCamera.GetUniversalAdditionalCameraData();
            var baseData = camera.GetUniversalAdditionalCameraData();
            int layerBit = 1 << WaxPreviewOverlay.PreviewLayer;
            Require(overlayCamera.enabled
                && overlayData != null && overlayData.renderType == CameraRenderType.Overlay
                && baseData != null && baseData.cameraStack.Contains(overlayCamera)
                && overlayCamera.cullingMask == layerBit
                && (camera.cullingMask & layerBit) == 0,
                "344 オーバーレイカメラの URP 設定または cameraStack / cullingMask が不正です。");
            var backdropMat = backdrop.sharedMaterial;
            Color backdropColor = backdropMat != null && backdropMat.HasProperty("_BaseColor")
                ? backdropMat.GetColor("_BaseColor")
                : Color.clear;
            Require(backdrop.gameObject.layer == WaxPreviewOverlay.PreviewLayer
                && backdropMat != null
                && backdropMat.renderQueue == (int)RenderQueue.Background
                && backdropColor.r <= 0.01f && backdropColor.g <= 0.01f && backdropColor.b <= 0.01f
                && backdropColor.a > 0f && backdropColor.a < 1f
                && Mathf.Abs(backdropColor.a - WaxPreviewOverlay.OverlayBackdropAlpha) < 0.01f,
                $"344 半透明黒オーバーレイ背景の設定が不正です: color={backdropColor}, queue={backdropMat?.renderQueue}");
            Require(overlayRoot.Find(WaxPreviewOverlay.KeyLightName)?.GetComponent<Light>()?.type == LightType.Spot,
                "344 プレビューオーバーレイにスポットライトが揃っていません。");
            Require(overlayRoot.GetComponentsInChildren<Collider>(true).Length == 0,
                "344 プレビューオーバーレイまたはモデル複製にコライダーが残っています。");

            // モデル配置・専用レイヤー・バウンズ自動フィット。
            Transform pivot = session.PreviewPivot;
            Require(pivot != null && overlayRoot.Find(WaxPreviewOverlay.PivotName) == pivot,
                "344 モデルピボットがオーバーレイに置かれていません。");
            RequireAllOnLayer(pivot, WaxPreviewOverlay.PreviewLayer, "344 サンプル304");
            var bounds = WaxLayoutMarkers.MeasureLocalBounds(pivot, overlayRoot);
            float maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            Require(maxExtent > 1f && maxExtent <= WaxEncyclopediaPreview.DefaultModelSizeMm + 1f,
                $"344 フィット後のモデルサイズが不正です: {bounds.size}");
            Require(bounds.center.magnitude < 1f,
                $"344 モデル中心がピボット原点に揃っていません: {bounds.center}");

            // 終了して片付け・カメラ不変を確認。
            session.Close();
            Require(session.Phase == WaxShopInspectionPhase.Idle
                && !session.IsActive
                && session.ActiveEntry == null
                && session.PreviewPivot == null
                && !overlayRoot.gameObject.activeSelf
                && !overlayCamera.enabled
                && !baseData.cameraStack.Contains(overlayCamera)
                && camera.cullingMask == initialMask
                && overlayRoot.Find(WaxPreviewOverlay.PivotName) == null,
                "344 終了後の状態リセットまたはモデル破棄・オーバーレイ解除が不完全です。");
            Require(Vector3.Distance(camera.transform.position, initialPos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, initialRot) < 0.05f,
                "344 透視カメラの位置・向きが変化しています。");

            onJudgmentLine?.Invoke("PASS 344 サンプル304でその場オーバーレイ・半透明黒背景・自動フィット・カメラ不変");
        }

        private static IEnumerable<object> CheckRotationAndOrthoPreservation(
            Transform parent,
            Camera camera,
            WaxEncyclopediaPreviewSession session,
            Action<string> onJudgmentLine)
        {
            // 図鑑選択状態がプレビュー往復で維持されること、および平行投影カメラが一切変化しないこと。
            var encyclopedia = new WaxModelEncyclopedia();
            encyclopedia.Select(1);
            WaxModelEntry entry = encyclopedia.Selected;
            Require(entry != null && entry.Number == 1, "344 サンプル項目1が見つかりません。");

            Vector3 orthoPos = new(58f, 52f, -72f);
            Quaternion orthoRot = Quaternion.Euler(35f, -38f, 0f);
            int initialMask = camera.cullingMask;
            camera.orthographic = true;
            camera.orthographicSize = 49f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 200f;
            camera.transform.SetPositionAndRotation(orthoPos, orthoRot);

            Task<bool> openTask = session.TryOpenAsync(entry, parent, camera);
            while (!openTask.IsCompleted) yield return null;
            Require(openTask.GetAwaiter().GetResult(),
                "344 サンプル項目1のプレビュー開始に失敗しました。");
            Require(session.IsInspecting
                && camera.orthographic
                && Mathf.Abs(camera.orthographicSize - 49f) < PoseTolerance
                && Mathf.Abs(camera.nearClipPlane - 0.1f) < PoseTolerance
                && Mathf.Abs(camera.farClipPlane - 200f) < PoseTolerance
                && Vector3.Distance(camera.transform.position, orthoPos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, orthoRot) < 0.05f,
                "344 プレビュー中に平行投影カメラの設定または位置・向きが変化しています。");

            // 無制限ドラッグ回転（ピッチ±60°クランプ撤廃・ヨー360°超自由回転）。
            Quaternion initialModelRot = session.PreviewPivot.localRotation;
            session.ApplyDrag(new Vector2(200f, 50f));
            Require(Quaternion.Angle(initialModelRot, session.PreviewPivot.localRotation) > 1f,
                "344 ドラッグ入力でモデル回転が変化していません。");

            session.ApplyDrag(new Vector2(-200f, 950f));
            float expectedUpPitch = 1000f * WaxShopInspection.DragSensitivityDegreesPerPixel;
            Require(session.ModelPitchDegrees > 90f
                && Quaternion.Angle(session.PreviewPivot.localRotation, Quaternion.AngleAxis(expectedUpPitch, Vector3.right)) < 0.05f,
                $"344 ピッチ上方向の無制限回転が不正です: pitch={session.ModelPitchDegrees}, expected={expectedUpPitch}");

            session.ApplyDrag(new Vector2(0f, -2000f));
            float expectedDownPitch = -1000f * WaxShopInspection.DragSensitivityDegreesPerPixel;
            Require(session.ModelPitchDegrees < -90f
                && Quaternion.Angle(session.PreviewPivot.localRotation, Quaternion.AngleAxis(expectedDownPitch, Vector3.right)) < 0.05f,
                $"344 ピッチ下方向の無制限回転が不正です: pitch={session.ModelPitchDegrees}, expected={expectedDownPitch}");

            session.ApplyDrag(new Vector2(-1500f, 0f));
            Require(Mathf.Abs(session.ModelYawDegrees) > 360f,
                $"344 ヨーが 360° を超えて自由に回転しません: {session.ModelYawDegrees}");

            // 終了 → 平行投影カメラ不変・オーバーレイ解除・図鑑選択維持。
            session.Close();
            var baseData = camera.GetUniversalAdditionalCameraData();
            Require(session.Phase == WaxShopInspectionPhase.Idle
                && session.PreviewPivot == null
                && !session.OverlayRoot.gameObject.activeSelf
                && !baseData.cameraStack.Contains(session.OverlayCamera)
                && camera.cullingMask == initialMask,
                "344 終了後の後片付けが不完全です。");
            Require(camera.orthographic
                && Mathf.Abs(camera.orthographicSize - 49f) < PoseTolerance
                && Mathf.Abs(camera.nearClipPlane - 0.1f) < PoseTolerance
                && Mathf.Abs(camera.farClipPlane - 200f) < PoseTolerance
                && Vector3.Distance(camera.transform.position, orthoPos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, orthoRot) < 0.05f,
                "344 平行投影カメラの投影設定または位置・向きが変化しています。");
            Require(encyclopedia.Selected == entry,
                "344 プレビュー終了後に図鑑の選択項目が維持されていません。");

            onJudgmentLine?.Invoke("PASS 344 無制限ドラッグ回転（ピッチ±90°超・ヨー360°超）・平行投影カメラ不変・選択維持");
        }

        private static IEnumerable<object> CheckLoadFailureHandling(
            Transform parent,
            Camera camera,
            WaxEncyclopediaPreviewSession session,
            Action<string> onJudgmentLine)
        {
            Vector3 savedPos = new(10f, 20f, -30f);
            Quaternion savedRot = Quaternion.Euler(12f, 34f, 0f);
            camera.orthographic = true;
            camera.orthographicSize = 32f;
            camera.transform.SetPositionAndRotation(savedPos, savedRot);
            var baseData = camera.GetUniversalAdditionalCameraData();

            // (a) 項目350で27番が収録済みのため、実在しない欠番9999を既定ローダ経由で開く。
            const int missingNumber = 9999;
            Require(WaxModelCatalog.Find(missingNumber) == null && !WaxModelCatalog.HasModelFile(missingNumber),
                "344 欠番確認用の9999番が実在しています。");
            var missingEntry = new WaxModelEntry(
                missingNumber, "欠番確認", "存在しないモデル", WaxModelCategory.Other, "missing/9999.glb", null);
            Task<bool> missingTask = session.TryOpenAsync(missingEntry, parent, camera);
            while (!missingTask.IsCompleted) yield return null;
            bool openedMissing = missingTask.GetAwaiter().GetResult();
            Require(!openedMissing
                && !session.IsActive
                && session.Phase == WaxShopInspectionPhase.Idle
                && session.ErrorMessage == WaxEncyclopediaPreview.LoadFailedMessage
                && session.PreviewPivot == null
                && (session.OverlayCamera == null || !baseData.cameraStack.Contains(session.OverlayCamera))
                && Vector3.Distance(camera.transform.position, savedPos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, savedRot) < 0.05f
                && camera.orthographic,
                "344 欠番9999の読み込み失敗時に案内表示または状態維持が不正です。");

            // (b) 実在項目304に対し失敗ローダ（null返却）を渡した読み込み口分岐を検証。
            var validEntry = WaxModelCatalog.Find(304);
            Task<bool> nullLoaderTask = session.TryOpenAsync(
                validEntry, parent, camera, modelLoader: (_, _, _) => Task.FromResult<GameObject>(null));
            while (!nullLoaderTask.IsCompleted) yield return null;
            bool openedNullLoader = nullLoaderTask.GetAwaiter().GetResult();
            Require(!openedNullLoader
                && !session.IsActive
                && session.Phase == WaxShopInspectionPhase.Idle
                && session.ErrorMessage == WaxEncyclopediaPreview.LoadFailedMessage
                && session.PreviewPivot == null
                && (session.OverlayCamera == null || !baseData.cameraStack.Contains(session.OverlayCamera))
                && Vector3.Distance(camera.transform.position, savedPos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, savedRot) < 0.05f
                && camera.orthographic,
                "344 ローダnull返却分岐の読み込み失敗時に案内表示または状態維持が不正です。");

            onJudgmentLine?.Invoke("PASS 344 読み込み失敗（欠番9999実ロード＋ローダnull分岐）で例外なく案内表示・オーバーレイ未接続・カメラ不変");
        }

        private static void RequireAllOnLayer(Transform root, int expectedLayer, string label)
        {
            Require(root != null && root.gameObject.layer == expectedLayer,
                $"{label} の {root?.name ?? "null"} がレイヤー {expectedLayer} にありません。");
            for (int i = 0; i < root.childCount; i++)
                RequireAllOnLayer(root.GetChild(i), expectedLayer, label);
        }
    }
}
#endif
