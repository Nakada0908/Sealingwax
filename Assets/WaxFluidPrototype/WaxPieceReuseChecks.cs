#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxPieceReuseChecks
    {
        private const long U = WaxParticleColor.Units;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));

                // 1. 通常の溶かし戻し：5000粒子（1.5g）の完成品 → 4000粒子（1.2g）の再利用ロット。
                var state = new WaxProductState();
                var transactions = new WaxProductTransactions(state, save);
                var piece = new WaxFinishedPiece
                {
                    PieceId = 1,
                    HeadId = "default",
                    ParticleCount = 5000,
                    ColourTotals = new WaxColorTotals(5000 * U, 0, 0),
                    GlitterKind = WaxGlitterKind.Gold,
                    GlitterUnits = 100,
                    KindRatios = new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 1m },
                    Location = WaxPieceLocation.Hand,
                };
                state.FinishedPieces.Add(piece);
                Require(WaxPieceReuse.TryMeltBackPiece(state, transactions, 1, 1, out long lotId) && lotId > 0,
                    "245 完成品を溶かし戻せませんでした。");
                Require(state.FinishedPieces.Count == 0 && state.Lots.Count == 1,
                    "245 溶かし戻し後の完成品・ロットの件数が不正です。");
                var lot = state.Lots[0];
                Require(lot.IsReuse && lot.ShapeId == "octagon" && lot.AmountGrams == 1.2m,
                    "245 再利用ロットの形・量が不正です。");
                Require(lot.ColourTotals == new WaxColorTotals(4000 * U, 0, 0),
                    "245 再利用ロットの色合計が 0.8 倍になっていません。");
                Require(lot.GlitterKind == WaxGlitterKind.Gold && lot.GlitterUnits == 80,
                    "245 再利用ロットのラメが 0.8 倍になっていません。");
                Require(lot.KindRatios.Count == 1 && lot.KindRatios[WaxKind.Tenacious] == 1m,
                    "245 再利用ロットの種類比率が引き継がれていません。");
                Require(save.Generation == 1, "245 溶かし戻しが保存されていません。");
                onJudgmentLine?.Invoke("PASS 245 通常の溶かし戻し（量・色・ラメ・種類比率）");
                yield return null;

                // 2. 混合色の配分：合計が必ず目標総和に一致し、比率が保たれる。
                var mixed = new WaxFinishedPiece
                {
                    PieceId = 2,
                    HeadId = "default",
                    ParticleCount = 999,
                    ColourTotals = new WaxColorTotals(501 * U, 299 * U, 199 * U),
                    Location = WaxPieceLocation.Hand,
                };
                state.FinishedPieces.Add(mixed);
                Require(WaxPieceReuse.TryMeltBackPiece(state, transactions, 2, 2, out long mixedLotId),
                    "245 混合色の完成品を溶かし戻せませんでした。");
                var mixedLot = state.Lots.Find(candidate => candidate.LotId == mixedLotId);
                long expectedSum = (long)(999 * 0.8m) * U;
                long actualSum = mixedLot.ColourTotals.R + mixedLot.ColourTotals.G + mixedLot.ColourTotals.B;
                Require(actualSum == expectedSum, "245 混合色の配分で色合計が目標総和と一致しません。");
                Require(Math.Abs(mixedLot.ColourTotals.R - 501m / 999m * expectedSum) <= U &&
                        Math.Abs(mixedLot.ColourTotals.G - 299m / 999m * expectedSum) <= U &&
                        Math.Abs(mixedLot.ColourTotals.B - 199m / 999m * expectedSum) <= U,
                    "245 混合色の配分で比率が保たれていません。");
                onJudgmentLine?.Invoke("PASS 245 混合色の最大剰余配分");
                yield return null;

                // 3. 上限：既存の再利用在庫と合わせて 100g を超える場合は失敗し、状態が変わらない。
                var capState = new WaxProductState();
                var capTransactions = new WaxProductTransactions(capState, save);
                capState.Lots.Add(WaxLot.CreateMixed(1, "octagon", 99.5m,
                    new WaxColorTotals(1000 * U, 0, 0),
                    new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 1m },
                    WaxGlitterKind.None, 0, true));
                capState.NextLotId = 2;
                var capPiece = new WaxFinishedPiece
                {
                    PieceId = 1,
                    HeadId = "default",
                    ParticleCount = 5000,
                    ColourTotals = new WaxColorTotals(5000 * U, 0, 0),
                    Location = WaxPieceLocation.Hand,
                };
                capState.FinishedPieces.Add(capPiece);
                Require(!WaxPieceReuse.TryMeltBackPiece(capState, capTransactions, 1, 1, out long capLotId) &&
                        capLotId == 0 && capState.FinishedPieces.Count == 1 && capState.Lots.Count == 1,
                    "245 再利用在庫の上限を超える溶かし戻しを拒否できませんでした。");
                // ちょうど 100g（98.8g + 1.2g）は成功し、失敗した取引 ID も再利用できる。
                capState.Lots[0] = WaxLot.CreateMixed(1, "octagon", 98.8m,
                    new WaxColorTotals(1000 * U, 0, 0),
                    new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 1m },
                    WaxGlitterKind.None, 0, true);
                Require(WaxPieceReuse.TryMeltBackPiece(capState, capTransactions, 1, 1, out capLotId) &&
                        capLotId > 0 && capState.FinishedPieces.Count == 0,
                    "245 ちょうど上限 100g の溶かし戻しができませんでした。");
                onJudgmentLine?.Invoke("PASS 245 再利用在庫の上限（超過拒否・ちょうど 100g は可）");
                yield return null;

                // 4. 展示中の完成品と存在しない完成品は対象外。
                var guardState = new WaxProductState();
                var guardTransactions = new WaxProductTransactions(guardState, save);
                var displayed = new WaxFinishedPiece
                {
                    PieceId = 7,
                    HeadId = "default",
                    ParticleCount = 5000,
                    ColourTotals = new WaxColorTotals(5000 * U, 0, 0),
                    Location = WaxPieceLocation.Displayed,
                };
                guardState.FinishedPieces.Add(displayed);
                Require(!WaxPieceReuse.TryMeltBackPiece(guardState, guardTransactions, 1, 7, out _) &&
                        !WaxPieceReuse.TryMeltBackPiece(guardState, guardTransactions, 2, 999, out _) &&
                        guardState.FinishedPieces.Count == 1 && guardState.Lots.Count == 0,
                    "245 展示中・存在しない完成品の溶かし戻しを拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 245 展示中・存在しない完成品の拒否");
                yield return null;

                // 5. 粒子数と種類比率を持たない旧形式では色合計から粒子数を推定する。
                var legacyState = new WaxProductState();
                var legacyTransactions = new WaxProductTransactions(legacyState, save);
                var legacy = new WaxFinishedPiece
                {
                    PieceId = 3,
                    HeadId = "default",
                    ColourTotals = new WaxColorTotals(0, 5000 * U, 0),
                    KindRatios = null,
                    Location = WaxPieceLocation.Hand,
                };
                legacyState.FinishedPieces.Add(legacy);
                Require(WaxPieceReuse.TryMeltBackPiece(legacyState, legacyTransactions, 1, 3, out long legacyLotId),
                    "245 種類比率を持たない完成品を溶かし戻せませんでした。");
                var legacyLot = legacyState.Lots.Find(candidate => candidate.LotId == legacyLotId);
                Require(legacyLot.AmountGrams == 1.2m && legacyLot.KindRatios.Count == 0 &&
                        legacyLot.GlitterKind == WaxGlitterKind.None,
                    "245 旧形式の完成品の再利用ロットの内容が不正です。");
                onJudgmentLine?.Invoke("PASS 245 種類比率なし（旧形式）の溶かし戻し");
                yield return null;

                // 6. 赤と白の同じ5ビーズ分を、標準・高精細の両解像度で溶かし戻す。
                decimal expectedGrams = WaxBeadMelting.DefaultBatchParticles * WaxPieceReuse.RetentionRatio
                    * WaxBeadMelting.GramsPerParticle;
                var colours = new[] { WaxParticleColor.RedUnits, WaxParticleColor.ToUnits(WaxParticleColor.White) };
                foreach (int portions in new[] { WaxBeadMelting.ParticlesPerBead, WaxBeadMelting.FineParticlesPerBead })
                foreach (var units in colours)
                {
                    var colourState = new WaxProductState();
                    var colourTransactions = new WaxProductTransactions(colourState, save);
                    long particleCount = WaxBeadMelting.BeadsPerBatch * portions;
                    colourState.FinishedPieces.Add(new WaxFinishedPiece
                    {
                        PieceId = 1,
                        HeadId = "default",
                        ParticleCount = particleCount,
                        PortionsPerBead = portions,
                        ColourTotals = WaxColorTotals.FromUnits(units, particleCount),
                        Location = WaxPieceLocation.Hand,
                    });
                    Require(WaxPieceReuse.TryMeltBackPiece(colourState, colourTransactions, 1, 1, out _) &&
                            colourState.Lots.Count == 1 && colourState.Lots[0].AmountGrams == expectedGrams,
                        $"245 色 {units}・{particleCount} 粒子の戻り量が {expectedGrams}g と一致しません。");
                }
                onJudgmentLine?.Invoke("PASS 245 赤・白の戻り量が標準・高精細の両解像度で一致");
                yield return null;
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
#endif
