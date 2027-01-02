#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目366：実プレイUI土台（F12 製作用UI切替・Canvas/EventSystem/Font 実行時生成・全7工程パネル排他切替・お試しモード維持）の検証。
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunPlayUiFoundationChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("実プレイUI表示ポリシー・お試しモード対象外判定", 0f) == true)
                yield break;

            CheckPlayUiVisibilityPolicy(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Canvas生成・F12切替・全7工程パネル排他切替・お試しモード往復", 0.25f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "366 Compute Shader と GPU インスタンシングが必要です。");
            var computeShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var particle = AssetDatabase.LoadAssetAtPath<Shader>("Assets/WaxFluidPrototype/WaxParticles.shader");
            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(computeShader != null && particle != null && lit != null && particle.isSupported,
                "366 検証に必要なシェーダーが見つからないか非対応です。");

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            Scene previewScene = EditorSceneManager.NewPreviewScene();
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                Require(previewScene.IsValid() && previewScene.isLoaded,
                    "366 検証用プレビューシーンを作成できませんでした。");
                var save = new WaxProductSave(Path.Combine(tempDir, WaxProductSave.FileName));

                var host = new GameObject("366 play ui foundation check") { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(host, previewScene);
                host.SetActive(false);
                var demo = host.AddComponent<WaxFluidDemo>();
                try
                {
                    demo.fluidShader = computeShader;
                    demo.particleShader = particle;
                    demo.litShader = lit;
                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save);

                    VerifyInitialCanvasAndHud(demo, onJudgmentLine);
                    VerifyF12ToggleRoundTrips(demo, onJudgmentLine);
                    VerifyAllStepPanelsExclusive(demo, onJudgmentLine);
                    VerifyTrialModeSwitching(demo, onJudgmentLine);
                }
                finally
                {
                    demo.SetFirstPersonCursorLock(false);
                    demo.ReleaseResources();
                    UnityEngine.Object.DestroyImmediate(host);
                }

                yield return null;

                if (reportProgress?.Invoke("WaxFluidTrial シーンが切替対象外であることを確認", 0.85f) == true)
                    yield break;

                VerifyTrialSceneUnaffected(onJudgmentLine);
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (previewScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(previewScene);
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void CheckPlayUiVisibilityPolicy(Action<string> onJudgmentLine)
        {
            // Atelier 実プレイ：既定は IMGUI 非表示・Canvas 表示、F12 ON で反転、OFF で復帰。
            Require(WaxPlayCanvasUi.IsRealPlayUiTarget(WaxPlayMode.FirstPersonPlay, "Atelier"),
                "366 Atelier × FirstPersonPlay が実プレイUI対象になっていません。");
            Require(!WaxPlayCanvasUi.ShouldDrawProductionImGui(WaxPlayMode.FirstPersonPlay, "Atelier", false, false)
                && WaxPlayCanvasUi.ShouldShowPlayCanvas(WaxPlayMode.FirstPersonPlay, "Atelier", false, false),
                "366 実プレイ既定で IMGUI 非表示／Canvas 表示になっていません。");
            Require(WaxPlayCanvasUi.ShouldDrawProductionImGui(WaxPlayMode.FirstPersonPlay, "Atelier", true, false)
                && !WaxPlayCanvasUi.ShouldShowPlayCanvas(WaxPlayMode.FirstPersonPlay, "Atelier", true, false),
                "366 F12 ON 時に IMGUI 表示／Canvas 非表示になっていません。");
            Require(WaxPlayCanvasUi.ShouldDrawProductionImGui(WaxPlayMode.FirstPersonPlay, "Atelier", false, true)
                && !WaxPlayCanvasUi.ShouldShowPlayCanvas(WaxPlayMode.FirstPersonPlay, "Atelier", false, true),
                "366 起動エラー時にエラー表示用 IMGUI へフォールバックしていません。");

            // 試験モード（PressTrial / MeltingTrial）：F12 の状態に関わらず常に IMGUI 表示・Canvas 非表示。
            foreach (WaxPlayMode trialMode in new[] { WaxPlayMode.PressTrial, WaxPlayMode.MeltingTrial })
            {
                Require(!WaxPlayCanvasUi.IsRealPlayUiTarget(trialMode, "Atelier"),
                    $"366 {trialMode} が実プレイUI対象と誤判定されています。");
                foreach (bool toggled in new[] { false, true })
                {
                    Require(WaxPlayCanvasUi.ShouldDrawProductionImGui(trialMode, "Atelier", toggled, false)
                        && !WaxPlayCanvasUi.ShouldShowPlayCanvas(trialMode, "Atelier", toggled, false),
                        $"366 {trialMode}（toggled={toggled}）で従来どおりの IMGUI 表示が維持されていません。");
                }
            }

            // WaxFluidTrial シーン：全プレイモード・F12 状態に関わらず従来どおり IMGUI 表示・Canvas 非表示。
            foreach (WaxPlayMode mode in new[] { WaxPlayMode.PressTrial, WaxPlayMode.MeltingTrial, WaxPlayMode.FirstPersonPlay })
            {
                Require(!WaxPlayCanvasUi.IsRealPlayUiTarget(mode, WaxPlayCanvasUi.TrialSceneName),
                    $"366 WaxFluidTrial × {mode} が実プレイUI対象と誤判定されています。");
                foreach (bool toggled in new[] { false, true })
                {
                    Require(WaxPlayCanvasUi.ShouldDrawProductionImGui(mode, WaxPlayCanvasUi.TrialSceneName, toggled, false)
                        && !WaxPlayCanvasUi.ShouldShowPlayCanvas(mode, WaxPlayCanvasUi.TrialSceneName, toggled, false),
                        $"366 WaxFluidTrial × {mode}（toggled={toggled}）で従来表示が維持されていません。");
                }
            }

            onJudgmentLine?.Invoke("PASS 366 実プレイ／試験モード／WaxFluidTrial の UI 表示ポリシーが期待どおり");
        }

        private static void VerifyInitialCanvasAndHud(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            Require(!demo.ShouldDrawProductionImGui,
                "366 実プレイ起動直後に製作用 IMGUI が表示状態になっています。");
            Require(demo.ShouldShowPlayCanvas,
                "366 実プレイ起動直後に Canvas UI が非表示になっています。");
            Require(demo.playCanvasUi != null
                && demo.playCanvasUi.RootCanvas != null
                && demo.playCanvasUi.ActiveEventSystem != null
                && demo.playCanvasUi.ResolvedFont != null,
                "366 実行時 Canvas / EventSystem / Font のいずれかが生成されていません。");
            Require(demo.playCanvasUi.IsVisible,
                "366 実プレイ起動直後に Canvas ルートがアクティブになっていません。");

            string expectedStep = $"工程：{WaxOperationGuide.GetAtelierGuide(WaxAtelierGuideState.LoadBeads).StateLabel}";
            string expectedMoney = $"所持金：{demo.productState.MoneyYen:N0}円";
            string expectedDay = $"{WaxGameClock.DayIndex(demo.productState)}日目";
            string expectedNext = WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.LoadBeads, demo.fluid.PressFrame.HasValue);
            Require(demo.playCanvasUi.CurrentStepNameText == expectedStep,
                $"366 初期工程表示が不一致です: '{demo.playCanvasUi.CurrentStepNameText}' vs '{expectedStep}'");
            Require(demo.playCanvasUi.CurrentMoneyText == expectedMoney,
                $"366 初期所持金表示が不一致です: '{demo.playCanvasUi.CurrentMoneyText}' vs '{expectedMoney}'");
            Require(demo.playCanvasUi.CurrentDayText == expectedDay,
                $"366 初期日数表示が不一致です: '{demo.playCanvasUi.CurrentDayText}' vs '{expectedDay}'");
            Require(demo.playCanvasUi.CurrentNextActionText == expectedNext,
                $"366 初期の次アクション案内文が項目342と不一致です: '{demo.playCanvasUi.CurrentNextActionText}' vs '{expectedNext}'");

            onJudgmentLine?.Invoke($"PASS 366 実行時 Canvas・EventSystem・Font 生成済み（方式：{demo.playCanvasUi.FontMethodDescription}）および常駐HUD一致");
        }

        private static void VerifyF12ToggleRoundTrips(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            for (int cycle = 0; cycle < 2; cycle++)
            {
                demo.ToggleProductionImGui();
                Require(demo.ShouldDrawProductionImGui && !demo.ShouldShowPlayCanvas && !demo.playCanvasUi.IsVisible,
                    $"366 F12 切替({cycle + 1}回目・表示)で製作用 IMGUI 表示／Canvas 非表示になりませんでした。");
                Require(!demo.firstPersonCursorLocked,
                    $"366 F12 切替({cycle + 1}回目・表示)で一人称カーソルロックが解除されていません。");

                demo.ToggleProductionImGui();
                Require(!demo.ShouldDrawProductionImGui && demo.ShouldShowPlayCanvas && demo.playCanvasUi.IsVisible,
                    $"366 F12 切替({cycle + 1}回目・非表示)で製作用 IMGUI 非表示／Canvas 再表示に戻りませんでした。");
            }

            onJudgmentLine?.Invoke("PASS 366 F12 相当のトグル2往復で 製作用IMGUI 非表示→表示→非表示 と Canvas 排他切替を確認");
        }

        private static void VerifyAllStepPanelsExclusive(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            bool framePlaced = demo.fluid.PressFrame.HasValue;

            // ① 入れる
            demo.workFlow.Reset();
            demo.SyncPlayCanvasUi();
            VerifyOnlyPanelActive(demo.playCanvasUi, WaxAtelierGuideState.LoadBeads,
                WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.LoadBeads, framePlaced));

            // ② 溶かす
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 5, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            VerifyOnlyPanelActive(demo.playCanvasUi, WaxAtelierGuideState.Melt,
                WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.Melt, framePlaced));

            // ③ 注ぐ
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 5, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            VerifyOnlyPanelActive(demo.playCanvasUi, WaxAtelierGuideState.Pour,
                WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.Pour, framePlaced));

            // ④ 押す
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 5, allSpoonWaxMelted: true, hasPouredPool: true,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            VerifyOnlyPanelActive(demo.playCanvasUi, WaxAtelierGuideState.Press,
                WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.Press, framePlaced));

            // ⑤ 冷やす
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            VerifyOnlyPanelActive(demo.playCanvasUi, WaxAtelierGuideState.Cool,
                WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.Cool, framePlaced));

            // ⑥ 外す
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: true, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            VerifyOnlyPanelActive(demo.playCanvasUi, WaxAtelierGuideState.Release,
                WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.Release, framePlaced));

            // ⑥ 外す → ① 入れる（完成品確定復帰）
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: true));
            demo.SyncPlayCanvasUi();
            VerifyOnlyPanelActive(demo.playCanvasUi, WaxAtelierGuideState.LoadBeads,
                WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.LoadBeads, framePlaced));

            // 調合パネル
            Require(demo.TryEnterBlendingScreen(), "366 調合モードへ遷移できませんでした。");
            VerifyOnlyPanelActive(demo.playCanvasUi, WaxAtelierGuideState.Blending,
                WaxOperationGuide.FormatAtelierNextAction(WaxAtelierGuideState.Blending));

            Require(demo.TryExitBlendingScreen(), "366 調合モードから作業場へ戻れませんでした。");
            VerifyOnlyPanelActive(demo.playCanvasUi, WaxAtelierGuideState.LoadBeads,
                WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.LoadBeads, framePlaced));

            onJudgmentLine?.Invoke("PASS 366 6工程＋調合の全7パネルが排他的に切り替わり、工程名・案内文が項目342と完全一致");
        }

        private static void VerifyOnlyPanelActive(
            WaxPlayCanvasUi ui,
            WaxAtelierGuideState expectedState,
            string expectedNextAction)
        {
            Require(ui.ActivePanelState == expectedState,
                $"366 ActivePanelState が不一致です: {ui.ActivePanelState} vs {expectedState}");
            Require(ui.ActiveStepPanelCount() == 1,
                $"366 同時に有効な工程パネルが1件ではありません（{expectedState}時）: {ui.ActiveStepPanelCount()}");

            foreach (WaxAtelierGuideState state in Enum.GetValues(typeof(WaxAtelierGuideState)))
            {
                GameObject panel = ui.GetStepPanel(state);
                Require(panel != null, $"366 工程パネル {state} が生成されていません。");
                bool expectedActive = state == expectedState;
                Require(panel.activeSelf == expectedActive,
                    $"366 状態 {expectedState} のときパネル {state}.activeSelf が {expectedActive} ではありません。");
            }

            string expectedStepName = $"工程：{WaxOperationGuide.GetAtelierGuide(expectedState).StateLabel}";
            Require(ui.CurrentStepNameText == expectedStepName,
                $"366 工程名テキストが不一致です: '{ui.CurrentStepNameText}' vs '{expectedStepName}'");
            Require(ui.CurrentNextActionText == expectedNextAction,
                $"366 次アクション案内文が項目342と不一致です: '{ui.CurrentNextActionText}' vs '{expectedNextAction}'");
        }

        private static void VerifyTrialModeSwitching(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            demo.SelectPlayMode(WaxPlayMode.PressTrial);
            Require(demo.ShouldDrawProductionImGui && !demo.ShouldShowPlayCanvas && !demo.playCanvasUi.IsVisible,
                "366 押印試験への切替後に製作用 IMGUI 表示／Canvas 非表示になりませんでした。");
            demo.ToggleProductionImGui();
            Require(demo.ShouldDrawProductionImGui && !demo.playCanvasUi.IsVisible,
                "366 押印試験中に F12 切替が誤作動しました。");

            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            Require(demo.ShouldDrawProductionImGui && !demo.ShouldShowPlayCanvas && !demo.playCanvasUi.IsVisible,
                "366 溶かす試験への切替後に製作用 IMGUI 表示／Canvas 非表示になりませんでした。");

            demo.SelectPlayMode(WaxPlayMode.FirstPersonPlay);
            Require(!demo.ShouldDrawProductionImGui && demo.ShouldShowPlayCanvas && demo.playCanvasUi.IsVisible,
                "366 実プレイへの復帰後に製作用 IMGUI 非表示／Canvas 表示に戻りませんでした。");

            onJudgmentLine?.Invoke("PASS 366 押印試験／溶かす試験では従来 IMGUI 表示を維持し、実プレイ復帰で Canvas UI へ戻ることを確認");
        }

        private static void VerifyTrialSceneUnaffected(Action<string> onJudgmentLine)
        {
            Scene trialScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.TrialScenePath);
            try
            {
                Require(trialScene.IsValid() && trialScene.isLoaded,
                    $"366 試作シーンを開けませんでした: {WaxAtelierSceneChecks.TrialScenePath}");

                WaxFluidDemo trialDemo = null;
                GameObject[] roots = trialScene.GetRootGameObjects();
                for (int i = 0; i < roots.Length; i++)
                {
                    trialDemo = roots[i].GetComponentInChildren<WaxFluidDemo>(includeInactive: true);
                    if (trialDemo != null) break;
                }
                Require(trialDemo != null,
                    $"366 試作シーンに WaxFluidDemo が見つかりません: {WaxAtelierSceneChecks.TrialScenePath}");
                Require(trialDemo.IsTrialScene,
                    $"366 試作シーンの IsTrialScene が false です: scene='{trialDemo.gameObject.scene.name}'");
                Require(!WaxPlayCanvasUi.IsRealPlayUiTarget(WaxPlayMode.FirstPersonPlay, trialDemo.gameObject.scene.name)
                    && WaxPlayCanvasUi.ShouldDrawProductionImGui(WaxPlayMode.FirstPersonPlay, trialDemo.gameObject.scene.name, false, false)
                    && !WaxPlayCanvasUi.ShouldShowPlayCanvas(WaxPlayMode.FirstPersonPlay, trialDemo.gameObject.scene.name, false, false),
                    "366 WaxFluidTrial シーンが実プレイUI切替の対象外になっていません。");

                onJudgmentLine?.Invoke($"PASS 366 試作シーン({WaxAtelierSceneChecks.TrialScenePath})は IsTrialScene=true で従来 IMGUI 表示を維持");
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
