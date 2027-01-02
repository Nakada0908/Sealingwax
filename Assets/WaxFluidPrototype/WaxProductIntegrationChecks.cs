#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxProductIntegrationChecks
    {
        private const int SnapshotCellCount = WaxFinishedPiece.SnapshotResolution * WaxFinishedPiece.SnapshotResolution;
        private const int SnapshotSampleX = 10;
        private const int SnapshotSampleZ = 20;
        private const ushort SnapshotSampleHeightUnits = 125; // 1.25mm
        private const byte SnapshotSamplePenR = 210;
        private const byte SnapshotSamplePenG = 175;
        private const byte SnapshotSamplePenB = 55;
        private const byte SnapshotSamplePenA = 200;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("製品縦切りの統合・回帰ゲート", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                CheckFullProductLoop(directory, onJudgmentLine);
                yield return null;

                CheckRealTimeClock(onJudgmentLine);
                yield return null;

                CheckCustomerPreferenceDebug(directory, onJudgmentLine);
                yield return null;
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        private static decimal TotalGrams(WaxProductState state)
        {
            decimal total = state.WorkshopBatch != null ? state.WorkshopBatch.AmountGrams : 0m;
            foreach (var lot in state.Lots)
                total += lot.AmountGrams;
            return total;
        }

        private static WaxFinishedPiece CreatePieceWithSnapshot(WaxProductState state,
            WaxColorTotals colourTotals, string headId, float sizeMm,
            WaxGlitterKind glitterKind, long glitterUnits,
            Dictionary<WaxKind, decimal> kindRatios)
        {
            var heights = new byte[SnapshotCellCount * 2];
            int heightIndex = (SnapshotSampleZ * WaxFinishedPiece.SnapshotResolution + SnapshotSampleX) * 2;
            heights[heightIndex] = (byte)SnapshotSampleHeightUnits;
            heights[heightIndex + 1] = (byte)(SnapshotSampleHeightUnits >> 8);

            var paint = new byte[SnapshotCellCount * 4];
            int paintIndex = (SnapshotSampleZ * WaxFinishedPiece.SnapshotResolution + SnapshotSampleX) * 4;
            paint[paintIndex] = SnapshotSamplePenR;
            paint[paintIndex + 1] = SnapshotSamplePenG;
            paint[paintIndex + 2] = SnapshotSamplePenB;
            paint[paintIndex + 3] = SnapshotSamplePenA;

            long pieceId = state.NextPieceId++;
            return new WaxFinishedPiece
            {
                PieceId = pieceId,
                CreatedSeq = pieceId,
                HeadId = headId,
                SizeMm = sizeMm,
                ColourTotals = colourTotals,
                ParticleCount = WaxBeadMelting.DefaultBatchParticles,
                MarbleSeed = 42,
                GlitterKind = glitterKind,
                GlitterUnits = glitterUnits,
                KindRatios = kindRatios,
                PenColor = WaxPenColor.Gold,
                HeightMapBase64 = Convert.ToBase64String(heights),
                PenMapBase64 = Convert.ToBase64String(paint),
                Location = WaxPieceLocation.Hand,
            };
        }

        private static void CheckSnapshotRoundTrip(WaxFinishedPiece piece)
        {
            float[,] restoredHeights = WaxFinishedPiece.RestoreHeightMap(piece.HeightMapBase64);
            Color32[,] restoredPaint = WaxFinishedPiece.RestorePenMap(piece.PenMapBase64);
            Require(restoredHeights != null && restoredPaint != null && piece.PenColor == WaxPenColor.Gold,
                "248 スナップショットの復元が null または PenColor が不一致です。");
            Require(Mathf.Abs(restoredHeights[SnapshotSampleZ, SnapshotSampleX] - 1.25f) < 0.001f,
                "248 スナップショットの高さ復元値が不一致です。");
            Color32 pen = restoredPaint[SnapshotSampleZ, SnapshotSampleX];
            Require(pen.r == SnapshotSamplePenR && pen.g == SnapshotSamplePenG &&
                pen.b == SnapshotSamplePenB && pen.a == SnapshotSamplePenA,
                "248 スナップショットのペン復元値が不一致です。");
        }

        private static void CheckFullProductLoop(string directory, Action<string> onJudgmentLine)
        {
            string savePath = Path.Combine(directory, WaxProductSave.FileName);
            var save = new WaxProductSave(savePath);
            var state = save.Load();
            var transactions = new WaxProductTransactions(state, save);

            long expectedMoneyYen = 0;
            decimal expectedTotalGrams = 0m;

            // 1. 新規開始（235b 初期化）→ チュートリアル完了＋8色付与。
            long txInit = state.NextTransactionId++;
            Require(WaxTutorial.TryInitializeNewGame(state, transactions, txInit),
                "248 新規ゲーム初期化に失敗しました。");
            expectedMoneyYen += WaxTutorial.StartingMoneyYen;
            Require(state.MoneyYen == expectedMoneyYen &&
                state.UnlockedColourIds.SetEquals(WaxTutorial.InitialColourIds) &&
                TotalGrams(state) == expectedTotalGrams,
                "248 新規開始後の所持金・初期色・総量が不一致です。");
            string snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxTutorial.TryInitializeNewGame(state, transactions, txInit) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 新規開始の二重実行を拒否できませんでした。");

            long txTutorial = state.NextTransactionId++;
            Require(WaxTutorial.TryCompleteTutorial(state, transactions, txTutorial),
                "248 チュートリアル完了に失敗しました。");
            Require(state.TutorialCompleted && state.FirstGrantDone &&
                state.UnlockedColourIds.Count == WaxShopCatalog.Colours.Count &&
                TotalGrams(state) == expectedTotalGrams,
                "248 チュートリアル完了後の解放色または総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxTutorial.TryCompleteTutorial(state, transactions, txTutorial) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 チュートリアル完了の二重実行を拒否できませんでした。");
            onJudgmentLine?.Invoke($"PASS 248 Step1 新規開始・チュートリアル完了・{WaxTutorial.GrantColourIds.Length}色付与");

            // 2. 色の購入（237a）、種類買い（237b）、モールド購入（237b）、ヘッド購入・装備（240）、炉の購入・装備（246b）。
            long txBuyRed = state.NextTransactionId++;
            long redPrice = WaxShopPurchase.PriceFor("red", 1).Value;
            Require(WaxShopPurchase.TryBuyColour(state, transactions, txBuyRed, "red", 1),
                "248 赤1袋の購入に失敗しました。");
            expectedMoneyYen -= redPrice;
            expectedTotalGrams += WaxShopCatalog.BagGrams;
            Require(state.MoneyYen == expectedMoneyYen && TotalGrams(state) == expectedTotalGrams,
                "248 赤購入後の所持金または総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxShopPurchase.TryBuyColour(state, transactions, txBuyRed, "red", 1) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 赤購入の二重実行を拒否できませんでした。");

            // 後続の金袋・モールド・ヘッド・炉購入用のテスト資金を補充する。
            state.MoneyYen += 10_000;
            expectedMoneyYen += 10_000;

            long txBuyGoldRunny = state.NextTransactionId++;
            long goldPrice = WaxShopPurchase.PriceFor("gold", 1).Value;
            Require(WaxShopPurchase.TryBuyColourKind(state, transactions, txBuyGoldRunny, "gold", WaxKind.Runny, 1),
                "248 金 Runny 1袋の購入に失敗しました。");
            expectedMoneyYen -= goldPrice;
            expectedTotalGrams += WaxShopCatalog.BagGrams;
            Require(state.MoneyYen == expectedMoneyYen && TotalGrams(state) == expectedTotalGrams,
                "248 種類買い後の所持金または総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxShopPurchase.TryBuyColourKind(state, transactions, txBuyGoldRunny, "gold", WaxKind.Runny, 1) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 種類買いの二重実行を拒否できませんでした。");

            long txBuyMould = state.NextTransactionId++;
            long mouldPrice = WaxShopCatalog.FindMould("heart").PriceYen;
            Require(WaxMouldPurchase.TryBuyMould(state, transactions, txBuyMould, "heart"),
                "248 モールド heart の購入に失敗しました。");
            expectedMoneyYen -= mouldPrice;
            Require(state.MoneyYen == expectedMoneyYen &&
                state.OwnedMouldIds.Contains("heart") &&
                TotalGrams(state) == expectedTotalGrams,
                "248 モールド購入後の所持金・所有・総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxMouldPurchase.TryBuyMould(state, transactions, txBuyMould, "heart") &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 モールド購入の二重実行を拒否できませんでした。");

            long txBuyHead = state.NextTransactionId++;
            long headPrice = WaxHeadCatalog.Find("small").PriceYen;
            Require(WaxHeadPurchase.TryBuyHead(state, transactions, txBuyHead, "small"),
                "248 ヘッド small の購入に失敗しました。");
            expectedMoneyYen -= headPrice;
            Require(state.MoneyYen == expectedMoneyYen &&
                state.OwnedHeadIds.Contains("small") &&
                TotalGrams(state) == expectedTotalGrams,
                "248 ヘッド購入後の所持金・所有・総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxHeadPurchase.TryBuyHead(state, transactions, txBuyHead, "small") &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 ヘッド購入の二重実行を拒否できませんでした。");

            long txEquipHead = state.NextTransactionId++;
            Require(WaxHeadPurchase.TryEquipHead(state, transactions, txEquipHead, "small") &&
                state.EquippedHeadId == "small" &&
                TotalGrams(state) == expectedTotalGrams,
                "248 ヘッド small の装備に失敗しました。");

            long txBuyFurnace = state.NextTransactionId++;
            long furnacePrice = WaxFurnaceCatalog.Find("quiet-kiln").PriceYen;
            Require(WaxFurnacePurchase.TryBuyFurnace(state, transactions, txBuyFurnace, "quiet-kiln"),
                "248 炉 quiet-kiln の購入に失敗しました。");
            expectedMoneyYen -= furnacePrice;
            Require(state.MoneyYen == expectedMoneyYen &&
                state.OwnedFurnaceIds.Contains("quiet-kiln") &&
                TotalGrams(state) == expectedTotalGrams,
                "248 炉購入後の所持金・所有・総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxFurnacePurchase.TryBuyFurnace(state, transactions, txBuyFurnace, "quiet-kiln") &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 炉購入の二重実行を拒否できませんでした。");

            long txEquipFurnace = state.NextTransactionId++;
            Require(WaxFurnacePurchase.TryEquipFurnace(state, transactions, txEquipFurnace, "quiet-kiln") &&
                state.EquippedFurnaceId == "quiet-kiln" &&
                TotalGrams(state) == expectedTotalGrams,
                "248 炉 quiet-kiln の装備に失敗しました。");
            onJudgmentLine?.Invoke("PASS 248 Step2 色・種類・モールド・ヘッド・炉の購入と装備");

            // 3. 目標色のガイド算出（238b）→ その場購入つき実行（238c）→ レシピ保存（238d、10枠の範囲内）。
            Color targetColor = (WaxParticleColor.Red + WaxParticleColor.Blue) * 0.5f;
            const int guideTotalPieces = 4;
            Require(WaxBlendGuide.FindGuide(state, targetColor, guideTotalPieces, out var guide) &&
                guide != null && guide.Class == WaxGuideClass.NeedsPurchase,
                "248 目標色の調合ガイド（要購入）の算出に失敗しました。");

            long guidePurchasePrice = 0;
            decimal guidePurchaseGrams = 0m;
            int purchaseCount = 0;
            foreach (var step in guide.Steps)
            {
                if (step.LotId != 0) continue;
                purchaseCount++;
                guidePurchasePrice += WaxShopPurchase.PriceForPieces(step.ColourId, step.Pieces).Value;
                guidePurchaseGrams += step.Pieces * WaxBeadMelting.GramsPerBead;
            }
            Require(purchaseCount >= 1, "248 ガイドに購入ステップが含まれていません。");

            long purchaseTxBase = state.NextTransactionId;
            state.NextTransactionId += purchaseCount;
            long blendTxId = state.NextTransactionId++;
            Require(WaxBlendExecution.TryExecuteGuide(state, transactions, purchaseTxBase, blendTxId,
                    guide.Steps, "heart", out long blendedLotId) && blendedLotId > 0,
                "248 その場購入つき調合ガイドの実行に失敗しました。");
            expectedMoneyYen -= guidePurchasePrice;
            expectedTotalGrams += guidePurchaseGrams;
            var blendedLot = state.Lots.Find(lot => lot.LotId == blendedLotId);
            Require(blendedLot != null && blendedLot.ShapeId == "heart" &&
                blendedLot.AmountGrams == guideTotalPieces * WaxBeadMelting.GramsPerBead &&
                state.MoneyYen == expectedMoneyYen && TotalGrams(state) == expectedTotalGrams,
                "248 ガイド実行後のロット・所持金・総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxBlendExecution.TryExecuteGuide(state, transactions, purchaseTxBase, blendTxId,
                    guide.Steps, "heart", out _) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 ガイド実行の二重適用を拒否できませんでした。");

            long txSaveRecipe = state.NextTransactionId++;
            Require(WaxRecipeBook.TrySaveColourRecipe(state, transactions, txSaveRecipe,
                    "赤青ブレンド", guide.PredictedColour, guideTotalPieces) &&
                state.Recipes.Count == 1 && state.Recipes.Count <= WaxRecipeBook.MaxRecipes &&
                TotalGrams(state) == expectedTotalGrams,
                "248 レシピ保存に失敗しました。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxRecipeBook.TrySaveColourRecipe(state, transactions, txSaveRecipe,
                    "赤青ブレンド", guide.PredictedColour, guideTotalPieces) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 レシピ保存の二重実行を拒否できませんでした。");
            Require(WaxRecipeBook.TryApplyRecipe(state, 0, guideTotalPieces, out var reappliedGuide) &&
                reappliedGuide != null,
                "248 保存済みレシピの適用に失敗しました。");
            onJudgmentLine?.Invoke("PASS 248 Step3 調合ガイド算出・購入つき実行・レシピ保存");

            // 4. 工房アダプターでロット予約（233a）→ 一度キャンセル（総量保存を確認）→ 再予約。
            long txReserve1 = state.NextTransactionId++;
            Require(WaxWorkshopAdapter.TryReserve(state, transactions, txReserve1, blendedLotId, 0.6m) &&
                state.WorkshopBatch != null && state.WorkshopBatch.AmountGrams == 0.6m &&
                TotalGrams(state) == expectedTotalGrams,
                "248 工房バッチの予約または総量保存に失敗しました。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxWorkshopAdapter.TryReserve(state, transactions, txReserve1, blendedLotId, 0.6m) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 工房予約の二重実行を拒否できませんでした。");

            long txCancel = state.NextTransactionId++;
            Require(WaxWorkshopAdapter.TryCancel(state, transactions, txCancel) &&
                state.WorkshopBatch == null &&
                TotalGrams(state) == expectedTotalGrams,
                "248 工房バッチのキャンセルまたは総量保存に失敗しました。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxWorkshopAdapter.TryReserve(state, transactions, txReserve1, blendedLotId, 0.6m) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 キャンセル後の旧予約取引ID再送を拒否できませんでした。");

            long txReserve2 = state.NextTransactionId++;
            Require(WaxWorkshopAdapter.TryReserve(state, transactions, txReserve2, blendedLotId, 0.6m) &&
                state.WorkshopBatch != null && state.WorkshopBatch.AmountGrams == 0.6m &&
                TotalGrams(state) == expectedTotalGrams,
                "248 工房バッチの再予約に失敗しました。");
            long txMarkLoaded = state.NextTransactionId++;
            Require(WaxWorkshopAdapter.TryMarkLoaded(state, transactions, txMarkLoaded) &&
                state.WorkshopBatchLoaded &&
                TotalGrams(state) == expectedTotalGrams,
                "248 工房バッチの投入済みマークに失敗しました。");
            onJudgmentLine?.Invoke("PASS 248 Step4 工房アダプター予約・キャンセル・再予約・投入と総量保存");

            // 5. ラメ購入（246a）→ ロットへ上限内で適用。
            long txBuyGlitter = state.NextTransactionId++;
            Require(WaxGlitterPurchase.TryBuyGlitter(state, transactions, txBuyGlitter, WaxGlitterKind.Gold, 2),
                "248 金ラメ2パケットの購入に失敗しました。");
            expectedMoneyYen -= WaxGlitterPurchase.PriceYenPerPacket * 2;
            Require(state.MoneyYen == expectedMoneyYen &&
                state.GetGlitterStockGrams(WaxGlitterKind.Gold) == 0.2m &&
                TotalGrams(state) == expectedTotalGrams,
                "248 ラメ購入後の所持金・在庫・総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxGlitterPurchase.TryBuyGlitter(state, transactions, txBuyGlitter, WaxGlitterKind.Gold, 2) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 ラメ購入の二重実行を拒否できませんでした。");

            // 残り blendedLot（0.6g）の上限 10% は 0.06g。
            long txApplyOver = state.NextTransactionId++;
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxGlitterApplication.TryApplyGlitter(state, transactions, txApplyOver,
                    blendedLotId, WaxGlitterKind.Gold, 0.07m) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 ラメ濃度上限超過の適用を拒否できませんでした。");

            long txApplyGlitter = state.NextTransactionId++;
            Require(WaxGlitterApplication.TryApplyGlitter(state, transactions, txApplyGlitter,
                    blendedLotId, WaxGlitterKind.Gold, 0.05m),
                "248 ロットへのラメ適用に失敗しました。");
            blendedLot = state.Lots.Find(lot => lot.LotId == blendedLotId);
            Require(state.GetGlitterStockGrams(WaxGlitterKind.Gold) == 0.15m &&
                blendedLot != null && blendedLot.GlitterKind == WaxGlitterKind.Gold &&
                blendedLot.GlitterUnits == 50_000_000L &&
                TotalGrams(state) == expectedTotalGrams,
                "248 ラメ適用後の在庫・ロット・総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxGlitterApplication.TryApplyGlitter(state, transactions, txApplyGlitter,
                    blendedLotId, WaxGlitterKind.Gold, 0.01m) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 ラメ適用の二重実行を拒否できませんでした。");
            onJudgmentLine?.Invoke("PASS 248 Step5 ラメ購入・濃度上限チェック・ロット適用");

            // 6. ランダム枠（242）のスロット購入。
            var offersBefore = WaxRandomShop.OffersFor(state);
            Require(offersBefore.Count == WaxRandomShop.SlotCount && !offersBefore[0].Sold,
                "248 ランダム枠の初期オファーが不正です。");
            long txRandomBuy = state.NextTransactionId++;
            Require(WaxRandomShop.TryBuySlot(state, transactions, txRandomBuy, 0, out var boughtOffer) &&
                boughtOffer != null && boughtOffer.Sold,
                "248 ランダム枠スロット0の購入に失敗しました。");
            expectedMoneyYen -= boughtOffer.PriceYen;
            expectedTotalGrams += boughtOffer.Pieces * WaxBeadMelting.GramsPerBead;
            Require(state.MoneyYen == expectedMoneyYen &&
                TotalGrams(state) == expectedTotalGrams &&
                WaxRandomShop.OffersFor(state)[0].Sold,
                "248 ランダム枠購入後の所持金・総量・売約状態が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxRandomShop.TryBuySlot(state, transactions, txRandomBuy, 0, out _) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 ランダム枠購入の二重実行を拒否できませんでした。");
            onJudgmentLine?.Invoke("PASS 248 Step6 ランダム枠スロット購入と売約・総量更新");

            // 7. 完成品を1つ用意（244スナップショット付き）→ 展示（236a）→ 来店・売却判定（236c）＋リロード再現性。
            var redTotals = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.DefaultBatchParticles);
            var tenaciousRatios = new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 1m };
            var pieceDisplay = CreatePieceWithSnapshot(state, redTotals, "small", 20f,
                WaxGlitterKind.Gold, 1_000_000L, tenaciousRatios);
            CheckSnapshotRoundTrip(pieceDisplay);
            state.FinishedPieces.Add(pieceDisplay);

            long txDisplay = state.NextTransactionId++;
            Require(WaxDisplay.TryDisplay(state, transactions, txDisplay, pieceDisplay.PieceId) &&
                pieceDisplay.Location == WaxPieceLocation.Displayed &&
                TotalGrams(state) == expectedTotalGrams,
                "248 完成品の展示に失敗しました。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxDisplay.TryDisplay(state, transactions, txDisplay, pieceDisplay.PieceId) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 展示の二重実行を拒否できませんでした。");

            var preference = new WaxCustomerPreference
            {
                ColourId = "red",
                HeadId = "small",
                WantsGlitter = true,
                WantsMarble = false,
                WantsBubbleFree = true,
            };

            string branchPath = Path.Combine(directory, "visit-branch.json");
            var branchSave = new WaxProductSave(branchPath);
            branchSave.Save(state);
            var branchState = branchSave.Load();
            var branchTransactions = new WaxProductTransactions(branchState, branchSave);

            long counterBefore = state.SaleRollCounter;
            long txVisit = state.NextTransactionId++;
            Require(WaxCustomerVisit.TryRunVisit(state, transactions, txVisit, pieceDisplay.PieceId,
                    preference, true, out var outcome1) && outcome1 != null,
                "248 来店判定に失敗しました。");
            Require(WaxCustomerVisit.TryRunVisit(branchState, branchTransactions, txVisit, pieceDisplay.PieceId,
                    preference, true, out var outcome2) && outcome2 != null,
                "248 分岐ロード後の来店判定に失敗しました。");
            Require(outcome1.RollPercent == outcome2.RollPercent &&
                outcome1.Sold == outcome2.Sold &&
                outcome1.Matches == outcome2.Matches &&
                outcome1.PriceYen == outcome2.PriceYen &&
                state.SaleRollCounter == counterBefore + 1 &&
                branchState.SaleRollCounter == counterBefore + 1,
                "248 セーブ→ロード間で来店抽選の結果が再現されませんでした。");

            var reloadedAfterVisit = save.Load();
            var replayVisitTransactions = new WaxProductTransactions(reloadedAfterVisit, save);
            string postVisitSnapshot = WaxProductSave.Snapshot(reloadedAfterVisit);
            Require(reloadedAfterVisit.SaleRollCounter == state.SaleRollCounter &&
                !WaxCustomerVisit.TryRunVisit(reloadedAfterVisit, replayVisitTransactions, txVisit,
                    pieceDisplay.PieceId, preference, true, out _) &&
                WaxProductSave.Snapshot(reloadedAfterVisit) == postVisitSnapshot,
                "248 ロード後の同一来店取引ID再送を拒否できませんでした。");

            if (outcome1.Sold) expectedMoneyYen += outcome1.PriceYen;
            Require(state.MoneyYen == expectedMoneyYen && TotalGrams(state) == expectedTotalGrams,
                "248 来店判定後の所持金または総量が不一致です。");
            onJudgmentLine?.Invoke(
                $"PASS 248 Step7 展示・来店判定（sold={outcome1.Sold}, roll={outcome1.RollPercent}, counter={state.SaleRollCounter}）");

            // 8. 別の完成品を簡易買取（234b）、もう1つを溶かし戻し（245、2割減と上限の範囲内）。
            var pieceBuyback = CreatePieceWithSnapshot(state, redTotals, "small", 20f,
                WaxGlitterKind.None, 0L, tenaciousRatios);
            state.FinishedPieces.Add(pieceBuyback);
            long txBuyback = state.NextTransactionId++;
            Require(WaxBuyback.TrySellPiece(state, transactions, txBuyback, pieceBuyback.PieceId),
                "248 簡易買取に失敗しました。");
            expectedMoneyYen += WaxBuyback.PriceYen;
            Require(state.MoneyYen == expectedMoneyYen &&
                !state.FinishedPieces.Exists(piece => piece.PieceId == pieceBuyback.PieceId) &&
                TotalGrams(state) == expectedTotalGrams,
                "248 簡易買取後の所持金・作品除去・総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxBuyback.TrySellPiece(state, transactions, txBuyback, pieceBuyback.PieceId) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 簡易買取の二重実行を拒否できませんでした。");

            var pieceReuse = CreatePieceWithSnapshot(state, redTotals, "small", 20f,
                WaxGlitterKind.Gold, 1000L, tenaciousRatios);
            state.FinishedPieces.Add(pieceReuse);
            long txReuse = state.NextTransactionId++;
            Require(WaxPieceReuse.TryMeltBackPiece(state, transactions, txReuse, pieceReuse.PieceId,
                    out long reuseLotId) && reuseLotId > 0,
                "248 溶かし戻しに失敗しました。");
            var reuseLot = state.Lots.Find(lot => lot.LotId == reuseLotId);
            decimal reuseTotal = 0m;
            foreach (var lot in state.Lots)
                if (lot.IsReuse) reuseTotal += lot.AmountGrams;
            expectedTotalGrams += 1.2m;
            Require(reuseLot != null && reuseLot.IsReuse && reuseLot.AmountGrams == 1.2m &&
                reuseLot.GlitterKind == WaxGlitterKind.Gold && reuseLot.GlitterUnits == 800L &&
                reuseTotal <= WaxPieceReuse.ReuseStockCapGrams &&
                !state.FinishedPieces.Exists(piece => piece.PieceId == pieceReuse.PieceId) &&
                TotalGrams(state) == expectedTotalGrams,
                "248 溶かし戻し後の量（2割減）・ラメ・上限・総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxPieceReuse.TryMeltBackPiece(state, transactions, txReuse, pieceReuse.PieceId, out _) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 溶かし戻しの二重実行を拒否できませんでした。");
            onJudgmentLine?.Invoke("PASS 248 Step8 簡易買取と溶かし戻し（2割減・上限・二重実行拒否）");

            // 9. 依頼（235a）の対象色に合う完成品を納品して解放が進むこと。
            var currentRequest = WaxRequestCatalog.Current(state);
            Require(currentRequest != null && currentRequest.Id == "req-001" &&
                currentRequest.RequiredColourId == "red" && currentRequest.UnlockFeatureId == "feature:glitter",
                "248 初期の依頼が req-001 ではありません。");
            var pieceRequest = CreatePieceWithSnapshot(state, redTotals, "small", 20f,
                WaxGlitterKind.None, 0L, tenaciousRatios);
            state.FinishedPieces.Add(pieceRequest);
            long txDeliver = state.NextTransactionId++;
            Require(WaxRequestDelivery.TryDeliver(state, transactions, txDeliver, pieceRequest.PieceId),
                "248 依頼納品に失敗しました。");
            Require(state.RequestProgress.ClearedRequestIds.Contains("req-001") &&
                state.RequestProgress.UnlockedFeatureIds.Contains("feature:glitter") &&
                state.RequestProgress.CurrentRequestId == "req-002" &&
                state.MoneyYen == expectedMoneyYen &&
                TotalGrams(state) == expectedTotalGrams,
                "248 依頼納品後の進行・解放・所持金・総量が不一致です。");
            snapshot = WaxProductSave.Snapshot(state);
            Require(!WaxRequestDelivery.TryDeliver(state, transactions, txDeliver, pieceRequest.PieceId) &&
                WaxProductSave.Snapshot(state) == snapshot,
                "248 依頼納品の二重実行を拒否できませんでした。");
            onJudgmentLine?.Invoke("PASS 248 Step9 依頼納品と機能解放（req-001→req-002, feature:glitter）");

            // 10. 全体をセーブ→ロードし、全主要項目が一致すること。
            var pieceKept = CreatePieceWithSnapshot(state, redTotals, "small", 20f,
                WaxGlitterKind.Gold, 250_000L, tenaciousRatios);
            state.FinishedPieces.Add(pieceKept);
            state.ShowCustomerPreferenceDebug = true;
            save.Save(state);

            var loaded = new WaxProductSave(savePath).Load();
            Require(loaded.MoneyYen == state.MoneyYen &&
                TotalGrams(loaded) == expectedTotalGrams &&
                loaded.Lots.Count == state.Lots.Count &&
                loaded.WorkshopBatch != null && state.WorkshopBatch != null &&
                loaded.WorkshopBatch.LotId == state.WorkshopBatch.LotId &&
                loaded.WorkshopBatch.AmountGrams == state.WorkshopBatch.AmountGrams &&
                loaded.WorkshopBatchLoaded == state.WorkshopBatchLoaded &&
                loaded.GetGlitterStockGrams(WaxGlitterKind.Gold) == state.GetGlitterStockGrams(WaxGlitterKind.Gold),
                "248 全体ロード後の所持金・ロット総量・工房バッチ・ラメ在庫が不一致です。");
            Require(loaded.UnlockedColourIds.SetEquals(state.UnlockedColourIds) &&
                loaded.OwnedHeadIds.SetEquals(state.OwnedHeadIds) &&
                loaded.EquippedHeadId == state.EquippedHeadId &&
                loaded.OwnedMouldIds.SetEquals(state.OwnedMouldIds) &&
                loaded.OwnedFurnaceIds.SetEquals(state.OwnedFurnaceIds) &&
                loaded.EquippedFurnaceId == state.EquippedFurnaceId,
                "248 全体ロード後の解放色・所有物・装備が不一致です。");
            Require(loaded.Recipes.Count == state.Recipes.Count &&
                loaded.Recipes[0].Name == state.Recipes[0].Name &&
                loaded.Recipes[0].ColourTotals == state.Recipes[0].ColourTotals &&
                loaded.Recipes[0].ParticleCount == state.Recipes[0].ParticleCount,
                "248 全体ロード後のレシピが不一致です。");
            Require(loaded.RequestProgress.CurrentRequestId == state.RequestProgress.CurrentRequestId &&
                loaded.RequestProgress.ClearedRequestIds.SetEquals(state.RequestProgress.ClearedRequestIds) &&
                loaded.RequestProgress.UnlockedFeatureIds.SetEquals(state.RequestProgress.UnlockedFeatureIds),
                "248 全体ロード後の依頼進行が不一致です。");
            Require(loaded.SaleRollCounter == state.SaleRollCounter &&
                loaded.GameTimeSeconds == state.GameTimeSeconds &&
                loaded.ClockRunning == state.ClockRunning &&
                loaded.ShowCustomerPreferenceDebug == state.ShowCustomerPreferenceDebug,
                "248 全体ロード後の抽選カウンタ・時計・好み表示フラグが不一致です。");

            var loadedKept = loaded.FinishedPieces.Find(piece => piece.PieceId == pieceKept.PieceId);
            Require(loadedKept != null &&
                loaded.FinishedPieces.Count == state.FinishedPieces.Count &&
                loadedKept.ParticleCount == pieceKept.ParticleCount &&
                loadedKept.HeightMapBase64 == pieceKept.HeightMapBase64 &&
                loadedKept.PenMapBase64 == pieceKept.PenMapBase64 &&
                loadedKept.PenColor == pieceKept.PenColor,
                "248 全体ロード後の完成品またはスナップショットが不一致です。");
            CheckSnapshotRoundTrip(loadedKept);
            Require(WaxProductSave.Snapshot(loaded) == WaxProductSave.Snapshot(state),
                "248 全体ロード後のスナップショット文字列が一致しません。");
            onJudgmentLine?.Invoke("PASS 248 Step10 全体セーブ→ロード一致（スナップショット・保存則含む）");
        }

        private static void CheckRealTimeClock(Action<string> onJudgmentLine)
        {
            var state = new WaxProductState();
            double remainder = 0d;

            Require(!WaxGameClock.TryAdvanceRealTime(state, ref remainder, 0.4d) &&
                state.GameTimeSeconds == 0 && Math.Abs(remainder - 0.4d) < 1e-9,
                "248 0.4秒の蓄積が不一致です。");
            Require(!WaxGameClock.TryAdvanceRealTime(state, ref remainder, 0.4d) &&
                state.GameTimeSeconds == 0 && Math.Abs(remainder - 0.8d) < 1e-9,
                "248 0.8秒の蓄積が不一致です。");
            Require(WaxGameClock.TryAdvanceRealTime(state, ref remainder, 0.4d) &&
                state.GameTimeSeconds == 1 && Math.Abs(remainder - 0.2d) < 1e-9,
                "248 1.2秒蓄積で1秒進行＋残余0.2秒になりませんでした。");

            WaxGameClock.SetRunning(state, false);
            Require(!WaxGameClock.TryAdvanceRealTime(state, ref remainder, 5.0d) &&
                state.GameTimeSeconds == 1 && Math.Abs(remainder - 0.2d) < 1e-9,
                "248 時計停止中に時刻または残余が進みました。");

            WaxGameClock.SetRunning(state, true);
            Require(!WaxGameClock.TryAdvanceRealTime(state, ref remainder, 0d) &&
                !WaxGameClock.TryAdvanceRealTime(state, ref remainder, -1.5d) &&
                !WaxGameClock.TryAdvanceRealTime(state, ref remainder, double.NaN) &&
                !WaxGameClock.TryAdvanceRealTime(state, ref remainder, double.PositiveInfinity) &&
                state.GameTimeSeconds == 1 && Math.Abs(remainder - 0.2d) < 1e-9,
                "248 不正なデルタ秒数の拒否に失敗しました。");

            var day1Offers = WaxRandomShop.OffersFor(state);
            Require(WaxGameClock.DayIndex(state) == 1 &&
                WaxGameClock.TryAdvanceRealTime(state, ref remainder, WaxGameClock.SecondsPerGameDay) &&
                WaxGameClock.DayIndex(state) == 2,
                "248 実時間デルタ1日分の進行で日付が進みませんでした。");
            var day2Offers = WaxRandomShop.OffersFor(state);
            bool changed = day1Offers.Zip(day2Offers, (a, b) =>
                a.ColourId != b.ColourId || a.ShapeId != b.ShapeId ||
                a.Kind != b.Kind || a.Pieces != b.Pieces || a.PriceYen != b.PriceYen).Any(diff => diff);
            Require(changed, "248 実時間デルタでの日替わり後にランダム枠の内容が更新されていません。");
            onJudgmentLine?.Invoke("PASS 248 時計の実時間デルタ蓄積・停止/異常値拒否・日替わり連携");
        }

        private static void CheckCustomerPreferenceDebug(string directory, Action<string> onJudgmentLine)
        {
            var state = new WaxProductState();
            Require(!state.ShowCustomerPreferenceDebug,
                "248 好みデバッグ表示フラグの初期値が false ではありません。");

            var known = new WaxCustomerPreference
            {
                ColourId = "red",
                HeadId = "small",
                WantsGlitter = true,
                WantsMarble = true,
                WantsBubbleFree = true,
            };
            Require(WaxCustomerEvaluation.FormatPreferenceForDebug(known, false) == "" &&
                WaxCustomerEvaluation.FormatPreferenceForDebug(state, known) == "",
                "248 デバッグオフ時に好み文字列が空になりません。");
            string knownText = WaxCustomerEvaluation.FormatPreferenceForDebug(known, true);
            Require(knownText == "色:赤(red) / 柄:小ヘッド(small) / ラメ:あり / マーブル:あり / 気泡:なし",
                $"248 既知の好みの整形結果が不一致です: {knownText}");

            var fallback = new WaxCustomerPreference
            {
                ColourId = null,
                HeadId = "custom-head",
                WantsGlitter = false,
                WantsMarble = false,
                WantsBubbleFree = false,
            };
            string fallbackText = WaxCustomerEvaluation.FormatPreference(fallback);
            Require(fallbackText == "色:指定なし / 柄:custom-head / ラメ:なし / マーブル:なし / 気泡:あり",
                $"248 null色/未知柄の好みの整形結果が不一致です: {fallbackText}");
            Require(WaxCustomerEvaluation.FormatPreference(null) == "",
                "248 null の好みで空文字が返りません。");

            string flagPath = Path.Combine(directory, "pref-debug-save.json");
            var flagSave = new WaxProductSave(flagPath);
            state.ShowCustomerPreferenceDebug = true;
            flagSave.Save(state);
            var loadedTrue = flagSave.Load();
            Require(loadedTrue.ShowCustomerPreferenceDebug &&
                WaxCustomerEvaluation.FormatPreferenceForDebug(loadedTrue, known) == knownText,
                "248 好みデバッグ表示フラグ true の保存・復元に失敗しました。");

            loadedTrue.ShowCustomerPreferenceDebug = false;
            flagSave.Save(loadedTrue);
            Require(!flagSave.Load().ShowCustomerPreferenceDebug,
                "248 好みデバッグ表示フラグ false の保存・復元に失敗しました。");

            // 旧セーブ JSON（ShowCustomerPreferenceDebug 欠落）は false で復元される。
            var legacyJson = JObject.Parse(File.ReadAllText(flagPath));
            Require(((JObject)legacyJson["State"]).Remove("ShowCustomerPreferenceDebug"),
                "248 旧セーブ検証用 JSON から ShowCustomerPreferenceDebug を削除できませんでした。");
            File.WriteAllText(flagPath, legacyJson.ToString());
            Require(!flagSave.Load().ShowCustomerPreferenceDebug,
                "248 旧セーブ復元時の好みデバッグ表示フラグが false ではありません。");
            onJudgmentLine?.Invoke("PASS 248 客の好み表示デバッグトグル（整形ヘルパー・保存/復元・旧セーブ既定false）");
        }
    }
}
#endif
