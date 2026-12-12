#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // Like 03-2, run the real GPU kernels without editing a scene or prefab.
    // 04-1 color conservation; the 04-2 surface checks live in the Surface partial file.
    public static partial class WaxParticleColorChecks
    {
        [MenuItem("シーリングワックス/検証/04-1 色の総量保存")]
        public static void Run()
        {
            WaxBeadMeltingChecks.RunMixPour(); // Includes the 03-1 integer mass regression checks.
            CheckColorConservation();
            Debug.Log("04-1 色の総量保存に合格しました。初期・融解途中・未撹拌・撹拌途中・撹拌後・注ぎ後・押印引き継ぎ・再実行を確認済み。赤0.600000g＋金0.900000g＝1.5g、色の許容差は±0.000001g。粒子表示と表面表示の筋は試験シーンでも確認してください。");
        }

        internal static void CheckColorConservation()
        {
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            // 混ざり方を比較する制御試験では従来の蝋を使う。
            fluid.SetWaxKind(WaxKind.Runny);

            foreach (bool lowAmount in new[] { false, true })
            {
                fluid.Reset(lowAmount, true);
                long red = fluid.ExpectedRedUnits;
                Require(red > 0 && red < (long)fluid.Count * WaxParticleColor.Units, "初期配置に２色がありません。");
                CheckTotals(fluid, red, "押印の初期配置");
                Steps(fluid, 120);
                CheckTotals(fluid, red, "押印の途中");
            }

            CheckLocalExchange(fluid);
            CheckBatch(fluid);
            fluid.ResetMelting();
            Require(fluid.Count == 0 && fluid.ExpectedRedUnits == 0 && fluid.ReadColorTotals() == 0,
                "空のスプーンに前回の色が残っています。");
        }

        private static void CheckLocalExchange(WaxFluidSimulation fluid)
        {
            float y = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonCurvature * 64f
                + WaxFluidSimulation.ParticleRadius * Mathf.Sqrt(1f + 4f * WaxFluidSimulation.SpoonCurvature
                    * WaxFluidSimulation.SpoonCurvature * 64f);
            var positions = new[]
            {
                new Vector4(8f, y, 0f, 0f),
                new Vector4(8f, y + WaxFluidSimulation.Spacing, 0f, 0f),
                new Vector4(-8f, y, 0f, 0f) // Outside the other particles' support and rod influence.
            };
            var colors = new[] { WaxParticleColor.Units, 0, WaxParticleColor.Units };
            long expected = 2L * WaxParticleColor.Units;
            fluid.ResetMelting();
            Require(!fluid.TryAppendParticles(positions, 3, new[] { -1, 0, 0 })
                && fluid.Count == 0 && fluid.ExpectedRedUnits == 0, "不正な色の生成失敗時に量が変わりました。");
            Require(fluid.TryAppendParticles(positions, 3, colors), "交換試験の粒子を生成できません。");
            Steps(fluid, 240);
            CheckTotals(fluid, expected, "未撹拌");
            int[] idle = ReadColors(fluid);
            Require(idle[0] - idle[1] > WaxParticleColor.Units * 0.8f, "混ぜていないのに色の境界が消えました。");

            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions, 3, colors), "撹拌試験の粒子を生成できません。");
            // Use the same rod interaction as 03-2. Follow the pair to keep it inside the rod's influence.
            var current = new Vector4[3];
            for (int step = 0; step < 240; step++)
            {
                fluid.Positions.GetData(current, 0, 0, 3);
                Vector3 tip = new(current[0].x, current[0].y, current[0].z);
                fluid.SetStirrer(true, tip, Vector3.forward * 24f);
                fluid.Step(false, 28f, 0f);
                if (step == 3)
                {
                    CheckTotals(fluid, expected, "筋が残る撹拌途中");
                    int[] partial = ReadColors(fluid);
                    Require(partial[0] > partial[1] && partial[0] < WaxParticleColor.Units && partial[1] > 0,
                        "筋が残る途中の色交換を確認できません。");
                }
            }
            CheckTotals(fluid, expected, "均一に近い撹拌後");
            int[] mixed = ReadColors(fluid);
            Require(Math.Abs(mixed[0] - mixed[1]) < WaxParticleColor.Units * 0.1f,
                "同じ配合で混ぜ続けても均一に近づきません。");
            Require(mixed[2] == WaxParticleColor.Units, "離れた粒子の色が交換されました。");
        }

        private static void CheckBatch(WaxFluidSimulation fluid)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "ビーズ検証用のシェーダーが見つかりません。");
            var parent = new GameObject("色の総量検証用") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                fluid.ResetMelting();
                using var stage = new WaxMeltingStage(parent.transform, lit, fluid);
                var model = new WaxBeadMelting();
                Require(model.AddBatch(), "ビーズを投入できません。");
                CheckBatchTotals(fluid, model, "全量が固形の初期状態");
                model.Heating = true;
                bool sawPartial = false;
                Func<int, int, int, bool> emit = (bead, first, count) => stage.Emit(bead, first, count, model.Temperature);
                for (int step = 0; step < 1800; step++)
                {
                    model.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, emit);
                    fluid.SetSpoonTemperature(model.SpoonTemperature);
                    stage.StepStirrer(false, 3f);
                    fluid.Step(false, 28f, 0f);
                    if (step % 120 == 0)
                    {
                        CheckBatchTotals(fluid, model, "融解途中");
                        sawPartial |= fluid.Count > 0 && model.SolidGrams > 0m;
                    }
                }
                Require(sawPartial && model.SolidGrams == 0m && fluid.Count == WaxBeadMelting.MaximumParticles,
                    "固液共存を経て全量1.5gが溶けませんでした。");
                CheckBatchTotals(fluid, model, "未撹拌の融解後");
                double unmixedVariance = Variance(ReadColors(fluid));
                Require(unmixedVariance > 0.05, "混ぜる前に色の筋が消えています。");
                for (int step = 0; step < 1440; step++)
                {
                    stage.StepStirrer(true, 3f);
                    fluid.Step(false, 28f, 0f);
                    if (step == 239)
                    {
                        CheckBatchTotals(fluid, model, "棒で撹拌途中");
                    }
                }
                CheckBatchTotals(fluid, model, "棒で撹拌後");
                Require(Variance(ReadColors(fluid)) < unmixedVariance, "03-2のかき混ぜ棒で色が混ざりません。");

                fluid.SetStirrer(false, Vector3.zero, Vector3.zero);
                fluid.SetSpoonPose(75f, 0f);
                Steps(fluid, 1200);
                CheckBatchTotals(fluid, model, "注いだ後");
                int pouredCount = fluid.ReadPouredCount();
                Require(pouredCount > 0, "色の付いた蝋を注げませんでした。");
                var positions = new Vector4[fluid.Count];
                fluid.Positions.GetData(positions, 0, 0, positions.Length);
                int[] colors = ReadColors(fluid);
                var pouredColors = new List<int>();
                long containedRed = 0;
                long pouredRed = 0;
                for (int i = 0; i < colors.Length; i++)
                {
                    if (positions[i].w >= 0.5f)
                    {
                        pouredColors.Add(colors[i]);
                        pouredRed += colors[i];
                    }
                    else
                    {
                        containedRed += colors[i];
                    }
                }
                Require(pouredColors.Count == pouredCount && containedRed + pouredRed == WaxParticleColor.BatchRedUnits,
                    "スプーン内と注いだ分の色が投入量と一致しません。");
                Require((fluid.Count - pouredCount) * WaxBeadMelting.GramsPerParticle
                    + pouredCount * WaxBeadMelting.GramsPerParticle == 1.5m, "残量＋注いだ量が1.5gではありません。");
                Require(fluid.CapturePouredWax(), "注いだ色を保存できません。");
                fluid.Reset();
                Require(fluid.Count == pouredCount, "押印への引き継ぎで量が変わりました。");
                CheckTotals(fluid, pouredRed, "押印に引き継いだ後");
                int[] captured = ReadColors(fluid);
                for (int i = 0; i < captured.Length; i++)
                {
                    Require(captured[i] == pouredColors[i], "押印への切替で粒子の色が変わりました。");
                }
                for (int step = 0; step < 60; step++)
                {
                    fluid.Step(true, 2.3f, 0f);
                }
                CheckTotals(fluid, pouredRed, "引き継いだ蝋の押印後");
                fluid.Reset();
                CheckTotals(fluid, pouredRed, "注いだ配置の再実行");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        private static void CheckBatchTotals(WaxFluidSimulation fluid, WaxBeadMelting model, string phase)
        {
            long solidRed = 0;
            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
            {
                solidRed += (long)model.RemainingParticles(bead) * WaxParticleColor.BeadRedUnits(bead);
            }
            Require(model.SolidGrams + fluid.Count * WaxBeadMelting.GramsPerParticle == model.InputGrams,
                phase + "：固形分＋液体分が投入量と一致しません。");
            CheckTotals(fluid, WaxParticleColor.BatchRedUnits - solidRed, phase);
        }

        private static void CheckTotals(WaxFluidSimulation fluid, long expectedRed, string phase)
        {
            int[] colors = ReadColors(fluid);
            long red = 0;
            long gold = 0;
            foreach (int color in colors)
            {
                Require(color >= 0 && color <= WaxParticleColor.Units, phase + "：色成分が範囲外です。");
                red += color;
                gold += WaxParticleColor.Units - color;
            }
            long expectedGold = (long)fluid.Count * WaxParticleColor.Units - expectedRed;
            Require(Math.Abs(WaxParticleColor.Grams(red - expectedRed)) <= WaxParticleColor.ToleranceGrams
                && Math.Abs(WaxParticleColor.Grams(gold - expectedGold)) <= WaxParticleColor.ToleranceGrams,
                phase + "：赤または金の総量が許容差を超えています。");
            Require(red == expectedRed && fluid.ReadColorTotals() == red && fluid.ColorErrorUnits == 0,
                phase + "：整数の色総量または画面計測が一致しません。");
        }

        private static int[] ReadColors(WaxFluidSimulation fluid)
        {
            var colors = new int[fluid.Count];
            if (colors.Length > 0)
            {
                fluid.RedUnits.GetData(colors, 0, 0, colors.Length);
            }
            return colors;
        }

        private static double Variance(int[] colors)
        {
            double mean = 0;
            foreach (int color in colors)
            {
                mean += color / (double)WaxParticleColor.Units;
            }
            mean /= colors.Length;
            double variance = 0;
            foreach (int color in colors)
            {
                variance += Math.Pow(color / (double)WaxParticleColor.Units - mean, 2);
            }
            return variance / colors.Length;
        }

        private static void Steps(WaxFluidSimulation fluid, int count)
        {
            for (int step = 0; step < count; step++)
            {
                fluid.Step(false, 28f, 0f);
            }
        }
    }
}
#endif
