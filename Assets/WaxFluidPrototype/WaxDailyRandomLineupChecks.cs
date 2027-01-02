#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxDailyRandomLineupChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("日替わりランダム品揃え", 0f) == true) yield break;

            CheckConfigSlotCount(onJudgmentLine);
            CheckUnownedPriority(onJudgmentLine);

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                CheckSameDayStabilityAndSave(directory, onJudgmentLine);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckConfigSlotCount(Action<string> onJudgmentLine)
        {
            var defaults = ScriptableObject.CreateInstance<WaxBalanceConfig>();
            try
            {
                Require(defaults.RandomShopWaxSlotCount == 6,
                    "294 WaxBalanceConfig の RandomShopWaxSlotCount 既定値が 6 ではありません。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(defaults);
            }

            int original = WaxBalance.Current.RandomShopWaxSlotCount;
            Require(original == 6,
                $"294 現行 WaxBalanceConfig アセットの RandomShopWaxSlotCount が 6 ではありません: {original}");

            try
            {
                int[] configValues = { 3, 7, 0, 25 };
                int[] expectedCounts = { 3, 7, 0, WaxShopCatalog.Colours.Count };
                for (int i = 0; i < configValues.Length; i++)
                {
                    WaxBalance.Current.RandomShopWaxSlotCount = configValues[i];
                    Require(WaxRandomShop.SlotCount == Math.Max(0, configValues[i]),
                        $"294 SlotCount が Config 値 {configValues[i]} と一致しません。");
                    var offers = WaxRandomShop.OffersFor(new WaxProductState());
                    var ids = offers.Select(offer => offer.ColourId).ToList();
                    Require(offers.Count == expectedCounts[i] &&
                        ids.Distinct(StringComparer.Ordinal).Count() == offers.Count &&
                        ids.All(id => WaxShopCatalog.Find(id) != null),
                        $"294 Config 値 {configValues[i]} での枠数または重複排除が不正です: {offers.Count}");
                }
            }
            finally
            {
                WaxBalance.Current.RandomShopWaxSlotCount = original;
            }
            onJudgmentLine?.Invoke($"PASS 294 枠数が Config 値どおりに変化（既定6・3/7/0/上限{WaxShopCatalog.Colours.Count}）");
        }

        private static void CheckUnownedPriority(Action<string> onJudgmentLine)
        {
            var pool = new[] { "a", "b", "c", "d", "e", "f" };

            // 汎用抽選: 未所持 >= N
            var ownedTwo = new[] { "a", "b" };
            var draw1 = WaxDailyRandomLineup.Draw("test", 1, pool, ownedTwo, 3);
            var draw1Repeat = WaxDailyRandomLineup.Draw("test", 1, pool, ownedTwo, 3);
            Require(draw1.Count == 3 && draw1.SequenceEqual(draw1Repeat) &&
                draw1.Distinct(StringComparer.Ordinal).Count() == 3 &&
                draw1.All(id => !ownedTwo.Contains(id)),
                "294 汎用抽選（未所持 >= N）が未所持優先または決定的ではありません。");

            // 汎用抽選: 0 < 未所持 < N
            var ownedFour = new[] { "a", "b", "c", "d" };
            var unownedTwo = new[] { "e", "f" };
            var draw2 = WaxDailyRandomLineup.Draw("test", 1, pool, ownedFour, 4);
            Require(draw2.Count == 4 &&
                draw2.Distinct(StringComparer.Ordinal).Count() == 4 &&
                unownedTwo.All(draw2.Contains) &&
                draw2.Count(id => ownedFour.Contains(id)) == 2,
                "294 汎用抽選（0 < 未所持 < N）で未所持全件または所持補完が不一致です。");

            // 汎用抽選: 未所持 == 0
            var draw3 = WaxDailyRandomLineup.Draw("test", 1, pool, pool, 3);
            Require(draw3.Count == 3 &&
                draw3.Distinct(StringComparer.Ordinal).Count() == 3 &&
                draw3.All(id => pool.Contains(id)),
                "294 汎用抽選（全所持）で所持済みからの補完が不正です。");

            // ワックス適用シナリオは枠数5で設計されているため、抽選ロジックの検証中は
            // 枠数を5に固定する（既定値そのものの検証は CheckConfigSlotCount が担う）。
            int originalSlotCount = WaxBalance.Current.RandomShopWaxSlotCount;
            WaxBalance.Current.RandomShopWaxSlotCount = 5;
            try
            {
            // ワックス適用: 4色所持（未所持6 >= 5）
            var fourOwned = new[] { "red", "gold", "white", "blue" };
            var state4 = new WaxProductState();
            foreach (string id in fourOwned) AddColourLot(state4, id, 1);
            var offers4 = WaxRandomShop.OffersFor(state4);
            Require(offers4.Count == 5 &&
                offers4.Select(o => o.ColourId).Distinct(StringComparer.Ordinal).Count() == 5 &&
                offers4.All(o => !fourOwned.Contains(o.ColourId)),
                "294 ワックス（4色所持）で5枠すべてが未所持色になりませんでした。");

            // ワックス適用: 未所持3色 < 5枠
            var allColourIds = WaxShopCatalog.Colours.Select(sku => sku.ColourId).ToList();
            var ownedExceptThree = allColourIds.Take(allColourIds.Count - 3).ToList();
            var remainingThree = allColourIds.Skip(allColourIds.Count - 3).ToList();
            var stateShort = new WaxProductState();
            foreach (string id in ownedExceptThree) AddColourLot(stateShort, id, 1);
            var offersShort = WaxRandomShop.OffersFor(stateShort);
            Require(offersShort.Count == 5 &&
                offersShort.Select(o => o.ColourId).Distinct(StringComparer.Ordinal).Count() == 5 &&
                remainingThree.All(id => offersShort.Any(o => o.ColourId == id)) &&
                offersShort.Count(o => ownedExceptThree.Contains(o.ColourId)) == 2,
                "294 ワックス（未所持3色）で未所持3色全件＋所持2色補完になりませんでした。");

            // ワックス適用: 全色所持
            var stateAll = new WaxProductState();
            foreach (var sku in WaxShopCatalog.Colours) AddColourLot(stateAll, sku.ColourId, 1);
            var offersAll = WaxRandomShop.OffersFor(stateAll);
            Require(offersAll.Count == 5 &&
                offersAll.Select(o => o.ColourId).Distinct(StringComparer.Ordinal).Count() == 5,
                $"294 ワックス（全{WaxShopCatalog.Colours.Count}色所持）で5枠の補完が不正です。");

            onJudgmentLine?.Invoke("PASS 294 未所持優先抽選と不足分の所持済み補完（汎用・ワックス）");
            }
            finally
            {
                WaxBalance.Current.RandomShopWaxSlotCount = originalSlotCount;
            }
        }

        private static void CheckSameDayStabilityAndSave(string directory, Action<string> onJudgmentLine)
        {
            // 本シナリオは 5 枠前提で組まれているため、検証中は枠数を 5 に固定する
            // （既定値そのものの検証は CheckConfigSlotCount が担う。項目303 と同じ扱い）。
            int originalSlotCount = WaxBalance.Current.RandomShopWaxSlotCount;
            WaxBalance.Current.RandomShopWaxSlotCount = 5;
            try
            {
                CheckSameDayStabilityAndSaveCore(directory, onJudgmentLine);
            }
            finally
            {
                WaxBalance.Current.RandomShopWaxSlotCount = originalSlotCount;
            }
        }

        private static void CheckSameDayStabilityAndSaveCore(string directory, Action<string> onJudgmentLine)
        {
            string path = Path.Combine(directory, WaxProductSave.FileName);
            var save = new WaxProductSave(path);
            var state = new WaxProductState { MoneyYen = 5_000 };
            foreach (string id in WaxShopCatalog.Colours.Select(s => s.ColourId))
                state.UnlockedColourIds.Add(id);
            var transactions = new WaxProductTransactions(state, save);

            // Day 1 の初回抽選後に所持状況を変えても、同日内は再抽選されない。
            var day1Offers = WaxRandomShop.OffersFor(state);
            Require(day1Offers.Count == 5, "294 Day 1 のワックス枠数が 5 ではありません。");

            Require(WaxRandomShop.TryBuySlot(state, transactions, 1, 0, out var bought) && bought.Sold,
                "294 Day 1 スロット 0 の購入に失敗しました。");
            foreach (var sku in WaxShopCatalog.Colours) AddColourLot(state, sku.ColourId, 1);

            var day1AfterOwned = WaxRandomShop.OffersFor(state);
            Require(SameOfferContents(day1Offers, day1AfterOwned) &&
                day1AfterOwned[0].Sold && day1AfterOwned.Skip(1).All(o => !o.Sold),
                "294 同日内に所持状況変化で品揃えが再抽選されました。");

            // 別カテゴリの品揃えも同じ保存領域で独立に保持される。
            var mouldCandidates = new[] { "heart", "star", "sphere", "sunflower", "duck" };
            var mouldLineup = WaxDailyRandomLineup.GetOrCreate(state, "mould", mouldCandidates, new[] { "heart" }, 2);
            var mouldRepeat = WaxDailyRandomLineup.GetOrCreate(state, "mould", mouldCandidates, mouldCandidates, 2);
            Require(mouldLineup.Count == 2 && mouldLineup.SequenceEqual(mouldRepeat) &&
                !mouldLineup.Contains("heart") &&
                SameOfferContents(day1Offers, WaxRandomShop.OffersFor(state)),
                "294 別カテゴリ品揃えの同日固定またはカテゴリ分離に失敗しました。");
            onJudgmentLine?.Invoke("PASS 294 同日内の再抽選防止とカテゴリ別保持");

            // 保存・読込で品揃えが保持され、TryEnsureSaved の取引再送も拒否される。
            string extraCategory = "decor";
            var decorCandidates = new[] { "d1", "d2", "d3", "d4" };
            Require(WaxDailyRandomLineup.TryEnsureSaved(state, transactions, 2,
                    extraCategory, decorCandidates, Array.Empty<string>(), 2, out var decorLineup) &&
                decorLineup.Count == 2,
                "294 TryEnsureSaved の確定に失敗しました。");
            save.Save(state);
            string beforeLoad = WaxProductSave.Snapshot(state);

            var loaded = save.Load();
            var replayTx = new WaxProductTransactions(loaded, save);
            Require(WaxProductSave.Snapshot(loaded) == beforeLoad &&
                SameOffers(day1AfterOwned, WaxRandomShop.OffersFor(loaded)) &&
                mouldLineup.SequenceEqual(WaxDailyRandomLineup.GetOrCreate(loaded, "mould", mouldCandidates, mouldCandidates, 2)) &&
                !WaxDailyRandomLineup.TryEnsureSaved(loaded, replayTx, 2,
                    extraCategory, decorCandidates, Array.Empty<string>(), 2, out _) &&
                WaxProductSave.Snapshot(loaded) == beforeLoad,
                "294 保存・読込で品揃えが保持されないか、同一取引IDを再適用できました。");

            // 旧形式セーブ（DailyLineups 欠落）の互換復元を確認する。
            string legacyPath = Path.Combine(directory, "legacy-lineup.json");
            var legacySave = new WaxProductSave(legacyPath);
            legacySave.Save(new WaxProductState { MoneyYen = 100 });
            var legacyJson = JObject.Parse(File.ReadAllText(legacyPath));
            ((JObject)legacyJson["State"]["RandomShopState"]).Remove("DailyLineups");
            File.WriteAllText(legacyPath, legacyJson.ToString());
            var legacyLoaded = legacySave.Load();
            Require(legacyLoaded.RandomShopState.DailyLineups.Count == 0,
                "294 DailyLineups 欠落の旧形式セーブを復元できませんでした。");
            onJudgmentLine?.Invoke("PASS 294 保存・読込での品揃え保持と旧形式互換");

            // 日替わり更新：未所持3色の状態で日を進めると、未所持3色を全件含み更新・売約解除される。
            var nextDayState = new WaxProductState { MoneyYen = 5_000 };
            foreach (var sku in WaxShopCatalog.Colours) nextDayState.UnlockedColourIds.Add(sku.ColourId);
            var nextSave = new WaxProductSave(Path.Combine(directory, "next-day.json"));
            var nextTx = new WaxProductTransactions(nextDayState, nextSave);

            var day1Fresh = WaxRandomShop.OffersFor(nextDayState);
            Require(WaxRandomShop.TryBuySlot(nextDayState, nextTx, 1, 0, out var day1Bought),
                "294 日替わり前テスト購入に失敗しました。");
            int targetOwnedCount = WaxShopCatalog.Colours.Count - 3;
            var ownedExceptThree = new HashSet<string>(StringComparer.Ordinal) { day1Bought.ColourId };
            foreach (var sku in WaxShopCatalog.Colours)
            {
                if (ownedExceptThree.Count >= targetOwnedCount) break;
                if (ownedExceptThree.Add(sku.ColourId)) AddColourLot(nextDayState, sku.ColourId, 1);
            }
            var unownedThree = WaxShopCatalog.Colours
                .Select(s => s.ColourId)
                .Where(id => !ownedExceptThree.Contains(id))
                .ToList();
            Require(ownedExceptThree.Count == targetOwnedCount && unownedThree.Count == 3,
                "294 日替わりテストの未所持3色の構成に失敗しました。");

            Require(WaxGameClock.Advance(nextDayState, WaxGameClock.SecondsPerGameDay),
                "294 日を進められませんでした。");
            var day2Offers = WaxRandomShop.OffersFor(nextDayState);
            Require(day2Offers.Count == 5 &&
                day2Offers.All(o => !o.Sold) &&
                day1Fresh.Zip(day2Offers, SameOfferContent).Any(same => !same) &&
                unownedThree.All(id => day2Offers.Any(o => o.ColourId == id)),
                "294 日替わり後の更新・売約解除・未所持優先に問題があります。");

            // 既存の常時購入導線（WaxShopPurchase）は引き続き動作する。
            Require(WaxShopPurchase.TryBuyColour(nextDayState, nextTx, 2, "red", 1),
                "294 既存の常時購入（WaxShopPurchase）が動作しませんでした。");
            onJudgmentLine?.Invoke("PASS 294 日替わりでの品揃え更新・売約解除・未所持再優先・常時購入維持");
        }

        private static void AddColourLot(WaxProductState state, string colourId, int pieces)
        {
            var sku = WaxShopCatalog.Find(colourId);
            var units = WaxParticleColor.Palette[sku.PaletteIndex].Units;
            var totals = WaxColorTotals.FromUnits(units, (long)WaxBeadMelting.ParticlesPerBead * pieces);
            state.AddOrMergeNewLot(new WaxLot(state.NextLotId, WaxShopCatalog.ShapeId,
                WaxBeadMelting.GramsPerBead * pieces, totals, WaxShopCatalog.Kind,
                WaxShopCatalog.GlitterKind, WaxShopCatalog.GlitterUnits, WaxShopCatalog.IsReuse));
        }

        private static bool SameOfferContent(WaxRandomShopOffer a, WaxRandomShopOffer b)
            => a.SlotIndex == b.SlotIndex && a.ColourId == b.ColourId && a.ShapeId == b.ShapeId &&
                a.Kind == b.Kind && a.Pieces == b.Pieces && a.PriceYen == b.PriceYen;

        private static bool SameOfferContents(List<WaxRandomShopOffer> a, List<WaxRandomShopOffer> b)
            => a.Count == b.Count && a.Zip(b, SameOfferContent).All(same => same);

        private static bool SameOffers(List<WaxRandomShopOffer> a, List<WaxRandomShopOffer> b)
            => a.Count == b.Count && a.Zip(b, (x, y) => SameOfferContent(x, y) && x.Sold == y.Sold).All(same => same);
    }
}
#endif
