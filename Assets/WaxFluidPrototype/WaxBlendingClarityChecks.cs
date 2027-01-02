#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目389：調合の分かりやすさ（予測色一致・状態表示と案内の追随・確定前結果と生成ロットの一致）の検証。
    internal static class WaxBlendingClarityChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("調合の予測色・状態案内・確定前結果一致の検証", 0f) == true)
                yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                CheckPredictedColorMatchesActualMix(save, onJudgmentLine);
                CheckStateDisplayAndGuideFollowSelection(save, onJudgmentLine);
                CheckPreConfirmSummaryMatchesCreatedLot(save, onJudgmentLine);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            yield return null;
        }

        private static void CheckPredictedColorMatchesActualMix(WaxProductSave save, Action<string> onJudgmentLine)
        {
            var state = new WaxProductState
            {
                MoneyYen = 2000,
                UnlockedColourIds = { "red", "gold" },
                OwnedMouldIds = { "heart" },
                Lots =
                {
                    new WaxLot(1, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    new WaxLot(2, "heart", 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 5000),
                        WaxKind.GlueGun, WaxGlitterKind.Gold, 120, true),
                    new WaxLot(3, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(3), 5000),
                        WaxKind.Runny, WaxGlitterKind.Silver, 60, false),
                },
                NextLotId = 4,
                NextTransactionId = 1,
            };
            var transactions = new WaxProductTransactions(state, save);
            var session = new WaxBlendingSession();
            Require(session.TryEnter(state), "389 調合モードに入れませんでした。");

            // 色域内の混合（赤・金：解放済み）
            Require(session.TrySelectLot(state, 1, 0.7m), "389 ロット#1の部分選択に失敗しました。");
            Require(session.TrySelectLot(state, 2, 1.5m), "389 ロット#2の全量選択に失敗しました。");
            Require(session.TrySetShape(state, "heart"), "389 ハート形状の選択に失敗しました。");

            string beforeSnapshot = WaxProductSave.Snapshot(state);
            var inputs = new List<WaxBlendInput>
            {
                new() { LotId = 1, Grams = 0.7m },
                new() { LotId = 2, Grams = 1.5m },
            };
            Require(WaxBlending.TryPreviewBlend(state, inputs, "heart", out WaxBlendPreview directPreview)
                && directPreview != null,
                "389 WaxBlending.TryPreviewBlend が失敗しました。");
            Require(session.TryBuildManualBlendPreview(state, out WaxBlendingResultPreview uiPreview)
                && uiPreview != null,
                "389 WaxBlendingSession.TryBuildManualBlendPreview が失敗しました。");
            Require(WaxProductSave.Snapshot(state) == beforeSnapshot,
                "389 予測処理が WaxProductState を変更しました。");
            Require(!uiPreview.IsOutOfGamut,
                "389 解放済みの赤＋金の混合が色域外と誤判定されました。");
            Require(directPreview.PredictedColor.Equals(uiPreview.PredictedColor)
                && directPreview.ColourTotals == uiPreview.Blend.ColourTotals
                && directPreview.TotalGrams == uiPreview.TotalGrams,
                "389 直接予測とセッション予測が一致しません。");

            // 目標色の色域内外判定（青は未解放なので色域外・特注色扱い）
            Require(session.TrySetTargetColor(WaxParticleColor.Blue)
                && session.TryEvaluateTargetColorStatus(state, out WaxBlendingTargetColorStatus outStatus)
                && outStatus.IsOutOfGamut
                && outStatus.GamutLabel.Contains("特注色"),
                "389 未解放の青が目標色で色域外（特注色）として判定されませんでした。");
            Require(session.TrySetTargetColor(WaxParticleColor.Red)
                && session.TryEvaluateTargetColorStatus(state, out WaxBlendingTargetColorStatus inStatus)
                && !inStatus.IsOutOfGamut,
                "389 解放済みの赤が目標色で色域内として判定されませんでした。");

            // 実際の混合結果と予測結果が完全一致することを確認
            Require(session.TryExecuteManualBlend(state, transactions, out long resultLotId),
                "389 調合実行に失敗しました。");
            WaxLot created = state.FindLot(resultLotId);
            Require(created != null
                && created.AmountGrams == directPreview.TotalGrams
                && created.ColourTotals == directPreview.ColourTotals
                && created.MeanColor.Equals(directPreview.PredictedColor)
                && created.ShapeId == directPreview.ShapeId
                && created.GlitterKind == directPreview.GlitterKind
                && created.GlitterUnits == directPreview.GlitterUnits
                && created.IsReuse == directPreview.IsReuse,
                "389 予測結果と実際の生成ロット（色・量・形・ラメ・再利用）が一致しません。");
            Require(created.MeanColor.Equals(uiPreview.PredictedColor),
                "389 UI予測色と実際の生成ロットの MeanColor が一致しません。");

            // 未解放色（青）を含む混合が色域外（特注色扱い）と判定されること
            Require(session.TrySelectLot(state, 3, 1.5m), "389 ロット#3の選択に失敗しました。");
            Require(session.TryBuildManualBlendPreview(state, out WaxBlendingResultPreview bluePreview)
                && bluePreview.IsOutOfGamut
                && bluePreview.GamutLabel.Contains("色域外")
                && bluePreview.GamutLabel.Contains("特注色")
                && bluePreview.ConfirmResultLine.Contains("色域外"),
                "389 未解放色を含む予測が色域外（特注色扱い）として表示されませんでした。");

            onJudgmentLine?.Invoke("PASS 389 予測色が既存の混合計算・実生成ロットと完全一致し、色域内／色域外（特注色）を判定");
        }

        private static void CheckStateDisplayAndGuideFollowSelection(WaxProductSave save, Action<string> onJudgmentLine)
        {
            var emptyState = new WaxProductState
            {
                MoneyYen = 1000,
                UnlockedColourIds = { "red", "gold" },
                NextLotId = 1,
                NextTransactionId = 1,
            };
            var session = new WaxBlendingSession();
            Require(session.TryEnter(emptyState), "389 空在庫で調合モードに入れませんでした。");
            string emptyGuide = session.FormatNextAction(emptyState);
            Require(emptyGuide.Contains("ありません") && !session.CanUndoLastSelection,
                $"389 空在庫の案内文が不正です: {emptyGuide}");

            var state = new WaxProductState
            {
                MoneyYen = 1000,
                UnlockedColourIds = { "red", "gold" },
                Lots =
                {
                    new WaxLot(1, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    new WaxLot(2, "heart", 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 5000),
                        WaxKind.GlueGun, WaxGlitterKind.Gold, 100, true),
                },
                NextLotId = 3,
                NextTransactionId = 1,
            };
            var materials = new List<WaxBlendingMaterialItem>();

            // 在庫あり・未選択（項目342/366と一致）
            string unselectedGuide = session.FormatNextAction(state);
            Require(unselectedGuide == WaxOperationGuide.FormatAtelierNextAction(WaxAtelierGuideState.Blending),
                $"389 未選択時の案内文が項目342のBlending案内と一致しません: {unselectedGuide}");
            session.CopySelectedMaterials(state, materials);
            Require(materials.Count == 0 && session.SelectedTotalGrams == 0m
                && WaxBlendingPresentation.FormatSelectedStateHeader(session.SelectedLotCount, session.SelectedTotalGrams).Contains("なし")
                && WaxBlendingPresentation.FormatSelectedStateHeader(session.SelectedLotCount, session.SelectedTotalGrams).Contains("0g"),
                "389 未選択時の状態表示が不正です。");

            // 1件選択
            Require(session.ToggleLot(state, 1), "389 ロット#1の選択に失敗しました。");
            session.CopySelectedMaterials(state, materials);
            Require(materials.Count == 1 && session.SelectedTotalGrams == WaxBeadMelting.GramsPerBead
                && session.CanUndoLastSelection,
                "389 1件選択後の状態または取り消し可否が不正です。");
            string redLine = materials[0].FormatLine();
            Require(redLine.Contains("赤") && redLine.Contains("八角形")
                && redLine.Contains("粘り強い蝋") && redLine.Contains("0.3g"),
                $"389 1件目の材料一覧表記に色・形・種類・グラム数が不足しています: {redLine}");
            string selectedGuide = session.FormatNextAction(state);
            Require(selectedGuide.Contains("確定できます")
                && selectedGuide.Contains(WaxOperationGuide.ExecuteBlendButtonLabel)
                && selectedGuide.Contains(WaxOperationGuide.UndoLastBlendButtonLabel)
                && selectedGuide.Contains(WaxOperationGuide.ClearBlendButtonLabel),
                $"389 選択あり時の案内文が不正です: {selectedGuide}");

            // 2件選択
            Require(session.TrySelectFullLot(state, 2), "389 ロット#2の全量選択に失敗しました。");
            session.CopySelectedMaterials(state, materials);
            Require(materials.Count == 2 && session.SelectedTotalGrams == 1.8m,
                "389 2件選択後の件数または合計グラム数が不正です。");
            string goldLine = materials[1].FormatLine();
            Require(goldLine.Contains("金") && goldLine.Contains("ハート")
                && goldLine.Contains("透明グルースティック") && goldLine.Contains("1.5g")
                && goldLine.Contains("ラメ") && goldLine.Contains("再利用"),
                $"389 2件目の材料一覧表記が不正です: {goldLine}");

            // 1つ戻す
            Require(session.TryUndoLastSelection(out long removedId) && removedId == 2,
                "389 1つ戻すで直前のロット#2が取り消されませんでした。");
            session.CopySelectedMaterials(state, materials);
            Require(materials.Count == 1 && materials[0].LotId == 1
                && session.SelectedTotalGrams == WaxBeadMelting.GramsPerBead
                && session.CanUndoLastSelection,
                "389 1つ戻す後の材料一覧または合計グラム数が不正です。");

            // 全部戻す
            session.ClearSelection();
            session.CopySelectedMaterials(state, materials);
            Require(materials.Count == 0 && session.SelectedTotalGrams == 0m
                && !session.CanUndoLastSelection
                && session.FormatNextAction(state) == WaxOperationGuide.FormatAtelierNextAction(WaxAtelierGuideState.Blending),
                "389 全部戻す後に空状態・未選択案内に戻りませんでした。");

            onJudgmentLine?.Invoke("PASS 389 状態一覧（色・形・種類・g・合計g）・一行案内・1つ戻す／全部戻すが選択状態に追随");
        }

        private static void CheckPreConfirmSummaryMatchesCreatedLot(WaxProductSave save, Action<string> onJudgmentLine)
        {
            var state = new WaxProductState
            {
                MoneyYen = 1000,
                UnlockedColourIds = { "red", "gold" },
                OwnedMouldIds = { "heart" },
                Lots =
                {
                    new WaxLot(1, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    new WaxLot(2, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 5000),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                },
                NextLotId = 3,
                NextTransactionId = 1,
            };
            var transactions = new WaxProductTransactions(state, save);
            var session = new WaxBlendingSession();
            Require(session.TryEnter(state), "389 調合モードに入れませんでした。");
            Require(session.TrySelectLot(state, 1, 0.9m), "389 ロット#1の選択に失敗しました。");
            Require(session.TrySelectLot(state, 2, 1.2m), "389 ロット#2の選択に失敗しました。");
            Require(session.TrySetShape(state, "heart"), "389 ハート形状の選択に失敗しました。");

            Require(session.TryBuildManualBlendPreview(state, out WaxBlendingResultPreview preConfirm)
                && preConfirm != null,
                "389 確定前の結果表示を構築できませんでした。");
            Require(preConfirm.ConfirmResultLine.Contains("2.1g")
                && preConfirm.ConfirmResultLine.Contains(preConfirm.ColorName)
                && preConfirm.ConfirmResultLine.Contains("ハート"),
                $"389 確定前結果文言に必要な情報が不足しています: {preConfirm.ConfirmResultLine}");

            Require(session.TryExecuteManualBlend(state, transactions, out long createdLotId),
                "389 確定実行に失敗しました。");
            WaxLot created = state.FindLot(createdLotId);
            Require(created != null, "389 生成ロットが見つかりません。");
            string createdColorName = WaxBlendingPresentation.DescribeColorName(created.MeanColor);
            string createdShapeLabel = WaxBlendingPresentation.FormatMouldName(created.ShapeId);
            Require(preConfirm.TotalGrams == created.AmountGrams
                && preConfirm.PredictedColor.Equals(created.MeanColor)
                && preConfirm.ColorName == createdColorName
                && preConfirm.ShapeLabel == createdShapeLabel
                && preConfirm.HexCode == WaxBlendingSession.FormatHex(created.MeanColor),
                "389 確定前の結果表示（色名・Hex・グラム・形状・予測色）が実生成ロットと一致しません。");

            Require(session.SelectedLotCount == 0
                && !session.CanUndoLastSelection
                && !session.TryBuildManualBlendPreview(state, out _)
                && session.FormatNextAction(state) == WaxOperationGuide.FormatAtelierNextAction(WaxAtelierGuideState.Blending),
                "389 確定後に選択・取り消し・予測・案内が未選択状態へリセットされませんでした。");

            onJudgmentLine?.Invoke("PASS 389 確定前の結果表示（色・色名・Hex・グラム・形）が実生成ロットと一致し、確定後に空状態へ復帰");
        }
    }
}
#endif
