#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目375：溶かす工程の拡大表示とドラッグ攪拌（開閉・ドラッグ→攪拌入力接続・非ドラッグ無攪拌・トグル共存・お試し維持）の検証。
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunMeltDragStirChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("拡大表示・ドラッグ攪拌の判定関数検証", 0f) == true)
                yield break;

            CheckMeltEnlargedOverlayPolicy(onJudgmentLine);
            CheckMeltDragStirPolicy(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Atelier 実プレイの溶かす拡大表示・ドラッグ攪拌検証", 0.35f) == true)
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

                    VerifyMeltEnlargedOpenAndAutoHeat(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("非ドラッグ無攪拌・ドラッグ入力の物理攪拌反映確認", 0.6f) == true)
                        yield break;

                    VerifyMeltDragConnectsToPhysics(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("トグル攪拌共存・閉じる・工程離脱・お試し不変確認", 0.85f) == true)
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

        private static void CheckMeltEnlargedOverlayPolicy(Action<string> onJudgmentLine)
        {
            foreach (bool showPlayCanvas in new[] { false, true })
            {
                foreach (bool blending in new[] { false, true })
                {
                    foreach (bool encyclopedia in new[] { false, true })
                    {
                        foreach (bool inventory in new[] { false, true })
                        {
                            foreach (bool screenOverlay in new[] { false, true })
                            {
                                foreach (bool melting in new[] { false, true })
                                {
                                    foreach (WaxWorkStep step in Enum.GetValues(typeof(WaxWorkStep)))
                                    {
                                        foreach (bool open in new[] { false, true })
                                        {
                                            bool expected = showPlayCanvas
                                                && !blending
                                                && !encyclopedia
                                                && !inventory
                                                && !screenOverlay
                                                && melting
                                                && step == WaxWorkStep.Melt
                                                && open;
                                            bool actual = ShouldShowMeltEnlargedOverlay(
                                                showPlayCanvas, blending, encyclopedia, inventory,
                                                screenOverlay, melting, step, open);
                                            Require(actual == expected,
                                                $"375 ShouldShowMeltEnlargedOverlay 不一致: actual={actual}, expected={expected}, step={step}, open={open}");
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            onJudgmentLine?.Invoke("PASS 375 溶かす拡大表示ポリシー全組み合わせ一致（実プレイ×Melt×開状態×他オーバーレイなしのみ有効）");
        }

        private static void CheckMeltDragStirPolicy(Action<string> onJudgmentLine)
        {
            Require(CanUseMeltEnlargedDragStir(true, true, false), "375 ドラッグ許可条件（開・溶かし・停止）が true になりません。");
            Require(!CanUseMeltEnlargedDragStir(false, true, false), "375 拡大表示が閉じているのにドラッグ許可されています。");
            Require(!CanUseMeltEnlargedDragStir(true, false, false), "375 meltingMode=false でドラッグ許可されています。");
            Require(!CanUseMeltEnlargedDragStir(true, true, true), "375 スプーン移動中にドラッグ許可されています。");

            const float startRadius = WaxFluidSimulation.SpoonRadius;
            const float maxRadius = WaxFluidSimulation.SpoonRadius - 1.5f;
            const float dt = 1f / 60f;

            // ドラッグしていない時：攪拌なし・速度0。
            WaxMeltDragStirResult idle = EvaluateMeltEnlargedDragStir(
                canDragStir: true, currentlyManualStirring: false, currentTargetXZ: Vector2.zero,
                leftPressedThisFrame: false, leftHeld: false, leftReleasedThisFrame: false,
                pointerOverUi: false, hasHit: true, hitXZ: new Vector2(4f, 0f),
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(!idle.ManualStirring && idle.Velocity == Vector3.zero && !idle.ClearToggleStirring,
                "375 非ドラッグ時に攪拌が有効または速度が発生しています。");

            // UI 上クリック・ボウル外クリック：開始しない。
            WaxMeltDragStirResult onUi = EvaluateMeltEnlargedDragStir(
                true, false, Vector2.zero, true, true, false,
                pointerOverUi: true, hasHit: true, hitXZ: new Vector2(2f, 0f),
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(!onUi.ManualStirring && onUi.Velocity == Vector3.zero,
                "375 UI 上クリックでドラッグ攪拌が開始されました。");

            WaxMeltDragStirResult outside = EvaluateMeltEnlargedDragStir(
                true, false, Vector2.zero, true, true, false,
                pointerOverUi: false, hasHit: true, hitXZ: new Vector2(startRadius + 5f, 0f),
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(!outside.ManualStirring && outside.Velocity == Vector3.zero,
                "375 ボウル外クリックでドラッグ攪拌が開始されました。");

            // ボウル内押下：開始・トグル解除フラグ・クランプ・初速0。
            WaxMeltDragStirResult start = EvaluateMeltEnlargedDragStir(
                true, false, Vector2.zero, true, true, false,
                pointerOverUi: false, hasHit: true, hitXZ: new Vector2(startRadius - 0.1f, 0f),
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(start.ManualStirring && start.ClearToggleStirring && start.Velocity == Vector3.zero
                && start.TargetXZ.magnitude <= maxRadius + 1e-4f,
                $"375 ボウル内押下の開始結果が不正です: stirring={start.ManualStirring}, clearToggle={start.ClearToggleStirring}, target={start.TargetXZ}");

            // ドラッグ移動：追従＆最大速度クランプ。
            WaxMeltDragStirResult move = EvaluateMeltEnlargedDragStir(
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
            WaxMeltDragStirResult release = EvaluateMeltEnlargedDragStir(
                true, true, move.TargetXZ, false, true, true,
                pointerOverUi: false, hasHit: true, hitXZ: move.TargetXZ,
                startRadius, maxRadius, dt, MaxManualStirSpeedMmPerSecond);
            Require(!release.ManualStirring && release.Velocity == Vector3.zero,
                "375 ボタン解放フレームでドラッグ攪拌が停止しませんでした。");

            onJudgmentLine?.Invoke("PASS 375 ドラッグ攪拌判定関数（非ドラッグ無攪拌・UI/ボウル外抑止・開始/速度制限追従/解放停止）");
        }

        private static void VerifyMeltEnlargedOpenAndAutoHeat(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            var baseData = demo.demoCamera.GetUniversalAdditionalCameraData();

            Require(demo.playCanvasUi.ClickLoadLotCard(1), "375 ロット1の1粒投入に失敗しました。");
            demo.playCanvasUi.LoadProceedToMeltButton.onClick.Invoke();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt,
                $"375 溶かす工程へ遷移できませんでした: {demo.workFlow.CurrentStep}");
            Require(!demo.IsMeltEnlargedViewActive && !overlay.IsVisible,
                "375 Melt 遷移直後に拡大表示が既に開いています（367整合違反）。");
            Require(demo.playCanvasUi.MeltEnlargedViewButton != null
                && demo.playCanvasUi.MeltEnlargedViewButton.interactable
                && demo.playCanvasUi.CurrentMeltEnlargedViewButtonLabel == WaxPlayCanvasUi.MeltEnlargedViewOpenLabel,
                "375 溶かすパネルの［拡大表示を開く］ボタンが初期状態で不正です。");

            // 炉へ移動して着座（371 自動加熱 ON）。
            demo.playCanvasUi.MeltMoveToFurnaceButton.onClick.Invoke();
            WaxSpoonStationMotion motion = demo.spoonStationMotion;
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.Advance();
            demo.UpdateWorkFlow();
            Require(demo.SpoonOverFurnace && demo.beadMelting.Heating,
                "375 炉着座後に自動加熱（371）が ON になっていません。");

            // ［拡大表示を開く］でオーバーレイ＆攪拌棒表示、自動加熱継続、コライダー0、PreviewLayer。
            demo.playCanvasUi.MeltEnlargedViewButton.onClick.Invoke();
            Require(demo.IsMeltEnlargedViewActive && overlay.IsVisible && overlay.IsStirrerVisible,
                $"375 拡大表示を開けませんでした: active={demo.IsMeltEnlargedViewActive}, visible={overlay.IsVisible}, stirrer={overlay.IsStirrerVisible}");
            Require(baseData != null && baseData.cameraStack.Contains(overlay.OverlayCamera),
                "375 溶かす拡大表示の Overlay カメラが cameraStack に登録されていません。");
            Require(demo.playCanvasUi.CurrentMeltEnlargedViewButtonLabel == WaxPlayCanvasUi.MeltEnlargedViewCloseLabel,
                "375 拡大表示を開いた後にボタン文言が「拡大表示を閉じる」へ変わっていません。");
            Require(overlay.PreviewPivot.localPosition == WaxSpoonLoadingOverlay.MeltPivotLocalOffset,
                $"375 溶かす拡大表示のピボット配置が右寄りになっていません: {overlay.PreviewPivot.localPosition}");
            Require(overlay.RigRoot.GetComponentsInChildren<Collider>(true).Length == 0,
                "375 溶かす拡大表示リグにコライダーが残っています。");
            RequireSpoonOverlayLayer(overlay.PreviewPivot, WaxPreviewOverlay.PreviewLayer);

            float tempBefore = demo.beadMelting.SpoonTemperature;
            for (int i = 0; i < 60; i++)
                demo.Advance();
            Require(demo.beadMelting.Heating && demo.beadMelting.SpoonTemperature > tempBefore
                && demo.playCanvasUi.CurrentMeltStatusText.Contains("自動加熱中"),
                $"375 拡大表示中の自動加熱・温度表示が継続していません: heating={demo.beadMelting.Heating}, temp={tempBefore:F2}->{demo.beadMelting.SpoonTemperature:F2}");

            onJudgmentLine?.Invoke("PASS 375 溶かすパネルから拡大表示開閉・攪拌棒表示・右寄り配置・PreviewLayer/コライダー0・自動加熱継続を確認");
        }

        private static void VerifyMeltDragConnectsToPhysics(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            float planeY = demo.meltingStage.StirrerPlaneLocalY;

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

            // 拡大表示内のスクリーン座標経由で押下 → ドラッグ移動 → Advance()。
            Vector3 startLocal = new(0f, planeY, 0f);
            Vector3 dragLocal = new(6f, planeY, 0f);
            bool projectedStart = overlay.TryProjectLocalPointToScreen(startLocal, out Vector2 startScreen);
            bool projectedDrag = overlay.TryProjectLocalPointToScreen(dragLocal, out Vector2 dragScreen);
            Require(projectedStart && projectedDrag,
                "375 拡大表示のローカル座標をスクリーン座標へ変換できませんでした。");

            demo.ApplyMeltEnlargedDragScreenInput(
                startScreen, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false,
                pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
            Require(demo.manualStirring, "375 拡大表示内クリックで manualStirring が true になりません。");

            // 複数ステップに渡ってドラッグ移動し、既存攪拌物理への接続と粒子の変位を確認する。
            float maxObservedDisplacement = 0f;
            float maxObservedStirrerSpeedSq = 0f;
            Vector3 stirrerStart = demo.meltingStage.StirrerTipLocal;
            for (int i = 1; i <= 12; i++)
            {
                Vector2 stepScreen = Vector2.Lerp(startScreen, dragScreen, i / 12f);
                demo.ApplyMeltEnlargedDragScreenInput(
                    stepScreen, leftPressedThisFrame: false, leftHeld: true, leftReleasedThisFrame: false,
                    pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
                demo.Advance();
                demo.SyncSpoonLoadingOverlay();
                maxObservedStirrerSpeedSq = Mathf.Max(maxObservedStirrerSpeedSq, demo.fluid.StirrerSpeedSquared);
                Require(demo.fluid.IsStirrerActive, "375 ドラッグ中に fluid.IsStirrerActive が false です。");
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
            Require(overlay.DisplayedStirrerLocalPosition.x > 1f,
                $"375 拡大表示内の攪拌棒表示が追従していません: {overlay.DisplayedStirrerLocalPosition}");
            Require(maxObservedDisplacement > 0.05f,
                $"375 ドラッグ攪拌で液体粒子が十分に応答していません: maxDisp={maxObservedDisplacement:F4}mm");

            // ボタンを離すと即停止し、次の Advance() で攪拌が無効になる。
            demo.ApplyMeltEnlargedDragScreenInput(
                dragScreen, leftPressedThisFrame: false, leftHeld: false, leftReleasedThisFrame: true,
                pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
            demo.Advance();
            Require(!demo.manualStirring && !demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared == 0f,
                $"375 ドラッグ解放後に攪拌が停止していません: manual={demo.manualStirring}, active={demo.fluid.IsStirrerActive}, speedSq={demo.fluid.StirrerSpeedSquared}");

            onJudgmentLine?.Invoke($"PASS 375 非ドラッグ無攪拌・ドラッグ→StepManualStirrer/SetStirrer接続・最大粒子変位 {maxObservedDisplacement:F3}mm・解放停止を確認");
        }

        private static void VerifyMeltToggleCoexistenceAndExit(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            var baseData = demo.demoCamera.GetUniversalAdditionalCameraData();

            // トグル攪拌（368）が従来どおり動く。
            demo.playCanvasUi.MeltStirButton.onClick.Invoke();
            demo.Advance();
            Require(demo.stirring && demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared > 0f
                && demo.playCanvasUi.CurrentMeltStirButtonLabel == "混ぜるのを止める",
                $"375 トグル攪拌 ON が正常に動作していません: stirring={demo.stirring}, active={demo.fluid.IsStirrerActive}");

            // トグル ON 中にドラッグを開始するとドラッグが優先され（トグル OFF）、離すと止まる。
            Vector3 startLocal = new(0f, demo.meltingStage.StirrerPlaneLocalY, 0f);
            Require(overlay.TryProjectLocalPointToScreen(startLocal, out Vector2 startScreen),
                "375 トグル共存確認用の座標変換に失敗しました。");
            demo.ApplyMeltEnlargedDragScreenInput(
                startScreen, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false,
                pointerOverUi: false, deltaTime: WaxFluidSimulation.StepSeconds);
            demo.SyncPlayCanvasUi();
            Require(demo.manualStirring && !demo.stirring
                && demo.playCanvasUi.CurrentMeltStirButtonLabel == "混ぜる",
                $"375 トグル ON 中のドラッグ開始で状態が矛盾しています: manual={demo.manualStirring}, stirring={demo.stirring}");

            demo.ApplyMeltEnlargedDragScreenInput(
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

            // ［拡大表示を閉じる］で解除。
            demo.playCanvasUi.MeltEnlargedViewButton.onClick.Invoke();
            Require(!demo.IsMeltEnlargedViewActive && !overlay.IsVisible
                && !baseData.cameraStack.Contains(overlay.OverlayCamera),
                "375 ［拡大表示を閉じる］でオーバーレイまたは cameraStack が解除されませんでした。");

            // 開いた状態で Pour へ進むと自動で閉じる。
            demo.playCanvasUi.MeltEnlargedViewButton.onClick.Invoke();
            Require(demo.IsMeltEnlargedViewActive && overlay.IsVisible, "375 拡大表示を再オープンできませんでした。");
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(1, true, false, false, false, false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour
                && !demo.IsMeltEnlargedViewActive && !overlay.IsVisible,
                "375 Pour 工程遷移で溶かす拡大表示が自動で閉じませんでした。");

            // お試しモード不変。
            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            Require(!demo.IsMeltEnlargedViewActive && !demo.PlayUiToggleMeltEnlargedView(),
                "375 MeltingTrial で溶かす拡大表示が有効になってしまいました。");
            demo.SelectPlayMode(WaxPlayMode.PressTrial);
            Require(!demo.IsMeltEnlargedViewActive && !demo.PlayUiToggleMeltEnlargedView(),
                "375 PressTrial で溶かす拡大表示が有効になってしまいました。");

            onJudgmentLine?.Invoke("PASS 375 トグル攪拌（368）従来動作・ドラッグ優先と解放停止・閉じる/Pour自動解除・お試し不変を確認");
        }
    }
}
#endif
