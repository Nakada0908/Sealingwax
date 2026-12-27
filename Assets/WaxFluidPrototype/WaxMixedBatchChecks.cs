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
            var failures = new List<string>();
            foreach (var resolution in new[] { WaxParticleResolution.Standard, WaxParticleResolution.Fine })
            {
                float start = resolution == WaxParticleResolution.Standard ? 0f : 0.5f;
                bool cancelled = false;
                bool Progress(string message, float progress)
                {
                    cancelled = reportProgress?.Invoke($"{resolution} {message}", start + 0.5f * progress) == true;
                    return cancelled;
                }

                // Standard が停止しても同じ判定で Fine を計測し、両方の結果を返す。
                using var run = RunFixture(resolution, onJudgmentLine, Progress).GetEnumerator();
                while (!cancelled)
                {
                    try
                    {
                        if (!run.MoveNext()) break;
                    }
                    catch (InvalidOperationException error)
                    {
                        failures.Add($"{resolution} {error.Message}");
                        break;
                    }
                    yield return run.Current;
                }
                if (cancelled) yield break;
            }
            Require(failures.Count == 0, string.Join("\n", failures));
        }

        private static IEnumerable<object> RunFixture(WaxParticleResolution resolution, Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress("混合バッチの準備", 0f)) yield break;
            Require(SystemInfo.supportsComputeShaders, "239b4 には Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "239b4 流体またはスプーンのシェーダーが見つかりません。");

            using var fluid = new WaxFluidSimulation(resolution);
            fluid.Initialize(shader);
            fluid.ResetMelting();
            using var stage = new WaxMeltingStage(null, lit, fluid);
            var batch = new WaxBeadMelting(fluid.PortionsPerBead);
            var ratios = new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 0.5m, [WaxKind.GlueGun] = 0.5m };
            // 先に溶ける粘性分が追加ラメを取り込む。攪拌前の拡散を止めて異種間の移動を追う。
            Require(batch.AddBatch(addedKind: WaxGlitterKind.Silver, addedGrams: WaxGlitter.DefaultAddedGrams,
                kindRatios: ratios), "239b4 混合バッチを投入できません。");
            fluid.SetColorExchange(0f, WaxParticleColor.DefaultStirringExchange);
            fluid.SetGlitterExchange(0f, WaxGlitter.DefaultStirringExchange);
            int tenaciousCount = batch.RemainingForKind(WaxKind.Tenacious);
            int glueCount = batch.RemainingForKind(WaxKind.GlueGun);
            string label = $"[239b4 {resolution} {fluid.ParticleSpacing:F2}mm]";
            onJudgmentLine?.Invoke($"{label} 仕込み={batch.BatchParticleCount}粒 K={fluid.SolidStampMinSupport} "
                + $"粒子間伝導={fluid.HeatConduction}");
            var trace = new WaxMixedBatchTrace(fluid, batch.BatchParticleCount);
            bool Emit(int bead, int first, int count) => stage.Emit(bead, first, count, batch.Temperature, batch);

            var station = new WaxSpoonStationMotion();
            station.SetFurnaceSupportHeight(WaxFurnaceModelCatalog.Default.SupportHeightMm);
            stage.BeginBeadDrop(batch);

            // WaxFluidDemo.Advance と同じ順序で、ビーズ、匙、粒子を同じ固定刻みで進める。
            void AdvanceSpoon(bool melting)
            {
                batch.Step(Dt, fluid.Kind, Emit);
                if (melting) stage.StepBeadDrop(batch, Dt);
                fluid.SetSpoonTemperature(batch.SpoonTemperature);
            }

            void Advance(string phase, int step, bool stirring = false, bool pouring = false)
            {
                AdvanceSpoon(melting: true);
                stage.StepStirrer(stirring, stirring ? WaxFluidDemo.DefaultStirringSpeed : 0f);
                fluid.Step(false, Raised, 0f);
                trace.Sample(phase, step, pouring: pouring);
            }

            IEnumerable<object> MoveSpoon(WaxSpoonStation destination)
            {
                batch.Heating = false;
                Require(station.Start(destination), $"239b4 {destination} へ移動できません。");
                int step = 0;
                while (station.IsMoving)
                {
                    station.Advance(Dt);
                    fluid.SetSpoonPose(0f, 0f, 0f, station.Offset);
                    Advance($"移動{destination}", ++step);
                    if (step % 12 == 0) yield return null;
                }
                trace.Sample($"到着{destination}", step, boundary: true);
            }

            foreach (var frame in MoveSpoon(WaxSpoonStation.Furnace)) yield return frame;
            batch.Heating = station.CanHeat;
            foreach (float limit in new[] { 80f, 90f })
            {
                fluid.SetTemperatureLimit(limit);
                batch.TemperatureLimit = fluid.TemperatureLimit;
                int glue = limit == 80f ? 0 : glueCount;
                int step = 0;
                // 匙は上限に漸近する。対象の粒子が全て溶けた時点で次の操作に移る。
                while (batch.RemainingPortions > glueCount - glue)
                {
                    Require(step < 25 * 120, $"239b4 {limit}℃の融解が完了しません。");
                    Advance($"融解{limit}℃", ++step);
                    if (step % 12 != 0) continue;
                    if (reportProgress($"融解 {limit}℃", (limit == 80f ? 0f : 0.1f) + step / 30000f))
                        yield break;
                    yield return null;
                }
                trace.Sample($"融解{limit}℃後", step, boundary: true);
                var phases = ReadPhases(fluid);
                Require(batch.SpoonTemperature <= limit && batch.RemainingForKind(WaxKind.Tenacious) == 0
                    && batch.RemainingForKind(WaxKind.GlueGun) == glueCount - glue
                    && phases.ParticleCountFor(WaxKind.Tenacious) == tenaciousCount
                    && phases.ParticleCountFor(WaxKind.GlueGun) == glue && phases.LiquidCount == tenaciousCount + glue,
                    $"239b4 {limit}℃の種類別融解量が不正です。");
                onJudgmentLine?.Invoke($"{label} 融解{limit}℃ step={step} 匙={batch.SpoonTemperature:F2}℃ "
                    + $"液体={phases.LiquidCount}粒");
            }
            onJudgmentLine?.Invoke($"{label} PASS 上限80℃で粘性{tenaciousCount}粒子、上限90℃でグルー{glueCount}粒子も融解");

            // 炉上で加熱を止め、匙が80℃に戻るまで実際の冷却で相を引き継ぐ。
            batch.Heating = false;
            for (int step = 1; batch.SpoonTemperature > 80f; step++)
            {
                Advance("冷却", step);
                if (step % 12 == 0) yield return null;
            }
            trace.Sample("冷却後", 0, boundary: true);
            Require(ReadPhases(fluid).LiquidCount == batch.BatchParticleCount, "239b4 冷却時に液相を維持できません。");
            onJudgmentLine?.Invoke($"{label} PASS 匙を{batch.SpoonTemperature:F2}℃まで冷却しても両種が液体を維持");

            // 実プレイと同じ100℃設定に戻し、匙が95℃以上になってから攪拌する。
            fluid.SetTemperatureLimit(WaxThermalModel.DefaultTemperatureLimit);
            batch.TemperatureLimit = fluid.TemperatureLimit;
            batch.Heating = station.CanHeat;
            int reheatSteps = 0;
            while (batch.SpoonTemperature < 95f)
            {
                Require(reheatSteps < 25 * 120, "239b4 再加熱で匙が95℃に達しません。");
                Advance("再加熱", ++reheatSteps);
                if (reheatSteps % 12 != 0) continue;
                if (reportProgress("再加熱", 0.2f)) yield break;
                yield return null;
            }
            trace.Sample("再加熱後", reheatSteps, boundary: true);
            onJudgmentLine?.Invoke($"{label} 再加熱 step={reheatSteps} 匙={batch.SpoonTemperature:F2}℃");

            var dose = WaxGlitter.Units(WaxGlitterKind.Silver, WaxGlitter.DefaultAddedGrams);
            CheckTotals(fluid, batch.BatchParticleCount, batch.InputColorUnits, dose, "攪拌前");
            var before = GlueAmounts(fluid);
            Require(before.glitter == Vector3Int.zero, "239b4 攪拌前にグルーへラメが移りました。");
            var velocities = new Vector4[fluid.Count];
            float peakSpeed = 0f;
            for (int step = 0; step < 120; step++)
            {
                Advance("攪拌", step + 1, stirring: true);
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
                if (reportProgress("攪拌", 0.2f + step / 600f)) yield break;
                yield return null;
            }
            stage.StepStirrer(false, 0f);
            trace.Sample("攪拌後", 120, boundary: true);
            onJudgmentLine?.Invoke($"{label} 攪拌後 匙={batch.SpoonTemperature:F2}℃");
            CheckTotals(fluid, batch.BatchParticleCount, batch.InputColorUnits, dose, "攪拌後");
            var after = GlueAmounts(fluid);
            Require(after.color != before.color && after.glitter.y > 0 && after.glitter.y < dose.y,
                "239b4 粘性とグルーの間で色またはラメの交換がありません。");
            onJudgmentLine?.Invoke($"{label} PASS 1秒の攪拌で粒子数・RGB・ラメを保存し異種間で交換、最高速度 {peakSpeed:F2} mm/s");

            foreach (var frame in MoveSpoon(WaxSpoonStation.Work)) yield return frame;
            onJudgmentLine?.Invoke($"{label} 作業台到着 匙={batch.SpoonTemperature:F2}℃");
            // 既存の全量注ぎ計測（132/136）と同じく99%流出または1秒の流出停止で注ぎを終える。
            int lastFlowStep = 0, pouredCount = 0, pourStep = 0;
            string pourEnd = null;
            for (int step = 1; step <= 20 * 120; step++)
            {
                float tilt = Mathf.Min(75f, 80f * step * Dt);
                if (tilt < 75f || (step - 1) * Dt * 80f < 75f) fluid.SetSpoonPose(tilt, 0f);
                Advance("注ぎ", step, pouring: true);
                pourStep = step;
                if (step % 12 != 0) continue;
                if (reportProgress("注ぎ", 0.4f + step / 8000f)) yield break;
                int current = fluid.ReadPouredCount();
                if (current > pouredCount)
                {
                    lastFlowStep = step;
                    pouredCount = current;
                }
                if (pouredCount * 100 >= batch.BatchParticleCount * 99) pourEnd = "99%流出";
                else if (pouredCount > 0 && step - lastFlowStep >= 120) pourEnd = "1秒間流出なし";
                if (pourEnd != null) break;
                yield return null;
            }
            trace.Sample("注ぎ後", pourStep, boundary: true);
            onJudgmentLine?.Invoke($"{label} 注ぎ step={pourStep} 終了={pourEnd ?? "上限"} 匙={batch.SpoonTemperature:F2}℃ "
                + $"流出={pouredCount} 通常={fluid.NormalPouredCount} 残量={fluid.SpoonParticleCount} "
                + $"トレイ外={fluid.OutsideTrayCount}");
            Require(pourEnd != null, "239b4 注ぎが上限内に完了しません。");
            CheckTotals(fluid, batch.BatchParticleCount, batch.InputColorUnits, dose, "注ぎ後");
            var poured = CapturePour(fluid, trace);
            var head = WaxStampHead.LoadSnowflake(out var generated);
            try
            {
                fluid.SetStampMode(WaxStampMode.Product, head);
                fluid.ReadPressStart(0f, 0f);
                var center = fluid.GroundedPouredCenterXZ;
                var startPhases = ReadPhases(fluid);
                onJudgmentLine?.Invoke($"{label} 押印前 捕捉={poured.count}粒 接地={center.HasValue} "
                    + $"中心={center?.ToString("F2") ?? "NA"} 台={fluid.BaseTemperature:F2}℃ "
                    + $"固体={poured.count - startPhases.LiquidCount}粒");
                float height = Raised;
                string firstStop = null;
                int pressSteps = 0;
                float lastCandidate = Raised;
                var positions = new Vector4[fluid.Count];
                for (int step = 0; step < 480 && height > TargetGap; step++)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, WaxFluidDemo.DefaultPressSpeed);
                    float candidate = Mathf.MoveTowards(height, TargetGap, speed * Dt);
                    // GPU は冷却後、粒子の移動前に支持高さを決める。
                    fluid.Positions.GetData(positions, 0, 0, fluid.Count);
                    lastCandidate = candidate;
                    pressSteps = step + 1;
                    AdvanceSpoon(melting: false);
                    height = fluid.Step(true, candidate, 0f);
                    trace.Sample("押印", step + 1);
                    if (firstStop == null && height > candidate)
                    {
                        firstStop = WaxPressStopDiscriminationChecks.FormatMixedStop(
                            fluid, head.Heightfield, positions, step + 1, candidate, height, TargetGap, trace, "初回停止");
                        Debug.Log($"{label} {firstStop}");
                    }
                    if (step % 12 != 0) continue;
                    if (reportProgress("押印", 0.7f + 0.1f * (Raised - height) / (Raised - TargetGap)))
                        yield break;
                    yield return null;
                }
                onJudgmentLine?.Invoke($"{label} 押印 step={pressSteps} 高さ={height:F4}mm "
                    + $"目標={TargetGap:F1}mm 到達={height == TargetGap} 初回停止={(firstStop == null ? "NA" : "あり")}");
                if (height > TargetGap)
                {
                    string finalStop = WaxPressStopDiscriminationChecks.FormatMixedStop(
                        fluid, head.Heightfield, positions, pressSteps, lastCandidate, height, TargetGap, trace, "最終");
                    Debug.Log($"{label} {finalStop}");
                }
                Require(height == TargetGap, $"{label} 押し切りに到達しません（高さ {height} mm、目標 {TargetGap} mm）。\n"
                    + (firstStop ?? "初回停止=NA"));
                fluid.EvaluateProductForming(TargetGap);
                Require(fluid.PatternFormingOutcome == WaxPatternFormingOutcome.Formed && fluid.FormedStamp != null,
                    $"239b4 成形失敗（{fluid.PatternFormingOutcome}）。");
                onJudgmentLine?.Invoke($"{label} PASS 注ぎ {poured.count}粒子、押し切り {height:F1} mm");

                for (int step = 0; step < WaxHeadReleaseChecks.MaximumWaitSteps; step += 12)
                {
                    var phases = ReadPhases(fluid);
                    Require(phases.ParticleCountFor(WaxKind.Tenacious) > 0 && phases.ParticleCountFor(WaxKind.GlueGun) > 0,
                        "239b4 押印中に片方の種類が失われました。");
                    if (phases.LiquidCount == 0) break;
                    if (reportProgress("固化", 0.8f + 0.2f * fluid.SolidFraction)) yield break;
                    for (int i = 0; i < 12; i++)
                    {
                        AdvanceSpoon(melting: false);
                        fluid.Step(true, height, 0f);
                    }
                    yield return null;
                }
                Require(fluid.SolidCount == poured.count && fluid.CanReleaseHead, "239b4 全量が固化しません。");
                CheckTotals(fluid, poured.count, poured.color, poured.glitter, "固化後");
                var formed = fluid.FormedStamp;
                Require(formed != null && WaxStampHeightfield.IsCompatible(formed.Heightfield)
                    && WaxStampHeightfield.IsCompatible(formed.LocalFill), "239b4 完成形のハイトフィールドがありません。");
                onJudgmentLine?.Invoke($"{label} PASS 両種の全量固化・離型判定・色とラメの保存・完成形のハイトフィールド");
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
