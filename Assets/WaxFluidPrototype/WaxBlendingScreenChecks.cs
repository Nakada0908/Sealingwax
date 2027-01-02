#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxBlendingScreenChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("調合モードの分離・一連の調合・作業入口の無効化", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                CheckEntryExitPreservesProductState(save, onJudgmentLine);
                CheckBlendFlowAndDomainWiring(save, onJudgmentLine);
                CheckWorkshopInteractionGates(onJudgmentLine);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            yield return null;
        }

        private static void CheckEntryExitPreservesProductState(WaxProductSave save, Action<string> onJudgmentLine)
        {
            var state = new WaxProductState
            {
                MoneyYen = 1200,
                GameTimeSeconds = 42,
                UnlockedColourIds = { "red", "gold", "blue" },
                OwnedMouldIds = { "heart" },
                CurrentScreen = WaxScreenId.Workshop,
                Lots =
                {
                    new WaxLot(1, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    new WaxLot(2, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 5000),
                        WaxKind.GlueGun, WaxGlitterKind.Gold, 100, true),
                },
                FinishedPieces =
                {
                    new WaxFinishedPiece
                    {
                        PieceId = 1,
                        HeadId = "default",
                        SizeMm = 25f,
                        ColourTotals = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                        ParticleCount = 5000,
                        Location = WaxPieceLocation.Hand,
                        CreatedSeq = 1,
                    },
                },
                NextLotId = 3,
                NextPieceId = 2,
                NextTransactionId = 10,
            };
            var transactions = new WaxProductTransactions(state, save);
            Require(WaxRecipeBook.TrySaveColourRecipe(
                state, transactions, state.NextTransactionId++, "基準の赤", WaxParticleColor.Red, 5),
                "297 テスト用レシピの保存に失敗しました。");

            var session = new WaxBlendingSession();
            string beforeSnapshot = WaxProductSave.Snapshot(state);

            Require(!session.TryExit(state),
                "297 Workshop 状態で TryExit が false になりませんでした。");
            Require(session.TryEnter(state) && state.CurrentScreen == WaxScreenId.Blending,
                "297 Workshop → Blending に遷移できませんでした。");
            Require(!session.TryEnter(state),
                "297 Blending 状態での再入が false になりませんでした。");

            Require(session.ToggleLot(state, 1) && session.SelectedLotCount == 1,
                "297 調合モード中に材料ロットを選択できませんでした。");
            Require(session.TryExit(state) && state.CurrentScreen == WaxScreenId.Workshop,
                "297 Blending → Workshop に戻れませんでした。");
            Require(session.SelectedLotCount == 0 && session.LastGuide == null,
                "297 退出後に一時選択状態がクリアされませんでした。");

            string afterSnapshot = WaxProductSave.Snapshot(state);
            Require(afterSnapshot == beforeSnapshot,
                "297 調合モードの入退出前後で製品状態が一致しません。");

            onJudgmentLine?.Invoke("PASS 297 調合モード入退出の状態遷移と製品状態の完全保持");
        }

        private static void CheckBlendFlowAndDomainWiring(WaxProductSave save, Action<string> onJudgmentLine)
        {
            var state = new WaxProductState
            {
                MoneyYen = 2000,
                UnlockedColourIds = { "red", "gold", "blue" },
                OwnedMouldIds = { "heart" },
                Lots =
                {
                    new WaxLot(1, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    new WaxLot(2, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 5000),
                        WaxKind.Tenacious, WaxGlitterKind.Gold, 100, false),
                },
                NextLotId = 3,
                NextTransactionId = 1,
            };
            var transactions = new WaxProductTransactions(state, save);
            var session = new WaxBlendingSession();
            Require(session.TryEnter(state), "297 調合モードに入れませんでした。");

            // 材料選択（複数選択・クランプ・増減・解除）
            Require(session.TrySelectLot(state, 1, 9.9m)
                && session.TryGetSelectedGrams(1, out decimal clampedRed) && clampedRed == 1.5m,
                "297 在庫量を超える選択がロット残量にクランプされませんでした。");
            Require(session.TryAdjustLotGrams(state, 1, -0.9m)
                && session.TryGetSelectedGrams(1, out decimal adjustedRed) && adjustedRed == 0.6m,
                "297 使用量の減算調整が不一致です。");
            Require(session.TrySelectFullLot(state, 2)
                && session.TryGetSelectedGrams(2, out decimal fullGold) && fullGold == 1.5m,
                "297 全量選択が不一致です。");
            Require(session.SelectedLotCount == 2 && session.SelectedTotalGrams == 2.1m,
                "297 複数選択の件数または合計グラム数が不一致です。");
            Require(session.TrySetShape(state, "heart") && session.SelectedShapeId == "heart",
                "297 所持モールドの選択に失敗しました。");
            Require(!session.TrySetShape(state, "star") && session.SelectedShapeId == "heart",
                "297 未所持モールドの選択を拒否できませんでした。");

            decimal beforeGrams = state.Lots.Sum(lot => lot.AmountGrams);
            WaxColorTotals beforeColours = state.Lots.Aggregate(WaxColorTotals.Zero, (sum, lot) => sum + lot.ColourTotals);
            WaxColorTotals expectedGoldColours = state.FindLot(2).ColourTotals;
            WaxLot initialRed = state.FindLot(1);
            WaxColorTotals expectedRedPortion = new WaxColorTotals(
                (long)Math.Round(initialRed.ColourTotals.R * (0.6m / 1.5m)),
                (long)Math.Round(initialRed.ColourTotals.G * (0.6m / 1.5m)),
                (long)Math.Round(initialRed.ColourTotals.B * (0.6m / 1.5m)));

            Require(session.CanExecuteManualBlend(state),
                "297 実行可能な選択状態で CanExecuteManualBlend が false になりました。");
            Require(session.TryExecuteManualBlend(state, transactions, out long mixedId),
                "297 手動調合の実行に失敗しました。");
            Require(session.SelectedLotCount == 0 && !session.CanExecuteManualBlend(state),
                "297 調合実行後に選択状態がクリアされませんでした。");

            decimal afterGrams = state.Lots.Sum(lot => lot.AmountGrams);
            WaxColorTotals afterColours = state.Lots.Aggregate(WaxColorTotals.Zero, (sum, lot) => sum + lot.ColourTotals);
            Require(afterGrams == beforeGrams && afterColours == beforeColours,
                "297 調合実行前後で在庫総量または色合計が保存されませんでした。");

            WaxLot remainedRed = state.FindLot(1);
            Require(remainedRed != null && remainedRed.AmountGrams == 0.9m,
                "297 一部使用したロットの残量が不一致です。");
            Require(state.FindLot(2) == null,
                "297 全量使用したロットが在庫から消費されませんでした。");
            WaxLot mixedLot = state.FindLot(mixedId);
            Require(mixedLot != null && mixedLot.LotId != 1 && mixedLot.LotId != 2
                && mixedLot.AmountGrams == 2.1m && mixedLot.ShapeId == "heart"
                && mixedLot.GlitterKind == WaxGlitterKind.Gold && mixedLot.GlitterUnits == 100
                && mixedLot.ColourTotals == expectedRedPortion + expectedGoldColours,
                "297 生成された新ロットの量・形・ラメ・色が不一致です。");

            // ガイド計算・選択反映・ガイド実行
            // 直前の手動調合で金ロット(#2)を全量消費しているため、赤(#1)1粒の在庫＋解放済み「金」1粒の購入ガイドになる。
            Color target = (WaxParticleColor.Red + WaxParticleColor.Gold) * 0.5f;
            Require(session.TrySetTargetColor(target), "297 目標色設定に失敗しました。");
            session.SetGuidePieces(2);
            Require(session.TryRefreshGuide(state) && session.LastGuide != null
                && session.LastGuide.Class == WaxGuideClass.NeedsPurchase
                && session.LastGuide.Steps.Count == 2
                && session.LastGuide.Steps.Any(step => step.LotId == 1 && step.Pieces == 1)
                && session.LastGuide.Steps.Any(step => step.LotId == 0 && step.ColourId == "gold" && step.Pieces == 1),
                "297 ガイド計算に失敗しました。");
            decimal beforeGuideGrams = state.Lots.Sum(lot => lot.AmountGrams);
            long beforeGuideMoney = state.MoneyYen;
            WaxColorTotals beforeGuideColours = state.Lots.Aggregate(WaxColorTotals.Zero, (sum, lot) => sum + lot.ColourTotals);
            decimal purchasedGuideGrams = session.LastGuide.Steps
                .Where(step => step.LotId == 0)
                .Sum(step => step.Grams);
            long? goldUnitPrice = WaxShopPurchase.PriceForPieces("gold", 1);
            Require(goldUnitPrice.HasValue && purchasedGuideGrams == WaxBeadMelting.GramsPerBead,
                "297 ガイド購入ステップの価格またはグラム数が不一致です。");
            WaxColorTotals purchasedGuideColours = WaxColorTotals.FromUnits(
                WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead);
            Require(session.TryApplyGuideStockToSelection(state)
                && session.SelectedLotCount == 1
                && session.TryGetSelectedGrams(1, out decimal guideStockRedGrams)
                && guideStockRedGrams == WaxBeadMelting.GramsPerBead,
                "297 ガイドの在庫分を選択へ反映できませんでした。");
            Require(session.TryExecuteGuide(state, transactions, out long guidedLotId)
                && state.FindLot(guidedLotId) is WaxLot guidedLot
                && guidedLot.AmountGrams == WaxBeadMelting.GramsPerBead * 2
                && guidedLot.ShapeId == "heart"
                && state.MoneyYen == beforeGuideMoney - goldUnitPrice.Value
                && state.Lots.Sum(lot => lot.AmountGrams) == beforeGuideGrams + purchasedGuideGrams
                && state.Lots.Aggregate(WaxColorTotals.Zero, (sum, lot) => sum + lot.ColourTotals)
                    == beforeGuideColours + purchasedGuideColours,
                "297 ガイド実行または購入分を含む総量保存に失敗しました。");

            // 特注色購入の結線
            long moneyBeforeCustom = state.MoneyYen;
            decimal gramsBeforeCustom = state.Lots.Sum(lot => lot.AmountGrams);
            session.SetCustomColourPieces(2);
            Require(session.CanBuyCustomColour(state) && session.TryBuyCustomColour(state, transactions)
                && state.MoneyYen == moneyBeforeCustom - WaxCustomColourPurchase.PriceYenPerPiece * 2
                && state.Lots.Sum(lot => lot.AmountGrams) == gramsBeforeCustom + WaxBeadMelting.GramsPerBead * 2,
                "297 特注色購入の結線が不一致です。");

            // レシピ保存・呼出・削除の結線
            string targetHex = WaxBlendingSession.FormatHex(target);
            Require(session.TrySetTargetColorFromHex(targetHex),
                "297 Hex 文字列からの目標色設定に失敗しました。");
            Require(session.TrySaveRecipe(state, transactions, "金赤") && state.Recipes.Count == 1,
                "297 レシピ保存に失敗しました。");
            Require(session.TrySetTargetColor(WaxParticleColor.Blue) && session.LastGuide == null,
                "297 目標色変更後にガイド結果がクリアされませんでした。");
            Require(session.TryApplyRecipe(state, 0) && session.LastGuide != null,
                "297 レシピ呼出に失敗しました。");
            Require(session.TryDeleteRecipe(state, transactions, 0) && state.Recipes.Count == 0,
                "297 レシピ削除に失敗しました。");

            onJudgmentLine?.Invoke("PASS 297 材料選択→実行の総量保存・新ロット生成とガイド/特注色/レシピ結線");
        }

        private static void CheckWorkshopInteractionGates(Action<string> onJudgmentLine)
        {
            Require(!WaxBlendingMode.IsActive(null)
                && !WaxBlendingMode.AllowWorkshopInteraction(null)
                && !WaxBlendingMode.TryEnter(null)
                && !WaxBlendingMode.TryExit(null),
                "297 null 状態ガードが不一致です。");

            var state = new WaxProductState { CurrentScreen = WaxScreenId.Workshop };
            Require(!WaxBlendingMode.IsActive(state)
                && WaxBlendingMode.ShowWorkshopPanels(state)
                && WaxBlendingMode.AllowWorkshopInteraction(state)
                && WaxBlendingMode.AllowInventoryShortcut(state),
                "297 Workshop 状態の作業系パネル・操作許可判定が不一致です。");

            Require(WaxBlendingMode.TryEnter(state), "297 Blending へ遷移できませんでした。");
            Require(WaxBlendingMode.IsActive(state)
                && !WaxBlendingMode.ShowWorkshopPanels(state)
                && !WaxBlendingMode.AllowWorkshopInteraction(state)
                && !WaxBlendingMode.AllowInventoryShortcut(state),
                "297 Blending 状態で作業系パネル非表示・操作無効になりませんでした。");

            Require(WaxScreenFlow.TryGoTo(state, WaxScreenId.Shop), "297 Shop へ遷移できませんでした。");
            Require(!WaxBlendingMode.IsActive(state)
                && WaxBlendingMode.ShowWorkshopPanels(state)
                && !WaxBlendingMode.AllowWorkshopInteraction(state)
                && !WaxBlendingMode.AllowInventoryShortcut(state),
                "297 Shop 状態の判定が不一致です。");

            Require(WaxScreenFlow.TryGoTo(state, WaxScreenId.Display), "297 Display へ遷移できませんでした。");
            Require(!WaxBlendingMode.IsActive(state)
                && WaxBlendingMode.ShowWorkshopPanels(state)
                && !WaxBlendingMode.AllowWorkshopInteraction(state)
                && !WaxBlendingMode.AllowInventoryShortcut(state),
                "297 Display 状態の判定が不一致です。");

            Require(WaxScreenFlow.TryGoTo(state, WaxScreenId.Blending) && WaxBlendingMode.TryExit(state),
                "297 Blending から Workshop へ戻れませんでした。");
            Require(!WaxBlendingMode.IsActive(state)
                && WaxBlendingMode.ShowWorkshopPanels(state)
                && WaxBlendingMode.AllowWorkshopInteraction(state)
                && WaxBlendingMode.AllowInventoryShortcut(state),
                "297 Workshop 復帰後に作業系パネル・操作許可が戻りませんでした。");

            onJudgmentLine?.Invoke("PASS 297 調合モード中の作業系パネル非表示・操作入口無効化と復帰判定");
        }
    }
}
#endif
