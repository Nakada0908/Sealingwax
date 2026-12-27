#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunMixedProductContractChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("239b5 復帰契約と旧セーブ互換", 0f) == true) yield break;
            CheckMixedLotWorkshopRoundTrip();
            onJudgmentLine?.Invoke("[239b5] PASS 混合ロット（3種循環小数）の予約・投入・保存/読込・キャンセル復帰と旧セーブ互換");

            Require(SystemInfo.supportsComputeShaders, "239b5 には Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "239b5 流体またはスプーンのシェーダーが見つかりません。");

            if (reportProgress?.Invoke("239b5 非対称部分注湯と残渣シート", 0.2f) == true) yield break;
            foreach (var demo in InventoryCheckDemo("239b5 非対称部分注湯", shader, lit))
                demo.CheckAsymmetricPartialPour(onJudgmentLine);
            yield return null;

            foreach (var step in CheckLivePartialPour(shader, lit, onJudgmentLine, reportProgress))
                yield return step;
            yield return null;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            WaxStampHead generated = null;
            try
            {
                var head = WaxStampHead.LoadSnowflake(out generated);
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));

                if (reportProgress?.Invoke("239b5 混合完成品の確定", 0.55f) == true) yield break;
                foreach (var demo in InventoryCheckDemo("239b5 混合完成品", shader, lit))
                {
                    demo.LoadProductState(save);
                    demo.finishTransactionId = demo.productState.NextTransactionId;
                    demo.fluid.SetStampMode(WaxStampMode.Product, head);
                    var expected = demo.PrepareMixedFinishedPiece();
                    foreach (var step in demo.PressAndReleaseForCheck(reportProgress, demo.LogMixedPressStage))
                        yield return step;
                    if (demo.CanFinishPiece) demo.VerifyMixedFinishedPiece(save, expected, onJudgmentLine);
                }
                yield return null;

                var poolSave = new WaxProductSave(Path.Combine(directory, "pool-film-save.json"));
                if (reportProgress?.Invoke("239b5 混合残渣シートの押し込み", 0.78f) == true) yield break;
                foreach (var demo in InventoryCheckDemo("239b5 残渣シート押し込み", shader, lit))
                {
                    demo.LoadProductState(poolSave);
                    demo.finishTransactionId = demo.productState.NextTransactionId;
                    demo.fluid.SetStampMode(WaxStampMode.Product, head);
                    var prepared = demo.PreparePoolWithMixedFilm();
                    foreach (var step in demo.PressAndReleaseForCheck(reportProgress, demo.LogMixedPressStage))
                        yield return step;
                    if (demo.CanFinishPiece) demo.VerifyPoolWithMixedFilm(poolSave, prepared, onJudgmentLine);
                }
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
                Directory.Delete(directory, true);
            }
        }

        private string LogMixedPressStage(string stage)
        {
            // 離型判定用の温度・接触サマリーを更新せず、現在の相を直接読む。
            var thermal = new Vector4[fluid.Count];
            var kinds = new uint[fluid.Count];
            var phases = new WaxKindAggregation();
            if (fluid.Count > 0)
            {
                fluid.ThermalState.GetData(thermal, 0, 0, fluid.Count);
                fluid.ReadParticleKinds(kinds);
                for (int i = 0; i < fluid.Count; i++)
                    if (thermal[i].y >= -1.5f) phases.Add(kinds[i], thermal[i].z <= 0.5f);
            }
            var byKind = Enum.GetValues(typeof(WaxKind)).Cast<WaxKind>()
                .Where(kind => phases.ParticleCountFor(kind) > 0)
                .Select(kind => $"{kind}={phases.LiquidCountFor(kind)}/{phases.ParticleCountFor(kind)}");
            string fraction = phases.ParticleCount > 0
                ? $"液体={phases.LiquidFraction:P2} 固体={1f - phases.LiquidFraction:P2}" : "液体=NA 固体=NA";
            fluid.ReadGroundedPoolGate();
            var film = densityRenderer.PoolFilmSheet;
            string sheet = film == null ? "" : $" シート消費={film.Consumed} 種類=[{string.Join(", ", film.Film.KindCounts)}]";
            string line = $"[{gameObject.name} {stage}] 高さ={stampHeight:F4}mm "
                + $"下限={MinimumStampHeight(stampTiltDegrees * Mathf.Deg2Rad):F4}mm "
                + $"pressed={pressed} fullPress={fullPressAt >= 0f} blockedBySolid={blockedBySolid} "
                + $"FormedStamp={fluid.FormedStamp != null} outcome={fluid.PatternFormingOutcome} "
                + $"CanFinishPiece={CanFinishPiece} CanReleaseHead={fluid.CanReleaseHead} releasing={releasing} "
                + $"{fraction} 種類別液体数/総数=[{string.Join(", ", byKind)}] "
                + $"接地={fluid.HasGroundedPouredPool} 注湯数={fluid.ReadPouredCount()} "
                + $"直近の冷却倍率={fluid.LastStepCoolingScale:F2}" + sheet;
            Debug.Log(line);
            return line;
        }

        private void CheckMixedFinish(int before, IReadOnlyDictionary<WaxKind, decimal> expected)
        {
            bool finished = TryFinishPiece();
            int count = productState.FinishedPieces.Count;
            var recorded = count > before ? productState.FinishedPieces[before].KindRatios : null;
            string actual = recorded == null ? "NA" : string.Join(", ", recorded);
            string line = $"[{gameObject.name} 離型後確定] TryFinishPiece={finished} 完成品数={before}→{count} "
                + $"KindRatios=[{actual}] 期待値=[{string.Join(", ", expected)}]";
            Debug.Log(line);
            Require(finished && count == before + 1, line);
        }

        private static void CheckMixedLotWorkshopRoundTrip()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string savePath = Path.Combine(directory, WaxProductSave.FileName);
                var save = new WaxProductSave(savePath);
                var state = new WaxProductState();
                var transactions = new WaxProductTransactions(state, save);

                var red = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.ParticlesPerBead);
                var gold = WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead);
                var black = WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(WaxParticleColor.BlackIndex),
                    WaxBeadMelting.ParticlesPerBead);
                var runnyLot = new WaxLot(state.NextLotId++, "octagon", 1.0m, red,
                    WaxKind.Runny, WaxGlitterKind.None, 0, false);
                var tenaciousLot = new WaxLot(state.NextLotId++, "octagon", 1.0m, gold,
                    WaxKind.Tenacious, WaxGlitterKind.Gold, 100, false);
                var glueLot = new WaxLot(state.NextLotId++, "octagon", 1.0m, black,
                    WaxKind.GlueGun, WaxGlitterKind.Silver, 200, true);
                state.Lots.AddRange(new[] { runnyLot, tenaciousLot, glueLot });

                var inputs = new[]
                {
                    new WaxBlendInput { LotId = runnyLot.LotId, Grams = 1.0m },
                    new WaxBlendInput { LotId = tenaciousLot.LotId, Grams = 1.0m },
                    new WaxBlendInput { LotId = glueLot.LotId, Grams = 1.0m },
                };
                long tx = state.NextTransactionId++;
                Require(WaxBlending.TryBlend(state, transactions, tx, inputs, "octagon", out long mixedId),
                    "239b5 3種混合ロットを作成できません。");
                var mixed = state.Lots.Single();
                Require(mixed.LotId == mixedId && mixed.AmountGrams == 3.0m && mixed.KindRatios.Count == 3,
                    "239b5 3種混合ロットの初期状態が不正です。");
                var expectedRatios = new Dictionary<WaxKind, decimal>(mixed.KindRatios);
                var expectedColor = mixed.ColourTotals;
                long expectedGlitter = mixed.GlitterUnits;
                var expectedGlitterKind = mixed.GlitterKind;

                // 半量予約（1.5g）→ 保存/読込で KindRatios 完全一致 → ReturnBatchToStock / TryCancel で復帰。
                Require(WaxWorkshopAdapter.TryReserve(state, transactions, state.NextTransactionId++, mixedId, 1.5m),
                    "239b5 混合ロットの半量予約に失敗しました。");
                var loadedHalf = save.Load();
                Require(loadedHalf.WorkshopBatch != null && !loadedHalf.WorkshopBatchLoaded
                    && SameRatiosExact(loadedHalf.WorkshopBatch.KindRatios, expectedRatios)
                    && SameRatiosExact(loadedHalf.Lots.Single().KindRatios, expectedRatios),
                    "239b5 半量予約の保存/読込で KindRatios が変化しました。");
                Require(WaxWorkshopAdapter.ReturnBatchToStock(loadedHalf) && loadedHalf.Lots.Count == 1
                    && loadedHalf.Lots[0].AmountGrams == 3.0m
                    && loadedHalf.Lots[0].ColourTotals == expectedColor
                    && loadedHalf.Lots[0].GlitterUnits == expectedGlitter
                    && loadedHalf.Lots[0].GlitterKind == expectedGlitterKind
                    && SameRatiosExact(loadedHalf.Lots[0].KindRatios, expectedRatios),
                    "239b5 半量予約の読込後復帰で混合ロットが壊れました。");
                Require(WaxWorkshopAdapter.TryCancel(state, transactions, state.NextTransactionId++)
                    && state.WorkshopBatch == null && state.Lots.Count == 1
                    && state.Lots[0].AmountGrams == 3.0m
                    && state.Lots[0].ColourTotals == expectedColor
                    && state.Lots[0].GlitterUnits == expectedGlitter
                    && SameRatiosExact(state.Lots[0].KindRatios, expectedRatios),
                    "239b5 半量予約のキャンセルで混合ロットが無傷に戻りません。");

                // 全量予約（3.0g）→ 投入 → 保存/読込 → TryPrepareBatch で 3種配分確認 → キャンセル復帰。
                Require(WaxWorkshopAdapter.TryReserve(state, transactions, state.NextTransactionId++, mixedId, 3.0m)
                    && WaxWorkshopAdapter.TryMarkLoaded(state, transactions, state.NextTransactionId++),
                    "239b5 混合ロットの全量予約・投入に失敗しました。");
                var loadedFull = save.Load();
                Require(loadedFull.WorkshopBatchLoaded && loadedFull.WorkshopBatch != null
                    && SameRatiosExact(loadedFull.WorkshopBatch.KindRatios, expectedRatios),
                    "239b5 全量投入後の保存/読込で KindRatios が変化しました。");
                var preparedMelting = new WaxBeadMelting();
                Require(WaxWorkshopAdapter.TryPrepareBatch(loadedFull, preparedMelting)
                    && preparedMelting.RemainingForKind(WaxKind.Runny) > 0
                    && preparedMelting.RemainingForKind(WaxKind.Tenacious) > 0
                    && preparedMelting.RemainingForKind(WaxKind.GlueGun) > 0
                    && preparedMelting.RemainingPortions == preparedMelting.BatchParticleCount,
                    "239b5 復元した混合ロットを3種へ配分できません。");
                Require(WaxWorkshopAdapter.TryCancel(state, transactions, state.NextTransactionId++)
                    && state.WorkshopBatch == null && !state.WorkshopBatchLoaded && state.Lots.Count == 1
                    && state.Lots[0].LotId == mixedId && state.Lots[0].AmountGrams == 3.0m
                    && state.Lots[0].ColourTotals == expectedColor
                    && state.Lots[0].GlitterUnits == expectedGlitter
                    && SameRatiosExact(state.Lots[0].KindRatios, expectedRatios),
                    "239b5 全量投入のキャンセルで混合ロットが無傷に戻りません。");

                // 不等分割予約（0.9g / 3.0g）→ 保存/読込 → キャンセル復帰。
                // 既存の WaxLot.Add は ColourTotals 一致時のみ合算するため、復帰時はロット数が2でも総量と組成が完全保存される。
                Require(WaxWorkshopAdapter.TryReserve(state, transactions, state.NextTransactionId++, mixedId, 0.9m),
                    "239b5 混合ロットの不等分割予約に失敗しました。");
                var loadedSplit = save.Load();
                Require(loadedSplit.WorkshopBatch.AmountGrams == 0.9m
                    && loadedSplit.Lots.Single().AmountGrams == 2.1m
                    && SameRatiosExact(loadedSplit.WorkshopBatch.KindRatios, expectedRatios)
                    && SameRatiosExact(loadedSplit.Lots.Single().KindRatios, expectedRatios)
                    && loadedSplit.WorkshopBatch.ColourTotals + loadedSplit.Lots.Single().ColourTotals == expectedColor
                    && loadedSplit.WorkshopBatch.GlitterUnits + loadedSplit.Lots.Single().GlitterUnits == expectedGlitter,
                    "239b5 不等分割予約の保存/読込で総量または KindRatios が一致しません。");
                Require(WaxWorkshopAdapter.TryCancel(state, transactions, state.NextTransactionId++)
                    && state.WorkshopBatch == null && !state.WorkshopBatchLoaded
                    && state.Lots.Sum(lot => lot.AmountGrams) == 3.0m
                    && state.Lots.Aggregate(WaxColorTotals.Zero, (acc, lot) => acc + lot.ColourTotals) == expectedColor
                    && state.Lots.Sum(lot => lot.GlitterUnits) == expectedGlitter
                    && state.Lots.All(lot => SameRatiosExact(lot.KindRatios, expectedRatios)),
                    "239b5 不等分割予約のキャンセルで混合ロットの総量または KindRatios が無傷に戻りません。");

                // 旧セーブ互換：完成品に種類比率・粒子数・解像度の記録がない JSON を読み込む。
                state.FinishedPieces.Add(new WaxFinishedPiece
                {
                    PieceId = state.NextPieceId++, HeadId = "default", SizeMm = 25f,
                    ColourTotals = expectedColor, MarbleSeed = 77,
                    GlitterKind = WaxGlitterKind.Silver, GlitterUnits = expectedGlitter,
                    Location = WaxPieceLocation.Hand, CreatedSeq = 1
                });
                save.Save(state);
                var legacyJson = JObject.Parse(File.ReadAllText(savePath));
                var pieceJson = (JObject)legacyJson["State"]["FinishedPieces"][0];
                pieceJson.Remove("KindRatios");
                pieceJson.Remove("ParticleCount");
                pieceJson.Remove("PortionsPerBead");
                if (File.Exists(savePath + ".bak")) File.Delete(savePath + ".bak");
                File.WriteAllText(savePath, legacyJson.ToString());
                var legacyLoaded = save.Load();
                Require(legacyLoaded.FinishedPieces.Count == 1,
                    $"239b5 旧セーブの完成品数が不一致です。実値={legacyLoaded.FinishedPieces.Count} 期待値=1");
                var legacyPiece = legacyLoaded.FinishedPieces[0];
                string actualRatios = legacyPiece.KindRatios == null ? "null" : string.Join(", ", legacyPiece.KindRatios);
                Require(legacyPiece.KindRatios == null,
                    $"239b5 旧セーブの KindRatios が不一致です。実値=[{actualRatios}] 期待値=null");
                Require(legacyPiece.ParticleCount == 0,
                    $"239b5 旧セーブの ParticleCount が不一致です。実値={legacyPiece.ParticleCount} 期待値=0");
                Require(legacyPiece.PortionsPerBead == WaxBeadMelting.ParticlesPerBead,
                    $"239b5 旧セーブの PortionsPerBead が不一致です。実値={legacyPiece.PortionsPerBead} 期待値={WaxBeadMelting.ParticlesPerBead}");
                Require(legacyPiece.ColourTotals == expectedColor,
                    $"239b5 旧セーブの ColourTotals が不一致です。実値={legacyPiece.ColourTotals} 期待値={expectedColor}");
                Require(legacyPiece.GlitterUnits == expectedGlitter,
                    $"239b5 旧セーブの GlitterUnits が不一致です。実値={legacyPiece.GlitterUnits} 期待値={expectedGlitter}");
                Require(legacyPiece.MarbleSeed == 77,
                    $"239b5 旧セーブの MarbleSeed が不一致です。実値={legacyPiece.MarbleSeed} 期待値=77");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private WaxSpoonFilm PrepareMixedResidueFilm(
            out Dictionary<WaxKind, int> expectedResidueKinds, out Vector3Int expectedResidueGlitter,
            out Dictionary<Vector3Int, int> expectedResidueColors,
            out Dictionary<WaxKind, int> expectedPouredKinds, out WaxColorTotals expectedPouredColor,
            out Vector3Int expectedPouredGlitter)
        {
            meltingMode = true;
            ResetTrial();
            fluid.ResetMelting();
            beadMelting.Reset();
            var ratios = new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 0.5m, [WaxKind.GlueGun] = 0.5m };
            Require(beadMelting.AddBatch(kindRatios: ratios), "239b5 混合バッチを仕込めません。");
            beadMelting.Heating = true;
            for (int i = 0; i < 60 && beadMelting.SolidGrams > 0m; i++)
                beadMelting.Step(1f, fluid.Kind, (_, _, _) => true);
            beadMelting.Heating = false;
            Require(beadMelting.SolidGrams == 0m, "239b5 混合バッチが融解しません。");

            const int residueTenacious = 450;
            const int residueGlue = 150;
            const int pouredTenacious = 2050;
            const int pouredGlue = 2350;
            int total = residueTenacious + residueGlue + pouredTenacious + pouredGlue;
            Require(total == beadMelting.BatchParticleCount, "239b5 非対称検証の粒子数がバッチと一致しません。");

            var positions = new Vector4[total];
            var colors = new Vector3Int[total];
            var glitter = new Vector3Int[total];
            var kinds = new uint[total];
            var red = WaxParticleColor.RedUnits;
            var gold = WaxParticleColor.GoldUnits;

            // Unity のコンパイラでは out 引数をローカル関数から触れないため、集計はローカル変数で行い最後に代入する。
            var residueColors = new Dictionary<Vector3Int, int>();
            var residueKinds = new Dictionary<WaxKind, int>();
            var residueGlitter = Vector3Int.zero;
            var pouredKinds = new Dictionary<WaxKind, int>();
            var pouredColor = WaxColorTotals.Zero;
            var pouredGlitter = Vector3Int.zero;

            int index = 0;
            void Add(int count, bool poured, WaxKind kind, Vector3Int color, Vector3Int dose)
            {
                for (int i = 0; i < count; i++, index++)
                {
                    positions[index] = poured
                        ? new Vector4(2f, fluid.CollisionRadius, 0f, 1f)
                        : new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + 1f, 0f, 0f);
                    colors[index] = color;
                    glitter[index] = dose;
                    kinds[index] = (uint)kind;
                    if (poured)
                    {
                        pouredKinds.TryGetValue(kind, out int c);
                        pouredKinds[kind] = c + 1;
                        pouredColor += color;
                        pouredGlitter += dose;
                    }
                    else
                    {
                        residueColors.TryGetValue(color, out int c);
                        residueColors[color] = c + 1;
                        residueKinds.TryGetValue(kind, out int k);
                        residueKinds[kind] = k + 1;
                        residueGlitter += dose;
                    }
                }
            }

            // 残渣 600 粒子（Tenacious 450 / GlueGun 150、比率 0.75 / 0.25）と注ぎ 4400 粒子（2050 / 2350）の非対称分割。
            Add(residueTenacious, false, WaxKind.Tenacious, red, new Vector3Int(10, 0, 0));
            Add(residueGlue, false, WaxKind.GlueGun, gold, new Vector3Int(0, 20, 0));
            Add(pouredTenacious, true, WaxKind.Tenacious, red, new Vector3Int(10, 0, 0));
            Add(pouredGlue, true, WaxKind.GlueGun, gold, new Vector3Int(0, 20, 0));

            expectedResidueColors = residueColors;
            expectedResidueKinds = residueKinds;
            expectedResidueGlitter = residueGlitter;
            expectedPouredKinds = pouredKinds;
            expectedPouredColor = pouredColor;
            expectedPouredGlitter = pouredGlitter;

            Require(fluid.TryAppendParticles(positions, total, colors,
                WaxThermalModel.InitialWaxTemperature, glitter, kinds: kinds),
                "239b5 非対称分割の粒子を投入できません。");
            fluid.SetInventoryCheckPourCounts(pouredTenacious + pouredGlue, 0);
            CompleteSpoonFilm();

            Require(!meltingMode && spoonFilmStock.Count == 1, "239b5 残渣シートが生成されません。");
            return spoonFilmStock.Sheets[0];
        }

        private void CheckAsymmetricPartialPour(Action<string> onJudgmentLine)
        {
            WaxSpoonFilm film = PrepareMixedResidueFilm(
                out var expectedResidueKinds, out var expectedResidueGlitter, out var expectedResidueColors,
                out var expectedPouredKinds, out var expectedPouredColor, out var expectedPouredGlitter);

            // 注がれた側の種類・色・ラメ実績一致。
            var actualPouredKinds = fluid.ReadKindCounts();
            var gpuKinds = new uint[fluid.Count];
            fluid.ReadParticleKinds(gpuKinds);
            Require(fluid.Count == 4400
                && SameKindCounts(actualPouredKinds, expectedPouredKinds)
                && SameKindCounts(CountKinds(gpuKinds), expectedPouredKinds)
                && fluid.ReadColorTotals() == expectedPouredColor
                && WaxGlitterChecks.Sum(WaxGlitterChecks.ReadGlitter(fluid)) == expectedPouredGlitter,
                "239b5 非対称部分注湯の注がれた側の種類・色・ラメが実績と一致しません。");

            // 残渣シート側の種類・比率・色・ラメ実績一致。
            Require(film.ResidueParticleCount == 600
                && SameKindCounts(film.KindCounts, expectedResidueKinds)
                && film.KindRatios.Count == 2
                && film.KindRatios[WaxKind.Tenacious] == 0.75m
                && film.KindRatios[WaxKind.GlueGun] == 0.25m
                && film.GlitterUnits == expectedResidueGlitter
                && SameFilmColors(film, expectedResidueColors, 600),
                "239b5 非対称部分注湯の残渣シートの種類・比率・色・ラメが実績と一致しません。");

            // 両側合算で総量が保存されること。
            Require(actualPouredKinds[WaxKind.Tenacious] + film.KindCounts[WaxKind.Tenacious] == 2500
                && actualPouredKinds[WaxKind.GlueGun] + film.KindCounts[WaxKind.GlueGun] == 2500
                && expectedPouredGlitter + film.GlitterUnits == new Vector3Int(25000, 50000, 0),
                "239b5 非対称部分注湯の合計が元バッチと一致しません。");

            onJudgmentLine?.Invoke("[239b5] PASS 非対称部分注湯: 注ぎ側(2050/2350)と残渣シート(450/150・0.75/0.25)が実績一致");
        }

        private static IEnumerable<object> CheckLivePartialPour(ComputeShader shader, Shader lit,
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.ResetMelting();
            using var stage = new WaxMeltingStage(null, lit, fluid);
            var batch = new WaxBeadMelting { Heating = true, TemperatureLimit = 90f };
            var ratios = new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 0.5m, [WaxKind.GlueGun] = 0.5m };
            Require(batch.AddBatch(addedKind: WaxGlitterKind.Silver, addedGrams: WaxGlitter.DefaultAddedGrams,
                kindRatios: ratios), "239b5 実注湯の混合バッチを投入できません。");

            bool Emit(int bead, int first, int count) => stage.Emit(bead, first, count, batch.Temperature, batch);
            batch.Step(60f, fluid.Kind, (_, _, _) => false);
            fluid.SetSpoonTemperature(batch.SpoonTemperature);
            for (int step = 0; step < 300 && batch.RemainingPortions > 0; step++)
            {
                batch.Step(0.1f, fluid.Kind, Emit);
                fluid.Step(false, RaisedStampHeight, 0f);
                if (step % 15 == 0) yield return null;
            }
            Require(batch.RemainingPortions == 0 && fluid.Count == batch.BatchParticleCount,
                "239b5 実注湯の全量融解が完了しません。");

            batch.Heating = false;
            bool stoppedEarly = false;
            for (int step = 1; step <= 480; step++)
            {
                float tilt = Mathf.Min(75f, 80f * step * WaxFluidSimulation.StepSeconds);
                if (tilt < 75f || (step - 1) * WaxFluidSimulation.StepSeconds * 80f < 75f)
                    fluid.SetSpoonPose(tilt, 0f);
                fluid.SetSpoonTemperature(batch.SpoonTemperature);
                fluid.Step(false, RaisedStampHeight, 0f);
                if (step % 12 != 0) continue;
                int pouredNow = fluid.ReadPouredCount();
                if (pouredNow >= 500 && fluid.Count - pouredNow >= WaxSpoonFilm.MinResidueParticles)
                {
                    var checkPositions = Positions(fluid);
                    int residueNow = 0;
                    for (int i = 0; i < checkPositions.Length; i++)
                        if (checkPositions[i].w < 0.5f) residueNow++;
                    if (residueNow >= WaxSpoonFilm.MinResidueParticles)
                    {
                        stoppedEarly = true;
                        break;
                    }
                }
                if (reportProgress?.Invoke("239b5 実注湯の途中止め", 0.3f + step / 2400f) == true) yield break;
                yield return null;
            }
            Require(stoppedEarly, "239b5 実注湯で注ぎと残渣が共存する途中停止に到達しません。");

            // 捕捉直前に GPU から実績を採取。
            var positions = Positions(fluid);
            var colors = new Vector3Int[fluid.Count];
            fluid.ReadParticleColors(colors, fluid.Count);
            var glitter = WaxGlitterChecks.ReadGlitter(fluid);
            var kinds = new uint[fluid.Count];
            fluid.ReadParticleKinds(kinds);

            var expectedPouredKinds = new Dictionary<WaxKind, int>();
            var expectedResidueKinds = new Dictionary<WaxKind, int>();
            var expectedResidueColors = new Dictionary<Vector3Int, int>();
            WaxColorTotals expectedPouredColor = WaxColorTotals.Zero;
            Vector3Int expectedPouredGlitter = Vector3Int.zero;
            Vector3Int expectedResidueGlitter = Vector3Int.zero;
            int expectedPouredCount = 0;
            int expectedResidueCount = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                if (positions[i].w >= WaxFluidSimulation.OutsideTrayParticle) continue;
                var kind = (WaxKind)kinds[i];
                if (positions[i].w < 0.5f)
                {
                    expectedResidueCount++;
                    expectedResidueKinds.TryGetValue(kind, out int kc);
                    expectedResidueKinds[kind] = kc + 1;
                    expectedResidueColors.TryGetValue(colors[i], out int cc);
                    expectedResidueColors[colors[i]] = cc + 1;
                    expectedResidueGlitter += glitter[i];
                }
                else
                {
                    expectedPouredCount++;
                    expectedPouredKinds.TryGetValue(kind, out int kc);
                    expectedPouredKinds[kind] = kc + 1;
                    expectedPouredColor += colors[i];
                    expectedPouredGlitter += glitter[i];
                }
            }

            Require(fluid.CapturePouredWax(out int residueCount, out var residueColors,
                out var residueKinds, out var residueGlitter),
                "239b5 実注湯の途中捕捉に失敗しました。");
            WaxSpoonFilm film = WaxSpoonFilm.TryCreate(batch, residueColors, 2395, DateTime.UtcNow,
                residueKinds, residueGlitter);
            Require(film != null
                && residueCount == expectedResidueCount
                && residueGlitter == expectedResidueGlitter
                && SameKindCounts(residueKinds, expectedResidueKinds)
                && SameKindCounts(film.KindCounts, expectedResidueKinds)
                && film.GlitterUnits == expectedResidueGlitter
                && SameFilmColors(film, expectedResidueColors, expectedResidueCount)
                && SameRatiosFromCounts(film.KindRatios, expectedResidueKinds),
                "239b5 実注湯の残渣シートが実績と一致しません。");

            fluid.Reset();
            var pouredGpuKinds = new uint[fluid.Count];
            fluid.ReadParticleKinds(pouredGpuKinds);
            Require(fluid.Count == expectedPouredCount
                && SameKindCounts(fluid.ReadKindCounts(), expectedPouredKinds)
                && SameKindCounts(CountKinds(pouredGpuKinds), expectedPouredKinds)
                && fluid.ReadColorTotals() == expectedPouredColor
                && WaxGlitterChecks.Sum(WaxGlitterChecks.ReadGlitter(fluid)) == expectedPouredGlitter,
                "239b5 実注湯の注がれた側が実績と一致しません。");

            onJudgmentLine?.Invoke($"[239b5] PASS 実GPU途中止め部分注湯: 注ぎ{expectedPouredCount}粒子・残渣シート{expectedResidueCount}粒子が実績一致");
        }

        private (int before, WaxColorTotals colour, Dictionary<WaxKind, decimal> ratios, long glitterUnits, WaxGlitterKind glitterKind)
            PrepareMixedFinishedPiece()
        {
            WaxPatternFormingChecks.PrepareFormingPile(fluid);
            var positions = Positions(fluid);
            float temperature = fluid.Temperature;
            int total = positions.Length;
            float groundOffset = fluid.CollisionRadius - positions.Min(position => position.y);
            int tenaciousCount = total * 60 / 100;
            int glueCount = total * 25 / 100;

            var colors = new Vector3Int[total];
            var glitter = new Vector3Int[total];
            var kinds = new uint[total];
            var kindCounts = new Dictionary<WaxKind, int>();
            WaxColorTotals expectedColor = WaxColorTotals.Zero;
            long gold = 0, silver = 0, aurora = 0;

            var red = WaxParticleColor.RedUnits;
            var goldColor = WaxParticleColor.GoldUnits;
            var black = WaxParticleColor.PaletteUnits(WaxParticleColor.BlackIndex);

            for (int i = 0; i < total; i++)
            {
                positions[i].y += groundOffset;
                positions[i].w = 1f;
                WaxKind kind;
                Vector3Int color;
                Vector3Int dose;
                if (i < tenaciousCount)
                {
                    kind = WaxKind.Tenacious;
                    color = red;
                    dose = new Vector3Int(2, 0, 0);
                }
                else if (i < tenaciousCount + glueCount)
                {
                    kind = WaxKind.GlueGun;
                    color = goldColor;
                    dose = new Vector3Int(0, 5, 0);
                }
                else
                {
                    kind = WaxKind.Runny;
                    color = black;
                    dose = new Vector3Int(0, 0, 1);
                }
                kinds[i] = (uint)kind;
                colors[i] = color;
                glitter[i] = dose;
                expectedColor += color;
                gold += dose.x;
                silver += dose.y;
                aurora += dose.z;
                kindCounts.TryGetValue(kind, out int c);
                kindCounts[kind] = c + 1;
            }

            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions, total, colors, temperature, glitter, kinds: kinds),
                "239b5 3種混合完成品の蝋を投入できません。");
            fluid.SetInventoryCheckPourCounts(total, 0);
            Require(fluid.CapturePouredWax(), "239b5 3種混合完成品の蝋を捕捉できません。");
            Debug.Log($"[{gameObject.name} 捕捉時] 注湯数={fluid.ReadPouredCount()}");
            fluid.Reset();
            Require(!CanFinishPiece, "239b5 押印前に完成品を確定できます。");

            var expectedRatios = kindCounts.ToDictionary(pair => pair.Key, pair => pair.Value / (decimal)total);
            return (productState.FinishedPieces.Count, expectedColor, expectedRatios, gold + silver + aurora, WaxGlitterKind.Silver);
        }

        private void VerifyMixedFinishedPiece(WaxProductSave save,
            (int before, WaxColorTotals colour, Dictionary<WaxKind, decimal> ratios, long glitterUnits, WaxGlitterKind glitterKind) expected,
            Action<string> onJudgmentLine)
        {
            CheckMixedFinish(expected.before, expected.ratios);
            var piece = productState.FinishedPieces[expected.before];
            Require(piece.ColourTotals == expected.colour
                && piece.GlitterUnits == expected.glitterUnits
                && piece.GlitterKind == expected.glitterKind
                && SameRatiosExact(piece.KindRatios, expected.ratios),
                "239b5 確定した混合完成品の組成が一致しません。");

            var loaded = save.Load();
            Require(loaded.FinishedPieces.Count == expected.before + 1
                && loaded.FinishedPieces[expected.before].ColourTotals == expected.colour
                && loaded.FinishedPieces[expected.before].GlitterUnits == expected.glitterUnits
                && loaded.FinishedPieces[expected.before].GlitterKind == expected.glitterKind
                && SameRatiosExact(loaded.FinishedPieces[expected.before].KindRatios, expected.ratios),
                "239b5 読込後の混合完成品の組成が一致しません。");

            onJudgmentLine?.Invoke("[239b5] PASS 3種混合完成品の確定・保存/読込で色・ラメ・KindRatios が完全一致");
        }

        private (int before, WaxSpoonFilm film, int poolCount, Dictionary<WaxKind, decimal> expectedRatios, long expectedGlitter)
            PreparePoolWithMixedFilm()
        {
            WaxSpoonFilm film = PrepareMixedResidueFilm(out _, out var filmGlitter, out _, out _, out _, out _);
            Require(film.KindCounts[WaxKind.Tenacious] == 450 && film.KindCounts[WaxKind.GlueGun] == 150
                && filmGlitter == new Vector3Int(4500, 3000, 0),
                "239b5 押し込み検証用シートの前提組成が一致しません。");

            // 純種 Runny（ラメなし）のプールを準備し、混合残渣シートを載せる。
            meltingMode = false;
            fluid.SetWaxKind(WaxKind.Runny);
            WaxPatternFormingChecks.PrepareFormingPile(fluid);
            var positions = Positions(fluid);
            float temperature = fluid.Temperature;
            int poolCount = positions.Length;
            float groundOffset = fluid.CollisionRadius - positions.Min(position => position.y);
            var runnyKinds = new uint[poolCount];
            Array.Fill(runnyKinds, (uint)WaxKind.Runny);
            for (int i = 0; i < poolCount; i++)
            {
                positions[i].y += groundOffset;
                positions[i].w = 1f;
            }
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions, poolCount, temperature: temperature, kinds: runnyKinds),
                "239b5 シート押し込み用の蝋を投入できません。");
            fluid.SetInventoryCheckPourCounts(poolCount, 0);
            Require(fluid.CapturePouredWax(), "239b5 シート押し込み用のプールを捕捉できません。");
            Debug.Log($"[{gameObject.name} 捕捉時] 注湯数={fluid.ReadPouredCount()}");
            fluid.Reset();

            fluid.ReadGroundedPoolGate();
            for (int i = 0; i < 600 && !CanPlacePoolFilm; i++)
            {
                fluid.Step(false, RaisedStampHeight, 0f);
                fluid.ReadGroundedPoolGate();
            }
            Require(CanPlacePoolFilm, "239b5 プールが接地せずシートを載せられません。");
            selectedInventoryFilm = film;
            PlacePoolFilm();
            Require(densityRenderer.PoolFilmSheet?.Film == film && spoonFilmStock.Count == 0,
                "239b5 混合残渣シートをプールに載せられません。");

            int combinedTotal = poolCount + 450 + 150;
            var expectedRatios = new Dictionary<WaxKind, decimal>
            {
                [WaxKind.Runny] = poolCount / (decimal)combinedTotal,
                [WaxKind.Tenacious] = 450 / (decimal)combinedTotal,
                [WaxKind.GlueGun] = 150 / (decimal)combinedTotal,
            };
            long expectedGlitter = filmGlitter.x + filmGlitter.y + filmGlitter.z;
            return (productState.FinishedPieces.Count, film, poolCount, expectedRatios, expectedGlitter);
        }

        private void VerifyPoolWithMixedFilm(WaxProductSave save,
            (int before, WaxSpoonFilm film, int poolCount, Dictionary<WaxKind, decimal> expectedRatios, long expectedGlitter) expected,
            Action<string> onJudgmentLine)
        {
            Require(densityRenderer.PoolFilmSheet?.Consumed == true
                && expected.film.KindCounts[WaxKind.Tenacious] == 450
                && expected.film.KindCounts[WaxKind.GlueGun] == 150
                && fluid.ReadKindCounts().Count == 1
                && fluid.ReadKindCounts()[WaxKind.Runny] == expected.poolCount,
                "239b5 押印後のシートまたはプールの種類情報が変化しました。");

            CheckMixedFinish(expected.before, expected.expectedRatios);
            var piece = productState.FinishedPieces[expected.before];
            Require(piece.MarbleSeed == expected.film.MarbleSeed
                && piece.ParticleCount == expected.poolCount + expected.film.ResidueParticleCount
                && piece.GlitterUnits == expected.expectedGlitter
                && piece.GlitterKind == WaxGlitterKind.Gold
                && SameRatiosExact(piece.KindRatios, expected.expectedRatios),
                "239b5 シート押し込み後の完成品に種類情報またはラメが引き継がれていません。");

            var loaded = save.Load();
            Require(loaded.FinishedPieces.Count == expected.before + 1
                && loaded.FinishedPieces[expected.before].MarbleSeed == expected.film.MarbleSeed
                && loaded.FinishedPieces[expected.before].ParticleCount == piece.ParticleCount
                && loaded.FinishedPieces[expected.before].GlitterUnits == expected.expectedGlitter
                && loaded.FinishedPieces[expected.before].GlitterKind == WaxGlitterKind.Gold
                && SameRatiosExact(loaded.FinishedPieces[expected.before].KindRatios, expected.expectedRatios),
                "239b5 読込後のシート押し込み完成品の組成が一致しません。");

            onJudgmentLine?.Invoke("[239b5] PASS 混合残渣シートのプール押し込み: 確定・保存/読込で3種組成とラメ・シードを保持");
        }

        private static Dictionary<WaxKind, int> CountKinds(uint[] kinds)
        {
            var counts = new Dictionary<WaxKind, int>();
            for (int i = 0; i < kinds.Length; i++)
            {
                if (!WaxKindAggregation.IsValidKind(kinds[i])) continue;
                var kind = (WaxKind)kinds[i];
                counts.TryGetValue(kind, out int c);
                counts[kind] = c + 1;
            }
            return counts;
        }

        private static bool SameKindCounts(IReadOnlyDictionary<WaxKind, int> actual,
            IReadOnlyDictionary<WaxKind, int> expected)
        {
            if (actual == null || expected == null || actual.Count != expected.Count) return false;
            foreach (var pair in expected)
                if (!actual.TryGetValue(pair.Key, out int value) || value != pair.Value) return false;
            return true;
        }

        private static bool SameRatiosExact(IReadOnlyDictionary<WaxKind, decimal> actual,
            IReadOnlyDictionary<WaxKind, decimal> expected)
        {
            if (actual == null || expected == null || actual.Count != expected.Count) return false;
            foreach (var pair in expected)
                if (!actual.TryGetValue(pair.Key, out decimal value) || value != pair.Value) return false;
            return true;
        }

        private static bool SameRatiosFromCounts(IReadOnlyDictionary<WaxKind, decimal> actual,
            IReadOnlyDictionary<WaxKind, int> counts)
        {
            long total = 0;
            foreach (var pair in counts) total += pair.Value;
            if (total == 0) return actual.Count == 0;
            var expected = counts.ToDictionary(pair => pair.Key, pair => pair.Value / (decimal)total);
            return SameRatiosExact(actual, expected);
        }

        private static bool SameFilmColors(WaxSpoonFilm film,
            IReadOnlyDictionary<Vector3Int, int> expected, int residueCount)
        {
            if (film.Colors == null || film.Colors.Length != expected.Count) return false;
            var seen = new HashSet<Vector3Int>();
            foreach (var color in film.Colors)
            {
                if (!seen.Add(color.Units) || !expected.TryGetValue(color.Units, out int count)) return false;
                if (BitConverter.ToInt32(BitConverter.GetBytes(color.Fraction), 0)
                    != BitConverter.ToInt32(BitConverter.GetBytes(count / (float)residueCount), 0))
                    return false;
            }
            return true;
        }
    }
}
#endif
