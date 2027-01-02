#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目371：加熱の自動化（実プレイ加熱ボタン廃止・溶かす工程×炉上で自動ON・工程離脱でOFF・お試し維持）の検証。
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunAutoHeatingChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("自動加熱ポリシーとガイド文言の検証", 0f) == true)
                yield break;

            CheckAutoHeatingPolicy(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Atelier 実プレイの自動加熱ライフサイクル検証", 0.3f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "371 Compute Shader と GPU インスタンシングが必要です。");

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var savePath = Path.Combine(tempDir, WaxProductSave.FileName);
                var save = new WaxProductSave(savePath);
                var state = new WaxProductState
                {
                    MoneyYen = 1000,
                    Lots =
                    {
                        new WaxLot(1, WaxShopCatalog.ShapeId, WaxBeadMelting.GramsPerBead * 5,
                            WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.ParticlesPerBead * 5),
                            WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    },
                    NextLotId = 2,
                    NextTransactionId = 1,
                };
                save.Save(state);

                Scene atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                WaxFluidDemo demo = null;
                try
                {
                    Require(atelierScene.IsValid() && atelierScene.isLoaded,
                        $"371 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "371 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save);

                    VerifyAtelierAutoHeatingLifecycle(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("お試しモード・WaxFluidTrial シーンの不変検証", 0.8f) == true)
                        yield break;

                    VerifyTrialModesUnaffected(demo, onJudgmentLine);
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

                VerifyTrialSceneAutoHeatingOff(onJudgmentLine);
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void CheckAutoHeatingPolicy(Action<string> onJudgmentLine)
        {
            foreach (bool isRealPlay in new[] { false, true })
            {
                foreach (bool isBlending in new[] { false, true })
                {
                    foreach (WaxWorkStep step in Enum.GetValues(typeof(WaxWorkStep)))
                    {
                        foreach (bool spoonOverFurnace in new[] { false, true })
                        {
                            bool expected = isRealPlay && !isBlending && step == WaxWorkStep.Melt && spoonOverFurnace;
                            bool actual = ShouldAutoHeat(isRealPlay, isBlending, step, spoonOverFurnace);
                            Require(actual == expected,
                                $"371 ShouldAutoHeat({isRealPlay}, {isBlending}, {step}, {spoonOverFurnace}) = {actual} (期待: {expected})");
                        }
                    }
                }
            }

            WaxAtelierGuideEntry meltGuide = WaxOperationGuide.GetAtelierGuide(WaxWorkStep.Melt);
            Require(meltGuide.PrimaryButtonLabel == WaxOperationGuide.MoveToFurnaceButtonLabel,
                $"371 溶かす工程の主ボタンが「{WaxOperationGuide.MoveToFurnaceButtonLabel}」ではありません: '{meltGuide.PrimaryButtonLabel}'");
            Require(meltGuide.NextActionLine.Contains(WaxOperationGuide.MoveToFurnaceButtonLabel)
                && !meltGuide.NextActionLine.Contains(WaxOperationGuide.StartHeatingButtonLabel),
                $"371 溶かす工程の案内文に加熱ボタン表記が残っているか、炉移動案内がありません: '{meltGuide.NextActionLine}'");

            onJudgmentLine?.Invoke("PASS 371 自動加熱ポリシー全組み合わせ（実プレイ/お試し×調合×全6工程×炉上）とガイド文言が一致");
        }

        private static void VerifyAtelierAutoHeatingLifecycle(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonStationMotion motion = demo.spoonStationMotion;

            Require(demo.IsRealPlayAutoHeatingTarget, "371 Atelier 実プレイが自動加熱対象になっていません。");
            Require(demo.playCanvasUi != null && demo.playCanvasUi.IsVisible,
                "371 実プレイ Canvas UI が表示状態になっていません。");
            Require(!demo.playCanvasUi.HasAnyHeatingButtonInPlayCanvas(),
                "371 実プレイ Canvas UI に手動加熱ボタンが残っています。");
            Require(demo.playCanvasUi.MeltMoveToFurnaceButton != null,
                "371 溶かすパネルに［炉へ移動］ボタンがありません。");

            // LoadBeads 初期状態・1粒装填直後は非加熱。
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads && !demo.beadMelting.Heating,
                "371 初期状態（LoadBeads）で加熱が有効になっています。");
            Require(demo.playCanvasUi.ClickLoadLotCard(1) && demo.beadMelting.LoadedBeadCount == 1,
                "371 ロット1から1粒装填できませんでした。");
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads && !demo.beadMelting.Heating,
                "371 装填直後（LoadBeads）で加熱が有効になっています。");

            // Melt 遷移直後（作業場所上）は非加熱。
            demo.playCanvasUi.LoadProceedToMeltButton.onClick.Invoke();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt && !demo.SpoonOverFurnace && !demo.beadMelting.Heating,
                $"371 溶かす工程遷移直後（作業場所）の加熱状態が不正です: step={demo.workFlow.CurrentStep}, overFurnace={demo.SpoonOverFurnace}, heating={demo.beadMelting.Heating}");

            // 炉へ移動開始：移動途中は非加熱。
            demo.playCanvasUi.MeltMoveToFurnaceButton.onClick.Invoke();
            Require(motion.IsMoving && motion.Station == WaxSpoonStation.Furnace,
                "371 ［炉へ移動］ボタンで炉への移動が開始されませんでした。");
            motion.Advance(WaxSpoonStationMotion.Duration * 0.5f);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(motion.IsMoving && !demo.SpoonOverFurnace && !demo.beadMelting.Heating,
                "371 炉への移動途中で加熱が有効になっています。");

            // 炉到着：ボタン操作なしで自動加熱 ON になり温度が上昇する。
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(!motion.IsMoving && demo.SpoonOverFurnace && demo.beadMelting.Heating,
                $"371 炉到着後に自動で加熱 ON になりませんでした: moving={motion.IsMoving}, overFurnace={demo.SpoonOverFurnace}, heating={demo.beadMelting.Heating}");
            Require(demo.playCanvasUi.CurrentMeltStatusText.Contains("自動加熱中"),
                $"371 溶かすパネルの状態文言に「自動加熱中」が含まれていません: '{demo.playCanvasUi.CurrentMeltStatusText}'");

            for (int i = 0; i < 120; i++)
                demo.Advance();
            float heatedTemp = demo.beadMelting.SpoonTemperature;
            Require(heatedTemp > WaxBeadMelting.AmbientTemperature + 5f,
                $"371 自動加熱 ON 後 1 秒（120ステップ）でスプーン温度が十分に上がっていません: {heatedTemp:F2}℃");

            // 調合画面を開くと自動で OFF、戻ると自動で ON に復帰。
            Require(demo.TryEnterBlendingScreen(), "371 調合画面へ遷移できませんでした。");
            Require(!demo.beadMelting.Heating, "371 調合画面表示中に加熱が OFF になりませんでした。");
            Require(demo.TryExitBlendingScreen(), "371 調合画面から作業場へ戻れませんでした。");
            Require(demo.beadMelting.Heating, "371 調合画面から戻った後に自動加熱が復帰しませんでした。");

            // Melt 中に作業場所へ戻すと即 OFF、再び炉到着で ON。
            demo.MoveSpoonTo(WaxSpoonStation.Work);
            Require(!demo.beadMelting.Heating, "371 作業場所への移動開始時に加熱が OFF になりませんでした。");
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(!demo.SpoonOverFurnace && !demo.beadMelting.Heating,
                "371 作業場所到着後に加熱が有効になっています。");

            demo.playCanvasUi.MeltMoveToFurnaceButton.onClick.Invoke();
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(demo.SpoonOverFurnace && demo.beadMelting.Heating,
                "371 炉へ再移動した後に自動で加熱 ON になりませんでした。");

            // Pour 以降へ工程離脱：炉の上に残っていても自動で OFF になり温度が下がる。
            float tempBeforeLeave = demo.beadMelting.SpoonTemperature;
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour && demo.SpoonOverFurnace && !demo.beadMelting.Heating,
                $"371 Pour 遷移後に加熱が OFF になりませんでした: step={demo.workFlow.CurrentStep}, overFurnace={demo.SpoonOverFurnace}, heating={demo.beadMelting.Heating}");
            for (int i = 0; i < 60; i++)
                demo.Advance();
            Require(demo.beadMelting.SpoonTemperature < tempBeforeLeave,
                $"371 Pour 遷移後 0.5 秒（60ステップ）でスプーン温度が下がっていません: {tempBeforeLeave:F2}℃ -> {demo.beadMelting.SpoonTemperature:F2}℃");

            // Press / Cool / Release でも OFF。
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(1, true, true, false, false, false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Press && !demo.beadMelting.Heating,
                "371 Press 工程で加熱が有効になっています。");
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(0, false, true, true, false, false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Cool && !demo.beadMelting.Heating,
                "371 Cool 工程で加熱が有効になっています。");
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(0, false, true, true, true, false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Release && !demo.beadMelting.Heating,
                "371 Release 工程で加熱が有効になっています。");

            // ResetTrial で LoadBeads 復帰時も OFF。
            Require(demo.ResetTrial(), "371 ResetTrial に失敗しました。");
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads && !demo.beadMelting.Heating,
                "371 ResetTrial 後に加熱が有効になっています。");

            onJudgmentLine?.Invoke($"PASS 371 実プレイ自動加熱ライフサイクル確認（ボタン廃止・炉到着ON・1秒後 {heatedTemp:F1}℃・調合/作業場/Pour以降OFF・温度低下・再移動ON）");
        }

        private static void VerifyTrialModesUnaffected(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonStationMotion motion = demo.spoonStationMotion;

            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            Require(!demo.IsRealPlayAutoHeatingTarget,
                "371 MeltingTrial が自動加熱対象になっています。");

            demo.LoadFromTray(1, bulk: false);
            Require(demo.beadMelting.HasBatch, "371 MeltingTrial で1粒装填できませんでした。");
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt,
                $"371 MeltingTrial で Melt 工程へ遷移できませんでした: {demo.workFlow.CurrentStep}");

            demo.MoveSpoonTo(WaxSpoonStation.Furnace);
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.UpdateWorkFlow();
            demo.Advance();
            Require(demo.SpoonOverFurnace && !demo.beadMelting.Heating,
                "371 MeltingTrial（お試しモード）で炉到着時に自動加熱されてしまいました。");

            // お試しモードの手動制御（ON/OFF）は従来どおり機能する。
            demo.StartSpoonHeating();
            Require(demo.beadMelting.Heating, "371 MeltingTrial で手動加熱 ON が機能しません。");
            demo.StopSpoonHeating();
            Require(!demo.beadMelting.Heating, "371 MeltingTrial で手動加熱 OFF が機能しません。");

            onJudgmentLine?.Invoke("PASS 371 お試しモード（MeltingTrial）では自動加熱されず、手動ON/OFFを維持");
        }

        private static void VerifyTrialSceneAutoHeatingOff(Action<string> onJudgmentLine)
        {
            Scene trialScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.TrialScenePath);
            try
            {
                Require(trialScene.IsValid() && trialScene.isLoaded,
                    $"371 試作シーンを開けませんでした: {WaxAtelierSceneChecks.TrialScenePath}");
                WaxFluidDemo trialDemo = FindDemoInScene(trialScene);
                Require(trialDemo != null,
                    $"371 試作シーンに WaxFluidDemo が見つかりません: {WaxAtelierSceneChecks.TrialScenePath}");
                Require(trialDemo.IsTrialScene && !trialDemo.IsRealPlayAutoHeatingTarget,
                    $"371 試作シーンが自動加熱の対象外になっていません: scene='{trialDemo.gameObject.scene.name}', IsTrialScene={trialDemo.IsTrialScene}");
                Require(!ShouldAutoHeat(trialDemo.IsRealPlayAutoHeatingTarget, false, WaxWorkStep.Melt, true),
                    "371 試作シーンで ShouldAutoHeat が true を返しました。");

                onJudgmentLine?.Invoke($"PASS 371 試作シーン({WaxAtelierSceneChecks.TrialScenePath})は自動加熱の対象外");
            }
            finally
            {
                if (trialScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(trialScene);
            }
        }
    }
}
#endif
