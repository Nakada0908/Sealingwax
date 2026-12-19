#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 03-1 uses an independent CPU sink; 03-2 exercises the real GPU solver without a scene.
    public static class WaxBeadMeltingChecks
    {
        [MenuItem("シーリングワックス/検証/03-1 ビーズの質量保存")]
        public static void Run()
        {
            var model = new WaxBeadMelting();
            int liquidParticles = 0;
            var emittedPerBead = new int[WaxBeadMelting.BeadsPerBatch];
            bool accept = true;
            bool sawPartial = false;
            Func<int, int, int, bool> sink = (bead, first, count) =>
            {
                Require(first == emittedPerBead[bead], "粒子の重複・欠落があります。");
                Require(count > 0 && first + count <= WaxBeadMelting.ParticlesPerBead, "ビーズの容量を超えています。");
                if (!accept)
                {
                    return false;
                }
                emittedPerBead[bead] += count;
                liquidParticles += count;
                Require(liquidParticles <= WaxBeadMelting.DefaultBatchParticles, "液体の容量を超えています。");
                return true;
            };
            Action checkMass = () =>
            {
                decimal liquid = liquidParticles * WaxBeadMelting.GramsPerParticle;
                Require(model.SolidGrams + liquid == model.InputGrams, "固形分＋液体分が投入量と一致しません。");
                for (int bead = 0; bead < emittedPerBead.Length; bead++)
                {
                    int expected = model.HasBatch ? WaxBeadMelting.ParticlesPerBead : 0;
                    Require(model.RemainingParticles(bead) + emittedPerBead[bead] == expected, "ビーズごとの質量が一致しません。");
                }
                sawPartial |= liquidParticles > 0 && model.SolidGrams > 0m;
            };
            Action<int> steps = count =>
            {
                for (int step = 0; step < count; step++)
                {
                    model.Step(WaxFluidSimulation.StepSeconds, WaxKind.Runny, sink);
                    checkMass();
                }
            };

            checkMass();
            model.Heating = true;
            steps(600); // Empty heated spoon must not create wax.
            Require(liquidParticles == 0, "未投入なのに液体が発生しました。");
            model.Reset();
            Require(model.Temperature == WaxBeadMelting.AmbientTemperature && !model.Heating, "初期化に失敗しました。");
            Require(model.AddBatch() && !model.AddBatch(), "投入回数の制限が正しくありません。");
            steps(600);
            Require(liquidParticles == 0 && model.SolidGrams == 1.5m, "非加熱時に融解しました。");

            model.Heating = true;
            steps(120); // Below the provisional melting threshold.
            Require(liquidParticles == 0, "融点に達する前に融解しました。");
            steps(420);
            Require(sawPartial, "途中の固液共存状態を確認できませんでした。");
            int beforeStop = liquidParticles;
            decimal solidBeforeStop = model.SolidGrams;
            model.Heating = false;
            steps(600);
            Require(liquidParticles == beforeStop && model.SolidGrams == solidBeforeStop, "加熱停止中に相の量が変化しました。");

            model.Heating = true;
            accept = false; // Simulate a full/unavailable GPU buffer: solid must remain untouched.
            steps(600);
            Require(liquidParticles == beforeStop && model.SolidGrams == solidBeforeStop, "生成失敗時に固形分が消えました。");
            accept = true;
            steps(1800);
            Require(liquidParticles == WaxBeadMelting.DefaultBatchParticles && model.SolidGrams == 0m, "全量が液体になりませんでした。");
            steps(600);
            Require(liquidParticles == WaxBeadMelting.DefaultBatchParticles, "完了後に液体が増えました。");

            // Reset from a completed batch and then from a partially melted batch.
            for (int trial = 0; trial < 2; trial++)
            {
                model.Reset();
                liquidParticles = 0;
                Array.Clear(emittedPerBead, 0, emittedPerBead.Length);
                checkMass();
                Require(!model.HasBatch && !model.Heating, "リセット後に前回の状態が残っています。");
                Require(model.AddBatch(), "リセット後に再投入できません。");
                model.Heating = true;
                steps(600);
                Require(model.SolidGrams > 0m && liquidParticles > 0, "再投入後の融解を確認できませんでした。");
            }
            CheckEightBeadSelection();
            Debug.Log("03-1 質量保存の検証に合格しました。未投入・加熱前・途中・停止再開・生成失敗・完了・再投入を確認済み。GPU境界と描画は試験シーンで確認してください。");
        }

        private static void CheckEightBeadSelection()
        {
            var model = new WaxBeadMelting();
            var tooMany = new int[WaxBeadMelting.MaximumBeads + 1];
            Require(!model.AddBatch(paletteIndices: tooMany) && !model.HasBatch,
                "8粒を超える投入を拒否できません。");
            int[] palette = { 0, 0, 1, 1, 1, 2, 3, 4 };
            Require(model.AddBatch(paletteIndices: palette) && model.ActiveBeadCount == 8
                && model.BatchParticleCount == WaxBeadMelting.MaximumParticles
                && model.InputGrams == 2.4m, "8粒の投入量が正しくありません。");
            WaxColorTotals colors = WaxColorTotals.Zero;
            for (int bead = 0; bead < palette.Length; bead++)
                colors += WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(palette[bead]),
                    WaxBeadMelting.ParticlesPerBead);
            Require(model.InputColorUnits == colors, "8粒の色内訳が一致しません。");
            int emitted = 0;
            model.Heating = true;
            for (int step = 0; step < 3600 && model.SolidGrams > 0m; step++)
            {
                model.Step(WaxFluidSimulation.StepSeconds, WaxKind.Runny, (bead, first, count) =>
                {
                    emitted += count;
                    return true;
                });
                Require(model.SolidGrams + emitted * WaxBeadMelting.GramsPerParticle == model.InputGrams,
                    "8粒の固液質量が一致しません。");
            }
            Require(emitted == WaxBeadMelting.MaximumParticles && model.SolidGrams == 0m,
                "8粒の融解が完了しません。");
        }

        // Exercise the actual compute kernels rather than a second implementation of the boundary.
        [MenuItem("シーリングワックス/検証/03-2 混ぜる・注ぐ・押印引き継ぎ")]
        public static void RunMixPour()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応の実行環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            Run(); // Also verify the unchanged integer solid/liquid mass accounting.
            using var simulation = new WaxFluidSimulation();
            simulation.Initialize(shader);
            int sufficient = simulation.Count;
            simulation.Reset(true);
            int low = simulation.Count;
            Require(low < sufficient, "従来の十分／少量を切り替えられません。");

            // A particle near the rod must move with it; the same particle without stirring stays still in z.
            var nearRod = new[] { LiquidAt(8f) };
            simulation.ResetMelting();
            Require(simulation.TryAppendParticles(nearRod, 1), "液体を生成できません。");
            simulation.Step(false, 28f, 0f);
            float withoutStirring = Positions(simulation)[0].z;
            simulation.ResetMelting();
            Require(simulation.TryAppendParticles(nearRod, 1), "液体を再生成できません。");
            Vector3 rod = new(nearRod[0].x, nearRod[0].y, nearRod[0].z);
            simulation.SetStirrer(true, rod, Vector3.forward * 24f);
            simulation.Step(false, 28f, 0f);
            Require(Positions(simulation)[0].z > withoutStirring + 0.01f, "棒の近くの液体が引きずられません。");
            Require(simulation.ReadPouredCount() == 0 && !simulation.CapturePouredWax(), "水平なスプーンから流出しました。");

            simulation.ResetMelting();
            // One particle just inside the lip and one in the middle make a partial pour observable.
            var liquid = new[] { LiquidAt(-WaxFluidSimulation.SpoonRadius + WaxFluidSimulation.ParticleRadius + 0.01f), LiquidAt(0f) };
            Require(simulation.TryAppendParticles(liquid, liquid.Length), "注ぐ試験の液体を生成できません。");
            simulation.SetSpoonPose(75f, 0f);
            for (int step = 0; step < 30; step++)
            {
                simulation.Step(false, 28f, 0f);
            }
            Require(simulation.ReadPouredCount() == 1 && simulation.Count == 2, "残った分と注いだ分を分離できません。");
            Vector4[] beforeMove = Positions(simulation);
            simulation.SetSpoonPose(0f, 4f);
            Vector4[] afterMove = Positions(simulation);
            Require(beforeMove[0] == afterMove[0], "スプーンを動かすと注いだ蝋も移動しています。");
            Require(beforeMove[1] != afterMove[1], "スプーン内の液体がスプーンに追従しません。");
            for (int step = 0; step < 360; step++)
            {
                simulation.Step(false, 28f, 0f);
            }
            Vector4[] settled = Positions(simulation);
            Require(simulation.ReadPouredCount() == 1, "水平に戻しても注ぐ量が増えています。");
            Require(settled[0].y >= WaxFluidSimulation.ParticleRadius - 0.001f
                && settled[0].y < WaxFluidSimulation.ParticleRadius + 0.1f, "注いだ液体が床に留まりません。");
            Require(settled[0].w == 1f && settled[1].w == 0f, "液体の分類と計測が一致しません。");
            Require(simulation.CapturePouredWax(), "注いだ蝋を保存できません。");
            simulation.Reset();
            Require(simulation.HasPouredInitialState && simulation.Count == 1 && Positions(simulation)[0] == settled[0],
                "押印への切替で床の液体の位置・量が変わりました。");
            for (int step = 0; step < 60; step++)
            {
                simulation.Step(true, 2.3f, 0f);
            }
            Require(simulation.Count == 1 && Positions(simulation)[0].y >= WaxFluidSimulation.ParticleRadius - 0.001f,
                "引き継いだ液体を押すと粒子が消失・床抜けしています。");
            simulation.SetGrooveWidth(1f);
            simulation.Reset();
            Require(simulation.Count == 1 && Positions(simulation)[0] == settled[0], "溝変更後に注いだ初期配置を再現できません。");
            simulation.Reset(true, true);
            Require(!simulation.HasPouredInitialState && simulation.Count == low, "従来の少量配置に戻せません。");
            simulation.Reset(false, true);
            Require(simulation.Count == sufficient, "従来の十分配置に戻せません。");
            simulation.ResetMelting();
            Require(simulation.Count == 0 && simulation.ReadPouredCount() == 0 && !simulation.CapturePouredWax(),
                "空のスプーンに前回の粒子が残っています。");
            simulation.Reset(true);
            Require(simulation.Count == low, "注いだ蝋がない場合に従来配置を使えません。");
            Debug.Log("03-2 GPU検証に合格しました。混ぜ棒・部分注ぎ・水平で停止・床・位置と量の引き継ぎ・押印・再実行・従来配置を確認済み。画面上で注ぎ方による印影の違いも確認してください。");
        }

        private static Vector4 LiquidAt(float x)
        {
            float y = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonCurvature * x * x
                + WaxFluidSimulation.ParticleRadius * Mathf.Sqrt(1f + 4f * WaxFluidSimulation.SpoonCurvature
                    * WaxFluidSimulation.SpoonCurvature * x * x);
            return new Vector4(x, y, 0f, 0f);
        }
    }
}
#endif
