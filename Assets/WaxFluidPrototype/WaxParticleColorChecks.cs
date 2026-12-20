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
        [MenuItem("シーリングワックス/検証/過去の検証/04-1 色の総量保存")]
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
                WaxColorTotals expected = fluid.ExpectedColorUnits;
                WaxColorTotals allRed = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, fluid.Count);
                WaxColorTotals allGold = WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, fluid.Count);
                Require(expected != allRed && expected != allGold, "初期配置に２色がありません。");
                CheckTotals(fluid, expected, "押印の初期配置");
                Steps(fluid, 120);
                CheckTotals(fluid, expected, "押印の途中");
            }

            CheckLocalExchange(fluid);
            CheckBatch(fluid);
            fluid.ResetMelting();
            Require(fluid.Count == 0 && fluid.ExpectedColorUnits.IsZero && fluid.ReadColorTotals().IsZero,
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
            var colors = new[] { WaxParticleColor.RedUnits, WaxParticleColor.GoldUnits, WaxParticleColor.RedUnits };
            WaxColorTotals expected = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 2) + WaxParticleColor.GoldUnits;
            float initialDistance = Vector3.Distance(
                new Vector3(WaxParticleColor.Red.r, WaxParticleColor.Red.g, WaxParticleColor.Red.b),
                new Vector3(WaxParticleColor.Gold.r, WaxParticleColor.Gold.g, WaxParticleColor.Gold.b));
            fluid.ResetMelting();
            Require(!fluid.TryAppendParticles(positions, 3, new[] { new Vector3Int(-1, 0, 0), Vector3Int.zero, Vector3Int.zero })
                && fluid.Count == 0 && fluid.ExpectedColorUnits.IsZero, "不正な色の生成失敗時に量が変わりました。");
            Require(fluid.TryAppendParticles(positions, 3, colors), "交換試験の粒子を生成できません。");
            Steps(fluid, 240);
            CheckTotals(fluid, expected, "未撹拌");
            Vector3Int[] idle = ReadColors(fluid);
            Require(ColorDistance(idle[0], idle[1]) > initialDistance * 0.8f, "混ぜていないのに色の境界が消えました。");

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
                    Vector3Int[] partial = ReadColors(fluid);
                    float partialDistance = ColorDistance(partial[0], partial[1]);
                    Require(partialDistance > 0f && partialDistance < initialDistance
                        && partial[0] != WaxParticleColor.RedUnits && partial[1] != WaxParticleColor.GoldUnits,
                        "筋が残る途中の色交換を確認できません。");
                }
            }
            CheckTotals(fluid, expected, "均一に近い撹拌後");
            Vector3Int[] mixed = ReadColors(fluid);
            Require(ColorDistance(mixed[0], mixed[1]) < initialDistance * 0.1f,
                "同じ配合で混ぜ続けても均一に近づきません。");
            Require(mixed[2] == WaxParticleColor.RedUnits, "離れた粒子の色が交換されました。");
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
                Require(sawPartial && model.SolidGrams == 0m && fluid.Count == WaxBeadMelting.DefaultBatchParticles,
                    "固液共存を経て全量1.5gが溶けませんでした。");
                CheckBatchTotals(fluid, model, "未撹拌の融解後");
                double unmixedVariance = Variance(ReadColors(fluid));
                Require(unmixedVariance > 0.01, "混ぜる前に色の筋が消えています。");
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
                Vector3Int[] colors = ReadColors(fluid);
                var pouredColors = new List<Vector3Int>();
                WaxColorTotals containedColor = WaxColorTotals.Zero;
                WaxColorTotals pouredColor = WaxColorTotals.Zero;
                for (int i = 0; i < colors.Length; i++)
                {
                    if (positions[i].w >= 0.5f)
                    {
                        pouredColors.Add(colors[i]);
                        pouredColor += colors[i];
                    }
                    else
                    {
                        containedColor += colors[i];
                    }
                }
                Require(pouredColors.Count == pouredCount && containedColor + pouredColor == WaxParticleColor.BatchColorUnits,
                    "スプーン内と注いだ分の色が投入量と一致しません。");
                Require((fluid.Count - pouredCount) * WaxBeadMelting.GramsPerParticle
                    + pouredCount * WaxBeadMelting.GramsPerParticle == 1.5m, "残量＋注いだ量が1.5gではありません。");
                Require(fluid.CapturePouredWax(), "注いだ色を保存できません。");
                fluid.Reset();
                Require(fluid.Count == pouredCount, "押印への引き継ぎで量が変わりました。");
                CheckTotals(fluid, pouredColor, "押印に引き継いだ後");
                Vector3Int[] captured = ReadColors(fluid);
                for (int i = 0; i < captured.Length; i++)
                {
                    Require(captured[i] == pouredColors[i], "押印への切替で粒子の色が変わりました。");
                }
                for (int step = 0; step < 60; step++)
                {
                    fluid.Step(true, 2.3f, 0f);
                }
                CheckTotals(fluid, pouredColor, "引き継いだ蝋の押印後");
                fluid.Reset();
                CheckTotals(fluid, pouredColor, "注いだ配置の再実行");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        private static void CheckBatchTotals(WaxFluidSimulation fluid, WaxBeadMelting model, string phase)
        {
            WaxColorTotals solidColor = WaxColorTotals.Zero;
            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
            {
                solidColor += WaxColorTotals.FromUnits(model.ColorUnitsForBead(bead), model.RemainingParticles(bead));
            }
            Require(model.SolidGrams + fluid.Count * WaxBeadMelting.GramsPerParticle == model.InputGrams,
                phase + "：固形分＋液体分が投入量と一致しません。");
            CheckTotals(fluid, model.InputColorUnits - solidColor, phase);
        }

        // グラム許容差の検証と色妥当性チェック・合計蓄積が同一ループに融合しているため、WaxCheckHelpers へ移行しない。
        private static void CheckTotals(WaxFluidSimulation fluid, WaxColorTotals expectedColor, string phase)
        {
            Vector3Int[] colors = ReadColors(fluid);
            long sumR = 0L, sumG = 0L, sumB = 0L;
            foreach (Vector3Int color in colors)
            {
                Require(WaxParticleColor.IsValidUnits(color), phase + "：色成分が範囲外です。");
                sumR += color.x;
                sumG += color.y;
                sumB += color.z;
            }
            var actual = new WaxColorTotals(sumR, sumG, sumB);
            WaxColorTotals diff = actual - expectedColor;
            Require(Math.Abs(WaxParticleColor.Grams(diff.R)) <= WaxParticleColor.ToleranceGrams
                && Math.Abs(WaxParticleColor.Grams(diff.G)) <= WaxParticleColor.ToleranceGrams
                && Math.Abs(WaxParticleColor.Grams(diff.B)) <= WaxParticleColor.ToleranceGrams,
                phase + "：RGB各成分の総量が許容差を超えています。");
            Require(actual == expectedColor && fluid.ReadColorTotals() == actual && fluid.ColorErrorUnits.IsZero,
                phase + "：整数の色総量または画面計測が一致しません。");
        }

        private static Vector3Int[] ReadColors(WaxFluidSimulation fluid)
        {
            var colors = new Vector3Int[fluid.Count];
            if (colors.Length > 0)
            {
                fluid.ColorUnits.GetData(colors, 0, 0, colors.Length);
            }
            return colors;
        }

        private static float ColorDistance(Vector3Int a, Vector3Int b)
        {
            Color ca = WaxParticleColor.ToColor(a);
            Color cb = WaxParticleColor.ToColor(b);
            return new Vector3(ca.r - cb.r, ca.g - cb.g, ca.b - cb.b).magnitude;
        }

        private static double Variance(Vector3Int[] colors)
        {
            double meanR = 0, meanG = 0, meanB = 0;
            foreach (Vector3Int color in colors)
            {
                meanR += color.x / (double)WaxParticleColor.Units;
                meanG += color.y / (double)WaxParticleColor.Units;
                meanB += color.z / (double)WaxParticleColor.Units;
            }
            meanR /= colors.Length;
            meanG /= colors.Length;
            meanB /= colors.Length;
            double variance = 0;
            foreach (Vector3Int color in colors)
            {
                double dr = color.x / (double)WaxParticleColor.Units - meanR;
                double dg = color.y / (double)WaxParticleColor.Units - meanG;
                double db = color.z / (double)WaxParticleColor.Units - meanB;
                variance += dr * dr + dg * dg + db * db;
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
