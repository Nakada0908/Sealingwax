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
    // 項目376：工房（アトリエ実プレイ）のカーソル常時表示・非ロック維持と歩行ドラッグ視点の検証。
    public sealed partial class WaxFluidDemo
    {
        private const float CursorCheckAngleTolerance = 1e-3f;

        internal static IEnumerable<object> RunCursorVisibilityChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("カーソル常時表示・非ロック判定関数と歩行ドラッグ状態の検証", 0f) == true)
                yield break;

            CheckCursorVisibilityPolicy(onJudgmentLine);
            CheckFreeWalkDragStatePolicy(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Atelier 実プレイのカーソル維持・フォーカス復元・パネル開閉・歩行ドラッグ視点", 0.35f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "376 Compute Shader と GPU インスタンシングが必要です。");

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var save = new WaxProductSave(Path.Combine(tempDir, WaxProductSave.FileName));
                VerifyAtelierCursorRuntime(save, onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("WaxFluidTrial シーンが常時表示強制の対象外であることを確認", 0.85f) == true)
                    yield break;

                VerifyTrialSceneCursorPolicyUnchanged(onJudgmentLine);
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void CheckCursorVisibilityPolicy(Action<string> onJudgmentLine)
        {
            string[] atelierScenes = { "Atelier", string.Empty };
            foreach (string sceneName in atelierScenes)
            {
                Require(ShouldAlwaysShowCursor(WaxPlayMode.FirstPersonPlay, sceneName),
                    $"376 '{sceneName}' × FirstPersonPlay で ShouldAlwaysShowCursor が true になりません。");

                foreach (bool requestedLock in new[] { false, true })
                {
                    Require(!CanLockFirstPersonCursor(WaxPlayMode.FirstPersonPlay, sceneName, requestedLock),
                        $"376 '{sceneName}' × FirstPersonPlay (requestedLock={requestedLock}) でロック許可されています。");
                    var (visible, lockState) = ResolveCursorState(WaxPlayMode.FirstPersonPlay, sceneName, requestedLock);
                    Require(visible && lockState == CursorLockMode.None,
                        $"376 '{sceneName}' × FirstPersonPlay (requestedLock={requestedLock}) の結果が ({visible}, {lockState}) です。");
                }

                foreach (WaxFirstPersonCameraMode cameraMode in Enum.GetValues(typeof(WaxFirstPersonCameraMode)))
                {
                    foreach (bool pointerOverUi in new[] { false, true })
                    {
                        foreach (bool overlayOpen in new[] { false, true })
                        {
                            foreach (bool leftPressed in new[] { false, true })
                            {
                                Require(!ShouldLockCursorOnFirstPersonClick(
                                        WaxPlayMode.FirstPersonPlay, sceneName, cameraMode, pointerOverUi, overlayOpen, leftPressed),
                                    $"376 '{sceneName}' × {cameraMode} のクリックでロック許可されています: ui={pointerOverUi}, overlay={overlayOpen}, pressed={leftPressed}");
                            }
                        }
                    }
                }
            }

            // お試しモード（PressTrial / MeltingTrial）：常時表示強制の対象外かつロック不可。
            foreach (WaxPlayMode trialMode in new[] { WaxPlayMode.PressTrial, WaxPlayMode.MeltingTrial })
            {
                Require(!ShouldAlwaysShowCursor(trialMode, "Atelier"),
                    $"376 {trialMode} が常時表示強制の対象と誤判定されています。");
                foreach (bool requestedLock in new[] { false, true })
                {
                    Require(!CanLockFirstPersonCursor(trialMode, "Atelier", requestedLock),
                        $"376 {trialMode} (requestedLock={requestedLock}) でロック許可されています。");
                    var (visible, lockState) = ResolveCursorState(trialMode, "Atelier", requestedLock);
                    Require(visible && lockState == CursorLockMode.None,
                        $"376 {trialMode} (requestedLock={requestedLock}) の結果が ({visible}, {lockState}) です。");
                }
            }

            // 試作シーン（WaxFluidTrial）：従来のロック判定を維持。
            string trialScene = WaxPlayCanvasUi.TrialSceneName;
            Require(!ShouldAlwaysShowCursor(WaxPlayMode.FirstPersonPlay, trialScene),
                "376 WaxFluidTrial × FirstPersonPlay が常時表示強制の対象になっています。");
            Require(CanLockFirstPersonCursor(WaxPlayMode.FirstPersonPlay, trialScene, requestedLock: true)
                && !CanLockFirstPersonCursor(WaxPlayMode.FirstPersonPlay, trialScene, requestedLock: false),
                "376 WaxFluidTrial × FirstPersonPlay の従来ロック許可判定が変化しています。");
            var trialLocked = ResolveCursorState(WaxPlayMode.FirstPersonPlay, trialScene, requestedLock: true);
            var trialUnlocked = ResolveCursorState(WaxPlayMode.FirstPersonPlay, trialScene, requestedLock: false);
            Require(!trialLocked.visible && trialLocked.lockState == CursorLockMode.Locked
                && trialUnlocked.visible && trialUnlocked.lockState == CursorLockMode.None,
                "376 WaxFluidTrial × FirstPersonPlay のカーソル状態解決が従来仕様と不一致です。");
            Require(ShouldLockCursorOnFirstPersonClick(
                    WaxPlayMode.FirstPersonPlay, trialScene, WaxFirstPersonCameraMode.Seated,
                    pointerOverUi: false, overlayOpen: false, leftButtonPressedThisFrame: true),
                "376 WaxFluidTrial × FirstPersonPlay の UI 外クリックロック判定が失われています。");
            Require(!ShouldLockCursorOnFirstPersonClick(
                    WaxPlayMode.FirstPersonPlay, trialScene, WaxFirstPersonCameraMode.Seated,
                    pointerOverUi: true, overlayOpen: false, leftButtonPressedThisFrame: true)
                && !ShouldLockCursorOnFirstPersonClick(
                    WaxPlayMode.FirstPersonPlay, trialScene, WaxFirstPersonCameraMode.Seated,
                    pointerOverUi: false, overlayOpen: true, leftButtonPressedThisFrame: true)
                && !ShouldLockCursorOnFirstPersonClick(
                    WaxPlayMode.FirstPersonPlay, trialScene, WaxFirstPersonCameraMode.Seated,
                    pointerOverUi: false, overlayOpen: false, leftButtonPressedThisFrame: false),
                "376 WaxFluidTrial の UI 上／オーバーレイ中／非クリック時の抑止判定が不正です。");

            onJudgmentLine?.Invoke(
                "PASS 376 判定関数: アトリエ実プレイは常に表示・非ロック／クリックロック不可、お試し・WaxFluidTrial は従来判定を維持");
        }

        private static void CheckFreeWalkDragStatePolicy(Action<string> onJudgmentLine)
        {
            Require(!ShouldUseFreeWalkDragLook(WaxPlayMode.FirstPersonPlay, "Atelier", WaxFirstPersonCameraMode.Seated),
                "376 座り視点で歩行ドラッグ回転が有効になっています。");
            Require(ShouldUseFreeWalkDragLook(WaxPlayMode.FirstPersonPlay, "Atelier", WaxFirstPersonCameraMode.FreeWalk),
                "376 アトリエ実プレイの歩行モードでドラッグ回転が無効です。");
            Require(!ShouldUseFreeWalkDragLook(WaxPlayMode.FirstPersonPlay, WaxPlayCanvasUi.TrialSceneName, WaxFirstPersonCameraMode.FreeWalk),
                "376 WaxFluidTrial の歩行モードがドラッグ回転対象になっています。");
            Require(!ShouldUseFreeWalkDragLook(WaxPlayMode.PressTrial, "Atelier", WaxFirstPersonCameraMode.FreeWalk)
                && !ShouldUseFreeWalkDragLook(WaxPlayMode.MeltingTrial, "Atelier", WaxFirstPersonCameraMode.FreeWalk),
                "376 お試しモードが歩行ドラッグ回転対象になっています。");

            // UI 外左クリックで開始 → 継続 → リリースで解除。
            bool drag = UpdateFreeWalkDragState(false, true, pointerOverUi: false, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false);
            Require(drag, "376 UI 外左クリックでドラッグが開始されません。");
            drag = UpdateFreeWalkDragState(drag, true, pointerOverUi: true, leftPressedThisFrame: false, leftHeld: true, leftReleasedThisFrame: false);
            Require(drag, "376 左ボタン押下中にドラッグ状態が維持されません。");
            drag = UpdateFreeWalkDragState(drag, true, pointerOverUi: false, leftPressedThisFrame: false, leftHeld: true, leftReleasedThisFrame: true);
            Require(!drag, "376 左ボタン解放フレームでドラッグ状態が解除されません。");

            // UI 上クリックでは開始しない。
            Require(!UpdateFreeWalkDragState(false, true, pointerOverUi: true, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false),
                "376 UI 上左クリックでドラッグが開始されています。");
            // オーバーレイ表示等で canDragLook=false になれば即解除。
            Require(!UpdateFreeWalkDragState(true, false, pointerOverUi: false, leftPressedThisFrame: false, leftHeld: true, leftReleasedThisFrame: false),
                "376 canDragLook=false でドラッグが解除されません。");

            onJudgmentLine?.Invoke("PASS 376 歩行ドラッグ回転状態遷移: 座り視点・お試し・WaxFluidTrial 対象外、UI外ドラッグ開始/継続/解除を確認");
        }

        private static void VerifyAtelierCursorRuntime(WaxProductSave save, Action<string> onJudgmentLine)
        {
            Scene atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
            WaxFluidDemo demo = null;
            try
            {
                Require(atelierScene.IsValid() && atelierScene.isLoaded,
                    $"376 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                demo = FindDemoInScene(atelierScene);
                Require(demo != null, "376 Atelier シーンに WaxFluidDemo が見つかりません。");

                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(save, initializeNewGame: true);

                // 1. 起動直後。
                Require(demo.ShouldKeepAtelierRealPlayCursorVisible,
                    "376 Atelier 起動直後に ShouldKeepAtelierRealPlayCursorVisible が false です。");
                RequireCursorAlwaysVisible(demo, "376 Atelier 起動直後");

                // 2. 直接ロック要求しても表示・非ロック維持。
                demo.SetFirstPersonCursorLock(true);
                RequireCursorAlwaysVisible(demo, "376 SetFirstPersonCursorLock(true) 直後");

                // 3. 座り視点で UI 外クリック＋移動入力後も表示・非ロック維持かつカメラ角度不変。
                float seatedYaw = demo.firstPersonYaw;
                float seatedPitch = demo.firstPersonPitch;
                demo.HandleFirstPersonPointer(
                    overlayOpen: false,
                    leftPressedThisFrame: true,
                    leftHeld: true,
                    leftReleasedThisFrame: false,
                    pointerOverUi: false,
                    mouseDelta: new Vector2(120f, -60f));
                RequireCursorAlwaysVisible(demo, "376 座り視点 UI 外クリック直後");
                Require(!demo.draggingFreeWalkLook
                    && Mathf.Abs(Mathf.DeltaAngle(demo.firstPersonYaw, seatedYaw)) <= CursorCheckAngleTolerance
                    && Mathf.Abs(demo.firstPersonPitch - seatedPitch) <= CursorCheckAngleTolerance,
                    "376 座り視点のクリック／ドラッグでドラッグ状態または視線角が変化しました。");
                demo.HandleFirstPersonPointer(
                    overlayOpen: false,
                    leftPressedThisFrame: false,
                    leftHeld: false,
                    leftReleasedThisFrame: true,
                    pointerOverUi: false,
                    mouseDelta: Vector2.zero);
                RequireCursorAlwaysVisible(demo, "376 座り視点クリック解放後");

                // 4. フォーカス変化相当での復元（EditMode では Locked 代入が無視され得るため事後状態で検証）。
                demo.firstPersonCursorLocked = true;
                Cursor.visible = false;
                demo.HandleApplicationFocus(true);
                RequireCursorAlwaysVisible(demo, "376 フォーカス復帰後");

                demo.firstPersonCursorLocked = true;
                Cursor.visible = false;
                demo.HandleApplicationFocus(false);
                RequireCursorAlwaysVisible(demo, "376 フォーカス喪失後");

                // 5. パネル操作前後（F12 製作用 IMGUI 往復・インベントリ開閉・調合画面開閉）。
                demo.ToggleProductionImGui();
                RequireCursorAlwaysVisible(demo, "376 F12 製作用 IMGUI 表示時");
                demo.ToggleProductionImGui();
                RequireCursorAlwaysVisible(demo, "376 F12 製作用 IMGUI 復帰時");

                demo.ToggleInventory();
                Require(demo.inventoryOpen, "376 インベントリが開きませんでした。");
                RequireCursorAlwaysVisible(demo, "376 インベントリ表示時");
                demo.ToggleInventory();
                Require(!demo.inventoryOpen, "376 インベントリが閉じませんでした。");
                RequireCursorAlwaysVisible(demo, "376 インベントリ終了時");

                if (demo.TryEnterBlendingScreen())
                {
                    Require(demo.IsBlendingScreenOpen, "376 調合画面が開きませんでした。");
                    RequireCursorAlwaysVisible(demo, "376 調合画面表示時");
                    demo.TryExitBlendingScreen();
                    RequireCursorAlwaysVisible(demo, "376 調合画面終了時");
                }

                // 6. 歩行（FreeWalk）モード：UI 外ドラッグでカーソル表示・非ロックのまま回転。
                demo.SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk);
                Require(demo.playMode.IsFreeWalkFirstPerson, "376 歩行モードへ切替できませんでした。");
                RequireCursorAlwaysVisible(demo, "376 歩行モード切替直後");

                float walkYaw0 = demo.firstPersonYaw;
                float walkPitch0 = demo.firstPersonPitch;

                // UI 上クリックでは回転しない。
                demo.HandleFirstPersonPointer(false, true, true, false, pointerOverUi: true, new Vector2(80f, -40f));
                Require(!demo.draggingFreeWalkLook
                    && Mathf.Abs(Mathf.DeltaAngle(demo.firstPersonYaw, walkYaw0)) <= CursorCheckAngleTolerance
                    && Mathf.Abs(demo.firstPersonPitch - walkPitch0) <= CursorCheckAngleTolerance,
                    "376 歩行モードの UI 上クリックで視点が回転しました。");
                RequireCursorAlwaysVisible(demo, "376 歩行モード UI 上クリック後");
                demo.HandleFirstPersonPointer(false, false, false, true, false, Vector2.zero);

                // UI 外左ドラッグで回転し、カーソルは表示・非ロックのまま。
                demo.HandleFirstPersonPointer(false, true, true, false, pointerOverUi: false, new Vector2(100f, -50f));
                Require(demo.draggingFreeWalkLook, "376 歩行モードの UI 外左ドラッグが開始されません。");
                RequireCursorAlwaysVisible(demo, "376 歩行モード UI 外ドラッグ開始時");
                Require(Mathf.Abs(Mathf.DeltaAngle(demo.firstPersonYaw, walkYaw0)) > 1f
                    && Mathf.Abs(demo.firstPersonPitch - walkPitch0) > 1f,
                    "376 歩行モードの UI 外左ドラッグで視点が回転しませんでした。");

                float walkYaw1 = demo.firstPersonYaw;
                float walkPitch1 = demo.firstPersonPitch;
                demo.HandleFirstPersonPointer(false, false, false, true, pointerOverUi: false, new Vector2(100f, -50f));
                Require(!demo.draggingFreeWalkLook, "376 歩行モードの左ボタン解放後にドラッグ状態が解除されていません。");
                Require(Mathf.Abs(Mathf.DeltaAngle(demo.firstPersonYaw, walkYaw1)) <= CursorCheckAngleTolerance
                    && Mathf.Abs(demo.firstPersonPitch - walkPitch1) <= CursorCheckAngleTolerance,
                    "376 歩行モードの左ボタン解放後に視点が回転しました。");
                RequireCursorAlwaysVisible(demo, "376 歩行モード左ボタン解放後");

                // ドラッグ中に座り視点へ戻すとドラッグ解除＆表示維持。
                demo.HandleFirstPersonPointer(false, true, true, false, pointerOverUi: false, Vector2.zero);
                Require(demo.draggingFreeWalkLook, "376 歩行モードのドラッグ再開に失敗しました。");
                demo.SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.Seated);
                Require(!demo.draggingFreeWalkLook, "376 座り視点復帰時に歩行ドラッグ状態が解除されていません。");
                RequireCursorAlwaysVisible(demo, "376 座り視点復帰後");

                onJudgmentLine?.Invoke(
                    "PASS 376 Atelier 実プレイ: 起動/ロック要求/座りクリック/フォーカス復帰/パネル開閉/歩行ドラッグ回転の全てでカーソル表示・非ロック維持");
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

        private static void VerifyTrialSceneCursorPolicyUnchanged(Action<string> onJudgmentLine)
        {
            Scene trialScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.TrialScenePath);
            try
            {
                Require(trialScene.IsValid() && trialScene.isLoaded,
                    $"376 試作シーンを開けませんでした: {WaxAtelierSceneChecks.TrialScenePath}");
                WaxFluidDemo trialDemo = FindDemoInScene(trialScene);
                Require(trialDemo != null, "376 試作シーンに WaxFluidDemo が見つかりません。");
                Require(trialDemo.IsTrialScene
                    && !ShouldAlwaysShowCursor(WaxPlayMode.FirstPersonPlay, trialDemo.gameObject.scene.name)
                    && CanLockFirstPersonCursor(WaxPlayMode.FirstPersonPlay, trialDemo.gameObject.scene.name, true),
                    "376 試作シーン（WaxFluidTrial）でカーソル常時表示強制が適用されています。");
                onJudgmentLine?.Invoke("PASS 376 試作シーン（WaxFluidTrial）は常時表示強制の対象外で従来挙動を維持");
            }
            finally
            {
                if (trialScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(trialScene);
            }
        }

        private static void RequireCursorAlwaysVisible(WaxFluidDemo demo, string context)
        {
            Require(!demo.firstPersonCursorLocked,
                $"{context}: firstPersonCursorLocked が true です。");
            Require(Cursor.visible,
                $"{context}: Cursor.visible が false です。");
            Require(Cursor.lockState == CursorLockMode.None,
                $"{context}: Cursor.lockState が {Cursor.lockState} です（期待: None）。");
        }
    }
}
#endif
