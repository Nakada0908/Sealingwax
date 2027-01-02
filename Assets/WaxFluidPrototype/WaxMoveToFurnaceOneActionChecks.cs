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
    // 項目377：実プレイの［炉へ移動］が一動作で炉の着座位置（374座り高さ補正込み）へ到達し、
    // 自動加熱（371）の開始条件を満たすこと・お試しモード不変を検証する。
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunMoveToFurnaceOneActionChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("実プレイの［炉へ移動］一動作着座と自動加熱条件の検証", 0f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "377 Compute Shader と GPU インスタンシングが必要です。");

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            Scene atelierScene = default;
            WaxFluidDemo demo = null;
            try
            {
                string savePath = Path.Combine(tempDir, WaxProductSave.FileName);
                var save = new WaxProductSave(savePath);

                atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                Require(atelierScene.IsValid() && atelierScene.isLoaded,
                    $"377 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                demo = FindDemoInScene(atelierScene);
                Require(demo != null, "377 Atelier シーンに WaxFluidDemo が見つかりません。");

                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(save, initializeNewGame: true);

                VerifyPlayUiOneActionWiring(demo, onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("初期装備・スプーン切替直後の一動作着座検証", 0.35f) == true)
                    yield break;

                VerifyAtelierMoveToFurnaceOneAction(demo, onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("お試しモード（MeltingTrial）の移動操作不変検証", 0.75f) == true)
                    yield break;

                VerifyMeltingTrialFurnaceMoveUnchanged(demo, onJudgmentLine);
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
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void VerifyPlayUiOneActionWiring(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxPlayUiActions actions = demo.BuildPlayUiActions();
            Require(actions.MoveSpoonToFurnace == demo.PlayUiMoveSpoonToFurnace,
                "377 MoveSpoonToFurnace が PlayUiMoveSpoonToFurnace に結線されていません。");
            Require(demo.IsAtelierRealPlayUiTarget && demo.IsRealPlayAutoHeatingTarget,
                "377 Atelier 実プレイが実プレイUI／自動加熱対象になっていません。");
            Require(demo.playCanvasUi != null && demo.playCanvasUi.IsVisible,
                "377 実プレイ Canvas UI が表示状態になっていません。");
            Require(demo.playCanvasUi.MeltMoveToFurnaceButton != null,
                "377 溶かすパネルに［炉へ移動］ボタンがありません。");
            Require(!demo.playCanvasUi.HasAnyHeatingButtonInPlayCanvas(),
                "377 実プレイ Canvas UI に手動加熱ボタンが残っています。");

            GameObject meltPanel = demo.playCanvasUi.GetStepPanel(WaxAtelierGuideState.Melt);
            Require(meltPanel != null, "377 溶かすパネルが取得できませんでした。");
            Button[] buttons = meltPanel.GetComponentsInChildren<Button>(includeInactive: true);
            for (int i = 0; i < buttons.Length; i++)
            {
                Text[] texts = buttons[i].GetComponentsInChildren<Text>(includeInactive: true);
                for (int t = 0; t < texts.Length; t++)
                {
                    string label = texts[t].text ?? string.Empty;
                    Require(!label.Contains("載せ") && !label.Contains("乗せ") && !label.Contains("着座"),
                        $"377 溶かすパネルに［炉へ移動］とは別の着座ボタンが残っています: '{label}'");
                }
            }

            onJudgmentLine?.Invoke("PASS 377 PlayUiMoveSpoonToFurnace 配線・溶かすパネルに別の載せる/着座ボタンがないことを確認");
        }

        private static void VerifyAtelierMoveToFurnaceOneAction(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonStationMotion motion = demo.spoonStationMotion;

            Require(demo.playCanvasUi.ClickLoadLotCard(1) && demo.beadMelting.LoadedBeadCount == 1,
                "377 ロット1から1粒装填できませんでした。");
            demo.playCanvasUi.LoadProceedToMeltButton.onClick.Invoke();

            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt
                && motion.Station == WaxSpoonStation.Work
                && !motion.IsMoving
                && !motion.CanHeat
                && !demo.SpoonOverFurnace
                && !demo.ShouldAutoHeatSpoon
                && !demo.beadMelting.Heating
                && demo.playCanvasUi.MeltMoveToFurnaceButton.interactable,
                "377 溶かす工程遷移直後の移動前状態が不正です。");

            // 1. 初期装備で［炉へ移動］を1回だけ押す。
            demo.playCanvasUi.MeltMoveToFurnaceButton.onClick.Invoke();
            Require(motion.IsMoving && motion.Station == WaxSpoonStation.Furnace,
                "377 ［炉へ移動］1クリックで炉への移動が開始されませんでした。");

            // 移動途中は未着座・非加熱。
            motion.Advance(WaxSpoonStationMotion.Duration * 0.5f);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(motion.IsMoving
                && motion.Station == WaxSpoonStation.Furnace
                && !motion.CanHeat
                && !demo.SpoonOverFurnace
                && !demo.ShouldAutoHeatSpoon
                && !demo.beadMelting.Heating
                && !demo.playCanvasUi.MeltMoveToFurnaceButton.interactable,
                "377 炉への移動途中の着座／加熱状態が不正です。");

            // 移動完了：追加操作なしで炉着座（374座り高さ補正込み）＋自動加熱ON（371）。
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            demo.UpdateTrialPresentation();
            VerifyFurnaceSeatedAndAutoHeating(demo, "初期装備", onJudgmentLine);

            // 2. 作業場所へ戻し、装備スプーンを別モデルに切り替えた直後（Update 未実行）でも着座補正が即反映されること。
            demo.MoveSpoonTo(WaxSpoonStation.Work);
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(!motion.IsMoving && motion.Station == WaxSpoonStation.Work && !demo.beadMelting.Heating,
                "377 作業場所への復帰状態が不正です。");

            WaxSpoonModelDefinition currentSpoon = WaxSpoonModelCatalog.EquippedModel(demo.productState);
            WaxSpoonModelDefinition alternateSpoon = null;
            for (int i = 0; i < WaxSpoonModelCatalog.All.Count; i++)
            {
                WaxSpoonModelDefinition candidate = WaxSpoonModelCatalog.All[i];
                if (candidate != null && candidate.Id != currentSpoon.Id)
                {
                    alternateSpoon = candidate;
                    break;
                }
            }
            Require(alternateSpoon != null, "377 切替検証用の別スプーンモデルが見つかりません。");

            demo.productState.EquippedSpoonId = alternateSpoon.Id;
            demo.meltingStage.ApplySpoonModel(alternateSpoon);
            // 手動で ApplyEquippedFurnace() を呼ばず、PlayUiMoveSpoonToFurnace() 単体での同期を検証する。
            demo.playCanvasUi.MeltMoveToFurnaceButton.onClick.Invoke();
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            demo.UpdateTrialPresentation();
            VerifyFurnaceSeatedAndAutoHeating(demo, $"スプーン切替直後({alternateSpoon.Id})", onJudgmentLine);
        }

        private static void VerifyFurnaceSeatedAndAutoHeating(
            WaxFluidDemo demo,
            string label,
            Action<string> onJudgmentLine)
        {
            WaxSpoonStationMotion motion = demo.spoonStationMotion;
            Require(!motion.IsMoving
                && motion.Station == WaxSpoonStation.Furnace
                && motion.CanHeat
                && demo.spoonTiltDegrees == 0f,
                $"377 [{label}] 移動完了時に炉ステーション・水平・加熱可能状態になっていません: moving={motion.IsMoving}, station={motion.Station}, canHeat={motion.CanHeat}, tilt={demo.spoonTiltDegrees}");
            Require(demo.SpoonOverFurnace && demo.ShouldAutoHeatSpoon && demo.beadMelting.Heating,
                $"377 [{label}] 移動完了時に自動加熱条件（371）または加熱ONが満たされていません: overFurnace={demo.SpoonOverFurnace}, shouldAutoHeat={demo.ShouldAutoHeatSpoon}, heating={demo.beadMelting.Heating}");
            Require(!demo.playCanvasUi.MeltMoveToFurnaceButton.interactable && !demo.meltingStage.StirrerVisible,
                $"377 [{label}] 炉着座後のUI状態または攪拌棒非表示が不正です: moveBtn={demo.playCanvasUi.MeltMoveToFurnaceButton.interactable}, stirrerVisible={demo.meltingStage.StirrerVisible}");

            WaxWorkbenchStage stage = demo.workbenchStage;
            Require(stage != null && stage.HasLoadedFurnaceModel && stage.FurnaceSurface != null,
                $"377 [{label}] 炉モデルまたは炉支持面が読み込まれていません。");

            WaxFurnaceModelDefinition furnaceModel = WaxFurnaceModelCatalog.ForFurnace(
                WaxFurnaceCatalog.EquippedDefinition(demo.productState));
            float expectedLiftMm = stage.SpoonSeatLift(furnaceModel, demo.meltingStage.BowlSurface);
            float expectedSupportHeightMm = WaxFurnaceModelCatalog.EffectiveSupportHeightMm(furnaceModel)
                * stage.FurnaceFitScale + expectedLiftMm;
            Vector3 expectedFurnaceOffset = WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(
                stage.FurnaceLocalPosition, expectedSupportHeightMm);

            Require(Vector3.Distance(motion.Offset, motion.FurnaceOffset) <= 0.001f
                && Vector3.Distance(motion.Offset, expectedFurnaceOffset) <= 0.001f,
                $"377 [{label}] 移動完了時のスプーン位置が374補正込み炉着座位置と一致しません: offset={motion.Offset}, motionFurnace={motion.FurnaceOffset}, expected={expectedFurnaceOffset}");

            Vector3 origin = demo.fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.zero) - stage.FurnaceLocalPosition;
            Vector3 expectedOrigin = new(0f, expectedSupportHeightMm - WaxFluidSimulation.SpoonBaseHeight, 0f);
            Require(Vector3.Distance(origin, expectedOrigin) <= 0.001f
                && Mathf.Abs(origin.x) < 0.001f
                && Mathf.Abs(origin.z) < 0.001f,
                $"377 [{label}] スプーン原点が正規の炉着座原点と一致しません: origin={origin}, expected={expectedOrigin}");

            float overlap = demo.meltingStage.BowlSurface.MaximumOverlap(stage.FurnaceSurface, origin.y);
            Require(float.IsFinite(overlap) && overlap <= 0.001f,
                $"377 [{label}] 炉とスプーン外底が重なっています: overlap={overlap:F3} mm, origin={origin}");

            onJudgmentLine?.Invoke(
                $"PASS 377 [{label}] 1クリックで炉着座（lift={expectedLiftMm:F3}mm, overlap={overlap:F3}mm）＋自動加熱ON");
        }

        private static void VerifyMeltingTrialFurnaceMoveUnchanged(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonStationMotion motion = demo.spoonStationMotion;

            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            Require(demo.ResetTrial(), "377 MeltingTrial 切替後の ResetTrial に失敗しました。");
            demo.ApplyEquippedFurnace();
            Require(!demo.IsAtelierRealPlayUiTarget && !demo.IsRealPlayAutoHeatingTarget,
                "377 MeltingTrial が実プレイUI／自動加熱対象になっています。");

            demo.LoadFromTray(1, bulk: false);
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1,
                allSpoonWaxMelted: false,
                hasPouredPool: false,
                pressExecuted: false,
                canReleaseHead: false,
                pieceFinished: false));

            demo.MoveSpoonTo(WaxSpoonStation.Furnace);
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();

            Require(!motion.IsMoving
                && motion.Station == WaxSpoonStation.Furnace
                && motion.CanHeat
                && demo.SpoonOverFurnace,
                "377 MeltingTrial で炉到着後のステーション状態が不正です。");
            Require(!demo.ShouldAutoHeatSpoon && !demo.beadMelting.Heating,
                "377 MeltingTrial（お試しモード）で自動加熱が有効になっています。");

            WaxWorkbenchStage stage = demo.workbenchStage;
            WaxFurnaceModelDefinition trialFurnaceModel = WaxFurnaceModelCatalog.ForFurnace(
                WaxFurnaceCatalog.EquippedDefinition(demo.productState));
            Vector3 expectedTrialOffset = WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(
                stage.FurnaceLocalPosition,
                WaxFurnaceModelCatalog.EffectiveSupportHeightMm(trialFurnaceModel) * stage.FurnaceFitScale);
            Require(Vector3.Distance(motion.Offset, expectedTrialOffset) <= 0.001f,
                $"377 MeltingTrial の炉上位置が従来値（liftMm=0）から変化しました: offset={motion.Offset}, expected={expectedTrialOffset}");

            onJudgmentLine?.Invoke("PASS 377 お試しモード（MeltingTrial）の炉移動位置・非自動加熱を維持");
        }
    }
}
#endif
