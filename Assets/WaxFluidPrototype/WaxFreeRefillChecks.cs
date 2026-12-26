#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxFreeRefillChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ワックスの無料補充", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 300, UnlockedColourIds = { "red", "blue" } };
                var transactions = new WaxProductTransactions(state, save);
                bool Refill(long id, string colourId)
                    => WaxFreeRefill.TryRefill(state, transactions, id, colourId);

                string before = WaxProductSave.Snapshot(state);
                Require(!Refill(1, "red") && WaxProductSave.Snapshot(state) == before,
                    "234a 所持金300円で補充を拒否できませんでした。");
                state.MoneyYen = 299;
                before = WaxProductSave.Snapshot(state);
                Require(!Refill(1, "blue") && !Refill(1, "gold") && WaxProductSave.Snapshot(state) == before,
                    "234a 解放済みの青または未解放の金を補充できました。");
                onJudgmentLine?.Invoke("PASS 234a 所持金の閾値と対象色・解放条件");

                Require(Refill(1, "red") && state.MoneyYen == 299 && state.Lots.Count == 1 && state.NextLotId == 2,
                    "234a 所持金299円での赤の補充、残高またはロット件数が不一致です。");
                var red = state.Lots[0];
                Require(red.AmountGrams == 1.5m && red.ColourTotals == WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000) &&
                    red.ShapeId == WaxShopCatalog.ShapeId && red.KindRatios[WaxShopCatalog.Kind] == 1m &&
                    red.GlitterKind == WaxShopCatalog.GlitterKind && red.GlitterUnits == WaxShopCatalog.GlitterUnits &&
                    red.IsReuse == WaxShopCatalog.IsReuse, "234a 赤の補充量、色合計またはロット属性が不一致です。");
                before = WaxProductSave.Snapshot(state);
                Require(!Refill(2, "red") && WaxProductSave.Snapshot(state) == before,
                    "234a 赤の在庫が1.5gある状態で補充できました。");
                onJudgmentLine?.Invoke("PASS 234a 赤の無料補充と1作品分の上限");

                // 在庫を減らして、再送が在庫の上限だけで拒否される状況を避ける。
                Require(red.TryConsume(0.9m) && red.AmountGrams == 0.6m, "234a 赤の在庫を0.6gにできませんでした。");
                before = WaxProductSave.Snapshot(state);
                Require(!Refill(1, "red") && WaxProductSave.Snapshot(state) == before,
                    "234a 同じ取引IDの再送で状態が変わりました。");
                Require(Refill(2, "red") && state.MoneyYen == 299 && state.Lots.Count == 2 &&
                    state.Lots[1].AmountGrams == 0.9m && red.AmountGrams + state.Lots[1].AmountGrams == 1.5m &&
                    state.Lots[1].ColourTotals == WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 3000),
                    "234a 赤の不足分0.9gの補充結果が不一致です。");
                Require(!Refill(3, "red"), "234a 複数ロットの赤の在庫を合計できませんでした。");
                onJudgmentLine?.Invoke("PASS 234a 再送の拒否と赤の不足分0.9gの補充");

                state.MoneyYen = 100;
                state.UnlockedColourIds.Add("gold");
                Require(Refill(3, "gold") && state.MoneyYen == 100 && state.Lots.Count == 3 &&
                    state.Lots[2].AmountGrams == 1.5m &&
                    state.Lots[2].ColourTotals == WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 5000),
                    "234a 所持金100円での金の補充量、色合計または残高が不一致です。");
                onJudgmentLine?.Invoke("PASS 234a 金の無料補充");

                Require(WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                    "234a 保存と読込の往復でロットまたは所持金を含む製品状態が変わりました。");
                onJudgmentLine?.Invoke("PASS 234a 補充結果の保存と読込");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
#endif
