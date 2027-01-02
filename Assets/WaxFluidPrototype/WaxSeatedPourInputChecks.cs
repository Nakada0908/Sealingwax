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
    // 項目372：実プレイ（座り視点）注ぐ工程の E/Q/Z スプーン傾けとインタラクト競合優先・お試し維持の検証。
    public sealed partial class WaxFluidDemo
    {
        private const float TiltCheckTolerance = 1e-3f;

        internal static IEnumerable<object> RunSeatedPourInputChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("座り視点キーボード傾けポリシーの全組み合わせ検証", 0f) == true)
                yield break;

            CheckSeatedSpoonTiltPolicy(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Atelier 実プレイ（座り視点）E/Q/Z・競合優先・二重防止検証", 0.3f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "372 Compute Shader と GPU インスタンシングが必要です。");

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
                        $"372 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "372 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save);

                    VerifyAtelierSeatedPourInput(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("お試しモード（MeltingTrial）の傾け操作不変検証", 0.85f) == true)
                        yield break;

                    VerifyTrialModeSpoonTiltUnaffected(demo, onJudgmentLine);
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

        private static void CheckSeatedSpoonTiltPolicy(Action<string> onJudgmentLine)
        {
            float[] tiltSamples = { 0f, 15f };
            foreach (bool isSeated in new[] { false, true })
            {
                foreach (bool melting in new[] { false, true })
                {
                    foreach (WaxWorkStep step in Enum.GetValues(typeof(WaxWorkStep)))
                    {
                        foreach (bool isMoving in new[] { false, true })
                        {
                            foreach (WaxSpoonStation station in Enum.GetValues(typeof(WaxSpoonStation)))
                            {
                                foreach (float tilt in tiltSamples)
                                {
                                    bool expected = isSeated
                                        && melting
                                        && !isMoving
                                        && station != WaxSpoonStation.Furnace
                                        && (step == WaxWorkStep.Pour
                                            || (step == WaxWorkStep.Press && tilt > 0f));
                                    bool actual = CanUseSeatedKeyboardSpoonTilt(
                                        isSeated, melting, step, isMoving, station, tilt);
                                    Require(actual == expected,
                                        $"372 CanUseSeatedKeyboardSpoonTilt({isSeated}, {melting}, {step}, {isMoving}, {station}, {tilt}) = {actual} (期待: {expected})");
                                }
                            }
                        }
                    }
                }
            }

            onJudgmentLine?.Invoke("PASS 372 座り視点キーボード傾けポリシー全組み合わせが一致");
        }

        private static void VerifyAtelierSeatedPourInput(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonStationMotion motion = demo.spoonStationMotion;
            const float dt = 0.1f;
            float stepDegrees = SpoonTiltDegreesPerSecond * dt;
            int frame = 1000;

            Require(demo.playMode.IsSeatedFirstPerson && demo.meltingMode,
                "372 Atelier 実プレイ（座り視点・溶かしモード）で起動していません。");

            // 1. 非注ぐ工程（LoadBeads）：E は従来のインタラクト（1粒投入）で、傾きは進まない。
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads && !demo.IsSeatedKeyboardSpoonTiltActive,
                $"372 初期 LoadBeads 状態で傾けが有効になっています: step={demo.workFlow.CurrentStep}, active={demo.IsSeatedKeyboardSpoonTiltActive}");
            WithCameraAimedAt(demo, demo.workbenchStage.TrayWorldBounds.center, () =>
            {
                demo.UpdateFirstPersonTargetPrompt();
                Require(demo.firstPersonTargetPrompt.ExecutableAction == WaxInteractAction.LoadBead,
                    $"372 LoadBeads でトレイを狙っても LoadBead が実行可能になりません: '{demo.firstPersonTargetPrompt.FormatSingleLine()}'");
                Require(demo.TryHandleFirstPersonInteractKey(),
                    "372 LoadBeads で E インタラクトが処理されませんでした。");
                demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, true, dt, ++frame);
                demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            });
            Require(demo.beadMelting.LoadedBeadCount == 1 && Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance,
                $"372 LoadBeads の E 操作結果が不正です: beads={demo.beadMelting.LoadedBeadCount}, tilt={demo.spoonTiltDegrees:F3}");

            // 2. 非注ぐ工程（Melt）：E は従来のインタラクト（1粒追加）で、傾きは進まない。
            Require(demo.PlayUiProceedToMelt() && demo.workFlow.CurrentStep == WaxWorkStep.Melt,
                $"372 Melt 工程へ遷移できませんでした: {demo.workFlow.CurrentStep}");
            Require(!demo.IsSeatedKeyboardSpoonTiltActive,
                "372 Melt 工程で座り視点キーボード傾けが有効になっています。");
            WithCameraAimedAt(demo, demo.workbenchStage.TrayWorldBounds.center, () =>
            {
                demo.UpdateFirstPersonTargetPrompt();
                Require(demo.firstPersonTargetPrompt.ExecutableAction == WaxInteractAction.LoadBead,
                    $"372 Melt でトレイを狙っても LoadBead が実行可能になりません: '{demo.firstPersonTargetPrompt.FormatSingleLine()}'");
                Require(demo.TryHandleFirstPersonInteractKey(),
                    "372 Melt で E インタラクトが処理されませんでした。");
                demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, true, dt, ++frame);
                demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            });
            Require(demo.beadMelting.LoadedBeadCount == 2 && Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance,
                $"372 Melt の E 操作結果が不正です: beads={demo.beadMelting.LoadedBeadCount}, tilt={demo.spoonTiltDegrees:F3}");

            // 3. 注ぐ工程だが炉上：傾け不可。
            demo.MoveSpoonTo(WaxSpoonStation.Furnace);
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 2, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour
                && motion.Station == WaxSpoonStation.Furnace
                && !demo.IsSeatedKeyboardSpoonTiltActive,
                $"372 炉上の Pour 工程で傾けが有効になっています: step={demo.workFlow.CurrentStep}, station={motion.Station}, active={demo.IsSeatedKeyboardSpoonTiltActive}");
            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance,
                $"372 炉上の Pour 工程で E 長押しによりスプーンが傾きました: tilt={demo.spoonTiltDegrees:F3}");

            // 4. 注ぐ工程 × 作業場所：E 長押し優先（リセット対象を見ていてもインタラクトしない）、Q で戻る、Z で水平、上限クランプ、二重防止。
            demo.MoveSpoonTo(WaxSpoonStation.Work);
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour
                && motion.Station == WaxSpoonStation.Work
                && demo.IsSeatedKeyboardSpoonTiltActive,
                "372 作業場所の Pour 工程で座り視点キーボード傾けが有効になりませんでした。");

            WithCameraAimedAt(demo, demo.workbenchStage.ResetStationWorldBounds.center, () =>
            {
                demo.UpdateFirstPersonTargetPrompt();
                Require(demo.firstPersonTargetPrompt.ExecutableAction == WaxInteractAction.Reset,
                    $"372 リセット台を狙っても Reset が実行可能になりません: '{demo.firstPersonTargetPrompt.FormatSingleLine()}'");
                Require(!demo.TryHandleFirstPersonInteractKey(),
                    "372 Pour 工程で E キーがインタラクト（リセット）として処理されました。");
                demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, true, dt, ++frame);
            });
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour
                && demo.beadMelting.LoadedBeadCount == 2
                && Mathf.Abs(demo.spoonTiltDegrees - stepDegrees) <= TiltCheckTolerance,
                $"372 Pour 初フレーム E 押下＋長押し結果が不正です: step={demo.workFlow.CurrentStep}, beads={demo.beadMelting.LoadedBeadCount}, tilt={demo.spoonTiltDegrees:F3} (期待 {stepDegrees:F3})");

            // Q 長押しで戻る、E+Q 同時押しは変化しない。
            demo.ApplySpoonTiltKeyboardInput(true, false, false, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance,
                $"372 Q 長押しで 0° に戻りませんでした: tilt={demo.spoonTiltDegrees:F3}");
            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            float heldBeforeBoth = demo.spoonTiltDegrees;
            demo.ApplySpoonTiltKeyboardInput(true, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees - heldBeforeBoth) <= TiltCheckTolerance,
                $"372 E+Q 同時押しで傾きが変化しました: {heldBeforeBoth:F3} -> {demo.spoonTiltDegrees:F3}");

            // E 長押し継続で上限クランプ（75°）。
            for (int i = 0; i < 15; i++)
                demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees - MaxSpoonTiltDegrees) <= TiltCheckTolerance,
                $"372 E 長押しで上限角度にクランプされませんでした: {demo.spoonTiltDegrees:F3} vs {MaxSpoonTiltDegrees:F3}");

            // Z 押下（E 長押し同時でも水平復帰を優先）。
            demo.ApplySpoonTiltKeyboardInput(false, true, true, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance,
                $"372 Z 押下で水平（0°）に戻りませんでした: tilt={demo.spoonTiltDegrees:F3}");

            // 項目366 パネル長押しボタンとキーボード E が同一フレームに重なっても 1 フレーム分しか進まない。
            int sharedFrame = ++frame;
            demo.HandleSpoonTilt(decrease: false, increase: true, level: false, deltaTime: dt, frameCount: sharedFrame);
            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, sharedFrame);
            Require(Mathf.Abs(demo.spoonTiltDegrees - stepDegrees) <= TiltCheckTolerance,
                $"372 同一フレームのボタン＋E二重操作で二重に進みました: tilt={demo.spoonTiltDegrees:F3} (期待 {stepDegrees:F3})");

            // 5. 注ぎ途中の Pour -> Press 遷移：傾け中（>0°）は継続して E/Q/Z 可、0° に戻すとインタラクト復帰。
            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            float tiltEnteringPress = demo.spoonTiltDegrees;
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 2, allSpoonWaxMelted: true, hasPouredPool: true,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Press
                && demo.meltingMode
                && demo.spoonTiltDegrees > 0f
                && demo.IsSeatedKeyboardSpoonTiltActive,
                $"372 傾け中の Press 継続注ぎ状態で傾けが維持されていません: step={demo.workFlow.CurrentStep}, tilt={demo.spoonTiltDegrees:F3}");

            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees - (tiltEnteringPress + stepDegrees)) <= TiltCheckTolerance,
                $"372 Press 継続注ぎ中に E で傾きが進みませんでした: {demo.spoonTiltDegrees:F3}");
            demo.ApplySpoonTiltKeyboardInput(true, false, false, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees - tiltEnteringPress) <= TiltCheckTolerance,
                $"372 Press 継続注ぎ中に Q で戻りませんでした: {demo.spoonTiltDegrees:F3}");
            demo.ApplySpoonTiltKeyboardInput(false, false, true, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance && !demo.IsSeatedKeyboardSpoonTiltActive,
                $"372 Press で Z 水平復帰後に傾けモードが解除されませんでした: tilt={demo.spoonTiltDegrees:F3}, active={demo.IsSeatedKeyboardSpoonTiltActive}");

            WithCameraAimedAt(demo, demo.workbenchStage.ResetStationWorldBounds.center, () =>
            {
                demo.UpdateFirstPersonTargetPrompt();
                Require(demo.firstPersonTargetPrompt.ExecutableAction == WaxInteractAction.Reset,
                    $"372 Press 水平復帰後に Reset が実行可能になりませんでした: '{demo.firstPersonTargetPrompt.FormatSingleLine()}'");
                Require(demo.TryHandleFirstPersonInteractKey(),
                    "372 Press 水平復帰後に E インタラクト（リセット）が処理されませんでした。");
            });
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads && demo.beadMelting.LoadedBeadCount == 0,
                $"372 Press 水平復帰後の E リセット結果が不正です: step={demo.workFlow.CurrentStep}, beads={demo.beadMelting.LoadedBeadCount}");

            // 6. 歩行モード（FreeWalk）では Pour × 作業場所でも座り視点キーボード傾けは無効。
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk);
            demo.SyncPlayCanvasUi();
            Require(demo.playMode.IsFreeWalkFirstPerson
                && demo.workFlow.CurrentStep == WaxWorkStep.Pour
                && !demo.IsSeatedKeyboardSpoonTiltActive,
                "372 歩行モード（FreeWalk）の Pour 工程で座り視点傾けが有効になっています。");
            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance,
                $"372 歩行モード（FreeWalk）で E 長押しによりスプーンが傾きました: tilt={demo.spoonTiltDegrees:F3}");

            onJudgmentLine?.Invoke("PASS 372 実プレイ（座り視点）注ぐ工程のE/Q/Z傾け・インタラクト競合優先・二重防止・Press継続注ぎ・FreeWalk非対象を確認");
        }

        private static void VerifyTrialModeSpoonTiltUnaffected(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            const float dt = 0.1f;
            float stepDegrees = SpoonTiltDegreesPerSecond * dt;
            int frame = 2000;

            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            Require(demo.playMode.Current == WaxPlayMode.MeltingTrial && demo.meltingMode,
                $"372 MeltingTrial への切替に失敗しました: mode={demo.playMode.Current}, meltingMode={demo.meltingMode}");
            Require(!demo.IsSeatedKeyboardSpoonTiltActive,
                "372 お試しモード（MeltingTrial）で座り視点傾けフラグが true になっています。");

            // お試しモードでは従来どおり interactPressed == true のフレームは傾かない。
            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, true, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance,
                $"372 MeltingTrial の interactPressed 初フレームで傾きが変化しました: tilt={demo.spoonTiltDegrees:F3}");

            // interactPressed == false の E 長押しで傾き、Q で戻り、Z で水平に戻る。
            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees - stepDegrees) <= TiltCheckTolerance,
                $"372 MeltingTrial で E 長押し傾きが機能しません: tilt={demo.spoonTiltDegrees:F3}");
            demo.ApplySpoonTiltKeyboardInput(true, false, false, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance,
                $"372 MeltingTrial で Q 長押し戻しが機能しません: tilt={demo.spoonTiltDegrees:F3}");
            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, false, dt, ++frame);
            demo.ApplySpoonTiltKeyboardInput(false, false, true, WaxScreenId.Workshop, false, dt, ++frame);
            Require(Mathf.Abs(demo.spoonTiltDegrees) <= TiltCheckTolerance,
                $"372 MeltingTrial で Z 水平戻しが機能しません: tilt={demo.spoonTiltDegrees:F3}");

            onJudgmentLine?.Invoke("PASS 372 お試しモード（MeltingTrial）の E/Q/Z 操作仕様が不変であることを確認");
        }

        private static void WithCameraAimedAt(WaxFluidDemo demo, Vector3 worldTarget, Action action)
        {
            Transform cam = demo.demoCamera.transform;
            Vector3 savedPos = cam.position;
            Quaternion savedRot = cam.rotation;
            try
            {
                Vector3 probePos = worldTarget + new Vector3(0f, 30f, -15f);
                cam.SetPositionAndRotation(probePos, Quaternion.LookRotation(worldTarget - probePos));
                action();
            }
            finally
            {
                cam.SetPositionAndRotation(savedPos, savedRot);
            }
        }
    }
}
#endif
