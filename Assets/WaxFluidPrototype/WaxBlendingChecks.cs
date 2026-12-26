#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxBlendingChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("在庫ロットの調合", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 600 };
                var transactions = new WaxProductTransactions(state, save);
                var red = new WaxLot(state.NextLotId++, "octagon", 1.5m,
                    WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                    WaxKind.Tenacious, WaxGlitterKind.None, 0, false);
                var gold = new WaxLot(state.NextLotId++, "octagon", 1.5m,
                    WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 5000),
                    WaxKind.GlueGun, WaxGlitterKind.Gold, 120, true);
                state.Lots.Add(red);
                state.Lots.Add(gold);
                var inputs = new[] { Input(red, 1.5m), Input(gold, 1.5m) };

                void Reject(long id, string shape, params WaxBlendInput[] materials)
                {
                    string before = WaxProductSave.Snapshot(state);
                    Require(!WaxBlending.TryBlend(state, transactions, id, materials, shape, out long resultId) &&
                        resultId == 0 && WaxProductSave.Snapshot(state) == before,
                        "238a 拒否した調合で結果IDまたは製品状態が変わりました。");
                }

                Reject(1, "heart", inputs);
                Reject(1, "octagon", null);
                Reject(1, "octagon");
                Reject(1, "octagon", inputs[0], new WaxBlendInput { LotId = 999, Grams = 1m });
                Reject(1, "octagon", inputs[0], Input(gold, 1.6m));
                Reject(1, "octagon", Input(red, 0m));
                Reject(1, "octagon", Input(red, -1m));
                Reject(1, "octagon", Input(red, 0.5m), Input(red, 0.5m));
                onJudgmentLine?.Invoke("PASS 238a 未所持のモールドと不正な材料指定の拒否");

                Require(WaxBlending.TryBlend(state, transactions, 1, inputs, "octagon", out long mixedId) &&
                    state.Lots.Count == 1 && mixedId != red.LotId && mixedId != gold.LotId,
                    "238a 全量調合後の在庫または結果IDが不一致です。");
                var mixed = state.Lots.Single();
                Require(mixed.LotId == mixedId && mixed.ShapeId == "octagon" && mixed.AmountGrams == 3m &&
                    mixed.ColourTotals == red.ColourTotals + gold.ColourTotals && mixed.IsReuse &&
                    mixed.KindRatios.Count == 2 && mixed.KindRatios[WaxKind.Tenacious] == 0.5m &&
                    mixed.KindRatios[WaxKind.GlueGun] == 0.5m &&
                    mixed.GlitterKind == WaxGlitterKind.Gold && mixed.GlitterUnits == 120,
                    "238a 赤と金の全量調合で量、色、種類内訳、ラメ、形または再利用状態が不一致です。");
                onJudgmentLine?.Invoke("PASS 238a 赤と金の全量調合、種類内訳、金ラメと再利用状態");

                Require(WaxMouldPurchase.TryBuyMould(state, transactions, 2, "heart"),
                    "238a ハートのモールドを購入できませんでした。");
                var silver = new WaxLot(state.NextLotId++, "octagon", 3m, red.ColourTotals * 2,
                    WaxKind.Tenacious, WaxGlitterKind.Silver, 180, false);
                state.Lots.Add(silver);
                decimal beforeGrams = state.Lots.Sum(lot => lot.AmountGrams);
                var beforeColours = state.Lots.Aggregate(WaxColorTotals.Zero, (sum, lot) => sum + lot.ColourTotals);
                var portions = new[] { Input(mixed, 1.5m), Input(silver, 1.5m) };
                Require(WaxBlending.TryBlend(state, transactions, 3, portions, "heart", out long heartId) &&
                    mixed.AmountGrams == 1.5m && silver.AmountGrams == 1.5m &&
                    state.Lots.Sum(lot => lot.AmountGrams) == beforeGrams &&
                    state.Lots.Aggregate(WaxColorTotals.Zero, (sum, lot) => sum + lot.ColourTotals) == beforeColours,
                    "238a 一部を使った再調合で残量、在庫総量または色合計が不一致です。");
                var heart = state.Lots.Single(lot => lot.LotId == heartId);
                Require(heart.ShapeId == "heart" && heart.KindRatios[WaxKind.Tenacious] == 0.75m &&
                    heart.KindRatios[WaxKind.GlueGun] == 0.25m && heart.IsReuse &&
                    heart.GlitterKind == WaxGlitterKind.Silver && heart.GlitterUnits == 150,
                    "238a 再調合後の形、種類内訳、再利用状態またはラメが不一致です。");
                onJudgmentLine?.Invoke("PASS 238a 購入したハートでの再調合、量と色の保存、ラメの多数判定");

                Reject(3, "heart", portions);
                Require(WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                    "238a 保存と読込の往復で調合結果を含む製品状態が変わりました。");
                onJudgmentLine?.Invoke("PASS 238a 同じ取引IDの再送と種類内訳・ラメの保存と読込");

                CheckGlitterTiesAndMerge(state, transactions);
                onJudgmentLine?.Invoke("PASS 238a 同量のラメの優先順位と既存ロットへの合算");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static WaxBlendInput Input(WaxLot lot, decimal grams)
            => new WaxBlendInput { LotId = lot.LotId, Grams = grams };

        private static void CheckGlitterTiesAndMerge(WaxProductState state, WaxProductTransactions transactions)
        {
            WaxLot AddLot(WaxGlitterKind kind)
            {
                var lot = new WaxLot(state.NextLotId++, "octagon", 1.5m,
                    WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                    WaxKind.Tenacious, kind, 100, false);
                state.Lots.Add(lot);
                return lot;
            }

            var inputs = new[] { Input(AddLot(WaxGlitterKind.Aurora), 1.5m),
                Input(AddLot(WaxGlitterKind.Silver), 1.5m) };
            Require(WaxBlending.TryBlend(state, transactions, 4, inputs, "octagon", out long id),
                "238a 銀とオーロラの調合に失敗しました。");
            var mixed = state.Lots.Single(lot => lot.LotId == id);
            Require(mixed.GlitterKind == WaxGlitterKind.Silver && mixed.GlitterUnits == 200,
                "238a 同量の銀とオーロラで銀が優先されませんでした。");

            inputs = new[] { Input(mixed, 1.5m), Input(AddLot(WaxGlitterKind.Gold), 1.5m) };
            Require(WaxBlending.TryBlend(state, transactions, 5, inputs, "octagon", out id),
                "238a 銀と金の調合に失敗しました。");
            mixed = state.Lots.Single(lot => lot.LotId == id);
            Require(mixed.GlitterKind == WaxGlitterKind.Gold && mixed.GlitterUnits == 200,
                "238a 同量の銀と金で金が優先されませんでした。");

            int count = state.Lots.Count;
            var colours = mixed.ColourTotals;
            Require(WaxBlending.TryBlend(state, transactions, 6, new[] { Input(mixed, 1.5m) },
                "octagon", out long mergedId) && mergedId == id && state.Lots.Count == count &&
                mixed.AmountGrams == 3m && mixed.ColourTotals == colours && mixed.GlitterUnits == 200,
                "238a 既存ロットへの合算後のID、件数または組成が不一致です。");
        }
    }
}
#endif
