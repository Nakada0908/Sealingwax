#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxWorkshopAdapterChecks
    {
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
