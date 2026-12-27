#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxGlitterSupplyChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ラメ添加物の購入・在庫・ロット適用", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 200 };
                var transactions = new WaxProductTransactions(state, save);

                // 1. 購入：不正入力・所持金不足の拒否、所持金と在庫の増減、二重適用防止。
                string before = WaxProductSave.Snapshot(state);
                Require(!WaxGlitterPurchase.TryBuyGlitter(state, transactions, 1, WaxGlitterKind.None, 1) &&
                        !WaxGlitterPurchase.TryBuyGlitter(state, transactions, 1, WaxGlitterKind.Gold, 0) &&
                        !WaxGlitterPurchase.TryBuyGlitter(state, transactions, 1, WaxGlitterKind.Gold, -1) &&
                        !WaxGlitterPurchase.TryBuyGlitter(state, transactions, 1, WaxGlitterKind.Gold, 5) &&
                        WaxProductSave.Snapshot(state) == before && save.Generation == 0,
                    "246a 不正な種類・パケット数・所持金不足の購入を拒否できませんでした。");

                Require(WaxGlitterPurchase.TryBuyGlitter(state, transactions, 1, WaxGlitterKind.Gold, 2) &&
                        state.MoneyYen == 100 &&
                        state.GetGlitterStockGrams(WaxGlitterKind.Gold) == 0.2m &&
                        state.GetGlitterStockGrams(WaxGlitterKind.Silver) == 0m &&
                        state.GetGlitterStockGrams(WaxGlitterKind.Aurora) == 0m &&
                        save.Generation == 1,
                    "246a 金ラメ2パケットの購入後の所持金・在庫・保存世代が不正です。");

                before = WaxProductSave.Snapshot(state);
                Require(!WaxGlitterPurchase.TryBuyGlitter(state, transactions, 1, WaxGlitterKind.Gold, 1) &&
                        WaxProductSave.Snapshot(state) == before,
                    "246a 同じ取引IDの購入再送を拒否できませんでした。");

                Require(WaxGlitterPurchase.TryBuyGlitter(state, transactions, 2, WaxGlitterKind.Gold, 1) &&
                        state.MoneyYen == 50 &&
                        state.GetGlitterStockGrams(WaxGlitterKind.Gold) == 0.3m,
                    "246a 金ラメの追加購入後の所持金・在庫が不正です。");
                onJudgmentLine?.Invoke("PASS 246a ラメ添加物の購入と不正入力・所持金不足・再送の拒否");
                yield return null;

                // 2. 適用：在庫減・GlitterUnits / GlitterKind 更新・不正入力拒否・二重適用防止。
                var lot1 = CreateRedLot(1, 1.5m);
                state.Lots.Add(lot1);
                state.NextLotId = 2;

                before = WaxProductSave.Snapshot(state);
                Require(!WaxGlitterApplication.TryApplyGlitter(state, transactions, 3, 1, WaxGlitterKind.Gold, 0m) &&
                        !WaxGlitterApplication.TryApplyGlitter(state, transactions, 3, 1, WaxGlitterKind.Gold, -0.01m) &&
                        !WaxGlitterApplication.TryApplyGlitter(state, transactions, 3, 1, WaxGlitterKind.None, 0.01m) &&
                        !WaxGlitterApplication.TryApplyGlitter(state, transactions, 3, 999, WaxGlitterKind.Gold, 0.01m) &&
                        WaxProductSave.Snapshot(state) == before,
                    "246a 0以下・None種類・存在しないロットへの適用を拒否できませんでした。");

                Require(WaxGlitterApplication.TryApplyGlitter(state, transactions, 3, 1, WaxGlitterKind.Gold, 0.015m) &&
                        state.GetGlitterStockGrams(WaxGlitterKind.Gold) == 0.285m &&
                        lot1.GlitterKind == WaxGlitterKind.Gold &&
                        lot1.GlitterUnits == 15_000_000L,
                    "246a 1.5g ロットへの金ラメ 0.015g 適用結果が不正です。");

                before = WaxProductSave.Snapshot(state);
                Require(!WaxGlitterApplication.TryApplyGlitter(state, transactions, 3, 1, WaxGlitterKind.Gold, 0.005m) &&
                        WaxProductSave.Snapshot(state) == before,
                    "246a 同じ取引IDの適用再送を拒否できませんでした。");

                Require(WaxGlitterApplication.TryApplyGlitter(state, transactions, 4, 1, WaxGlitterKind.Gold, 0.005m) &&
                        state.GetGlitterStockGrams(WaxGlitterKind.Gold) == 0.280m &&
                        lot1.GlitterUnits == 20_000_000L,
                    "246a 追加適用後の在庫または GlitterUnits が不正です。");
                onJudgmentLine?.Invoke("PASS 246a ロットへのラメ適用と不正入力・再送の拒否");
                yield return null;

                // 3. 濃度上限：10% 超過は拒否、ちょうど 10% は成功（追加・単発とも）。
                before = WaxProductSave.Snapshot(state);
                Require(!WaxGlitterApplication.TryApplyGlitter(state, transactions, 5, 1, WaxGlitterKind.Gold, 0.130000001m) &&
                        !WaxGlitterApplication.TryApplyGlitter(state, transactions, 5, 1, WaxGlitterKind.Gold, 0.131m) &&
                        WaxProductSave.Snapshot(state) == before,
                    "246a 濃度上限 10% を超える適用を拒否できませんでした。");

                Require(WaxGlitterApplication.TryApplyGlitter(state, transactions, 5, 1, WaxGlitterKind.Gold, 0.130m) &&
                        lot1.GlitterUnits == 150_000_000L &&
                        state.GetGlitterStockGrams(WaxGlitterKind.Gold) == 0.150m,
                    "246a ちょうど濃度上限 10% になる追加適用が失敗しました。");

                var lot2 = CreateRedLot(2, 1.5m);
                state.Lots.Add(lot2);
                state.NextLotId = 3;
                Require(WaxGlitterApplication.TryApplyGlitter(state, transactions, 6, 2, WaxGlitterKind.Gold, 0.15m) &&
                        lot2.GlitterKind == WaxGlitterKind.Gold &&
                        lot2.GlitterUnits == 150_000_000L &&
                        state.GetGlitterStockGrams(WaxGlitterKind.Gold) == 0m,
                    "246a 単発でちょうど濃度上限 10% の適用が失敗しました。");
                onJudgmentLine?.Invoke("PASS 246a 濃度上限10%（超過拒否・ちょうど10%は成功）");
                yield return null;

                // 4. 別種類の混在拒否と、在庫不足の拒否。
                state.MoneyYen += 100;
                Require(WaxGlitterPurchase.TryBuyGlitter(state, transactions, 7, WaxGlitterKind.Gold, 1) &&
                        WaxGlitterPurchase.TryBuyGlitter(state, transactions, 8, WaxGlitterKind.Silver, 1),
                    "246a 混在・在庫不足検証用のラメを購入できませんでした。");

                var lot3 = CreateRedLot(3, 1.5m);
                var lot4 = CreateRedLot(4, 3.0m);
                state.Lots.Add(lot3);
                state.Lots.Add(lot4);
                state.NextLotId = 5;

                Require(WaxGlitterApplication.TryApplyGlitter(state, transactions, 9, 3, WaxGlitterKind.Gold, 0.01m),
                    "246a 混在検証用の金ラメ適用に失敗しました。");

                before = WaxProductSave.Snapshot(state);
                Require(!WaxGlitterApplication.TryApplyGlitter(state, transactions, 10, 3, WaxGlitterKind.Silver, 0.01m) &&
                        WaxProductSave.Snapshot(state) == before,
                    "246a 別種類のラメの混在適用を拒否できませんでした。");

                Require(!WaxGlitterApplication.TryApplyGlitter(state, transactions, 10, 4, WaxGlitterKind.Silver, 0.15m) &&
                        !WaxGlitterApplication.TryApplyGlitter(state, transactions, 10, 4, WaxGlitterKind.Aurora, 0.01m) &&
                        WaxProductSave.Snapshot(state) == before,
                    "246a 在庫不足のラメ適用を拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 246a 別種類の混在拒否と在庫不足の拒否");
                yield return null;

                // 5. 旧セーブ（在庫フィールドなし）の読込・購入・適用・保存往復。
                string legacyPath = Path.Combine(directory, "legacy-save.json");
                var legacySave = new WaxProductSave(legacyPath);
                var initialLegacy = new WaxProductState { MoneyYen = 500, NextLotId = 2 };
                initialLegacy.Lots.Add(CreateRedLot(1, 1.5m));
                legacySave.Save(initialLegacy);

                var json = JObject.Parse(File.ReadAllText(legacyPath));
                Require(((JObject)json["State"]).Remove("GlitterStockGrams"),
                    "246a 検証用セーブから GlitterStockGrams を削除できませんでした。");
                File.WriteAllText(legacyPath, json.ToString());

                var loaded = legacySave.Load();
                Require(loaded.GetGlitterStockGrams(WaxGlitterKind.Gold) == 0m &&
                        loaded.GetGlitterStockGrams(WaxGlitterKind.Silver) == 0m &&
                        loaded.GetGlitterStockGrams(WaxGlitterKind.Aurora) == 0m,
                    "246a 旧セーブ読込時のラメ在庫が 0g ではありません。");

                var legacyTransactions = new WaxProductTransactions(loaded, legacySave);
                Require(WaxGlitterPurchase.TryBuyGlitter(loaded, legacyTransactions, 1, WaxGlitterKind.Aurora, 2) &&
                        loaded.MoneyYen == 400 &&
                        loaded.GetGlitterStockGrams(WaxGlitterKind.Aurora) == 0.2m,
                    "246a 旧セーブ読込後のラメ購入に失敗しました。");

                var legacyLot = loaded.Lots.Find(lot => lot.LotId == 1);
                Require(WaxGlitterApplication.TryApplyGlitter(loaded, legacyTransactions, 2, 1, WaxGlitterKind.Aurora, 0.05m) &&
                        loaded.GetGlitterStockGrams(WaxGlitterKind.Aurora) == 0.15m &&
                        legacyLot.GlitterKind == WaxGlitterKind.Aurora &&
                        legacyLot.GlitterUnits == 50_000_000L,
                    "246a 旧セーブ読込後のラメ適用に失敗しました。");

                Require(WaxProductSave.Snapshot(legacySave.Load()) == WaxProductSave.Snapshot(loaded),
                    "246a 保存と読込の往復でラメ在庫またはロットが一致しません。");
                onJudgmentLine?.Invoke("PASS 246a 旧セーブ（在庫フィールドなし）の読込・購入・適用・往復保存");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        private static WaxLot CreateRedLot(long lotId, decimal grams)
        {
            long particles = (long)(grams / WaxBeadMelting.GramsPerParticle);
            return new WaxLot(lotId, "octagon", grams,
                WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, particles),
                WaxKind.Tenacious, WaxGlitterKind.None, 0, false);
        }
    }
}
#endif
