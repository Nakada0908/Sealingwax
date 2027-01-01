#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxStepCameraChecks
    {
        private const float Tolerance = 1e-3f;

        private static readonly WaxStepCameraStopId[] NonHomeStops =
        {
            WaxStepCameraStopId.LoadBeads,
            WaxStepCameraStopId.Melt,
            WaxStepCameraStopId.Pour,
            WaxStepCameraStopId.Press,
            WaxStepCameraStopId.Cool,
            WaxStepCameraStopId.Release,
            WaxStepCameraStopId.Blending,
        };

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ステップ連動カメラ（対応表・ストップ計算・ホーム一致・イージング・Inspector）", 0f) == true)
                yield break;

            CheckStepStopTableCompleteness(onJudgmentLine);
            CheckStopsAndMarkerTracking(onJudgmentLine);
            CheckHomeStopMatchesViewpointMarker(onJudgmentLine);
            CheckEasingAndController(onJudgmentLine);
            CheckInspectorSerializeFields(onJudgmentLine);
            yield return null;
        }

        private static void CheckStepStopTableCompleteness(Action<string> onJudgmentLine)
        {
            var allSteps = (WaxWorkStep[])Enum.GetValues(typeof(WaxWorkStep));
            Require(allSteps.Length == WaxWorkFlow.StepCount,
                $"337 WaxWorkStep の要素数が {WaxWorkFlow.StepCount} ではありません: {allSteps.Length}");
            Require(WaxStepCameras.StepStopTable.Length == allSteps.Length,
                $"337 StepStopTable 件数が {allSteps.Length} ではありません: {WaxStepCameras.StepStopTable.Length}");

            var seenSteps = new HashSet<WaxWorkStep>();
            var seenStops = new HashSet<WaxStepCameraStopId>();
            for (int i = 0; i < WaxStepCameras.StepStopTable.Length; i++)
            {
                var (step, stop) = WaxStepCameras.StepStopTable[i];
                Require(seenSteps.Add(step), $"337 StepStopTable にステップ {step} が重複しています。");
                Require(seenStops.Add(stop), $"337 StepStopTable にストップ {stop} が重複しています。");
                Require(stop != WaxStepCameraStopId.Home && stop != WaxStepCameraStopId.Blending,
                    $"337 ステップ {step} が非作業ストップ {stop} に割り当てられています。");
            }

            for (int i = 0; i < allSteps.Length; i++)
            {
                WaxWorkStep step = allSteps[i];
                Require(WaxStepCameras.TryGetStopForStep(step, out WaxStepCameraStopId stopId),
                    $"337 ステップ {step} が対応表に存在しません。");
                Require(WaxStepCameras.StopForStep(step) == stopId,
                    $"337 StopForStep({step}) が TryGetStopForStep と不一致です。");
            }

            WaxWorkStep unknownStep = (WaxWorkStep)999;
            Require(!WaxStepCameras.TryGetStopForStep(unknownStep, out _),
                "337 未知の WaxWorkStep で TryGetStopForStep が true を返しました。");
            bool threw = false;
            try
            {
                WaxStepCameras.StopForStep(unknownStep);
            }
            catch (ArgumentOutOfRangeException)
            {
                threw = true;
            }
            Require(threw, "337 未知の WaxWorkStep で StopForStep が例外を投げませんでした。");

            onJudgmentLine?.Invoke($"PASS 337 ステップ→ストップ対応表が完全（全{allSteps.Length}ステップ・重複なし・未知値ガード）");
        }

        private static void CheckStopsAndMarkerTracking(Action<string> onJudgmentLine)
        {
            VerifyAllNonHomeStops(WaxLayoutSnapshot.Default, "既定レイアウト");

            // 相対位置関係（④押すが作業マット系で最近接、⑤冷やすが④より遠く、⑥外すが低い角度、③注ぐが最も急）。
            WaxStepCameraStop pour = WaxStepCameras.ComputeStop(WaxLayoutSnapshot.Default, WaxStepCameraStopId.Pour);
            WaxStepCameraStop press = WaxStepCameras.ComputeStop(WaxLayoutSnapshot.Default, WaxStepCameraStopId.Press);
            WaxStepCameraStop cool = WaxStepCameras.ComputeStop(WaxLayoutSnapshot.Default, WaxStepCameraStopId.Cool);
            WaxStepCameraStop release = WaxStepCameras.ComputeStop(WaxLayoutSnapshot.Default, WaxStepCameraStopId.Release);

            float pourDist = Vector3.Distance(pour.Position, pour.LookTarget);
            float pressDist = Vector3.Distance(press.Position, press.LookTarget);
            float coolDist = Vector3.Distance(cool.Position, cool.LookTarget);
            float releaseDist = Vector3.Distance(release.Position, release.LookTarget);

            Require(pressDist < pourDist && pressDist < coolDist && pressDist < releaseDist,
                $"337 ④押すが作業マット系ストップで最近接ではありません: press={pressDist:F1}, pour={pourDist:F1}, cool={coolDist:F1}, release={releaseDist:F1}");
            Require(coolDist > pressDist,
                $"337 ⑤冷やすが④押すより引いた位置になっていません: cool={coolDist:F1} <= press={pressDist:F1}");
            Require(release.BasePitchDegrees < press.BasePitchDegrees && release.BasePitchDegrees < cool.BasePitchDegrees,
                $"337 ⑥外すの見下ろし角が④/⑤より低くありません: release={release.BasePitchDegrees:F1}, press={press.BasePitchDegrees:F1}, cool={cool.BasePitchDegrees:F1}");
            Require(pour.BasePitchDegrees > press.BasePitchDegrees
                && pour.BasePitchDegrees > cool.BasePitchDegrees
                && pour.BasePitchDegrees > release.BasePitchDegrees,
                $"337 ③注ぐの見下ろし角が最も急ではありません: pour={pour.BasePitchDegrees:F1}");

            // マーカー移動後の追従検証。
            Scene previewScene = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            GameObject parent = null;
            try
            {
                Require(previewScene.IsValid() && previewScene.isLoaded,
                    "337 検証用の一時プレビューシーンを作成できませんでした。");

                root = WaxLayoutMarkers.EnsureMarkersInScene(
                    previewScene,
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out _,
                    out _,
                    recordUndo: false,
                    markSceneDirty: false);

                Vector3 trayDelta = new(-25f, 0f, 18f);
                Vector3 furnaceDelta = new(-30f, 0f, 22f);
                Vector3 matDelta = new(40f, 0f, -15f);

                MoveMarker(root, WaxLayoutMarkers.WaxTrayMarkerName, trayDelta);
                MoveMarker(root, WaxLayoutMarkers.FurnaceMarkerName, furnaceDelta);
                MoveMarker(root, WaxLayoutMarkers.WorkMatMarkerName, matDelta);

                parent = new GameObject("337 marker tracking check");
                SceneManager.MoveGameObjectToScene(parent, previewScene);
                WaxLayoutSnapshot movedLayout = WaxLayoutMarkers.ResolveFromScene(parent.transform);

                VerifyAllNonHomeStops(movedLayout, "マーカー移動後");

                VerifyShift(WaxLayoutSnapshot.Default, movedLayout, WaxStepCameraStopId.LoadBeads, (trayDelta + furnaceDelta) * 0.5f);
                VerifyShift(WaxLayoutSnapshot.Default, movedLayout, WaxStepCameraStopId.Melt, furnaceDelta);
                VerifyShift(WaxLayoutSnapshot.Default, movedLayout, WaxStepCameraStopId.Pour, matDelta);
                VerifyShift(WaxLayoutSnapshot.Default, movedLayout, WaxStepCameraStopId.Press, matDelta);
                VerifyShift(WaxLayoutSnapshot.Default, movedLayout, WaxStepCameraStopId.Cool, matDelta);
                VerifyShift(WaxLayoutSnapshot.Default, movedLayout, WaxStepCameraStopId.Release, matDelta);
                VerifyShift(WaxLayoutSnapshot.Default, movedLayout, WaxStepCameraStopId.Blending, furnaceDelta);
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                if (parent != null) UnityEngine.Object.DestroyImmediate(parent);
                if (previewScene.IsValid()) EditorSceneManager.ClosePreviewScene(previewScene);
            }

            onJudgmentLine?.Invoke(
                $"PASS 337 全6ステップ＋調合ストップの有限性・注視点一致・マーカー追従（press={pressDist:F1}mm < release={releaseDist:F1}mm < pour={pourDist:F1}mm < cool={coolDist:F1}mm）");
        }

        private static void VerifyAllNonHomeStops(WaxLayoutSnapshot layout, string label)
        {
            for (int i = 0; i < NonHomeStops.Length; i++)
            {
                WaxStepCameraStopId stopId = NonHomeStops[i];
                WaxStepCameraStop stop = WaxStepCameras.ComputeStop(layout, stopId);
                Require(IsFinite(stop.Position), $"337 [{label}] {stopId} の位置が有限ではありません: {stop.Position}");
                Require(IsFinite(stop.LookTarget), $"337 [{label}] {stopId} の注視点が有限ではありません: {stop.LookTarget}");
                Require(float.IsFinite(stop.BaseYawDegrees) && float.IsFinite(stop.BasePitchDegrees),
                    $"337 [{label}] {stopId} の基準角が有限ではありません: yaw={stop.BaseYawDegrees}, pitch={stop.BasePitchDegrees}");

                Vector3 expectedCenter = ExpectedStationCenter(layout, stopId);
                Require(Vector3.Distance(stop.LookTarget, expectedCenter) <= Tolerance,
                    $"337 [{label}] {stopId} の注視点が対応ステーション中心と一致しません: {stop.LookTarget} vs {expectedCenter}");
                Require(stop.BasePitchDegrees >= WaxFirstPersonInteractions.SeatedMinPitchDegrees
                    && stop.BasePitchDegrees <= WaxFirstPersonInteractions.SeatedMaxPitchDegrees,
                    $"337 [{label}] {stopId} の見下ろし角が313ピッチ範囲外です: {stop.BasePitchDegrees}");
            }
        }

        private static Vector3 ExpectedStationCenter(WaxLayoutSnapshot layout, WaxStepCameraStopId stopId) => stopId switch
        {
            WaxStepCameraStopId.LoadBeads => (layout.WaxTrayPosition + layout.FurnacePosition) * 0.5f,
            WaxStepCameraStopId.Melt => layout.FurnacePosition,
            WaxStepCameraStopId.Pour => layout.WorkMatCenter,
            WaxStepCameraStopId.Press => layout.WorkMatCenter,
            WaxStepCameraStopId.Cool => layout.WorkMatCenter,
            WaxStepCameraStopId.Release => layout.WorkMatCenter,
            WaxStepCameraStopId.Blending => layout.FurnacePosition,
            _ => throw new ArgumentOutOfRangeException(nameof(stopId), stopId, "想定外のストップIDです。"),
        };

        private static void VerifyShift(
            WaxLayoutSnapshot beforeLayout,
            WaxLayoutSnapshot afterLayout,
            WaxStepCameraStopId stopId,
            Vector3 expectedDelta)
        {
            WaxStepCameraStop before = WaxStepCameras.ComputeStop(beforeLayout, stopId);
            WaxStepCameraStop after = WaxStepCameras.ComputeStop(afterLayout, stopId);
            Vector3 posDelta = after.Position - before.Position;
            Vector3 targetDelta = after.LookTarget - before.LookTarget;
            Require(Vector3.Distance(posDelta, expectedDelta) <= Tolerance
                && Vector3.Distance(targetDelta, expectedDelta) <= Tolerance,
                $"337 {stopId} がマーカー移動に追従していません: posDelta={posDelta}, targetDelta={targetDelta}, expected={expectedDelta}");
        }

        private static void CheckHomeStopMatchesViewpointMarker(Action<string> onJudgmentLine)
        {
            WaxStepCameraStop defaultHome = WaxStepCameras.ComputeStop(WaxLayoutSnapshot.Default, WaxStepCameraStopId.Home);
            Require(Vector3.Distance(defaultHome.Position, WaxEnvironmentLayout.SeatedEyeWorldPosition) <= Tolerance,
                $"337 マーカー不在時のホーム位置が既定座り視点と一致しません: {defaultHome.Position} vs {WaxEnvironmentLayout.SeatedEyeWorldPosition}");
            Require(Vector3.Distance(defaultHome.LookTarget, WaxFirstPersonInteractions.SeatedLookTarget(WaxLayoutSnapshot.Default)) <= Tolerance,
                "337 マーカー不在時のホーム注視点が作業マット中心と一致しません。");
            var (defaultYaw, defaultPitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles(WaxLayoutSnapshot.Default);
            Require(Mathf.Abs(Mathf.DeltaAngle(defaultHome.BaseYawDegrees, defaultYaw)) <= Tolerance
                && Mathf.Abs(defaultHome.BasePitchDegrees - defaultPitch) <= Tolerance,
                "337 マーカー不在時のホーム基準角が既定注視角と一致しません。");

            Scene previewScene = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            GameObject parent = null;
            try
            {
                root = WaxLayoutMarkers.EnsureMarkersInScene(
                    previewScene,
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out _,
                    out _,
                    recordUndo: false,
                    markSceneDirty: false);
                Transform viewpoint = root.transform.Find(WaxLayoutMarkers.ViewpointMarkerName);
                Require(viewpoint != null, "337 視点マーカーが見つかりません。");
                Vector3 movedEye = new(-60f, 360f, -310f);
                viewpoint.localPosition = movedEye;

                parent = new GameObject("337 home marker check");
                SceneManager.MoveGameObjectToScene(parent, previewScene);
                WaxLayoutSnapshot movedLayout = WaxLayoutMarkers.ResolveFromScene(parent.transform);

                WaxStepCameraStop movedHome = WaxStepCameras.ComputeStop(movedLayout, WaxStepCameraStopId.Home);
                Require(Vector3.Distance(movedHome.Position, movedEye) <= Tolerance,
                    $"337 視点マーカー移動後のホーム位置がマーカー位置と一致しません: {movedHome.Position} vs {movedEye}");
                Require(Vector3.Distance(movedHome.LookTarget, WaxFirstPersonInteractions.SeatedLookTarget(movedLayout)) <= Tolerance,
                    "337 視点マーカー移動後のホーム注視点が不一致です。");
                var (movedYaw, movedPitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles(movedLayout);
                Require(Mathf.Abs(Mathf.DeltaAngle(movedHome.BaseYawDegrees, movedYaw)) <= Tolerance
                    && Mathf.Abs(movedHome.BasePitchDegrees - movedPitch) <= Tolerance,
                    "337 視点マーカー移動後のホーム基準角が不一致です。");
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                if (parent != null) UnityEngine.Object.DestroyImmediate(parent);
                if (previewScene.IsValid()) EditorSceneManager.ClosePreviewScene(previewScene);
            }

            onJudgmentLine?.Invoke("PASS 337 ホームストップが視点マーカー位置・既定注視角と完全一致（不在フォールバック・移動追従）");
        }

        private static void CheckEasingAndController(Action<string> onJudgmentLine)
        {
            Require(Mathf.Abs(WaxStepCameras.SmoothStep01(-0.5f)) <= Tolerance
                && Mathf.Abs(WaxStepCameras.SmoothStep01(0f)) <= Tolerance
                && Mathf.Abs(WaxStepCameras.SmoothStep01(1f) - 1f) <= Tolerance
                && Mathf.Abs(WaxStepCameras.SmoothStep01(1.5f) - 1f) <= Tolerance,
                "337 SmoothStep01 の端点または範囲外クランプが不正です。");

            float prev = -1f;
            for (int i = 0; i <= 20; i++)
            {
                float s = WaxStepCameras.SmoothStep01(i / 20f);
                Require(s >= prev && s >= 0f && s <= 1f,
                    $"337 SmoothStep01 が単調ではありません: t={i / 20f:F2}, s={s:F4}, prev={prev:F4}");
                prev = s;
            }

            // 0°/360° 境界跨ぎのヨーを含む補間。
            var start = new WaxStepCameraPose(new Vector3(-40f, 100f, -180f), 350f, 20f);
            var end = new WaxStepCameraPose(new Vector3(20f, 220f, -60f), 30f, 60f);

            WaxStepCameraPose atStart = WaxStepCameras.InterpolatePose(start, end, 0f);
            WaxStepCameraPose atEnd = WaxStepCameras.InterpolatePose(start, end, 1f);
            Require(Vector3.Distance(atStart.Position, start.Position) == 0f
                && atStart.YawDegrees == start.YawDegrees
                && atStart.PitchDegrees == start.PitchDegrees,
                "337 InterpolatePose(t=0) が開始点と完全一致しません。");
            Require(Vector3.Distance(atEnd.Position, end.Position) == 0f
                && atEnd.YawDegrees == end.YawDegrees
                && atEnd.PitchDegrees == end.PitchDegrees,
                "337 InterpolatePose(t=1) が終了点と完全一致しません。");

            float prevX = start.Position.x;
            float prevY = start.Position.y;
            float prevZ = start.Position.z;
            float prevPitch = start.PitchDegrees;
            float prevYawDelta = 0f;
            float totalYawDelta = Mathf.DeltaAngle(start.YawDegrees, end.YawDegrees);
            for (int i = 1; i < 10; i++)
            {
                float t = i / 10f;
                WaxStepCameraPose mid = WaxStepCameras.InterpolatePose(start, end, t);
                Require(mid.Position.x > prevX && mid.Position.x < end.Position.x
                    && mid.Position.y > prevY && mid.Position.y < end.Position.y
                    && mid.Position.z > prevZ && mid.Position.z < end.Position.z
                    && mid.PitchDegrees > prevPitch && mid.PitchDegrees < end.PitchDegrees,
                    $"337 InterpolatePose の中間値が単調ではありません (t={t:F2})。");
                float yawDelta = Mathf.DeltaAngle(start.YawDegrees, mid.YawDegrees);
                Require(yawDelta > prevYawDelta && yawDelta < totalYawDelta,
                    $"337 InterpolatePose のヨー補間が単調ではありません (t={t:F2}): delta={yawDelta:F2}");
                prevX = mid.Position.x;
                prevY = mid.Position.y;
                prevZ = mid.Position.z;
                prevPitch = mid.PitchDegrees;
                prevYawDelta = yawDelta;
            }

            // コントローラの遷移中入力ブロック・到着後313範囲・無効化/再有効化。
            WaxStepCameraStop home = WaxStepCameras.ComputeStop(WaxLayoutSnapshot.Default, WaxStepCameraStopId.Home);
            WaxStepCameraStop melt = WaxStepCameras.ComputeStop(WaxLayoutSnapshot.Default, WaxStepCameraStopId.Melt);
            var controller = new WaxStepCameraController();
            controller.SetEnabled(true);
            controller.SnapTo(home);
            Require(controller.CurrentStop == WaxStepCameraStopId.Home
                && !controller.IsTransitioning
                && !controller.IsInputBlocked
                && Vector3.Distance(controller.CurrentPose.Position, home.Position) <= Tolerance,
                "337 コントローラのホームスナップ状態が不正です。");

            controller.BeginTransition(controller.CurrentPose, melt, WaxStepCameras.DefaultTransitionSeconds);
            Require(controller.IsTransitioning && controller.IsInputBlocked
                && controller.TargetStop == WaxStepCameraStopId.Melt,
                "337 遷移開始後に IsTransitioning / IsInputBlocked が true になりませんでした。");

            Require(controller.Advance(WaxStepCameras.DefaultTransitionSeconds * 0.5f)
                && controller.IsTransitioning
                && controller.IsInputBlocked,
                "337 遷移中間時点で移動中状態が維持されていません。");
            float midDistFromHome = Vector3.Distance(controller.CurrentPose.Position, home.Position);
            float fullDist = Vector3.Distance(melt.Position, home.Position);
            Require(midDistFromHome > 0f && midDistFromHome < fullDist,
                "337 遷移中間位置が開始点と終了点の間にありません。");

            Require(controller.Advance(WaxStepCameras.DefaultTransitionSeconds * 0.5f)
                && !controller.IsTransitioning
                && !controller.IsInputBlocked
                && controller.CurrentStop == WaxStepCameraStopId.Melt
                && Vector3.Distance(controller.CurrentPose.Position, melt.Position) <= Tolerance
                && Mathf.Abs(Mathf.DeltaAngle(controller.ActiveBaseYawDegrees, melt.BaseYawDegrees)) <= Tolerance,
                "337 遷移完了後に目標ストップへ完全到着していません。");

            // 到着後の基準角で313見回し範囲（±90°・-80°..+80°）が効くこと。
            var (leftYaw, minPitch) = WaxFirstPersonInteractions.StepSeatedLook(
                controller.CurrentPose.YawDegrees, controller.CurrentPose.PitchDegrees,
                -2000f, 2000f, controller.ActiveBaseYawDegrees);
            var (rightYaw, maxPitch) = WaxFirstPersonInteractions.StepSeatedLook(
                controller.CurrentPose.YawDegrees, controller.CurrentPose.PitchDegrees,
                2000f, -2000f, controller.ActiveBaseYawDegrees);
            Require(Mathf.Abs(Mathf.DeltaAngle(controller.ActiveBaseYawDegrees, leftYaw) - (-90f)) <= Tolerance
                && Mathf.Abs(Mathf.DeltaAngle(controller.ActiveBaseYawDegrees, rightYaw) - 90f) <= Tolerance
                && Mathf.Abs(minPitch - (-80f)) <= Tolerance
                && Mathf.Abs(maxPitch - 80f) <= Tolerance,
                "337 ストップ到着後の313見回し範囲が維持されていません。");

            // FreeWalk 無効化で遷移が止まり、入力ブロックが解除されること。
            controller.BeginTransition(controller.CurrentPose, home, WaxStepCameras.DefaultTransitionSeconds);
            Require(controller.IsInputBlocked, "337 再遷移開始で入力ブロックになりませんでした。");
            controller.SetEnabled(false);
            Require(!controller.IsTransitioning && !controller.IsInputBlocked && !controller.Advance(0.2f),
                "337 無効化後に遷移または入力ブロックが残っています。");
            controller.SetEnabled(true);
            controller.SnapTo(home);
            Require(controller.Enabled && controller.CurrentStop == WaxStepCameraStopId.Home && !controller.IsTransitioning,
                "337 再有効化後の復帰に失敗しました。");

            onJudgmentLine?.Invoke("PASS 337 smoothstep端点一致・単調性（0°/360°跨ぎ含む）・遷移中入力ブロック・到着後313範囲・無効化/再有効化");
        }

        private static void CheckInspectorSerializeFields(Action<string> onJudgmentLine)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            string[] demoFields =
            {
                "stepCameraTransitionSeconds",
                "loadBeadsCameraStop",
                "meltCameraStop",
                "pourCameraStop",
                "pressCameraStop",
                "coolCameraStop",
                "releaseCameraStop",
                "blendingCameraStop",
            };
            for (int i = 0; i < demoFields.Length; i++)
            {
                FieldInfo field = typeof(WaxFluidDemo).GetField(demoFields[i], flags);
                Require(field != null, $"337 WaxFluidDemo.{demoFields[i]} が見つかりません。");
                Require(field.GetCustomAttribute<SerializeField>() != null,
                    $"337 WaxFluidDemo.{demoFields[i]} に [SerializeField] がありません。");
                TooltipAttribute tooltip = field.GetCustomAttribute<TooltipAttribute>();
                Require(tooltip != null && !string.IsNullOrWhiteSpace(tooltip.tooltip),
                    $"337 WaxFluidDemo.{demoFields[i]} に日本語 [Tooltip] がありません。");
            }

            string[] paramFields = { "distanceMm", "heightMm", "lookDownDegrees" };
            for (int i = 0; i < paramFields.Length; i++)
            {
                FieldInfo field = typeof(WaxStepCameraStopParams).GetField(paramFields[i], flags);
                Require(field != null, $"337 WaxStepCameraStopParams.{paramFields[i]} が見つかりません。");
                Require(field.GetCustomAttribute<SerializeField>() != null,
                    $"337 WaxStepCameraStopParams.{paramFields[i]} に [SerializeField] がありません。");
                TooltipAttribute tooltip = field.GetCustomAttribute<TooltipAttribute>();
                Require(tooltip != null && !string.IsNullOrWhiteSpace(tooltip.tooltip),
                    $"337 WaxStepCameraStopParams.{paramFields[i]} に日本語 [Tooltip] がありません。");
            }

            Require(Mathf.Abs(WaxStepCameras.DefaultTransitionSeconds - 0.8f) <= Tolerance,
                $"337 既定移動時間が 0.8 秒ではありません: {WaxStepCameras.DefaultTransitionSeconds}");

            onJudgmentLine?.Invoke("PASS 337 Inspector SerializeField（WaxFluidDemo 8項目・ストップパラメータ3項目・日本語Tooltip・既定移動時間0.8秒）");
        }

        private static void MoveMarker(GameObject root, string markerName, Vector3 delta)
        {
            Transform marker = root.transform.Find(markerName);
            Require(marker != null, $"337 マーカー「{markerName}」が見つかりません。");
            marker.localPosition += delta;
        }

        private static bool IsFinite(Vector3 v)
            => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }
}
#endif
