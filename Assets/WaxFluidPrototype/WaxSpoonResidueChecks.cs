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
        [MenuItem("シーリングワックス/検証/個別チェック/スプーンのこびりつきと再利用（10-2）")]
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
                bool wallResidue = CheckWallResidue(fluid, stage);
                Require(returnsAndColor && cap && peel && wallResidue, "[10-2] FAIL");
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
            var goldSeal = new Vector3Int[seal.Length];
            Array.Fill(goldSeal, WaxParticleColor.GoldUnits);
            Require(fluid.TryAppendParticles(seal, seal.Length, goldSeal, WaxThermalModel.AmbientTemperature),
                "金色の封蝋を準備できません。");
            input = fluid.Count * WaxBeadMelting.GramsPerParticle;
            decimal fluorineReturn = stock.MeltUnsoldSeal(fluid.ReadColorTotals(), true);
            decimal afterFluorine = stock.MixedGrams;
            bool fluorine = Report(input == 1.5m && fluorineReturn == 1.5m && afterFluorine - afterNormal == fluorineReturn,
                $"フッ素加工スプーン {input:F3}g → {fluorineReturn:F3}g（在庫 {afterFluorine:F3}g）");

            decimal expectedR = (WaxParticleColor.RedUnits.x * 1.2m + WaxParticleColor.GoldUnits.x * 1.5m) / (2.7m * WaxParticleColor.Units);
            decimal expectedG = (WaxParticleColor.RedUnits.y * 1.2m + WaxParticleColor.GoldUnits.y * 1.5m) / (2.7m * WaxParticleColor.Units);
            decimal expectedB = (WaxParticleColor.RedUnits.z * 1.2m + WaxParticleColor.GoldUnits.z * 1.5m) / (2.7m * WaxParticleColor.Units);
            var expectedUnits = new Vector3Int(
                (int)decimal.Round(expectedR * WaxParticleColor.Units),
                (int)decimal.Round(expectedG * WaxParticleColor.Units),
                (int)decimal.Round(expectedB * WaxParticleColor.Units));
            (decimal r, decimal g, decimal b) mixedColor = (stock.MixedR, stock.MixedG, stock.MixedB);
            var batch = new WaxBeadMelting();
            bool prepared = stock.TryPrepareMixedBatch(batch);
            decimal taken = afterFluorine - stock.MixedGrams;
            bool secondDrawRejected = !stock.TryPrepareMixedBatch(new WaxBeadMelting());
            fluid.ResetMelting();
            stage.ResetTools();
            batch.Heating = true;
            batch.Step(20f, fluid.Kind, (bead, first, count) => stage.Emit(bead, first, count, batch.Temperature, batch));
            var colors = new Vector3Int[fluid.Count];
            if (colors.Length > 0) fluid.ColorUnits.GetData(colors, 0, 0, colors.Length);
            bool allMatch = colors.Length > 0 && colors.All(c => c == expectedUnits);
            decimal emitted = fluid.Count * WaxBeadMelting.GramsPerParticle;
            bool mix = Report(prepared && taken == 1.5m && stock.MixedGrams == 1.2m && secondDrawRejected
                && Math.Abs(mixedColor.r - expectedR) < 1e-20m
                && Math.Abs(mixedColor.g - expectedG) < 1e-20m
                && Math.Abs(mixedColor.b - expectedB) < 1e-20m
                && (stock.MixedR, stock.MixedG, stock.MixedB) == mixedColor
                && emitted == taken && allMatch,
                $"混合色 RGB ({mixedColor.r:F6},{mixedColor.g:F6},{mixedColor.b:F6})（期待 ({expectedR:F6},{expectedG:F6},{expectedB:F6})）、仕込み {taken:F3}g／残り {stock.MixedGrams:F3}g、"
                + $"融解 {emitted:F3}g の全粒子一致={allMatch}（期待 {expectedUnits}）");
            return normal && fluorine && mix;
        }

        private static bool CheckCap()
        {
            var stock = new WaxThinSheetStock();
            WaxColorTotals goldBatch = WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.DefaultBatchParticles);
            WaxColorTotals redBatch = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.DefaultBatchParticles);
            for (int seal = 0; seal < 9; seal++) stock.MeltUnsoldSeal(goldBatch, true);
            stock.MeltUnsoldSeal(WaxParticleColor.BatchColorUnits, false);
            decimal before = stock.MixedGrams;
            var color = (stock.MixedR, stock.MixedG, stock.MixedB);
            decimal rejected = stock.MeltUnsoldSeal(redBatch, true);
            decimal normalRejected = stock.MeltUnsoldSeal(goldBatch, false);
            decimal after = stock.MixedGrams;
            var afterColor = (stock.MixedR, stock.MixedG, stock.MixedB);
            bool exactFit = stock.TryMake(WaxParticleColor.GoldIndex, 1);
            bool nextBatchRejected = !stock.TryMake(WaxParticleColor.RedIndex, 2)
                && stock.Count == 0 && stock.BatchResidueGrams == 0.3m;
            return Report(before == 14.7m && rejected == 0m && normalRejected == 0m && after == before && afterColor == color
                && exactFit && stock.MixedGrams == 15m && nextBatchRejected,
                $"上限 在庫 {before:F3}g ＋ 1.500g／1.200g を試行 → 回収 {rejected:F3}g／{normalRejected:F3}g、在庫 {after:F3}g、"
                + $"RGB ({color.MixedR:F6},{color.MixedG:F6},{color.MixedB:F6})、0.300g を追加後 {stock.MixedGrams:F3}g");
        }

        private static bool CheckPeel(WaxFluidSimulation fluid)
        {
            var stock = new WaxThinSheetStock();
            bool sheetStockFull = stock.TryMake(WaxParticleColor.GoldIndex, WaxThinSheetStock.MaxBeads);
            const int portions = WaxBeadMelting.ParticlesPerBead;
            var positions = new Vector4[portions + 1];
            Array.Fill(positions, new Vector4(0f, 4f, 0f, 0f), 0, portions);
            positions[portions] = new Vector4(4f, WaxFluidSimulation.ParticleRadius, 0f, 1f);
            var colors = new Vector3Int[positions.Length];
            Array.Fill(colors, WaxParticleColor.GoldUnits);
            Array.Fill(colors, WaxParticleColor.RedUnits, 0, portions / 2);
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions, positions.Length, colors, WaxThermalModel.AmbientTemperature),
                "スプーンの固化蝋を準備できません。");

            var fullStock = new WaxThinSheetStock();
            WaxColorTotals goldBatch = WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.DefaultBatchParticles);
            for (int seal = 0; seal < 10; seal++) fullStock.MeltUnsoldSeal(goldBatch, true);
            bool fullRejected = !fullStock.TryCollectSpoonPeel(fluid, out _) && !fluid.HasPouredInitialState
                && fullStock.MixedGrams == 15m;
            decimal before = stock.MixedGrams;
            bool collected = stock.TryCollectSpoonPeel(fluid, out int scraped);
            fluid.Reset();
            decimal added = stock.MixedGrams - before;
            // 1 bead Gold residue + 0.5 bead Red + 0.5 bead Gold = 25% Red, 75% Gold.
            decimal expectedR = (WaxParticleColor.RedUnits.x * 1m + WaxParticleColor.GoldUnits.x * 3m) / (4m * WaxParticleColor.Units);
            decimal expectedG = (WaxParticleColor.RedUnits.y * 1m + WaxParticleColor.GoldUnits.y * 3m) / (4m * WaxParticleColor.Units);
            decimal expectedB = (WaxParticleColor.RedUnits.z * 1m + WaxParticleColor.GoldUnits.z * 3m) / (4m * WaxParticleColor.Units);
            return Report(sheetStockFull && fullRejected && collected && scraped == portions && added == 0.3m
                && stock.Count == 10
                && Math.Abs(stock.MixedR - expectedR) < 1e-20m
                && Math.Abs(stock.MixedG - expectedG) < 1e-20m
                && Math.Abs(stock.MixedB - expectedB) < 1e-20m
                && fluid.Count == 1,
                $"削り取り {scraped * WaxBeadMelting.GramsPerParticle:F3}g → 混合 {added:F3}g、"
                + $"ペラペラ {stock.Count}/10枚、下地 {fluid.Count}粒子、混合満杯時の削り取り拒否={fullRejected}");
        }

        private static bool CheckWallResidue(WaxFluidSimulation fluid, WaxMeltingStage stage)
        {
            // 項目81(B-2): 壁面付着（残膜）の材質・温度依存。
            // 普通スプーンの残存目標 0.3g（1000粒子）は実測裏付けのない創作値（実物の公表データなし）。
            const float dt = WaxFluidSimulation.StepSeconds;
            const float coolSpoonTemperature = 75f; // Tenacious 融点 70℃ を上回りつつ粘度が高い低温条件。
            int settleSteps = Mathf.RoundToInt(1f / dt);
            int pourSteps = Mathf.RoundToInt(4f / dt);

            int MeasureResidue(bool fluorine, float spoonTemperature, bool adhesionEnabled = true)
            {
                fluid.ResetMelting();
                fluid.SetWaxKind(WaxKind.Tenacious);
                fluid.SetFluorineSpoon(fluorine);
                fluid.SetSpoonWallAdhesionEnabled(adhesionEnabled);
                stage.ResetTools();
                float waxTemperature = WaxThermalModel.SpoonEquilibrium(spoonTemperature);
                fluid.SetSpoonTemperature(spoonTemperature);
                for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                    Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, waxTemperature),
                        "壁面付着検証用の1.5gを準備できません。");
                for (int i = 0; i < settleSteps; i++) fluid.Step(false, 28f, 0f);
                fluid.SetSpoonPose(75f, 0f);
                for (int i = 0; i < pourSteps; i++) fluid.Step(false, 28f, 0f);
                return fluid.Count - fluid.ReadPouredCount();
            }

            try
            {
                int hotNormal = MeasureResidue(false, fluid.TemperatureLimit);
                int hotFluorine = MeasureResidue(true, fluid.TemperatureLimit);
                int coolNormal = MeasureResidue(false, coolSpoonTemperature);
                int hotAdhesionOff = MeasureResidue(false, fluid.TemperatureLimit, false);
                int maxHotNormal = Mathf.RoundToInt(WaxBeadMelting.ParticlesPerBead * 1.3f); // 0.3g (=1000粒子) を大きく超えない上限
                int maxHotFluorine = WaxBeadMelting.DefaultBatchParticles / 50; // フッ素は残存 ≈ 0（2%以下）
                bool passed = hotNormal > 0 && hotNormal <= maxHotNormal
                    && hotFluorine <= maxHotFluorine && hotFluorine < hotNormal
                    && coolNormal > hotNormal;
                bool togglePassed = !fluid.FluorineSpoon && !fluid.SpoonWallAdhesionEnabled
                    && fluid.SpoonWallAdhesion == WaxFluidSimulation.FluorineSpoonWallAdhesion
                    && hotAdhesionOff <= hotFluorine;
                bool residuePassed = Report(passed,
                    $"壁面付着残存（75°・4秒・Tenacious）高温普通={hotNormal}粒子（{hotNormal * WaxBeadMelting.GramsPerParticle:F3}g）、"
                    + $"高温フッ素={hotFluorine}粒子（{hotFluorine * WaxBeadMelting.GramsPerParticle:F3}g）、"
                    + $"低温普通({coolSpoonTemperature:F0}℃)={coolNormal}粒子（{coolNormal * WaxBeadMelting.GramsPerParticle:F3}g）");
                bool toggleReported = Report(togglePassed,
                    $"こびりつき OFF（普通スプーン・高温）={hotAdhesionOff}粒子、フッ素条件={hotFluorine}粒子（OFF <= フッ素）");
                return residuePassed && toggleReported;
            }
            finally
            {
                fluid.SetFluorineSpoon(false);
                fluid.SetSpoonWallAdhesionEnabled(true);
            }
        }

        private static bool Report(bool passed, string numbers)
        {
            Debug.Log($"[10-2] {(passed ? "PASS" : "FAIL")} {numbers}");
            return passed;
        }
    }
}
#endif
