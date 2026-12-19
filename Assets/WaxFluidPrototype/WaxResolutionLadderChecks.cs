#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;
using Debug = UnityEngine.Debug;

namespace Sealingwax.Prototype
{
    // 項目134：解像度の実現性計測（階段表）。計測のみ・パラメータ変更なし。
    public static class WaxResolutionLadderChecks
    {
        private const string Menu = "シーリングワックス/検証/134 解像度フィージビリティ階段";
        private const string Tag = "134";
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float PatternDepthMm = 0.60f; // 雪の結晶ヘッドの柄深さ (mm)
        private const float PourMargin = 10f; // 項目132と同一：融点 + 10℃（Tenacious = 80℃）
        private const float SettleDuration = 1.0f;
        private const float PourDuration = 4.0f;
        private const float TargetGap = WaxFluidSimulation.RimPressGap; // 1.8 mm
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight; // 28.0 mm
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed; // 22.0 mm/s
        private const float RecessDepthThreshold = 0.05f; // mm（項目132 作業2と同一）
        private const int MaxPressSteps = 4 * 120;
        private const int MaxHoldSteps = 120 * 120;
        private const int HoldPollSteps = 6; // 0.05 s
        private const int BubbleSeed = 6202;

        // 軸A（5ビーズ相当）の安全上限：0.375mm (40,000粒) まで実測し、0.25mm (135,000粒) は無理に実行しない。
        private const int AxisAParticleLimit = 50000;

        // 軸B（同一粒子数）の設定：約5,000粒に揃え、暖機後の固定ステップで1ステップ実時間を測る。
        private const int AxisBParticleCount = WaxBeadMelting.DefaultBatchParticles; // 5,000粒
        private const int AxisBWarmupSteps = 24; // 0.2 s
        private const int AxisBTimedSteps = 240; // 2.0 s（落下〜押し切り相当）
        private const int AxisBPressStartStep = 120; // 後半120ステップで降下押印

        // 表示側ボリューム定数（WaxDensityFieldRenderer.DensityPass と同一）
        private const int VolumeWidth = 128;
        private const int VolumeHeight = 96;
        private const int VolumeDepth = 128;
        private const float FixedSamplingSpacingMm = WaxFluidSimulation.Spacing; // 0.75 mm
        private const float FixedVoxelMm = FixedSamplingSpacingMm * 0.5f; // 0.375 mm
        private const float StandardCoverWidthMm = VolumeWidth * FixedVoxelMm; // 48.0 mm
        private const float StandardCoverHeightMm = VolumeHeight * FixedVoxelMm; // 36.0 mm
        private const float PoolReferenceDiameterMm = 32.0f;

        // 性能判定の基準（項目134 ブリーフ）
        private const float FrameBudgetMs = 1000f / 60f; // 16.667 ms
        private const float HalfFrameBudgetMs = 1000f / 30f; // 33.333 ms
        private const float CurrentHeavySceneP95Ms = 21.0f;
        private const int PhysicsStepsPerFrame = 2; // 60fps 時（1/120s 固定ステップ）

        private readonly struct RungSpec
        {
            public readonly string Label;
            public readonly float SpacingMm;
            public readonly WaxParticleResolution? BuiltInResolution;

            public RungSpec(string label, float spacingMm, WaxParticleResolution? builtInResolution)
            {
                Label = label;
                SpacingMm = spacingMm;
                BuiltInResolution = builtInResolution;
            }
        }

        private static readonly RungSpec[] Rungs =
        {
            new RungSpec("0.75mm(Standard)", WaxFluidSimulation.Spacing, WaxParticleResolution.Standard),
            new RungSpec("0.50mm(Fine)", 0.50f, WaxParticleResolution.Fine),
            new RungSpec("0.375mm(実験)", 0.375f, null),
            new RungSpec("0.25mm(実験)", 0.25f, null),
        };

