#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxStirrerSpeedCapChecks
    {
        private const string Menu = "シーリングワックス/検証/個別チェック/攪拌の速度制限（140）";

        [MenuItem(Menu)]
        public static void Run()
        {
            bool helperPassed = CheckClampHelper();
            bool conservationPassed = CheckRoughManualStirConservation();
            Require(helperPassed && conservationPassed, "140 攪拌の速度制限 FAIL。各測定値はコンソールを参照してください。");
            Debug.Log("140 攪拌の速度制限 PASS");
        }


        [MenuItem("シーリングワックス/検証/個別チェック/放出中の攪拌密度フェード（191b）")]
        public static void RunEmissionDensityFade()
        {
            foreach (object _ in RunEmissionDensityFadeCore(Debug.Log)) { }
        }

        internal static IEnumerable<object> RunEmissionDensityFadeCore(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(SystemInfo.supportsComputeShaders, "191b: Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "191b: 流体またはスプーンのシェーダーが見つかりません。");

            using var fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
            fluid.Initialize(shader);
            var parent = new GameObject("191b 放出中の攪拌検証用") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                using var stage = new WaxMeltingStage(parent.transform, lit, fluid);
                // Below the threshold, midway through the fade, and reaching the
                // floor only after this step's release. Also cover thermal-grid reuse
                // and the full rebuild needed after a spoon pose change.
                int fixtureIndex = 0;
                foreach (var fixture in new[] { (seed: 100, conduction: 0f, move: false),
                    (seed: 190, conduction: 0f, move: false),
                    (seed: 229, conduction: 1f, move: false),
                    (seed: 190, conduction: 0f, move: true) })
                {
                    float step = WaxFluidSimulation.StepSeconds;
                    fluid.ResetMelting();
                    fluid.SetWaxKind(WaxKind.Runny);
                    fluid.SetStirrerShape(WaxStirrerShape.Rod);
                    fluid.SetHeatTransfer(true, fixture.conduction);
                    fluid.SetSpoonPose(0f, 0f, 0f, WaxWorkbenchStage.FurnaceSpoonOffset);
                    fluid.SetSpoonTemperature(fluid.TemperatureLimit);
                    stage.ResetTools();

                    var beads = new WaxBeadMelting(fluid.PortionsPerBead) { Heating = true,
                        TemperatureLimit = fluid.TemperatureLimit };
                    beads.Step(20f, fluid.Kind, null); // Preheat before adding the one-bead batch.
                    Require(beads.AddBatch(paletteIndices: new[] { 0 }), "検証用のビーズを追加できません。");
                    Vector3 local = new(0f, WaxFluidSimulation.SpoonBaseHeight + fluid.CollisionRadius + 1f, 0f);

                    // Deliberately co-locate the particles at the rod axis: all PBF
                    // gradients are zero, isolating the actual grip displacement.
                    Vector3 world = fluid.SpoonToWorld.MultiplyPoint3x4(local);
                    var seed = new Vector4[fixture.seed];
                    Array.Fill(seed, new Vector4(world.x, world.y, world.z, 0f));
                    Require(fluid.TryAppendParticles(seed, seed.Length, temperature: beads.Temperature),
                        "過密 fixture を投入できません。");
                    fluid.EnsureSurfaceGrid();
                    if (fixture.move)
                    {
                        fluid.SetSpoonPose(0f, 0f, 0f, WaxWorkbenchStage.FurnaceSpoonOffset + Vector3.right);
                        world = Positions(fluid)[0];
                    }

                    // Run the real bead release clock and append the emitted particles
                    // before manual stirring and the very same physics step, as in play.
                    int emitted = 0;
                    beads.Step(step, fluid.Kind, (bead, first, count) =>
                    {
                        var release = new Vector4[count];
                        Array.Fill(release, new Vector4(world.x, world.y, world.z, 0f));
                        bool appended = fluid.TryAppendParticles(release, count, temperature: beads.Temperature);
                        if (appended) emitted += count;
                        return appended;
                    });
                    Require(emitted > 0 && fluid.Count == fixture.seed + emitted,
                        "攪拌と同じ固定 step にビーズから粒子が放出されませんでした。");
                    const float speed = WaxFluidDemo.MaxManualStirSpeedMmPerSecond;
                    stage.StepManualStirrer(Vector2.zero, Vector3.right * speed);
                    fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);

                    int neighbors = fluid.Count - 1;
                    float densityT = Mathf.InverseLerp(WaxFluidSimulation.StirrerGripFadeStartNeighbors,
                        WaxFluidSimulation.StirrerGripFadeEndNeighbors, neighbors);
                    float fade = Mathf.Lerp(1f, WaxFluidSimulation.StirrerGripFadeFloor,
                        Mathf.SmoothStep(0f, 1f, densityT));
                    float expected = Mathf.Min(speed * step, fluid.ActiveStirrerMaxStepDisplacement * fade)
                        * Mathf.Clamp01(fluid.ActiveStirrerDrag * step);
                    Vector4[] final = Positions(fluid);
                    float actual = final[0].x - world.x;
                    float newParticle = final[fixture.seed].x - world.x;
                    Require(Mathf.Abs(actual - expected) < 0.0002f
                        && Mathf.Abs(newParticle - expected) < 0.0002f,
                        FormattableString.Invariant($"放出中の密度フェードが想定と異なります。近傍={neighbors}（追加={emitted}）変位={actual:F6}/{expected:F6}mm 新規ID={newParticle:F6}mm"));
                    onJudgmentLine?.Invoke(FormattableString.Invariant($"PASS 放出中の手動攪拌 近傍={neighbors}（追加={emitted}）fade={fade:F4} 変位={actual:F6}/{expected:F6}mm 熱伝導={fixture.conduction} 移動={fixture.move}"));
                    fixtureIndex++;
                    if (reportProgress?.Invoke("放出中の手動攪拌", fixtureIndex / 4f) == true) yield break;
                    yield return null;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        private static bool CheckClampHelper()
        {
            const float dt = 1f / 60f;
            float maxSpeed = WaxFluidDemo.MaxManualStirSpeedMmPerSecond;
            float expectedMax = maxSpeed * dt;

            bool constantOk = Report(maxSpeed == 240f,
                $"上限速度定数 {maxSpeed:F1} mm/s（240.0 mm/s が PASS）");

            Vector2 axisInput = new(30f, 0f);
            Vector2 axisActual = WaxFluidDemo.ClampStirDisplacement(axisInput, dt, maxSpeed);
            Vector2 axisExpected = new(expectedMax, 0f);
            bool axisOk = Report(Vector2.Distance(axisActual, axisExpected) <= 1e-4f,
                $"軸方向テレポート変位 ({axisInput.x:F2}, {axisInput.y:F2}) mm @ dt={dt:F5}s → ({axisActual.x:F4}, {axisActual.y:F4}) mm（期待 ({axisExpected.x:F4}, {axisExpected.y:F4}) mm）");

            Vector2 diagInput = new(24f, 18f);
            Vector2 diagActual = WaxFluidDemo.ClampStirDisplacement(diagInput, dt, maxSpeed);
            Vector2 diagExpected = new Vector2(0.8f, 0.6f) * expectedMax;
            bool diagOk = Report(Vector2.Distance(diagActual, diagExpected) <= 1e-4f
                && Mathf.Abs(diagActual.magnitude - expectedMax) <= 1e-4f,
                $"斜めテレポート変位 ({diagInput.x:F2}, {diagInput.y:F2}) mm（長さ {diagInput.magnitude:F2} mm）→ ({diagActual.x:F4}, {diagActual.y:F4}) mm（長さ {diagActual.magnitude:F4} mm、期待長さ {expectedMax:F4} mm）");

            Vector2 smallInput = new(1.5f, -1f);
            Vector2 smallActual = WaxFluidDemo.ClampStirDisplacement(smallInput, dt, maxSpeed);
            bool smallOk = Report(Vector2.Distance(smallActual, smallInput) <= 1e-6f,
                $"上限以下の変位 ({smallInput.x:F2}, {smallInput.y:F2}) mm（長さ {smallInput.magnitude:F3} mm ≤ {expectedMax:F3} mm）→ ({smallActual.x:F3}, {smallActual.y:F3}) mm");

            Vector2 zeroDtActual = WaxFluidDemo.ClampStirDisplacement(axisInput, 0f, maxSpeed);
            Vector2 negativeDtActual = WaxFluidDemo.ClampStirDisplacement(axisInput, -dt, maxSpeed);
            bool dtZeroOk = Report(zeroDtActual == Vector2.zero && negativeDtActual == Vector2.zero,
                $"非正の dt クランプ dt=0 → ({zeroDtActual.x:F4}, {zeroDtActual.y:F4}) mm、dt=-1/60s → ({negativeDtActual.x:F4}, {negativeDtActual.y:F4}) mm（両方ゼロが PASS）");

            Vector2 zeroSpeedActual = WaxFluidDemo.ClampStirDisplacement(axisInput, dt, 0f);
            bool speedZeroOk = Report(zeroSpeedActual == Vector2.zero,
                $"非正の上限速度クランプ maxSpeed=0 → ({zeroSpeedActual.x:F4}, {zeroSpeedActual.y:F4}) mm（ゼロが PASS）");

            return constantOk && axisOk && diagOk && smallOk && dtZeroOk && speedZeroOk;
        }

        private static bool CheckRoughManualStirConservation()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");

            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.ResetMelting();
            var parent = new GameObject("140 攪拌速度制限検証用") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                using var stage = new WaxMeltingStage(parent.transform, lit, fluid);
                stage.ResetTools();
                float spoonTemperature = fluid.TemperatureLimit;
                float waxTemperature = WaxThermalModel.SpoonEquilibrium(spoonTemperature);
                fluid.SetSpoonTemperature(spoonTemperature);
                for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                {
                    Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, waxTemperature),
                        $"検証用の蝋ビーズ {bead + 1} を生成できません。");
                }
                for (int step = 0; step < 60; step++)
                {
                    fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                }

                int initialCount = fluid.Count;
                Require(initialCount == WaxBeadMelting.DefaultBatchParticles,
                    $"初期粒子数が想定と一致しません。{initialCount}/{WaxBeadMelting.DefaultBatchParticles}");

                const int substepsPerFrame = 2;
                const int frames = 180;
                const float inputDt = substepsPerFrame * WaxFluidSimulation.StepSeconds;
                float maxRadius = WaxFluidSimulation.SpoonRadius - fluid.ActiveStirrerMaxRadius;
                Vector2 stirTarget = new(maxRadius, 0f);
                const float angularSpeed = 2f * Mathf.PI * 10f;
                int clampedFrames = 0;
                float maxObservedStirSpeed = 0f;

                for (int frame = 1; frame <= frames; frame++)
                {
                    float angle = angularSpeed * (frame * inputDt);
                    Vector2 desired = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * maxRadius;
                    Vector2 rawDisplacement = desired - stirTarget;
                    Vector2 clamped = WaxFluidDemo.ClampStirDisplacement(
                        rawDisplacement, inputDt, WaxFluidDemo.MaxManualStirSpeedMmPerSecond);
                    if (clamped.sqrMagnitude < rawDisplacement.sqrMagnitude - 1e-6f)
                    {
                        clampedFrames++;
                    }
                    maxObservedStirSpeed = Mathf.Max(maxObservedStirSpeed, clamped.magnitude / inputDt);
                    stirTarget += clamped;
                    Vector3 stirVelocity = new(clamped.x / inputDt, 0f, clamped.y / inputDt);
                    for (int sub = 0; sub < substepsPerFrame; sub++)
                    {
                        stage.StepManualStirrer(stirTarget, stirVelocity);
                        fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                    }
                }

                int finalCount = fluid.Count;
                int gpuPoured = fluid.ReadPouredCount();
                Matrix4x4 worldToSpoon = fluid.SpoonToWorld.inverse;
                float spoonRimLocalY = WaxFluidSimulation.SpoonBaseHeight
                    + WaxFluidSimulation.SpoonCurvature * WaxFluidSimulation.SpoonRadius * WaxFluidSimulation.SpoonRadius;
                float maxAllowedLocalY = spoonRimLocalY + WaxFluidSimulation.StirrerLength;

                int poured = 0;
                bool allFinite = true;
                bool allInRadius = true;
                bool allInHeight = true;
                float maxParticleRadius = 0f;
                float minFloorClearance = float.PositiveInfinity;
                float minLocalY = float.PositiveInfinity;
                float maxLocalY = float.NegativeInfinity;

                foreach (Vector4 particle in Positions(fluid))
                {
                    bool finite = float.IsFinite(particle.x) && float.IsFinite(particle.y) && float.IsFinite(particle.z);
                    allFinite &= finite;
                    if (particle.w >= 0.5f)
                    {
                        poured++;
                    }
                    if (!finite)
                    {
                        continue;
                    }
                    Vector3 local = worldToSpoon.MultiplyPoint3x4(particle);
                    float radius = Mathf.Sqrt(local.x * local.x + local.z * local.z);
                    float floorY = WaxMeltingStage.Floor(local.x, local.z);
                    maxParticleRadius = Mathf.Max(maxParticleRadius, radius);
                    minFloorClearance = Mathf.Min(minFloorClearance, local.y - floorY);
                    minLocalY = Mathf.Min(minLocalY, local.y);
                    maxLocalY = Mathf.Max(maxLocalY, local.y);
                    allInRadius &= radius <= WaxFluidSimulation.SpoonRadius + 0.01f;
                    allInHeight &= local.y >= floorY - 0.1f && local.y <= maxAllowedLocalY;
                }

                bool clampEngaged = clampedFrames > 0
                    && maxObservedStirSpeed <= WaxFluidDemo.MaxManualStirSpeedMmPerSecond + 1e-3f;
                bool countConserved = finalCount == initialCount && poured == 0 && gpuPoured == 0;
                bool boundsOk = allFinite && allInRadius && allInHeight;

                bool clampReported = Report(clampEngaged,
                    $"荒い円運動クランプ発動 {clampedFrames}/{frames} フレーム、最大攪拌速度 {maxObservedStirSpeed:F2} mm/s（上限 {WaxFluidDemo.MaxManualStirSpeedMmPerSecond:F1} mm/s）");
                bool countReported = Report(countConserved,
                    $"粒子数保存 {finalCount}/{initialCount} 粒子、流出 CPU={poured} / GPU={gpuPoured} 粒子");
                bool boundsReported = Report(boundsOk,
                    $"粒子位置範囲 有限={allFinite}、最大半径 {maxParticleRadius:F3}/{WaxFluidSimulation.SpoonRadius:F1} mm、"
                    + $"Y [{minLocalY:F3}, {maxLocalY:F3}] mm（上限 {maxAllowedLocalY:F2} mm）、底面最小隙間 {minFloorClearance:F3} mm");

                return clampReported && countReported && boundsReported;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        private static bool Report(bool passed, string measurement)
        {
            string line = $"[140 攪拌の速度制限] {(passed ? "PASS" : "FAIL")}　{measurement}";
            if (passed) Debug.Log(line);
            else Debug.LogError(line);
            return passed;
        }
    }
}
#endif
