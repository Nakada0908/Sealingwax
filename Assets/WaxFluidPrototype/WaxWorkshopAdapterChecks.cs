#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxWorkshopAdapterChecks
    {
        internal static IEnumerable<object> CheckTray(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("275 皿からの混ぜ入れと在庫消費", 0f) == true) yield break;
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState();
                var transactions = new WaxProductTransactions(state, save);
                var melting = new WaxBeadMelting();
                WaxLot Stock(string shape, decimal grams, WaxKind kind, UnityEngine.Vector3Int color)
                {
                    var totals = WaxColorTotals.FromUnits(color, WaxWorkshopAdapter.ParticlesForGrams(grams));
                    var lot = new WaxLot(state.NextLotId++, shape, grams, totals, kind, WaxGlitterKind.None, 0, false);
                    state.Lots.Add(lot);
                    return lot;
                }

                var red = Stock("heart", 0.3m, WaxKind.Tenacious, WaxParticleColor.RedUnits);
                var gold = Stock("star", 0.63m, WaxKind.Sunflower, WaxParticleColor.GoldUnits);
                var first = Stock("sphere", 1.5m, WaxKind.Runny, WaxParticleColor.RedUnits);
                var second = Stock("duck", 4.5m, WaxKind.Tenacious, WaxParticleColor.GoldUnits);
                var inputs = new[]
                {
                    new WaxBlendInput { LotId = first.LotId, Grams = first.AmountGrams },
                    new WaxBlendInput { LotId = second.LotId, Grams = second.AmountGrams }
                };
                Require(WaxBlending.TryBlend(state, transactions, state.NextTransactionId++, inputs,
                    WaxShopCatalog.ShapeId, out long mixedId), "275 調合に失敗しました。");
                var mixed = state.FindLot(mixedId);
                bool Load(long id, WaxLot lot, bool bulk) => WaxWorkshopAdapter.TryLoadFromTray(
                    state, transactions, id, lot.LotId, melting, WaxKind.GlueGun, bulk);

                void CheckLoad(WaxLot lot, bool bulk, int expected)
                {
                    int start = melting.LoadedBeadCount;
                    decimal before = lot.AmountGrams;
                    var color = WaxParticleColor.ToUnits(lot.MeanColor);
                    Require(Load(state.NextTransactionId++, lot, bulk) && melting.LoadedBeadCount == start + expected,
                        "275 投入数が一致しません。");
                    Require(lot.AmountGrams == before - expected * 0.3m &&
                        (state.FindLot(lot.LotId) == null) == (lot.AmountGrams == 0m), "275 在庫の消費量が不一致です。");
                    for (int bead = start; bead < melting.LoadedBeadCount; bead++)
                    {
                        var ratios = melting.KindRatiosForBead(bead);
                        Require(melting.ShapeIdForBead(bead) == lot.ShapeId && melting.ColorUnitsForBead(bead) == color &&
                            ratios.Count == lot.KindRatios.Count && lot.KindRatios.All(pair => ratios[pair.Key] == pair.Value),
                            "275 粒の形・色・種類構成がロットと一致しません。");
                        var kinds = Enumerable.Range(0, melting.PortionsPerBead)
                            .Select(portion => melting.KindForPortion(bead, portion, WaxKind.GlueGun)).ToArray();
                        Require(lot.KindRatios.All(pair => kinds.Count(kind => kind == pair.Key) ==
                            pair.Value * melting.PortionsPerBead), "275 粒子の種類配分が不一致です。");
                    }
                }

                CheckLoad(red, false, 1);
                melting.Heating = true;
                melting.Step(5.005f, WaxKind.GlueGun, (_, _, _) => true);
                int remaining = melting.RemainingParticles(0);
                Require(remaining > 0 && remaining < melting.PortionsPerBead, "275 最初の粒が部分融解していません。");
                CheckLoad(gold, true, 2);
                Require(WaxWorkshopAdapter.AvailableBeads(gold) == 0m && gold.AmountGrams == 0.03m,
                    "275 端数の在庫が残っていません。");
                CheckLoad(mixed, true, 5);
                Require(melting.Heating && melting.RemainingParticles(0) == remaining &&
                    melting.ColorUnitsForBead(0) == WaxParticleColor.RedUnits && melting.ShapeIdForBead(0) == "heart" &&
                    melting.KindForPortion(0, 0, WaxKind.GlueGun) == WaxKind.Tenacious &&
                    melting.ColorUnitsForBead(1) == WaxParticleColor.GoldUnits && melting.ShapeIdForBead(1) == "star" &&
                    melting.KindForPortion(1, 0, WaxKind.GlueGun) == WaxKind.Sunflower,
                    "275 追加投入で先に入れた粒の情報または溶融状態が変わりました。");
                melting.Step(0.006f, WaxKind.GlueGun, (_, _, _) => true);
                Require(melting.RemainingParticles(0) == remaining - 1, "275 融解の端数が失われました。");
                string before = WaxProductSave.Snapshot(state);
                Require(!Load(state.NextTransactionId, mixed, false) && !Load(state.NextTransactionId, mixed, true) &&
                    melting.LoadedBeadCount == 8 && WaxProductSave.Snapshot(state) == before,
                    "275 8粒の上限を超えて投入しました。");
                Require(WaxProductSave.Snapshot(save.Load()) == before, "275 保存・再開後の在庫が不一致です。");
                onJudgmentLine?.Invoke("[275] PASS 形・色・種類構成、溶融中の追加、0.3g単位の消費、8粒の上限と保存");

                melting.Reset();
                Require(!Load(state.NextTransactionId, gold, false) && !Load(state.NextTransactionId - 1, mixed, false)
                    && !melting.HasBatch && WaxProductSave.Snapshot(state) == before,
                    "275 端数の投入または取引の再送が成立しました。");
                CheckLoad(mixed, true, 5);
                CheckLoad(mixed, true, 3);
                Require(melting.LoadedBeadCount == 8 && mixed.AmountGrams == 2.1m,
                    "275 まとめて投入した粒数または残量が不一致です。");
                onJudgmentLine?.Invoke("[275] PASS まとめて投入の在庫・5粒・空き枠の制限と再送の拒否");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        internal static IEnumerable<object> CheckTrayReset(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("276 リセット時の皿の未融解ビーズ返却", 0f) == true) yield break;
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState();
                var transactions = new WaxProductTransactions(state, save);
                var melting = new WaxBeadMelting();
                var ratios = new Dictionary<WaxKind, decimal> { [WaxKind.Runny] = 0.25m, [WaxKind.Tenacious] = 0.75m };
                var colour = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 2000) + new WaxColorTotals(1, 2, 3);
                var mixed = WaxLot.CreateMixed(state.NextLotId++, "heart", 0.6m, colour, ratios,
                    WaxGlitterKind.Silver, 101, true);
                var goldColour = WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 3100);
                var gold = new WaxLot(state.NextLotId++, "star", 0.93m, goldColour,
                    WaxKind.Sunflower, WaxGlitterKind.None, 0, false);
                state.Lots.Add(mixed);
                state.Lots.Add(gold);

                bool Load(WaxLot lot, bool bulk) => WaxWorkshopAdapter.TryLoadFromTray(
                    state, transactions, state.NextTransactionId++, lot.LotId, melting, WaxKind.GlueGun, bulk);
                bool Return(long id) => melting.TryReturnTrayBeads(beads =>
                    WaxWorkshopAdapter.TryReturnToTray(state, transactions, id, beads));
                void Reset()
                {
                    Require(Return(state.NextTransactionId++), "276 返却を確定できません。");
                    melting.Reset();
                    Require(WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                        "276 返却後の保存内容が不一致です。");
                }

                Require(Load(mixed, true) && Load(gold, true) && state.FindLot(mixed.LotId) == null &&
                    gold.AmountGrams == 0.03m, "276 複数ロットからの投入に失敗しました。");
                Require(!Return(state.NextTransactionId - 1) && state.FindLot(mixed.LotId) == null &&
                    gold.AmountGrams == 0.03m, "276 取引の再送で在庫が変わりました。");
                Reset();
                var restored = state.FindLot(mixed.LotId);
                Require(state.Lots.Count == 2 && restored != null && restored.AmountGrams == 0.6m &&
                    restored.ShapeId == "heart" && restored.ColourTotals == colour && restored.IsReuse &&
                    restored.GlitterKind == WaxGlitterKind.Silver && restored.GlitterUnits == 101 &&
                    restored.KindRatios.Count == ratios.Count && ratios.All(pair => restored.KindRatios[pair.Key] == pair.Value) &&
                    state.FindLot(gold.LotId) == gold && gold.AmountGrams == 0.93m && gold.ColourTotals == goldColour,
                    "276 溶融前の返却で元のロットの量・組成が復元されませんでした。");
                onJudgmentLine?.Invoke("[276] PASS 溶融前の全量返却、消えたロットの再生成と保存");

                Require(Load(restored, false), "276 溶融用の粒を投入できません。");
                melting.Heating = true;
                melting.Step(10f, WaxKind.GlueGun, (_, _, _) => true);
                Require(melting.RemainingParticles(0) == 0 && Load(gold, false), "276 溶融と追加投入に失敗しました。");
                melting.Step(1f, WaxKind.GlueGun, (_, _, _) => true);
                int remaining = melting.RemainingParticles(1);
                Require(remaining > 0 && remaining < melting.PortionsPerBead && Load(restored, false) &&
                    state.FindLot(mixed.LotId) == null && melting.RemainingParticles(2) == melting.PortionsPerBead,
                    "276 溶融済み・部分融解・未融解の粒を用意できません。");
                Reset();
                Require(state.Lots.Count == 2 && state.FindLot(mixed.LotId)?.AmountGrams == 0.3m &&
                    gold.AmountGrams == 0.63m, "276 未融解の1粒だけが返却されませんでした。");
                onJudgmentLine?.Invoke("[276] PASS 溶融後の未融解ビーズ1粒だけを0.3g返却");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("233a 工房の材料予約・投入・復帰", 0f) == true) yield break;
            Require(WaxWorkshopAdapter.ParticlesForGrams(1.5m) == 5000 &&
                WaxWorkshopAdapter.GramsForParticles(5000) == 1.5m, "233a グラムと粒子数の換算が不一致です。");
            onJudgmentLine?.Invoke("PASS 233a 1.5g と5000粒子の相互換算");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState();
                var transactions = new WaxProductTransactions(state, save);
                var colour = WaxParticleColor.BatchColorUnits * 2;
                var lot = new WaxLot(state.NextLotId++, "bead", 3.0m, colour,
                    WaxKind.GlitterTenacious, WaxGlitterKind.Gold, 1000, true);
                state.Lots.Add(lot);
                bool Reserve(long id, long lotId, decimal grams)
                    => WaxWorkshopAdapter.TryReserve(state, transactions, id, lotId, grams);
                bool Load(long id) => WaxWorkshopAdapter.TryMarkLoaded(state, transactions, id);
                bool Cancel(long id) => WaxWorkshopAdapter.TryCancel(state, transactions, id);

                string before = WaxProductSave.Snapshot(state);
                Require(!Reserve(1, lot.LotId, 3.1m) && !Reserve(1, state.NextLotId, 1.5m) &&
                    !Reserve(1, lot.LotId, 0m) && !Reserve(1, lot.LotId, -1m) &&
                    !Load(1) && !Cancel(1) && !WaxWorkshopAdapter.ReturnBatchToStock(state) &&
                    WaxProductSave.Snapshot(state) == before && save.Generation == 0,
                    "233a 無効な予約またはバッチなしの操作で状態が変わりました。");

                long splitId = state.NextLotId;
                Require(Reserve(1, lot.LotId, 1.5m), "233a 半量を予約できません。");
                var batch = state.WorkshopBatch;
                Require(state.Lots.Count == 1 && state.Lots[0] == lot && lot.AmountGrams == 1.5m &&
                    batch != null && batch.LotId == splitId && state.NextLotId == splitId + 1 &&
                    batch.AmountGrams == 1.5m &&
                    !state.WorkshopBatchLoaded && lot.ColourTotals + batch.ColourTotals == colour &&
                    lot.GlitterUnits + batch.GlitterUnits == 1000, "233a 分割後の量・組成・予約状態が不一致です。");
                before = WaxProductSave.Snapshot(state);
                Require(!Reserve(2, lot.LotId, 0.5m) && !Reserve(1, lot.LotId, 1.5m) &&
                    WaxProductSave.Snapshot(state) == before && save.Generation == 1,
                    "233a 追加予約または予約の再送で状態が変わりました。");
                onJudgmentLine?.Invoke("PASS 233a 半量予約と総量保存、無効な操作・追加予約・再送の拒否");

                CheckRestoration(state, save, colour);
                Require(Cancel(2), "233a 予約済みのバッチをキャンセルできません。");
                CheckStock(state, colour);
                // バッチが消えた後も、確定済みの取引IDで再分割されないことを確認する。
                before = WaxProductSave.Snapshot(state);
                Require(!Reserve(1, lot.LotId, 1.5m) && WaxProductSave.Snapshot(state) == before,
                    "233a キャンセル後の再送でロットが再分割されました。");
                onJudgmentLine?.Invoke("PASS 233a 予約済みバッチの保存・読込、復帰、キャンセルと再送の拒否");

                Require(Reserve(3, lot.LotId, 3.0m) && state.Lots.Count == 0 &&
                    state.WorkshopBatch == lot && lot.AmountGrams == 3.0m && lot.ColourTotals == colour &&
                    !state.WorkshopBatchLoaded, "233a 全量の予約でロットまたは予約状態が変わりました。");
                Require(Load(4) && state.WorkshopBatchLoaded && state.WorkshopBatch == lot,
                    "233a 予約済みバッチを投入できません。");
                before = WaxProductSave.Snapshot(state);
                Require(!Load(5) && WaxProductSave.Snapshot(state) == before,
                    "233a 2回目の投入で状態が変わりました。");
                CheckRestoration(state, save, colour);
                Require(Cancel(5) && state.Lots.Count == 1 && state.Lots[0] == lot,
                    "233a 投入済みのロットをそのまま在庫に戻せません。");
                CheckStock(state, colour);
                onJudgmentLine?.Invoke("PASS 233a 全量予約、投入と二重投入の拒否、投入済みバッチの保存・読込、復帰、キャンセル");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckRestoration(WaxProductState state, WaxProductSave save, WaxColorTotals colour)
        {
            var loaded = save.Load();
            Require(WaxProductSave.Snapshot(loaded) == WaxProductSave.Snapshot(state),
                "233a 保存と読込の往復でバッチまたは段階が変わりました。");
            Require(WaxWorkshopAdapter.ReturnBatchToStock(loaded), "233a 読込後にバッチを復帰できません。");
            CheckStock(loaded, colour);
        }

        private static void CheckStock(WaxProductState state, WaxColorTotals colour)
        {
            Require(state.WorkshopBatch == null && !state.WorkshopBatchLoaded && state.Lots.Count == 1,
                "233a 復帰後のバッチまたはロット数が不正です。");
            var lot = state.Lots[0];
            Require(lot.LotId == 1 && lot.ShapeId == "bead" && lot.AmountGrams == 3.0m && lot.ColourTotals == colour &&
                lot.GlitterUnits == 1000 && lot.GlitterKind == WaxGlitterKind.Gold && lot.IsReuse &&
                lot.KindRatios[WaxKind.GlitterTenacious] == 1m, "233a 復帰後の量または組成が不一致です。");
        }
    }
}
#endif
