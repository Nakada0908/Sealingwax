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
    // 項目375（項目383で読み替え）：加熱中の近接カメラ視点でのドラッグ攪拌
    // （許可条件・ドラッグ→攪拌入力接続・非ドラッグ無攪拌・トグル共存・拡大表示不在・炉離脱/Pour解除・お試し維持）の検証。
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunMeltDragStirChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("近接視点・ドラッグ攪拌の判定関数検証", 0f) == true)
                yield break;

            CheckMeltDragStirTargetPolicy(onJudgmentLine);
            CheckMeltDragStirPolicy(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Atelier 実プレイの近接視点・ドラッグ攪拌検証", 0.35f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "375 Compute Shader と GPU インスタンシングが必要です。");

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
                        new WaxLot(2, WaxShopCatalog.ShapeId, WaxBeadMelting.GramsPerBead * 5,
                            WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead * 5),
                            WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    },
                    NextLotId = 3,
                    NextTransactionId = 1,
                };
                save.Save(state);

                Scene atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                WaxFluidDemo demo = null;
                try
                {
                    Require(atelierScene.IsValid() && atelierScene.isLoaded,
                        $"375 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "375 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save);

                    VerifyMeltCloseupAndAutoHeat(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("非ドラッグ無攪拌・ドラッグ入力の物理攪拌反映確認", 0.6f) == true)
                        yield break;

                    VerifyMeltDragConnectsToPhysics(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("トグル攪拌共存・炉離脱・工程離脱・お試し不変確認", 0.85f) == true)
                        yield break;

                    VerifyMeltToggleCoexistenceAndExit(demo, onJudgmentLine);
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

        private static void CheckMeltDragStirTargetPolicy(Action<string> onJudgmentLine)
        {
            foreach (bool showPlayCanvas in new[] { false, true })
            {
                foreach (bool seated in new[] { false, true })
                {
                    foreach (bool closeup in new[] { false, true })
                    {
                        foreach (bool encyclopedia in new[] { false, true })
                        {
                            foreach (bool inventory in new[] { false, true })
                            {
                                foreach (bool screenOverlay in new[] { false, true })
                                {
                                    bool expected = showPlayCanvas
                                        && seated
                                        && closeup
                                        && !encyclopedia
                                        && !inventory
                                        && !screenOverlay;
                                    bool actual = ShouldAllowMeltHeatingDragStir(
                                        showPlayCanvas, seated, closeup, encyclopedia, inventory, screenOverlay);
                                    Require(actual == expected,
                                        $"375 ShouldAllowMeltHeatingDragStir 不一致: actual={actual}, expected={expected}");
                                }
                            }
                        }
                    }
                }
            }

            onJudgmentLine?.Invoke("PASS 375（383読み替え）近接視点ドラッグ攪拌対象ポリシー全64組み合わせ一致");
        }

        private static void CheckMeltDragStirPolicy(Action<string> onJudgmentLine)
        {
            Require(CanUseMeltDragStir(true, true, false), "375 ドラッグ許可条件（近接視点・溶かし・停止）が true になりません。");
            Require(!CanUseMeltDragStir(false, true, false), "375 近接視点外なのにドラッグ許可されています。");
            Require(!CanUseMeltDragStir(true, false, false), "375 meltingMode=false でドラッグ許可されています。");
            Require(!CanUseMeltDragStir(true, true, true), "375 スプーン移動中にドラッグ許可されています。");

            const float startRadius = WaxFluidSimulation.SpoonRadius;
            const float maxRadius = WaxFluidSimulation.SpoonRadius - 1.5f;
            const float dt = 1f / 60f;

            // ドラッグしていない時：攪拌なし・速度0。
            WaxMeltDragStirResult idle = EvaluateMeltDragStir(
                canDragStir: true, currentlyManualStirring: false, currentTargetXZ: Vector2.zero,
                leftPressedThisFrame: false, leftHeld: false, leftReleasedThisFrame: false,
                pointerOverUi: false, hasHit: true, hitXZ: new Vector2(4f, 0f),
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(!idle.ManualStirring && idle.Velocity == Vector3.zero && !idle.ClearToggleStirring,
                "375 非ドラッグ時に攪拌が有効または速度が発生しています。");

            // UI 上クリック・ボウル外クリック：開始しない。
            WaxMeltDragStirResult onUi = EvaluateMeltDragStir(
                true, false, Vector2.zero, true, true, false,
                pointerOverUi: true, hasHit: true, hitXZ: new Vector2(2f, 0f),
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(!onUi.ManualStirring && onUi.Velocity == Vector3.zero,
                "375 UI 上クリックでドラッグ攪拌が開始されました。");

            WaxMeltDragStirResult outside = EvaluateMeltDragStir(
                true, false, Vector2.zero, true, true, false,
                pointerOverUi: false, hasHit: true, hitXZ: new Vector2(startRadius + 5f, 0f),
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(!outside.ManualStirring && outside.Velocity == Vector3.zero,
                "375 ボウル外クリックでドラッグ攪拌が開始されました。");

            // ボウル内押下：開始・トグル解除フラグ・クランプ・初速0。
            WaxMeltDragStirResult start = EvaluateMeltDragStir(
                true, false, Vector2.zero, true, true, false,
                pointerOverUi: false, hasHit: true, hitXZ: new Vector2(startRadius - 0.1f, 0f),
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(start.ManualStirring && start.ClearToggleStirring && start.Velocity == Vector3.zero
                && start.TargetXZ.magnitude <= maxRadius + 1e-4f,
                $"375 ボウル内押下の開始結果が不正です: stirring={start.ManualStirring}, clearToggle={start.ClearToggleStirring}, target={start.TargetXZ}");

            // ドラッグ移動：追従＆最大速度クランプ。
            WaxMeltDragStirResult move = EvaluateMeltDragStir(
                true, true, Vector2.zero, false, true, false,
                pointerOverUi: false, hasHit: true, hitXZ: new Vector2(12f, 0f),
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            float expectedStep = MaxManualStirSpeedMmPerSecond * dt;
            Require(move.ManualStirring && !move.ClearToggleStirring
                && Mathf.Abs(move.TargetXZ.x - expectedStep) <= 1e-4f
                && move.Velocity.x > 0f
                && move.Velocity.magnitude <= MaxManualStirSpeedMmPerSecond + 1e-3f,
                $"375 ドラッグ移動の結果が不正です: target={move.TargetXZ}, vel={move.Velocity}");

            // 解放フレーム：停止・速度0。
            WaxMeltDragStirResult release = EvaluateMeltDragStir(
                true, true, move.TargetXZ, false, true, true,
                pointerOverUi: false, hasHit: true, hitXZ: move.TargetXZ,
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(!release.ManualStirring && release.Velocity == Vector3.zero,
                "375 ボタン解放フレームでドラッグ攪拌が停止しませんでした。");

            onJudgmentLine?.Invoke("PASS 375 ドラッグ攪拌判定関数（非ドラッグ無攪拌・UI/ボウル外抑止・開始/速度制限追従/解放停止）");
        }

        private static void VerifyMeltCloseupAndAutoHeat(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;

            Require(demo.playCanvasUi.ClickLoadLotCard(1), "375 ロット1の1粒投入に失敗しました。");
            demo.playCanvasUi.LoadProceedToMeltButton.onClick.Invoke();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt,
                $"375 溶かす工程へ遷移できませんでした: {demo.workFlow.CurrentStep}");
            Require(!overlay.IsVisible && !demo.IsHeatingCloseupCameraActive && !demo.IsMeltDragStirTarget,
                "375 Melt 遷移直後（炉外）で拡大表示または近接視点が有効になっています。");
            Require(!demo.playCanvasUi.HasAnyEnlargedViewButtonInMeltPanel(),
                "375 溶かすパネルに廃止対象の［拡大表示］ボタンが残っています。");

            // 炉へ移動して着座（371 自動加熱 ON ＋ 383 近接カメラ遷移）。
            demo.playCanvasUi.MeltMoveToFurnaceButton.onClick.Invoke();
            WaxSpoonStationMotion motion = demo.spoonStationMotion;
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            demo.AdvanceSeatedStepCamera(demo.stepCameraTransitionSeconds + 0.05f);
            demo.PositionCamera();
            demo.UpdateTrialPresentation();

            Require(demo.SpoonOverFurnace && demo.beadMelting.Heating,
                "375 炉着座後に自動加熱（371）が ON になっていません。");
            Require(demo.IsHeatingCloseupCameraActive && demo.IsMeltDragStirTarget && !overlay.IsVisible,
                $"375 炉着座後の近接視点・オーバーレイ状態が不正です: closeup={demo.IsHeatingCloseupCameraActive}, dragTarget={demo.IsMeltDragStirTarget}, overlay={overlay.IsVisible}");
            Require(!demo.meltingStage.StirrerVisible,
                "375 炉上で停止中の攪拌棒が表示されています（374整合違反）。");

            float tempBefore = demo.beadMelting.SpoonTemperature;
            for (int i = 0; i < 60; i++)
                demo.Advance();
            Require(demo.beadMelting.Heating && demo.beadMelting.SpoonTemperature > tempBefore
                && demo.playCanvasUi.CurrentMeltStatusText.Contains("自動加熱中"),
                $"375 近接視点中の自動加熱・温度表示が継続していません: heating={demo.beadMelting.Heating}, temp={tempBefore:F2}->{demo.beadMelting.SpoonTemperature:F2}");

            onJudgmentLine?.Invoke("PASS 375（383読み替え）拡大表示不在・炉着座で近接視点＆ドラッグ攪拌有効・待機時攪拌棒非表示・自動加熱継続を確認");
        }

        private static void VerifyMeltDragConnectsToPhysics(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            float planeY = demo.meltingStage.StirrerPlaneLocalY;
            demo.AdvanceSeatedStepCamera(demo.stepCameraTransitionSeconds + 0.05f);
            demo.PositionCamera();

            // 液体粒子を確実に配置し、非ドラッグ時は攪拌が起きないことを確認する。
            float spoonTemp = demo.fluid.TemperatureLimit;
            demo.fluid.SetSpoonTemperature(spoonTemp);
            Require(demo.meltingStage.Emit(0, 0, demo.fluid.PortionsPerBead, spoonTemp),
                "375 検証用の液体粒子を生成できませんでした。");
            for (int i = 0; i < 20; i++)
                demo.Advance();

            Require(!demo.manualStirring && !demo.stirring && !demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared == 0f,
                $"375 非ドラッグ・非トグル時に攪拌が起きています: manual={demo.manualStirring}, toggle={demo.stirring}, active={demo.fluid.IsStirrerActive}, speedSq={demo.fluid.StirrerSpeedSquared}");

            Vector4[] beforeDragPositions = Positions(demo.fluid);
            int sampleCount = beforeDragPositions.Length;
            Require(sampleCount > 0, "375 液体粒子が生成されていません。");

            // 近接メインカメラ（demoCamera）のスクリーン座標経由で押下 → ドラッグ移動 → Advance()。
            Vector3 startLocal = new(0f, planeY, 0f);
            Vector3 dragLocal = new(6f, planeY, 0f);
            bool projectedStart = demo.meltingStage.TryProjectLocalPointToScreen(demo.demoCamera, startLocal, out Vector2 startScreen);
            bool projectedDrag = demo.meltingStage.TryProjectLocalPointToScreen(demo.demoCamera, dragLocal, out Vector2 dragScreen);
            Require(projectedStart && projectedDrag,
                "375 近接視点カメラからスプーンローカル座標をスクリーン座標へ変換できませんでした。");

            demo.ApplyMeltDragScreenInput(
                startScreen, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false,
                pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
            Require(demo.manualStirring, "375 近接視点内クリックで manualStirring が true になりません。");

            // 複数ステップに渡ってドラッグ移動し、既存攪拌物理への接続と粒子の変位を確認する。
            float maxObservedDisplacement = 0f;
            float maxObservedStirrerSpeedSq = 0f;
            Vector3 stirrerStart = demo.meltingStage.StirrerTipLocal;
            for (int i = 1; i <= 12; i++)
            {
                Vector2 stepScreen = Vector2.Lerp(startScreen, dragScreen, i / 12f);
                demo.ApplyMeltDragScreenInput(
                    stepScreen, leftPressedThisFrame: false, leftHeld: true, leftReleasedThisFrame: false,
                    pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
                demo.Advance();
                demo.UpdateTrialPresentation();
                maxObservedStirrerSpeedSq = Mathf.Max(maxObservedStirrerSpeedSq, demo.fluid.StirrerSpeedSquared);
                Require(demo.fluid.IsStirrerActive && demo.meltingStage.StirrerVisible,
                    "375 ドラッグ中に fluid.IsStirrerActive または攪拌棒表示が false です。");
            }
            Vector3 stirrerEnd = demo.meltingStage.StirrerTipLocal;
            Vector4[] afterDragPositions = Positions(demo.fluid);
            for (int i = 0; i < sampleCount; i++)
            {
                float d = Vector3.Distance(
                    new Vector3(beforeDragPositions[i].x, beforeDragPositions[i].y, beforeDragPositions[i].z),
                    new Vector3(afterDragPositions[i].x, afterDragPositions[i].y, afterDragPositions[i].z));
                maxObservedDisplacement = Mathf.Max(maxObservedDisplacement, d);
            }

            Require(maxObservedStirrerSpeedSq > 0f,
                $"375 ドラッグ中に攪拌速度が反映されていません: speedSq={maxObservedStirrerSpeedSq}");
            Require(stirrerEnd.x > stirrerStart.x + 1f,
                $"375 ドラッグに攪拌棒の先端位置が追従していません: {stirrerStart} -> {stirrerEnd}");
            Require(maxObservedDisplacement > 0.05f,
                $"375 ドラッグ攪拌で液体粒子が十分に応答していません: maxDisp={maxObservedDisplacement:F4}mm");

            // ボタンを離すと即停止し、次の Advance() で攪拌が無効・非表示になる。
            demo.ApplyMeltDragScreenInput(
                dragScreen, leftPressedThisFrame: false, leftHeld: false, leftReleasedThisFrame: true,
                pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
            demo.Advance();
            demo.UpdateTrialPresentation();
            Require(!demo.manualStirring && !demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared == 0f
                && !demo.meltingStage.StirrerVisible,
                $"375 ドラッグ解放後に攪拌が停止または非表示になっていません: manual={demo.manualStirring}, active={demo.fluid.IsStirrerActive}, speedSq={demo.fluid.StirrerSpeedSquared}, visible={demo.meltingStage.StirrerVisible}");

            onJudgmentLine?.Invoke($"PASS 375（383読み替え）非ドラッグ無攪拌・近接カメラドラッグ→StepManualStirrer/SetStirrer接続・最大粒子変位 {maxObservedDisplacement:F3}mm・解放停止を確認");
        }

        private static void VerifyMeltToggleCoexistenceAndExit(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;

            // トグル攪拌（368）が従来どおり動く。
            demo.playCanvasUi.MeltStirButton.onClick.Invoke();
            demo.Advance();
            Require(demo.stirring && demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared > 0f
                && demo.playCanvasUi.CurrentMeltStirButtonLabel == "混ぜるのを止める",
                $"375 トグル攪拌 ON が正常に動作していません: stirring={demo.stirring}, active={demo.fluid.IsStirrerActive}");

            // トグル ON 中にドラッグを開始するとドラッグが優先され（トグル OFF）、離すと止まる。
            Vector3 startLocal = new(0f, demo.meltingStage.StirrerPlaneLocalY, 0f);
            bool projectedStart = demo.meltingStage.TryProjectLocalPointToScreen(demo.demoCamera, startLocal, out Vector2 startScreen);
            Require(projectedStart, "375 トグル共存確認用の座標変換に失敗しました。");
            demo.ApplyMeltDragScreenInput(
                startScreen, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false,
                pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
            demo.SyncPlayCanvasUi();
            Require(demo.manualStirring && !demo.stirring
                && demo.playCanvasUi.CurrentMeltStirButtonLabel == "混ぜる",
                $"375 トグル ON 中のドラッグ開始で状態が矛盾しています: manual={demo.manualStirring}, stirring={demo.stirring}");

            demo.ApplyMeltDragScreenInput(
                startScreen, leftPressedThisFrame: false, leftHeld: false, leftReleasedThisFrame: true,
                pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
            demo.Advance();
            Require(!demo.manualStirring && !demo.stirring && !demo.fluid.IsStirrerActive,
                "375 トグル優先解除後のドラッグ解放で攪拌が停止しませんでした。");

            // 再度トグル ON → OFF が可能。
            demo.playCanvasUi.MeltStirButton.onClick.Invoke();
            Require(demo.stirring, "375 ドラッグ後にトグル攪拌を再度 ON にできませんでした。");
            demo.playCanvasUi.MeltStirButton.onClick.Invoke();
            demo.Advance();
            Require(!demo.stirring && !demo.fluid.IsStirrerActive, "375 トグル攪拌を再度 OFF にできませんでした。");

            // 炉を離れると近接視点・ドラッグ攪拌が解除される。
            demo.ApplyMeltDragScreenInput(
                startScreen, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false,
                pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
            Require(demo.manualStirring, "375 炉離脱前ドラッグ開始に失敗しました。");
            demo.MoveSpoonTo(WaxSpoonStation.Work);
            demo.SyncPlayCanvasUi();
            Require(!demo.IsHeatingCloseupCameraActive && !demo.IsMeltDragStirTarget && !demo.manualStirring && !overlay.IsVisible,
                "375 炉離脱後に近接視点またはドラッグ攪拌が解除されませんでした。");

            // Pour へ進むと近接視点・オーバーレイ・ドラッグ攪拌が解除されたまま。
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(1, true, false, false, false, false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour
                && !demo.IsHeatingCloseupCameraActive && !demo.IsMeltDragStirTarget && !overlay.IsVisible,
                "375 Pour 工程遷移で近接視点またはオーバーレイ状態が不正です。");

            // お試しモード不変。
            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            Require(!demo.IsHeatingCloseupCameraActive && !demo.IsMeltDragStirTarget && !overlay.IsVisible,
                "375 MeltingTrial で近接視点または拡大表示が有効になってしまいました。");
            demo.SelectPlayMode(WaxPlayMode.PressTrial);
            Require(!demo.IsHeatingCloseupCameraActive && !demo.IsMeltDragStirTarget && !overlay.IsVisible,
                "375 PressTrial で近接視点または拡大表示が有効になってしまいました。");

            onJudgmentLine?.Invoke("PASS 375（383読み替え）トグル攪拌（368）従来動作・ドラッグ優先と解放停止・炉離脱/Pour解除・お試し不変を確認");
        }
    }
}
#endif
