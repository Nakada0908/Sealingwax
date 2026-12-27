#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxProductFoundationChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("製品レイヤー基盤", 0f) == true) yield break;
            CheckLots();
            onJudgmentLine?.Invoke("PASS 232 ロットの合算・消費・分割と色、ラメの総量");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, WaxProductSave.FileName);
            Directory.CreateDirectory(directory);
            try
            {
                CheckSave(path);
                onJudgmentLine?.Invoke("PASS 232 全項目の保存と読込、世代、ID、バックアップ復旧");
                CheckTransactions(Path.Combine(directory, "transactions.json"));
                onJudgmentLine?.Invoke("PASS 232 取引の確定と再読込後の二重適用防止");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            Require(!Directory.Exists(directory), "232 一時保存先が残っています。");
        }

        internal static IEnumerable<object> RunSaveRetryCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("製品セーブの再試行", 0f) == true) yield break;
            int attempts = 0;
            WaxProductSave.RetrySave(() =>
            {
                if (++attempts <= 2) throw new IOException();
            }, () => false);
            Require(attempts == 3, "253 一時的な IOException から3回目で復旧できません。");
            onJudgmentLine?.Invoke("PASS 253 一時的な IOException の後に3回目で成功");

            CheckRetryFailure(new IOException(), 5);
            CheckRetryFailure(new InvalidOperationException(), 1);
            onJudgmentLine?.Invoke("PASS 253 IOException は5回、その他の例外は1回で伝播");

            attempts = 0;
            bool saved = false;
            WaxProductSave.RetrySave(() =>
            {
                attempts++;
                saved = true;
                throw new IOException();
            }, () => saved);
            Require(attempts == 1, "253 保存済みの操作を再実行しました。");
            onJudgmentLine?.Invoke("PASS 253 保存済みの操作は再実行しない");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                CheckSave(Path.Combine(directory, WaxProductSave.FileName));
                onJudgmentLine?.Invoke("PASS 253 保存と読込の状態一致、前世代のバックアップ復旧");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckRetryFailure(Exception failure, int expectedAttempts)
        {
            int attempts = 0;
            try
            {
                WaxProductSave.RetrySave(() =>
                {
                    attempts++;
                    throw failure;
                }, () => false);
            }
            catch (Exception error) when (error == failure)
            {
                Require(attempts == expectedAttempts,
                    $"253 {failure.GetType().Name} の試行回数が {attempts} 回でした。");
                return;
            }
            throw new InvalidOperationException($"253 {failure.GetType().Name} が伝播しませんでした。");
        }

        private static WaxLot CreateLot(long id, long glitter)
        {
            var colour = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.ParticlesPerBead);
            return new WaxLot(id, "bead", WaxBeadMelting.GramsPerBead, colour,
                WaxKind.GlitterTenacious, WaxGlitterKind.Gold, glitter, true);
        }

        private static void CheckLots()
        {
            var lot = CreateLot(1, 1001);
            var other = CreateLot(2, 2002);
            var total = lot.ColourTotals + other.ColourTotals;
            decimal grams = lot.AmountGrams + other.AmountGrams;
            Require(lot.Add(other) && lot.AmountGrams == grams && lot.ColourTotals == total &&
                lot.GlitterUnits == 3003 && lot.GlitterConcentration == 3003m / 2000m &&
                lot.MeanColor.Equals(total.MeanColor(2000)), "232 合算後の総量、平均色またはラメ濃度が不一致です。");

            var part = lot.Split(3, 0.15m);
            Require(part != null && part.LotId == 3 && lot.LotId == 1 &&
                part.AmountGrams == 0.15m && lot.AmountGrams + part.AmountGrams == grams &&
                lot.ColourTotals + part.ColourTotals == total && lot.GlitterUnits + part.GlitterUnits == 3003,
                "232 分割で総量が変わりました。");

            var state = new WaxProductState();
            state.Lots.Add(lot);
            var before = WaxProductSave.Snapshot(state);
            Require(!lot.TryConsume(grams) && !lot.Add(other) && before == WaxProductSave.Snapshot(state),
                "232 過剰消費または色合計が異なるロットの合算で状態が変わりました。");

            Require(lot.TryConsume(0.3m) && lot.AmountGrams + part.AmountGrams + 0.3m == grams &&
                lot.ColourTotals + part.ColourTotals + other.ColourTotals == total,
                "232 部分消費後の量または色が不一致です。");
            Require(lot.TryConsume(lot.AmountGrams) && lot.AmountGrams == 0m &&
                lot.ColourTotals.IsZero && lot.GlitterUnits == 0, "232 全量消費後に残量があります。");
        }

        private static void CheckSave(string path)
        {
            var save = new WaxProductSave(path);
            var state = save.Load();
            Require(save.Generation == 0 && state.Lots.Count == 0, "232 新規状態の読込に失敗しました。");
            state.MoneyYen = 5_000_000_001L;
            state.NextLotId = 12;
            state.NextPieceId = 23;
            state.NextTransactionId = 34;
            state.Lots.Add(CreateLot(state.NextLotId++, 3_000_000_001L));
            state.FinishedPieces.Add(new WaxFinishedPiece
            {
                PieceId = state.NextPieceId++, HeadId = "rose", SizeMm = 24.75f,
                ColourTotals = state.Lots[0].ColourTotals, MarbleSeed = 123,
                GlitterKind = WaxGlitterKind.Silver, Location = WaxPieceLocation.Displayed, CreatedSeq = 42
            });
            state.UnlockedColourIds.Add("red");
            state.OwnedHeadIds.Add("rose");
            state.EquippedHeadId = "rose";
            state.OwnedMouldIds.Add("round");
            state.TutorialCompleted = true;
            state.FirstGrantDone = true;
            state.RequestProgress.CurrentRequestId = "second";
            state.RequestProgress.ClearedRequestIds.Add("first");
            state.RequestProgress.UnlockedFeatureIds.Add("shop");
            state.RandomShopState.AssortmentIds.AddRange(new[] { "gold", "red" });
            state.RandomShopState.RemainingSets = 2;
            state.RandomShopState.GameDay = 7;
            var recipe = new WaxRecipe { Name = "金", ColourTotals = WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits) };
            Require(state.TryAddRecipe(recipe), "232 レシピを追加できません。");
            long transactionId = state.NextTransactionId++;
            state.RecordCommit(transactionId);

            save.Save(state);
            Require(save.Generation == 1, "232 初回の保存世代が不一致です。");
            state.MoneyYen++;
            save.Save(state);
            var reader = new WaxProductSave(path);
            var loaded = reader.Load();
            Require(save.Generation == 2 && reader.Generation == 2, "232 保存世代が進んでいません。");
            CheckState(state, loaded);
            Require(loaded.IsCommitted(transactionId), "232 確定済み取引IDが復元されていません。");
            Require(loaded.NextLotId++ > loaded.Lots.Single().LotId &&
                loaded.NextPieceId++ > loaded.FinishedPieces.Single().PieceId &&
                !loaded.IsCommitted(loaded.NextTransactionId++), "232 再読込後のIDが衝突しました。");

            File.WriteAllText(path, "{");
            var backup = reader.Load();
            Require(reader.Generation == 1 && backup.MoneyYen == state.MoneyYen - 1,
                "232 前世代のバックアップを復旧できません。");
        }

        private static void CheckState(WaxProductState expected, WaxProductState actual)
        {
            Require(actual.MoneyYen == expected.MoneyYen && actual.NextLotId == expected.NextLotId &&
                actual.NextPieceId == expected.NextPieceId && actual.NextTransactionId == expected.NextTransactionId &&
                actual.TutorialCompleted == expected.TutorialCompleted && actual.FirstGrantDone == expected.FirstGrantDone &&
                actual.UnlockedColourIds.SetEquals(expected.UnlockedColourIds) &&
                actual.OwnedHeadIds.SetEquals(expected.OwnedHeadIds) && actual.EquippedHeadId == expected.EquippedHeadId &&
                actual.OwnedMouldIds.SetEquals(expected.OwnedMouldIds), "232 所持・解放状態またはIDが不一致です。");

            var lot = actual.Lots.Single();
            var source = expected.Lots.Single();
            Require(lot.LotId == source.LotId && lot.ShapeId == source.ShapeId &&
                lot.AmountGrams == source.AmountGrams && lot.ColourTotals == source.ColourTotals &&
                lot.KindRatios.Single().Equals(source.KindRatios.Single()) && lot.GlitterKind == source.GlitterKind &&
                lot.GlitterUnits == source.GlitterUnits && lot.IsReuse == source.IsReuse, "232 ロットが不一致です。");

            var piece = actual.FinishedPieces.Single();
            var original = expected.FinishedPieces.Single();
            Require(piece.PieceId == original.PieceId && piece.HeadId == original.HeadId &&
                piece.SizeMm == original.SizeMm && piece.ColourTotals == original.ColourTotals &&
                piece.MarbleSeed == original.MarbleSeed && piece.GlitterKind == original.GlitterKind &&
                piece.Location == original.Location && piece.CreatedSeq == original.CreatedSeq,
                "232 完成品が不一致です。");
            var recipe = actual.Recipes.Single();
            Require(recipe.Name == expected.Recipes.Single().Name &&
                recipe.ColourTotals == expected.Recipes.Single().ColourTotals, "232 レシピが不一致です。");

            var progress = actual.RequestProgress;
            var shop = actual.RandomShopState;
            Require(progress.CurrentRequestId == expected.RequestProgress.CurrentRequestId &&
                progress.ClearedRequestIds.SetEquals(expected.RequestProgress.ClearedRequestIds) &&
                progress.UnlockedFeatureIds.SetEquals(expected.RequestProgress.UnlockedFeatureIds) &&
                shop.AssortmentIds.SequenceEqual(expected.RandomShopState.AssortmentIds) &&
                shop.RemainingSets == expected.RandomShopState.RemainingSets &&
                shop.GameDay == expected.RandomShopState.GameDay, "232 依頼進捗またはショップ状態が不一致です。");
        }

        private static void CheckTransactions(string path)
        {
            var save = new WaxProductSave(path);
            var state = save.Load();
            long id = state.NextTransactionId++;
            var transactions = new WaxProductTransactions(state, save);
            Require(!transactions.TryCommit(id, () => false) && !state.IsCommitted(id) && !File.Exists(path),
                "232 失敗した取引が確定しました。");
            int calls = 0;
            bool Apply()
            {
                calls++;
                state.MoneyYen += 100;
                return true;
            }

            Require(transactions.TryCommit(id, Apply) && !transactions.TryCommit(id, Apply) &&
                calls == 1 && state.MoneyYen == 100 && save.Generation == 1, "232 取引を二重に適用しました。");
            var loaded = save.Load();
            var replay = new WaxProductTransactions(loaded, save);
            Require(!replay.TryCommit(id, Apply) && calls == 1 && loaded.MoneyYen == 100 && save.Generation == 1,
                "232 再読込後に取引を再適用しました。");
        }
    }
}
#endif
