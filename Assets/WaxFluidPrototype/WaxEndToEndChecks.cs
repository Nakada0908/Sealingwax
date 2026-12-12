#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxEndToEndChecks
    {
        private const float RaisedHeight = 28f;
        private const float HeadSpeed = WaxFluidDemo.AirTrialPressSpeed;

        [MenuItem("シーリングワックス/検証/08-2 通し検証とビルド")]
        public static void Run()
        {
            var results = new List<string>();
            RunCheck(results, "通常押印（同条件で2回）", CheckNormalPress);
            RunCheck(results, "セパレート押し（同条件で2回）", CheckSeparatePress);
            RunCheck(results, "05-1 温度差", WaxThermalChecks.CheckTemperatureAndViscosity);
            RunCheck(results, "04-1 混色", WaxParticleColorChecks.CheckColorConservation);
            RunCheck(results, "06-1 欠け", WaxTrappedAirChecks.CheckTrappedAir);
            RunCheck(results, "06-2 気泡", WaxBubbleChecks.CheckBubbles);

            string summary = string.Join("\n\n", results);
            if (!Application.isBatchMode)
                EditorUtility.DisplayDialog("08-2 通し検証とビルド", summary, "閉じる");
        }

        private static void RunCheck(List<string> results, string name, Action check)
        {
            try
            {
                check();
                string result = $"合格　{name}";
                results.Add(result);
                Debug.Log($"08-2 {result}");
            }
            catch (Exception error)
            {
                string result = $"不合格　{name}\n{error.Message}";
                results.Add(result);
                Debug.LogError($"08-2 {result}\n{error}");
            }
        }

        private static ComputeShader LoadSolver()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            return shader;
        }

        private static void CheckNormalPress()
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(LoadSolver());
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");
            using var stage = new WaxMeltingStage(null, lit, fluid);
            var beads = new WaxBeadMelting();
            Func<int, int, int, bool> emit = (bead, first, count) => stage.Emit(bead, first, count, beads.Temperature);
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    RunNormalPress(fluid, stage, beads, emit);
                }
                catch (InvalidOperationException error)
                {
                    throw new InvalidOperationException($"{attempt}回目：{error.Message}", error);
                }
                Debug.Log($"08-2 通常押印 {attempt}回目：溶解から離型までの質量・赤・金の保存に合格。");
            }
        }

        private static void RunNormalPress(WaxFluidSimulation fluid, WaxMeltingStage stage,
            WaxBeadMelting beads, Func<int, int, int, bool> emit)
        {
            fluid.ResetMelting();
            stage.ResetTools();
            beads.Reset();
            Require(beads.AddBatch(), "ビーズを投入できません。");
            beads.Heating = true;
            for (int step = 0; step < 2400 && beads.SolidGrams > 0m; step++)
            {
                beads.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, emit);
                fluid.SetSpoonTemperature(beads.SpoonTemperature);
                fluid.Step(false, RaisedHeight, 0f);
                Require(beads.SolidGrams + fluid.Count * WaxBeadMelting.GramsPerParticle == beads.InputGrams,
                    "固形分と液体分の合計が投入量と一致しません。");
            }
            Require(beads.SolidGrams == 0m, "20秒以内にビーズが溶け切りません。");
            int batchCount = WaxBeadMelting.MaximumParticles;
            long batchRed = WaxParticleColor.BatchRedUnits;
            CheckTotals(fluid, batchCount, batchRed, "溶かした後");

            for (int step = 0; step < 120; step++)
            {
                stage.StepStirrer(true, WaxFluidDemo.DefaultStirringSpeed);
                fluid.Step(false, RaisedHeight, 0f);
            }
            stage.StepStirrer(false, WaxFluidDemo.DefaultStirringSpeed);
            Require(fluid.ReadPouredCount() == 0, "混ぜている間に水平なスプーンから流出しました。");
            CheckTotals(fluid, batchCount, batchRed, "混ぜた後");

            fluid.SetSpoonPose(75f, 0f);
            // 注いだ蝋が冷え切る前に押印に引き継ぐ。
            for (int step = 0; step < 120; step++) fluid.Step(false, RaisedHeight, 0f);
            int pouredCount = fluid.ReadPouredCount();
            Require(pouredCount > 0 && pouredCount <= batchCount, "注いだ粒子数が範囲外です。");
            CheckTotals(fluid, batchCount, batchRed, "注いだ後（スプーン残量を含む）");

            // 残量は床へ引き継がないため、切替前に実測して別に数える。
            var positions = Positions(fluid);
            var colors = new int[fluid.Count];
            fluid.RedUnits.GetData(colors, 0, 0, colors.Length);
            long remainingRed = 0;
            int remainingCount = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                if (positions[i].w >= 0.5f) continue;
                remainingCount++;
                remainingRed += colors[i];
            }
            Require(batchCount - remainingCount == pouredCount, "スプーン残量と注いだ粒子数が一致しません。");
            Require(fluid.CapturePouredWax(), "注いだ蝋を保存できません。");
            fluid.Reset();
            long pouredRed = batchRed - remainingRed;
            CheckTotals(fluid, pouredCount, pouredRed, "押印への引き継ぎ後");
            Require(!fluid.CanReleaseHead, "押す前に注いだ蝋がすべて固まっています。");

            const float pressedHeight = WaxFluidDemo.AirTrialEndHeight;
            MoveHead(fluid, RaisedHeight, pressedHeight, false);
            CheckTotals(fluid, pouredCount, pouredRed, "押した後");
            // 05-3 と同じ離型判定、計測間隔、40秒の上限で自然に冷やす。
            fluid.ReadThermalSummary();
            for (int interval = 0; interval < 80 && !fluid.CanReleaseHead; interval++)
            {
                for (int step = 0; step < 60; step++) fluid.Step(true, pressedHeight, 0f);
                fluid.ReadThermalSummary();
            }
            Require(fluid.CanReleaseHead, "押印した蝋が40秒以内に固まりません。");

            Vector4[] cooled = Positions(fluid);
            foreach (Vector4 position in cooled)
                Require(!float.IsNaN(position.sqrMagnitude) && !float.IsInfinity(position.sqrMagnitude)
                    && position.y >= WaxFluidSimulation.ParticleRadius - 0.001f, "押印後に非数または床抜けがあります。");
            CheckTotals(fluid, pouredCount, pouredRed, "固まった後");
            MoveHead(fluid, pressedHeight, RaisedHeight, true);
            SameAll(cooled, Positions(fluid), "離型で固まった印影が動きました。");
            CheckTotals(fluid, pouredCount, pouredRed, "離型後");
            Debug.Log($"08-2 通常押印：投入 {beads.InputGrams:F3}g、"
                + $"離型 {pouredCount * WaxBeadMelting.GramsPerParticle:F3}g、"
                + $"スプーン残量 {remainingCount * WaxBeadMelting.GramsPerParticle:F3}g。");
        }

        private static void CheckSeparatePress()
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(LoadSolver());
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    WaxDoublePressChecks.CheckDoublePress(fluid);
                }
                catch (InvalidOperationException error)
                {
                    throw new InvalidOperationException($"{attempt}回目：{error.Message}", error);
                }
                Debug.Log($"08-2 セパレート押し {attempt}回目：切り出しから離型までの質量・赤・金の保存と二色の接続に合格。");
            }
        }

        private static void MoveHead(WaxFluidSimulation fluid, float height, float target, bool releasing)
        {
            while (height != target)
            {
                height = Mathf.MoveTowards(height, target, HeadSpeed * WaxFluidSimulation.StepSeconds);
                fluid.Step(height < RaisedHeight, height, 0f, releasing: releasing);
            }
        }

        private static void CheckTotals(WaxFluidSimulation fluid, int count, long red, string stage)
        {
            long actualRed = fluid.ReadColorTotals();
            long actualGold = (long)fluid.Count * WaxParticleColor.Units - actualRed;
            Require(fluid.Count == count && actualRed == red
                && actualGold == (long)count * WaxParticleColor.Units - red && fluid.ColorErrorUnits == 0,
                $"{stage}に質量、赤または金の総量が変わりました。");
        }
    }
}
#endif
