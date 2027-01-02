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
    // 項目392：実プレイ（座り視点）注ぐ工程の WASD／矢印スプーン位置移動（XZ）・範囲クランプ・傾け同時移動・他工程非対象の検証。
    public sealed partial class WaxFluidDemo
    {
        private const float SpoonMoveCheckTolerance = 1e-3f;

        internal static IEnumerable<object> RunSeatedPourMoveChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("座り視点キーボード移動ポリシーと定数の検証", 0f) == true)
                yield break;

            CheckSeatedSpoonMovePolicy(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Atelier 実プレイ（座り視点）WASD/矢印移動・クランプ・他工程非対象検証", 0.3f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "392 Compute Shader と GPU インスタンシングが必要です。");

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
                        $"392 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "392 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save);

                    VerifyAtelierSeatedPourMove(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("お試しモード（MeltingTrial）および歩行モードでの非対象検証", 0.85f) == true)
                        yield break;

                    VerifyNonTargetModesDoNotMoveSpoon(demo, onJudgmentLine);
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

        private static void CheckSeatedSpoonMovePolicy(Action<string> onJudgmentLine)
        {
            Require(Mathf.Abs(SpoonMovePerSecond - 12f) <= SpoonMoveCheckTolerance,
                $"392 SpoonMovePerSecond が旧実装定数 12f と一致しません: {SpoonMovePerSecond}");
            Require(Mathf.Abs(MaxPourOffset - 6f) <= SpoonMoveCheckTolerance,
                $"392 MaxPourOffset が旧実装定数 6f と一致しません: {MaxPourOffset}");
            Require(Mathf.Abs(MaxSpoonOffsetZ - 6f) <= SpoonMoveCheckTolerance,
                $"392 MaxSpoonOffsetZ が旧実装定数 6f と一致しません: {MaxSpoonOffsetZ}");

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
                                    bool expected = CanUseSeatedKeyboardSpoonTilt(
                                        isSeated, melting, step, isMoving, station, tilt);
                                    bool actual = CanUseSeatedKeyboardSpoonMove(
                                        isSeated, melting, step, isMoving, station, tilt);
                                    Require(actual == expected,
                                        $"392 CanUseSeatedKeyboardSpoonMove({isSeated}, {melting}, {step}, {isMoving}, {station}, {tilt}) = {actual} (期待: {expected})");
                                }
                            }
                        }
                    }
                }
            }

            onJudgmentLine?.Invoke("PASS 392 座り視点キーボード移動ポリシー全組み合わせ（372と同一）および旧実装定数(12mm/s, ±6mm)が一致");
        }

        private static void VerifyAtelierSeatedPourMove(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonStationMotion motion = demo.spoonStationMotion;
            const float dt = 0.1f;
            float stepDistance = SpoonMovePerSecond * dt;
            float stepDegrees = SpoonTiltDegreesPerSecond * dt;
            int frame = 3000;

            Require(demo.playMode.IsSeatedFirstPerson && demo.meltingMode,
                "392 Atelier 実プレイ（座り視点・溶かしモード）で起動していません。");

            // 0. 注ぎパネルの案内文に WASD 位置移動案内と既存 E/Q/Z が含まれること。
            GameObject pourPanel = demo.playCanvasUi.GetStepPanel(WaxAtelierGuideState.Pour);
            Require(pourPanel != null, "392 StepPanel_Pour が見つかりません。");
            string hint = pourPanel.transform.Find("Actions/KeyboardHint").GetComponent<Text>().text;
            Require(hint.Contains("E") && hint.Contains("Q") && hint.Contains("Z")
                && hint.Contains("WASD") && hint.Contains("位置"),
                $"392 注ぎパネルの KeyboardHint に必要な案内が不足しています: '{hint}'");

            // 1. LoadBeads では無効で動かない。
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads && !demo.IsSeatedKeyboardSpoonMoveActive,
                $"392 初期 LoadBeads でスプーン移動が有効になっています: step={demo.workFlow.CurrentStep}");
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 LoadBeads でスプーンが移動しました: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            // 2. Melt では無効で動かない。
            Require(demo.PlayUiLoadLotOneBead(1), "392 テスト用ビーズ装填に失敗しました。");
            Require(demo.PlayUiProceedToMelt() && demo.workFlow.CurrentStep == WaxWorkStep.Melt,
                $"392 Melt 工程へ遷移できませんでした: {demo.workFlow.CurrentStep}");
            Require(!demo.IsSeatedKeyboardSpoonMoveActive,
                "392 Melt 工程でスプーン移動が有効になっています。");
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 Melt でスプーンが移動しました: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            // 3. 炉上の Pour では無効で動かない。
            demo.MoveSpoonTo(WaxSpoonStation.Furnace);
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour
                && motion.Station == WaxSpoonStation.Furnace
                && !demo.IsSeatedKeyboardSpoonMoveActive,
                "392 炉上の Pour 工程でスプーン移動が有効になっています。");
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 炉上の Pour でスプーンが移動しました: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            // 4. 作業場所の Pour：D/A/W/S で XZ 移動、対向同時押しで無変化、同一フレーム二重防止、±6mm クランプ。
            demo.MoveSpoonTo(WaxSpoonStation.Work);
            motion.Advance(WaxSpoonStationMotion.Duration);
            demo.fluid.SetSpoonPose(demo.spoonTiltDegrees, demo.pourOffset, demo.spoonOffsetZ, motion.Offset);
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Pour
                && motion.Station == WaxSpoonStation.Work
                && demo.IsSeatedKeyboardSpoonMoveActive,
                "392 作業場所の Pour 工程でスプーン移動が有効になりませんでした。");

            // D (+X)
            demo.ApplySpoonMoveKeyboardInput(false, true, false, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset - stepDistance) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 D 入力の +X 移動が不正です: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3}) 期待 ({stepDistance:F3}, 0)");

            // A (-X)
            demo.ApplySpoonMoveKeyboardInput(true, false, false, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 A 入力の -X 移動が不正です: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            // W (+Z)
            demo.ApplySpoonMoveKeyboardInput(false, false, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ - stepDistance) <= SpoonMoveCheckTolerance,
                $"392 W 入力の +Z 移動が不正です: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3}) 期待 (0, {stepDistance:F3})");

            // S (-Z)
            demo.ApplySpoonMoveKeyboardInput(false, false, false, true, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 S 入力の -Z 移動が不正です: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            // A+D および W+S 対向同時押しで無変化。
            demo.ApplySpoonMoveKeyboardInput(true, true, true, true, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 対向キー同時押しでスプーンが移動しました: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            // 同一フレーム二重呼び出し防止。
            int sharedFrame = ++frame;
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, sharedFrame);
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, sharedFrame);
            Require(Mathf.Abs(demo.pourOffset - stepDistance) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ - stepDistance) <= SpoonMoveCheckTolerance,
                $"392 同一フレームの二重呼び出しで2回分進みました: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3}) 期待 ({stepDistance:F3}, {stepDistance:F3})");

            // 上限 +6mm / 下限 -6mm クランプ。
            for (int i = 0; i < 10; i++)
                demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset - MaxPourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ - MaxSpoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 +X/+Z 上限クランプが不正です: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            for (int i = 0; i < 15; i++)
                demo.ApplySpoonMoveKeyboardInput(true, false, false, true, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset + MaxPourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ + MaxSpoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 -X/-Z 下限クランプが不正です: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            // 原点付近へ戻してから、E 傾けと同一フレーム同時入力。
            demo.AdjustSpoon(0f, -demo.pourOffset, -demo.spoonOffsetZ);
            int comboFrame = ++frame;
            demo.ApplySpoonTiltKeyboardInput(false, true, false, WaxScreenId.Workshop, true, dt, comboFrame);
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, comboFrame);
            Require(Mathf.Abs(demo.spoonTiltDegrees - stepDegrees) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.pourOffset - stepDistance) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ - stepDistance) <= SpoonMoveCheckTolerance,
                $"392 傾けと同一フレーム移動が不正です: tilt={demo.spoonTiltDegrees:F3}, pos=({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            // 5. 傾け中の Pour -> Press 遷移：継続注ぎ中も移動でき、Z で水平に戻すと無効になる。
            float offsetXBeforePress = demo.pourOffset;
            float offsetZBeforePress = demo.spoonOffsetZ;
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: true, hasPouredPool: true,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Press
                && demo.spoonTiltDegrees > 0f
                && demo.IsSeatedKeyboardSpoonMoveActive,
                "392 傾け継続中の Press 状態でスプーン移動が維持されていません。");

            demo.ApplySpoonMoveKeyboardInput(false, true, false, true, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset - (offsetXBeforePress + stepDistance)) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ - (offsetZBeforePress - stepDistance)) <= SpoonMoveCheckTolerance,
                $"392 Press 継続注ぎ中の移動が不正です: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            demo.ApplySpoonTiltKeyboardInput(false, false, true, WaxScreenId.Workshop, false, dt, ++frame);
            float offsetXAfterLevel = demo.pourOffset;
            float offsetZAfterLevel = demo.spoonOffsetZ;
            Require(Mathf.Abs(demo.spoonTiltDegrees) <= SpoonMoveCheckTolerance
                && !demo.IsSeatedKeyboardSpoonMoveActive,
                "392 Press で Z 水平復帰後にスプーン移動が無効になりませんでした。");
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset - offsetXAfterLevel) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ - offsetZAfterLevel) <= SpoonMoveCheckTolerance,
                "392 Press 水平復帰後にスプーンが移動しました。");

            // 6. Cool / Release では無効で動かない。
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: true, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: false, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Cool && !demo.IsSeatedKeyboardSpoonMoveActive,
                "392 Cool 工程でスプーン移動が有効になっています。");
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset - offsetXAfterLevel) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ - offsetZAfterLevel) <= SpoonMoveCheckTolerance,
                "392 Cool 工程でスプーンが移動しました。");

            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: true, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: true, pieceFinished: false));
            demo.SyncPlayCanvasUi();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Release && !demo.IsSeatedKeyboardSpoonMoveActive,
                "392 Release 工程でスプーン移動が有効になっています。");
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset - offsetXAfterLevel) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ - offsetZAfterLevel) <= SpoonMoveCheckTolerance,
                "392 Release 工程でスプーンが移動しました。");

            onJudgmentLine?.Invoke("PASS 392 実プレイ（座り視点）注ぐ工程のWASD移動・±6mmクランプ・傾け同時移動・Press継続注ぎ・他工程非対象・パネル案内を確認");
        }

        private static void VerifyNonTargetModesDoNotMoveSpoon(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            const float dt = 0.1f;
            int frame = 4000;

            // Pour 工程に戻して位置を原点化。
            demo.workFlow.Reset();
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            demo.AdjustSpoon(-demo.spoonTiltDegrees, -demo.pourOffset, -demo.spoonOffsetZ);

            // 1. 歩行モード（FreeWalk）では無効で動かない。
            demo.SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk);
            demo.SyncPlayCanvasUi();
            Require(demo.playMode.IsFreeWalkFirstPerson && !demo.IsSeatedKeyboardSpoonMoveActive,
                "392 歩行モード（FreeWalk）でスプーン移動が有効になっています。");
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 歩行モード（FreeWalk）でスプーンが移動しました: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            // 2. お試しモード（MeltingTrial）では座り視点スプーン移動は無効で動かない。
            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            demo.SyncPlayCanvasUi();
            Require(demo.playMode.Current == WaxPlayMode.MeltingTrial && demo.meltingMode
                && !demo.IsSeatedKeyboardSpoonMoveActive,
                "392 お試しモード（MeltingTrial）で座り視点スプーン移動が有効になっています。");
            demo.ApplySpoonMoveKeyboardInput(false, true, true, false, dt, ++frame);
            Require(Mathf.Abs(demo.pourOffset) <= SpoonMoveCheckTolerance
                && Mathf.Abs(demo.spoonOffsetZ) <= SpoonMoveCheckTolerance,
                $"392 お試しモード（MeltingTrial）でスプーンが移動しました: ({demo.pourOffset:F3}, {demo.spoonOffsetZ:F3})");

            onJudgmentLine?.Invoke("PASS 392 歩行モード（FreeWalk）およびお試しモード（MeltingTrial）で座り視点スプーン移動が無効であることを確認");
        }
    }
}
#endif
