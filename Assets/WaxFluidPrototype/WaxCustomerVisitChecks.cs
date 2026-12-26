#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxCustomerVisitChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 1000 };
                var piece = CreatePiece(1);
                state.FinishedPieces.Add(piece);
                var transactions = new WaxProductTransactions(state, save);
                var matching = new WaxCustomerPreference
                {
                    ColourId = "red", HeadId = "rose", WantsBubbleFree = true,
                };
                var different = new WaxCustomerPreference
                {
                    ColourId = "blue", HeadId = "star", WantsGlitter = true, WantsMarble = true,
                };

                bool Visit(long id, long pieceId, WaxCustomerPreference preference, out WaxVisitOutcome outcome)
                    => WaxCustomerVisit.TryRunVisit(state, transactions, id, pieceId, preference, true, out outcome);

                piece.Location = WaxPieceLocation.Hand;
                Require(!Visit(1, 1, matching, out var hand) && hand == null,
                    "236c 手元の完成品への来店を拒否できませんでした。");
                piece.Location = WaxPieceLocation.Displayed;
                Require(!Visit(1, 2, matching, out var missing) && missing == null &&
                    !Visit(1, 1, null, out var noPreference) && noPreference == null &&
                    state.SaleRollCounter == 0 && state.MoneyYen == 1000 && save.Generation == 0,
                    "236c 存在しない完成品または好みが指定されていない来店の扱いが不正です。");
                onJudgmentLine?.Invoke("PASS 236c 手元・存在しない完成品・好み未指定の来店を拒否");

                int roll = FindRoll(state, piece, 80, 100);
                long counter = state.SaleRollCounter;
                Require(Visit(1, 1, different, out var declined) && !declined.Sold &&
                    declined.Matches == 0 && declined.PurchaseProbabilityPercent == 80 &&
                    declined.PriceYen == 300 && declined.RollPercent == roll &&
                    state.FinishedPieces.Count == 1 && state.FinishedPieces[0] == piece &&
                    piece.Location == WaxPieceLocation.Displayed && state.MoneyYen == 1000 &&
                    state.SaleRollCounter == counter + 1,
                    "236c 購入不成立時の評価・抽選・製品状態が一致しません。");
                onJudgmentLine?.Invoke("PASS 236c 合致0件・確率80%の不成立で展示と所持金を維持し抽選を1回進行");

                Require(save.Load().SaleRollCounter == state.SaleRollCounter,
                    "236c 保存・読込で抽選カウンタが変わりました。");
                onJudgmentLine?.Invoke("PASS 236c 抽選カウンタの保存・読込");

                // 作品が残っている状態で再送し、取引IDによる拒否を確認する。
                string before = WaxProductSave.Snapshot(state);
                Require(!Visit(1, 1, matching, out var duplicate) && duplicate == null &&
                    WaxProductSave.Snapshot(state) == before && save.Generation == 1,
                    "236c 同じ取引IDの再送で状態が変わりました。");
                onJudgmentLine?.Invoke("PASS 236c 同じ取引IDの再送で抽選カウンタと所持金を維持");

                roll = FindRoll(state, piece, 0, 95);
                counter = state.SaleRollCounter;
                Require(Visit(2, 1, matching, out var sold) && sold.Sold &&
                    sold.Matches == 5 && sold.PurchaseProbabilityPercent == 95 &&
                    sold.PriceYen == 800 && sold.RollPercent == roll &&
                    state.FinishedPieces.Count == 0 && state.MoneyYen == 1800 &&
                    state.SaleRollCounter == counter + 1 &&
                    WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                    "236c 売却時の評価・抽選・入金または保存結果が一致しません。");
                onJudgmentLine?.Invoke("PASS 236c 全合致・確率95%の売却で作品を除去し800円を入金して抽選を1回進行");

                CheckReload(directory, different);
                onJudgmentLine?.Invoke("PASS 236c 途中で保存・読込を挟んだ場合も抽選値と売却結果が全件一致");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            yield break;
        }

        private static WaxFinishedPiece CreatePiece(long id) => new WaxFinishedPiece
        {
            PieceId = id,
            CreatedSeq = id,
            HeadId = "rose",
            ColourTotals = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 1000),
            Location = WaxPieceLocation.Displayed,
        };

        private static int FindRoll(WaxProductState state, WaxFinishedPiece piece, int min, int max)
        {
            for (int i = 0; i < 1000; i++)
            {
                int roll = WaxCustomerVisit.RollPercent(state, piece);
                if (roll >= min && roll < max) return roll;
                state.SaleRollCounter++;
            }
            throw new InvalidOperationException("236c 条件に合う抽選値が見つかりません。");
        }

        private static void CheckReload(string directory, WaxCustomerPreference preference)
        {
            const int visits = 16;
            var initial = new WaxProductState();
            for (int id = 1; id <= visits; id++) initial.FinishedPieces.Add(CreatePiece(id));

            var continuousSave = new WaxProductSave(Path.Combine(directory, "continuous.json"));
            var reloadSave = new WaxProductSave(Path.Combine(directory, "reload.json"));
            continuousSave.Save(initial);
            reloadSave.Save(initial);
            var continuous = continuousSave.Load();
            var reloaded = reloadSave.Load();
            var continuousTransactions = new WaxProductTransactions(continuous, continuousSave);
            var reloadTransactions = new WaxProductTransactions(reloaded, reloadSave);

            for (int id = 1; id <= visits; id++)
            {
                if (id == visits / 2 + 1)
                {
                    reloaded = reloadSave.Load();
                    reloadTransactions = new WaxProductTransactions(reloaded, reloadSave);
                }
                Require(WaxCustomerVisit.TryRunVisit(continuous, continuousTransactions, id, id,
                        preference, true, out var expected) &&
                    WaxCustomerVisit.TryRunVisit(reloaded, reloadTransactions, id, id,
                        preference, true, out var actual) &&
                    actual.RollPercent == expected.RollPercent && actual.Sold == expected.Sold,
                    $"236c {id}回目の抽選値または売却結果が一致しません。");
            }
        }
    }
}
#endif
