#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunMeltStepHoldChecks(
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("実プレイの溶かす工程と［注ぐへ進む］の検証", 0f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "382 Compute Shader と GPU インスタンシングが必要です。");
            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            Scene scene = default;
            WaxFluidDemo demo = null;
            try
            {
                scene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                demo = FindDemoInScene(scene);
                Require(demo != null, "382 Atelier シーンに WaxFluidDemo が見つかりません。");
                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(new WaxProductSave(Path.Combine(tempDir, WaxProductSave.FileName)),
                    initializeNewGame: true);

                VerifyMeltStepHold(demo, onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("試作モードの自動遷移の検証", 0.8f) == true)
                    yield break;

                Require(demo.ResetTrial(), "382 試作モードの検証前にリセットできませんでした。");
                demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
                demo.LoadFromTray(1, bulk: false);
                demo.UpdateWorkFlow();
                Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt && !demo.ShouldShowPlayCanvas,
                    "382 試作モードで溶かす工程に入りませんでした。");
                SetFullyMeltedForStepCheck(demo);
                demo.UpdateWorkFlow();
                Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour,
                    "382 試作モードで全溶融後に自動で注ぐ工程へ進みませんでした。");
                onJudgmentLine?.Invoke("PASS 382 試作モードは全溶融で自動的に注ぐ工程へ進む");
            }
            finally
            {
                if (demo != null)
                {
                    demo.SetFirstPersonCursorLock(false);
                    demo.ReleaseResources();
                }
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static void VerifyMeltStepHold(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxPlayCanvasUi ui = demo.playCanvasUi;
            Require(demo.ShouldShowPlayCanvas && ui.ClickLoadLotCard(1), "382 実プレイで1粒装填できませんでした。");
            ui.LoadProceedToMeltButton.onClick.Invoke();
            Button proceed = ui.MeltProceedToPourButton;
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt && !demo.CaptureWorkFlowSnapshot().AllSpoonWaxMelted
                && proceed.isActiveAndEnabled && proceed.interactable
                && proceed.GetComponentInChildren<Text>().text == "注ぐへ進む",
                "382 未溶融時に［注ぐへ進む］を押せません。");
            proceed.onClick.Invoke();
            demo.UpdateWorkFlow();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour && ui.ActivePanelState == WaxAtelierGuideState.Pour,
                "382 未溶融時のボタン押下で注ぐ工程に進みませんでした。");
            onJudgmentLine?.Invoke("PASS 382 未溶融でも［注ぐへ進む］で注ぐ工程へ進む");

            Require(demo.ResetTrial() && ui.ClickLoadLotCard(1), "382 全溶融の検証用に再装填できませんでした。");
            ui.LoadProceedToMeltButton.onClick.Invoke();
            ui.MeltMoveToFurnaceButton.onClick.Invoke();
            WaxSpoonStationMotion motion = demo.spoonStationMotion;
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.UpdateWorkFlow();
            SetFullyMeltedForStepCheck(demo);
            demo.UpdateWorkFlow();
            demo.ToggleProductionImGui();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt && !demo.ShouldShowPlayCanvas,
                "382 F12 で製作用 UI に切り替えた時に溶かす工程を維持できませんでした。");
            demo.ToggleProductionImGui();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt && ui.ActivePanelState == WaxAtelierGuideState.Melt
                && demo.beadMelting.Heating && proceed.interactable
                && ui.CurrentNextActionText.Contains("混ぜる") && ui.CurrentNextActionText.Contains("注ぐへ進む"),
                "382 全溶融後の工程・自動加熱・ボタン・ガイドが不正です。");
            ClickMeltSpatula(demo);
            Require(demo.spatulaInserted && !demo.stirring && demo.workFlow.CurrentStep == WaxWorkStep.Melt,
                "382 全溶融後に溶かす工程を維持してヘラを入れられませんでした。");
            demo.ApplyMeltDragInput(true, true, false, false, true, Vector2.zero, WaxFluidSimulation.StepSeconds);
            demo.ApplyMeltDragInput(false, true, false, false, true, Vector2.right, WaxFluidSimulation.StepSeconds);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared > 0f
                && demo.manualStirring && demo.IsHeatingCloseupCameraActive && !demo.SpoonLoadingOverlay.IsVisible
                && demo.workFlow.CurrentStep == WaxWorkStep.Melt,
                "382 全溶融後のドラッグ攪拌で溶かす工程を維持できませんでした。");
            onJudgmentLine?.Invoke("PASS 382 全溶融後も溶かす工程で自動加熱・ヘラの挿入・ドラッグ攪拌を継続");

            proceed.onClick.Invoke();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour && ui.ActivePanelState == WaxAtelierGuideState.Pour
                && !demo.beadMelting.Heating && !demo.IsHeatingCloseupCameraActive && !demo.manualStirring
                && !demo.SpoonLoadingOverlay.IsVisible,
                "382 全溶融後のボタン押下で注ぐ工程へ進むか、加熱・近接視点・ドラッグ攪拌を終了する処理に失敗しました。");
            onJudgmentLine?.Invoke("PASS 382 全溶融後の［注ぐへ進む］で注ぐ工程へ進み、自動加熱・近接視点・ドラッグ攪拌を終了");
        }

        private static void SetFullyMeltedForStepCheck(WaxFluidDemo demo)
        {
            // 実際の溶融判定を通すため、粒子化した蝋の温度をデバッグ用の入口から設定する。
            Require(demo.MaterializeUnmeltedBeads(), "382 検証用の蝋を粒子化できませんでした。");
            demo.fluid.SetAllParticleTemperaturesForDebug(WaxThermalModel.MaximumTemperatureLimit);
            Require(demo.CaptureWorkFlowSnapshot().AllSpoonWaxMelted, "382 全溶融の検証条件を作れませんでした。");
        }
    }
}
#endif