        private readonly struct ReliefSample
        {
            public readonly int FootprintCount;
            public readonly int RecessReachCount;
            public readonly float TopP5;
            public readonly float TopP50;
            public readonly float TopP95;
            public readonly float TopSpread;

            public ReliefSample(int footprintCount, int recessReachCount, float topP5, float topP50, float topP95)
            {
                FootprintCount = footprintCount;
                RecessReachCount = recessReachCount;
                TopP5 = topP5;
                TopP50 = topP50;
                TopP95 = topP95;
                TopSpread = float.IsNaN(topP95) || float.IsNaN(topP5) ? float.NaN : topP95 - topP5;
            }
        }

        private readonly struct AxisAResult
        {
            public readonly bool Executed;
            public readonly string SkipReason;
            public readonly float PressFinalGapMm;
            public readonly float HoldSeconds;
            public readonly bool ReachedReleaseReady;
            public readonly float? FullPressHeadContactSolidFraction;
            public readonly ReliefSample FullPress;
            public readonly ReliefSample PreRelease;
            public readonly ReliefSample PostRelease;

            public AxisAResult(
                bool executed, string skipReason,
                float pressFinalGapMm, float holdSeconds, bool reachedReleaseReady,
                float? fullPressHeadContactSolidFraction,
                ReliefSample fullPress, ReliefSample preRelease, ReliefSample postRelease)
            {
                Executed = executed;
                SkipReason = skipReason;
                PressFinalGapMm = pressFinalGapMm;
                HoldSeconds = holdSeconds;
                ReachedReleaseReady = reachedReleaseReady;
                FullPressHeadContactSolidFraction = fullPressHeadContactSolidFraction;
                FullPress = fullPress;
                PreRelease = preRelease;
                PostRelease = postRelease;
            }

            public static AxisAResult Skipped(string reason)
            {
                var empty = new ReliefSample(0, 0, float.NaN, float.NaN, float.NaN);
                return new AxisAResult(false, reason, float.NaN, float.NaN, false, null, empty, empty, empty);
            }
        }

        private readonly struct AxisBResult
        {
            public readonly bool Executed;
            public readonly int ParticleCount;
            public readonly int StepCount;
            public readonly float MeanStepMs;
            public readonly float P50StepMs;
            public readonly float P95StepMs;
            public readonly float MaxStepMs;

            public AxisBResult(bool executed, int particleCount, int stepCount,
                float meanStepMs, float p50StepMs, float p95StepMs, float maxStepMs)
            {
                Executed = executed;
                ParticleCount = particleCount;
                StepCount = stepCount;
                MeanStepMs = meanStepMs;
                P50StepMs = p50StepMs;
                P95StepMs = p95StepMs;
                MaxStepMs = maxStepMs;
            }
        }

        private readonly struct DisplayVoxelMetrics
        {
            public readonly float LinkedVoxelMm;
            public readonly float LinkedCoverWidthMm;
            public readonly float LinkedDepthVoxels;
            public readonly float FixedVoxelMm;
            public readonly float FixedCoverWidthMm;
            public readonly float FixedDepthVoxels;
            public readonly int PreservedWidth;
            public readonly int PreservedHeight;
            public readonly int PreservedDepth;
            public readonly long PreservedTotalVoxels;
            public readonly float MemoryMultiplier;

            public DisplayVoxelMetrics(
                float linkedVoxelMm, float linkedCoverWidthMm, float linkedDepthVoxels,
                float fixedVoxelMm, float fixedCoverWidthMm, float fixedDepthVoxels,
                int preservedWidth, int preservedHeight, int preservedDepth,
                long preservedTotalVoxels, float memoryMultiplier)
            {
                LinkedVoxelMm = linkedVoxelMm;
                LinkedCoverWidthMm = linkedCoverWidthMm;
                LinkedDepthVoxels = linkedDepthVoxels;
                FixedVoxelMm = fixedVoxelMm;
                FixedCoverWidthMm = fixedCoverWidthMm;
                FixedDepthVoxels = fixedDepthVoxels;
                PreservedWidth = preservedWidth;
                PreservedHeight = preservedHeight;
                PreservedDepth = preservedDepth;
                PreservedTotalVoxels = preservedTotalVoxels;
                MemoryMultiplier = memoryMultiplier;
            }
        }

