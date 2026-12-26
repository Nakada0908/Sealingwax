#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunDisplayChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            return RunFinishedPieceTrial("236a 完成品の展示・取り下げ", reportProgress,
                (demo, save, initial) =>
                {
                    Require(demo.TryFinishPiece() && demo.productState.FinishedPieces.Count == initial.pieces + 1,
                        "236a 完成品を確定できません。");
                    var piece = demo.productState.FinishedPieces[initial.pieces];
                    WaxDisplayChecks.CheckDisplay(demo.productState, save, piece, onJudgmentLine);
                });
        }
    }

    internal static class WaxDisplayChecks
    {
        internal static void CheckDisplay(WaxProductState state, WaxProductSave save, WaxFinishedPiece piece,
            Action<string> onJudgmentLine)
        {
            var transactions = new WaxProductTransactions(state, save);
            long displayId = state.NextTransactionId;
            long undisplayId = displayId + 1;
            long redisplayId = undisplayId + 1;
            bool Display(long id) => WaxDisplay.TryDisplay(state, transactions, id, piece.PieceId);
            bool Undisplay(long id) => WaxDisplay.TryUndisplay(state, transactions, id, piece.PieceId);

            string before = WaxProductSave.Snapshot(state);
            Require(!Undisplay(displayId) &&
                !WaxDisplay.TryDisplay(state, transactions, displayId, state.NextPieceId) &&
                !WaxDisplay.TryUndisplay(state, transactions, displayId, state.NextPieceId) &&
                WaxProductSave.Snapshot(state) == before,
                "236a 手元の完成品の取り下げまたは存在しない完成品の操作を拒否できませんでした。");
            onJudgmentLine?.Invoke("PASS 236a 手元の完成品の取り下げと存在しない完成品の展示・取り下げを拒否");

            Require(piece.Location == WaxPieceLocation.Hand && Display(displayId) &&
                piece.Location == WaxPieceLocation.Displayed, "236a 完成品を展示できません。");
            onJudgmentLine?.Invoke("PASS 236a 手元の完成品を展示");

            before = WaxProductSave.Snapshot(state);
            Require(!Display(undisplayId) &&
                !WaxBuyback.TrySellPiece(state, transactions, undisplayId, piece.PieceId) &&
                WaxProductSave.Snapshot(state) == before,
                "236a 展示中の完成品の重複展示または簡易買取を拒否できませんでした。");
            onJudgmentLine?.Invoke("PASS 236a 展示中の完成品の重複展示と簡易買取を拒否");

            Require(Undisplay(undisplayId) && piece.Location == WaxPieceLocation.Hand,
                "236a 完成品を手元に戻せません。");
            before = WaxProductSave.Snapshot(state);
            Require(!Display(displayId) && WaxProductSave.Snapshot(state) == before,
                "236a 展示の取引IDの再送で状態が変わりました。");
            Require(Display(redisplayId) && piece.Location == WaxPieceLocation.Displayed,
                "236a 完成品を再展示できません。");
            before = WaxProductSave.Snapshot(state);
            Require(!Undisplay(undisplayId) && WaxProductSave.Snapshot(state) == before,
                "236a 取り下げの取引IDの再送で状態が変わりました。");
            onJudgmentLine?.Invoke("PASS 236a 取り下げと再展示、展示・取り下げの取引IDの再送を拒否");

            var loaded = save.Load().FinishedPieces.Find(p => p.PieceId == piece.PieceId);
            Require(loaded != null && loaded.Location == WaxPieceLocation.Displayed,
                "236a 保存・読込後に完成品の展示状態が保たれていません。");
            onJudgmentLine?.Invoke("PASS 236a 保存・読込後も完成品の展示状態を保持");
        }
    }
}
#endif
