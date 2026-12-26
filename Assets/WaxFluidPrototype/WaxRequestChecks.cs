#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> CreateRequestPieces(WaxProductSave save, string[] colours,
            Func<string, float, bool> reportProgress)
        {
            foreach (string colour in colours)
            {
                foreach (var step in RunFinishedPieceTrial("235a 通常依頼の納品", reportProgress,
                    (demo, _, initial) =>
                    {
                        demo.LoadProductState(save);
                        demo.finishTransactionId = demo.productState.NextTransactionId;
                        Require(demo.TryFinishPiece(), "235a 完成品を確定できません。");
                        // 押印で確定した完成品の色合計を、同じ粒子数の純色にそろえる。
                        var piece = demo.productState.FinishedPieces.Find(p => p.CreatedSeq == demo.finishTransactionId);
                        var sku = WaxShopCatalog.Find(colour);
                        piece.ColourTotals = WaxColorTotals.FromUnits(
                            WaxParticleColor.Palette[sku.PaletteIndex].Units, initial.particles);
                        save.Save(demo.productState);
                    }))
                    yield return step;
            }
        }
    }

    internal static class WaxRequestChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            var initial = WaxRequestCatalog.Current(new WaxProductState());
            Require(initial?.Id == "req-001" && initial.RequiredColourId == "red",
                "235a 初期依頼が req-001（赤）ではありません。");
            onJudgmentLine?.Invoke("PASS 235a 初期依頼は req-001（赤）");

            var red = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 4000);
            var blue = WaxColorTotals.FromUnits(WaxParticleColor.Palette[WaxShopCatalog.Find("blue").PaletteIndex].Units, 1000);
            Require(WaxRequestCatalog.DominantColourId(red + blue) == "red" &&
                WaxRequestCatalog.DominantColourId(blue) == "blue" &&
                WaxRequestCatalog.DominantColourId(WaxColorTotals.Zero) == null,
                "235a 混色・純青・全0の色判定が一致しません。");
            onJudgmentLine?.Invoke("PASS 235a 赤4000＋青1000は赤、純青は青、全0は null");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var colours = new[] { "red", "gold", "blue", "white", "green", "black" };
                foreach (var step in WaxFluidDemo.CreateRequestPieces(save, colours, reportProgress))
                    yield return step;

                var state = save.Load();
                Require(state.FinishedPieces.Count == colours.Length, "235a 検証用の完成品が6個ありません。");
                CheckDelivery(state, save, onJudgmentLine);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckDelivery(WaxProductState state, WaxProductSave save, Action<string> onJudgmentLine)
        {
            var transactions = new WaxProductTransactions(state, save);
            var pieces = state.FinishedPieces.ToArray();
            var progress = state.RequestProgress;
            long money = state.MoneyYen;
            long id = state.NextTransactionId;
            bool Deliver(long transactionId, long pieceId) =>
                WaxRequestDelivery.TryDeliver(state, transactions, transactionId, pieceId);

            string before = WaxProductSave.Snapshot(state);
            Require(!Deliver(id, pieces[2].PieceId) && WaxProductSave.Snapshot(state) == before,
                "235a 赤の依頼に青の完成品を納品した際に状態が変わりました。");
            Require(!Deliver(id, state.NextPieceId) && WaxProductSave.Snapshot(state) == before,
                "235a 存在しない完成品の納品を拒否できませんでした。");
            pieces[0].Location = WaxPieceLocation.Displayed;
            before = WaxProductSave.Snapshot(state);
            Require(!Deliver(id, pieces[0].PieceId) && WaxProductSave.Snapshot(state) == before,
                "235a 展示中の完成品の納品を拒否できませんでした。");
            pieces[0].Location = WaxPieceLocation.Hand;
            onJudgmentLine?.Invoke("PASS 235a 色違い・存在しない完成品・展示中の納品を拒否し、状態を保持");

            Require(Deliver(id, pieces[0].PieceId) && state.FinishedPieces.Count == 5 &&
                !state.FinishedPieces.Contains(pieces[0]) && progress.ClearedRequestIds.SetEquals(new[] { "req-001" }) &&
                progress.UnlockedFeatureIds.SetEquals(new[] { "feature:glitter" }) &&
                progress.CurrentRequestId == "req-002" && WaxRequestCatalog.Current(state)?.Id == "req-002" &&
                state.MoneyYen == money, "235a 赤の納品後の完成品・進行・機能解放・所持金が一致しません。");
            onJudgmentLine?.Invoke("PASS 235a 赤の納品で完成品を除去し、ラメを解放して req-002 に進行、所持金は同額");

            before = WaxProductSave.Snapshot(state);
            Require(!Deliver(id, pieces[0].PieceId) && !Deliver(id, pieces[1].PieceId) &&
                WaxProductSave.Snapshot(state) == before, "235a 同じ取引IDの再送で状態が変わりました。");
            onJudgmentLine?.Invoke("PASS 235a 同じ取引IDで次の依頼に進むことを防止");

            var loaded = save.Load();
            Require(loaded.RequestProgress.CurrentRequestId == progress.CurrentRequestId &&
                WaxRequestCatalog.Current(loaded)?.Id == "req-002" &&
                loaded.RequestProgress.ClearedRequestIds.SetEquals(progress.ClearedRequestIds) &&
                loaded.RequestProgress.UnlockedFeatureIds.SetEquals(progress.UnlockedFeatureIds),
                "235a 保存・読込後の依頼進行が一致しません。");
            onJudgmentLine?.Invoke("PASS 235a 現在の依頼・クリア済み依頼・解放済み機能の保存と読込");

            for (int i = 1; i < pieces.Length; i++)
            {
                string requestId = $"req-{i + 1:000}";
                Require(WaxRequestCatalog.Current(state)?.Id == requestId && Deliver(id + i, pieces[i].PieceId) &&
                    progress.ClearedRequestIds.Contains(requestId) && state.MoneyYen == money,
                    $"235a {requestId} の納品後の進行または所持金が一致しません。");
            }
            Require(WaxRequestCatalog.Current(state) == null && progress.CurrentRequestId == "" &&
                progress.ClearedRequestIds.Count == 6 && state.FinishedPieces.Count == 0 &&
                progress.UnlockedFeatureIds.SetEquals(new[] { "feature:glitter", "feature:mould" }),
                "235a 全依頼クリア後の進行または機能解放が一致しません。");
            onJudgmentLine?.Invoke("PASS 235a 6件を順にクリアし、全機能を解放して依頼終了");
        }
    }
}
#endif
