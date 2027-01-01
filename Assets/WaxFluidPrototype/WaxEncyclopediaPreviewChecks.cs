#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目344：図鑑3Dプレビュー（実行時ステージ生成・モデル配置・ドラッグ回転・カメラ復帰・読み込み失敗案内）。
    internal static class WaxEncyclopediaPreviewChecks
    {
        private const float Tolerance = 1e-3f;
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

                foreach (var step in CheckOpenFitAndTransition(root.transform, camera, session, onJudgmentLine))
                    yield return step;
                yield return null;

                if (reportProgress?.Invoke("ドラッグ回転・カメラ復帰", 0.45f) == true) yield break;
                foreach (var step in CheckRotationAndRestore(root.transform, camera, session, onJudgmentLine))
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

        private static IEnumerable<object> CheckOpenFitAndTransition(
            Transform parent,
            Camera camera,
            WaxEncyclopediaPreviewSession session,
            Action<string> onJudgmentLine)
        {
            var entry = WaxModelCatalog.Find(304);
            Require(entry != null, "344 サンプル項目304（万華鏡・炉）が見つかりません。");

            Vector3 initialPos = new(120f, 380f, -640f);
            Quaternion initialRot = Quaternion.Euler(24f, -15f, 0f);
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
            Require(session.Phase == WaxShopInspectionPhase.Entering && session.IsActive,
                "344 プレビュー開始直後が Entering 状態になっていません。");
            Require(session.ActiveEntry == entry,
                "344 ActiveEntry が選択項目304と一致しません。");

            // ステージ構成（暗い背板・台座・スポットライト・コライダー無し）。
            Transform stage = parent.Find(WaxEncyclopediaPreview.StageName);
            Require(stage != null && stage.gameObject.activeSelf,
                "344 実行時プレビューステージが生成または有効化されていません。");
            Require(stage.Find(WaxEncyclopediaPreview.BackboardName) != null
                && stage.Find(WaxEncyclopediaPreview.PedestalName) != null
                && stage.Find(WaxEncyclopediaPreview.SpotlightName)?.GetComponent<Light>()?.type == LightType.Spot,
                "344 プレビューステージに背板・台座・スポットライトが揃っていません。");
            Require(stage.GetComponentsInChildren<Collider>(true).Length == 0,
                "344 プレビューステージまたはモデル複製にコライダーが残っています。");

            // モデル配置とバウンズ自動フィット。
            Transform pivot = session.PreviewPivot;
            Require(pivot != null && stage.Find(WaxEncyclopediaPreview.PivotName) == pivot,
                "344 モデルピボットがステージに置かれていません。");
            var bounds = WaxLayoutMarkers.MeasureLocalBounds(pivot, stage);
            float maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            Require(maxExtent > 1f && maxExtent <= WaxEncyclopediaPreview.DefaultModelSizeMm + 1f,
                $"344 フィット後のモデルサイズが不正です: {bounds.size}");
            float expectedPivotY = WaxShopInspection.ComputePivotLocalY(WaxEncyclopediaPreview.DefaultModelSizeMm);
            Require(Mathf.Abs(bounds.center.x) < 1f
                && Mathf.Abs(bounds.center.y - expectedPivotY) < 1f
                && Mathf.Abs(bounds.center.z) < 1f,
                $"344 モデル中心がピボットに揃っていません: {bounds.center}");

            // smoothstep 中間値（t=0.5 → s=0.5）。
            var (stagePos, stageRot) = WaxEncyclopediaPreview.ComputeStageCameraWorldTransform(
                parent, WaxEncyclopediaPreview.DefaultModelSizeMm);
            session.Advance(WaxEncyclopediaPreview.DefaultTransitionSeconds * 0.5f);
            Vector3 expectedMidPos = Vector3.Lerp(initialPos, stagePos, 0.5f);
            Require(Vector3.Distance(camera.transform.position, expectedMidPos) < Tolerance,
                $"344 smoothstep 中間位置が不正です: actual={camera.transform.position}, expected={expectedMidPos}");

            // 到着。
            session.Advance(WaxEncyclopediaPreview.DefaultTransitionSeconds * 0.5f);
            Require(session.Phase == WaxShopInspectionPhase.Inspecting
                && Vector3.Distance(camera.transform.position, stagePos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, stageRot) < 0.05f,
                "344 プレビューステージ正面カメラに到達していません。");

            // 終了して片付けを確認。
            session.BeginExit();
            Require(session.Phase == WaxShopInspectionPhase.Exiting,
                "344 終了開始直後が Exiting 状態になっていません。");
            Require(session.Advance(WaxEncyclopediaPreview.DefaultTransitionSeconds),
                "344 退出完了時に Advance が true を返しませんでした。");
            Require(session.Phase == WaxShopInspectionPhase.Idle
                && !session.IsActive
                && session.ActiveEntry == null
                && session.PreviewPivot == null
                && !stage.gameObject.activeSelf
                && stage.Find(WaxEncyclopediaPreview.PivotName) == null,
                "344 終了後の状態リセットまたはモデル破棄が不完全です。");
            Require(Vector3.Distance(camera.transform.position, initialPos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, initialRot) < 0.05f,
                "344 透視カメラの位置・向きが完全復元されていません。");

            onJudgmentLine?.Invoke("PASS 344 サンプル304でステージ生成・モデル配置・自動フィット・smoothstep遷移・透視カメラ復帰");
        }

        private static IEnumerable<object> CheckRotationAndRestore(
            Transform parent,
            Camera camera,
            WaxEncyclopediaPreviewSession session,
            Action<string> onJudgmentLine)
        {
            // 図鑑選択状態がプレビュー往復で維持されること、および平行投影カメラが完全復元されること。
            var encyclopedia = new WaxModelEncyclopedia();
            encyclopedia.Select(1);
            WaxModelEntry entry = encyclopedia.Selected;
            Require(entry != null && entry.Number == 1, "344 サンプル項目1が見つかりません。");

            Vector3 orthoPos = new(58f, 52f, -72f);
            Quaternion orthoRot = Quaternion.Euler(35f, -38f, 0f);
            camera.orthographic = true;
            camera.orthographicSize = 49f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 200f;
            camera.transform.SetPositionAndRotation(orthoPos, orthoRot);

            Task<bool> openTask = session.TryOpenAsync(entry, parent, camera, transitionSeconds: 0f);
            while (!openTask.IsCompleted) yield return null;
            Require(openTask.GetAwaiter().GetResult(),
                "344 サンプル項目1の即時プレビュー開始に失敗しました。");
            Require(session.IsInspecting && !camera.orthographic,
                "344 プレビュー中に透視投影へ切り替わっていません。");

            Quaternion initialModelRot = session.PreviewPivot.localRotation;
            session.ApplyDrag(new Vector2(200f, 50f));
            Require(Quaternion.Angle(initialModelRot, session.PreviewPivot.localRotation) > 1f,
                "344 ドラッグ入力でモデル回転が変化していません。");

            // ピッチ上限（+60°）・下限（-60°）クランプ。
            session.ApplyDrag(new Vector2(0f, 1000f));
            float clampedUp = NormalizeSignedAngle(session.PreviewPivot.localRotation.eulerAngles.x);
            Require(Mathf.Abs(clampedUp - WaxShopInspection.MaxInspectPitchDegrees) < 0.05f,
                $"344 ピッチ上限(+60°)クランプが不正です: {clampedUp}");

            session.ApplyDrag(new Vector2(0f, -2000f));
            float clampedDown = NormalizeSignedAngle(session.PreviewPivot.localRotation.eulerAngles.x);
            Require(Mathf.Abs(clampedDown - WaxShopInspection.MinInspectPitchDegrees) < 0.05f,
                $"344 ピッチ下限(-60°)クランプが不正です: {clampedDown}");

            // ヨー自由回転（360°超）。
            session.ApplyDrag(new Vector2(-1500f, 0f));
            Require(Mathf.Abs(session.ModelYawDegrees) > 360f,
                $"344 ヨーが 360° を超えて自由に回転しません: {session.ModelYawDegrees}");

            // 終了 → 平行投影カメラ全項目完全復元・図鑑選択維持。
            session.BeginExit(transitionSeconds: 0f);
            Require(session.Phase == WaxShopInspectionPhase.Idle
                && session.PreviewPivot == null
                && !session.StageRoot.gameObject.activeSelf,
                "344 即時終了後の後片付けが不完全です。");
            Require(camera.orthographic
                && Mathf.Abs(camera.orthographicSize - 49f) < PoseTolerance
                && Mathf.Abs(camera.nearClipPlane - 0.1f) < PoseTolerance
                && Mathf.Abs(camera.farClipPlane - 200f) < PoseTolerance
                && Vector3.Distance(camera.transform.position, orthoPos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, orthoRot) < 0.05f,
                "344 平行投影カメラの投影設定または位置・向きが完全復元されていません。");
            Require(encyclopedia.Selected == entry,
                "344 プレビュー終了後に図鑑の選択項目が維持されていません。");

            onJudgmentLine?.Invoke("PASS 344 ドラッグ回転（変化・ピッチ±60°・ヨー自由360°超）・平行投影カメラ完全復元・選択維持");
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
                && Vector3.Distance(camera.transform.position, savedPos) < PoseTolerance
                && Quaternion.Angle(camera.transform.rotation, savedRot) < 0.05f
                && camera.orthographic,
                "344 ローダnull返却分岐の読み込み失敗時に案内表示または状態維持が不正です。");

            onJudgmentLine?.Invoke("PASS 344 読み込み失敗（欠番9999実ロード＋ローダnull分岐）で例外なく案内表示・カメラ不変");
        }

        private static float NormalizeSignedAngle(float angle)
        {
            float a = Mathf.Repeat(angle, 360f);
            return a > 180f ? a - 360f : a;
        }
    }
}
#endif
