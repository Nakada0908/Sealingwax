#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxRandomShopChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ショップのランダム枠", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, WaxProductSave.FileName);
                var save = new WaxProductSave(path);
                // 旧形式のセーブからも、売約記録や日替わり品揃えのない枠を生成できることを確認する。
                save.Save(new WaxProductState { MoneyYen = 1_000 });
                var legacy = JObject.Parse(File.ReadAllText(path));
                var legacyShop = (JObject)legacy["State"]["RandomShopState"];
                legacyShop.Remove("Slots");
                legacyShop.Remove("DailyLineups");
                File.WriteAllText(path, legacy.ToString());
                var state = save.Load();
                Require(state.MoneyYen == 1_000 &&
                    state.RandomShopState.Slots.Count == 0 &&
                    state.RandomShopState.DailyLineups.Count == 0,
                    "242 旧形式のセーブを復元できませんでした。");
                var transactions = new WaxProductTransactions(state, save);
                int expectedCount = WaxRandomShop.SlotCount;
                var offers = WaxRandomShop.OffersFor(state);
                string before = WaxProductSave.Snapshot(state);
                Require(offers.Count == expectedCount && SameOffers(offers, WaxRandomShop.OffersFor(state)) &&
                    WaxProductSave.Snapshot(state) == before, "242 同じ日のランダム枠の再現または参照の安定性に失敗しました。");
                for (int i = 0; i < offers.Count; i++)
                {
                    var offer = offers[i];
                    var sku = WaxShopCatalog.Find(offer.ColourId);
                    Require(offer.SlotIndex == i && !offer.Sold && sku != null &&
                        WaxShopCatalog.FindMould(offer.ShapeId) != null && WaxShopPurchase.IsKindForSale(offer.Kind) &&
                        offer.Pieces >= 1 && offer.Pieces <= 10 && offer.PriceYen >= 1 &&
                        Enumerable.Range(16, 11).Any(step => offer.PriceYen ==
                            Math.Round(sku.YenPerPiece * offer.Pieces * step / 20m, MidpointRounding.AwayFromZero)),
                        "242 オファーの属性または価格が範囲外です。");
                }
                onJudgmentLine?.Invoke($"PASS 242 同じ日の{expectedCount}枠の再現とオファーの範囲");

                var first = offers[0];
                state.MoneyYen = first.PriceYen - 1;
                before = WaxProductSave.Snapshot(state);
                Require(!WaxRandomShop.TryBuySlot(state, transactions, 1, 0, out _) &&
                    !WaxRandomShop.TryBuySlot(state, transactions, 1, -1, out _) &&
                    !WaxRandomShop.TryBuySlot(state, transactions, 1, expectedCount, out _) &&
                    WaxProductSave.Snapshot(state) == before, "242 残高不足または範囲外の購入を拒否できませんでした。");

                state.MoneyYen = 1_000;
                Require(WaxRandomShop.TryBuySlot(state, transactions, 1, 0, out var bought) &&
                    bought.Sold && SameContents(first, bought) && state.MoneyYen == 1_000 - first.PriceYen &&
                    state.Lots.Count == 1, "242 未解放色の購入、残高またはロット件数が不一致です。");
                var lot = state.Lots[0];
                var units = WaxParticleColor.Palette[WaxShopCatalog.Find(first.ColourId).PaletteIndex].Units;
                Require(lot.ShapeId == first.ShapeId && lot.KindRatios.Count == 1 && lot.KindRatios[first.Kind] == 1m &&
                    lot.AmountGrams == WaxBeadMelting.GramsPerBead * first.Pieces &&
                    lot.ColourTotals == WaxColorTotals.FromUnits(units, (long)WaxBeadMelting.ParticlesPerBead * first.Pieces) &&
                    lot.GlitterKind == WaxGlitterKind.None && lot.GlitterUnits == 0 && !lot.IsReuse,
                    "242 購入ロットがオファーと一致しません。");
                var sold = WaxRandomShop.OffersFor(state);
                Require(sold[0].Sold && sold.Skip(1).All(offer => !offer.Sold) &&
                    offers.Zip(sold, SameContents).All(same => same), "242 購入後の枠内容または売約状態が不一致です。");
                before = WaxProductSave.Snapshot(state);
                Require(!WaxRandomShop.TryBuySlot(state, transactions, 2, 0, out _) &&
                    WaxProductSave.Snapshot(state) == before, "242 売約済みの枠を再購入できました。");
                onJudgmentLine?.Invoke("PASS 242 購入条件、未解放色の購入、在庫と売約状態");

                var loaded = save.Load();
                var replay = new WaxProductTransactions(loaded, save);
                Require(SameOffers(sold, WaxRandomShop.OffersFor(loaded)) &&
                    WaxProductSave.Snapshot(loaded) == before, "242 保存と読込で枠内容または売約状態が変わりました。");
                Require(!WaxRandomShop.TryBuySlot(loaded, replay, 1, 1, out _) &&
                    WaxProductSave.Snapshot(loaded) == before, "242 同じ取引IDの再送で別の枠を購入できました。");
                onJudgmentLine?.Invoke("PASS 242 保存と読込、取引IDの再送防止");

                Require(WaxGameClock.Advance(loaded, WaxGameClock.SecondsPerGameDay), "242 日を進められませんでした。");
                var next = WaxRandomShop.OffersFor(loaded);
                if (loaded.MoneyYen < next[0].PriceYen) loaded.MoneyYen = next[0].PriceYen;
                Require(next.Count == expectedCount && next.All(offer => !offer.Sold) &&
                    offers.Zip(next, SameContents).Any(same => !same) &&
                    WaxRandomShop.TryBuySlot(loaded, replay, 2, 0, out var renewed) && SameContents(next[0], renewed),
                    "242 日替わりの内容更新、売約解除または購入に失敗しました。");
                onJudgmentLine?.Invoke("PASS 242 日替わりの内容更新と同じ枠の購入");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static bool SameContents(WaxRandomShopOffer a, WaxRandomShopOffer b)
            => a.SlotIndex == b.SlotIndex && a.ColourId == b.ColourId && a.ShapeId == b.ShapeId &&
                a.Kind == b.Kind && a.Pieces == b.Pieces && a.PriceYen == b.PriceYen;

        private static bool SameOffers(List<WaxRandomShopOffer> a, List<WaxRandomShopOffer> b)
            => a.Count == b.Count && a.Zip(b, (x, y) => SameContents(x, y) && x.Sold == y.Sold).All(same => same);
    }
}
#endif
