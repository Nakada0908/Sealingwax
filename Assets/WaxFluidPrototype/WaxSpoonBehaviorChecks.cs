#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxSpoonBehaviorChecks
    {
        private const float ContactTolerance = 0.20f; // mm from the particle surface to the bowl
        private const float PoseTolerance = 0.01f; // mm
        // 壁際の局所的な凹凸は粒子2層分まで許容し、液面を大きく越える塊を検出する。
        private const float WallRiseTolerance = 2f * WaxFluidSimulation.Spacing;
        private const decimal Spacing = (decimal)WaxFluidSimulation.Spacing;
        private const decimal PortionVolume = Spacing * Spacing * Spacing; // mm³, nominal solver lattice volume

        [MenuItem("シーリングワックス/検証/過去の検証/B・S・その他/スプーン上の動作")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");

            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.ResetMelting();
            CheckPourRim(fluid);
            using var stage = new WaxMeltingStage(null, lit, fluid);
            var beads = new WaxBeadMelting();
            Require(beads.AddBatch(), "ビーズを投入できません。");
            beads.Heating = true;
            Func<int, int, int, bool> emit = (bead, first, count) => stage.Emit(bead, first, count, beads.Temperature, beads);

            int input = WaxBeadMelting.DefaultBatchParticles;
            int largestPortionError = 0;
            int steps = 0;
            bool passed = true;

            void MeltTo(int targetCount)
            {
                while (fluid.Count < targetCount && steps < 2400)
                {
                    beads.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, emit);
                    fluid.SetSpoonTemperature(beads.SpoonTemperature);
                    fluid.Step(false, 28f, 0f);
                    int solid = (int)(beads.SolidGrams / WaxBeadMelting.GramsPerParticle);
                    largestPortionError = Mathf.Max(largestPortionError, Mathf.Abs(solid + fluid.Count - input));
                    steps++;
                }
                Require(fluid.Count >= targetCount, $"融解の進行 FAIL　{fluid.Count}/{targetCount} 粒子（上限 20 秒）");
            }

            MeltTo(input / 20);
            passed &= CheckContact(fluid, "溶融初期 5%・水平", out int pouredAtLevel);
            MeltTo(input / 4);
            passed &= CheckWallHeight(fluid);
            MeltTo(input / 2);
            passed &= CheckContact(fluid, "溶融中 50%・水平", out int pouredBeforeTilt);
            passed &= CheckWallHeight(fluid);
            passed &= Report(pouredAtLevel == 0 && pouredBeforeTilt == 0,
                $"水平での流出　{pouredAtLevel}/{pouredBeforeTilt} 粒子（両方 0 が PASS）");
            passed &= CheckPose(fluid, 30f, 3f);
            MeltTo(input * 6 / 10);
            passed &= CheckContact(fluid, "溶融中 60%・傾斜 30°", out _);
            passed &= CheckPose(fluid, 0f, 0f);
            MeltTo(3880); // 項目17の報告時点。水平に戻してから約1.76秒。
            passed &= CheckWallHeight(fluid);
            MeltTo(input * 85 / 100);
            passed &= CheckWallHeight(fluid);
            MeltTo(input);
            passed &= CheckContact(fluid, "全量溶融・水平", out int pouredBeforePour);

            passed &= CheckPose(fluid, 75f, 0f);
            int poured = pouredBeforePour;
            // Read the real phase flags at the first sampled outflow while some wax remains in the bowl.
            for (int step = 1; step <= 120; step++)
            {
                fluid.Step(false, 28f, 0f);
                if (step % 6 != 0) continue;
                poured = fluid.ReadPouredCount();
                if (poured <= pouredBeforePour) continue;
                passed &= CheckContact(fluid, $"注ぎ中 75°・{step} ステップ後", out poured);
                break;
            }
            passed &= Report(poured > pouredBeforePour,
                $"縁を越えた量　{poured - pouredBeforePour} 粒子（> 0 が PASS）");
            passed &= CheckPose(fluid, 0f, -3f);
            int countError = Mathf.Max(largestPortionError, Mathf.Abs(input - fluid.Count));
            decimal volumeError = countError * PortionVolume;
            passed &= Report(countError == 0 && beads.SolidGrams == 0m,
                $"粒子数・公称体積の保存　{fluid.Count}/{input} 粒子、"
                + $"{fluid.Count * PortionVolume:F3}/{input * PortionVolume:F3} mm³、"
                + $"最大誤差 {countError} 粒子 / {volumeError:F3} mm³、固形分 {beads.SolidGrams:F3} g（誤差・固形分 0 が PASS）");
            Require(passed, "スプーン上の動作 FAIL。各測定値はコンソールを参照してください。");
            Debug.Log("スプーン上の動作 PASS");
        }

        private static void CheckPourRim(WaxFluidSimulation fluid)
        {
            const float radius = WaxFluidSimulation.SpoonRadius;
            const float particle = WaxFluidSimulation.ParticleRadius;
            const float curvature = WaxFluidSimulation.SpoonCurvature;
            const float a = radius - particle;
            // 注ぎ口付きスプーンのローカル (-a, 0) での粒子中心高さ（WaxFluidSimulation.SetSpoonPose／WaxMeltingStage.Floor と同一式）。
            // WaxMeltingStage.Floor(-a, 0) = SpoonBaseHeight + curvature * a² - SpoonSpoutDepth * smoothstep(SpoonSpoutStartRadius, SpoonRadius, a)
            float h = WaxMeltingStage.Floor(-a, 0f) - WaxFluidSimulation.SpoonBaseHeight
                + particle * Mathf.Sqrt(1f + 4f * curvature * curvature * a * a);
            Vector3 rim = new(-a, WaxFluidSimulation.SpoonBaseHeight + h, 0f);
            float oldStart = 0f, newStart = 0f;
            foreach (float angle in new[] { 0f, 9f, 30f, 45f, 60f, 64f, 70f, 74f, 75f })
            {
                float radians = angle * Mathf.Deg2Rad;
                float before = (radius - h) * Mathf.Sin(radians) - a * Mathf.Cos(radians);
                fluid.SetSpoonPose(angle, 0f);
                Vector3 point = fluid.SpoonToWorld.MultiplyPoint3x4(rim);
                float after = point.x;
                // WaxFluidSimulation.SetSpoonPose の pivot.y = SpoonBaseHeight + SpoonRestHeight + radius * sin(radians) より導出。
                float expectedHeight = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonRestHeight
                    + (radius - a) * Mathf.Sin(radians) + h * Mathf.Cos(radians);
                Require(Mathf.Abs(point.y - expectedHeight) <= PoseTolerance, $"傾斜 {angle}° で注ぎ口の高さが変わりました。");
                fluid.SetSpoonPose(angle, 2f);
                float shifted = fluid.SpoonToWorld.MultiplyPoint3x4(rim).x;
                Require(after <= before + PoseTolerance && Mathf.Abs(shifted - after - 2f) <= PoseTolerance,
                    $"傾斜 {angle}° の補正方向または手動オフセットが不正です。");
                if (angle == 0f) Require(Mathf.Abs(after - before) <= PoseTolerance, "水平時に注ぎ位置がずれます。");
                if (angle == 64f) { oldStart = before; newStart = after; }
                if (angle >= 74f) Require(Mathf.Abs(after - 3f) <= PoseTolerance, "最大傾斜付近の注ぎ口Xが一定になりません。");
                if (angle == 75f)
                    Require(Mathf.Abs(after - newStart) < before - oldStart, "主流出時の注ぎ口の掃引が減っていません。");
                Debug.Log($"[スプーン姿勢] {angle}° 注ぎ口X {before:F3} → {after:F3}mm、手動+2mm時 {shifted:F3}mm");
            }
            fluid.SetSpoonPose(0f, 0f);
        }

        private static bool CheckContact(WaxFluidSimulation fluid, string phase, out int poured)
        {
            Matrix4x4 worldToSpoon = fluid.SpoonToWorld.inverse;
            float minGap = float.PositiveInfinity;
            float minHeight = float.PositiveInfinity;
            int touching = 0;
            poured = 0;
            bool valid = true;
            foreach (Vector4 particle in Positions(fluid))
            {
                valid &= (particle.w == 0f || particle.w == 1f)
                    && float.IsFinite(particle.x) && float.IsFinite(particle.y) && float.IsFinite(particle.z);
                if (particle.w == 1f)
                {
                    poured++;
                    continue;
                }

                Vector3 local = worldToSpoon.MultiplyPoint3x4(particle);
                float r2 = local.x * local.x + local.z * local.z;
                const float curvature = WaxFluidSimulation.SpoonCurvature;
                // 注ぎ口の切り欠きを含む内面高さ（WaxFluid.compute の SpoonFloor / WaxMeltingStage.Floor(x, z) と一致）。
                // local.y == SpoonFloor(local.xz) のとき gap == 0 となる。
                float bowlY = WaxMeltingStage.Floor(local.x, local.z);
                float gap = (local.y - bowlY) / Mathf.Sqrt(1f + 4f * curvature * curvature * r2)
                    - WaxFluidSimulation.ParticleRadius;
                minGap = Mathf.Min(minGap, gap);
                minHeight = Mathf.Min(minHeight, particle.y - WaxFluidSimulation.ParticleRadius);
                if (Mathf.Abs(gap) <= ContactTolerance) touching++;
            }

            int gpuPoured = fluid.ReadPouredCount();
            int contained = fluid.Count - poured;
            return Report(valid && contained > 0 && poured == gpuPoured && Mathf.Abs(minGap) <= ContactTolerance,
                $"{phase}　最下点 Y {minHeight:F3} mm、内面との最小隙間 {minGap:F3} mm、"
                + $"接触 {touching}/{contained} 粒子、流出 {poured}/{gpuPoured} 粒子（位置と分類が有効、"
                + $"スプーン内に残量あり、|隙間| ≤ {ContactTolerance:F2} mm、流出数一致で PASS）");
        }

        private static bool CheckWallHeight(WaxFluidSimulation fluid)
        {
            int contained = fluid.Count - fluid.ReadPouredCount();
            float level = WaxMeltingStage.PoolSurfaceY(contained);
            // 液量に応じた接触線の半径の外側1/4と、その先の斜面全体を測る。
            float poolRadius = Mathf.Sqrt((level - WaxFluidSimulation.SpoonBaseHeight) / WaxFluidSimulation.SpoonCurvature);
            float wallStart = 0.75f * poolRadius;
            Matrix4x4 worldToSpoon = fluid.SpoonToWorld.inverse;
            float highest = float.NegativeInfinity;
            int samples = 0;
            foreach (Vector4 particle in Positions(fluid))
            {
                if (particle.w >= 0.5f) continue;
                Vector3 local = worldToSpoon.MultiplyPoint3x4(particle);
                if (local.x * local.x + local.z * local.z < wallStart * wallStart) continue;
                highest = Mathf.Max(highest, local.y + WaxFluidSimulation.ParticleRadius);
                samples++;
            }

            float rise = highest - level;
            return Report(samples > 0 && float.IsFinite(rise) && rise <= WallRiseTolerance,
                $"水平・溶融 {fluid.Count} 粒子　壁際（半径 {wallStart:F2} mm 以上）{samples} 粒子、"
                + $"最高点 Y {highest:F3} mm、解析液面 {level:F3} mm、差 {rise:F3} mm"
                + $"（壁際の粒子あり、液面からの突出 ≤ {WallRiseTolerance:F2} mm で PASS）");
        }

        private static bool CheckPose(WaxFluidSimulation fluid, float tilt, float offset)
        {
            Vector4[] before = Positions(fluid);
            Matrix4x4 worldToOldSpoon = fluid.SpoonToWorld.inverse;
            fluid.SetSpoonPose(tilt, offset);
            Vector4[] after = Positions(fluid);
            Matrix4x4 motion = fluid.SpoonToWorld * worldToOldSpoon;
            float containedError = 0f;
            float pouredError = 0f;
            int contained = 0;
            bool samePhase = true;
            for (int i = 0; i < before.Length; i++)
            {
                samePhase &= before[i].w == after[i].w;
                if (before[i].w < 0.5f)
                {
                    contained++;
                    containedError = Mathf.Max(containedError, Vector3.Distance(motion.MultiplyPoint3x4(before[i]), after[i]));
                }
                else
                {
                    pouredError = Mathf.Max(pouredError, Vector3.Distance(before[i], after[i]));
                }
            }
            return Report(samePhase && contained > 0 && containedError <= PoseTolerance && pouredError <= PoseTolerance,
                $"傾斜 {tilt:F0}°、横移動 {offset:F1} mm　容器内 {contained} 粒子の追従誤差 {containedError:F4} mm、"
                + $"流出済み {before.Length - contained} 粒子の移動 {pouredError:F4} mm"
                + $"（両方 ≤ {PoseTolerance:F2} mm、容器内に残量あり、分類保持で PASS）");
        }

        private static bool Report(bool passed, string measurement)
        {
            if (passed) Debug.Log($"PASS　{measurement}");
            else Debug.LogError($"FAIL　{measurement}");
            return passed;
        }
    }
}
#endif
