#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxSpoonLevelBackChecks
    {
        private const float Tilt = 45f;
        private const float MonotonicityTolerance = 0.1f; // mm
        private const float Radius = WaxFluidSimulation.SpoonRadius;
        private const float Curvature = WaxFluidSimulation.SpoonCurvature;
        private const float BaseHeight = WaxFluidSimulation.SpoonBaseHeight;
        private const float ParticleRadius = WaxFluidSimulation.ParticleRadius;

        [MenuItem("シーリングワックス/検証/過去の検証/10〜29/28 スプーンの平ら戻り")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                "28 検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "28 流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.SetWaxKind(WaxKind.Tenacious);

            // 既定値は WaxFluidSimulation の既定値（DefaultSpoonCorrectionDamping）と同じ。
            float defaultDamping = fluid.SpoonCorrectionDamping;
            try
            {
                var baseline = Measure(fluid, 0.65f);
                var current = Measure(fluid, defaultDamping);
                string baselineTime = baseline.Seconds.HasValue ? $"{baseline.Seconds:F1}秒" : "10秒超え";
                string currentTime = current.Seconds.HasValue ? $"{current.Seconds:F1}秒" : "10秒超え";
                string summary = $"[28] 平ら戻り {currentTime}（基準 {baselineTime}）";
                string oscillation = current.Monotonic ? "" : " 重心のずれまたは最大液面差が増加し、振動を検出しました。";
                Require(baseline.Seconds.HasValue, $"{summary} FAIL 基準時間を測れませんでした。{oscillation}");
                Require(current.Seconds.HasValue && current.Monotonic, $"{summary} FAIL{oscillation}");
                Require(current.Seconds.Value <= baseline.Seconds.Value * 2f / 3f, $"{summary} FAIL 基準時間の 2/3 を超えました。");
                Debug.Log($"{summary} PASS");
            }
            finally
            {
                fluid.SetSpoonCorrectionDamping(defaultDamping);
            }
        }

        private static (float? Seconds, bool Monotonic) Measure(WaxFluidSimulation fluid, float damping)
        {
            fluid.ResetMelting();
            fluid.SetSpoonCorrectionDamping(damping);
            fluid.SetSpoonPose(Tilt, 0f);
            SeedPool(fluid);
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);

            int stepsPerSecond = Mathf.RoundToInt(1f / WaxFluidSimulation.StepSeconds);
            Advance(fluid, 2 * stepsPerSecond);
            fluid.SetSpoonPose(0f, 0f);

            float spoonCenterX = fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.up * BaseHeight).x;
            var previous = ReadPool(fluid, spoonCenterX);
            if (previous.CenterOffset < WaxFluidSimulation.Spacing) return (0f, true);

            bool monotonic = true;
            int sampleSteps = stepsPerSecond / 2;
            for (int step = sampleSteps; step <= 10 * stepsPerSecond; step += sampleSteps)
            {
                Advance(fluid, sampleSteps);
                var current = ReadPool(fluid, spoonCenterX);
                monotonic &= current.CenterOffset <= previous.CenterOffset + MonotonicityTolerance
                    && current.HeightRange <= previous.HeightRange + MonotonicityTolerance;
                if (current.CenterOffset < WaxFluidSimulation.Spacing)
                    return ((float)step / stepsPerSecond, monotonic);
                previous = current;
            }

            return (null, monotonic);
        }

        private static void Advance(WaxFluidSimulation fluid, int steps)
        {
            for (int step = 0; step < steps; step++)
                fluid.Step(false, 28f, 0f);
        }

        private static (float CenterOffset, float HeightRange) ReadPool(WaxFluidSimulation fluid, float spoonCenterX)
        {
            double sumX = 0;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            int count = 0;
            foreach (Vector4 position in Positions(fluid))
            {
                if (!(position.w < 0.5f)) continue;
                sumX += position.x;
                minY = Mathf.Min(minY, position.y);
                maxY = Mathf.Max(maxY, position.y);
                count++;
            }
            Require(count > 0, "[28] FAIL スプーン内に計測できる粒子がありません。");
            float centerOffset = Mathf.Abs((float)(sumX / count - spoonCenterX));
            float heightRange = maxY - minY;
            Require(float.IsFinite(centerOffset) && float.IsFinite(heightRange), "[28] FAIL 粒子の位置を計測できません。");
            return (centerOffset, heightRange);
        }

        private static void SeedPool(WaxFluidSimulation fluid)
        {
            const float height = 5.5f;
            // 45°・5.5 mm の形状に1.5 gが収まるよう、種まきの格子だけを詰める。
            const float seedSpacing = 0.60f;
            float sin = Mathf.Sin(Tilt * Mathf.Deg2Rad);
            float cos = Mathf.Cos(Tilt * Mathf.Deg2Rad);
            float lowX = -Mathf.Min(Radius, sin / (2f * Curvature * cos));
            float bottom = sin * lowX + cos * Curvature * lowX * lowX;
            Vector3 floor = fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.up * BaseHeight);
            var worldToSpoon = fluid.SpoonToWorld.inverse;
            var candidates = new List<Vector4>();
            int reach = Mathf.CeilToInt(2f * Radius / seedSpacing);
            const float centerRadius = Radius - ParticleRadius;
            for (int layer = 0; (layer + 0.5f) * seedSpacing < height; layer++)
            for (int z = -reach; z <= reach; z++)
            for (int x = -reach; x <= reach; x++)
            {
                var world = floor + new Vector3(x * seedSpacing, bottom + height - (layer + 0.5f) * seedSpacing, z * seedSpacing);
                Vector3 local = worldToSpoon.MultiplyPoint3x4(world);
                float r2 = local.x * local.x + local.z * local.z;
                float bowlGap = (local.y - BaseHeight - Curvature * r2) / Mathf.Sqrt(1f + 4f * Curvature * Curvature * r2);
                if (r2 < centerRadius * centerRadius && bowlGap >= ParticleRadius)
                    candidates.Add(new Vector4(world.x, world.y, world.z, 0f));
            }

            const int count = WaxBeadMelting.DefaultBatchParticles;
            Require(candidates.Count >= count, "[28] FAIL 1.5g のプールを種まきできません。");
            var particles = new Vector4[count];
            // 余分な格子点は全体から均等に間引く。
            for (int i = 0; i < count; i++)
                particles[i] = candidates[i * candidates.Count / count];
            Require(fluid.TryAppendParticles(particles, count, temperature: fluid.TemperatureLimit),
                "[28] FAIL 45° の粒子を配置できません。");
        }
    }
}
#endif