        private readonly struct RungReport
        {
            public readonly RungSpec Spec;
            public readonly float LayersForPattern;
            public readonly int PortionsPerBead;
            public readonly int FiveBeadParticles;
            public readonly AxisAResult AxisA;
            public readonly AxisBResult AxisB;
            public readonly DisplayVoxelMetrics Display;

            public RungReport(
                RungSpec spec, float layersForPattern, int portionsPerBead, int fiveBeadParticles,
                AxisAResult axisA, AxisBResult axisB, DisplayVoxelMetrics display)
            {
                Spec = spec;
                LayersForPattern = layersForPattern;
                PortionsPerBead = portionsPerBead;
                FiveBeadParticles = fiveBeadParticles;
                AxisA = axisA;
                AxisB = axisB;
                Display = display;
            }
        }

        [MenuItem(Menu)]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, $"[{Tag}] Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            VerifyStandardAndFineInvariants();

            WaxStampHead generatedHead = null;
            try
            {
                WaxStampHead head = WaxStampHead.LoadSnowflake(out generatedHead);
                var reports = new List<RungReport>(Rungs.Length);

                for (int i = 0; i < Rungs.Length; i++)
                {
                    RungSpec spec = Rungs[i];
                    float progressBase = i / (float)Rungs.Length;
                    float progressSpan = 1f / Rungs.Length;

                    int portionsPerBead = WaxFluidSimulation.PortionsPerBeadForSpacing(spec.SpacingMm);
                    int fiveBeadParticles = portionsPerBead * WaxBeadMelting.BeadsPerBatch;
                    float layersForPattern = PatternDepthMm / spec.SpacingMm;
                    DisplayVoxelMetrics display = ComputeDisplayMetrics(spec.SpacingMm);

                    AxisAResult? axisA = RunAxisA(
                        spec, fiveBeadParticles, shader, lit, head,
                        progressBase, progressSpan * 0.65f, i, Rungs.Length);
                    if (!axisA.HasValue) return;

                    AxisBResult? axisB = RunAxisB(
                        spec, shader, head,
                        progressBase + progressSpan * 0.65f, progressSpan * 0.35f, i, Rungs.Length);
                    if (!axisB.HasValue) return;

                    var report = new RungReport(
                        spec, layersForPattern, portionsPerBead, fiveBeadParticles,
                        axisA.Value, axisB.Value, display);
                    reports.Add(report);
                    LogRungDetail(report);
                }

                LogLadderTable(reports);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                WaxStampHead.DestroyGenerated(generatedHead);
            }
        }

        private static void VerifyStandardAndFineInvariants()
        {
            using var std = new WaxFluidSimulation(WaxParticleResolution.Standard);
            Require(!std.FineParticles
                && Mathf.Approximately(std.ParticleSpacing, WaxFluidSimulation.Spacing)
                && Mathf.Approximately(std.CollisionRadius, WaxFluidSimulation.ParticleRadius)
                && Mathf.Approximately(std.NeighborSupport, WaxFluidSimulation.Support)
                && std.PortionsPerBead == WaxBeadMelting.ParticlesPerBead
                && std.BatchParticleCount == WaxBeadMelting.DefaultBatchParticles
                && std.ParticleGrams == WaxBeadMelting.GramsPerParticle,
                $"[{Tag}] Standard 解像度の既定値が変化しています。");

            using var fine = new WaxFluidSimulation(WaxParticleResolution.Fine);
            Require(fine.FineParticles
                && Mathf.Approximately(fine.ParticleSpacing, 0.50f)
                && fine.PortionsPerBead == WaxBeadMelting.FineParticlesPerBead
                && fine.BatchParticleCount == WaxBeadMelting.FineParticlesPerBead * WaxBeadMelting.BeadsPerBatch
                && fine.ParticleGrams == WaxBeadMelting.GramsPerBead / WaxBeadMelting.FineParticlesPerBead,
                $"[{Tag}] Fine 解像度の既定値が変化しています。");
        }

        private static WaxFluidSimulation CreateSimulation(RungSpec spec, int? capacityOverride)
        {
            if (spec.BuiltInResolution.HasValue && !capacityOverride.HasValue)
                return new WaxFluidSimulation(spec.BuiltInResolution.Value);
            return WaxFluidSimulation.CreateForExperimentalSpacing(spec.SpacingMm, capacityOverride);
        }

