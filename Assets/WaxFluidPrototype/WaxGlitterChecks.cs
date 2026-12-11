#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxGlitterChecks
    {
        [MenuItem("シーリングワックス/検証/09-1 ラメの投入と保存")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            CheckBatchDoses(fluid);
            CheckStirringAndSolidification(fluid);
            Debug.Log("09-1 ラメの投入量、撹拌、押印への引き継ぎと固化後の保持を確認しました。");
        }

        private static void CheckBatchDoses(WaxFluidSimulation fluid)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");
            using var stage = new WaxMeltingStage(null, lit, fluid);
            var batch = new WaxBeadMelting();
            var blend = new WaxGlitterBlend(WaxGlitterKind.Gold, 1f);
            foreach (WaxGlitterKind added in Enum.GetValues(typeof(WaxGlitterKind)))
            {
                batch.Reset();
                fluid.ResetMelting();
                Require(batch.AddBatch(blend, added, WaxGlitter.DefaultAddedGrams)
                    && !batch.AddBatch(blend, added, WaxGlitter.DefaultAddedGrams), "仕込みに1回だけ投入できません。");

                const int firstMelt = 37;
                for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                {
                    Require(stage.Emit(bead, 0, firstMelt, 80f, batch), "融解途中の生成に失敗しました。");
                }
                var builtIn = new Vector3Int(15_000_000, 0, 0); // 1.5 g の 1%。
                Vector3Int addedDose = WaxGlitter.Units(added, 0.015f);
                Vector3Int partial = Sum(ReadGlitter(fluid));
                const int meltedBuiltIn = 3_000 * firstMelt * WaxBeadMelting.BeadsPerBatch;
                Vector3Int dissolvedDose = WaxGlitter.Units(added, 0.015f * firstMelt / 200);
                Require(partial == new Vector3Int(meltedBuiltIn, 0, 0) + dissolvedDose,
                    "融解途中のラメ量が一致しません。");

                for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                {
                    Require(stage.Emit(bead, firstMelt, WaxBeadMelting.ParticlesPerBead - firstMelt, 80f, batch),
                        "残りの融解粒子の生成に失敗しました。");
                }
                Require(Sum(ReadGlitter(fluid)) == builtIn + addedDose, "融解後のラメ量が仕込み量と一致しません。");
            }
        }

        private static void CheckStirringAndSolidification(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            fluid.SetGlitterExchange(0f, WaxGlitter.DefaultStirringExchange);
            const float x = 8f;
            float y = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonCurvature * x * x
                + WaxFluidSimulation.ParticleRadius * 1.1f;
            var points = new[] { new Vector4(x, y, 0f, 0f),
                new Vector4(x, y + WaxFluidSimulation.Spacing, 0f, 0f) };
            var input = new[] { new Vector3Int(15_000, 0, 3_000), new Vector3Int(0, 10_000, 0) };
            Require(fluid.TryAppendParticles(points, points.Length, glitter: input), "撹拌試験の粒子を生成できません。");
            fluid.Step(false, 28f, 0f);
            Require(ReadGlitter(fluid)[0] == input[0], "撹拌なし・拡散ゼロでも配合が変わりました。");
            for (int i = 0; i < 8; i++)
            {
                fluid.SetStirrer(true, Positions(fluid)[0], Vector3.forward * 24f);
                fluid.Step(false, 28f, 0f);
            }
            Vector3Int[] mixed = ReadGlitter(fluid);
            Require(mixed[1].x > 0 && mixed[0].y > 0 && mixed[1].z > 0 && Sum(mixed) == Sum(input),
                "撹拌で種類別の総量を保存したままラメを交換できません。");

            // Use poured positions at the base so pressing and natural cooling have a stable starting state.
            fluid.ResetMelting();
            points[0] = new Vector4(5f, WaxFluidSimulation.ParticleRadius, 0f, 1f);
            points[1] = new Vector4(5f, WaxFluidSimulation.ParticleRadius, WaxFluidSimulation.Spacing, 1f);
            Require(fluid.TryAppendParticles(points, points.Length, glitter: mixed) && fluid.CapturePouredWax(),
                "注いだ蝋を取り込めません。");
            fluid.Reset();
            Vector3Int[] captured = ReadGlitter(fluid);
            Require(captured[0] == mixed[0] && captured[1] == mixed[1],
                "押印への引き継ぎで粒子のラメ量が変わりました。");
            fluid.SetGlitterExchange(WaxGlitter.DefaultDiffusion, WaxGlitter.DefaultStirringExchange);
            for (int step = 0; step < 300; step++) fluid.Step(true, 1.8f, 0f);
            fluid.ReadThermalSummary();
            Require(fluid.SolidCount == fluid.Count, "押印した蝋が固まりません。");
            Vector3Int[] solidGlitter = ReadGlitter(fluid);
            Require(Sum(solidGlitter) == Sum(input), "押印・固化でラメの総量が変わりました。");
            Vector4[] solidPositions = Positions(fluid);
            for (int step = 0; step < 60; step++) fluid.Step(false, 28f, 0f);
            SameAll(solidPositions, Positions(fluid), "固化後に粒子が動きました。");
            Vector3Int[] held = ReadGlitter(fluid);
            Require(held[0] == solidGlitter[0] && held[1] == solidGlitter[1], "固化後にラメの分布が変わりました。");
        }

        private static Vector3Int[] ReadGlitter(WaxFluidSimulation fluid)
        {
            var data = new Vector3Int[fluid.Count];
            fluid.GlitterUnits.GetData(data, 0, 0, data.Length);
            return data;
        }

        private static Vector3Int Sum(Vector3Int[] data)
        {
            var total = Vector3Int.zero;
            foreach (Vector3Int units in data) total += units;
            return total;
        }
    }
}
#endif
