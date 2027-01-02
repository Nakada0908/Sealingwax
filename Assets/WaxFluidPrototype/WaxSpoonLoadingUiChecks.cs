#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目367：ワックス投入UI（スプーン拡大表示・お着替え風選択パネル・1回押し＝1粒・上限制御・工程離脱復帰）の検証。
    public sealed partial class WaxFluidDemo
    {
        private const float SpoonCheckPoseTolerance = 1e-3f;

        internal static IEnumerable<object> RunSpoonLoadingUiChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ワックス投入UI初期化と拡大表示確認", 0f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "367 Compute Shader と GPU インスタンシングが必要です。");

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
                        new WaxLot(2, "heart", WaxBeadMelting.GramsPerBead * 5,
                            WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead * 5),
                            WaxKind.Runny, WaxGlitterKind.None, 0, false),
                        new WaxLot(3, "star", WaxBeadMelting.GramsPerBead * 3,
                            WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(3), WaxBeadMelting.ParticlesPerBead * 3),
                            WaxKind.Sunflower, WaxGlitterKind.None, 0, false),
                    },
                    NextLotId = 4,
                    NextTransactionId = 1,
                };
                save.Save(state);

                Scene atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                WaxFluidDemo demo = null;
                try
                {
                    Require(atelierScene.IsValid() && atelierScene.isLoaded,
                        $"367 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "367 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save);

                    VerifySpoonLoadingInitialState(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("1回押し＝1粒・複数回押しの確認", 0.35f) == true)
                        yield break;

                    VerifySingleAndMultiBeadLoading(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("上限到達時の制御・表示確認", 0.65f) == true)
                        yield break;

                    VerifySpoonLoadingLimit(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("工程離脱・復帰・装備スプーン反映確認", 0.85f) == true)
                        yield break;

                    VerifyOverlayExitReturnAndEquippedSpoon(demo, onJudgmentLine);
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

        private static void VerifySpoonLoadingInitialState(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads,
                $"367 初期工程が LoadBeads ではありません: {demo.workFlow.CurrentStep}");
            Require(demo.ShouldShowPlayCanvas && demo.playCanvasUi != null && demo.playCanvasUi.IsVisible,
                "367 実プレイ Canvas UI が表示状態になっていません。");
            Require(!demo.playCanvasUi.HasAnyBulkLoadButtonInLoadPanel(),
                "367 入れるパネルに「まとめて入れる」ボタンが残っています。");
            Require(demo.playCanvasUi.VisibleLoadLotCardCount == 3,
                $"367 お着替え風パネルのロットカード数が3ではありません: {demo.playCanvasUi.VisibleLoadLotCardCount}");

            for (int i = 0; i < 3; i++)
            {
                Require(demo.playCanvasUi.TryGetLoadLotCard(i, out long lotId, out Button btn, out string rem, out string detail),
                    $"367 ロットカード {i} の情報を取得できませんでした。");
                Require(lotId > 0 && btn != null && btn.interactable && rem.Contains("残り") && rem.Contains("粒")
                    && !string.IsNullOrWhiteSpace(detail),
                    $"367 ロットカード {i} の初期表示が不正です: lotId={lotId}, rem='{rem}', detail='{detail}'");
            }

            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            Require(overlay != null && overlay.IsVisible,
                "367 入れる工程の開始直後にスプーン拡大表示が有効になっていません。");
            Require(overlay.DisplayedBeadCount == 0 && demo.beadMelting.LoadedBeadCount == 0,
                $"367 初期状態で拡大表示の粒数が0ではありません: overlay={overlay.DisplayedBeadCount}, actual={demo.beadMelting.LoadedBeadCount}");
            Require(overlay.OverlayCamera != null && overlay.OverlayCamera.enabled,
                "367 拡大表示の Overlay カメラが有効になっていません。");
            var baseData = demo.demoCamera.GetUniversalAdditionalCameraData();
            Require(baseData != null && baseData.cameraStack.Contains(overlay.OverlayCamera),
                "367 拡大表示の Overlay カメラがメインカメラの cameraStack に積まれていません。");
            Require(overlay.RigRoot.GetComponentsInChildren<Collider>(true).Length == 0,
                "367 スプーン拡大表示リグにコライダーが残っています。");
            Require(!demo.playCanvasUi.IsLoadLimitNoticeVisible,
                "367 初期状態（0粒）で上限通知バナーが表示されています。");
            Require(demo.playCanvasUi.LoadProceedToMeltButton != null && !demo.playCanvasUi.LoadProceedToMeltButton.interactable,
                "367 初期状態（0粒）で［溶かすへ進む］ボタンが有効になっています。");

            onJudgmentLine?.Invoke("PASS 367 初期状態でお着替え風パネル3ロット表示（まとめてボタンなし）＋スプーン拡大表示が有効（0粒）");
        }

        private static void VerifySingleAndMultiBeadLoading(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            Vector3 savedCamPos = demo.demoCamera.transform.position;
            Quaternion savedCamRot = demo.demoCamera.transform.rotation;
            float savedFov = demo.demoCamera.fieldOfView;

            decimal lot1Start = demo.productState.FindLot(1).AmountGrams;
            decimal lot2Start = demo.productState.FindLot(2).AmountGrams;

            // 1回押し：ロット1からちょうど1粒だけ入る。
            Require(demo.playCanvasUi.ClickLoadLotCard(1), "367 ロット1カードの1回目クリックに失敗しました。");
            Require(demo.beadMelting.LoadedBeadCount == 1,
                $"367 1回押し後の装填数が1ではありません: {demo.beadMelting.LoadedBeadCount}");
            Require(demo.productState.FindLot(1).AmountGrams == lot1Start - WaxBeadMelting.GramsPerBead,
                $"367 1回押し後のロット1在庫減少が0.3gではありません: {lot1Start} -> {demo.productState.FindLot(1).AmountGrams}");
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads,
                $"367 1粒入れた直後に LoadBeads から離れました: {demo.workFlow.CurrentStep}");
            Require(overlay.IsVisible && overlay.DisplayedBeadCount == 1,
                $"367 1回押し後の拡大表示粒数が1ではありません: visible={overlay.IsVisible}, count={overlay.DisplayedBeadCount}");
            Require(demo.playCanvasUi.LoadProceedToMeltButton.interactable,
                "367 1粒装填後に［溶かすへ進む］ボタンが有効になっていません。");

            // 続けて計5回押し（ロット1をさらに2回、ロット2を2回）。
            Require(demo.playCanvasUi.ClickLoadLotCard(1), "367 ロット1カードの2回目クリックに失敗しました。");
            Require(demo.playCanvasUi.ClickLoadLotCard(1), "367 ロット1カードの3回目クリックに失敗しました。");
            Require(demo.playCanvasUi.ClickLoadLotCard(2), "367 ロット2カードの1回目クリックに失敗しました。");
            Require(demo.playCanvasUi.ClickLoadLotCard(2), "367 ロット2カードの2回目クリックに失敗しました。");

            Require(demo.beadMelting.LoadedBeadCount == 5,
                $"367 計5回押し後の装填数が5ではありません: {demo.beadMelting.LoadedBeadCount}");
            Require(demo.productState.FindLot(1).AmountGrams == lot1Start - WaxBeadMelting.GramsPerBead * 3,
                $"367 ロット1の3回押し後の在庫が不一致です: {demo.productState.FindLot(1).AmountGrams}");
            Require(demo.productState.FindLot(2).AmountGrams == lot2Start - WaxBeadMelting.GramsPerBead * 2,
                $"367 ロット2の2回押し後の在庫が不一致です: {demo.productState.FindLot(2).AmountGrams}");
            Require(overlay.DisplayedBeadCount == 5,
                $"367 計5回押し後の拡大表示粒数が5ではありません: {overlay.DisplayedBeadCount}");
            Require(overlay.DisplayedBeadShapeId(0) == WaxShopCatalog.ShapeId
                && overlay.DisplayedBeadShapeId(3) == "heart"
                && overlay.DisplayedBeadMesh(3) == demo.meltingStage.BeadMesh(3),
                "367 拡大表示スプーン上の粒の形メッシュが実物と一致していません。");

            // 拡大表示中もメインカメラの姿勢・視野角が変化していないこと。
            Require(Vector3.Distance(demo.demoCamera.transform.position, savedCamPos) <= SpoonCheckPoseTolerance
                && Quaternion.Angle(demo.demoCamera.transform.rotation, savedCamRot) <= 0.05f
                && Mathf.Abs(demo.demoCamera.fieldOfView - savedFov) <= SpoonCheckPoseTolerance,
                "367 拡大表示の操作中にメインカメラの姿勢または視野角が変化しました。");

            onJudgmentLine?.Invoke("PASS 367 1回押し＝ちょうど1粒（在庫−0.3g）、計5回押しで実装填5粒・拡大表示5粒（形状一致）・メインカメラ不変");
        }

        private static void VerifySpoonLoadingLimit(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            decimal lot3Start = demo.productState.FindLot(3).AmountGrams;

            // さらに3回押して合計8粒（上限）に到達させる。
            for (int i = 0; i < 3; i++)
                Require(demo.playCanvasUi.ClickLoadLotCard(3), $"367 ロット3カードの{i + 1}回目クリックに失敗しました。");

            Require(demo.beadMelting.LoadedBeadCount == WaxBeadMelting.MaximumBeads,
                $"367 上限到達時の装填数が {WaxBeadMelting.MaximumBeads} ではありません: {demo.beadMelting.LoadedBeadCount}");
            Require(overlay.DisplayedBeadCount == WaxBeadMelting.MaximumBeads,
                $"367 上限到達時の拡大表示粒数が {WaxBeadMelting.MaximumBeads} ではありません: {overlay.DisplayedBeadCount}");
            Require(demo.productState.FindLot(3).AmountGrams == lot3Start - WaxBeadMelting.GramsPerBead * 3,
                $"367 ロット3の3回押し後の在庫が不一致です: {demo.productState.FindLot(3).AmountGrams}");

            // 上限通知表示・全カード無効・上部案内文が次工程案内と矛盾しないこと。
            Require(demo.playCanvasUi.IsLoadLimitNoticeVisible
                && demo.playCanvasUi.CurrentLoadLimitNoticeText.Contains(WaxPlayCanvasUi.ProceedToMeltButtonLabel),
                $"367 上限到達時の通知バナー表示が不正です: visible={demo.playCanvasUi.IsLoadLimitNoticeVisible}, text='{demo.playCanvasUi.CurrentLoadLimitNoticeText}'");
            Require(demo.playCanvasUi.CurrentNextActionText.Contains("上限")
                && demo.playCanvasUi.CurrentNextActionText.Contains(WaxPlayCanvasUi.ProceedToMeltButtonLabel),
                $"367 上限到達時の上部案内文が次工程案内と矛盾しています: '{demo.playCanvasUi.CurrentNextActionText}'");
            for (int i = 0; i < demo.playCanvasUi.VisibleLoadLotCardCount; i++)
            {
                Require(demo.playCanvasUi.TryGetLoadLotCard(i, out _, out Button btn, out _, out _) && !btn.interactable,
                    $"367 上限到達後もロットカード {i} が押下可能です。");
            }

            // 上限超過の直接呼び出しが拒否されること。
            decimal lot1Before = demo.productState.FindLot(1).AmountGrams;
            Require(!demo.playCanvasUi.ClickLoadLotCard(1), "367 上限到達後にロット1カードがクリックできてしまいました。");
            Require(!demo.PlayUiLoadLotOneBead(1), "367 上限到達後に PlayUiLoadLotOneBead が成功してしまいました。");
            Require(demo.beadMelting.LoadedBeadCount == WaxBeadMelting.MaximumBeads
                && overlay.DisplayedBeadCount == WaxBeadMelting.MaximumBeads
                && demo.productState.FindLot(1).AmountGrams == lot1Before,
                "367 上限到達後の追加試行で装填数または在庫が変化しました。");

            onJudgmentLine?.Invoke($"PASS 367 上限（{WaxBeadMelting.MaximumBeads}粒）到達で全カード無効・上限通知＆次工程案内一致・追加装填拒否");
        }

        private static void VerifyOverlayExitReturnAndEquippedSpoon(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            var baseData = demo.demoCamera.GetUniversalAdditionalCameraData();

            // ［溶かすへ進む］で工程離脱 → 拡大表示が解除され cameraStack から外れる。
            demo.playCanvasUi.LoadProceedToMeltButton.onClick.Invoke();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt,
                $"367 ［溶かすへ進む］で Melt へ遷移しませんでした: {demo.workFlow.CurrentStep}");
            Require(!overlay.IsVisible && !baseData.cameraStack.Contains(overlay.OverlayCamera),
                "367 Melt 遷移後もスプーン拡大表示または cameraStack 登録が残っています。");

            // Pour / Press / Cool / Release / Blending でも拡大表示が無効。
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(8, true, false, false, false, false));
            demo.SyncPlayCanvasUi();
            Require(!overlay.IsVisible, "367 Pour 工程で拡大表示が有効になっています。");
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(8, true, true, false, false, false));
            demo.SyncPlayCanvasUi();
            Require(!overlay.IsVisible, "367 Press 工程で拡大表示が有効になっています。");
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(0, false, true, true, false, false));
            demo.SyncPlayCanvasUi();
            Require(!overlay.IsVisible, "367 Cool 工程で拡大表示が有効になっています。");
            demo.workFlow.Observe(new WaxWorkFlowSnapshot(0, false, true, true, true, false));
            demo.SyncPlayCanvasUi();
            Require(!overlay.IsVisible, "367 Release 工程で拡大表示が有効になっています。");

            Require(demo.TryEnterBlendingScreen(), "367 調合モードへ遷移できませんでした。");
            Require(!overlay.IsVisible, "367 調合モードで拡大表示が有効になっています。");
            Require(demo.TryExitBlendingScreen(), "367 調合モードから戻れませんでした。");

            // ResetTrial で LoadBeads 復帰 → 拡大表示が再有効化され粒数 0 に戻る。
            Require(demo.ResetTrial(), "367 ResetTrial に失敗しました。");
            Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads
                && overlay.IsVisible && overlay.DisplayedBeadCount == 0,
                $"367 ResetTrial 後の拡大表示復帰が不正です: step={demo.workFlow.CurrentStep}, visible={overlay.IsVisible}, beads={overlay.DisplayedBeadCount}");

            // F12 ON（製作用IMGUI）とお試しモード（PressTrial / MeltingTrial）では拡大表示が無効。
            demo.ToggleProductionImGui();
            Require(!overlay.IsVisible, "367 F12 ON 中に拡大表示が有効になっています。");
            demo.ToggleProductionImGui();
            Require(overlay.IsVisible, "367 F12 OFF 復帰後に拡大表示が再有効化されませんでした。");

            demo.SelectPlayMode(WaxPlayMode.PressTrial);
            Require(!overlay.IsVisible, "367 PressTrial 中に拡大表示が有効になっています。");
            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            Require(!overlay.IsVisible, "367 MeltingTrial 中に拡大表示が有効になっています。");
            demo.SelectPlayMode(WaxPlayMode.FirstPersonPlay);
            Require(overlay.IsVisible, "367 FirstPersonPlay 復帰後に拡大表示が再有効化されませんでした。");

            // 装備中スプーンモデルの切替が拡大表示に反映され、全オブジェクトが PreviewLayer かつコライダー0。
            WaxSpoonModelDefinition customSpoon = WaxSpoonModelCatalog.All.FirstOrDefault(m => m.Id == "002");
            Require(customSpoon != null, "367 テスト用スプーンモデル 002 が見つかりません。");
            demo.productState.EquippedSpoonId = customSpoon.Id;
            demo.meltingStage.ApplySpoonModel(customSpoon);
            demo.SyncSpoonLoadingOverlay();
            Require(overlay.IsVisible && overlay.EquippedSpoonId == "002",
                $"367 装備スプーン 002 が拡大表示に反映されていません: '{overlay.EquippedSpoonId}'");
            Require(overlay.RigRoot.GetComponentsInChildren<Collider>(true).Length == 0,
                "367 スプーン 002 反映後の拡大表示リグにコライダーが残っています。");
            RequireSpoonOverlayLayer(overlay.PreviewPivot, WaxPreviewOverlay.PreviewLayer);

            onJudgmentLine?.Invoke("PASS 367 工程離脱・調合・F12・お試しモードで拡大表示解除、復帰で再表示、装備スプーン002反映を確認");
        }

        private static void RequireSpoonOverlayLayer(Transform root, int expectedLayer)
        {
            Require(root != null && root.gameObject.layer == expectedLayer,
                $"367 {root?.name ?? "null"} がレイヤー {expectedLayer} にありません。");
            for (int i = 0; i < root.childCount; i++)
                RequireSpoonOverlayLayer(root.GetChild(i), expectedLayer);
        }
    }
}
#endif
