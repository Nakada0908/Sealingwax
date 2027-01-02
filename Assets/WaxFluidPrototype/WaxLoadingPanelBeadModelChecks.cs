#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GLTFast;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目388：投入パネル（実プレイ）のロットカードにマスター粒3Dモデル＋ロット色を表示する経路、
    // 形の一致、キャッシュ安定性、読み込み中／失敗時フォールバック、試作モード非影響を検証する。
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunLoadingPanelBeadModelChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("投入パネルの粒モデル表示初期化", 0f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "388 Compute Shader と GPU インスタンシングが必要です。");

            var shapes = new[] { "octagon", "sphere", "heart", "star", "sunflower", "duck", "paw" };
            var paletteIndices = new[] { 0, 1, 2, 3, 4, 6, 7, 3 }; // 末尾は octagon の別色（青）
            var expectedLots = new List<WaxLot>(shapes.Length + 1);
            for (int i = 0; i < shapes.Length + 1; i++)
            {
                string shapeId = shapes[i % shapes.Length];
                int beads = i == 0 ? 5 : 3;
                var totals = WaxColorTotals.FromUnits(
                    WaxParticleColor.PaletteUnits(paletteIndices[i]),
                    WaxBeadMelting.ParticlesPerBead * beads);
                expectedLots.Add(new WaxLot(
                    i + 1,
                    shapeId,
                    WaxBeadMelting.GramsPerBead * beads,
                    totals,
                    WaxKind.Tenacious,
                    WaxGlitterKind.None,
                    0,
                    false));
            }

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
                    NextLotId = expectedLots.Count + 1,
                    NextTransactionId = 1,
                };
                state.Lots.AddRange(expectedLots);
                save.Save(state);

                Scene atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                WaxFluidDemo demo = null;
                try
                {
                    Require(atelierScene.IsValid() && atelierScene.isLoaded,
                        $"388 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "388 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save);

                    Require(demo.ShouldShowPlayCanvas && demo.playCanvasUi != null && demo.playCanvasUi.IsVisible,
                        "388 実プレイ Canvas UI が表示状態になっていません。");
                    Require(demo.BeadThumbnailRenderer != null,
                        "388 WaxBeadThumbnailRenderer が初期化されていません。");

                    // 読み込み完了を待って再同期し、全ロットカードがマスター粒モデル経路を通ることを検証。
                    var loading = demo.meltingStage.BeadModels.Loading;
                    while (!loading.IsCompleted) yield return null;
                    demo.SyncPlayCanvasUi();

                    if (reportProgress?.Invoke("全7形＋同形別色のモデル表示と色差検証", 0.35f) == true)
                        yield break;

                    VerifyLoadCardModelsAndPixels(demo, expectedLots, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("キャッシュ安定性と既存操作不変の確認", 0.6f) == true)
                        yield break;

                    VerifyLoadCardCacheAndInteractions(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("試作モード非影響の確認", 0.78f) == true)
                        yield break;

                    VerifyTrialModeSkipsThumbnailRender(demo, onJudgmentLine);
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

                if (reportProgress?.Invoke("読み込み中・失敗時・レンダラー未指定のフォールバック検証", 0.9f) == true)
                    yield break;

                foreach (object step in VerifyLoadCardFallbacks(onJudgmentLine))
                    yield return step;
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void VerifyLoadCardModelsAndPixels(
            WaxFluidDemo demo,
            IReadOnlyList<WaxLot> expectedLots,
            Action<string> onJudgmentLine)
        {
            WaxPlayCanvasUi ui = demo.playCanvasUi;
            WaxBeadThumbnailRenderer renderer = demo.BeadThumbnailRenderer;
            Require(ui.VisibleLoadLotCardCount == expectedLots.Count,
                $"388 ロットカード数が一致しません: actual={ui.VisibleLoadLotCardCount}, expected={expectedLots.Count}");

            Color32[] octagonRedPixels = null;
            Color32[] octagonBluePixels = null;

            for (int i = 0; i < expectedLots.Count; i++)
            {
                WaxLot lot = expectedLots[i];
                var master = demo.meltingStage.BeadModels.Get(lot.ShapeId);
                Require(master.Mesh != null, $"388 {lot.ShapeId} のマスター粒メッシュが読み込めていません。");
                Require(ui.TryGetLoadLotCardVisual(
                        i,
                        out long lotId,
                        out string shapeId,
                        out bool usesModelPreview,
                        out Texture2D previewTexture,
                        out Mesh sourceMesh,
                        out Color appliedLinearColor,
                        out float appliedSmoothness,
                        out bool swatchFallbackVisible,
                        out _),
                    $"388 ロットカード {i} の表示情報を取得できませんでした。");

                Require(lotId == lot.LotId, $"388 カード {i} のロットID不一致: {lotId} != {lot.LotId}");
                Require(usesModelPreview && !swatchFallbackVisible,
                    $"388 カード {i}（{lot.ShapeId}）がモデル表示になっていません: model={usesModelPreview}, fallback={swatchFallbackVisible}");
                Require(shapeId == lot.ShapeId,
                    $"388 カード {i} の形IDが不一致です: actual={shapeId}, expected={lot.ShapeId}");
                Require(sourceMesh == master.Mesh,
                    $"388 カード {i}（{lot.ShapeId}）のメッシュがマスター粒506〜512と一致しません。");
                Color expectedLinear = lot.MeanColor;
                expectedLinear.a = 1f;
                Require(Vector4.Distance(appliedLinearColor, expectedLinear) < 0.001f,
                    $"388 カード {i}（{lot.ShapeId}）の適用色がロット平均色と一致しません。");
                Require(Mathf.Abs(appliedSmoothness - master.Smoothness) < 0.001f,
                    $"388 カード {i}（{lot.ShapeId}）のSmoothnessがマスター粒と一致しません。");

                Require(previewTexture != null
                        && previewTexture.width == WaxBeadThumbnailRenderer.ThumbnailResolution
                        && previewTexture.height == WaxBeadThumbnailRenderer.ThumbnailResolution,
                    $"388 カード {i} のサムネイル解像度が不正です。");

                Color32[] pixels = previewTexture.GetPixels32();
                int size = WaxBeadThumbnailRenderer.ThumbnailResolution;
                Require(pixels[0].a < 16
                        && pixels[size - 1].a < 16
                        && pixels[(size - 1) * size].a < 16
                        && pixels[size * size - 1].a < 16,
                    $"388 カード {i}（{lot.ShapeId}）のサムネイル四隅が透過していません。");

                int opaqueCount = 0;
                for (int p = 0; p < pixels.Length; p++)
                    if (pixels[p].a >= 128) opaqueCount++;
                float foregroundRatio = opaqueCount / (float)pixels.Length;
                Require(foregroundRatio > 0.05f && foregroundRatio < 0.90f,
                    $"388 カード {i}（{lot.ShapeId}）の前景占有率が異常です: {foregroundRatio:F3}");

                if (i == 0) octagonRedPixels = pixels;
                if (i == expectedLots.Count - 1) octagonBluePixels = pixels;
            }

            // 同形（octagon）でもロット色（赤 vs 青）で描画ピクセルが明確に異なること。
            Require(octagonRedPixels != null && octagonBluePixels != null,
                "388 同形別色の比較ピクセルが取得できませんでした。");
            double diffSum = 0d;
            int fgPixels = 0;
            for (int p = 0; p < octagonRedPixels.Length; p++)
            {
                if (octagonRedPixels[p].a < 128 || octagonBluePixels[p].a < 128) continue;
                diffSum += Math.Abs(octagonRedPixels[p].r - octagonBluePixels[p].r)
                    + Math.Abs(octagonRedPixels[p].g - octagonBluePixels[p].g)
                    + Math.Abs(octagonRedPixels[p].b - octagonBluePixels[p].b);
                fgPixels++;
            }
            double meanChannelDiff = fgPixels > 0 ? diffSum / (fgPixels * 3.0) : 0d;
            Require(meanChannelDiff > 25.0,
                $"388 同形別色（八角形 赤/青）のサムネイル色差が不足しています: {meanChannelDiff:F2}");
            Require(renderer.RenderCount == expectedLots.Count,
                $"388 初回描画回数がロット数と一致しません: render={renderer.RenderCount}, expected={expectedLots.Count}");

            onJudgmentLine?.Invoke(
                $"PASS 388 全7形＋同形別色の8カードでマスター粒506〜512・ロット色・Smoothness・透過サムネイル・色差({meanChannelDiff:F1})を確認");
        }

        private static void VerifyLoadCardCacheAndInteractions(
            WaxFluidDemo demo,
            Action<string> onJudgmentLine)
        {
            WaxPlayCanvasUi ui = demo.playCanvasUi;
            WaxBeadThumbnailRenderer renderer = demo.BeadThumbnailRenderer;

            int renderCountBefore = renderer.RenderCount;
            int hitCountBefore = renderer.CacheHitCount;
            var texturesBefore = new Texture2D[ui.VisibleLoadLotCardCount];
            for (int i = 0; i < texturesBefore.Length; i++)
            {
                Require(ui.TryGetLoadLotCardVisual(i, out _, out _, out _, out texturesBefore[i],
                    out _, out _, out _, out _, out _), $"388 キャッシュ前カード {i} の取得に失敗しました。");
            }

            // 再同期5回では再描画ゼロ・全件キャッシュヒット。
            for (int r = 0; r < 5; r++)
                demo.SyncPlayCanvasUi();

            Require(renderer.RenderCount == renderCountBefore,
                $"388 再同期5回で不要な再描画が発生しました: {renderCountBefore} -> {renderer.RenderCount}");
            Require(renderer.CacheHitCount >= hitCountBefore + texturesBefore.Length * 5,
                $"388 再同期5回でキャッシュヒット数が増えていません: {hitCountBefore} -> {renderer.CacheHitCount}");

            // ロット1から1粒投入しても表示テキストだけ更新され、テクスチャは同一インスタンスを再利用。
            Require(ui.ClickLoadLotCard(1), "388 ロット1カードの1粒投入に失敗しました。");
            Require(renderer.RenderCount == renderCountBefore,
                $"388 1粒投入後に不要な再描画が発生しました: {renderCountBefore} -> {renderer.RenderCount}");
            for (int i = 0; i < texturesBefore.Length; i++)
            {
                Require(ui.TryGetLoadLotCardVisual(i, out _, out _, out _, out Texture2D afterTex,
                    out _, out _, out _, out _, out _), $"388 投入後カード {i} の取得に失敗しました。");
                Require(ReferenceEquals(texturesBefore[i], afterTex),
                    $"388 カード {i} のサムネイルTexture2Dが再生成されています。");
            }

            Require(ui.TryGetLoadLotCard(0, out long lotId, out Button btn, out string remaining, out string detail)
                    && lotId == 1 && btn != null && btn.interactable
                    && remaining == "残り 4粒" && !string.IsNullOrWhiteSpace(detail),
                $"388 1粒投入後のカード表記が不正です: lotId={lotId}, rem='{remaining}', detail='{detail}'");
            Require(ui.LoadProceedToMeltButton != null && ui.LoadProceedToMeltButton.interactable,
                "388 1粒投入後に［溶かすへ進む］が有効になっていません。");

            onJudgmentLine?.Invoke("PASS 388 再同期5回・1粒投入で再描画0回＆Texture2D再利用、残り粒数・ボタン動作不変");
        }

        private static void VerifyTrialModeSkipsThumbnailRender(
            WaxFluidDemo demo,
            Action<string> onJudgmentLine)
        {
            WaxPlayCanvasUi ui = demo.playCanvasUi;
            WaxBeadThumbnailRenderer renderer = demo.BeadThumbnailRenderer;

            int renderCountBefore = renderer.RenderCount;
            // 試作モード（MeltingTrial）では Canvas UI が非表示になり、新色ロット追加後も描画されないこと。
            demo.SelectPlayMode(WaxPlayMode.MeltingTrial);
            var trialLot = new WaxLot(
                99,
                "heart",
                WaxBeadMelting.GramsPerBead * 2,
                WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(8), WaxBeadMelting.ParticlesPerBead * 2),
                WaxKind.Runny,
                WaxGlitterKind.None,
                0,
                false);
            demo.productState.Lots.Add(trialLot);
            demo.SyncPlayCanvasUi();

            Require(!ui.IsVisible, "388 試作モード（MeltingTrial）で実プレイ Canvas UI が表示されています。");
            Require(renderer.RenderCount == renderCountBefore,
                $"388 試作モード中にサムネイル描画が走りました: {renderCountBefore} -> {renderer.RenderCount}");

            // 実プレイ復帰時に新規ロット分1件だけ描画されること。
            demo.SelectPlayMode(WaxPlayMode.FirstPersonPlay);
            demo.SyncPlayCanvasUi();
            Require(ui.IsVisible, "388 実プレイ復帰後に Canvas UI が表示されていません。");
            Require(renderer.RenderCount == renderCountBefore + 1,
                $"388 実プレイ復帰時の新規サムネイル描画数が1ではありません: {renderCountBefore} -> {renderer.RenderCount}");

            onJudgmentLine?.Invoke("PASS 388 試作モード中は非表示・再描画0回、実プレイ復帰時に新規ロット1件のみ描画");
        }

        private static IEnumerable<object> VerifyLoadCardFallbacks(Action<string> onJudgmentLine)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "388 フォールバック検証用シェーダーが見つかりません。");

            var host = new GameObject("388 フォールバック検証") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var failure = new TaskCompletionSource<GltfImport>();
                var failingModels = new WaxBeadModels(_ => failure.Task);
                using var failingRenderer = new WaxBeadThumbnailRenderer(host.transform, lit, failingModels);
                using var uiWithFailure = new WaxPlayCanvasUi(host.transform, new WaxPlayUiActions(), failingRenderer);
                using var uiWithoutRenderer = new WaxPlayCanvasUi(host.transform, new WaxPlayUiActions(), null);

                Color linearColor = WaxParticleColor.Red;
                Color expectedSwatch = linearColor.gamma;
                expectedSwatch.a = 1f;
                var snapshot = new WaxPlayUiSnapshot
                {
                    ActiveState = WaxAtelierGuideState.LoadBeads,
                    WorkStep = WaxWorkStep.LoadBeads,
                    IsMeltingMode = true,
                    MaxBeadCount = WaxBeadMelting.MaximumBeads,
                    HasLoadableTrayLot = true,
                    CanLoadMoreBeads = true,
                    LoadableLots = new[]
                    {
                        new WaxPlayUiLoadLotItem(1, linearColor, "八角形", "ねばり", 5, WaxBeadMelting.GramsPerBead * 5, "octagon"),
                    },
                    LoadedBeadColors = Array.Empty<Color>(),
                };

                // 読み込み中（未完了）→ スウォッチへフォールバック。
                uiWithFailure.SetVisible(true);
                uiWithFailure.Sync(snapshot);
                Require(uiWithFailure.TryGetLoadLotCardVisual(
                        0, out _, out _, out bool usesModel, out Texture2D tex, out _, out _, out _,
                        out bool swatchVisible, out Color swatchColor)
                    && !usesModel && tex == null && swatchVisible
                    && Vector4.Distance(swatchColor, expectedSwatch) < 0.01f
                    && failingRenderer.RenderCount == 0,
                    "388 読み込み中フォールバック（スウォッチ表示）が機能していません。");

                // 読み込み失敗完了後もスウォッチへフォールバック。
                failure.SetResult(null);
                var pending = failingModels.Loading;
                while (!pending.IsCompleted) yield return null;

                uiWithFailure.Sync(snapshot);
                Require(uiWithFailure.TryGetLoadLotCardVisual(
                        0, out _, out _, out usesModel, out tex, out _, out _, out _,
                        out swatchVisible, out swatchColor)
                    && !usesModel && tex == null && swatchVisible
                    && Vector4.Distance(swatchColor, expectedSwatch) < 0.01f
                    && failingRenderer.RenderCount == 0,
                    "388 読み込み失敗後のフォールバック（スウォッチ表示）が機能していません。");

                // サムネイル生成器なしでもスウォッチへフォールバック。
                uiWithoutRenderer.SetVisible(true);
                uiWithoutRenderer.Sync(snapshot);
                Require(uiWithoutRenderer.TryGetLoadLotCardVisual(
                        0, out _, out _, out usesModel, out tex, out _, out _, out _,
                        out swatchVisible, out swatchColor)
                    && !usesModel && tex == null && swatchVisible
                    && Vector4.Distance(swatchColor, expectedSwatch) < 0.01f,
                    "388 サムネイル生成器未指定時のフォールバック（スウォッチ表示）が機能していません。");

                failingModels.Dispose();
                onJudgmentLine?.Invoke("PASS 388 読み込み中・読み込み失敗・生成器未指定の全ケースで色スウォッチへフォールバック");
            }
            finally
            {
                UnityEngine.Rendering.CoreUtils.Destroy(host);
            }
        }
    }
}
#endif
