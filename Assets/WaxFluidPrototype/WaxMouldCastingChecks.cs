#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxMouldCastingChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("モールド鋳造と在庫への反映", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                long price = WaxBalance.Current.MouldPriceSphereYen;
                var state = new WaxProductState { MoneyYen = price - 1 };
                var transactions = new WaxProductTransactions(state, save);
                var colours = new WaxColorTotals(12_000_000_000, 8_000_000_000, 4_000_000_000);
                var ratios = new Dictionary<WaxKind, decimal>
                {
                    [WaxKind.Tenacious] = 0.6m,
                    [WaxKind.GlueGun] = 0.4m
                };

                bool Start(long id, string shape, decimal grams)
                    => WaxMouldCasting.StartCast(state, transactions, id, shape, grams, colours,
                        ratios, WaxGlitterKind.Aurora, 123);

                void Reject(Func<bool> operation, string message)
                {
                    string before = WaxProductSave.Snapshot(state);
                    Require(!operation() && WaxProductSave.Snapshot(state) == before, message);
                }

                Reject(() => Start(1, "sphere", 1.5m), "269 未所持の球体で鋳造を開始できました。");
                Reject(() => WaxMouldPurchase.TryBuyMould(state, transactions, 1, "sphere"),
                    "269 残高不足の購入を拒否できませんでした。");
                state.MoneyYen = price * 2;
                Require(WaxMouldPurchase.TryBuyMould(state, transactions, 1, "sphere") &&
                    state.MoneyYen == price && state.OwnedMouldIds.Contains("sphere"),
                    "269 球体モールドの購入、価格または所有状態が不一致です。");
                Reject(() => WaxMouldPurchase.TryBuyMould(state, transactions, 2, "sphere"),
                    "269 球体モールドの二重購入を拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 269 球体モールドの購入、残高不足と二重購入の拒否");

                Reject(() => Start(2, "sphere", 0.4m), "269 0.3g の倍数でない量を拒否できませんでした。");
                Reject(() => Start(2, "sphere", 0m), "269 量がゼロの鋳造を拒否できませんでした。");
                Reject(() => Start(2, "sphere", -0.3m), "269 負の量の鋳造を拒否できませんでした。");
                Require(Start(2, "sphere", 1.5m) && state.Lots.Count == 0,
                    "269 球体の鋳造開始または開始時の在庫が不正です。");
                ratios.Clear();
                var session = state.CastSession;
                Require(session != null && session.ShapeId == "sphere" && session.AmountGrams == 1.5m &&
                    session.PieceCount == 5 && session.ColourTotals == colours && session.KindRatios.Count == 2 &&
                    session.KindRatios[WaxKind.Tenacious] == 0.6m && session.KindRatios[WaxKind.GlueGun] == 0.4m &&
                    session.GlitterKind == WaxGlitterKind.Aurora && session.GlitterUnits == 123,
                    "269 鋳造セッションの内容または種類比率のコピーが不一致です。");
                Reject(() => Start(3, "octagon", 0.3m), "269 鋳造中の再開始を拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 269 未所持の形、不正な量と重複開始の拒否、セッションの保持");

                string snapshot = WaxProductSave.Snapshot(state);
                state = save.Load();
                transactions = new WaxProductTransactions(state, save);
                Require(WaxProductSave.Snapshot(state) == snapshot,
                    "269 保存と読込で鋳造セッションを含む製品状態が変わりました。");
                Require(WaxMouldCasting.CompleteCast(state, transactions, 3) &&
                    state.CastSession == null && state.Lots.Count == 1,
                    "269 読込後の鋳造完了、セッションの消去または在庫件数が不正です。");
                CheckLot(state.Lots[0], session, 1, "sphere", false);
                Reject(() => WaxMouldCasting.CompleteCast(state, transactions, 4),
                    "269 二重完了を拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 269 セッションの保存と読込、球体の鋳造完了と二重完了の拒否");

                ratios = session.KindRatios;
                Reject(() => Start(2, "sphere", 1.5m), "269 確定済みの取引IDで再開始できました。");
                Require(Start(4, "sphere", 1.5m) && WaxMouldCasting.CancelCast(state, transactions, 5) &&
                    state.CastSession == null && state.Lots.Count == 2,
                    "269 鋳造取消、セッションの消去または在庫件数が不正です。");
                CheckLot(state.Lots[1], session, 2, "octagon", true);
                Reject(() => WaxMouldCasting.CancelCast(state, transactions, 6),
                    "269 セッションのない取消を拒否できませんでした。");
                Require(Start(6, "octagon", 0.3m) && state.CastSession.PieceCount == 1,
                    "269 既定の八角形で鋳造を開始できませんでした。");
                onJudgmentLine?.Invoke("PASS 269 取引IDの再送防止、取消時の再利用ロットと既定形での開始");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckLot(WaxLot lot, WaxMouldCastSession session, long lotId, string shapeId, bool isReuse)
        {
            Require(lot.LotId == lotId && lot.ShapeId == shapeId && lot.IsReuse == isReuse &&
                lot.AmountGrams == session.AmountGrams && lot.ColourTotals == session.ColourTotals &&
                lot.KindRatios.Count == session.KindRatios.Count &&
                session.KindRatios.All(pair => lot.KindRatios.TryGetValue(pair.Key, out decimal ratio) &&
                    ratio == pair.Value) &&
                lot.GlitterKind == session.GlitterKind && lot.GlitterUnits == session.GlitterUnits,
                "269 在庫ロットのID、形、再利用状態または組成が不一致です。");
        }
    }
}
#endif
