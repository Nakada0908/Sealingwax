#if UNITY_EDITOR
using System;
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

        [MenuItem("シーリングワックス/検証/15 流出後の冷却と粒子間熱伝導")]
        public static void RunHeatTransfer()
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(HeatSolver());
            Require(fluid.FreshPourCooling && fluid.HeatConduction == 0f, "初期設定が時限補正のみではありません。");
            CheckFreshCooling(fluid);
            CheckMountedCooling(fluid);
            // 伝導を切った直後に前回の差分を再利用していないことも確認する。
            foreach (float lambda in new[] { 0f, 0.5f, 1f, 0f })
            {
                CheckConduction(fluid, lambda, true);
                CheckConduction(fluid, lambda, false);
            }
            foreach (float lambda in new[] { 0f, 0.5f, 1f }) ObserveHeaterEdge(fluid, lambda);
            Debug.Log("[15] PASS 流出後の冷却、期限切れ、接触・照射の優先、固液・スプーン内の対称伝導と領域分離。");
        }

        private static void CheckFreshCooling(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            fluid.SetSpoonPose(75f, 0f);
            float x = -WaxFluidSimulation.SpoonRadius;
            Vector4 lip = fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(x, SpoonFloor(x, 0f), 0f));
            Require(fluid.TryAppendParticles(new[] { lip }, 1, temperature: 100f), "縁越え用の粒子を追加できません。");
            fluid.Step(false, Raised, 0f);
            Require(fluid.ReadPouredCount() == 1 && fluid.CapturePouredWax(), "縁を越えた蝋を引き継げません。");
            fluid.Reset();
            float before = ReadTemperature(fluid);
            fluid.Step(true, Raised, 0f);
            float air = MeasuredCoolingRate(before, ReadTemperature(fluid));
            Require(Mathf.Abs(air - 0.11f) <= 0.005f, $"流出直後・飛行中の冷却が不正です（{air:F3}/秒）。");

            foreach (WaxBaseKind tray in Enum.GetValues(typeof(WaxBaseKind)))
            {
                fluid.SetBaseKind(tray);
                PrepareDepositedParticle(fluid, 100f, Radius);
                fluid.Step(false, Raised, 0f); // 初回 E=0 のステップを除外。
                var timer = new[] { new Vector4(0f, 0f, 0f, 1.5f) };
                fluid.ReleaseCheckVelocities.SetData(timer);
                int steps = Mathf.RoundToInt(1.5f / Dt);
                for (int i = 1; i < steps; i++) fluid.Step(true, Raised, 0f);
                before = ReadTemperature(fluid);
                fluid.Step(true, Raised, 0f);
                float atEnd = ReadTemperature(fluid);
                fluid.Step(true, Raised, 0f);
                float fresh = MeasuredCoolingRate(before, atEnd);
                float normal = MeasuredCoolingRate(atEnd, ReadTemperature(fluid));
                Require(Mathf.Abs(fresh - (tray == WaxBaseKind.Marble ? 0.22f : 0.18f)) <= 0.005f
                    && Mathf.Abs(normal - (tray == WaxBaseKind.Marble ? 0.30f : 0.24f)) <= 0.005f,
                    $"流出後1.5秒の境界が不正です（{tray} {fresh:F3}→{normal:F3}/秒）。");
                Debug.Log($"[15] 飛行中 {air:F3}/秒、{tray} 密着の180→181ステップ {fresh:F3}→{normal:F3}/秒");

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
                        "ヘッド接触・片面加熱・薄膜照射中に時限補正が働いています。");
            }
        }

        private static void CheckMountedCooling(WaxFluidSimulation fluid)
        {
            // 通常は取り付け時に速度も消える。タイマーを敢えて注入し、二度押しの除外を分離する。
            PrepareDepositedParticle(fluid, 50f, Radius);
            fluid.ThermalState.SetData(new[] { new Vector4(50f, 1f, 1f, 1f) });
            var cut = fluid.CutPattern(WaxCutPattern.Circle, 0f, fluid.GrooveWidth, Array.Empty<Vector3>());
            Require(fluid.TryMountPart(cut, Raised, Raised), "二度押しの検証粒子を取り付けられません。");
            fluid.ReleaseCheckVelocities.SetData(new[] { new Vector4(0f, 0f, 0f, 1.5f) });
            fluid.Step(true, Raised, 0f);
            float rate = MeasuredCoolingRate(50f, ReadTemperature(fluid));
            Require(Mathf.Abs(rate - fluid.AirCooling) <= 0.005f, "二度押し中に時限補正が働いています。");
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
                Require(fluid.TryAppendParticles(new[] { p[i] }, 1, new[] { 0 }, t[i]), "伝導検証粒子を追加できません。");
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
                float exchanged = room + (thermal[i].x - room) * Mathf.Exp(rate * Dt);
                error += exchanged - t[i];
                Require(Mathf.Abs(exchanged - (t[i] + lambda * Dt * delta)) < 0.001f,
                    $"伝導のGPU値が対称交換式と一致しません（λ={lambda} 粒子{i}）。");
            }
            Require(Mathf.Abs(error) < 0.001f, $"断熱時の温度総和が変化しました（差 {error:F6}℃）。");
            Debug.Log($"[15] λ={lambda:F1}/秒、等温={equal}、外部放熱を除いた温度総和の差 {error:F6}℃");
        }

        private static void ObserveHeaterEdge(WaxFluidSimulation fluid, float lambda)
        {
            // 薄膜照射の境界を挟む2粒。連続した蝋では伝導で非照射側にも熱が逃げる。
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.GlueGun);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetHeatTransfer(true, lambda);
            const float half = 0.5f * WaxFluidSimulation.Spacing;
            var pair = new[] { new Vector4(-half, Radius, 0f, 1f), new Vector4(half, Radius, 0f, 1f) };
            Require(fluid.TryAppendParticles(pair, pair.Length, temperature: WaxThermalModel.AmbientTemperature),
                "薄膜照射の境界を準備できません。");
            var cold = new Vector4(WaxThermalModel.AmbientTemperature, 1f, 1f, 1f);
            var states = new[] { cold, cold };
            fluid.ThermalState.SetData(states);
            Require(fluid.CapturePouredWax(), "境界の2粒を引き継げません。");
            fluid.Reset();
            fluid.SetEmbossHeating(true);
            for (int i = 0; i < Mathf.RoundToInt(1f / Dt); i++) fluid.Step(false, Raised, 0f);
            fluid.ThermalState.GetData(states, 0, 0, states.Length);
            Debug.Log($"[15] GlueGun 大理石・境界1秒 λ={lambda:F1}/秒、非照射/照射 {states[0].x:F2}/{states[1].x:F2}℃、"
                + $"照射側の再流動={states[1].z < 0.5f}（診断のみ）");
            fluid.SetEmbossHeating(false);
        }

        [MenuItem("シーリングワックス/検証/15 注ぎから離型までの比較（大理石）")]
        public static void RunMarbleBalance() => CompareBalance(WaxBaseKind.Marble);

        [MenuItem("シーリングワックス/検証/15 注ぎから離型までの比較（シリコン）")]
        public static void RunSiliconeBalance() => CompareBalance(WaxBaseKind.SiliconeMat);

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
            // 既定の物性を維持し、時限の有無それぞれで λ を比較する。
            try
            {
                foreach (WaxKind kind in kinds)
                foreach (float lambda in new[] { 0f, 0.5f, 1f })
                foreach (bool timed in new[] { false, true })
                {
                    if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                        "15 注ぎから離型までの比較", $"{kind}/{tray} 時限={timed} λ={lambda:F1}/秒", completed / (6f * kinds.Length)))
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
            Debug.Log($"[15] {tray} 6種類×6設定の合流と離型判定を確認。広がり・固化時刻・待ち時間は比較用。");
        }

        private static void ObservePress(WaxFluidSimulation fluid, WaxMeltingStage stage, WaxKind kind)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            stage.ResetTools();
            fluid.SetBubbleSeed(6202);
            float hot = WaxThermalModel.SpoonEquilibrium(fluid.TemperatureLimit);
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);
            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, hot), "比較用の1.5gを準備できません。");
            for (int i = 0; i < Mathf.RoundToInt(1f / Dt); i++) fluid.Step(false, Raised, 0f);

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
                        Debug.Log($"[15] {fluid.Kind}/{fluid.BaseKind} 時限={fluid.FreshPourCooling} λ={fluid.HeatConduction:F1} "
                            + WaxPourShapeChecks.ExposureReport(p, states, pool));
                    }
                }
                previous = p;
            }
            Require(fluid.CapturePouredWax(), "比較用の蝋が流出しません。");
            fluid.Reset();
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
            string release = "";
            int hold = 0;
            while (true)
            {
                if (float.IsNaN(firstSolid) && fluid.SolidCount > 0) firstSolid = (elapsed + hold) * Dt;
                if (float.IsNaN(wait) && fluid.CanReleaseHead)
                {
                    Require(fluid.SolidCount == fluid.Count || (fluid.SolidFraction >= 0.98f
                        && fluid.HeadContactSolidFraction == 1f), "未固化のまま離型可能になりました。");
                    wait = hold * Dt;
                    release = $"全体 {fluid.SolidFraction:P2}、接触層 {fluid.HeadContactSolidCount}/{fluid.HeadContactCount}";
                }
                if (fluid.SolidCount == fluid.Count) break;
                Require(hold < WaxHeadReleaseChecks.MaximumWaitSteps, "05-3の観測上限40秒で全固化しません。");
                for (int i = 0; i < WaxHeadReleaseChecks.SweepSampleSteps; i++) fluid.Step(true, gap, 0f);
                hold += WaxHeadReleaseChecks.SweepSampleSteps;
                fluid.ReadThermalSummary(true);
            }
            Require(fluid.CanReleaseHead, "全固化後に離型できません。");
            Debug.Log($"[15] {fluid.Kind}/{fluid.BaseKind} 時限={fluid.FreshPourCooling} λ={fluid.HeatConduction:F1}/秒 "
                + $"仕込み1.5g {hot:F2}℃、傾け始めから流出 {firstOut:F2}秒、着地 {landed:F2}秒、初固化 {firstSolid:F2}秒、"
                + $"4秒で押し始め {fluid.Count}粒子 {initial:F2}℃、主プール幅 X/Z {widthX:F2}/{widthZ:F2}mm、"
                + $"押し始め→押し切り固化率 {atStart:P2}→{atPress:P2}、押し切りから離型可 {wait:F2}秒（{release}）、全固化 {hold * Dt:F2}秒");
        }
    }
}
#endif
