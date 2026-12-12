#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxSpoonResidueChecks
    {
        [MenuItem("シーリングワックス/検証/10-2 スプーンのこびりつきと再利用")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "10-2 の検証に必要なシェーダーを使用できません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            var parent = new GameObject("10-2 再利用検証用") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                using var stage = new WaxMeltingStage(parent.transform, lit, fluid);
                bool returnsAndColor = CheckReturnsAndColor(fluid, stage);
                bool cap = CheckCap();
                bool peel = CheckPeel(fluid);
                Require(returnsAndColor && cap && peel, "[10-2] FAIL");
            }
            finally { UnityEngine.Object.DestroyImmediate(parent); }
        }

        private static bool CheckReturnsAndColor(WaxFluidSimulation fluid, WaxMeltingStage stage)
        {
            var stock = new WaxThinSheetStock();
            fluid.ResetSolidificationTrial();
            Vector4[] seal = Positions(fluid);
            decimal input = fluid.Count * WaxBeadMelting.GramsPerParticle;
            decimal normalReturn = stock.MeltUnsoldSeal(fluid.ReadColorTotals(), false);
            decimal afterNormal = stock.MixedGrams;
            bool normal = Report(input == 1.5m && normalReturn == 1.2m && afterNormal == normalReturn,
                $"普通のスプーン {input:F3}g → {normalReturn:F3}g（在庫 {afterNormal:F3}g）");

            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(seal, seal.Length, new int[seal.Length], WaxThermalModel.AmbientTemperature),
                "金色の封蝋を準備できません。");
            input = fluid.Count * WaxBeadMelting.GramsPerParticle;
            decimal fluorineReturn = stock.MeltUnsoldSeal(fluid.ReadColorTotals(), true);
            decimal afterFluorine = stock.MixedGrams;
            bool fluorine = Report(input == 1.5m && fluorineReturn == 1.5m && afterFluorine - afterNormal == fluorineReturn,
                $"フッ素加工スプーン {input:F3}g → {fluorineReturn:F3}g（在庫 {afterFluorine:F3}g）");

            const decimal expectedFraction = 1.2m / 2.7m;
            int expectedUnits = (int)decimal.Round(expectedFraction * WaxParticleColor.Units);
            decimal mixedColor = stock.MixedRedFraction;
            var batch = new WaxBeadMelting();
            bool prepared = stock.TryPrepareMixedBatch(batch);
            decimal taken = afterFluorine - stock.MixedGrams;
            bool secondDrawRejected = !stock.TryPrepareMixedBatch(new WaxBeadMelting());
            fluid.ResetMelting();
            stage.ResetTools();
            batch.Heating = true;
            batch.Step(20f, fluid.Kind, (bead, first, count) => stage.Emit(bead, first, count, batch.Temperature, batch));
            var colors = new int[fluid.Count];
            if (colors.Length > 0) fluid.RedUnits.GetData(colors, 0, 0, colors.Length);
            int minUnits = colors.DefaultIfEmpty(-1).Min();
            int maxUnits = colors.DefaultIfEmpty(-1).Max();
            decimal emitted = fluid.Count * WaxBeadMelting.GramsPerParticle;
            bool mix = Report(prepared && taken == 1.5m && stock.MixedGrams == 1.2m && secondDrawRejected
                && mixedColor == expectedFraction && stock.MixedRedFraction == mixedColor
                && emitted == taken && minUnits == expectedUnits && maxUnits == expectedUnits,
                $"混合色 赤比率 {mixedColor:F9}（期待 {expectedFraction:F9}）、仕込み {taken:F3}g／残り {stock.MixedGrams:F3}g、"
                + $"融解 {emitted:F3}g の全粒子の赤色単位 {minUnits}～{maxUnits}（期待 {expectedUnits}）");
            return normal && fluorine && mix;
        }

        private static bool CheckCap()
        {
            var stock = new WaxThinSheetStock();
            for (int seal = 0; seal < 9; seal++) stock.MeltUnsoldSeal(0, true);
            stock.MeltUnsoldSeal(WaxParticleColor.BatchRedUnits, false);
            decimal before = stock.MixedGrams;
            decimal color = stock.MixedRedFraction;
            decimal rejected = stock.MeltUnsoldSeal((long)WaxBeadMelting.MaximumParticles * WaxParticleColor.Units, true);
            decimal normalRejected = stock.MeltUnsoldSeal(0, false);
            decimal after = stock.MixedGrams;
            decimal afterColor = stock.MixedRedFraction;
            bool exactFit = stock.TryMake(WaxThinSheetColor.Gold, 1);
            bool nextBatchRejected = !stock.TryMake(WaxThinSheetColor.Red, 2)
                && stock.Count == 0 && stock.BatchResidueGrams == 0.3m;
            return Report(before == 14.7m && rejected == 0m && normalRejected == 0m && after == before && afterColor == color
                && exactFit && stock.MixedGrams == 15m && nextBatchRejected,
                $"上限 在庫 {before:F3}g ＋ 1.500g／1.200g を試行 → 回収 {rejected:F3}g／{normalRejected:F3}g、在庫 {after:F3}g、"
                + $"赤比率 {color:F9} → {afterColor:F9}、0.300g を追加後 {stock.MixedGrams:F3}g");
        }

        private static bool CheckPeel(WaxFluidSimulation fluid)
        {
            var stock = new WaxThinSheetStock();
            bool sheetStockFull = stock.TryMake(WaxThinSheetColor.Gold, WaxThinSheetStock.MaxBeads);
            const int portions = WaxBeadMelting.ParticlesPerBead;
            var positions = new Vector4[portions + 1];
            Array.Fill(positions, new Vector4(0f, 4f, 0f, 0f), 0, portions);
            positions[portions] = new Vector4(4f, WaxFluidSimulation.ParticleRadius, 0f, 1f);
            var colors = new int[positions.Length];
            Array.Fill(colors, WaxParticleColor.Units, 0, portions / 2);
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions, positions.Length, colors, WaxThermalModel.AmbientTemperature),
                "スプーンの固化蝋を準備できません。");

            var fullStock = new WaxThinSheetStock();
            for (int seal = 0; seal < 10; seal++) fullStock.MeltUnsoldSeal(0, true);
            bool fullRejected = !fullStock.TryCollectSpoonPeel(fluid, out _) && !fluid.HasPouredInitialState
                && fullStock.MixedGrams == 15m;
            decimal before = stock.MixedGrams;
            bool collected = stock.TryCollectSpoonPeel(fluid, out int scraped);
            fluid.Reset();
            decimal added = stock.MixedGrams - before;
            return Report(sheetStockFull && fullRejected && collected && scraped == portions && added == 0.3m
                && stock.Count == 10 && stock.MixedRedFraction == 0.25m && fluid.Count == 1,
                $"削り取り {scraped * WaxBeadMelting.GramsPerParticle:F3}g → 混合 {added:F3}g、"
                + $"ペラペラ {stock.Count}/10枚、下地 {fluid.Count}粒子、混合満杯時の削り取り拒否={fullRejected}");
        }

        private static bool Report(bool passed, string numbers)
        {
            Debug.Log($"[10-2] {(passed ? "PASS" : "FAIL")} {numbers}");
            return passed;
        }
    }
}
#endif
