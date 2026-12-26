#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxBlendExecutionChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("調合ガイドの実行", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 500 };
                var transactions = new WaxProductTransactions(state, save);

                bool Execute(IReadOnlyList<WaxGuideStep> steps, long purchaseId, long blendId, out long resultId)
                    => WaxBlendExecution.TryExecuteGuide(state, transactions, purchaseId, blendId,
                        steps, "octagon", out resultId);

                void Reject(IReadOnlyList<WaxGuideStep> steps, long purchaseId, long blendId)
                {
                    string before = WaxProductSave.Snapshot(state);
                    Require(!Execute(steps, purchaseId, blendId, out long id) && id == 0 &&
                        WaxProductSave.Snapshot(state) == before, "238c 拒否したガイドで製品状態が変わりました。");
                }

                var red = Stock(state, WaxParticleColor.RedUnits, 2);
                var gold = Stock(state, WaxParticleColor.GoldUnits, 2);
                var half = Guide(state, (WaxParticleColor.Red + WaxParticleColor.Gold) * 0.5f, 4);
                Require(Execute(half, 1, 2, out long mixedId) && state.Lots.Count == 1 &&
                    mixedId != red.LotId && mixedId != gold.LotId && state.MoneyYen == 500,
                    "238c 赤と金の在庫が全量消費されませんでした。");
                var mixed = state.Lots.Single();
                Require(mixed.LotId == mixedId && mixed.AmountGrams == 1.2m &&
                    mixed.ColourTotals == red.ColourTotals + gold.ColourTotals,
                    "238c 赤と金の等量調合で量または色合計が不一致です。");
                onJudgmentLine?.Invoke("PASS 238c 赤と金の在庫だけで等量調合");

                state.UnlockedColourIds.Add("blue");
                var blue = Guide(state, WaxParticleColor.Blue, 1);
                Require(blue.Count == 1 && blue[0].ColourId == "blue", "238c 青の購入ステップが不一致です。");
                Require(Execute(blue, 20, 21, out long blueId) && state.Lots.Count == 2 &&
                    state.MoneyYen == 500 - WaxShopCatalog.Find("blue").YenPerPiece,
                    "238c 青の購入または支払額が不一致です。");
                var result = state.Lots.Single(lot => lot.LotId == blueId);
                Require(result.AmountGrams == 0.3m &&
                    result.ColourTotals == Totals(WaxParticleColor.ToUnits(WaxParticleColor.Blue), 1),
                    "238c 購入した青の調合結果が不一致です。");
                onJudgmentLine?.Invoke("PASS 238c 青の購入と単色調合");

                Reject(blue, 20, 21);
                Reject(new[] { new WaxGuideStep { LotId = mixedId, Pieces = 1 } }, 20, 2);
                onJudgmentLine?.Invoke("PASS 238c 購入と調合の取引ID再送で二重購入・二重消費を防止");

                state.UnlockedColourIds.Add("red");
                foreach (int pieces in new[] { 5, 2 })
                {
                    var stock = Stock(state, WaxParticleColor.RedUnits, 1);
                    var steps = Guide(state, WaxParticleColor.Red, pieces);
                    long money = state.MoneyYen;
                    Require(steps.Count == 2 && steps[0].LotId == stock.LotId && steps[0].Pieces == 1 &&
                        steps[1].ColourId == "red" && steps[1].Pieces == pieces - 1,
                        "238c 赤の在庫と購入の内訳が不一致です。");
                    Require(Execute(steps, pieces + 5, pieces + 6, out long id) &&
                        state.MoneyYen == money - WaxShopCatalog.Find("red").YenPerPiece * (pieces - 1),
                        "238c 赤の不足分を購入して調合できませんでした。");
                    var lot = state.Lots.Single(item => item.LotId == id);
                    Require(lot.AmountGrams == pieces * 0.3m &&
                        lot.ColourTotals == Totals(WaxParticleColor.RedUnits, pieces) &&
                        !state.Lots.Contains(stock), "238c 赤の調合結果または在庫消費が不一致です。");
                    state.Lots.Remove(lot);
                }
                onJudgmentLine?.Invoke("PASS 238c 赤の在庫1粒と購入4粒で1.5g、購入1粒の同一ロット合算");

                var buyRed = new WaxGuideStep { ColourId = "red", Pieces = 1 };
                var buyBlue = new WaxGuideStep { ColourId = "blue", Pieces = 1 };
                state.MoneyYen = WaxShopCatalog.Find("red").YenPerPiece + WaxShopCatalog.Find("blue").YenPerPiece - 1;
                Reject(new[] { buyRed, buyBlue }, 30, 32);
                Reject(new[] { new WaxGuideStep { ColourId = "gold", Pieces = 1 } }, 30, 32);
                Reject(new[] { buyRed, new WaxGuideStep { LotId = blueId, Pieces = 2 } }, 30, 32);
                onJudgmentLine?.Invoke("PASS 238c 購入合計に対する残高不足、未解放色、在庫不足の事前拒否");

                // 2件目の取引ID 20 は青の購入で確定済み。
                state.MoneyYen++;
                Require(!Execute(new[] { buyRed, buyBlue }, 19, 22, out long failedId) && failedId == 0 &&
                    state.IsCommitted(19) && !state.IsCommitted(22) &&
                    state.MoneyYen == WaxShopCatalog.Find("blue").YenPerPiece &&
                    state.Lots.Any(lot => lot.AmountGrams == 0.3m &&
                        lot.ColourTotals == Totals(WaxParticleColor.RedUnits, 1)) &&
                    WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                    "238c 2件目の購入失敗時に確定済みの購入が保持されませんでした。");
                onJudgmentLine?.Invoke("PASS 238c 購入途中の失敗で確定済みの購入を保持");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            yield return null;
        }

        private static IReadOnlyList<WaxGuideStep> Guide(WaxProductState state, Color target, int pieces)
        {
            Require(WaxBlendGuide.FindGuide(state, target, pieces, out var guide),
                "238c 調合ガイドを作成できませんでした。");
            return guide.Steps;
        }

        private static WaxLot Stock(WaxProductState state, Vector3Int units, int pieces)
        {
            var lot = new WaxLot(state.NextLotId++, WaxShopCatalog.ShapeId, pieces * WaxBeadMelting.GramsPerBead,
                Totals(units, pieces), WaxShopCatalog.Kind, WaxShopCatalog.GlitterKind,
                WaxShopCatalog.GlitterUnits, WaxShopCatalog.IsReuse);
            state.Lots.Add(lot);
            return lot;
        }

        private static WaxColorTotals Totals(Vector3Int units, int pieces)
            => WaxColorTotals.FromUnits(units, pieces * WaxBeadMelting.ParticlesPerBead);
    }
}
#endif
