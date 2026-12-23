#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目136：ヘッド停止の原因計測（計測のみ・停止の振る舞いや物理パラメータは変更しない）。
    // 項目132c と同一条件（Tenacious・大理石・融点+10℃・雪の結晶ヘッド）の4条件を、
    // デモと同じ制限経路（ReadPressStart ＋ PreviewStampHeight ＋ Step の制限）で押印し、
    // 停止高さ・停止内訳・成形判定・凹凸 p95-p5 を計測する。
    public static class WaxHeadStopDiagnosisChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/100番台/136 ヘッド停止の再現計測";
        private const string Tag = "136";
        private const string SupportMenu = "シーリングワックス/検証/過去の検証/100番台/137 面の支持ベース停止の検証";
        private const string SupportTag = "137";
        private const float SupportCaseALiquidTemperature = 95f;
        private const int SupportCaseAStraySolidCount = 8;
        private const float SupportCaseAStraySolidY = 8.0f;
        private const float SupportCaseBToleranceMm = 0.2f;
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float SampleInterval = 0.1f;
        private const float PourDuration = 4.0f;
        private const float FullPourMaxDuration = 20.0f;
        private const float FullPourStagnantSeconds = 1.0f;
        private const int FullPourTargetCount = 4950;
        private const float PourMargin = 10f; // 融点 + 10℃（Tenacious = 80℃）
        private const float TargetGap = WaxFluidSimulation.RimPressGap; // 1.8 mm
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight; // 28.0 mm
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed; // 22.0 mm/s
        private const float RecessDepthThreshold = 0.05f; // mm（項目132 作業2と同一）
        private const int MaxPressSteps = 4 * 120;
        private const int StopStagnantSteps = 6;

        private readonly struct ScenarioSpec
        {
            public readonly string Name;
            public readonly bool FullPour;
            public readonly float WaitSeconds;

            public ScenarioSpec(string name, bool fullPour, float waitSeconds)
            {
                Name = name;
                FullPour = fullPour;
                WaitSeconds = waitSeconds;
            }
        }

        private readonly struct ReliefMetrics
        {
            public readonly int FootprintParticleCount;
            public readonly int RecessReachCount;
            public readonly float? TopP5;
            public readonly float? TopP50;
            public readonly float? TopP95;
            public readonly float? TopSpread;

            public ReliefMetrics(
                int footprintParticleCount,
                int recessReachCount,
                float? topP5,
                float? topP50,
                float? topP95)
            {
                FootprintParticleCount = footprintParticleCount;
                RecessReachCount = recessReachCount;
                TopP5 = topP5;
                TopP50 = topP50;
                TopP95 = topP95;
                TopSpread = topP95.HasValue && topP5.HasValue ? topP95.Value - topP5.Value : (float?)null;
            }
        }

        private readonly struct ScenarioResult
        {
            public readonly ScenarioSpec Spec;
            public readonly float PourEndTime;
            public readonly float PressStartPreviewLimit;
            public readonly bool ReachedTarget;
            public readonly float FinalHeight;
            public readonly float? FirstStopTime;
            public readonly WaxFluidSimulation.HeadStopBreakdown Breakdown;
            public readonly WaxPatternFormingOutcome FormingOutcome;
            public readonly string FormingDetail;
            public readonly ReliefMetrics Relief;

            public ScenarioResult(
                ScenarioSpec spec,
                float pourEndTime,
                float pressStartPreviewLimit,
                bool reachedTarget,
                float finalHeight,
                float? firstStopTime,
                WaxFluidSimulation.HeadStopBreakdown breakdown,
                WaxPatternFormingOutcome formingOutcome,
                string formingDetail,
                ReliefMetrics relief)
            {
                Spec = spec;
                PourEndTime = pourEndTime;
                PressStartPreviewLimit = pressStartPreviewLimit;
                ReachedTarget = reachedTarget;
                FinalHeight = finalHeight;
                FirstStopTime = firstStopTime;
                Breakdown = breakdown;
                FormingOutcome = formingOutcome;
                FormingDetail = formingDetail;
                Relief = relief;
            }
        }

        private static readonly ScenarioSpec[] Scenarios =
        {
            new ScenarioSpec("standard", fullPour: false, waitSeconds: 0f),
            new ScenarioSpec("full", fullPour: true, waitSeconds: 0f),
            new ScenarioSpec("wait5", fullPour: false, waitSeconds: 5f),
            new ScenarioSpec("fullwait", fullPour: true, waitSeconds: 5f),
        };

        [MenuItem(Menu)]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, $"[{Tag}] Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            WaxStampHead generatedHead = null;
            try
            {
                var head = WaxStampHead.LoadSnowflake(out generatedHead);
                using var fluid = new WaxFluidSimulation();
                fluid.Initialize(shader);
                fluid.SetStampMode(WaxStampMode.Product, head);
                using var stage = new WaxMeltingStage(null, lit, fluid);

                var results = new List<ScenarioResult>(Scenarios.Length);
                for (int i = 0; i < Scenarios.Length; i++)
                {
                    ScenarioResult? result = RunScenario(fluid, stage, head, Scenarios[i], i, Scenarios.Length);
                    if (!result.HasValue) return;
                    results.Add(result.Value);
                }

                LogComparisonSummary(results);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                WaxStampHead.DestroyGenerated(generatedHead);
            }
        }

        [MenuItem(SupportMenu)]
        public static void RunSupportChecks()
        {
            Require(SystemInfo.supportsComputeShaders, $"[{SupportTag}] Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, $"[{SupportTag}] 流体ソルバーが見つかりません。");

            WaxStampHead generatedHead = null;
            try
            {
                var head = WaxStampHead.LoadSnowflake(out generatedHead);
                var cases = new[]
                {
                    (Resolution: WaxParticleResolution.Standard, Label: "Standard(0.75mm)", ExpectedK: 36),
                    (Resolution: WaxParticleResolution.Fine, Label: "Fine(0.50mm)", ExpectedK: 80),
                };

                foreach (var entry in cases)
                {
                    using var fluid = new WaxFluidSimulation(entry.Resolution);
                    fluid.Initialize(shader);
                    fluid.SetStampMode(WaxStampMode.Product, head);
                    Require(fluid.SolidStampMinSupport == entry.ExpectedK,
                        $"[{SupportTag}] {entry.Label} の支持数 K が想定と異なります: {fluid.SolidStampMinSupport} != {entry.ExpectedK}");

                    RunSupportCaseA(fluid, head, entry.Label);
                    RunSupportCaseB(fluid, head, entry.Label);
                }

                Debug.Log($"[{SupportTag}] 合格：Standard(K=36)・Fine(K=80) の両解像度で CaseA（浮遊固化粒を無視し 1.8mm 到達）と CaseB（固化面付近で停止・従来方式差 0.2mm 以内）を確認。");
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generatedHead);
            }
        }

        private static void RunSupportCaseA(WaxFluidSimulation fluid, WaxStampHead head, string resolutionLabel)
        {
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetWaxKind(WaxKind.Tenacious);
            fluid.Reset(usePresetAmount: true);
            fluid.SetAllParticleTemperaturesForDebug(SupportCaseALiquidTemperature);

            Require(fluid.Count > SupportCaseAStraySolidCount,
                $"[{SupportTag} CaseA/{resolutionLabel}] 粒子数が不足しています: {fluid.Count}");

            // 液体プールの上（footprint 内）に固化粒を数個だけ配置する（従来方式なら高位置で止まる配置）。
            var strayPositions = new Vector4[SupportCaseAStraySolidCount];
            var strayThermal = new Vector4[SupportCaseAStraySolidCount];
            for (int i = 0; i < SupportCaseAStraySolidCount; i++)
            {
                float angle = i * (2f * Mathf.PI / SupportCaseAStraySolidCount);
                float radius = i == 0 ? 0f : 3.0f;
                strayPositions[i] = new Vector4(
                    Mathf.Cos(angle) * radius,
                    SupportCaseAStraySolidY,
                    Mathf.Sin(angle) * radius,
                    1f);
                strayThermal[i] = new Vector4(WaxThermalModel.AmbientTemperature, 1f, 1f, 0f);
            }
            int strayStart = fluid.Count - SupportCaseAStraySolidCount;
            fluid.Positions.SetData(strayPositions, 0, strayStart, SupportCaseAStraySolidCount);
            fluid.ThermalState.SetData(strayThermal, 0, strayStart, SupportCaseAStraySolidCount);

            float legacyMaxLimit = ComputeLegacyMaxLimit(fluid, head.Heightfield);
            Require(legacyMaxLimit > TargetGap + 1.0f,
                $"[{SupportTag} CaseA/{resolutionLabel}] 従来方式で止まる配置になっていません: legacyMaxLimit={F(legacyMaxLimit)}mm");

            fluid.ReadPressStart(0f, 0f);
            float pressStartPreviewLimit = fluid.PreviewStampHeight(TargetGap, 0f, 0f);
            RunSupportPressLoop(fluid, out bool reachedTarget, out float finalHeight, out WaxFluidSimulation.HeadStopBreakdown breakdown);

            Require(pressStartPreviewLimit <= TargetGap + 1e-4f,
                $"[{SupportTag} CaseA/{resolutionLabel}] 浮遊固化粒で押印開始 PreviewLimit が制限されました: {F(pressStartPreviewLimit)}mm");
            Require(reachedTarget && finalHeight <= TargetGap + 1e-4f,
                $"[{SupportTag} CaseA/{resolutionLabel}] 目標 {F(TargetGap, "F2")}mm に到達しませんでした: finalHeight={F(finalHeight)}mm");

            var sb = new StringBuilder(512);
            sb.AppendLine(
                $"[{SupportTag} CaseA/{resolutionLabel}] PASS K={fluid.SolidStampMinSupport} "
                + $"straySolid={SupportCaseAStraySolidCount} legacyMaxLimit={F(legacyMaxLimit)}mm "
                + $"pressStartPreviewLimit={F(pressStartPreviewLimit)}mm finalHeight={F(finalHeight)}mm "
                + $"target={F(TargetGap, "F2")}mm reachedTarget={reachedTarget}");
            sb.AppendLine(breakdown.FormatLine($"[{Tag} ヘッド停止の内訳/{SupportTag}-CaseA-{resolutionLabel}]"));
            Debug.Log(sb.ToString());
        }

        private static void RunSupportCaseB(WaxFluidSimulation fluid, WaxStampHead head, string resolutionLabel)
        {
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetWaxKind(WaxKind.Tenacious);
            fluid.ResetSolidificationTrial();

            Require(fluid.SolidCount == fluid.Count && fluid.Count >= fluid.SolidStampMinSupport,
                $"[{SupportTag} CaseB/{resolutionLabel}] 固化層の初期状態が不正です: solid={fluid.SolidCount}/{fluid.Count} K={fluid.SolidStampMinSupport}");

            float legacyMaxLimit = ComputeLegacyMaxLimit(fluid, head.Heightfield);
            Require(legacyMaxLimit > TargetGap + 0.5f,
                $"[{SupportTag} CaseB/{resolutionLabel}] 固化層が目標高さより低すぎます: legacyMaxLimit={F(legacyMaxLimit)}mm");

            fluid.ReadPressStart(0f, 0f);
            float pressStartPreviewLimit = fluid.PreviewStampHeight(TargetGap, 0f, 0f);
            RunSupportPressLoop(fluid, out bool reachedTarget, out float finalHeight, out WaxFluidSimulation.HeadStopBreakdown breakdown);

            float diffFromLegacy = finalHeight - legacyMaxLimit;
            string diffText = (diffFromLegacy >= 0f ? "+" : "") + F(diffFromLegacy) + "mm";

            Require(!reachedTarget && breakdown.BlockedBySolid,
                $"[{SupportTag} CaseB/{resolutionLabel}] 固化層でヘッドが停止しませんでした: finalHeight={F(finalHeight)}mm");
            Require(Mathf.Abs(diffFromLegacy) <= SupportCaseBToleranceMm,
                $"[{SupportTag} CaseB/{resolutionLabel}] 停止高さが従来方式から {F(SupportCaseBToleranceMm, "F2")}mm 以上ずれました: "
                + $"finalHeight={F(finalHeight)}mm legacyMaxLimit={F(legacyMaxLimit)}mm diff={diffText}");

            var sb = new StringBuilder(512);
            sb.AppendLine(
                $"[{SupportTag} CaseB/{resolutionLabel}] PASS K={fluid.SolidStampMinSupport} "
                + $"solidCount={fluid.SolidCount} legacyMaxLimit={F(legacyMaxLimit)}mm "
                + $"pressStartPreviewLimit={F(pressStartPreviewLimit)}mm finalHeight={F(finalHeight)}mm "
                + $"diffFromLegacy={diffText} blockedBySolid={breakdown.BlockedBySolid}");
            sb.AppendLine(breakdown.FormatLine($"[{Tag} ヘッド停止の内訳/{SupportTag}-CaseB-{resolutionLabel}]"));
            Debug.Log(sb.ToString());
        }

        private static void RunSupportPressLoop(
            WaxFluidSimulation fluid,
            out bool reachedTarget,
            out float finalHeight,
            out WaxFluidSimulation.HeadStopBreakdown breakdown)
        {
            float height = RaisedHeight;
            bool blockedBySolid = false;
            reachedTarget = false;
            WaxFluidSimulation.HeadStopBreakdown? stopBreakdown = null;
            int stagnantSteps = 0;
            float lastCandidate = RaisedHeight;

            for (int pressStep = 1; pressStep <= MaxPressSteps; pressStep++)
            {
                float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                float candidate = Mathf.MoveTowards(height, TargetGap, speed * Dt);
                candidate = Mathf.Max(candidate, TargetGap);
                lastCandidate = candidate;

                float nextHeight = fluid.Step(true, candidate, 0f, 0f, false);
                bool stopped = nextHeight > candidate;

                if (stopped && !blockedBySolid && !stopBreakdown.HasValue)
                {
                    stopBreakdown = fluid.CaptureHeadStopBreakdown(
                        candidate, nextHeight, TargetGap, 0f, 0f, blockedBySolid: true);
                }
                blockedBySolid = stopped;

                if (!stopped && nextHeight <= TargetGap)
                {
                    height = nextHeight;
                    reachedTarget = true;
                    break;
                }

                if (stopped && Mathf.Abs(nextHeight - height) < 1e-4f)
                    stagnantSteps++;
                else
                    stagnantSteps = 0;

                height = nextHeight;
                if (stagnantSteps >= StopStagnantSteps) break;
            }

            finalHeight = height;
            if (!reachedTarget && stopBreakdown.HasValue && Mathf.Abs(stopBreakdown.Value.StampHeight - height) <= 1e-4f)
            {
                breakdown = stopBreakdown.Value;
            }
            else
            {
                breakdown = fluid.CaptureHeadStopBreakdown(
                    lastCandidate, height, TargetGap, 0f, 0f, blockedBySolid);
            }
        }

        private static float ComputeLegacyMaxLimit(WaxFluidSimulation fluid, Texture2D heightfield)
        {
            if (fluid.Count == 0) return 0f;
            Vector4[] positions = Positions(fluid);
            var thermal = new Vector4[fluid.Count];
            fluid.ThermalState.GetData(thermal, 0, 0, fluid.Count);

            float radius = fluid.CollisionRadius;
            float limit = WaxFluidSimulation.StampRadius + radius;
            float limitSq = limit * limit;
            int startIndex = Mathf.Clamp(fluid.MountedPartCount, 0, fluid.Count);
            float maxLimit = 0f;

            for (int i = startIndex; i < fluid.Count; i++)
            {
                if (thermal[i].z <= 0.5f) continue;
                Vector4 p = positions[i];
                if (p.x * p.x + p.z * p.z >= limitSq) continue;
                float recess = WaxStampHeightfield.Sample(heightfield, new Vector2(p.x, p.z));
                float zoneOffset = Mathf.Min(recess + WaxFluidSimulation.SolidStampZoneDepth, WaxFluidSimulation.StampThickness);
                float particleLimit = p.y + radius - zoneOffset;
                if (particleLimit > maxLimit) maxLimit = particleLimit;
            }

            return maxLimit;
        }

        private static ScenarioResult? RunScenario(
            WaxFluidSimulation fluid, WaxMeltingStage stage, WaxStampHead head,
            ScenarioSpec spec, int scenarioIndex, int scenarioCount)
        {
            const WaxKind kind = WaxKind.Tenacious;
            const WaxBaseKind baseKind = WaxBaseKind.Marble;
            float progressBase = scenarioIndex / (float)scenarioCount;
            float progressSpan = 1f / scenarioCount;

            fluid.SetBaseKind(baseKind);
            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            stage.ResetTools();
            fluid.SetBubbleSeed(6202);

            float melt = WaxThermalModel.MeltingTemperature(kind);
            float pourTemperature = melt + PourMargin;
            float spoonTemperature = Mathf.Min(fluid.TemperatureLimit, pourTemperature
                + (pourTemperature - WaxThermalModel.AmbientTemperature)
                * (WaxThermalModel.LegacyAirExchange / WaxThermalModel.SpoonExchange));
            fluid.SetSpoonTemperature(spoonTemperature);

            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, pourTemperature),
                    $"[{Tag} {spec.Name}] 計測用のビーズを準備できません。");

            int settleSteps = Mathf.RoundToInt(1f / Dt);
            for (int i = 0; i < settleSteps; i++) fluid.Step(false, RaisedHeight, 0f);

            int sampleSteps = Mathf.RoundToInt(SampleInterval / Dt);
            float maxPourDuration = spec.FullPour ? FullPourMaxDuration : PourDuration;
            int maxPourSteps = Mathf.RoundToInt(maxPourDuration / Dt);

            Vector4[] previous = Positions(fluid);
            WaxPourShapeChecks.MainPool(previous, previous, out int bestPouredCount);
            float lastIncreaseTime = 0f;
            float angle = 0f;
            int pourStepCount = 0;

            for (int step = 1; step <= maxPourSteps; step++)
            {
                float elapsed = step * Dt;
                if (angle < 75f)
                {
                    angle = Mathf.Min(75f, 80f * elapsed);
                    fluid.SetSpoonPose(angle, 0f);
                }
                fluid.Step(false, RaisedHeight, 0f);
                pourStepCount = step;

                if (step % sampleSteps != 0 && step != maxPourSteps) continue;
                if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                    $"136 ヘッド停止の再現計測 ({spec.Name} {scenarioIndex + 1}/{scenarioCount})",
                    $"注ぎ中 t={elapsed:F1}s / {maxPourDuration:F1}s",
                    progressBase + progressSpan * 0.45f * (step / (float)maxPourSteps)))
                {
                    Debug.Log($"[{Tag} {spec.Name}] 計測を中断しました（注ぎ t={elapsed:F2}s）。");
                    return null;
                }

                if (spec.FullPour)
                {
                    Vector4[] positions = Positions(fluid);
                    WaxPourShapeChecks.MainPool(positions, previous, out int pouredCount);
                    previous = positions;
                    if (pouredCount > bestPouredCount)
                    {
                        bestPouredCount = pouredCount;
                        lastIncreaseTime = elapsed;
                    }
                    bool reachedTargetCount = pouredCount >= FullPourTargetCount;
                    bool stagnant = bestPouredCount > 0 && elapsed - lastIncreaseTime >= FullPourStagnantSeconds - 1e-4f;
                    if (reachedTargetCount || stagnant) break;
                }
            }

            float pourEndTime = pourStepCount * Dt;

            Require(fluid.CapturePouredWax(), $"[{Tag} {spec.Name}] 注ぎ後の蝋が流出しません。");
            fluid.Reset();

            int waitSteps = Mathf.RoundToInt(spec.WaitSeconds / Dt);
            for (int step = 1; step <= waitSteps; step++)
            {
                fluid.Step(false, RaisedHeight, 0f, 0f, false);
                if (step % sampleSteps != 0 && step != waitSteps) continue;
                if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                    $"136 ヘッド停止の再現計測 ({spec.Name} {scenarioIndex + 1}/{scenarioCount})",
                    $"プレス前待ち {step * Dt:F1}s / {spec.WaitSeconds:F1}s",
                    progressBase + progressSpan * (0.45f + 0.20f * (step / (float)waitSteps))))
                {
                    Debug.Log($"[{Tag} {spec.Name}] 計測を中断しました（待ち {step * Dt:F2}s）。");
                    return null;
                }
            }

            float pressStartTime = pourEndTime + waitSteps * Dt;

            // デモの TogglePress() と同じく ReadPressStart → PreviewStampHeight ＋ Step の制限経路で押印する。
            fluid.ReadPressStart(0f, 0f);
            float pressStartPreviewLimit = fluid.PreviewStampHeight(TargetGap, 0f, 0f);

            float height = RaisedHeight;
            bool blockedBySolid = false;
            bool reachedTarget = false;
            WaxFluidSimulation.HeadStopBreakdown? stopBreakdown = null;
            float? firstStopTime = null;
            int stagnantSteps = 0;
            float lastCandidate = RaisedHeight;

            for (int pressStep = 1; pressStep <= MaxPressSteps; pressStep++)
            {
                float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                float candidate = Mathf.MoveTowards(height, TargetGap, speed * Dt);
                candidate = Mathf.Max(candidate, TargetGap);
                lastCandidate = candidate;

                float nextHeight = fluid.Step(true, candidate, 0f, 0f, false);
                bool stopped = nextHeight > candidate;
                float elapsed = pressStartTime + pressStep * Dt;

                if (stopped && !blockedBySolid && !stopBreakdown.HasValue)
                {
                    stopBreakdown = fluid.CaptureHeadStopBreakdown(
                        candidate, nextHeight, TargetGap, 0f, 0f, blockedBySolid: true);
                    firstStopTime = elapsed;
                }
                blockedBySolid = stopped;

                if (!stopped && nextHeight <= TargetGap)
                {
                    height = nextHeight;
                    reachedTarget = true;
                    break;
                }

                if (stopped && Mathf.Abs(nextHeight - height) < 1e-4f)
                    stagnantSteps++;
                else
                    stagnantSteps = 0;

                height = nextHeight;

                if (pressStep % sampleSteps == 0 && !Application.isBatchMode
                    && EditorUtility.DisplayCancelableProgressBar(
                        $"136 ヘッド停止の再現計測 ({spec.Name} {scenarioIndex + 1}/{scenarioCount})",
                        $"押印中 gap={height:F3}mm",
                        progressBase + progressSpan * (0.65f + 0.35f * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap)))))
                {
                    Debug.Log($"[{Tag} {spec.Name}] 計測を中断しました（押印 gap={height:F3}mm）。");
                    return null;
                }

                if (stagnantSteps >= StopStagnantSteps) break;
            }

            WaxFluidSimulation.HeadStopBreakdown breakdown;
            if (!reachedTarget && stopBreakdown.HasValue && Mathf.Abs(stopBreakdown.Value.StampHeight - height) <= 1e-4f)
            {
                breakdown = stopBreakdown.Value;
            }
            else
            {
                breakdown = fluid.CaptureHeadStopBreakdown(
                    lastCandidate, height, TargetGap, 0f, 0f, blockedBySolid);
            }

            fluid.EvaluateProductForming(TargetGap);
            Vector4[] finalPositions = Positions(fluid);
            ReliefMetrics relief = MeasureRelief(
                finalPositions, head.Heightfield, height, fluid.CollisionRadius, fluid.ParticleSpacing);

            var result = new ScenarioResult(
                spec,
                pourEndTime,
                pressStartPreviewLimit,
                reachedTarget,
                height,
                firstStopTime,
                breakdown,
                fluid.PatternFormingOutcome,
                fluid.PatternFormingResult.HasValue ? fluid.PatternFormingResult.Value.ToString() : "NA",
                relief);

            LogScenarioResult(result);
            return result;
        }

        private static ReliefMetrics MeasureRelief(
            Vector4[] positions, Texture2D heightfield, float referenceGapMm,
            float collisionRadius, float spacing)
        {
            float stampRadiusSq = WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;
            int footprintCount = 0;
            int recessReachCount = 0;
            var footprintColumns = new Dictionary<Vector2Int, float>();

            for (int i = 0; i < positions.Length; i++)
            {
                Vector4 p = positions[i];
                float rSq = p.x * p.x + p.z * p.z;
                if (rSq >= stampRadiusSq) continue;

                footprintCount++;
                float top = p.y + collisionRadius;

                var cell = new Vector2Int(Mathf.FloorToInt(p.x / spacing), Mathf.FloorToInt(p.z / spacing));
                if (!footprintColumns.TryGetValue(cell, out float existing) || top > existing)
                    footprintColumns[cell] = top;

                float depth = WaxStampHeightfield.Sample(heightfield, new Vector2(p.x, p.z));
                if (depth > RecessDepthThreshold && top > referenceGapMm)
                    recessReachCount++;
            }

            var tops = new List<float>(footprintColumns.Values);
            tops.Sort();
            float? p5 = tops.Count > 0 ? PercentileSorted(tops, 0.05f) : (float?)null;
            float? p50 = tops.Count > 0 ? PercentileSorted(tops, 0.50f) : (float?)null;
            float? p95 = tops.Count > 0 ? PercentileSorted(tops, 0.95f) : (float?)null;

            return new ReliefMetrics(footprintCount, recessReachCount, p5, p50, p95);
        }

        private static float PercentileSorted(List<float> sorted, float q)
        {
            if (sorted.Count == 1) return sorted[0];
            float index = Mathf.Clamp01(q) * (sorted.Count - 1);
            int low = Mathf.FloorToInt(index);
            int high = Mathf.Min(sorted.Count - 1, low + 1);
            return Mathf.Lerp(sorted[low], sorted[high], index - low);
        }

        private static string F(float value, string format = "F4")
            => float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string FN(float? value, string format = "F4")
            => value.HasValue && float.IsFinite(value.Value)
                ? value.Value.ToString(format, CultureInfo.InvariantCulture)
                : "NA";

        private static void LogScenarioResult(ScenarioResult r)
        {
            float diff = r.FinalHeight - TargetGap;
            string statusText = r.ReachedTarget ? "到達" : "停止";
            string stopTimeText = r.FirstStopTime.HasValue
                ? F(r.FirstStopTime.Value, "F3") + "s"
                : "NA";
            string diffText = (diff >= 0f ? "+" : "") + F(diff, "F4") + "mm";

            var sb = new StringBuilder(1024);
            sb.AppendLine(
                $"[{Tag} {r.Spec.Name}] 結果={statusText} 最終高さ={F(r.FinalHeight, "F4")}mm "
                + $"(目標{F(TargetGap, "F2")}mmとの差={diffText}) "
                + $"注ぎ={F(r.PourEndTime, "F2")}s 待ち={F(r.Spec.WaitSeconds, "F1")}s "
                + $"押印開始PreviewLimit={F(r.PressStartPreviewLimit, "F4")}mm 停止確定時刻={stopTimeText}");
            sb.AppendLine(r.Breakdown.FormatLine($"[{Tag} ヘッド停止の内訳/{r.Spec.Name}]"));
            sb.AppendLine(
                $"[{Tag} 成形・凹凸/{r.Spec.Name}] 成形判定={r.FormingOutcome} ({r.FormingDetail}) "
                + $"凹凸p95-p5={FN(r.Relief.TopSpread, "F3")}mm "
                + $"(p5={FN(r.Relief.TopP5, "F3")}mm, p50={FN(r.Relief.TopP50, "F3")}mm, p95={FN(r.Relief.TopP95, "F3")}mm) "
                + $"footprint={r.Relief.FootprintParticleCount} 凹部到達={r.Relief.RecessReachCount}");
            Debug.Log(sb.ToString());
        }

        private static void LogComparisonSummary(List<ScenarioResult> results)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("[136 比較要約] 条件×停止高さ×最高固化トップ×成形可否（Tenacious・大理石・融点+10℃・雪の結晶・デモ制限経路）:");
            sb.AppendLine(
                "variant  | status | stop_height(mm) | diff_1.8(mm) | max_solid_top(mm) | max_solid_r(mm) | "
                + "solid_n | liquid_n | mean_temp(C) | head_contact_solid | spread_p95_p5(mm) | forming");

            foreach (ScenarioResult r in results)
            {
                string status = r.ReachedTarget ? "到達" : "停止";
                float diff = r.FinalHeight - TargetGap;
                string diffText = (diff >= 0f ? "+" : "") + F(diff, "F4");
                WaxFluidSimulation.HeadStopBreakdown b = r.Breakdown;
                sb.AppendLine(
                    $"{r.Spec.Name,-8} | {status,-4} | {F(r.FinalHeight, "F4"),15} | {diffText,12} | "
                    + $"{FN(b.MaxSolidTop, "F4"),17} | {FN(b.MaxSolidRadius, "F3"),15} | "
                    + $"{b.FootprintSolidCount,7} | {b.FootprintLiquidCount,8} | "
                    + $"{FN(b.FootprintMeanTemperature, "F2"),12} | {FN(b.HeadContactSolidFraction, "F4"),18} | "
                    + $"{FN(r.Relief.TopSpread, "F3"),17} | {r.FormingOutcome}");
            }

            Debug.Log(sb.ToString());
        }
    }
}
#endif
