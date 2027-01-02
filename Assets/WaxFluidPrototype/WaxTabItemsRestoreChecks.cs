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
        internal static IEnumerable<object> RunTabItemsRestoreChecks(
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("385 道具・装飾タブと完成品の色塗り", 0f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "385 Compute Shader と GPU インスタンシングが必要です。");
            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            Scene scene = default;
            WaxFluidDemo demo = null;
            try
            {
                scene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                demo = FindDemoInScene(scene);
                Require(demo != null, "385 Atelier に WaxFluidDemo が見つかりません。");
                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName)));
                demo.ToggleProductionImGui();
                demo.CheckControlTabs();
                onJudgmentLine?.Invoke("PASS 385 F12 表示で両モードのタブ位置と道具・装飾の選択維持を確認");

                demo.ToggleProductionImGui();
                demo.PrepareFinishedPiece();
                foreach (var step in demo.PressAndReleaseForCheck(reportProgress))
                    yield return step;
                demo.UpdateWorkFlow();
                WaxPlayCanvasUi ui = demo.playCanvasUi;
                GameObject release = ui.GetStepPanel(WaxAtelierGuideState.Release);
                Button finish = FindStepButton(release, WaxOperationGuide.FinishPieceButtonLabel);
                Require(ui.IsVisible && release.activeSelf && finish.interactable,
                    "385 外すパネルで完成品を確定できません。");
                finish.onClick.Invoke();
                WaxFinishedPiece piece = demo.ActiveFinishedTrayPiece;
                Require(demo.meltingMode && ui.ActivePanelState == WaxAtelierGuideState.LoadBeads
                    && piece != null && demo.productState.FinishedPieces.Contains(piece)
                    && demo.CanPaintFinishedPieceOnTray && !piece.HasPaintStrokes
                    && demo.finishedPieceWorkspace.PieceWorldPosition == demo.FinishedTrayPieceWorldPosition,
                    "385 確定した完成品がトレイの塗布対象になっていません。");
                onJudgmentLine?.Invoke("PASS 385 外すパネルの確定ボタンから完成品トレイへの配置を確認");

                demo.ToggleProductionImGui();
                Require(demo.ShouldDrawProductionImGui && !ui.IsVisible
                    && demo.GetControlTabs()[(int)ControlTab.Tools].text == "道具・装飾"
                    && demo.controlTab == ControlTab.Tools,
                    "385 確定後の溶かすモードで道具・装飾を開けません。");
                demo.SetFinishedTrayFocus(true);
                demo.UpdateTrialPresentation();
                Require(demo.IsViewingFinishedTrayInRealPlay && demo.demoCamera.orthographic,
                    "385 完成台を見る操作でトレイ視点に切り替わりません。");
                Vector3 screenPoint = demo.demoCamera.WorldToScreenPoint(demo.FinishedTrayPieceWorldPosition);
                Require(screenPoint.z > 0f && demo.ApplyFreehandPenPointer(true, screenPoint)
                    && demo.ApplyFreehandPenPointer(false, screenPoint + Vector3.right),
                    "385 完成品への左ドラッグがペンに届きません。");
                demo.CommitActivePenStroke();
                Require(piece.HasPaintStrokes && !demo.freehandPenDragging,
                    "385 ドラッグ終了時に完成品へ色が記録されません。");
                demo.ToggleProductionImGui();
                Require(ui.IsVisible && !demo.focusFinishedTray && !demo.demoCamera.orthographic,
                    "385 F12 で実プレイの視点に戻れません。");
                onJudgmentLine?.Invoke("PASS 385 F12から完成台を表示し、左ドラッグで塗って実プレイに復帰");
            }
            finally
            {
                if (demo != null)
                {
                    demo.SetFirstPersonCursorLock(false);
                    demo.ReleaseResources();
                }
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        private void CheckControlTabs()
        {
            Require(ShouldDrawProductionImGui && meltingMode, "385 溶かすモードの製作用 UI が表示されません。");
            GUIContent[] melting = GetControlTabs();
            controlTab = ControlTab.Tools;
            SelectTrialMode(false);
            GUIContent[] stamp = GetControlTabs();
            Require(!meltingMode && controlTab == ControlTab.Tools
                && melting.Length == Enum.GetValues(typeof(ControlTab)).Length && stamp.Length == melting.Length
                && melting[(int)ControlTab.Work].text == "溶かす・注ぐ" && stamp[(int)ControlTab.Work].text == "押す・離す"
                && melting[(int)ControlTab.Tools].text == "道具・装飾",
                "385 タブの数・作業名・道具の選択状態が不正です。");
            for (int i = 1; i < melting.Length; i++)
                Require(melting[i].text == stamp[i].text, $"385 タブ {i} の表示が両モードで一致しません。");
        }
    }
}
#endif
