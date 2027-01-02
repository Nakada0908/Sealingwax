#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目383：加熱中はカメラ自体がスプーンを斜め上から覗く近接視点になる（溶かす拡大表示オーバーレイ廃止・375ドラッグ接続・382両立・試作不変）。
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunHeatingCameraChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("近接カメラ判定条件・パラメータ検証", 0f) == true)
                yield break;

            CheckHeatingCloseupPolicyAndGeometry(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Atelier 実プレイの加熱中近接カメラ遷移・拡大表示廃止・ドラッグ接続検証", 0.35f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "383 Compute Shader と GPU インスタンシングが必要です。");

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                string savePath = Path.Combine(tempDir, WaxProductSave.FileName);
                var save = new WaxProductSave(savePath);
                Scene atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                WaxFluidDemo demo = null;
                try
                {
                    Require(atelierScene.IsValid() && atelierScene.isLoaded,
                        $"383 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "383 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save, initializeNewGame: true);

                    VerifyAtelierHeatingCameraLifecycle(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("試作モードのカメラ不変検証", 0.8f) == true)
                        yield break;

                    VerifyTrialModeCameraUnchanged(demo, onJudgmentLine);
                }
                finally
                {
                    if (demo != null)
                    {
                        demo.SetFirstPersonCursorLock(false);
                        demo.ReleaseResources();
                    }
                    if (atelierScene.IsValid())
                        EditorSceneManager.ClosePreviewScene(atelierScene);
                }
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void CheckHeatingCloseupPolicyAndGeometry(Action<string> onJudgmentLine)
        {
            // 項目371の自動加熱条件（ShouldAutoHeat）と全48通りで完全一致すること。
            foreach (bool isRealPlay in new[] { false, true })
            {
                foreach (bool isBlending in new[] { false, true })
                {
                    foreach (WaxWorkStep step in Enum.GetValues(typeof(WaxWorkStep)))
                    {
                        foreach (bool spoonOverFurnace in new[] { false, true })
                        {
                            bool expected = ShouldAutoHeat(isRealPlay, isBlending, step, spoonOverFurnace);
                            bool actual = ShouldUseHeatingCloseupCamera(isRealPlay, isBlending, step, spoonOverFurnace);
                            Require(actual == expected,
                                $"383 ShouldUseHeatingCloseupCamera({isRealPlay}, {isBlending}, {step}, {spoonOverFurnace}) = {actual} (期待: {expected})");
                        }
                    }
                }
            }

            // 近接視点パラメータが通常 Melt より近く・急で見下ろせ、スプーンの縁越え角・ニアクリップを満たすこと。
            WaxStepCameraStopParams normal = WaxStepCameras.DefaultMeltStop;
            WaxStepCameraStopParams closeup = WaxStepCameras.DefaultMeltHeatingCloseupStop;
            float normalDist = Mathf.Sqrt(normal.DistanceMm * normal.DistanceMm + normal.HeightMm * normal.HeightMm);
            float closeupDist = Mathf.Sqrt(closeup.DistanceMm * closeup.DistanceMm + closeup.HeightMm * closeup.HeightMm);
            float rimHeight = WaxFluidSimulation.SpoonCurvature * WaxFluidSimulation.SpoonRadius * WaxFluidSimulation.SpoonRadius;
            float minCenterClearanceDeg = Mathf.Atan2(rimHeight, WaxFluidSimulation.SpoonRadius) * Mathf.Rad2Deg;

            Require(closeup.DistanceMm < normal.DistanceMm && closeupDist < normalDist,
                $"383 近接視点の距離が通常 Melt 以上です: closeup={closeupDist:F1}mm, normal={normalDist:F1}mm");
            Require(closeup.LookDownDegrees > normal.LookDownDegrees
                && closeup.LookDownDegrees > minCenterClearanceDeg
                && closeup.LookDownDegrees <= WaxFirstPersonInteractions.SeatedMaxPitchDegrees,
                $"383 近接視点の見下ろし角が不正です: closeup={closeup.LookDownDegrees:F1}°, normal={normal.LookDownDegrees:F1}°, minRim={minCenterClearanceDeg:F1}°");
            Require(closeupDist > WaxFirstPersonInteractions.FirstPersonNearClipMm + WaxFluidSimulation.SpoonRadius,
                $"383 近接視点がニアクリップとスプーン半径に対して近すぎます: dist={closeupDist:F1}mm");

            WaxStepCameraStop computed = WaxStepCameras.ComputeMeltHeatingCloseupStop(WaxLayoutSnapshot.Default);
            Vector3 expectedCenter = WaxStepCameras.DefaultHeatingSpoonBowlCenter(WaxLayoutSnapshot.Default);
            Require(computed.Id == WaxStepCameraStopId.Melt
                && Vector3.Distance(computed.LookTarget, expectedCenter) <= 1e-3f
                && float.IsFinite(computed.Position.x) && float.IsFinite(computed.Position.y) && float.IsFinite(computed.Position.z)
                && float.IsFinite(computed.BaseYawDegrees) && float.IsFinite(computed.BasePitchDegrees),
                "383 ComputeMeltHeatingCloseupStop の戻り値が不正です。");

            FieldInfo field = typeof(WaxFluidDemo).GetField(
                "meltHeatingCameraStop", BindingFlags.Instance | BindingFlags.NonPublic);
            Require(field != null
                && field.GetCustomAttribute<SerializeField>() != null
                && !string.IsNullOrWhiteSpace(field.GetCustomAttribute<TooltipAttribute>()?.tooltip),
                "383 WaxFluidDemo.meltHeatingCameraStop の SerializeField / 日本語 Tooltip が不足しています。");

            onJudgmentLine?.Invoke(
                $"PASS 383 近接カメラ条件（371全48通り一致）・距離 {closeupDist:F1}mm（通常 {normalDist:F1}mm）・見下ろし角 {closeup.LookDownDegrees:F1}°（縁越え {minCenterClearanceDeg:F1}°）");
        }

        private static void VerifyAtelierHeatingCameraLifecycle(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            const float posTol = 0.05f;
            const float angTol = 0.05f;
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            WaxPlayCanvasUi ui = demo.playCanvasUi;

            // LoadBeads（入れる工程）は投入オーバーレイ（367）が対象外でそのまま表示。
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads
                && overlay.IsVisible
                && !demo.IsHeatingCloseupCameraActive,
                "383 LoadBeads の投入オーバーレイまたは近接カメラ状態が不正です。");

            // 1粒投入 → 溶かす工程へ。作業場所では通常 Melt 視点・拡大表示ボタンなし・オーバーレイ非表示。
            Require(ui.ClickLoadLotCard(1), "383 ロット1の1粒装填に失敗しました。");
            ui.LoadProceedToMeltButton.onClick.Invoke();
            demo.AdvanceSeatedStepCamera(demo.stepCameraTransitionSeconds + 0.05f);
            demo.PositionCamera();

            WaxStepCameraStop normalMeltStop = demo.ComputeStepCameraStop(WaxStepCameraStopId.Melt, useHeatingCloseup: false);
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt
                && !demo.IsHeatingCloseupCameraActive
                && !overlay.IsVisible
                && !ui.HasAnyEnlargedViewButtonInMeltPanel(),
                "383 溶かす工程（作業場所）で拡大表示ボタンまたはオーバーレイ、近接視点が残っています。");
            Require(Vector3.Distance(demo.stepCamera.TargetStopSnapshot.Position, normalMeltStop.Position) <= posTol
                && Mathf.Abs(demo.stepCamera.TargetStopSnapshot.BasePitchDegrees - normalMeltStop.BasePitchDegrees) <= angTol,
                "383 溶かす工程（作業場所）で通常 Melt 視点が選ばれていません。");

            // ［炉へ移動］の途中は通常 Melt 視点のまま。
            ui.MeltMoveToFurnaceButton.onClick.Invoke();
            WaxSpoonStationMotion motion = demo.spoonStationMotion;
            motion.Advance(WaxSpoonStationMotion.Duration * 0.5f);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(motion.IsMoving && !demo.SpoonOverFurnace && !demo.IsHeatingCloseupCameraActive && !overlay.IsVisible,
                "383 炉移動途中で近接カメラまたはオーバーレイが有効になっています。");

            // 炉到着：自動加熱 ON（371）・近接視点遷移・オーバーレイ非表示。
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(demo.SpoonOverFurnace && demo.beadMelting.Heating && demo.IsHeatingCloseupCameraActive && !overlay.IsVisible,
                "383 炉到着後に自動加熱または近接視点が有効になっていません。");

            WaxStepCameraStop expectedCloseup = demo.ComputeStepCameraStop(WaxStepCameraStopId.Melt, useHeatingCloseup: true);
            demo.AdvanceSeatedStepCamera(demo.stepCameraTransitionSeconds + 0.05f);
            demo.PositionCamera();
            Vector3 expectedWorldPos = demo.transform.TransformPoint(expectedCloseup.Position);
            Vector3 expectedBowlWorld = demo.transform.TransformPoint(
                demo.fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(0f, WaxFluidSimulation.SpoonBaseHeight, 0f)));
            Vector3 expectedLookTargetWorld = demo.transform.TransformPoint(expectedCloseup.LookTarget);
            Require(Vector3.Distance(demo.demoCamera.transform.position, expectedWorldPos) <= posTol
                && Quaternion.Angle(demo.demoCamera.transform.rotation, expectedCloseup.Pose.Rotation) <= angTol
                && Vector3.Distance(expectedLookTargetWorld, expectedBowlWorld) <= posTol,
                $"383 炉到着後のカメラが近接視点パラメータと一致しません: pos={demo.demoCamera.transform.position}, expected={expectedWorldPos}, look={expectedLookTargetWorld}, bowl={expectedBowlWorld}");
            Require(Vector3.Distance(demo.demoCamera.transform.position, demo.transform.TransformPoint(normalMeltStop.Position)) > 20f,
                "383 近接視点と通常 Melt 視点の距離差が小さすぎます。");

            // 調合画面への往復：調合中は退避し、復帰後は近接視点へ戻る。
            Require(demo.TryEnterBlendingScreen(), "383 調合画面へ遷移できませんでした。");
            Require(!demo.IsHeatingCloseupCameraActive && !demo.beadMelting.Heating,
                "383 調合画面中に近接視点または加熱が解除されていません。");
            Require(demo.TryExitBlendingScreen(), "383 調合画面から復帰できませんでした。");
            demo.AdvanceSeatedStepCamera(demo.stepCameraTransitionSeconds + 0.05f);
            demo.PositionCamera();
            Require(demo.IsHeatingCloseupCameraActive && demo.beadMelting.Heating
                && Vector3.Distance(demo.demoCamera.transform.position, expectedWorldPos) <= posTol,
                "383 調合画面から戻った後に近接視点へ復帰しませんでした。");

            // 炉を離れると通常 Melt 視点に戻る。
            demo.MoveSpoonTo(WaxSpoonStation.Work);
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            demo.AdvanceSeatedStepCamera(demo.stepCameraTransitionSeconds + 0.05f);
            demo.PositionCamera();
            Vector3 normalMeltWorldPos = demo.transform.TransformPoint(normalMeltStop.Position);
            Require(!demo.IsHeatingCloseupCameraActive && !demo.IsMeltDragStirTarget
                && Vector3.Distance(demo.demoCamera.transform.position, normalMeltWorldPos) <= posTol
                && Quaternion.Angle(demo.demoCamera.transform.rotation, normalMeltStop.Pose.Rotation) <= angTol,
                "383 炉を離れた後に通常 Melt 視点へ戻りませんでした。");

            // 再度炉上へ戻し、全溶融ホールド（382）中も近接視点が維持され、ヘラの出し入れ・ドラッグ攪拌が効くこと。
            Require(ui.MeltMoveToFurnaceButton.interactable,
                "383 作業場所復帰後に［炉へ移動］ボタンが有効になっていません。");
            ui.MeltMoveToFurnaceButton.onClick.Invoke();
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            SetFullyMeltedForStepCheck(demo);
            demo.UpdateWorkFlow();
            demo.AdvanceSeatedStepCamera(demo.stepCameraTransitionSeconds + 0.05f);
            demo.PositionCamera();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt
                && demo.IsHeatingCloseupCameraActive
                && demo.beadMelting.Heating
                && !overlay.IsVisible,
                "383 全溶融ホールド（382）中に近接視点または加熱が維持されていません。");

            Vector3 startLocal = new(0f, demo.meltingStage.StirrerPlaneLocalY, 0f);
            Vector3 dragLocal = new(6f, demo.meltingStage.StirrerPlaneLocalY, 0f);
            bool projectedStart = demo.meltingStage.TryProjectLocalPointToScreen(demo.demoCamera, startLocal, out Vector2 startScreen);
            bool projectedDrag = demo.meltingStage.TryProjectLocalPointToScreen(demo.demoCamera, dragLocal, out Vector2 dragScreen);
            Require(projectedStart && projectedDrag,
                "383 近接視点の画面座標投影に失敗しました。");

            ClickMeltSpatula(demo);
            Require(demo.spatulaInserted && !demo.stirring && !demo.fluid.IsStirrerActive,
                "383 近接視点でヘラの挿入に失敗したか、挿入だけで攪拌が始まりました。");
            demo.ApplyMeltDragScreenInput(startScreen, true, true, false, false, WaxFluidSimulation.StepSeconds);
            Require(demo.manualStirring, "383 近接視点ドラッグで manualStirring が有効になりません。");
            demo.ApplyMeltDragScreenInput(dragScreen, false, true, false, false, WaxFluidSimulation.StepSeconds);
            demo.Advance();
            Require(demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared > 0f,
                "383 近接視点ドラッグが既存攪拌物理に接続されていません。");
            demo.ApplyMeltDragScreenInput(dragScreen, false, false, true, false, WaxFluidSimulation.StepSeconds);
            demo.Advance();
            Require(!demo.manualStirring && !demo.fluid.IsStirrerActive,
                "383 近接視点ドラッグ解放後に攪拌が停止しませんでした。");

            Require(demo.spatulaInserted && demo.meltingStage.StirrerVisible,
                "383 ドラッグ解放でヘラが戻りました。");
            ClickMeltSpatula(demo);
            demo.Advance();
            Require(!demo.spatulaInserted && !demo.stirring && !demo.fluid.IsStirrerActive
                && !demo.meltingStage.StirrerVisible && demo.IsHeatingCloseupCameraActive,
                "383 近接視点を保ったままヘラを戻せません。");

            // ［注ぐへ進む］で Pour 工程と通常 Pour 視点へ戻る。
            ui.MeltProceedToPourButton.onClick.Invoke();
            demo.UpdateWorkFlow();
            demo.AdvanceSeatedStepCamera(demo.stepCameraTransitionSeconds + 0.05f);
            demo.PositionCamera();
            WaxStepCameraStop pourStop = demo.ComputeStepCameraStop(WaxStepCameraStopId.Pour, useHeatingCloseup: false);
            Vector3 pourWorldPos = demo.transform.TransformPoint(pourStop.Position);
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour
                && !demo.IsHeatingCloseupCameraActive
                && !demo.beadMelting.Heating
                && !overlay.IsVisible
                && Vector3.Distance(demo.demoCamera.transform.position, pourWorldPos) <= posTol
                && Quaternion.Angle(demo.demoCamera.transform.rotation, pourStop.Pose.Rotation) <= angTol,
                "383 ［注ぐへ進む］後に通常 Pour 視点へ戻りませんでした。");

            onJudgmentLine?.Invoke("PASS 383 Atelier 実プレイ：LoadBeads維持・拡大表示廃止・炉上近接遷移・調合往復・炉離脱復帰・382ホールド×ヘラの出し入れとドラッグ攪拌・Pour復帰");
        }

        private static void VerifyTrialModeCameraUnchanged(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            const float tol = 0.01f;

            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            Require(demo.ResetTrial(), "383 MeltingTrial へのリセットに失敗しました。");
            demo.PositionCamera();
            bool trialOrtho = demo.demoCamera.orthographic;
            float trialSize = demo.demoCamera.orthographicSize;
            Vector3 trialPos = demo.demoCamera.transform.position;
            Quaternion trialRot = demo.demoCamera.transform.rotation;

            demo.LoadFromTray(1, bulk: false);
            demo.MoveSpoonTo(WaxSpoonStation.Furnace);
            WaxSpoonStationMotion motion = demo.spoonStationMotion;
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(0f, 0f, 0f, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            demo.PositionCamera();

            Require(!demo.IsHeatingCloseupCameraActive
                && demo.demoCamera.orthographic == trialOrtho
                && Mathf.Abs(demo.demoCamera.orthographicSize - trialSize) <= tol
                && Vector3.Distance(demo.demoCamera.transform.position, trialPos) <= tol
                && Quaternion.Angle(demo.demoCamera.transform.rotation, trialRot) <= tol,
                "383 MeltingTrial（試作モード）のカメラが炉移動で変化しました。");

            demo.SelectPlayMode(WaxPlayMode.PressTrial);
            demo.PositionCamera();
            Require(!demo.IsHeatingCloseupCameraActive && demo.demoCamera.orthographic,
                "383 PressTrial（試作モード）のカメラが変化しました。");

            onJudgmentLine?.Invoke("PASS 383 試作モード（MeltingTrial / PressTrial）のカメラ不変を確認");
        }
    }
}
#endif
