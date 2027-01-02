#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal static class WaxShopFlowChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("カート・会計・所持の保存", 0f) == true) yield break;
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                CheckCheckout(save);
                onJudgmentLine?.Invoke("PASS 322 カートの数量・削除・合計、会計の成立と不足時の無変更、所持の保存と読込");
                yield return null;

                if (reportProgress?.Invoke("翌日の品出し・鍛冶依頼", 0.5f) == true) yield break;
                CheckLineup(save.Load());
                onJudgmentLine?.Invoke("PASS 322 同日の陳列維持と翌日の未所持優先");
                CheckForge(save);
                onJudgmentLine?.Invoke("PASS 322 鍛冶の残高不足・即日納品・再依頼拒否・読込後の装備");

                var checkout = new Vector3(1600f, 1600f, 2100f);
                var forge = new Vector3(-1950f, 1600f, 2100f);
                Require(IsNearCounter(checkout, CheckoutCounterIndex)
                    && IsNearCounter(checkout, BuybackCounterIndex)
                    && IsNearCounter(checkout, WaxOrderCounterIndex)
                    && !IsNearCounter(checkout, ForgeCounterIndex)
                    && IsNearCounter(forge, ForgeCounterIndex)
                    && !IsNearCounter(forge, CheckoutCounterIndex),
                    "322 v10 の右会計・左鍛冶の近接判定が不正です。");
                for (int i = 0; i < Counters.Length; i++)
                {
                    var center = CounterCenter(i);
                    var edge = center + new Vector3(0f, 1000f, -CounterReachMm);
                    Require(IsNearCounter(edge, i)
                        && !IsNearCounter(edge - new Vector3(0f, 0f, 1f), i)
                        && !IsNearCounter(center, 1 - i), "322 カウンターの距離判定が不正です。");
                }
                onJudgmentLine?.Invoke("PASS 322 右会計（買い取り・ワックス注文共用）・左鍛冶の水平距離と境界");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckCheckout(WaxProductSave save)
        {
            var state = new WaxProductState { UnlockedColourIds = { "red" } };
            var transactions = new WaxProductTransactions(state, save);
            var pool = WaxModelCatalog.DisplayPool;
            var shelf = WaxShopController.ToolsForShelf(state, 0, pool);
            // 購入しなければ翌日も並ぶ道具を選び、抽選の偶然による除外を避ける。
            var tomorrow = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
            var tool = shelf.Intersect(WaxShopController.ToolsForShelf(tomorrow, 0, pool)).First();
            var offer = WaxRandomShop.OffersFor(state).First();
            var cart = new WaxShopCart();
            cart.AddTool(tool);
            cart.AddTool(tool);
            cart.AddColour("red");
            cart.AddColour("red");
            cart.AddColour("red");
            cart.RemoveColour("red");
            cart.AddOffer(offer);
            long waxPrice = WaxShopPurchase.PriceFor("red", 2).Value;
            long total = WaxBalanceConfig.ShopFurnacePriceYen + waxPrice + offer.PriceYen;
            Require(cart.Tools.Count == 1 && cart.Colours["red"] == 2 && cart.TotalYen == total,
                "322 道具の重複防止・粒数・合計が不正です。");
            cart.RemoveTool(tool.Number);
            cart.RemoveOffer(offer.SlotIndex);
            Require(cart.TotalYen == waxPrice, "322 削除後の合計が不正です。");
            cart.RemoveColour("red");
            cart.RemoveColour("red");
            Require(cart.IsEmpty && !cart.TryCheckout(state, transactions), "322 空のカートで会計できました。");
            cart.AddColour("red");
            cart.AddColour("red");
            cart.AddTool(tool);
            cart.AddOffer(offer);

            state.MoneyYen = total - 1;
            string before = WaxProductSave.Snapshot(state);
            Require(!cart.TryCheckout(state, transactions) && WaxProductSave.Snapshot(state) == before
                && cart.TotalYen == total && !offer.Sold && save.Generation == 0,
                "322 残高不足で会計の状態が変わりました。");

            state.MoneyYen = total + WaxBalanceConfig.ForgeHeadPriceYen;
            before = WaxProductSave.Snapshot(state);
            cart.AddColour("blue");
            Require(!cart.TryCheckout(state, transactions) && WaxProductSave.Snapshot(state) == before
                && !offer.Sold && save.Generation == 0, "322 未解放色を含む会計で一部の商品が購入されました。");
            cart.RemoveColour("blue");
            Require(cart.TryCheckout(state, transactions) && cart.IsEmpty && offer.Sold
                && state.MoneyYen == WaxBalanceConfig.ForgeHeadPriceYen && state.OwnedToolNumbers.SetEquals(new[] { tool.Number })
                && state.Lots.Sum(lot => lot.AmountGrams) == WaxShopCatalog.BagGrams * 2 + WaxBeadMelting.GramsPerBead * offer.Pieces
                && state.Lots.Any(lot => lot.ColourTotals == WaxShopPurchase.TotalsForGrams(
                    WaxParticleColor.RedUnits, WaxShopCatalog.BagGrams * 2))
                && WaxRandomShop.OffersFor(state)[offer.SlotIndex].Sold && save.Generation == 1,
                "322 会計後の所持・在庫・残高・平台の売約が不正です。");
            Require(WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                "322 会計後の保存と読込で状態が変わりました。");
        }

        private static void CheckLineup(WaxProductState state)
        {
            var pool = WaxModelCatalog.DisplayPool;
            var today = WaxShopController.ToolsForShelf(state, 0, pool).ToArray();
            int purchased = state.OwnedToolNumbers.Single();
            Require(today.Any(tool => tool.Number == purchased), "322 同日の陳列が変わりました。");

            WaxGameClock.Advance(state, WaxGameClock.SecondsPerGameDay);
            var tomorrow = WaxShopController.ToolsForShelf(state, 0, pool).ToArray();
            Require(tomorrow.Length == ToolsPerShelf && tomorrow.All(tool => tool.Number != purchased),
                "322 未所持の候補が十分にあるのに購入済みの道具が選ばれました。");

            var mouldState = new WaxProductState { OwnedToolNumbers = { 18 } };
            var moulds = WaxShopController.ToolsForShelf(mouldState, MouldShelfIndex, pool);
            var rejectedCart = new WaxShopCart();
            rejectedCart.AddTool(WaxModelCatalog.Find(WaxShopCatalog.DefaultOctagonMouldModelNumber));
            Require(moulds.Select(tool => tool.Number).SequenceEqual(new[] { 18 })
                && rejectedCart.IsEmpty,
                "322 型の陳列から初期所持27番が除外され18番のみ補充されること、および27番カート拒否が不正です。");
        }

        private static void CheckForge(WaxProductSave save)
        {
            const string id = "pattern-002";
            var state = save.Load();
            var transactions = new WaxProductTransactions(state, save);
            state.MoneyYen = WaxBalanceConfig.ForgeHeadPriceYen - 1;
            string before = WaxProductSave.Snapshot(state);
            Require(!WaxHeadPurchase.TryForge(state, transactions, id) && WaxProductSave.Snapshot(state) == before,
                "322 残高不足で鍛冶依頼が成立しました。");

            state.MoneyYen++;
            Require(!WaxHeadPurchase.TryForge(state, transactions, "small")
                && WaxHeadPurchase.TryForge(state, transactions, id) && state.MoneyYen == 0
                && state.OwnedHeadIds.Contains(id), "322 柄ヘッドの支払いまたは即日納品が不正です。");
            var loaded = save.Load();
            var next = new WaxProductTransactions(loaded, save);
            Require(WaxHeadListOrder.IsOwned(WaxHeadCatalog.Find(id), loaded)
                && WaxHeadPurchase.TryEquipHead(loaded, next, loaded.NextTransactionId++, id)
                && loaded.EquippedHeadId == id, "322 読込後に納品済みのヘッドを装備できません。");
            loaded.MoneyYen = WaxBalanceConfig.ForgeHeadPriceYen;
            before = WaxProductSave.Snapshot(loaded);
            Require(!WaxHeadPurchase.TryForge(loaded, next, id) && WaxProductSave.Snapshot(loaded) == before,
                "322 所持済みのヘッドを再依頼できました。");
        }
    }
}
#endif
