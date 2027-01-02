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
    // 項目386：八角形デフォルトの統一と、粒の表示サイズ拡大（WaxBalanceConfig一元化・物理不変）の検証。
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunOctagonDefaultAndBeadSizeChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("八角形デフォルト統一と物理量不変の確認", 0f) == true) yield break;

            CheckPhysicsInvariants();
            CheckOctagonDefaultsAndNormalization(onJudgmentLine);
            CheckBalanceConfigDefaults(onJudgmentLine);
            yield return null;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "386 Compute Shader と GPU インスタンシングが必要です。");

            if (reportProgress?.Invoke("粒表示スケールの一元参照と全スプーン収まり確認", 0.3f) == true) yield break;

            CursorLockMode savedLock = Cursor.lockState;
            bool savedVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            Scene scene = default;
            WaxFluidDemo demo = null;
            try
            {
                scene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                Require(scene.IsValid() && scene.isLoaded,
                    $"386 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                demo = FindDemoInScene(scene);
                Require(demo != null, "386 Atelier に WaxFluidDemo が見つかりません。");

                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(new WaxProductSave(Path.Combine(tempDir, WaxProductSave.FileName)),
                    initializeNewGame: true);

                CheckRuntimeOctagonDefaults(demo, onJudgmentLine);
                yield return null;

                CheckUnifiedVisualScaleAndOverride(demo, onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("全7スプーン×8粒の収まり確認", 0.7f) == true) yield break;
                CheckAllSpoonsContainScaledEightBeads(demo, onJudgmentLine);
            }
            finally
            {
                if (demo != null)
                {
                    demo.SetFirstPersonCursorLock(false);
                    demo.ReleaseResources();
                }
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                Cursor.lockState = savedLock;
                Cursor.visible = savedVisible;
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static void CheckPhysicsInvariants()
        {
            Require(WaxBeadMelting.ParticlesPerBead == 1000,
                $"386 ParticlesPerBead が変わっています（{WaxBeadMelting.ParticlesPerBead}）。");
            Require(WaxBeadMelting.FineParticlesPerBead == 3375,
                $"386 FineParticlesPerBead が変わっています（{WaxBeadMelting.FineParticlesPerBead}）。");
            Require(WaxBeadMelting.BeadsPerBatch == 5,
                $"386 BeadsPerBatch が変わっています（{WaxBeadMelting.BeadsPerBatch}）。");
            Require(WaxBeadMelting.MaximumBeads == 8,
                $"386 MaximumBeads が変わっています（{WaxBeadMelting.MaximumBeads}）。");
            Require(WaxBeadMelting.GramsPerBead == 0.3m,
                $"386 GramsPerBead が変わっています（{WaxBeadMelting.GramsPerBead}）。");
            Require(WaxBeadMelting.GramsPerParticle == 0.0003m,
                $"386 GramsPerParticle が変わっています（{WaxBeadMelting.GramsPerParticle}）。");
            Require(Mathf.Approximately(WaxMeltingStage.BeadBaseDiameterMm, 9.6f),
                $"386 BeadBaseDiameterMm が変わっています（{WaxMeltingStage.BeadBaseDiameterMm:F3}）。");
            Require(Mathf.Approximately(WaxFluidSimulation.Spacing, 0.75f),
                $"386 Spacing が変わっています（{WaxFluidSimulation.Spacing:F3}）。");
            Require(Mathf.Approximately(WaxMouldCavity.DiameterMm, 9.0f),
                $"386 WaxMouldCavity.DiameterMm が変わっています（{WaxMouldCavity.DiameterMm:F3}）。");
        }

        private static void CheckOctagonDefaultsAndNormalization(Action<string> onJudgmentLine)
        {
            const string octagon = "octagon";
            Require(WaxShopCatalog.ShapeId == octagon,
                $"386 WaxShopCatalog.ShapeId が八角形ではありません: {WaxShopCatalog.ShapeId}");
            Require(WaxShopCatalog.AllMoulds[0].MouldId == octagon && WaxShopCatalog.AllMoulds[0].IsDefaultOwned,
                "386 モールド一覧の先頭・初期所持が八角形ではありません。");
            Require(WaxShopCatalog.NormalizeShapeId(null) == octagon
                && WaxShopCatalog.NormalizeShapeId(string.Empty) == octagon
                && WaxShopCatalog.NormalizeShapeId("unknown") == octagon
                && WaxShopCatalog.NormalizeShapeId("bead") == octagon
                && WaxShopCatalog.NormalizeShapeId("heart") == "heart"
                && WaxShopCatalog.NormalizeShapeId("sphere") == "sphere",
                "386 WaxShopCatalog.NormalizeShapeId の正規化が不正です。");

            var session = new WaxMouldCastSession();
            Require(session.ShapeId == octagon,
                $"386 WaxMouldCastSession の初期 ShapeId が八角形ではありません: {session.ShapeId}");
            var offer = new WaxRandomShopOffer();
            Require(offer.ShapeId == octagon,
                $"386 WaxRandomShopOffer の初期 ShapeId が八角形ではありません: {offer.ShapeId}");
            var blending = new WaxBlendingSession();
            Require(blending.SelectedShapeId == octagon,
                $"386 WaxBlendingSession の初期 SelectedShapeId が八角形ではありません: {blending.SelectedShapeId}");
            blending.ResetUiState();
            Require(blending.SelectedShapeId == octagon,
                $"386 WaxBlendingSession.ResetUiState 後の形が八角形ではありません: {blending.SelectedShapeId}");
            Require(WaxMouldPlateDisplay.DefaultShapeId == octagon,
                $"386 WaxMouldPlateDisplay.DefaultShapeId が八角形ではありません: {WaxMouldPlateDisplay.DefaultShapeId}");

            Require(WaxMouldCavity.Create(null).ShapeId == octagon
                && WaxMouldCavity.Create(string.Empty).ShapeId == octagon
                && WaxMouldCavity.Create("unknown").ShapeId == octagon,
                "386 WaxMouldCavity の既定／未知形状が八角形になりません。");
            Require(MouldName(null) == "八角形"
                && MouldName(string.Empty) == "八角形"
                && MouldName(octagon) == "八角形",
                "386 MouldName の既定表示名が八角形ではありません。");

            var batch = new WaxBeadMelting();
            Require(batch.ShapeIdForBead(0) == octagon,
                $"386 WaxBeadMelting.ShapeIdForBead の既定値が八角形ではありません: {batch.ShapeIdForBead(0)}");
            batch.AddBatch(shapeIds: new[] { "unknown", null, string.Empty, "heart", "bead" });
            Require(batch.ShapeIdForBead(0) == octagon
                && batch.ShapeIdForBead(1) == octagon
                && batch.ShapeIdForBead(2) == octagon
                && batch.ShapeIdForBead(3) == "heart"
                && batch.ShapeIdForBead(4) == octagon,
                "386 WaxBeadMelting.ShapeIdForBead の未知／空形状正規化が不正です。");

            string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var save = new WaxProductSave(Path.Combine(dir, WaxProductSave.FileName));
                var state = new WaxProductState();
                var tx = new WaxProductTransactions(state, save);
                Require(state.TryInitializeNewGame(tx), "386 新規ゲーム初期化に失敗しました。");
                Require(state.Lots.Count > 0, "386 初期付与ロットがありません。");
                for (int i = 0; i < state.Lots.Count; i++)
                {
                    Require(state.Lots[i].ShapeId == octagon,
                        $"386 初期付与ロット #{state.Lots[i].LotId} の形が八角形ではありません: {state.Lots[i].ShapeId}");
                }

                state.Lots.Clear();
                state.MoneyYen = 100;
                Require(WaxFreeRefill.TryRefill(state, tx, state.NextTransactionId++, "red"),
                    "386 無料補充に失敗しました。");
                Require(state.Lots.Count == 1 && state.Lots[0].ShapeId == octagon,
                    "386 無料補充ロットの形が八角形ではありません。");

                state.Lots.Clear();
                state.MoneyYen = 10_000;
                Require(WaxShopPurchase.TryBuyColour(state, tx, state.NextTransactionId++, "red", 1),
                    "386 棚買いに失敗しました。");
                Require(WaxShopPurchase.TryOrderWax(state, tx, "gold", WaxKind.Tenacious, 1),
                    "386 注文買いに失敗しました。");
                Require(WaxCustomColourPurchase.TryBuyCustomColour(state, tx, state.NextTransactionId++, Color.cyan, 2),
                    "386 特注色購入に失敗しました。");
                for (int i = 0; i < state.Lots.Count; i++)
                {
                    Require(state.Lots[i].ShapeId == octagon,
                        $"386 購入ロット #{state.Lots[i].LotId} の形が八角形ではありません: {state.Lots[i].ShapeId}");
                }

                var piece = new WaxFinishedPiece
                {
                    PieceId = state.NextPieceId++,
                    HeadId = "rose",
                    SizeMm = 25f,
                    ColourTotals = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.ParticlesPerBead),
                    ParticleCount = WaxBeadMelting.ParticlesPerBead,
                    PortionsPerBead = WaxBeadMelting.ParticlesPerBead,
                    KindRatios = new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 1m },
                    Location = WaxPieceLocation.Hand,
                };
                state.FinishedPieces.Add(piece);
                Require(WaxPieceReuse.TryMeltBackPiece(state, tx, state.NextTransactionId++, piece.PieceId, out long reuseId),
                    "386 溶かし戻しに失敗しました。");
                Require(state.FindLot(reuseId)?.ShapeId == octagon,
                    "386 溶かし戻しロットの形が八角形ではありません。");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }

            onJudgmentLine?.Invoke("PASS 386 全対象箇所の初期形・未知形状正規化が八角形（octagon）");
        }

        private static void CheckBalanceConfigDefaults(Action<string> onJudgmentLine)
        {
            WaxBalanceConfig defaults = ScriptableObject.CreateInstance<WaxBalanceConfig>();
            try
            {
                Require(Mathf.Approximately(defaults.BeadVisualWidthMultiplier, 1.25f)
                    && Mathf.Approximately(defaults.BeadVisualThicknessMultiplier, 1.60f),
                    $"386 WaxBalanceConfig の粒表示倍率初期値が不正です: W={defaults.BeadVisualWidthMultiplier}, T={defaults.BeadVisualThicknessMultiplier}");
                string[] shapes = { "octagon", "sphere", "heart", "star", "sunflower", "duck", "paw" };
                foreach (string s in shapes)
                {
                    Require(Mathf.Approximately(defaults.BeadShapeVisualScale(s), 1f),
                        $"386 形別倍率 {s} の初期値が 1.0 ではありません。");
                }
                Vector3 baseScale = Vector3.one * WaxMeltingStage.BeadBaseDiameterMm;
                Vector3 resolved = defaults.ResolveBeadVisualScale(baseScale, WaxShopCatalog.ShapeId);
                Vector3 oldScale = WaxBeadShapeMeshes.ApplyVisualScale(baseScale);
                float volumeRatio = (resolved.x * resolved.y * resolved.z) / (oldScale.x * oldScale.y * oldScale.z);
                Require(Mathf.Abs(volumeRatio - 2.5f) < 1e-3f,
                    $"386 拡大後の体積倍率が 2.50 倍ではありません（{volumeRatio:F4}）。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(defaults);
            }

            WaxBalanceConfig live = WaxBalance.Current;
            Require(live != null
                && Mathf.Approximately(live.BeadVisualWidthMultiplier, 1.25f)
                && Mathf.Approximately(live.BeadVisualThicknessMultiplier, 1.60f),
                $"386 WaxBalance.Current の粒表示倍率がアセット初期値と一致しません: W={live?.BeadVisualWidthMultiplier}, T={live?.BeadVisualThicknessMultiplier}");
            onJudgmentLine?.Invoke("PASS 386 WaxBalanceConfig に粒表示サイズ倍率を集約（幅1.25・厚み1.60・体積2.50倍・全7形別1.0）");
        }

        private static void CheckRuntimeOctagonDefaults(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            Require(demo.SelectedMouldId == WaxShopCatalog.ShapeId,
                $"386 起動直後の SelectedMouldId が八角形ではありません: {demo.SelectedMouldId}");
            demo.SelectMould("unknown");
            Require(demo.SelectedMouldId == WaxShopCatalog.ShapeId,
                $"386 SelectMould(\"unknown\") が八角形に正規化されません: {demo.SelectedMouldId}");

            var plateDisplay = demo.workbenchStage.MouldPlate;
            Require(plateDisplay.RequestedShapeId == WaxShopCatalog.ShapeId,
                $"386 起動直後の型プレート要求形が八角形ではありません: {plateDisplay.RequestedShapeId}");
            plateDisplay.Select("unknown");
            Require(plateDisplay.RequestedShapeId == WaxShopCatalog.ShapeId,
                $"386 MouldPlateDisplay.Select(\"unknown\") が八角形に正規化されません: {plateDisplay.RequestedShapeId}");
            plateDisplay.Select(null);
            Require(plateDisplay.RequestedShapeId == null,
                "386 MouldPlateDisplay.Select(null) の非表示契約が壊れています。");
            plateDisplay.Select(WaxShopCatalog.ShapeId);

            for (int i = 0; i < WaxBeadMelting.MaximumBeads; i++)
            {
                Mesh initialMesh = demo.meltingStage.BeadMesh(i);
                Require(initialMesh != null && initialMesh.name == WaxShopCatalog.ShapeId,
                    $"386 実スプーン粒 {i} の初期メッシュが八角形ではありません: {initialMesh?.name}");
            }
            using var beadModels = new WaxBeadModels();
            Require(beadModels.Get(null).Mesh == null && beadModels.Get("unknown").Mesh == null,
                "386 WaxBeadModels.Get の未ロード判定が不正です。");
            Require(demo.meltingStage.ResolveBeadMeshForShape("unknown", out _)?.name == WaxShopCatalog.ShapeId,
                "386 ResolveBeadMeshForShape(\"unknown\") が八角形メッシュを返しません。");
            onJudgmentLine?.Invoke("PASS 386 実行時の型選択・プレート・実スプーン初期メッシュが八角形");
        }

        private static void CheckUnifiedVisualScaleAndOverride(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            Require(overlay != null && overlay.IsVisible, "386 投入拡大表示が有効ではありません。");

            // ハートロットを検証用に1件追加して、共通倍率・形別倍率の両方の連動を確認する。
            var heartLot = new WaxLot(demo.productState.NextLotId++, "heart", WaxBeadMelting.GramsPerBead * 2,
                WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead * 2),
                WaxKind.Tenacious, WaxGlitterKind.None, 0, false);
            demo.productState.Lots.Add(heartLot);

            // 1粒目：八角形（初期ロット1）、2粒目：ハート
            Require(demo.playCanvasUi.ClickLoadLotCard(1), "386 八角形1粒目の投入に失敗しました。");
            Require(demo.playCanvasUi.ClickLoadLotCard(heartLot.LotId), "386 ハート1粒目の投入に失敗しました。");
            for (int i = 0; i < 360; i++)
                demo.meltingStage.StepBeadDrop(demo.beadMelting, WaxFluidSimulation.StepSeconds);
            demo.meltingStage.Update(true, demo.beadMelting);
            demo.SyncSpoonLoadingOverlay();

            Vector3 baseScale = Vector3.one * WaxMeltingStage.BeadBaseDiameterMm;
            Vector3 expectedDefault = WaxBalance.Current.ResolveBeadVisualScale(baseScale, WaxShopCatalog.ShapeId);
            Require(Vector3.Distance(demo.meltingStage.BeadTransform(0).localScale, expectedDefault) < 1e-4f
                && Vector3.Distance(overlay.DisplayedBeadTransform(0).localScale, expectedDefault) < 1e-4f,
                "386 実スプーン／拡大表示の粒スケールが WaxBalance.Current と一致しません。");

            Mesh previewMesh = demo.meltingStage.ResolveBeadMeshForShape("heart", out float smoothness);
            overlay.SetDragPreview(true, Vector2.zero, previewMesh, Color.yellow, smoothness, "heart");
            Require(overlay.DragPreviewTransform != null
                && Vector3.Distance(overlay.DragPreviewTransform.localScale, expectedDefault) < 1e-4f,
                "386 ドラッグプレビューの粒スケールが WaxBalance.Current と一致しません。");

            int portionsBefore = demo.beadMelting.RemainingPortions;
            decimal gramsBefore = demo.beadMelting.InputGrams;

            WaxBalanceConfig overrideCfg = ScriptableObject.CreateInstance<WaxBalanceConfig>();
            try
            {
                overrideCfg.BeadVisualWidthMultiplier = 1.40f;
                overrideCfg.BeadVisualThicknessMultiplier = 1.80f;
                overrideCfg.BeadShapeVisualScaleHeart = 1.15f;
                using (WaxBalance.OverrideForChecks(overrideCfg))
                {
                    demo.meltingStage.Update(true, demo.beadMelting);
                    demo.SyncSpoonLoadingOverlay();
                    overlay.SetDragPreview(true, Vector2.zero, previewMesh, Color.yellow, smoothness, "heart");

                    Vector3 expectedOctagon = overrideCfg.ResolveBeadVisualScale(baseScale, WaxShopCatalog.ShapeId);
                    Vector3 expectedHeart = overrideCfg.ResolveBeadVisualScale(baseScale, "heart");

                    Require(Vector3.Distance(demo.meltingStage.BeadTransform(0).localScale, expectedOctagon) < 1e-4f
                        && Vector3.Distance(overlay.DisplayedBeadTransform(0).localScale, expectedOctagon) < 1e-4f,
                        "386 共通倍率変更時に八角形の表示スケールが追従していません。");
                    Require(Vector3.Distance(demo.meltingStage.BeadTransform(1).localScale, expectedHeart) < 1e-4f
                        && Vector3.Distance(overlay.DisplayedBeadTransform(1).localScale, expectedHeart) < 1e-4f
                        && Vector3.Distance(overlay.DragPreviewTransform.localScale, expectedHeart) < 1e-4f,
                        "386 形別倍率変更時にハートの全表示箇所（実スプーン／拡大表示／プレビュー）が追従していません。");

                    Require(demo.beadMelting.RemainingPortions == portionsBefore
                        && demo.beadMelting.InputGrams == gramsBefore,
                        "386 表示スケール変更で物理量（粒子数・質量）が変化しました。");
                }
            }
            finally
            {
                overlay.SetDragPreview(false, Vector2.zero, null, Color.white);
                UnityEngine.Object.DestroyImmediate(overrideCfg);
            }

            demo.meltingStage.Update(true, demo.beadMelting);
            demo.SyncSpoonLoadingOverlay();
            onJudgmentLine?.Invoke("PASS 386 実スプーン／拡大表示／プレビューが WaxBalance.Current を一元参照し、倍率変更に連動（物理量不変）");
        }

        private static void CheckAllSpoonsContainScaledEightBeads(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            WaxSpoonLoadingOverlay overlay = demo.SpoonLoadingOverlay;
            while (demo.beadMelting.LoadedBeadCount < WaxBeadMelting.MaximumBeads)
            {
                long lotId = demo.beadMelting.LoadedBeadCount < 5 ? 1 : 2;
                Require(demo.playCanvasUi.ClickLoadLotCard(lotId),
                    $"386 {demo.beadMelting.LoadedBeadCount + 1}粒目の投入に失敗しました。");
            }
            for (int i = 0; i < 360; i++)
                demo.meltingStage.StepBeadDrop(demo.beadMelting, WaxFluidSimulation.StepSeconds);

            foreach (var spoon in WaxSpoonModelCatalog.All)
            {
                demo.productState.EquippedSpoonId = spoon.Id;
                demo.meltingStage.ApplySpoonModel(spoon);
                demo.meltingStage.Update(true, demo.beadMelting);
                demo.SyncSpoonLoadingOverlay();
                Require(overlay.DisplayedBeadCount == WaxBeadMelting.MaximumBeads,
                    $"386 {spoon.Id} の拡大表示粒数が 8 ではありません。");

                float minimum = float.PositiveInfinity;
                for (int i = 0; i < overlay.DisplayedBeadCount; i++)
                {
                    Transform bead = overlay.DisplayedBeadTransform(i);
                    float gap = float.PositiveInfinity;
                    foreach (Vector3 vertex in overlay.DisplayedBeadMesh(i).vertices)
                    {
                        Vector3 point = bead.localPosition + bead.localRotation * Vector3.Scale(vertex, bead.localScale);
                        float floor = demo.meltingStage.BowlSurface.TopAt(point.x, point.z);
                        Require(float.IsFinite(floor), $"386 {spoon.Id} 粒{i + 1}が拡大スプーンのボウル外にはみ出しています。");
                        gap = Mathf.Min(gap, point.y - floor);
                    }
                    Require(gap >= -0.001f && gap < 1f,
                        $"386 {spoon.Id} 粒{i + 1}の内面からの距離が範囲外です（{gap:F3} mm）。");
                    minimum = Mathf.Min(minimum, gap);
                }
                onJudgmentLine?.Invoke($"PASS 386 {spoon.Id} 拡大後8粒がボウル内に収まる（最小間隔 {minimum:F3} mm）");
            }
        }
    }
}
#endif
