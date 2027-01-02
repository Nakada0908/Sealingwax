#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxShopExtendedChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("商品拡張・特注色・種類買い・モールド購入", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 3_000 };
                var transactions = new WaxProductTransactions(state, save);
                bool BuyCustom(long id, Color colour, int pieces)
                    => WaxCustomColourPurchase.TryBuyCustomColour(state, transactions, id, colour, pieces);
                bool BuyMould(long id, string mouldId)
                    => WaxMouldPurchase.TryBuyMould(state, transactions, id, mouldId);

                Require(WaxTutorial.TryInitializeNewGame(state, transactions, 1),
                    "237b 初期化に失敗しました。");
                long balance = state.MoneyYen;
                Require(!WaxShopPurchase.TryBuyColour(state, transactions, 2, "pink", 1) &&
                    state.MoneyYen == balance && state.Lots.Count == 0,
                    "237b 解放前のピンクの購入を拒否できませんでした。");
                Require(WaxTutorial.TryCompleteTutorial(state, transactions, 3) &&
                    WaxShopPurchase.TryBuyColour(state, transactions, 4, "pink", 1) &&
                    state.MoneyYen == balance - 500 && state.Lots.Count == 1 &&
                    state.Lots[0].AmountGrams == WaxShopCatalog.BagGrams &&
                    state.Lots[0].ColourTotals == WaxShopPurchase.TotalsForGrams(WaxParticleColor.Palette[6].Units, WaxShopCatalog.BagGrams),
                    "237b 付与後のピンク1袋の購入、残高または色合計が不一致です。");
                onJudgmentLine?.Invoke("PASS 237b ピンクの解放前の拒否と付与後の1袋購入");

                var colour = new Color(1f, 0.5f, 0f);
                balance = state.MoneyYen;
                Require(BuyCustom(5, colour, 5) && state.MoneyYen == balance - 500 && state.Lots.Count == 2,
                    "237b 特注色5粒の購入、残高またはロット件数が不一致です。");
                var custom = state.Lots[1];
                Require(custom.AmountGrams == 1.5m && custom.ShapeId == "octagon" &&
                    custom.KindRatios.Count == 1 && custom.KindRatios[WaxKind.Tenacious] == 1m &&
                    custom.ColourTotals == WaxColorTotals.FromUnits(WaxParticleColor.ToUnits(colour), 5000),
                    "237b 特注色の量、形、種類または色合計が不一致です。");
                string before = WaxProductSave.Snapshot(state);
                Require(!BuyCustom(6, Color.black, 5) && !BuyCustom(7, new Color(1.1f, 0f, 0f), 5) &&
                    !BuyCustom(8, new Color(1f, float.NaN, 0f), 5) && !BuyCustom(9, colour, 0) &&
                    !BuyCustom(10, colour, 100) && WaxProductSave.Snapshot(state) == before,
                    "237b 特注色の不正な色、個数0または残高不足の購入を拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 237b 特注色の購入と購入条件の検証");

                balance = state.MoneyYen;
                Require(WaxShopPurchase.TryBuyColourKind(state, transactions, 11, "gold", WaxKind.GlueGun, 1) &&
                    state.MoneyYen == balance - 600 && state.Lots.Count == 3 &&
                    state.Lots[2].AmountGrams == WaxShopCatalog.BagGrams &&
                    state.Lots[2].KindRatios.Count == 1 && state.Lots[2].KindRatios[WaxKind.GlueGun] == 1m,
                    "237b 金1袋のGlueGunでの購入、残高または種類内訳が不一致です。");
                before = WaxProductSave.Snapshot(state);
                Require(!WaxShopPurchase.TryBuyColourKind(state, transactions, 12, "gold", WaxKind.GlitterTenacious, 1) &&
                    WaxProductSave.Snapshot(state) == before,
                    "237b GlitterTenaciousの購入を拒否できませんでした。");
                Require(WaxShopPurchase.TryBuyColour(state, transactions, 13, "gold", 1) &&
                    state.MoneyYen == balance - 1200 && state.Lots.Count == 4 &&
                    state.Lots[3].AmountGrams == WaxShopCatalog.BagGrams &&
                    state.Lots[3].KindRatios.Count == 1 && state.Lots[3].KindRatios[WaxKind.Tenacious] == 1m,
                    "237b 従来の金1袋の購入、残高または種類内訳が不一致です。");
                onJudgmentLine?.Invoke("PASS 237b 種類買いと従来の1袋購入");

                balance = state.MoneyYen;
                Require(BuyMould(14, "heart") && state.MoneyYen == balance - 600 &&
                    state.OwnedMouldIds.SetEquals(new[] { "heart" }),
                    "237b ハートの購入、残高または所持モールドが不一致です。");
                before = WaxProductSave.Snapshot(state);
                Require(!BuyMould(15, "heart") && !BuyMould(16, "octagon") &&
                    !BuyMould(17, "unknown") && !BuyMould(18, "duck") &&
                    WaxProductSave.Snapshot(state) == before,
                    "237b 再購入、初期所持、不明なIDまたは残高不足の購入を拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 237b モールドの購入と購入条件の検証");

                Require(WaxProductSave.Snapshot(save.Load()) == before,
                    "237b 購入結果が保存と読込の往復で変わりました。");
                onJudgmentLine?.Invoke("PASS 237b 購入結果の保存と読込");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
#endif
