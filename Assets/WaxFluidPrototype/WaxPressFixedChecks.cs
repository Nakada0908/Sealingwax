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
    // 項目393：本番（実プレイ）では押し深さ（1.1mm）・押す速さ（22mm/s）を既定値固定・切替廃止とし、
    // 試作モード（PressTrial / MeltingTrial および WaxFluidTrial シーン）では現行どおり変更可能であることを検証する。
    public sealed partial class WaxFluidDemo
    {
        private const float PressFixedTolerance = 1e-4f;

        internal static IEnumerable<object> RunPressFixedChecks(
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("既定値参照・固定ポリシー・操作ガイドの検証", 0f) == true)
                yield break;

            CheckPressFixedPolicyAndDefaults(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Atelier 実プレイの固定・切替廃止・試作モード維持の検証", 0.3f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "393 Compute Shader と GPU インスタンシングが必要です。");

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var save = new WaxProductSave(Path.Combine(tempDir, WaxProductSave.FileName));
                Scene atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                WaxFluidDemo demo = null;
                try
                {
                    Require(atelierScene.IsValid() && atelierScene.isLoaded,
                        $"393 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "393 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save, initializeNewGame: true);

                    VerifyAtelierRealPlayPressFixed(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("試作モード切替時の変更と実プレイ復帰時の再固定検証", 0.7f) == true)
                        yield break;

                    VerifyTrialModePressAdjustableAndReturn(demo, onJudgmentLine);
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

                yield return null;

                if (reportProgress?.Invoke("WaxFluidTrial 試作シーンの非固定検証", 0.9f) == true)
                    yield break;

                VerifyTrialScenePressNotFixed(onJudgmentLine);
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void CheckPressFixedPolicyAndDefaults(Action<string> onJudgmentLine)
        {
            Require(Mathf.Abs(DefaultPressSpeed - 22f) <= PressFixedTolerance,
                $"393 DefaultPressSpeed が既定値 22mm/s ではありません: {DefaultPressSpeed}");
            Require(Mathf.Abs(PressSpeeds[DefaultPressSpeedIndex] - DefaultPressSpeed) <= PressFixedTolerance,
                $"393 PressSpeeds[DefaultPressSpeedIndex] ({PressSpeeds[DefaultPressSpeedIndex]}) が DefaultPressSpeed ({DefaultPressSpeed}) と一致しません。");
            Require(Mathf.Abs(DefaultMinimumGap - 1.1f) <= PressFixedTolerance
                && Mathf.Abs(LoweredStampHeights[DefaultGapIndex] - DefaultMinimumGap) <= PressFixedTolerance,
                $"393 DefaultMinimumGap が既定値 1.1mm ではありません: {DefaultMinimumGap}");

            string[] scenes = { "Atelier", WaxPlayCanvasUi.TrialSceneName };
            foreach (string sceneName in scenes)
            {
                bool isTrial = WaxPlayCanvasUi.IsTrialSceneName(sceneName);
                foreach (WaxPlayMode mode in Enum.GetValues(typeof(WaxPlayMode)))
                {
                    bool expected = !isTrial && mode == WaxPlayMode.FirstPersonPlay;
                    bool actual = ShouldFixPressParameters(mode, sceneName);
                    Require(actual == expected,
                        $"393 ShouldFixPressParameters({mode}, {sceneName}) = {actual} (期待: {expected})");
                }
            }

            foreach (bool isMelting in new[] { false, true })
            {
                var snapshot = new WaxPlayUiSnapshot
                {
                    WorkStep = WaxWorkStep.Press,
                    IsMeltingMode = isMelting,
                    CanStartPress = true,
                };
                string next = WaxOperationGuide.FormatPlayNextAction(snapshot);
                Require(next.Contains(WaxOperationGuide.HeadPressButtonLabel) && !next.Contains("押し深さ"),
                    $"393 Press 工程の案内文が固定仕様と一致しません (melting={isMelting}): {next}");
            }

            onJudgmentLine?.Invoke("PASS 393 既定値参照(1.1mm/22mm/s)・固定ポリシー全組み合わせ・Press案内文の一致");
        }

        private static void VerifyAtelierRealPlayPressFixed(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            Require(demo.IsPressParametersFixed, "393 Atelier 実プレイで IsPressParametersFixed が偽です。");
            Require(Mathf.Abs(demo.EffectivePressSpeed - DefaultPressSpeed) <= PressFixedTolerance
                && Mathf.Abs(demo.EffectiveMinimumGap - DefaultMinimumGap) <= PressFixedTolerance
                && Mathf.Abs(demo.MinimumStampHeight(0f) - DefaultMinimumGap) <= PressFixedTolerance,
                $"393 実プレイ初期値が既定値ではありません: speed={demo.EffectivePressSpeed}, gap={demo.EffectiveMinimumGap}");

            WaxPlayCanvasUi ui = demo.playCanvasUi;
            Require(ui != null && !ui.HasAnyPressTuningButtonInPlayCanvas(),
                "393 実プレイ Canvas UI に押し深さ／押す速さの切替ボタンが残っています。");

            GameObject pressPanel = ui.GetStepPanel(WaxAtelierGuideState.Press);
            Require(pressPanel != null, "393 StepPanel_Press が見つかりません。");
            Button[] pressButtons = pressPanel.GetComponentsInChildren<Button>(includeInactive: true);
            for (int i = 0; i < pressButtons.Length; i++)
            {
                Text[] texts = pressButtons[i].GetComponentsInChildren<Text>(includeInactive: true);
                for (int t = 0; t < texts.Length; t++)
                {
                    string label = texts[t].text ?? string.Empty;
                    Require(!label.Contains("押す速さ") && !label.Contains("押し深さ")
                        && !label.Contains("最小隙間") && !label.Contains("切り替え"),
                        $"393 StepPanel_Press に切替ボタンが残っています: {label}");
                }
            }

            foreach (bool isMelting in new[] { true, false })
            {
                var snapshot = new WaxPlayUiSnapshot
                {
                    ActiveState = WaxAtelierGuideState.Press,
                    WorkStep = WaxWorkStep.Press,
                    IsMeltingMode = isMelting,
                    CanStartPress = true,
                    CanCycleGap = false,
                    HeadName = "検証用ヘッド",
                    PressSpeed = demo.EffectivePressSpeed,
                    MinimumGap = demo.EffectiveMinimumGap,
                };
                ui.Sync(snapshot);
                string status = pressPanel.transform.Find("Status").GetComponent<Text>().text;
                Require(status.Contains("1.1mm") && status.Contains("22mm/s") && !status.Contains("深さを変更"),
                    $"393 StepPanel_Press の状態表示が固定値と一致しません (melting={isMelting}): {status}");
            }

            demo.CyclePressSpeed();
            demo.CycleGap();
            Require(demo.pressSpeedIndex == DefaultPressSpeedIndex
                && demo.gapIndex == DefaultGapIndex
                && Mathf.Abs(demo.EffectivePressSpeed - DefaultPressSpeed) <= PressFixedTolerance
                && Mathf.Abs(demo.EffectiveMinimumGap - DefaultMinimumGap) <= PressFixedTolerance,
                "393 実プレイで CyclePressSpeed / CycleGap が状態を変化させました。");

            // 内部インデックスが万一ズレても実プレイ中の実効値・到達高さは既定値に固定されること。
            demo.pressSpeedIndex = 0;
            demo.gapIndex = 0;
            Require(Mathf.Abs(demo.EffectivePressSpeed - DefaultPressSpeed) <= PressFixedTolerance
                && Mathf.Abs(demo.EffectiveMinimumGap - DefaultMinimumGap) <= PressFixedTolerance
                && Mathf.Abs(demo.MinimumStampHeight(0f) - DefaultMinimumGap) <= PressFixedTolerance,
                "393 内部インデックス変更後も実プレイで既定値に固定されませんでした。");
            demo.pressSpeedIndex = DefaultPressSpeedIndex;
            demo.gapIndex = DefaultGapIndex;

            onJudgmentLine?.Invoke("PASS 393 Atelier 実プレイ：1.1mm/22mm/s固定・切替ボタン不在・Cycle無変化・実効値ガード");
        }

        private static void VerifyTrialModePressAdjustableAndReturn(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            demo.SelectPlayMode(WaxPlayMode.PressTrial);
            Require(!demo.IsPressParametersFixed && !demo.meltingMode,
                "393 PressTrial で IsPressParametersFixed が真または meltingMode が真です。");

            var seenSpeeds = new List<float>(PressSpeeds.Length);
            for (int i = 0; i < PressSpeeds.Length; i++)
            {
                demo.CyclePressSpeed();
                seenSpeeds.Add(demo.EffectivePressSpeed);
            }
            Require(Mathf.Abs(seenSpeeds[0] - 50f) <= PressFixedTolerance
                && Mathf.Abs(seenSpeeds[1] - 5f) <= PressFixedTolerance
                && Mathf.Abs(seenSpeeds[2] - DefaultPressSpeed) <= PressFixedTolerance,
                $"393 PressTrial で押す速さが循環しません: [{string.Join(", ", seenSpeeds)}]");

            var seenGaps = new List<float>(LoweredStampHeights.Length);
            for (int i = 0; i < LoweredStampHeights.Length; i++)
            {
                demo.CycleGap();
                Require(Mathf.Abs(demo.MinimumStampHeight(0f) - demo.EffectiveMinimumGap) <= PressFixedTolerance,
                    "393 PressTrial の MinimumStampHeight が EffectiveMinimumGap と一致しません。");
                seenGaps.Add(demo.EffectiveMinimumGap);
            }
            Require(Mathf.Abs(seenGaps[0] - WaxFluidSimulation.ReferencePressGap) <= PressFixedTolerance
                && Mathf.Abs(seenGaps[1] - WaxFluidSimulation.RimPressGap) <= PressFixedTolerance
                && Mathf.Abs(seenGaps[2] - 1.5f) <= PressFixedTolerance
                && Mathf.Abs(seenGaps[3] - DefaultMinimumGap) <= PressFixedTolerance,
                $"393 PressTrial で押し深さが循環しません: [{string.Join(", ", seenGaps)}]");

            // 非既定値（50mm/s, ReferencePressGap）に変更して実降下 1 ステップで速度が反映されること。
            demo.CyclePressSpeed(); // 50 mm/s
            demo.CycleGap();        // ReferencePressGap
            Require(Mathf.Abs(demo.EffectivePressSpeed - 50f) <= PressFixedTolerance
                && Mathf.Abs(demo.EffectiveMinimumGap - WaxFluidSimulation.ReferencePressGap) <= PressFixedTolerance,
                "393 試作モードの非既定設定が保持されませんでした。");
            float startHeight = demo.stampHeight;
            demo.TogglePress();
            demo.Advance();
            float expectedHeight = Mathf.MoveTowards(
                startHeight, demo.MinimumStampHeight(0f), 50f * WaxFluidSimulation.StepSeconds);
            Require(Mathf.Abs(demo.stampHeight - expectedHeight) <= PressFixedTolerance,
                $"393 試作モードの押下速度が物理ステップへ反映されません: actual={demo.stampHeight:F6}, expected={expectedHeight:F6}");

            // 実プレイへ戻すと既定インデックス・固定値へ復帰し、再び切替が無効化されること。
            demo.SelectPlayMode(WaxPlayMode.FirstPersonPlay);
            Require(demo.IsPressParametersFixed
                && demo.pressSpeedIndex == DefaultPressSpeedIndex
                && demo.gapIndex == DefaultGapIndex
                && Mathf.Abs(demo.EffectivePressSpeed - DefaultPressSpeed) <= PressFixedTolerance
                && Mathf.Abs(demo.EffectiveMinimumGap - DefaultMinimumGap) <= PressFixedTolerance,
                "393 試作モードから実プレイ復帰時に既定値固定へ戻りませんでした。");
            demo.CyclePressSpeed();
            demo.CycleGap();
            Require(demo.pressSpeedIndex == DefaultPressSpeedIndex && demo.gapIndex == DefaultGapIndex,
                "393 実プレイ復帰後に CyclePressSpeed / CycleGap が有効なままでした。");

            onJudgmentLine?.Invoke("PASS 393 試作モード（PressTrial）：速さ・深さの循環変更と実降下反映・実プレイ復帰時の再固定");
        }

        private static void VerifyTrialScenePressNotFixed(Action<string> onJudgmentLine)
        {
            Scene trialScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.TrialScenePath);
            try
            {
                Require(trialScene.IsValid() && trialScene.isLoaded,
                    $"393 試作シーンを開けませんでした: {WaxAtelierSceneChecks.TrialScenePath}");
                WaxFluidDemo trialDemo = FindDemoInScene(trialScene);
                Require(trialDemo != null, "393 試作シーンに WaxFluidDemo が見つかりません。");
                Require(trialDemo.IsTrialScene
                    && !ShouldFixPressParameters(WaxPlayMode.FirstPersonPlay, trialDemo.gameObject.scene.name)
                    && !ShouldFixPressParameters(WaxPlayMode.PressTrial, trialDemo.gameObject.scene.name),
                    $"393 試作シーン({WaxAtelierSceneChecks.TrialScenePath})で固定判定が真になっています。");
                onJudgmentLine?.Invoke($"PASS 393 試作シーン({WaxAtelierSceneChecks.TrialScenePath})は固定対象外");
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
