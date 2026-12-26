#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static partial class WaxThermalChecks
    {
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float Raised = WaxFluidDemo.RaisedStampHeight;
        private const float Radius = WaxFluidSimulation.ParticleRadius;

        private static ComputeShader HeatSolver()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            return shader;
        }

        [MenuItem("シーリングワックス/検証/個別チェック/202 低温域の冷却")]
        public static void RunCoolingTail()
        {
            foreach (object _ in CheckCoolingTail(Debug.Log)) { }
            foreach (object _ in CheckAboveCoolingTail(Debug.Log)) { }
            Debug.Log("202 低温域の冷却: PASS 2 / FAIL 0");
        }

        internal static IEnumerable<object> CheckCoolingTail(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(HeatSolver());
            fluid.SetHeatTransfer(false, 0f);
            SetCoolingTailTestRates(fluid, WaxThermalModel.DefaultAirCooling);
            const float start = WaxThermalModel.CoolingTailTemperature;
            const float room = WaxThermalModel.AmbientTemperature;
            const float speed = WaxThermalModel.CoolingTailSpeed;
            int maxSteps = Mathf.CeilToInt((start - room) / (speed * Dt)) + 1;
            var completion = new List<float>();

            foreach (bool hold in new[] { false, true })
            {
                float scale = hold ? WaxFluidSimulation.PressWindowCoolingScale : 1f;
                float decay = Mathf.Exp(-fluid.AirCooling * (Dt * scale));
                // 単精度のステップを積み重ね、冷却係数とホールドごとの常温到達を求める。
                var trajectory = new List<float> { start };
                for (int step = 1; step <= maxSteps; step++)
                {
                    float next = ExpectedAmbientCoolingTail(trajectory[step - 1], decay);
                    trajectory.Add(next);
                    if (next == room) break;
                }
                Require(trajectory[trajectory.Count - 1] == room, "[202-1] 期待軌跡が常温に達しません。");
                int expectedSteps = trajectory.Count - 1;
                PrepareCoolingTailParticle(fluid, start, hold);
                int firstAmbient = -1;
                float previous = start;
                for (int step = 1; step <= expectedSteps + 1; step++)
                {
                    fluid.Step(false, Raised, 0f);
                    float temperature = ReadTemperature(fluid);
                    float expected = trajectory[Mathf.Min(step, expectedSteps)];
                    Require(fluid.LastStepCoolingScale == scale
                        && temperature >= room && temperature <= previous
                        && Mathf.Abs(temperature - ExpectedAmbientCoolingTail(previous, decay)) < 0.001f
                        && Mathf.Abs(temperature - expected) < 0.001f,
                        $"[202-1] hold={hold} {step}step: {temperature:F5}℃、期待{expected:F5}℃。");
                    if (temperature == room && firstAmbient < 0) firstAmbient = step;
                    previous = temperature;
                    if (step % 60 == 0)
                    {
                        float progress = (step / (float)(expectedSteps + 1) + (hold ? 1f : 0f)) / 2f;
                        if (reportProgress?.Invoke($"50℃から常温まで（ホールド={hold}）", progress) == true) yield break;
                        yield return null;
                    }
                }
                Require(firstAmbient >= expectedSteps - 1 && firstAmbient <= expectedSteps + 1 && previous == room,
                    $"[202-1] hold={hold} 常温到達が{firstAmbient * Dt:F3}秒、期待{expectedSteps * Dt:F3}秒。");
                completion.Add(firstAmbient * Dt);
            }

            // 既存の係数による冷却が下限を上回る場合はそのまま採用する。
            SetCoolingTailTestRates(fluid, WaxThermalModel.MaximumCoolingRate);
            PrepareCoolingTailParticle(fluid, start, false);
            fluid.Step(false, Raised, 0f);
            float fast = room + (start - room) * Mathf.Exp(-fluid.AirCooling * Dt);
            Require(fast < start - speed * Dt && Mathf.Abs(ReadTemperature(fluid) - fast) < 0.001f,
                "[202-1] 冷却下限より速い既存の冷却が維持されません。");

            // 冷却下限の開始温度（CoolingTailTemperature）以下でも、温かい台からの加熱量は従来と同じ。
            fluid.SetCoolingRates(WaxThermalModel.DefaultAirCooling, WaxThermalModel.DefaultBulkCooling,
                WaxThermalModel.DefaultMarbleExchange, WaxThermalModel.DefaultSiliconeMatExchange, WaxThermalModel.DefaultHeadExchange);
            fluid.SetBaseThermal(70f, WaxThermalModel.DefaultBaseCapacityRatio, 0f);
            const float cold = 40f;
            PrepareCoolingTailParticle(fluid, cold, false);
            float rate = fluid.AirCooling + fluid.MarbleExchange;
            float target = (room * fluid.AirCooling + 70f * fluid.MarbleExchange) / rate;
            float warmed = target + (cold - target) * Mathf.Exp(-rate * Dt);
            fluid.Step(false, Raised, 0f);
            Require(warmed > cold && Mathf.Abs(ReadTemperature(fluid) - warmed) < 0.001f,
                "[202-1] 冷却下限の開始温度以下で従来の加熱量が変わりました。");
            onJudgmentLine?.Invoke($"PASS 202-1 {start:F0}→{room:F0}℃ 冷却下限{speed:F1}℃/秒、"
                + $"通常/押印窓 {completion[0]:F3}/{completion[1]:F3}秒、常温下限・高速冷却・加熱も確認");
        }

        private static float ExpectedAmbientCoolingTail(float temperature, float decay)
        {
            const float room = WaxThermalModel.AmbientTemperature;
            float ordinary = room + (temperature - room) * decay;
            float linear = temperature - WaxThermalModel.CoolingTailSpeed * Dt;
            return Mathf.Max(room, Mathf.Min(ordinary, linear));
        }

        internal static IEnumerable<object> CheckAboveCoolingTail(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(HeatSolver());
            fluid.SetHeatTransfer(false, 0f);
            SetCoolingTailTestRates(fluid, WaxThermalModel.DefaultAirCooling);
            const float start = 55f;
            const float end = WaxThermalModel.CoolingTailTemperature;
            const float room = WaxThermalModel.AmbientTemperature;
            PrepareCoolingTailParticle(fluid, start, false);
            int expectedSteps = (int)Math.Ceiling(Math.Log((start - room) / (end - room)) / (fluid.AirCooling * Dt));
            for (int step = 1; step <= expectedSteps + 1; step++)
            {
                fluid.Step(false, Raised, 0f);
                float temperature = ReadTemperature(fluid);
                double expected = room + (start - room) * Math.Exp(-fluid.AirCooling * step * Dt);
                Require(fluid.LastStepCoolingScale == 1f && Math.Abs(temperature - expected) < 0.001f,
                    $"[202-2] {step}step: {temperature:F5}℃、従来式{expected:F5}℃。");
                if (temperature <= end)
                {
                    Require(Math.Abs(step - expectedSteps) <= 1, "[202-2] 50℃への到達時間が従来式と異なります。");
                    onJudgmentLine?.Invoke($"PASS 202-2 {start:F0}→{end:F0}℃ {step * Dt:F3}秒（従来式 {expectedSteps * Dt:F3}秒）");
                    yield break;
                }
                if (step % 60 == 0)
                {
                    if (reportProgress?.Invoke("55℃から50℃まで", step / (float)(expectedSteps + 1)) == true) yield break;
                    yield return null;
                }
            }
            throw new InvalidOperationException("[202-2] 従来式の所要時間で50℃に達しません。");
        }

        private static void SetCoolingTailTestRates(WaxFluidSimulation fluid, float air) =>
            fluid.SetCoolingRates(air, WaxThermalModel.DefaultBulkCooling, 0f, 0f, WaxThermalModel.DefaultHeadExchange);

        private static void PrepareCoolingTailParticle(WaxFluidSimulation fluid, float temperature, bool hold)
        {
            if (hold)
            {
                // プリセットの押印待ちで、本番の冷却ホールドを有効にする。
                fluid.Reset(usePresetAmount: true, presetParticleLimit: 1);
                fluid.Positions.SetData(new[] { new Vector4(6f, Radius, 0f, 1f) });
            }
            else PrepareDepositedParticle(fluid, temperature, Radius);
            fluid.ThermalState.SetData(new[] { new Vector4(temperature, 1f, 1f, 1f) });
        }

        [MenuItem("シーリングワックス/検証/過去の検証/10〜29/15 流出後の冷却と粒子間熱伝導")]
        public static void RunHeatTransfer()
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(HeatSolver());
            Require(fluid.FreshPourCooling && fluid.HeatConduction == 0f, "初期設定が注いだ後の冷却緩和のみではありません。");
            CheckFreshCooling(fluid);
            CheckMountedCooling(fluid);
            CheckBaseExchange(fluid);
            float marble = CheckWorkTime(fluid, WaxBaseKind.Marble);
            float silicone = CheckWorkTime(fluid, WaxBaseKind.SiliconeMat);
            Require(marble < silicone, "12粒子滴が大理石で先に固まりません。");
            // 伝導を切った直後に前回の差分を再利用していないことも確認する。
            foreach (float lambda in new[] { 0f, 0.5f, 1f, 0f })
            {
                CheckConduction(fluid, lambda, true);
                CheckConduction(fluid, lambda, false);
            }
            foreach (float lambda in new[] { 0f, 0.5f, 1f }) ObserveHeaterEdge(fluid, lambda);
            Debug.Log("[15] PASS 流出後の冷却緩和の継続と床摩擦の復帰、接触・照射の優先、固液・スプーン内の対称伝導と領域分離、蝋＋台の熱収支と作業時間。");
        }

        private static void CheckFreshCooling(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            fluid.SetSpoonPose(75f, 0f);
            float x = -WaxFluidSimulation.SpoonRadius;
            Vector4 lip = fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(x, SpoonFloor(fluid, x, 0f), 0f));
            Require(fluid.TryAppendParticles(new[] { lip }, 1, temperature: 100f), "縁越え用の粒子を追加できません。");
            fluid.Step(false, Raised, 0f);
            Require(fluid.ReadPouredCount() == 1 && fluid.CapturePouredWax(), "縁を越えた蝋を引き継げません。");
            fluid.Reset();
            float before = ReadTemperature(fluid);
            fluid.Step(true, Raised, 0f);
            float air = MeasuredCoolingRate(before, ReadTemperature(fluid));
            Require(Mathf.Abs(air - WaxThermalModel.FreshAirCooling) <= 0.005f, $"流出直後・飛行中の冷却が不正です（{air:F3}/秒）。");

            foreach (WaxBaseKind tray in Enum.GetValues(typeof(WaxBaseKind)))
            {
                fluid.SetBaseKind(tray);
                PrepareDepositedParticle(fluid, 100f, Radius);
                fluid.Step(false, Raised, 0f); // 初回 E=0 のステップを除外。
                var timer = new[] { new Vector4(0f, 0f, 0f, 1.5f) };
                fluid.ReleaseCheckVelocities.SetData(timer);
                int steps = Mathf.RoundToInt(2f / Dt);
                for (int i = 1; i < steps; i++) fluid.Step(true, Raised, 0f);
                before = ReadTemperature(fluid);
                fluid.Step(true, Raised, 0f);
                float fresh = MeasuredCoolingRate(before, ReadTemperature(fluid));
                var velocity = new Vector4[1];
                fluid.ReleaseCheckVelocities.GetData(velocity, 0, 0, 1);
                // Tenacious: fully exposed, cold tray, 5–15°C above melt.
                float melt = WaxThermalModel.MeltingTemperature(WaxKind.Tenacious);
                float hot = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(
                    melt + WaxThermalModel.FreshSlowOffset, melt + WaxThermalModel.FreshHotOffset, before));
                float expected = WaxThermalModel.FreshAirCooling * Mathf.Lerp(WaxThermalModel.FreshAirFactor, 1f, hot)
                    + (tray == WaxBaseKind.Marble ? WaxThermalModel.DefaultMarbleExchange : WaxThermalModel.DefaultSiliconeMatExchange)
                    * Mathf.Lerp(WaxThermalModel.FreshBaseFactor, 1f, hot);
                string report = $"[15] 飛行中 {air:F3}/秒、流出2秒後の{tray}密着時 {fresh:F3}/秒（期待 {expected:F3}）、w={velocity[0].w:F2}";
                Require(velocity[0].w == -timer[0].w
                    && Mathf.Abs(fresh - expected) <= 0.005f, report);
                Debug.Log(report);

                // x=6 は溝の外。照射中は非照射側も含め通常の経路と比較する。
                float Sample(bool timed, bool touch, int side, bool emboss)
                {
                    fluid.Reset();
                    fluid.Step(false, Raised, 0f);
                    if (timed) fluid.ReleaseCheckVelocities.SetData(timer);
                    fluid.SetReheating(side);
                    fluid.SetEmbossHeating(emboss);
                    fluid.Step(true, touch ? 2f * Radius : Raised, 0f);
                    return ReadTemperature(fluid);
                }
                foreach (var (touch, side, emboss) in new[] { (true, 0, false), (false, 1, false),
                    (false, -1, false), (false, 0, true) })
                    Require(Mathf.Abs(Sample(true, touch, side, emboss) - Sample(false, touch, side, emboss)) < 0.001f,
                        "ヘッド接触・片面加熱・薄膜照射中に冷却緩和が働いています。");
            }
        }

        private static void CheckMountedCooling(WaxFluidSimulation fluid)
        {
            // 通常は取り付け時に速度も消える。タイマーを敢えて注入し、二度押しの除外を分離する。
            // 50℃より上で冷却緩和の除外を調べ、続けて低温域の冷却下限も確認する。
            PrepareDepositedParticle(fluid, 55f, Radius);
            fluid.ThermalState.SetData(new[] { new Vector4(55f, 1f, 1f, 1f) });
            var cut = fluid.CutPattern(WaxCutPattern.Circle, 0f, fluid.GrooveWidth, Array.Empty<Vector3>());
            Require(fluid.TryMountPart(cut, Raised, Raised), "二度押しの検証粒子を取り付けられません。");
            fluid.ReleaseCheckVelocities.SetData(new[] { new Vector4(0f, 0f, 0f, 1.5f) });
            fluid.Step(true, Raised, 0f);
            float rate = MeasuredCoolingRate(55f, ReadTemperature(fluid));
            Require(Mathf.Abs(rate - fluid.AirCooling) <= 0.005f, "二度押し中に冷却緩和が働いています。");
            float decay = Mathf.Exp(-fluid.AirCooling * Dt);
            foreach (float temperature in new[] { WaxThermalModel.CoolingTailTemperature, 40f })
            {
                fluid.SetAllParticleTemperaturesForDebug(temperature);
                fluid.Step(true, Raised, 0f);
                Require(Mathf.Abs(ReadTemperature(fluid) - ExpectedAmbientCoolingTail(temperature, decay)) < 0.001f,
                    "二度押し中の低温冷却下限が不正です。");
            }
        }

        private static void CheckBaseExchange(WaxFluidSimulation fluid)
        {
            // E=0 の最初の1ステップ。全粒子で接触率が同じなので対称伝導後も
            // 平均温度を解析積分できる。台単独の放熱を切り、外気分だけ収支から除く。
            const int count = 128;
            const float room = WaxThermalModel.AmbientTemperature;
            var points = new Vector4[count];
            var states = new Vector4[count];
            for (int i = 0; i < count; i++)
                points[i] = new Vector4((i % 16 - 8) * WaxFluidSimulation.Spacing, Radius,
                    (i / 16 - 4) * WaxFluidSimulation.Spacing, 1f);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            foreach (float start in new[] { room, 70f })
            foreach (float lambda in new[] { 0f, 0.5f, 1f })
            {
                fluid.SetBaseThermal(start, WaxThermalModel.DefaultBaseCapacityRatio, 0f);
                fluid.ResetMelting();
                fluid.SetHeatTransfer(false, lambda);
                Require(fluid.ReadBaseTemperature() == start && fluid.TryAppendParticles(points, count),
                    "台の熱収支試験を初期化できません。");
                for (int i = 0; i < count; i++)
                    states[i] = new Vector4(i % 2 == 0 ? 35f : 85f, 1f, i % 2 == 0 ? 1f : 0f, 0f);
                fluid.ThermalState.SetData(states);
                fluid.Step(false, Raised, 0f);
                fluid.ThermalState.GetData(states, 0, 0, count);
                double rate = fluid.BulkCooling + fluid.MarbleExchange;
                double target = (room * fluid.BulkCooling + start * fluid.MarbleExchange) / rate;
                double mean = target + (60 - target) * (1 - Math.Exp(-rate * Dt)) / (rate * Dt);
                double airLoss = count * fluid.BulkCooling * Dt * (mean - room);
                double waxChange = 0;
                double tailLoss = 0;
                for (int i = 0; i < count; i++)
                {
                    waxChange += states[i].x - 60.0;
                    // 25℃の台では35℃側に低温冷却下限が働く場合がある。
                    // 下限が支配した分だけ室温への追加放熱として収支に含める。
                    if (start == room && i % 2 == 0)
                    {
                        double exchanged = states[i].x + WaxThermalModel.CoolingTailSpeed * Dt;
                        double ordinary = target + (exchanged - target) * Math.Exp(-rate * Dt);
                        tailLoss += Math.Max(0, ordinary - states[i].x);
                    }
                }
                float after = fluid.ReadBaseTemperature();
                double trayChange = (after - start) * fluid.BaseCapacityRatio * WaxBeadMelting.DefaultBatchParticles;
                double error = waxChange + trayChange + airLoss + tailLoss;
                // Includes single-precision readback of 70°C times the full tray capacity.
                Require(Math.Abs(error) < 0.05 && (after - start) * (60f - start) > 0f,
                    $"蝋＋台の熱収支が不正です（差 {error:F5} 粒子・℃）。");
                Require(fluid.CapturePouredWax(), "台の予熱を保存できません。");
                fluid.Step(false, Raised, 0f);
                fluid.Reset();
                Require(fluid.ReadBaseTemperature() == after, "押印の再実行で台の温度が変わりました。");
                fluid.ResetMelting(keepBaseHeat: true);
                fluid.Step(false, Raised, 0f);
                Require(fluid.ReadBaseTemperature() == after, "次の仕込みで台の余熱が消えたか、入熱が重複しました。");
                Debug.Log($"[15] λ={lambda:F1} 蝋＋台の収支差 {error:F5} 粒子・℃、台 {start:F2}→{after:F5}℃");
            }
            fluid.SetBaseThermal(45f, WaxThermalModel.DefaultBaseCapacityRatio, WaxThermalModel.DefaultBaseCooling);
            for (int i = 0; i < Mathf.RoundToInt(1f / Dt); i++) fluid.Step(false, Raised, 0f);
            Require(Mathf.Abs(fluid.ReadBaseTemperature() - (room + (45f - room) * Mathf.Exp(-fluid.BaseCooling))) < 0.001f,
                "蝋がないときの台の放熱が不正です。");
            fluid.SetBaseThermal(WaxThermalModel.DefaultBaseTemperature, fluid.BaseCapacityRatio, fluid.BaseCooling);
            fluid.SetHeatTransfer(true, 0f);
        }

        private static float CheckWorkTime(WaxFluidSimulation fluid, WaxBaseKind kind)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Tenacious);
            fluid.SetBaseKind(kind);
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);
            var positions = new Vector4[12];
            EmitDrop(fluid, positions, 0f, WaxThermalModel.SpoonEquilibrium(fluid.TemperatureLimit));
            int landed = -1;
            float first = -1f;
            for (int step = 1; step <= WaxHeadReleaseChecks.MaximumWaitSteps; step++)
            {
                fluid.Step(false, Raised, 0f);
                if (landed < 0)
                {
                    fluid.Positions.GetData(positions, 0, 0, positions.Length);
                    if (Array.Exists(positions, p => p.w >= 0.5f && p.y <= Radius + 0.001f)) landed = step;
                    Require(step * Dt < 1.5f, "12粒子滴が着地しません。");
                }
                if (landed < 0 || (step - landed) % WaxHeadReleaseChecks.SweepSampleSteps != 0) continue;
                fluid.ReadThermalSummary();
                float time = (step - landed) * Dt;
                if (first < 0f && fluid.SolidCount > 0) first = time;
                if (fluid.SolidCount != positions.Length) continue;
                Debug.Log($"[15] Tenacious/{kind} 12粒子、着地から初固化 {first:F2}秒、全固化 {time:F2}秒、"
                    + $"台 {fluid.BaseInitialTemperature:F2}→{fluid.BaseTemperature:F4}℃");
                Require(first >= 9f && first <= (kind == WaxBaseKind.Marble ? 11f : 13f)
                    && fluid.BaseTemperature > fluid.BaseInitialTemperature, "作業時間または台の受熱が想定外です。");
                return first;
            }
            throw new InvalidOperationException("12粒子滴が全固化しません。");
        }

        private static void CheckConduction(WaxFluidSimulation fluid, float lambda, bool equal)
        {
            fluid.ResetMelting();
            fluid.SetHeatTransfer(false, lambda);
            // 固液混在・不均一な重み和。器の上層にある2粒は流出粒子と近くても別領域。
            var p = new[] { new Vector4(0f, 8f, 0f, 1f), new Vector4(0.5f, 8f, 0f, 1f),
                new Vector4(-0.6f, 8f, 0f, 1f), new Vector4(0f, 8.7f, 0f, 1f),
                new Vector4(-2f, 8f, 0.6f, 0f), new Vector4(-2f, 8f, 1.35f, 0f),
                new Vector4(4f, 8f, 0f, 1f) };
            float[] t = { 40f, 95f, 50f, 70f, 90f, 30f, 55f };
            if (equal) Array.Fill(t, 80f);
            for (int i = 0; i < p.Length; i++)
            {
                Require(fluid.TryAppendParticles(new[] { p[i] }, 1, new[] { WaxParticleColor.GoldUnits }, t[i]), "伝導検証粒子を追加できません。");
                if (i == 3) fluid.EnsureSurfaceGrid();
            }
            fluid.EnsureSurfaceGrid();
            fluid.SetSpoonPose(0f, 2f);
            p = Positions(fluid);
            fluid.Step(false, Raised, 0f);
            var thermal = new Vector4[p.Length];
            fluid.ThermalState.GetData(thermal, 0, 0, p.Length);
            float Weight(int a, int b)
            {
                if (a == b || p[a].w != p[b].w) return 0f;
                float d = Vector3.Distance(p[a], p[b]) / WaxFluidSimulation.Support;
                float q = Mathf.Max(0f, 1f - d * d);
                return q * q * q;
            }
            var sums = new float[p.Length];
            for (int i = 0; i < p.Length; i++)
            for (int j = 0; j < p.Length; j++) sums[i] += Weight(i, j);
            float error = 0f;
            for (int i = 0; i < p.Length; i++)
            {
                float delta = 0f;
                for (int j = 0; j < p.Length; j++)
                    delta += Weight(i, j) * (t[j] - t[i]) / Mathf.Max(1f, Mathf.Max(sums[i], sums[j]));
                // E=0・台なし、上層の器も室温。既知の外部放熱を戻して伝導単独で照合する。
                float rate = p[i].w == 0f ? WaxThermalModel.LegacyAirExchange : fluid.BulkCooling;
                const float room = WaxThermalModel.AmbientTemperature;
                float conducted = t[i] + lambda * Dt * delta;
                float ordinary = room + (conducted - room) * Mathf.Exp(-rate * Dt);
                float exchanged = room + (thermal[i].x - room) * Mathf.Exp(rate * Dt);
                if (conducted <= WaxThermalModel.CoolingTailTemperature
                    && ordinary > conducted - WaxThermalModel.CoolingTailSpeed * Dt)
                    exchanged = thermal[i].x + WaxThermalModel.CoolingTailSpeed * Dt;
                error += exchanged - t[i];
                Require(Mathf.Abs(exchanged - conducted) < 0.001f,
                    $"伝導のGPU値が対称交換式と一致しません（λ={lambda} 粒子{i}）。");
            }
            Require(Mathf.Abs(error) < 0.001f, $"断熱時の温度総和が変化しました（差 {error:F6}℃）。");
            Debug.Log($"[15] λ={lambda:F1}/秒、等温={equal}、外部放熱を除いた温度総和の差 {error:F6}℃");
        }

        private static void ObserveHeaterEdge(WaxFluidSimulation fluid, float lambda)
        {
            // 片面再加熱の境界を挟む2粒。連続した蝋では伝導で非照射側にも熱が逃げる。
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.GlueGun);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetHeatTransfer(true, lambda);
            const float half = 0.5f * WaxFluidSimulation.Spacing;
            var pair = new[] { new Vector4(-half, Radius, 0f, 1f), new Vector4(half, Radius, 0f, 1f) };
            Require(fluid.TryAppendParticles(pair, pair.Length, temperature: WaxThermalModel.AmbientTemperature),
                "片面再加熱の境界を準備できません。");
            var cold = new Vector4(WaxThermalModel.AmbientTemperature, 1f, 1f, 1f);
            var states = new[] { cold, cold };
            fluid.ThermalState.SetData(states);
            Require(fluid.CapturePouredWax(), "境界の2粒を引き継げません。");
            fluid.Reset();
            fluid.SetReheating(1);
            for (int i = 0; i < Mathf.RoundToInt(1f / Dt); i++) fluid.Step(false, Raised, 0f);
            fluid.ThermalState.GetData(states, 0, 0, states.Length);
            Debug.Log($"[15] GlueGun 大理石・境界1秒 λ={lambda:F1}/秒、非照射/照射 {states[0].x:F2}/{states[1].x:F2}℃、"
                + $"照射側の再流動={states[1].z < 0.5f}（診断のみ）");
            fluid.SetReheating(0);
        }

        [MenuItem("シーリングワックス/検証/過去の検証/10〜29/15 注ぎから離型までの比較（大理石）")]
        public static void RunMarbleBalance() => CompareBalance(WaxBaseKind.Marble);

        [MenuItem("シーリングワックス/検証/過去の検証/10〜29/15 注ぎから離型までの比較（シリコン）")]
        public static void RunSiliconeBalance() => CompareBalance(WaxBaseKind.SiliconeMat);

        [MenuItem("シーリングワックス/検証/個別チェック/129 実プレイ条件の冷却作業時間")]
        public static void RunCoolingWorkTime()
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(HeatSolver());
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");
            using var stage = new WaxMeltingStage(null, lit, fluid);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetBaseThermal(WaxThermalModel.DefaultBaseTemperature,
                WaxThermalModel.DefaultBaseCapacityRatio, WaxThermalModel.DefaultBaseCooling);
            fluid.SetHeatTransfer(true, 0f);
            Array kinds = Enum.GetValues(typeof(WaxKind));
            Debug.Log($"[129 冷却作業時間] 条件：標準トレイ={fluid.BaseKind}（初温{WaxThermalModel.DefaultBaseTemperature:F0}℃）、"
                + $"標準注ぎ量={WaxBeadMelting.BeadsPerBatch}ビーズ（{WaxBeadMelting.DefaultBatchParticles}粒子）、"
                + $"{WaxThermalModel.CoolingTailTemperature:F0}℃以下の冷却下限={WaxThermalModel.CoolingTailSpeed:F1}℃/秒、"
                + "注ぎ温度=各種類の融点+10℃、4秒注ぎ終わりをt=0として押印せず自然冷却を0.10秒刻みで計測（診断のみ）。");
            int completed = 0;
            try
            {
                foreach (WaxKind kind in kinds)
                {
                    if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                        "129 実プレイ条件の冷却作業時間", $"{kind}/{fluid.BaseKind}", completed / (float)kinds.Length))
                    {
                        Debug.Log($"[129 冷却作業時間] 計測を中断しました。完了 {completed}/{kinds.Length} 種類。");
                        return;
                    }
                    ObserveCoolingWorkTime(fluid, stage, kind);
                    completed++;
                }
            }
            finally { if (!Application.isBatchMode) EditorUtility.ClearProgressBar(); }
            Debug.Log($"[129 冷却作業時間] 完了（{completed}種類、計測のみ・合否判定なし）。");
        }

        private static void CompareBalance(WaxBaseKind tray)
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(HeatSolver());
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");
            using var stage = new WaxMeltingStage(null, lit, fluid);
            fluid.SetBaseKind(tray);
            bool merged = true;
            Array kinds = Enum.GetValues(typeof(WaxKind));
            int completed = 0;
            // 既定の物性を維持し、冷却緩和の有無それぞれで λ を比較する。
            try
            {
                foreach (WaxKind kind in kinds)
                foreach (float lambda in new[] { 0f, 0.5f, 1f })
                foreach (bool timed in new[] { false, true })
                {
                    if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                        "15 注ぎから離型までの比較", $"{kind}/{tray} 冷却緩和={timed} λ={lambda:F1}/秒", completed / (6f * kinds.Length)))
                    {
                        Debug.Log($"[15] 計測を中断しました。完了 {completed} 試行。");
                        return;
                    }
                    fluid.SetHeatTransfer(timed, lambda);
                    merged &= CheckDropContact(fluid, kind, 3f); // 05-1 の同じ判定で代表のずれを比較。
                    ObservePress(fluid, stage, kind);
                    completed++;
                }
            }
            finally { if (!Application.isBatchMode) EditorUtility.ClearProgressBar(); }
            Require(merged, "15 の2滴合流が05-1の条件を満たしません。");
            Debug.Log($"[15] {tray} {kinds.Length}種類×6設定の合流と離型判定を確認。広がり・固化時刻・待ち時間は比較用。");
        }

        internal static float PrepareSpoonPour(WaxFluidSimulation fluid, WaxMeltingStage stage, WaxKind kind)
            => PrepareSpoonPour(fluid, stage, kind, WaxThermalModel.SpoonEquilibrium(fluid.TemperatureLimit),
                fluid.TemperatureLimit);

        private static float PrepareSpoonPour(WaxFluidSimulation fluid, WaxMeltingStage stage, WaxKind kind,
            float startTemperature, float spoonTemperature)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            stage.ResetTools();
            fluid.SetBubbleSeed(6202);
            fluid.SetSpoonTemperature(spoonTemperature);
            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, startTemperature), "比較用の1.5gを準備できません。");
            for (int i = 0; i < Mathf.RoundToInt(1f / Dt); i++) fluid.Step(false, Raised, 0f);
            return startTemperature;
        }

        private static void ObserveCoolingWorkTime(WaxFluidSimulation fluid, WaxMeltingStage stage, WaxKind kind)
        {
            // 実プレイに近い注ぎ温度：各種類の融点+10℃（Tenacious=80℃、FreshSlow/HotOffset=+5～+15℃の中点）。
            const float pourMargin = 10f;
            float melt = WaxThermalModel.MeltingTemperature(kind);
            float pourTemperature = melt + pourMargin;
            // スプーン内での静置・注ぎ中に97℃付近まで過熱しないよう、平衡温度が pourTemperature に一致するスプーン温度を使う。
            float spoonTemperature = Mathf.Min(fluid.TemperatureLimit, pourTemperature
                + (pourTemperature - WaxThermalModel.AmbientTemperature)
                * (WaxThermalModel.LegacyAirExchange / WaxThermalModel.SpoonExchange));
            PrepareSpoonPour(fluid, stage, kind, pourTemperature, spoonTemperature);

            int pourSteps = Mathf.RoundToInt(4f / Dt);
            float angle = 0f;
            for (int step = 1; step <= pourSteps; step++)
            {
                float elapsed = step * Dt;
                if (angle < 75f)
                {
                    angle = Mathf.Min(75f, 80f * elapsed);
                    fluid.SetSpoonPose(angle, 0f);
                }
                fluid.Step(false, Raised, 0f);
            }
            Require(fluid.CapturePouredWax(), $"[129] {kind} の蝋が流出しません。");
            fluid.Reset();

            float solidTemp = fluid.SolidificationTemperature;
            float baseAtStart = fluid.ReadBaseTemperature();
            fluid.ReadThermalSummary();
            int pouredCount = fluid.Count;
            float startMean = fluid.Temperature;
            int startSolid = fluid.SolidCount;

            float firstSolid = float.NaN;
            float halfSolid = float.NaN;
            float fullSolid = float.NaN;
            float meanPlus5 = float.NaN;
            float meanSolid = float.NaN;

            void RecordMilestones(float seconds)
            {
                if (float.IsNaN(firstSolid) && fluid.SolidCount > 0) firstSolid = seconds;
                if (float.IsNaN(halfSolid) && fluid.SolidCount * 2 >= fluid.Count) halfSolid = seconds;
                if (float.IsNaN(fullSolid) && fluid.SolidCount == fluid.Count) fullSolid = seconds;
                if (float.IsNaN(meanPlus5) && fluid.Temperature <= solidTemp + 5f) meanPlus5 = seconds;
                if (float.IsNaN(meanSolid) && fluid.Temperature <= solidTemp) meanSolid = seconds;
            }

            RecordMilestones(0f);
            int sampleSteps = Mathf.RoundToInt(0.1f / Dt);
            for (int step = sampleSteps; step <= WaxHeadReleaseChecks.MaximumWaitSteps && float.IsNaN(fullSolid); step += sampleSteps)
            {
                for (int i = 0; i < sampleSteps; i++) fluid.Step(false, Raised, 0f);
                fluid.ReadThermalSummary();
                RecordMilestones(step * Dt);
            }
            float baseAtEnd = fluid.BaseTemperature;
            static string FormatTime(float seconds) => float.IsNaN(seconds) ? ">60.0s" : $"{seconds:F2}s";
            Debug.Log($"[129 冷却作業時間] {kind}/{fluid.BaseKind} 注ぎ温度={pourTemperature:F0}℃（融点{melt:F0}℃+{pourMargin:F0}℃、固化点{solidTemp:F0}℃） "
                + $"流出={pouredCount}/{WaxBeadMelting.DefaultBatchParticles}粒子 t=0平均={startMean:F2}℃(固化{startSolid}粒子) "
                + $"初固化={FormatTime(firstSolid)} 50%固化={FormatTime(halfSolid)} 全固化={FormatTime(fullSolid)} "
                + $"参考平均(固化+5℃/固化点)={FormatTime(meanPlus5)}/{FormatTime(meanSolid)} "
                + $"台={baseAtStart:F2}→{baseAtEnd:F2}℃");
        }

        private static void ObservePress(WaxFluidSimulation fluid, WaxMeltingStage stage, WaxKind kind)
        {
            float hot = PrepareSpoonPour(fluid, stage, kind);
            float baseBefore = fluid.ReadBaseTemperature();
            Require(baseBefore == WaxThermalModel.DefaultBaseTemperature, "流出前に台の温度が変化しています。");
            // 傾け始めから4秒間。流出群の初固化には飛沫も含め、幅は11-1の主プールだけで測る。
            int sample = Mathf.RoundToInt(0.1f / Dt);
            int pourSteps = Mathf.RoundToInt(4f / Dt);
            var states = new Vector4[fluid.Count];
            Vector4[] previous = Positions(fluid);
            float firstOut = float.NaN, landed = float.NaN, firstSolid = float.NaN;
            float widthX = float.NaN, widthZ = float.NaN, angle = 0f;
            for (int step = 1; step <= pourSteps; step++)
            {
                float time = step * Dt;
                if (angle < 75f)
                {
                    angle = Mathf.Min(75f, 80f * time);
                    fluid.SetSpoonPose(angle, 0f);
                }
                fluid.Step(false, Raised, 0f);
                if (step % sample != 0) continue;
                Vector4[] p = Positions(fluid);
                fluid.ThermalState.GetData(states, 0, 0, states.Length);
                for (int i = 0; i < p.Length; i++)
                {
                    if (p[i].w < 0.5f) continue;
                    if (float.IsNaN(firstOut)) firstOut = time;
                    if (float.IsNaN(landed) && p[i].y <= Radius + 0.001f) landed = time;
                    if (float.IsNaN(firstSolid) && states[i].z > 0.5f) firstSolid = time;
                }
                if (step == pourSteps)
                {
                    var pool = WaxPourShapeChecks.MainPool(p, previous, out _);
                    if (pool.Count > 0)
                    {
                        var bounds = new Bounds(p[pool[0]], Vector3.zero);
                        foreach (int i in pool) bounds.Encapsulate((Vector3)p[i]);
                        widthX = bounds.size.x;
                        widthZ = bounds.size.z;
                        Debug.Log($"[15] {fluid.Kind}/{fluid.BaseKind} 冷却緩和={fluid.FreshPourCooling} λ={fluid.HeatConduction:F1} "
                            + WaxPourShapeChecks.ExposureReport(p, states, pool));
                    }
                }
                previous = p;
            }
            Require(fluid.CapturePouredWax(), "比較用の蝋が流出しません。");
            fluid.Reset();
            float baseAfter = fluid.ReadBaseTemperature();
            Require(baseAfter > baseBefore, "押印への切り替えで台の受熱を確認できません。");
            float atStart = fluid.SolidFraction;
            float initial = fluid.Temperature;
            const float gap = WaxFluidSimulation.RimPressGap;
            float height = Raised;
            int elapsed = pourSteps;
            while (height > gap)
            {
                height = Mathf.MoveTowards(height, gap, WaxFluidDemo.DefaultPressSpeed * Dt);
                fluid.Step(true, height, 0f);
                elapsed++;
                if (float.IsNaN(firstSolid) && elapsed % sample == 0)
                {
                    fluid.ReadThermalSummary();
                    if (fluid.SolidCount > 0) firstSolid = elapsed * Dt;
                }
            }
            fluid.ReadThermalSummary(true);
            float atPress = fluid.SolidFraction;
            float wait = float.NaN;
            float baseAtRelease = float.NaN;
            string release = "";
            int hold = 0;
            while (true)
            {
                if (float.IsNaN(firstSolid) && fluid.SolidCount > 0) firstSolid = (elapsed + hold) * Dt;
                if (float.IsNaN(wait) && fluid.CanReleaseHead)
                {
                    Require(fluid.SolidCount == fluid.Count || (fluid.HeadContactSolidFraction == 1f
                        && (fluid.SolidFraction >= 0.98f || (fluid.ThermalPouredCount > 0
                            && fluid.PouredTemperature <= 40f))), "離型条件を満たす前に離型可能になりました。");
                    wait = hold * Dt;
                    baseAtRelease = fluid.BaseTemperature;
                    release = $"全体 {fluid.SolidFraction:P2}、注いだ蝋の平均 {fluid.PouredTemperature:F1}℃、接触層 {fluid.HeadContactSolidCount}/{fluid.HeadContactCount}";
                }
                if (fluid.SolidCount == fluid.Count) break;
                Require(hold < WaxHeadReleaseChecks.MaximumWaitSteps, "05-3の観測上限120秒で全固化しません。");
                for (int i = 0; i < WaxHeadReleaseChecks.SweepSampleSteps; i++) fluid.Step(true, gap, 0f);
                hold += WaxHeadReleaseChecks.SweepSampleSteps;
                fluid.ReadThermalSummary(true);
            }
            Require(fluid.CanReleaseHead, "全固化後に離型できません。");
            Debug.Log($"[15] {fluid.Kind}/{fluid.BaseKind} 冷却緩和={fluid.FreshPourCooling} λ={fluid.HeatConduction:F1}/秒 "
                + $"仕込み1.5g {hot:F2}℃、傾け始めから流出 {firstOut:F2}秒、着地 {landed:F2}秒、初固化 {firstSolid:F2}秒、"
                + $"台（容量比 {fluid.BaseCapacityRatio:F2}、放熱 {fluid.BaseCooling:F3}/秒）流出前→押し始め→離型可 "
                + $"{baseBefore:F2}→{baseAfter:F2}→{baseAtRelease:F2}℃、"
                + $"4秒で押し始め {fluid.Count}粒子 {initial:F2}℃、主プール幅 X/Z {widthX:F2}/{widthZ:F2}mm、"
                + $"押し始め→押し切り固化率 {atStart:P2}→{atPress:P2}、押し切りから離型可 {wait:F2}秒（{release}）、全固化 {hold * Dt:F2}秒");
        }
    }
}
#endif