        private static AxisAResult? RunAxisA(
            RungSpec spec, int fiveBeadParticles,
            ComputeShader shader, Shader lit, WaxStampHead head,
            float progressBase, float progressSpan, int rungIndex, int rungCount)
        {
            if (fiveBeadParticles > AxisAParticleLimit)
            {
                string reason = $"実行不可（必要 {fiveBeadParticles.ToString("N0", CultureInfo.InvariantCulture)} 粒 > 上限 {AxisAParticleLimit.ToString("N0", CultureInfo.InvariantCulture)} 粒）";
                return AxisAResult.Skipped(reason);
            }

            int? capOverride = spec.BuiltInResolution.HasValue ? (int?)null : fiveBeadParticles;
            using var fluid = CreateSimulation(spec, capOverride);
            fluid.Initialize(shader);
            fluid.SetStampMode(WaxStampMode.Product, head);
            using var stage = new WaxMeltingStage(null, lit, fluid);

            const WaxKind kind = WaxKind.Tenacious;
            const WaxBaseKind baseKind = WaxBaseKind.Marble;
            fluid.SetBaseKind(baseKind);
            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            stage.ResetTools();
            fluid.SetBubbleSeed(BubbleSeed);

            float melt = WaxThermalModel.MeltingTemperature(kind);
            float pourTemperature = melt + PourMargin;
            float spoonTemperature = Mathf.Min(fluid.TemperatureLimit, pourTemperature
                + (pourTemperature - WaxThermalModel.AmbientTemperature)
                * (WaxThermalModel.LegacyAirExchange / WaxThermalModel.SpoonExchange));
            fluid.SetSpoonTemperature(spoonTemperature);

            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                Require(stage.Emit(bead, 0, fluid.PortionsPerBead, pourTemperature),
                    $"[{Tag}] {spec.Label} 軸A のビーズ投入に失敗しました（bead={bead}）。");

            int settleSteps = Mathf.RoundToInt(SettleDuration / Dt);
            for (int i = 0; i < settleSteps; i++) fluid.Step(false, RaisedHeight, 0f);

            int pourSteps = Mathf.RoundToInt(PourDuration / Dt);
            float angle = 0f;
            for (int step = 1; step <= pourSteps; step++)
            {
                float elapsed = step * Dt;
                if (angle < 75f)
                {
                    angle = Mathf.Min(75f, 80f * elapsed);
                    fluid.SetSpoonPose(angle, 0f);
                }
                fluid.Step(false, RaisedHeight, 0f);

                if (step % 24 == 0 && !Application.isBatchMode
                    && EditorUtility.DisplayCancelableProgressBar(
                        $"134 解像度フィージビリティ階段 ({spec.Label} {rungIndex + 1}/{rungCount})",
                        $"軸A 注ぎ中 t={F(elapsed, "F1")}s / {F(PourDuration, "F1")}s ({fiveBeadParticles}粒)",
                        progressBase + progressSpan * 0.30f * (step / (float)pourSteps)))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました（{spec.Label} 軸A 注ぎ）。");
                    return null;
                }
            }

            Require(fluid.CapturePouredWax(), $"[{Tag}] {spec.Label} 軸A 注ぎ後の蝋が流出しません。");
            fluid.Reset();

