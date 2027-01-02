#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxShopPurchaseChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("共通SKUと色の購入", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 1_000, UnlockedColourIds = { "red", "gold" } };
                var transactions = new WaxProductTransactions(state, save);
                bool Buy(long id, string colourId, int bags)
                    => WaxShopPurchase.TryBuyColour(state, transactions, id, colourId, bags);

                var red = WaxShopPurchase.TotalsForGrams(WaxParticleColor.RedUnits, WaxShopCatalog.BagGrams);
                Require(WaxShopPurchase.PriceFor("red", 1) == 450 &&
                    Buy(1, "red", 1) && state.MoneyYen == 550 && state.Lots.Count == 1,
                    "237a 赤1袋の価格、残高またはロット件数が不一致です。");
                var lot = state.Lots[0];
                Require(lot.LotId == 1 && lot.AmountGrams == WaxShopCatalog.BagGrams && lot.ColourTotals == red &&
                    lot.ShapeId == "octagon" && lot.KindRatios[WaxKind.Tenacious] == 1m &&
                    lot.GlitterKind == WaxGlitterKind.None && lot.GlitterUnits == 0 && !lot.IsReuse,
                    "237a 赤1袋の量、色合計または属性が不一致です。");

                long? remaining = state.MoneyYen - WaxShopPurchase.PriceFor("red", 1);
                Require(Buy(2, "red", 1) && state.MoneyYen == remaining &&
                    state.Lots.Count == 1 && state.NextLotId == 2 &&
                    lot.AmountGrams == WaxShopCatalog.BagGrams * 2 && lot.ColourTotals == red + red,
                    "237a 赤の追加購入後の残高または既存ロットへの合算が不一致です。");
                onJudgmentLine?.Invoke("PASS 237a 赤1袋（50g）の購入と追加購入の合算");

                string before = WaxProductSave.Snapshot(state);
                Require(!Buy(3, "gold", 100) && !Buy(4, "white", 1) &&
                    !Buy(5, "unknown", 1) && !Buy(6, "red", 0) &&
                    WaxProductSave.Snapshot(state) == before,
                    "237a 残高不足、未解放色、不正な色IDまたは袋数0の購入を拒否できませんでした。");
                Require(!Buy(2, "red", 1) && WaxProductSave.Snapshot(state) == before,
                    "237a 同じ取引IDの再送で状態が変わりました。");
                onJudgmentLine?.Invoke("PASS 237a 購入条件の検証と二重適用防止");

                var loaded = save.Load();
                Require(loaded.MoneyYen == state.MoneyYen && loaded.Lots.Count == 1 &&
                    loaded.Lots[0].AmountGrams == lot.AmountGrams && loaded.Lots[0].ColourTotals == lot.ColourTotals,
                    "237a 読込後の残高、ロットの量または色合計が不一致です。");
                onJudgmentLine?.Invoke("PASS 237a 購入結果の保存と読込");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
#endif
