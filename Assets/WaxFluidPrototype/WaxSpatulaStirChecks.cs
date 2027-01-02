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
        internal static IEnumerable<object> RunSpatulaStirChecks(
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("溶かす工程のヘラと攪拌入力", 0f) == true) yield break;
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "391 Compute Shader と GPU インスタンシングが必要です。");
            var savedLock = Cursor.lockState;
            bool savedVisible = Cursor.visible;
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            Scene scene = default;
            WaxFluidDemo demo = null;
            try
            {
                scene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                demo = FindDemoInScene(scene);
                Require(demo != null, "391 Atelier に WaxFluidDemo が見つかりません。");
                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName)),
                    initializeNewGame: true);
                var ui = demo.playCanvasUi;
                Require(ui.ClickLoadLotCard(1), "391 検証用の装填に失敗しました。");
                ui.LoadProceedToMeltButton.onClick.Invoke();
                demo.UpdateTrialPresentation();
                Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt && !demo.IsHeatingCloseupCameraActive
                    && demo.meltingStage.PlaySpatulaVisible && !demo.spatulaInserted,
                    "391 炉へ移動する前の溶かす画面にヘラがありません。");
                foreach (var button in ui.GetStepPanel(WaxAtelierGuideState.Melt).GetComponentsInChildren<Button>(true))
                {
                    string label = button.GetComponentInChildren<Text>(true).text;
                    Require(!label.Contains("混ぜる") && !label.Contains("攪拌"),
                        $"391 溶かすパネルに攪拌ボタンが残っています: {label}");
                }
                demo.ToggleStirring();
                demo.Advance();
                Require(!demo.stirring && !demo.fluid.IsStirrerActive, "391 実プレイから自動攪拌を開始できました。");
                onJudgmentLine?.Invoke("PASS 391 溶かす画面のヘラ表示・攪拌ボタン廃止・自動攪拌禁止");
                yield return null;

                ui.MeltMoveToFurnaceButton.onClick.Invoke();
                demo.AdvanceSeatedStepCamera(demo.stepCameraTransitionSeconds + 0.05f);
                demo.PositionCamera();
                demo.UpdateTrialPresentation();
                VerifySpatulaDrag(demo);
                onJudgmentLine?.Invoke("PASS 391 近接視点でのヘラの出し入れ・挿入中だけのドラッグ攪拌・解放後の位置保持");
            }
            finally
            {
                if (demo != null)
                {
                    demo.SetFirstPersonCursorLock(false);
                    demo.ReleaseResources();
                }
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                Cursor.lockState = savedLock;
                Cursor.visible = savedVisible;
                Directory.Delete(directory, true);
            }
        }

        private static void ClickMeltSpatula(WaxFluidDemo demo)
        {
            demo.UpdateTrialPresentation();
            Vector2 point = demo.meltingStage.PlaySpatulaScreenCenter;
            demo.ApplyMeltDragScreenInput(point, true, true, false, false, WaxFluidSimulation.StepSeconds);
            demo.ApplyMeltDragScreenInput(point, false, false, true, false, WaxFluidSimulation.StepSeconds);
        }

        private static void VerifySpatulaDrag(WaxFluidDemo demo)
        {
            var stage = demo.meltingStage;
            var camera = demo.demoCamera;
            const float dt = WaxFluidSimulation.StepSeconds;
            Vector2 parked = stage.PlaySpatulaScreenCenter;
            Vector2 viewport = camera.ScreenToViewportPoint(parked);
            Require(demo.IsMeltDragStirTarget && stage.PlaySpatulaVisible && !stage.StirrerVisible
                && viewport.x > 0.5f && viewport.x < 1f && viewport.y > 0f && viewport.y < 1f,
                "391 加熱中の画面右側にヘラがありません。");
            Vector3 center = new(0f, stage.StirrerPlaneLocalY, 0f);
            bool projectedStart = stage.TryProjectLocalPointToScreen(camera, center, out Vector2 start);
            bool projectedEnd = stage.TryProjectLocalPointToScreen(camera, center + Vector3.right * 6f, out Vector2 end);
            Require(projectedStart && projectedEnd, "391 スプーン内の座標を投影できません。");
            demo.ApplyMeltDragScreenInput(parked, true, true, false, true, dt);
            demo.ApplyMeltDragScreenInput(parked, false, false, true, false, dt);
            Require(!demo.spatulaInserted, "391 UI 上の押下でヘラが入りました。");
            demo.ApplyMeltDragScreenInput(parked, true, true, false, false, dt);
            demo.ApplyMeltDragScreenInput(start, false, true, false, false, dt);
            demo.ApplyMeltDragScreenInput(start, false, false, true, false, dt);
            Require(!demo.spatulaInserted && !demo.manualStirring, "391 待機中のヘラをドラッグすると挿入されました。");
            CheckParkedSpatulaDrag(demo, start, end);

            ClickMeltSpatula(demo);
            demo.Advance();
            Require(demo.spatulaInserted && stage.StirrerVisible && !demo.manualStirring
                && !demo.stirring && !demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared == 0f
                && stage.HitsPlaySpatula(start), "391 ヘラの挿入位置が不正か、挿入だけで攪拌が始まりました。");
            Vector2 inserted = stage.PlaySpatulaScreenCenter;
            demo.ApplyMeltDragScreenInput(start, true, true, false, false, dt);
            demo.Advance();
            Require(!demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared == 0f,
                "391 ヘラの押下だけで攪拌が始まりました。");
            demo.ApplyMeltDragScreenInput(end, false, true, false, false, dt);
            demo.Advance();
            demo.UpdateTrialPresentation();
            Require(demo.spatulaInserted && demo.manualStirring && demo.fluid.IsStirrerActive
                && demo.fluid.StirrerSpeedSquared > 0f && stage.StirrerTipLocal.x > 0f
                && stage.PlaySpatulaScreenCenter.x > inserted.x,
                "391 ヘラのドラッグが攪拌または表示に反映されません。");
            Vector2 moved = stage.PlaySpatulaScreenCenter;
            demo.ApplyMeltDragScreenInput(end, false, false, true, false, dt);
            demo.Advance();
            demo.UpdateTrialPresentation();
            Require(demo.spatulaInserted && stage.StirrerVisible && !demo.manualStirring
                && !demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared == 0f
                && Vector2.Distance(stage.PlaySpatulaScreenCenter, moved) < 0.5f,
                "391 ドラッグ解放時に攪拌が続いたか、ヘラの位置が変わりました。");
            ClickMeltSpatula(demo);
            demo.Advance();
            Require(!demo.spatulaInserted && !stage.StirrerVisible && stage.PlaySpatulaVisible
                && Vector2.Distance(stage.PlaySpatulaScreenCenter, parked) < 0.5f,
                "391 再クリックでヘラが右側の置き場所に戻りません。");
            CheckParkedSpatulaDrag(demo, start, end);
        }

        private static void CheckParkedSpatulaDrag(WaxFluidDemo demo, Vector2 start, Vector2 end)
        {
            const float dt = WaxFluidSimulation.StepSeconds;
            demo.ApplyMeltDragScreenInput(start, true, true, false, false, dt);
            demo.ApplyMeltDragScreenInput(end, false, true, false, false, dt);
            demo.Advance();
            Require(!demo.spatulaInserted && !demo.manualStirring && !demo.stirring
                && !demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared == 0f,
                "391 ヘラが右側にある時にドラッグで攪拌できました。");
            demo.ApplyMeltDragScreenInput(end, false, false, true, false, dt);
        }
    }
}
#endif
