#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxMixedBatchChecks
    {
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float Raised = WaxFluidDemo.RaisedStampHeight;
        private const float TargetGap = 1.1f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("混合バッチの準備", 0f) == true) yield break;
            Require(SystemInfo.supportsComputeShaders, "239b4 には Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "239b4 流体またはスプーンのシェーダーが見つかりません。");

            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.ResetMelting();
            using var stage = new WaxMeltingStage(null, lit, fluid);
            var batch = new WaxBeadMelting { Heating = true };
            var ratios = new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 0.5m, [WaxKind.GlueGun] = 0.5m };
            // 先に溶ける粘性分が追加ラメを取り込む。攪拌前の拡散を止めて異種間の移動を追う。
            Require(batch.AddBatch(addedKind: WaxGlitterKind.Silver, addedGrams: WaxGlitter.DefaultAddedGrams,
                kindRatios: ratios), "239b4 混合バッチを投入できません。");
            fluid.SetColorExchange(0f, WaxParticleColor.DefaultStirringExchange);
            fluid.SetGlitterExchange(0f, WaxGlitter.DefaultStirringExchange);
            int half = batch.BatchParticleCount / 2;
            var trace = new WaxMixedBatchTrace(fluid, batch.BatchParticleCount);
            bool Emit(int bead, int first, int count) => stage.Emit(bead, first, count, batch.Temperature, batch);

            foreach (float limit in new[] { 80f, 90f })
            {
                batch.TemperatureLimit = limit;
                // 加熱を先行させ、放出は小分けにして各回の粒子をスプーン内で落ち着かせる。
                batch.Step(60f, fluid.Kind, (_, _, _) => false);
                fluid.SetSpoonTemperature(batch.SpoonTemperature);
                for (int step = 0; step < 50; step++)
                {
                    batch.Step(0.1f, fluid.Kind, Emit);
                    fluid.Step(false, Raised, 0f);
                    trace.Sample($"融解{limit}℃", step + 1, boundary: step == 49);
                    if (step % 10 != 0) continue;
                    if (reportProgress?.Invoke($"融解 {limit}℃", (limit == 80f ? 0f : 0.1f) + step / 500f) == true)
                        yield break;
                    yield return null;
                }
                int glue = limit == 80f ? 0 : half;
                var phases = ReadPhases(fluid);
                Require(batch.SpoonTemperature == limit && batch.RemainingForKind(WaxKind.Tenacious) == 0
                    && batch.RemainingForKind(WaxKind.GlueGun) == half - glue
                    && phases.ParticleCountFor(WaxKind.Tenacious) == half
                    && phases.ParticleCountFor(WaxKind.GlueGun) == glue && phases.LiquidCount == half + glue,
                    $"239b4 {limit}℃の種類別融解量が不正です。");
            }
            onJudgmentLine?.Invoke($"[239b4] PASS 80℃で粘性{half}粒子、90℃でグルー{half}粒子も融解");

            // 同じ粒子の相を引き継ぎ、グルーの固化点と融点の間に戻す。
            fluid.SetAllParticleTemperaturesForDebug(90f);
            trace.Sample("設定90℃", 0, boundary: true);
            Require(ReadPhases(fluid).LiquidCount == batch.BatchParticleCount, "239b4 90℃で全量が液体になりません。");
            fluid.SetAllParticleTemperaturesForDebug(80f);
            trace.Sample("設定80℃", 0, boundary: true);
            fluid.SetSpoonTemperature(80f);
            fluid.Step(false, Raised, 0f);
            trace.Sample("冷却後", 1, boundary: true);
            Require(ReadPhases(fluid).LiquidCount == batch.BatchParticleCount, "239b4 冷却時に液相を維持できません。");
            onJudgmentLine?.Invoke("[239b4] PASS 90℃から80℃に冷却しても両種が液体を維持");

            var dose = WaxGlitter.Units(WaxGlitterKind.Silver, WaxGlitter.DefaultAddedGrams);
            CheckTotals(fluid, batch.BatchParticleCount, batch.InputColorUnits, dose, "攪拌前");
            var before = GlueAmounts(fluid);
            Require(before.glitter == Vector3Int.zero, "239b4 攪拌前にグルーへラメが移りました。");
            fluid.SetAllParticleTemperaturesForDebug(fluid.TemperatureLimit);
            trace.Sample("攪拌前", 0, boundary: true);
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);
            var velocities = new Vector4[fluid.Count];
            float peakSpeed = 0f;
            for (int step = 0; step < 120; step++)
            {
                stage.StepStirrer(true, WaxFluidDemo.DefaultStirringSpeed);
                fluid.Step(false, Raised, 0f);
                trace.Sample("攪拌", step + 1, boundary: step == 119);
                fluid.Velocities.GetData(velocities, 0, 0, fluid.Count);
                foreach (Vector4 velocity in velocities)
                {
                    float speed = ((Vector3)velocity).magnitude;
                    Require(float.IsFinite(speed) && float.IsFinite(velocity.w)
                        && speed <= WaxFluidDemo.MaxManualStirSpeedMmPerSecond,
                        $"239b4 攪拌中の速度が異常です（{step}ステップ、{speed} mm/s）。");
                    peakSpeed = Mathf.Max(peakSpeed, speed);
                }
                if (step % 12 != 0) continue;
                if (reportProgress?.Invoke("攪拌", 0.2f + step / 600f) == true) yield break;
                yield return null;
            }
            stage.StepStirrer(false, 0f);
            CheckTotals(fluid, batch.BatchParticleCount, batch.InputColorUnits, dose, "攪拌後");
            var after = GlueAmounts(fluid);
            Require(after.color != before.color && after.glitter.y > 0 && after.glitter.y < dose.y,
                "239b4 粘性とグルーの間で色またはラメの交換がありません。");
            onJudgmentLine?.Invoke($"[239b4] PASS 1秒の攪拌で粒子数・RGB・ラメを保存し異種間で交換、最高速度 {peakSpeed:F2} mm/s");

            batch.Heating = false;
            for (int step = 1; step <= 480; step++)
            {
                float tilt = Mathf.Min(75f, 80f * step * Dt);
                if (tilt < 75f || (step - 1) * Dt * 80f < 75f) fluid.SetSpoonPose(tilt, 0f);
                batch.Step(Dt, fluid.Kind, Emit);
                fluid.SetSpoonTemperature(batch.SpoonTemperature);
                fluid.Step(false, Raised, 0f);
                trace.Sample("注ぎ", step, boundary: step == 480, pouring: true);
                if (step % 12 != 0) continue;
                if (reportProgress?.Invoke("注ぎ", 0.4f + step / 1600f) == true) yield break;
                yield return null;
            }
            CheckTotals(fluid, batch.BatchParticleCount, batch.InputColorUnits, dose, "注ぎ後");
            var poured = CapturePour(fluid, trace);
            fluid.ReadPressStart(0f, 0f);
            var head = WaxStampHead.LoadSnowflake(out var generated);
            try
            {
                fluid.SetStampMode(WaxStampMode.Product, head);
                float height = Raised;
                string firstStop = null;
                var positions = new Vector4[fluid.Count];
                for (int step = 0; step < 480 && height > TargetGap; step++)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, WaxFluidDemo.DefaultPressSpeed);
                    float candidate = Mathf.MoveTowards(height, TargetGap, speed * Dt);
                    // GPU は冷却後、粒子の移動前に支持高さを決める。
                    if (firstStop == null) fluid.Positions.GetData(positions, 0, 0, fluid.Count);
                    height = fluid.Step(true, candidate, 0f);
                    trace.Sample("押印", step + 1);
                    if (firstStop == null && height > candidate)
                    {
                        firstStop = WaxPressStopDiscriminationChecks.FormatMixedFirstStop(
                            fluid, head.Heightfield, positions, step + 1, candidate, height, TargetGap, trace);
                        Debug.Log(firstStop);
                    }
                    if (step % 12 != 0) continue;
                    if (reportProgress?.Invoke("押印", 0.7f + 0.1f * (Raised - height) / (Raised - TargetGap)) == true)
                        yield break;
                    yield return null;
                }
                Require(height == TargetGap, $"239b4 押し切りに到達しません（高さ {height} mm、目標 {TargetGap} mm）。\n"
                    + (firstStop ?? "初回停止=NA"));
                fluid.EvaluateProductForming(TargetGap);
                Require(fluid.PatternFormingOutcome == WaxPatternFormingOutcome.Formed && fluid.FormedStamp != null,
                    $"239b4 成形失敗（{fluid.PatternFormingOutcome}）。");
                onJudgmentLine?.Invoke($"[239b4] PASS 注ぎ {poured.count}粒子、押し切り {height:F1} mm");

                for (int step = 0; step < WaxHeadReleaseChecks.MaximumWaitSteps; step += 12)
                {
                    var phases = ReadPhases(fluid);
                    Require(phases.ParticleCountFor(WaxKind.Tenacious) > 0 && phases.ParticleCountFor(WaxKind.GlueGun) > 0,
                        "239b4 押印中に片方の種類が失われました。");
                    if (phases.LiquidCount == 0) break;
                    if (reportProgress?.Invoke("固化", 0.8f + 0.2f * fluid.SolidFraction) == true) yield break;
                    for (int i = 0; i < 12; i++) fluid.Step(true, height, 0f);
                    yield return null;
                }
                Require(fluid.SolidCount == poured.count && fluid.CanReleaseHead, "239b4 全量が固化しません。");
                CheckTotals(fluid, poured.count, poured.color, poured.glitter, "固化後");
                var formed = fluid.FormedStamp;
                Require(formed != null && WaxStampHeightfield.IsCompatible(formed.Heightfield)
                    && WaxStampHeightfield.IsCompatible(formed.LocalFill), "239b4 完成形のハイトフィールドがありません。");
                onJudgmentLine?.Invoke("[239b4] PASS 両種の全量固化・離型判定・色とラメの保存・完成形のハイトフィールド");
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
            }
        }

        private static WaxKindAggregation ReadPhases(WaxFluidSimulation fluid)
        {
            fluid.ReadThermalSummary();
            var kinds = new uint[fluid.Count];
            var thermal = new Vector4[fluid.Count];
            var temperatures = new float[fluid.Count];
            var liquid = new bool[fluid.Count];
            fluid.ReadParticleKinds(kinds);
            fluid.ThermalState.GetData(thermal, 0, 0, fluid.Count);
            for (int i = 0; i < fluid.Count; i++)
            {
                temperatures[i] = thermal[i].x;
                liquid[i] = thermal[i].z == 0f;
                Require(float.IsFinite(temperatures[i]) && (liquid[i] || thermal[i].z == 1f)
                    && WaxKindAggregation.IsLiquid(kinds[i], temperatures[i], liquid[i]) == liquid[i],
                    $"239b4 粒子{i}の温度または相が不正です。");
            }
            var phases = WaxKindAggregation.Aggregate(kinds, temperatures, liquid);
            Require(phases.ParticleCount == fluid.ActiveCount && fluid.SolidCount == fluid.ActiveCount - phases.LiquidCount
                && (fluid.SolidFraction == 1f) == (phases.LiquidCount == 0), "239b4 固化判定が種類別集計と一致しません。");
            return phases;
        }

        private static void CheckTotals(WaxFluidSimulation fluid, int count, WaxColorTotals color, Vector3Int glitter, string phase)
        {
            RequireTotals(fluid, count, color, $"239b4 {phase}の粒子数または色総量が不一致です。");
            Require(WaxGlitterChecks.Sum(WaxGlitterChecks.ReadGlitter(fluid)) == glitter,
                $"239b4 {phase}のラメ総量が不一致です。");
            foreach (Vector4 p in Positions(fluid))
                Require(float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z) && float.IsFinite(p.w),
                    $"239b4 {phase}の粒子位置が不正です。");
        }

        private static (WaxColorTotals color, Vector3Int glitter) GlueAmounts(WaxFluidSimulation fluid)
        {
            var kinds = new uint[fluid.Count];
            var colors = new Vector3Int[fluid.Count];
            fluid.ReadParticleKinds(kinds);
            fluid.ReadParticleColors(colors, fluid.Count);
            var glitter = WaxGlitterChecks.ReadGlitter(fluid);
            WaxColorTotals color = default;
            Vector3Int dose = default;
            for (int i = 0; i < fluid.Count; i++)
            {
                if (kinds[i] != (uint)WaxKind.GlueGun) continue;
                color += colors[i];
                dose += glitter[i];
            }
            return (color, dose);
        }

        private static (int count, WaxColorTotals color, Vector3Int glitter) CapturePour(
            WaxFluidSimulation fluid, WaxMixedBatchTrace trace)
        {
            var positions = Positions(fluid);
            var colors = new Vector3Int[fluid.Count];
            fluid.ReadParticleColors(colors, fluid.Count);
            var glitter = WaxGlitterChecks.ReadGlitter(fluid);
            int count = 0;
            WaxColorTotals color = default;
            Vector3Int dose = default;
            for (int i = 0; i < positions.Length; i++)
            {
                if (positions[i].w != 1f) continue;
                count++;
                color += colors[i];
                dose += glitter[i];
            }
            Require(count > 0 && fluid.CapturePouredWax(), "239b4 注いだ蝋を取り込めません。");
            fluid.Reset();
            trace.Capture(positions);
            CheckTotals(fluid, count, color, dose, "押印への引き継ぎ後");
            return (count, color, dose);
        }
    }
}
#endif
