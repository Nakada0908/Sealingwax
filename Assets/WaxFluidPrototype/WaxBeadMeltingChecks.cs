#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Runs the real phase model with an independent particle sink; no GPU or scene is required.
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
                Require(liquidParticles <= WaxBeadMelting.MaximumParticles, "液体の容量を超えています。");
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
                    model.Step(WaxFluidSimulation.StepSeconds, sink);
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
            Require(liquidParticles == 1500 && model.SolidGrams == 0m, "全量が液体になりませんでした。");
            steps(600);
            Require(liquidParticles == 1500, "完了後に液体が増えました。");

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
            Debug.Log("03-1 質量保存の検証に合格しました。未投入・加熱前・途中・停止再開・生成失敗・完了・再投入を確認済み。GPU境界と描画は試験シーンで確認してください。");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
#endif
