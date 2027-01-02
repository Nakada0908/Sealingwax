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
    // 項目384：ワックス選択後のドラッグ移動配置・入れ方の調整（置き直し）・
    // 範囲外／上限／非実プレイ拒否・従来ボタン投入不変の検証。
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunSpoonDragPlaceChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ドラッグ配置許可条件の検証", 0f) == true)
                yield break;

            CheckSpoonDragPlacePolicy(onJudgmentLine);
            yield return null;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "384 Compute Shader と GPU インスタンシングが必要です。");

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
                        new WaxLot(1, WaxShopCatalog.ShapeId, WaxBeadMelting.GramsPerBead * 10,
                            WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.ParticlesPerBead * 10),
                            WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                        new WaxLot(2, "heart", WaxBeadMelting.GramsPerBead * 10,
                            WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead * 10),
                            WaxKind.Runny, WaxGlitterKind.None, 0, false),
                        new WaxLot(3, "star", WaxBeadMelting.GramsPerBead * 5,
                            WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(3), WaxBeadMelting.ParticlesPerBead * 5),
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
                        $"384 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "384 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save);
                    Canvas.ForceUpdateCanvases();

                    if (reportProgress?.Invoke("ドラッグ指定位置投入の確認", 0.2f) == true)
                        yield break;
                    VerifyLotCardDragPlacement(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("ドラッグ置き直し（在庫不変）の確認", 0.4f) == true)
                        yield break;
                    VerifyRepositionWithoutInventoryChange(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("範囲外・UI上ドロップ拒否の確認", 0.55f) == true)
                        yield break;
                    VerifyOutOfRangeAndUiRejection(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("上限（8粒）時の新規拒否と置き直し許可の確認", 0.7f) == true)
                        yield break;
                    VerifyLimitRejectionAndRepositionAtLimit(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("既存Emit配置計算への反映確認", 0.85f) == true)
                        yield break;
                    VerifyEmitReflectsRepositionedOrigins(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("従来ボタン投入・実プレイ限定の確認", 0.95f) == true)
                        yield break;
                    VerifyLegacyClickAndRealPlayOnly(demo, onJudgmentLine);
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

                VerifyTrialSceneDragPlaceExcluded(onJudgmentLine);
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void CheckSpoonDragPlacePolicy(Action<string> onJudgmentLine)
        {
            Require(ShouldAllowSpoonLoadingDragPlace(
                    shouldShowPlayCanvas: true,
                    isOverlayVisible: true,
                    meltingMode: true,
                    isHeating: false,
                    isSpoonMoving: false,
                    isBlendingScreenOpen: false,
                    isEncyclopediaPreviewActive: false,
                    inventoryOpen: false,
                    isScreenOverlayOpen: false,
                    workStep: WaxWorkStep.LoadBeads),
                "384 投入拡大表示中の実プレイ LoadBeads でドラッグ配置が許可されません。");

            Require(!ShouldAllowSpoonLoadingDragPlace(false, true, true, false, false, false, false, false, false, WaxWorkStep.LoadBeads),
                "384 PlayCanvas 非表示時に許可されています。");
            Require(!ShouldAllowSpoonLoadingDragPlace(true, false, true, false, false, false, false, false, false, WaxWorkStep.LoadBeads),
                "384 オーバーレイ非表示時に許可されています。");
            Require(!ShouldAllowSpoonLoadingDragPlace(true, true, false, false, false, false, false, false, false, WaxWorkStep.LoadBeads),
                "384 meltingMode=false で許可されています。");
            Require(!ShouldAllowSpoonLoadingDragPlace(true, true, true, true, false, false, false, false, false, WaxWorkStep.LoadBeads),
                "384 加熱中に許可されています。");
            Require(!ShouldAllowSpoonLoadingDragPlace(true, true, true, false, true, false, false, false, false, WaxWorkStep.LoadBeads),
                "384 スプーン移動中に許可されています。");
            Require(!ShouldAllowSpoonLoadingDragPlace(true, true, true, false, false, true, false, false, false, WaxWorkStep.LoadBeads),
                "384 調合画面中に許可されています。");
            Require(!ShouldAllowSpoonLoadingDragPlace(true, true, true, false, false, false, true, false, false, WaxWorkStep.LoadBeads),
                "384 図鑑プレビュー中に許可されています。");
            Require(!ShouldAllowSpoonLoadingDragPlace(true, true, true, false, false, false, false, true, false, WaxWorkStep.LoadBeads),
                "384 インベントリ中に許可されています。");
            Require(!ShouldAllowSpoonLoadingDragPlace(true, true, true, false, false, false, false, false, true, WaxWorkStep.LoadBeads),
                "384 別画面オーバーレイ中に許可されています。");
            Require(!ShouldAllowSpoonLoadingDragPlace(true, true, true, false, false, false, false, false, false, WaxWorkStep.Melt),
                "384 Melt 工程で許可されています。");

            onJudgmentLine?.Invoke("PASS 384 ドラッグ配置許可ポリシー（許可条件・全抑止条件）");
        }

        private static void VerifyLotCardDragPlacement(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            Require(demo.IsSpoonLoadingDragPlaceTarget && overlay != null && overlay.IsVisible,
                "384 初期状態で投入ドラッグ配置が有効になっていません。");

            decimal lot1Start = demo.productState.FindLot(1).AmountGrams;
            decimal lot2Start = demo.productState.FindLot(2).AmountGrams;
            Vector2 target0 = new(-9f, 1f);
            Vector2 target1 = new(9f, -1f);

            Vector2 screen0 = default;
            Vector2 screen1 = default;
            bool projected0 = overlay.TryProjectSpoonXZToScreen(target0, out screen0);
            bool projected1 = overlay.TryProjectSpoonXZToScreen(target1, out screen1);
            Require(projected0 && projected1, "384 テスト用スポーン位置をスクリーン座標へ投影できませんでした。");

            // 1粒目：ロット1を (-9, 1) へドラッグ配置。
            bool began0 = demo.BeginSpoonLoadingLotDrag(1, screen0);
            Require(began0 && demo.CurrentSpoonDragMode == WaxFluidDemo.WaxSpoonDragPlaceMode.FromLotCard,
                "384 ロット1のドラッグ開始に失敗しました。");
            RequireCursorVisibleAndUnlocked(demo, "384 ロット1ドラッグ開始中");
            demo.UpdateSpoonLoadingLotDrag(1, screen0);
            Require(overlay.IsDragPreviewVisible, "384 ドラッグ中のプレビュー粒が表示されていません。");
            bool ended0 = demo.EndSpoonLoadingLotDrag(1, screen0);
            Require(ended0, "384 ロット1のドラッグ配置（-9, 1）に失敗しました。");
            Require(!overlay.IsDragPreviewVisible && demo.CurrentSpoonDragMode == WaxFluidDemo.WaxSpoonDragPlaceMode.None,
                "384 ドロップ後にドラッグ状態またはプレビューが解除されていません。");
            RequireCursorVisibleAndUnlocked(demo, "384 ロット1ドラッグ完了後");

            // 2粒目：ロット2を (+9, -1) へドラッグ配置。
            bool began1 = demo.BeginSpoonLoadingLotDrag(2, screen1);
            Require(began1, "384 ロット2のドラッグ開始に失敗しました。");
            demo.UpdateSpoonLoadingLotDrag(2, screen1);
            bool ended1 = demo.EndSpoonLoadingLotDrag(2, screen1);
            Require(ended1, "384 ロット2のドラッグ配置（+9, -1）に失敗しました。");

            Require(demo.beadMelting.LoadedBeadCount == 2 && overlay.DisplayedBeadCount == 2,
                $"384 ドラッグ配置後の粒数が2ではありません: loaded={demo.beadMelting.LoadedBeadCount}, overlay={overlay.DisplayedBeadCount}");
            Require(demo.productState.FindLot(1).AmountGrams == lot1Start - WaxBeadMelting.GramsPerBead
                && demo.productState.FindLot(2).AmountGrams == lot2Start - WaxBeadMelting.GramsPerBead,
                "384 ドラッグ配置後の在庫減算が1粒（0.3g）ずつではありません。");

            Vector2? origin0 = demo.beadMelting.BeadEmissionOrigin(0);
            Vector2? origin1 = demo.beadMelting.BeadEmissionOrigin(1);
            Require(origin0.HasValue && origin1.HasValue, "384 ドラッグ配置後に BeadEmissionOrigin が設定されていません。");
            Require(Vector2.Distance(origin0.Value, target0) < 0.25f
                && Vector2.Distance(origin1.Value, target1) < 0.25f,
                $"384 ドラッグ配置位置が BeadEmissionOrigin に反映されていません: origin0={origin0}, origin1={origin1}");

            Vector3 stagePos0 = demo.meltingStage.BeadTransform(0).localPosition;
            Vector3 stagePos1 = demo.meltingStage.BeadTransform(1).localPosition;
            Require(Vector2.Distance(new Vector2(stagePos0.x, stagePos0.z), target0) < 0.25f
                && Vector2.Distance(new Vector2(stagePos1.x, stagePos1.z), target1) < 0.25f,
                $"384 実スプーン上の粒位置が指定位置と一致しません: stage0={stagePos0}, stage1={stagePos1}");

            Vector3 overlayPos0 = overlay.DisplayedBeadTransform(0).localPosition;
            Vector3 overlayPos1 = overlay.DisplayedBeadTransform(1).localPosition;
            Require(overlayPos0.x < -5f && overlayPos1.x > 5f,
                $"384 拡大表示スプーン上の粒位置が左右配置と一致しません: overlay0={overlayPos0}, overlay1={overlayPos1}");

            onJudgmentLine?.Invoke("PASS 384 ロットカードからのドラッグ配置（各-0.3g・指定位置反映・カーソル常時表示維持）");
        }

        private static void VerifyRepositionWithoutInventoryChange(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            decimal lot1Before = demo.productState.FindLot(1).AmountGrams;
            decimal lot2Before = demo.productState.FindLot(2).AmountGrams;
            decimal lot3Before = demo.productState.FindLot(3).AmountGrams;

            Vector2 newTarget0 = new(8f, 2f);
            Vector2 newTarget1 = new(-8f, -2f);

            // 粒0を画面上からピックして (+8, 2) へドラッグ置き直し。
            Vector2 bead0Screen = default;
            Vector2 newScreen0 = default;
            bool p0 = overlay.TryProjectDisplayedBeadToScreen(0, out bead0Screen);
            bool d0 = overlay.TryProjectSpoonXZToScreen(newTarget0, out newScreen0);
            Require(p0 && d0, "384 粒0の置き直しスクリーン座標を取得できませんでした。");

            demo.ApplySpoonLoadingBeadDragScreenInput(bead0Screen, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false, pointerOverUi: false);
            Require(demo.CurrentSpoonDragMode == WaxFluidDemo.WaxSpoonDragPlaceMode.RepositionBead
                && demo.CurrentSpoonDragBeadIndex == 0,
                $"384 粒0のピックに失敗しました: mode={demo.CurrentSpoonDragMode}, idx={demo.CurrentSpoonDragBeadIndex}");
            RequireCursorVisibleAndUnlocked(demo, "384 粒0置き直しドラッグ中");
            demo.ApplySpoonLoadingBeadDragScreenInput(newScreen0, leftPressedThisFrame: false, leftHeld: true, leftReleasedThisFrame: false, pointerOverUi: false);
            Require(overlay.IsDragPreviewVisible, "384 粒0置き直し中のプレビューが表示されていません。");
            demo.ApplySpoonLoadingBeadDragScreenInput(newScreen0, leftPressedThisFrame: false, leftHeld: false, leftReleasedThisFrame: true, pointerOverUi: false);
            Require(demo.CurrentSpoonDragMode == WaxFluidDemo.WaxSpoonDragPlaceMode.None
                && !overlay.IsDragPreviewVisible,
                "384 粒0置き直し完了後にドラッグ状態が解除されていません。");

            // 粒1を画面上からピックして (-8, -2) へドラッグ置き直し。
            Vector2 bead1Screen = default;
            Vector2 newScreen1 = default;
            bool p1 = overlay.TryProjectDisplayedBeadToScreen(1, out bead1Screen);
            bool d1 = overlay.TryProjectSpoonXZToScreen(newTarget1, out newScreen1);
            Require(p1 && d1, "384 粒1の置き直しスクリーン座標を取得できませんでした。");

            demo.ApplySpoonLoadingBeadDragScreenInput(bead1Screen, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false, pointerOverUi: false);
            Require(demo.CurrentSpoonDragMode == WaxFluidDemo.WaxSpoonDragPlaceMode.RepositionBead
                && demo.CurrentSpoonDragBeadIndex == 1,
                $"384 粒1のピックに失敗しました: mode={demo.CurrentSpoonDragMode}, idx={demo.CurrentSpoonDragBeadIndex}");
            demo.ApplySpoonLoadingBeadDragScreenInput(newScreen1, leftPressedThisFrame: false, leftHeld: true, leftReleasedThisFrame: false, pointerOverUi: false);
            demo.ApplySpoonLoadingBeadDragScreenInput(newScreen1, leftPressedThisFrame: false, leftHeld: false, leftReleasedThisFrame: true, pointerOverUi: false);

            // 落下ステップを進めても置き直し位置が維持されること。
            for (int i = 0; i < 60; i++)
                demo.meltingStage.StepBeadDrop(demo.beadMelting, WaxFluidSimulation.StepSeconds);
            demo.SyncSpoonLoadingOverlay();

            Require(demo.beadMelting.LoadedBeadCount == 2 && overlay.DisplayedBeadCount == 2,
                $"384 置き直し後の粒数が変化しました: {demo.beadMelting.LoadedBeadCount}");
            Require(demo.productState.FindLot(1).AmountGrams == lot1Before
                && demo.productState.FindLot(2).AmountGrams == lot2Before
                && demo.productState.FindLot(3).AmountGrams == lot3Before,
                "384 置き直しで在庫が増減しました。");

            Vector2? origin0 = demo.beadMelting.BeadEmissionOrigin(0);
            Vector2? origin1 = demo.beadMelting.BeadEmissionOrigin(1);
            Require(origin0.HasValue && origin1.HasValue
                && Vector2.Distance(origin0.Value, newTarget0) < 0.25f
                && Vector2.Distance(origin1.Value, newTarget1) < 0.25f,
                $"384 置き直し位置が反映されていません: origin0={origin0}, origin1={origin1}");

            Vector3 stagePos0 = demo.meltingStage.BeadTransform(0).localPosition;
            Vector3 stagePos1 = demo.meltingStage.BeadTransform(1).localPosition;
            Require(Vector2.Distance(new Vector2(stagePos0.x, stagePos0.z), newTarget0) < 0.25f
                && Vector2.Distance(new Vector2(stagePos1.x, stagePos1.z), newTarget1) < 0.25f,
                $"384 落下ステップ後に置き直し位置がずれました: stage0={stagePos0}, stage1={stagePos1}");

            onJudgmentLine?.Invoke("PASS 384 粒のドラッグ置き直し（左右入れ替え・在庫不変・位置固定・カーソル常時表示維持）");
        }

        private static void VerifyOutOfRangeAndUiRejection(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            decimal lot1Before = demo.productState.FindLot(1).AmountGrams;
            Vector2? origin0Before = demo.beadMelting.BeadEmissionOrigin(0);
            int countBefore = demo.beadMelting.LoadedBeadCount;

            // スプーン範囲外 (26, 0)。
            Vector2 outXZ = new(WaxFluidSimulation.SpoonRadius + 8f, 0f);
            Require(!demo.TryPlayUiLoadLotOneBeadAt(1, outXZ), "384 範囲外への新規ドラッグ投入が許可されました。");
            Require(!demo.TryPlayUiRepositionBead(0, outXZ), "384 範囲外への置き直しが許可されました。");

            Vector2 outScreen = default;
            bool outProjected = overlay.TryProjectSpoonXZToScreen(outXZ, out outScreen);
            if (outProjected)
            {
                demo.BeginSpoonLoadingLotDrag(1, outScreen);
                bool outDrop = demo.EndSpoonLoadingLotDrag(1, outScreen);
                Require(!outDrop, "384 範囲外スクリーン座標へのカードドロップが成功しました。");
            }

            // 右側の投入パネル（UI上）のスクリーン座標。
            Vector2 uiPoint = GetLoadPanelCenterScreenPoint(demo);
            Require(demo.playCanvasUi.IsScreenPointOverUi(uiPoint),
                $"384 テスト用UI座標がパネル内と判定されませんでした: {uiPoint}");

            demo.BeginSpoonLoadingLotDrag(1, uiPoint);
            bool uiDrop = demo.EndSpoonLoadingLotDrag(1, uiPoint);
            Require(!uiDrop, "384 UI パネル上へのカードドロップが成功しました。");

            Vector2 bead0Screen = default;
            bool p0 = overlay.TryProjectDisplayedBeadToScreen(0, out bead0Screen);
            Require(p0, "384 UI上置き直し拒否テスト用の粒0座標取得に失敗しました。");
            demo.ApplySpoonLoadingBeadDragScreenInput(bead0Screen, leftPressedThisFrame: true, leftHeld: true, leftReleasedThisFrame: false, pointerOverUi: false);
            demo.ApplySpoonLoadingBeadDragScreenInput(uiPoint, leftPressedThisFrame: false, leftHeld: false, leftReleasedThisFrame: true, pointerOverUi: true);

            Require(demo.beadMelting.LoadedBeadCount == countBefore
                && demo.productState.FindLot(1).AmountGrams == lot1Before
                && demo.beadMelting.BeadEmissionOrigin(0) == origin0Before,
                "384 範囲外／UI上ドロップ拒否後に粒数・在庫・既存粒位置が変化しました。");

            onJudgmentLine?.Invoke("PASS 384 スプーン範囲外・UI上ドロップを新規投入／置き直しとも拒否（状態不変）");
        }

        private static void VerifyLimitRejectionAndRepositionAtLimit(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            // 残り6粒を入れて上限8粒にする。
            for (int i = demo.beadMelting.LoadedBeadCount; i < WaxBeadMelting.MaximumBeads; i++)
            {
                long lotId = (i % 2 == 0) ? 1 : 2;
                Vector2 slotXZ = new(-6f + (i % 4) * 4f, -4f + (i / 4) * 8f);
                Require(demo.TryPlayUiLoadLotOneBeadAt(lotId, slotXZ),
                    $"384 上限到達準備の {i + 1}粒目の投入に失敗しました。");
            }
            Require(demo.beadMelting.LoadedBeadCount == WaxBeadMelting.MaximumBeads,
                $"384 上限8粒に到達していません: {demo.beadMelting.LoadedBeadCount}");

            decimal lot1Before = demo.productState.FindLot(1).AmountGrams;
            decimal lot3Before = demo.productState.FindLot(3).AmountGrams;
            Require(!demo.TryPlayUiLoadLotOneBeadAt(3, Vector2.zero),
                "384 上限（8粒）状態で新規ドラッグ投入が許可されました。");
            Require(demo.beadMelting.LoadedBeadCount == WaxBeadMelting.MaximumBeads
                && demo.productState.FindLot(1).AmountGrams == lot1Before
                && demo.productState.FindLot(3).AmountGrams == lot3Before,
                "384 上限拒否後に粒数または在庫が変化しました。");

            // 上限状態でも既存粒の置き直しは可能で、在庫は不変。
            Vector2 adjusted = new(3f, 5f);
            Require(demo.TryPlayUiRepositionBead(0, adjusted),
                "384 上限（8粒）状態で既存粒の置き直しに失敗しました。");
            Vector2? origin0 = demo.beadMelting.BeadEmissionOrigin(0);
            Require(origin0.HasValue && Vector2.Distance(origin0.Value, adjusted) < 0.01f,
                $"384 上限状態の置き直し位置が不一致です: {origin0}");
            Require(demo.productState.FindLot(1).AmountGrams == lot1Before
                && demo.productState.FindLot(3).AmountGrams == lot3Before,
                "384 上限状態の置き直しで在庫が増減しました。");

            onJudgmentLine?.Invoke("PASS 384 上限（8粒）時の新規ドラッグ拒否と既存粒置き直し許可（在庫不変）");
        }

        private static void VerifyEmitReflectsRepositionedOrigins(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            Require(demo.ResetTrial(), "384 Emit検証前の ResetTrial に失敗しました。");
            Require(demo.TryPlayUiLoadLotOneBeadAt(1, new Vector2(-9f, 1f)),
                "384 Emit検証用の粒0投入に失敗しました。");
            Require(demo.TryPlayUiLoadLotOneBeadAt(2, new Vector2(9f, -1f)),
                "384 Emit検証用の粒1投入に失敗しました。");
            Require(demo.TryPlayUiRepositionBead(0, new Vector2(8f, 2f)),
                "384 Emit検証用の粒0置き直しに失敗しました。");
            Require(demo.TryPlayUiRepositionBead(1, new Vector2(-8f, -2f)),
                "384 Emit検証用の粒1置き直しに失敗しました。");

            float temp = demo.fluid.TemperatureLimit;
            int emitCount = Mathf.Min(demo.fluid.PortionsPerBead, 100);
            Matrix4x4 invSpoon = demo.fluid.SpoonToWorld.inverse;

            int start0 = demo.fluid.Count;
            Require(demo.meltingStage.Emit(0, 0, emitCount, temp, demo.beadMelting),
                "384 粒0の Emit に失敗しました。");
            int end0 = demo.fluid.Count;
            Require(demo.meltingStage.Emit(1, 0, emitCount, temp, demo.beadMelting),
                "384 粒1の Emit に失敗しました。");
            int end1 = demo.fluid.Count;
            Require(end0 > start0 && end1 > end0, "384 Emit された粒子数が不足しています。");

            Vector4[] positions = Positions(demo.fluid);
            float sumX0 = 0f;
            for (int i = start0; i < end0; i++)
                sumX0 += invSpoon.MultiplyPoint3x4(new Vector3(positions[i].x, positions[i].y, positions[i].z)).x;
            float meanX0 = sumX0 / (end0 - start0);

            float sumX1 = 0f;
            for (int i = end0; i < end1; i++)
                sumX1 += invSpoon.MultiplyPoint3x4(new Vector3(positions[i].x, positions[i].y, positions[i].z)).x;
            float meanX1 = sumX1 / (end1 - end0);

            Require(meanX0 > 0f && meanX1 < 0f && (meanX0 - meanX1) > 2f,
                $"384 Emit 後の粒子 X 重心に置き直し位置が反映されていません: meanX0={meanX0:F2}mm, meanX1={meanX1:F2}mm");

            onJudgmentLine?.Invoke(
                $"PASS 384 既存 Emit 配置計算へ置き直し位置が反映（meanX0={meanX0:F2}mm, meanX1={meanX1:F2}mm）");
        }

        private static void VerifyLegacyClickAndRealPlayOnly(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            Require(demo.ResetTrial(), "384 従来クリック検証前の ResetTrial に失敗しました。");

            // UI上へのカードドラッグキャンセル後も通常クリックが阻害されないこと。
            Vector2 uiPoint = GetLoadPanelCenterScreenPoint(demo);
            demo.BeginSpoonLoadingLotDrag(1, uiPoint);
            bool droppedOnUi = demo.EndSpoonLoadingLotDrag(1, uiPoint);
            Require(!droppedOnUi, "384 UI上ドロップキャンセルが false を返しませんでした。");

            decimal lot1Before = demo.productState.FindLot(1).AmountGrams;
            Require(demo.playCanvasUi.ClickLoadLotCard(1), "384 従来のカード1回押しに失敗しました。");
            Require(demo.beadMelting.LoadedBeadCount == 1
                && demo.productState.FindLot(1).AmountGrams == lot1Before - WaxBeadMelting.GramsPerBead
                && !demo.beadMelting.BeadEmissionOrigin(0).HasValue,
                "384 従来のボタン投入の挙動（1粒・-0.3g・定位置 origin=null）が変化しています。");

            // Melt 工程・F12 ON・お試しモードではドラッグ配置／置き直し不可。
            Require(demo.PlayUiProceedToMelt(), "384 Melt 工程へ進めませんでした。");
            Require(!demo.IsSpoonLoadingDragPlaceTarget
                && !demo.TryPlayUiLoadLotOneBeadAt(1, Vector2.zero)
                && !demo.TryPlayUiRepositionBead(0, new Vector2(5f, 0f)),
                "384 Melt 工程でドラッグ配置または置き直しが許可されています。");

            Require(demo.ResetTrial(), "384 F12検証前の ResetTrial に失敗しました。");
            demo.ToggleProductionImGui();
            Require(!demo.IsSpoonLoadingDragPlaceTarget
                && !demo.TryPlayUiLoadLotOneBeadAt(1, Vector2.zero),
                "384 F12 製作用 IMGUI 表示中にドラッグ配置が許可されています。");
            demo.ToggleProductionImGui();
            Require(demo.IsSpoonLoadingDragPlaceTarget, "384 F12 解除後にドラッグ配置が復帰しませんでした。");

            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            Require(!demo.IsSpoonLoadingDragPlaceTarget
                && !demo.TryPlayUiLoadLotOneBeadAt(1, Vector2.zero),
                "384 MeltingTrial でドラッグ配置が許可されています。");
            demo.SelectPlayMode(WaxPlayMode.PressTrial);
            Require(!demo.IsSpoonLoadingDragPlaceTarget
                && !demo.TryPlayUiLoadLotOneBeadAt(1, Vector2.zero),
                "384 PressTrial でドラッグ配置が許可されています。");

            onJudgmentLine?.Invoke("PASS 384 従来ボタン投入不変（定位置1粒・-0.3g）・Melt/F12/お試しモードでドラッグ抑止");
        }

        private static void VerifyTrialSceneDragPlaceExcluded(Action<string> onJudgmentLine)
        {
            Scene trialScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.TrialScenePath);
            try
            {
                Require(trialScene.IsValid() && trialScene.isLoaded,
                    $"384 試作シーンを開けませんでした: {WaxAtelierSceneChecks.TrialScenePath}");
                WaxFluidDemo trialDemo = FindDemoInScene(trialScene);
                Require(trialDemo != null, "384 試作シーンに WaxFluidDemo が見つかりません。");
                Require(trialDemo.IsTrialScene
                    && !WaxPlayCanvasUi.ShouldShowPlayCanvas(
                        WaxPlayMode.FirstPersonPlay, trialDemo.gameObject.scene.name, false, false),
                    "384 試作シーン（WaxFluidTrial）が実プレイUI対象になっています。");
                onJudgmentLine?.Invoke("PASS 384 試作シーン（WaxFluidTrial）はドラッグ配置の対象外");
            }
            finally
            {
                if (trialScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(trialScene);
            }
        }

        private static Vector2 GetLoadPanelCenterScreenPoint(WaxFluidDemo demo)
        {
            Canvas.ForceUpdateCanvases();
            GameObject panel = demo.playCanvasUi.GetStepPanel(WaxAtelierGuideState.LoadBeads);
            Require(panel != null, "384 投入パネルが見つかりません。");
            var rect = panel.GetComponent<RectTransform>();
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return new Vector2((corners[0].x + corners[2].x) * 0.5f, (corners[0].y + corners[2].y) * 0.5f);
        }

        private static void RequireCursorVisibleAndUnlocked(WaxFluidDemo demo, string context)
        {
            Require(!demo.firstPersonCursorLocked, $"{context}: firstPersonCursorLocked が true です。");
            Require(Cursor.visible, $"{context}: Cursor.visible が false です。");
            Require(Cursor.lockState == CursorLockMode.None,
                $"{context}: Cursor.lockState が {Cursor.lockState} です（期待: None）。");
        }
    }
}
#endif
