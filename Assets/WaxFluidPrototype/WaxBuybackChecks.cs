#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> CreateBuybackPieces(WaxProductSave save,
            Func<string, float, bool> reportProgress)
        {
            for (int i = 0; i < 3; i++)
            {
                foreach (var step in RunFinishedPieceTrial("234b 完成品の簡易買取", reportProgress,
                    (demo, _, _) =>
                    {
                        // 各回の押印で作った完成品を、同じセーブに順番に確定する。
                        demo.LoadProductState(save);
                        demo.finishTransactionId = demo.productState.NextTransactionId;
                        Require(demo.TryFinishPiece(), "234b 完成品を確定できません。");
                    }))
                    yield return step;
                if (save.Generation != i + 1) yield break;
            }
        }
    }

    internal static class WaxBuybackChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                foreach (var step in WaxFluidDemo.CreateBuybackPieces(save, reportProgress))
                    yield return step;

                var state = save.Load();
                Require(state.FinishedPieces.Count == 3, "234b 検証用の完成品が3個ありません。");
                var first = state.FinishedPieces[0];
                var second = state.FinishedPieces[1];
                var displayed = state.FinishedPieces[2];
                displayed.Location = WaxPieceLocation.Displayed;
                var transactions = new WaxProductTransactions(state, save);
                long initialMoney = state.MoneyYen;
                long transactionId = state.NextTransactionId;
                bool Sell(long id, long pieceId) => WaxBuyback.TrySellPiece(state, transactions, id, pieceId);

                string before = WaxProductSave.Snapshot(state);
                Require(!Sell(transactionId, displayed.PieceId) && WaxProductSave.Snapshot(state) == before,
                    "234b 展示中の完成品の買取を拒否できませんでした。");
                Require(!Sell(transactionId, state.NextPieceId) && WaxProductSave.Snapshot(state) == before,
                    "234b 存在しない完成品の買取を拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 234b 展示中・存在しない完成品の買取を拒否");

                Require(Sell(transactionId, first.PieceId) && state.MoneyYen == initialMoney + 150 &&
                    state.FinishedPieces.Count == 2 && !state.FinishedPieces.Contains(first),
                    "234b 手元の完成品の除去または150円の入金に失敗しました。");
                onJudgmentLine?.Invoke("PASS 234b 手元の完成品を1個売却し150円を入金");

                before = WaxProductSave.Snapshot(state);
                Require(!Sell(transactionId, first.PieceId) && !Sell(transactionId, second.PieceId) &&
                    WaxProductSave.Snapshot(state) == before, "234b 同じ取引IDの再送で状態が変わりました。");
                onJudgmentLine?.Invoke("PASS 234b 同じ取引IDの再送で二重払いを防止");

                Require(Sell(transactionId + 1, second.PieceId) && state.MoneyYen == initialMoney + 300 &&
                    state.FinishedPieces.Count == 1 && state.FinishedPieces[0].PieceId == displayed.PieceId,
                    "234b 2個目の売却後の所持金または完成品が一致しません。");
                onJudgmentLine?.Invoke("PASS 234b 別の取引IDで2個目を売却し合計300円を入金");

                Require(WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                    "234b 保存と読込の往復で売却後の製品状態が変わりました。");
                onJudgmentLine?.Invoke("PASS 234b 売却後の完成品と所持金の保存・読込");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
#endif