            float collisionRadius = fluid.CollisionRadius;
            float spacing = fluid.ParticleSpacing;
            float height = RaisedHeight;
            int pressStep = 0;
            int stagnantSteps = 0;
            while (pressStep < MaxPressSteps)
            {
                float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                float candidate = Mathf.MoveTowards(height, TargetGap, speed * Dt);
                float nextHeight = fluid.Step(true, candidate, 0f, 0f, false);
                pressStep++;

                bool reachedGap = nextHeight <= TargetGap;
                bool blockedBySolid = nextHeight > candidate + 1e-4f && Mathf.Abs(nextHeight - height) < 1e-4f;
                if (blockedBySolid) stagnantSteps++;
                else stagnantSteps = 0;
                height = nextHeight;

                if (pressStep % 24 == 0 && !Application.isBatchMode
                    && EditorUtility.DisplayCancelableProgressBar(
                        $"134 解像度フィージビリティ階段 ({spec.Label} {rungIndex + 1}/{rungCount})",
                        $"軸A 押印降下中 gap={F(height, "F2")}mm",
                        progressBase + progressSpan * (0.30f + 0.20f * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap)))))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました（{spec.Label} 軸A 押印）。");
                    return null;
                }

                if (reachedGap || stagnantSteps >= 6) break;
            }

            float pressFinalHeight = height;
            fluid.ReadThermalSummary(measureHeadContact: true);
            float? fullPressHeadContactSolidFrac = fluid.HeadContactSolidFraction;
            ReliefSample fullPress = MeasurePhysicalRelief(
                Positions(fluid), head.Heightfield, pressFinalHeight, collisionRadius, spacing);

            int holdSteps = 0;
            while (!fluid.CanReleaseHead && holdSteps < MaxHoldSteps)
            {
                for (int i = 0; i < HoldPollSteps; i++) height = fluid.Step(true, TargetGap, 0f, 0f, false);
                holdSteps += HoldPollSteps;
                fluid.ReadThermalSummary(measureHeadContact: true);

                if (holdSteps % 60 == 0 && !Application.isBatchMode
                    && EditorUtility.DisplayCancelableProgressBar(
                        $"134 解像度フィージビリティ階段 ({spec.Label} {rungIndex + 1}/{rungCount})",
                        $"軸A 冷却保持中 {F(holdSteps * Dt, "F1")}s 固化={F(fluid.SolidFraction * 100f, "F1")}%",
                        progressBase + progressSpan * (0.50f + 0.40f * Mathf.Clamp01(fluid.SolidFraction))))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました（{spec.Label} 軸A 冷却保持）。");
                    return null;
                }
            }

            bool reachedReleaseReady = fluid.CanReleaseHead;
            ReliefSample preRelease = MeasurePhysicalRelief(
                Positions(fluid), head.Heightfield, height, collisionRadius, spacing);

            while (height < RaisedHeight)
            {
                height = Mathf.MoveTowards(height, RaisedHeight, PressSpeed * Dt);
                fluid.Step(height < RaisedHeight, height, 0f, 0f, releasing: true);
            }

            ReliefSample postRelease = MeasurePhysicalRelief(
                Positions(fluid), head.Heightfield, pressFinalHeight, collisionRadius, spacing);

            return new AxisAResult(
                executed: true,
                skipReason: null,
                pressFinalGapMm: pressFinalHeight,
                holdSeconds: holdSteps * Dt,
                reachedReleaseReady: reachedReleaseReady,
                fullPressHeadContactSolidFraction: fullPressHeadContactSolidFrac,
                fullPress: fullPress,
                preRelease: preRelease,
                postRelease: postRelease);
        }

        private static AxisBResult? RunAxisB(
            RungSpec spec, ComputeShader shader, WaxStampHead head,
            float progressBase, float progressSpan, int rungIndex, int rungCount)
        {
            int? capOverride = spec.BuiltInResolution.HasValue ? (int?)null : AxisBParticleCount;
            using var fluid = CreateSimulation(spec, capOverride);
            fluid.Initialize(shader);
            fluid.SetStampMode(WaxStampMode.Product, head);

            const WaxKind kind = WaxKind.Tenacious;
            const WaxBaseKind baseKind = WaxBaseKind.Marble;
            float pourTemperature = WaxThermalModel.MeltingTemperature(kind) + PourMargin;

            fluid.SetBaseKind(baseKind);
            fluid.SetWaxKind(kind);
            fluid.SetBubbleSeed(BubbleSeed);
            fluid.Reset(usePresetAmount: true, requestedParticleCount: AxisBParticleCount);
            fluid.SetAllParticleTemperaturesForDebug(pourTemperature);
            Require(fluid.Count == AxisBParticleCount,
                $"[{Tag}] {spec.Label} 軸B の粒子数が一致しません（期待={AxisBParticleCount}, 実測={fluid.Count}）。");

            var syncBuffer = new Vector4[1];
            float height = RaisedHeight;
            for (int i = 0; i < AxisBWarmupSteps; i++)
                fluid.Step(false, RaisedHeight, 0f, 0f, false);
            fluid.Positions.GetData(syncBuffer, 0, 0, 1);

            var stepTimesMs = new List<float>(AxisBTimedSteps);
            var stopwatch = new Stopwatch();
            double sumMs = 0.0;
            float maxMs = 0f;

            for (int step = 0; step < AxisBTimedSteps; step++)
            {
                bool pressing = step >= AxisBPressStartStep;
                float target = RaisedHeight;
                if (pressing)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                    target = Mathf.MoveTowards(height, TargetGap, speed * Dt);
                }

                stopwatch.Restart();
                height = fluid.Step(pressing, target, 0f, 0f, false);
                // CommitParticles が最後に書き込む Positions を1要素だけ同期読み取りし、GPU 完了まで含めた1ステップ実時間を測る。
                fluid.Positions.GetData(syncBuffer, 0, 0, 1);
                stopwatch.Stop();

                float ms = (float)stopwatch.Elapsed.TotalMilliseconds;
                stepTimesMs.Add(ms);
                sumMs += ms;
                if (ms > maxMs) maxMs = ms;

                if (step % 40 == 0 && !Application.isBatchMode
                    && EditorUtility.DisplayCancelableProgressBar(
                        $"134 解像度フィージビリティ階段 ({spec.Label} {rungIndex + 1}/{rungCount})",
                        $"軸B ステップ時間計測中 {step}/{AxisBTimedSteps} ({AxisBParticleCount}粒)",
                        progressBase + progressSpan * (step / (float)AxisBTimedSteps)))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました（{spec.Label} 軸B）。");
                    return null;
                }
            }

            stepTimesMs.Sort();
            float meanMs = (float)(sumMs / stepTimesMs.Count);
            float p50Ms = PercentileSorted(stepTimesMs, 0.50f);
            float p95Ms = PercentileSorted(stepTimesMs, 0.95f);

            return new AxisBResult(true, fluid.Count, stepTimesMs.Count, meanMs, p50Ms, p95Ms, maxMs);
        }

        private static ReliefSample MeasurePhysicalRelief(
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
            float p5 = tops.Count > 0 ? PercentileSorted(tops, 0.05f) : float.NaN;
            float p50 = tops.Count > 0 ? PercentileSorted(tops, 0.50f) : float.NaN;
            float p95 = tops.Count > 0 ? PercentileSorted(tops, 0.95f) : float.NaN;
            return new ReliefSample(footprintCount, recessReachCount, p5, p50, p95);
        }

        private static DisplayVoxelMetrics ComputeDisplayMetrics(float spacingMm)
        {
            float linkedVoxelMm = spacingMm * 0.5f;
            float linkedCoverMm = VolumeWidth * linkedVoxelMm;
            float linkedDepthVoxels = PatternDepthMm / linkedVoxelMm;
            float fixedDepthVoxels = PatternDepthMm / FixedVoxelMm;

            int preservedW = Mathf.CeilToInt(StandardCoverWidthMm / linkedVoxelMm);
            int preservedH = Mathf.CeilToInt(StandardCoverHeightMm / linkedVoxelMm);
            int preservedD = Mathf.CeilToInt(StandardCoverWidthMm / linkedVoxelMm);
            long preservedTotal = (long)preservedW * preservedH * preservedD;
            long baseTotal = (long)VolumeWidth * VolumeHeight * VolumeDepth;
            float memoryMultiplier = (float)(preservedTotal / (double)baseTotal);

            return new DisplayVoxelMetrics(
                linkedVoxelMm, linkedCoverMm, linkedDepthVoxels,
                FixedVoxelMm, StandardCoverWidthMm, fixedDepthVoxels,
                preservedW, preservedH, preservedD, preservedTotal, memoryMultiplier);
        }

        private static string EvaluateVerdict(RungReport report, float standardAxisBP95Ms)
        {
            if (!report.AxisB.Executed)
                return "NA（軸B未実行）";

            float particleScale = report.FiveBeadParticles / (float)AxisBParticleCount;
            float estStepP95Ms = report.AxisB.P95StepMs * particleScale;
            float estFramePhysP95Ms = estStepP95Ms * PhysicsStepsPerFrame;
            float stdFramePhysP95Ms = standardAxisBP95Ms * PhysicsStepsPerFrame;
            float estTotalP95Ms = CurrentHeavySceneP95Ms + (estFramePhysP95Ms - stdFramePhysP95Ms);
            string coverNote = report.Display.LinkedCoverWidthMm < PoolReferenceDiameterMm
                ? $", 連動幅{F(report.Display.LinkedCoverWidthMm, "F1")}mm<32mm(48mm維持{F(report.Display.MemoryMultiplier, "F1")}倍)"
                : "";

            if (!report.AxisA.Executed)
            {
                return $"回らない（{report.AxisA.SkipReason}, 5ビーズ推定2step={F(estFramePhysP95Ms, "F1")}ms/総p95≈{F(estTotalP95Ms, "F1")}ms{coverNote}）";
            }

            if (estFramePhysP95Ms > FrameBudgetMs || estTotalP95Ms > HalfFrameBudgetMs)
            {
                return $"回らない（5ビーズ推定2step={F(estFramePhysP95Ms, "F1")}ms>16.7ms予算, 総p95≈{F(estTotalP95Ms, "F1")}ms{coverNote}）";
            }

            if (estTotalP95Ms <= FrameBudgetMs)
            {
                return $"今のPCで回る（5ビーズ推定2step={F(estFramePhysP95Ms, "F1")}ms, 総p95≈{F(estTotalP95Ms, "F1")}ms<=16.7ms{coverNote}）";
            }

            return $"重いが回る（現行p95=21ms基準で総p95≈{F(estTotalP95Ms, "F1")}ms, 物理2step={F(estFramePhysP95Ms, "F1")}ms{coverNote}）";
        }

        private static void LogRungDetail(RungReport r)
        {
            var sb = new StringBuilder(1024);
            sb.AppendLine($"[{Tag} 詳細] {r.Spec.Label} 間隔={F(r.Spec.SpacingMm, "F3")}mm 層数={F(r.LayersForPattern, "F2")} "
                + $"1ビーズ={r.PortionsPerBead}粒 5ビーズ={r.FiveBeadParticles}粒");

            if (r.AxisA.Executed)
            {
                sb.AppendLine(
                    $"  軸A(5ビーズ・物理のみ): 実ギャップ={F(r.AxisA.PressFinalGapMm, "F3")}mm 保持={F(r.AxisA.HoldSeconds, "F2")}s "
                    + $"離型可={r.AxisA.ReachedReleaseReady} 押切ヘッド接触固化率={FN(r.AxisA.FullPressHeadContactSolidFraction, "F4")}");
                sb.AppendLine(
                    $"  軸A 凹凸p95-p5: 押し切り={F(r.AxisA.FullPress.TopSpread)}mm(凹部到達={r.AxisA.FullPress.RecessReachCount}/{r.AxisA.FullPress.FootprintCount}) "
                    + $"→ 離型直前={F(r.AxisA.PreRelease.TopSpread)}mm(凹部到達={r.AxisA.PreRelease.RecessReachCount}) "
                    + $"→ 離型直後={F(r.AxisA.PostRelease.TopSpread)}mm(凹部到達={r.AxisA.PostRelease.RecessReachCount}/{r.AxisA.PostRelease.FootprintCount})");
            }
            else
            {
                sb.AppendLine($"  軸A(5ビーズ・物理のみ): {r.AxisA.SkipReason}");
            }

            sb.AppendLine(
                $"  軸B({r.AxisB.ParticleCount}粒×{r.AxisB.StepCount}step): "
                + $"平均={F(r.AxisB.MeanStepMs, "F3")}ms p50={F(r.AxisB.P50StepMs, "F3")}ms "
                + $"p95={F(r.AxisB.P95StepMs, "F3")}ms max={F(r.AxisB.MaxStepMs, "F3")}ms");

            sb.AppendLine(
                $"  表示側(128x96x128): "
                + $"連動[voxel={F(r.Display.LinkedVoxelMm, "F4")}mm, 幅={F(r.Display.LinkedCoverWidthMm, "F1")}mm, 0.60mm={F(r.Display.LinkedDepthVoxels, "F2")}vox] "
                + $"固定[voxel={F(r.Display.FixedVoxelMm, "F3")}mm, 幅={F(r.Display.FixedCoverWidthMm, "F1")}mm, 0.60mm={F(r.Display.FixedDepthVoxels, "F2")}vox] "
                + $"48mm維持={r.Display.PreservedWidth}x{r.Display.PreservedHeight}x{r.Display.PreservedDepth} ({r.Display.PreservedTotalVoxels.ToString("N0", CultureInfo.InvariantCulture)}vox, メモリ{F(r.Display.MemoryMultiplier, "F3")}倍)");

            Debug.Log(sb.ToString());
        }

        private static void LogLadderTable(List<RungReport> reports)
        {
            float standardAxisBP95Ms = reports.Count > 0 && reports[0].AxisB.Executed
                ? reports[0].AxisB.P95StepMs : float.NaN;

            var sb = new StringBuilder(4096);
            sb.AppendLine($"[{Tag} 階段表] 条件: Tenacious/Marble/融点+10℃(80℃)/雪の結晶ヘッド/目標ギャップ{F(TargetGap, "F2")}mm/物理のみ(オーバーレイOFF) "
                + $"GPU={SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}) 予算={F(FrameBudgetMs, "F1")}ms 現行重シーンp95={F(CurrentHeavySceneP95Ms, "F1")}ms");
            sb.AppendLine(
                "間隔(mm) | 層数(0.60/s) | 1ビーズ粒数 | 5ビーズ総粒数 | 軸A 離型後p95-p5(mm) / 凹部到達(粒) | 軸B 1step平均/p95(ms) | ボクセル(連動幅mm / 固定深さvox / 48mm維持倍率) | 判定");

            foreach (RungReport r in reports)
            {
                string axisACell = r.AxisA.Executed
                    ? $"{F(r.AxisA.PostRelease.TopSpread, "F3")}mm / {r.AxisA.PostRelease.RecessReachCount}粒"
                    : r.AxisA.SkipReason;
                string axisBCell = r.AxisB.Executed
                    ? $"{F(r.AxisB.MeanStepMs, "F3")} / {F(r.AxisB.P95StepMs, "F3")}"
                    : "NA / NA";
                string voxelCell =
                    $"{F(r.Display.LinkedCoverWidthMm, "F1")}mm({F(r.Display.LinkedDepthVoxels, "F2")}vox) / "
                    + $"{F(r.Display.FixedDepthVoxels, "F2")}vox / "
                    + $"{F(r.Display.MemoryMultiplier, "F2")}x({r.Display.PreservedWidth}x{r.Display.PreservedHeight}x{r.Display.PreservedDepth})";
                string verdict = EvaluateVerdict(r, standardAxisBP95Ms);

                sb.AppendLine(
                    $"{F(r.Spec.SpacingMm, "F3"),8} | {F(r.LayersForPattern, "F2"),12} | {r.PortionsPerBead,11} | {r.FiveBeadParticles,13} | "
                    + $"{axisACell,-35} | {axisBCell,21} | {voxelCell,-47} | {verdict}");
            }

            Debug.Log(sb.ToString());
        }

        private static float PercentileSorted(List<float> sorted, float q)
        {
            if (sorted.Count == 0) return float.NaN;
            if (sorted.Count == 1) return sorted[0];
            float index = Mathf.Clamp01(q) * (sorted.Count - 1);
            int low = Mathf.FloorToInt(index);
            int high = Mathf.Min(sorted.Count - 1, low + 1);
            return Mathf.Lerp(sorted[low], sorted[high], index - low);
        }

        private static string F(float value, string format = "F3")
            => float.IsNaN(value) || float.IsInfinity(value) ? "NA" : value.ToString(format, CultureInfo.InvariantCulture);

        private static string FN(float? value, string format = "F3")
            => value.HasValue ? F(value.Value, format) : "NA";
    }
}
#endif
