#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;
using Debug = UnityEngine.Debug;

namespace Sealingwax.Prototype
{
    // 項目166／169：注ぎ→押印の冷却と成形の計測（計測のみ・挙動変更なし）。
    // 標準条件（5粒、Fine 0.50mm、Tenacious、Marble、ろうそく炉 100℃、注ぎ走査 OFF、壁 OFF）で
    // 溶かして注いだ直後を捕捉し、待ち時間 {0, 3, 6, 10, 15, 20, 30} 秒の7条件で押印（目標 gap 1.1mm）を実行して
    // 注ぎ完了直後／押印開始直前の温度・上層温度・固化割合、成形結果、押印 step 数、目標 gap 到達可否と実 gap、
    // および成形が崩れ始める待ち時間のまとめを記録する。
    // ソルバ・熱定数・デモ・既定値は一切変更しない。新規 UAV なし。
    public static class WaxPourPressCoolingChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/計測（143〜172）/注ぎ→押印の冷却と成形計測（166）";
        private const string Tag = "166";
        private const string ProgressTitle = "166 注ぎ→押印の冷却と成形計測";

        private const double TickBudgetMs = 50.0;
        private const int MaxAsyncStepsPerTick = 8;

        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float PourDuration = 4.0f;
        private const float MaxSpoonTiltDegrees = 75f;
        private const float SpoonTiltDegreesPerSecond = 80f;
        private const int MaxMeltSteps = 3000; // 安全上限（25.0s）
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight;
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed;
        private const float TargetGap = 1.1f; // WaxFluidDemo 現行既定 LoweredStampHeights[3] = 1.1mm
        private const int MaxPressSteps = 4 * 120;
        private const int StopStagnantSteps = 6;
        private const float RecessDepthThreshold = 0.05f;
        private const int BubbleSeed = 6202;

        // 描画深度計測用カメラ設定（WaxPatternFormingChecks と同一）
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 18f;
        private const int RenderTargetSize = 1024;

        private static readonly float[] WaitSecondsList = { 0f, 3f, 6f, 10f, 15f, 20f, 30f };

        // まとめ行での成形崩れ判定基準（wait=0s 基準からの有意な低下を検出する目安）
        private const double CoverageDropThreshold = 0.05; // 被覆率 -5.0pt 以上
        private const double DepthDropRatioThreshold = 0.10; // 深さ（0s 比）-10.0% 以上
        private const double BranchContinuityDropThreshold = 0.05; // 枝中心線連続率 -5.0pt 以上

        private static IEnumerator<object> activeRun;

        private readonly struct ThermalStats
        {
            public readonly int Count;
            public readonly double MeanTempC;
            public readonly double SolidFraction;

            public ThermalStats(int count, double meanTempC, double solidFraction)
            {
                Count = count;
                MeanTempC = meanTempC;
                SolidFraction = solidFraction;
            }

            public static ThermalStats Empty => new(0, double.NaN, double.NaN);
        }

        private readonly struct PoolThermalSnapshot
        {
            public readonly int ParticleCount;
            public readonly float BaseTempC;
            public readonly ThermalStats Pool;
            public readonly ThermalStats UpperLayer;
            public readonly ThermalStats ExposedSurface;
            public readonly ThermalStats BottomLayer;
            public readonly ThermalStats Footprint;

            public PoolThermalSnapshot(
                int particleCount,
                float baseTempC,
                ThermalStats pool,
                ThermalStats upperLayer,
                ThermalStats exposedSurface,
                ThermalStats bottomLayer,
                ThermalStats footprint)
            {
                ParticleCount = particleCount;
                BaseTempC = baseTempC;
                Pool = pool;
                UpperLayer = upperLayer;
                ExposedSurface = exposedSurface;
                BottomLayer = bottomLayer;
                Footprint = footprint;
            }
        }

        private readonly struct ParticlePressMetrics
        {
            public readonly int FootprintCount;
            public readonly int RecessReachCount;
            public readonly float TopP5Mm;
            public readonly float TopP50Mm;
            public readonly float TopP95Mm;
            public readonly float TopSpreadMm;

            public ParticlePressMetrics(
                int footprintCount,
                int recessReachCount,
                float topP5Mm,
                float topP50Mm,
                float topP95Mm)
            {
                FootprintCount = footprintCount;
                RecessReachCount = recessReachCount;
                TopP5Mm = topP5Mm;
                TopP50Mm = topP50Mm;
                TopP95Mm = topP95Mm;
                TopSpreadMm = float.IsFinite(topP95Mm) && float.IsFinite(topP5Mm) ? topP95Mm - topP5Mm : float.NaN;
            }
        }

        private readonly struct LocalFillMetrics
        {
            public readonly bool HasLocalFill;
            public readonly int FilledTexels;
            public readonly int FullTexels;
            public readonly int TotalTexels;
            public readonly double FilledRatio;
            public readonly double FullRatio;
            public readonly double MeanDepthMm;

            public LocalFillMetrics(
                bool hasLocalFill,
                int filledTexels,
                int fullTexels,
                int totalTexels,
                double filledRatio,
                double fullRatio,
                double meanDepthMm)
            {
                HasLocalFill = hasLocalFill;
                FilledTexels = filledTexels;
                FullTexels = fullTexels;
                TotalTexels = totalTexels;
                FilledRatio = filledRatio;
                FullRatio = fullRatio;
                MeanDepthMm = meanDepthMm;
            }

            public static LocalFillMetrics Missing =>
                new(false, 0, 0, 0, double.NaN, double.NaN, double.NaN);
        }

        private readonly struct RenderedFormingMetrics
        {
            public readonly int TotalTargetTexels;
            public readonly int ValidTexels;
            public readonly int MissingTexels;
            public readonly double Coverage;
            public readonly double ReliefMeanMm;
            public readonly double ReliefZeroImputedMeanMm;
            public readonly double ReliefMaxMm;
            public readonly double TargetDepthMeanMm;
            public readonly int BranchPoints;
            public readonly int BranchTransferred;
            public readonly int BranchMissing;
            public readonly double BranchContinuity;
            public readonly double BranchErrorP95Mm;

            public RenderedFormingMetrics(
                int totalTargetTexels,
                int validTexels,
                int missingTexels,
                double coverage,
                double reliefMeanMm,
                double reliefZeroImputedMeanMm,
                double reliefMaxMm,
                double targetDepthMeanMm,
                int branchPoints,
                int branchTransferred,
                int branchMissing,
                double branchContinuity,
                double branchErrorP95Mm)
            {
                TotalTargetTexels = totalTargetTexels;
                ValidTexels = validTexels;
                MissingTexels = missingTexels;
                Coverage = coverage;
                ReliefMeanMm = reliefMeanMm;
                ReliefZeroImputedMeanMm = reliefZeroImputedMeanMm;
                ReliefMaxMm = reliefMaxMm;
                TargetDepthMeanMm = targetDepthMeanMm;
                BranchPoints = branchPoints;
                BranchTransferred = branchTransferred;
                BranchMissing = branchMissing;
                BranchContinuity = branchContinuity;
                BranchErrorP95Mm = branchErrorP95Mm;
            }
        }

        private sealed class ConditionResult
        {
            public float WaitSeconds;
            public PoolThermalSnapshot PourEnd;
            public PoolThermalSnapshot PressStart;
            public float PressStartPreviewLimitMm;
            public int PressSteps;
            public int PressBoostSteps;
            public bool ReachedTarget;
            public bool BlockedBySolid;
            public int? FirstStopStep;
            public float ActualGapMm;
            public WaxFluidSimulation.HeadStopBreakdown FinalBreakdown;
            public WaxPatternFormingOutcome FormingOutcome;
            public string FormingDetail;
            public ParticlePressMetrics ParticleMetrics;
            public LocalFillMetrics LocalFill;
            public RenderedFormingMetrics Rendered;
            public (float residual, float formed, float shoulder, float connectionResidual, float maxShift,
                float connection, float redistribution)? VolumeBalance;
        }

        [MenuItem(Menu)]
        public static void Run()
        {
            if (!CanRun()) return;
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                $"[{Tag}] Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            Debug.Log($"[{Tag}] 計測開始: 標準条件（5粒 / Fine 0.50mm / Tenacious / Marble / ろうそく炉100℃ / 注ぎ走査OFF / 壁OFF / 目標gap={F(TargetGap, "F2")}mm） 待ち={FormatWaitList()}");
            activeRun = RunAllConditions(shader, lit).GetEnumerator();
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem(Menu, true)]
        private static bool CanRun() => activeRun == null && !EditorApplication.isPlayingOrWillChangePlaymode;

        private static void Tick()
        {
            try
            {
                if (activeRun == null || !activeRun.MoveNext()) Stop();
            }
            catch (Exception error)
            {
                Stop();
                Debug.LogException(error);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                Debug.Log($"[{Tag}] PlayMode 切替のため計測を安全に中断しました。");
                Stop();
            }
        }

        private static void Stop()
        {
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            var current = activeRun;
            activeRun = null;
            try
            {
                current?.Dispose();
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
            }
        }

        private static IEnumerable<object> RunAllConditions(ComputeShader shader, Shader lit)
        {
            var tickWatch = Stopwatch.StartNew();
            var host = new GameObject($"{Tag} 計測カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(RenderTargetSize, RenderTargetSize, 24, RenderTextureFormat.ARGB32);
            ComputeShader solver = null;
            WaxStampHead generatedHead = null;
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;

            try
            {
                solver = UnityEngine.Object.Instantiate(shader);
                var camera = host.GetComponent<Camera>();
                UniversalRenderPipeline.SingleCameraRequest request =
                    WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{Tag}] URP の描画リクエストに対応していません。");

                WaxStampHead head = WaxStampHead.LoadSnowflake(out generatedHead);
                fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
                fluid.Initialize(solver);
                fluid.SetStampMode(WaxStampMode.Product, head);
                fluid.SetBaseKind(WaxBaseKind.Marble);
                fluid.ResetMelting();
                fluid.SetWaxKind(WaxKind.Tenacious);
                fluid.SetFurnace(WaxFurnace.Candle);
                fluid.SetFluorineSpoon(false);
                fluid.SetSpoonWallAdhesionEnabled(false);
                fluid.SetContainerWallEnabled(false);
                fluid.SetPourScanEnabled(false);
                fluid.SetColorExchange(0f, fluid.ColorStirringExchange);
                fluid.SetBubbleSeed(BubbleSeed);

                stage = new WaxMeltingStage(null, lit, fluid);
                stage.ResetTools();

                var beads = new WaxBeadMelting(fluid.PortionsPerBead)
                {
                    TemperatureLimit = fluid.TemperatureLimit,
                };
                Require(beads.AddBatch(), $"[{Tag}] 標準5粒バッチの準備に失敗しました。");
                int targetParticleCount = beads.BatchParticleCount;
                stage.BeginBeadDrop(beads);
                beads.Heating = true;

                bool Emit(int bead, int first, int count) =>
                    stage.Emit(bead, first, count, beads.Temperature, beads);

                // --- フェーズ1：全溶融 ---
                int meltSteps = 0;
                int stepsThisTick = 0;
                while ((beads.SolidGrams > 0m || fluid.Count < targetParticleCount) && meltSteps < MaxMeltSteps)
                {
                    beads.Step(Dt, fluid.Kind, Emit);
                    stage.StepBeadDrop(beads, Dt);
                    fluid.SetSpoonTemperature(beads.SpoonTemperature);
                    fluid.Step(false, RaisedHeight, 0f);
                    meltSteps++;
                    stepsThisTick++;

                    if (stepsThisTick >= MaxAsyncStepsPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(
                            $"全溶融準備中 ({fluid.Count}/{targetParticleCount}粒, {meltSteps}step)",
                            0.12f * (meltSteps / (float)MaxMeltSteps)))
                        {
                            Debug.Log($"[{Tag}] 全溶融準備中に中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }
                Require(beads.SolidGrams == 0m && fluid.Count == targetParticleCount,
                    $"[{Tag}] {MaxMeltSteps} ステップ以内に全溶融しませんでした (solid={beads.SolidGrams}g, count={fluid.Count}/{targetParticleCount})。");

                fluid.ReadThermalSummary(false);
                float meltedSpoonTemp = beads.SpoonTemperature;
                float meltedWaxTemp = fluid.Temperature;
                float meltedSolidFraction = fluid.SolidFraction;

                yield return null;
                tickWatch.Restart();

                // --- フェーズ2：注ぎ（4.0s、注ぎ走査 OFF、炉から離れて加熱 OFF） ---
                int pourSteps = Mathf.RoundToInt(PourDuration / Dt);
                float angle = 0f;
                stepsThisTick = 0;
                for (int step = 1; step <= pourSteps; step++)
                {
                    float elapsed = step * Dt;
                    if (angle < MaxSpoonTiltDegrees)
                    {
                        angle = Mathf.Min(MaxSpoonTiltDegrees, SpoonTiltDegreesPerSecond * elapsed);
                        if (angle > 0f) beads.Heating = false;
                        fluid.SetSpoonPose(angle, 0f, 0f);
                    }
                    beads.Step(Dt, fluid.Kind, Emit);
                    stage.StepBeadDrop(beads, Dt);
                    fluid.SetSpoonTemperature(beads.SpoonTemperature);
                    fluid.Step(false, RaisedHeight, 0f);
                    stepsThisTick++;

                    if (stepsThisTick >= MaxAsyncStepsPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(
                            $"注ぎ中 t={F(elapsed, "F1")}s / {F(PourDuration, "F1")}s",
                            0.12f + 0.13f * (step / (float)pourSteps)))
                        {
                            Debug.Log($"[{Tag}] 注ぎ中に中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                yield return null;
                tickWatch.Restart();

                // --- フェーズ3：注ぎ完了状態を捕捉（全条件で完全同一の初期状態から再生） ---
                Require(fluid.CapturePouredWax(), $"[{Tag}] 注ぎ後の蝋が流出しませんでした。");
                fluid.Reset();
                fluid.SetSpoonPose(0f, 0f, 0f);

                int pouredCount = fluid.Count;
                var positionsBuffer = new Vector4[pouredCount];
                var thermalBuffer = new Vector4[pouredCount];
                PoolThermalSnapshot capturedPourEnd = MeasurePoolThermal(fluid, positionsBuffer, thermalBuffer);
                LogPourEndSnapshot(
                    targetParticleCount, meltSteps, meltedSpoonTemp, meltedWaxTemp, meltedSolidFraction,
                    pourSteps, beads.SpoonTemperature, fluid, capturedPourEnd);

                // --- フェーズ4：7条件（0s / 3s / 6s / 10s / 15s / 20s / 30s） ---
                var results = new List<ConditionResult>(WaitSecondsList.Length);
                for (int c = 0; c < WaitSecondsList.Length; c++)
                {
                    float waitSeconds = WaitSecondsList[c];
                    float progressBase = 0.25f + 0.75f * (c / (float)WaitSecondsList.Length);
                    float progressSpan = 0.75f / WaitSecondsList.Length;

                    fluid.Reset();
                    fluid.SetSpoonPose(0f, 0f, 0f);
                    PoolThermalSnapshot pourEndSnapshot = MeasurePoolThermal(fluid, positionsBuffer, thermalBuffer);

                    // 待ちフェーズ
                    int waitSteps = Mathf.RoundToInt(waitSeconds / Dt);
                    stepsThisTick = 0;
                    for (int step = 1; step <= waitSteps; step++)
                    {
                        fluid.Step(false, RaisedHeight, 0f, 0f, false);
                        stepsThisTick++;

                        if (stepsThisTick >= MaxAsyncStepsPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                        {
                            if (UpdateProgress(
                                $"[待{F(waitSeconds, "F0")}s {c + 1}/{WaitSecondsList.Length}] 待ち {F(step * Dt, "F1")}s / {F(waitSeconds, "F1")}s",
                                progressBase + progressSpan * 0.55f * (step / (float)waitSteps)))
                            {
                                Debug.Log($"[{Tag}] 待ち{F(waitSeconds, "F0")}s 中に中断しました。");
                                yield break;
                            }
                            yield return null;
                            tickWatch.Restart();
                            stepsThisTick = 0;
                        }
                    }

                    if (waitSteps > 0)
                    {
                        yield return null;
                        tickWatch.Restart();
                    }

                    // 押印開始直前の熱状態スナップショット
                    PoolThermalSnapshot pressStartSnapshot = MeasurePoolThermal(fluid, positionsBuffer, thermalBuffer);

                    // 押印フェーズ（デモと同じ ReadPressStart → PreviewStampHeight → Step の制限経路）
                    fluid.ReadPressStart(0f, 0f);
                    float pressStartPreviewLimit = fluid.PreviewStampHeight(TargetGap, 0f, 0f);

                    float height = RaisedHeight;
                    int pressSteps = 0;
                    int pressBoostSteps = 0;
                    bool blockedBySolid = false;
                    bool reachedTarget = false;
                    int? firstStopStep = null;
                    WaxFluidSimulation.HeadStopBreakdown? firstStopBreakdown = null;
                    int stagnantSteps = 0;
                    float lastCandidate = RaisedHeight;
                    stepsThisTick = 0;

                    while (pressSteps < MaxPressSteps)
                    {
                        float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                        float candidate = Mathf.Max(TargetGap, Mathf.MoveTowards(height, TargetGap, speed * Dt));
                        lastCandidate = candidate;

                        float nextHeight = fluid.Step(true, candidate, 0f, 0f, false);
                        pressSteps++;
                        if (fluid.PressWindowBoostActive) pressBoostSteps++;
                        stepsThisTick++;

                        bool stopped = nextHeight > candidate;
                        if (stopped && !blockedBySolid && !firstStopBreakdown.HasValue)
                        {
                            firstStopStep = pressSteps;
                            firstStopBreakdown = fluid.CaptureHeadStopBreakdown(
                                candidate, nextHeight, TargetGap, 0f, 0f, blockedBySolid: true);
                        }
                        blockedBySolid = stopped;

                        bool reachedGap = !stopped && nextHeight <= TargetGap;
                        if (stopped && Mathf.Abs(nextHeight - height) < 1e-4f)
                            stagnantSteps++;
                        else
                            stagnantSteps = 0;

                        height = nextHeight;

                        if (reachedGap)
                        {
                            reachedTarget = true;
                            break;
                        }
                        if (stagnantSteps >= StopStagnantSteps)
                        {
                            break;
                        }

                        if (stepsThisTick >= MaxAsyncStepsPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                        {
                            if (UpdateProgress(
                                $"[待{F(waitSeconds, "F0")}s {c + 1}/{WaitSecondsList.Length}] 押印降下中 gap={F(height, "F2")}mm ({pressSteps}step)",
                                progressBase + progressSpan * (0.55f + 0.35f * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap)))))
                            {
                                Debug.Log($"[{Tag}] 待{F(waitSeconds, "F0")}s 押印中に中断しました。");
                                yield break;
                            }
                            yield return null;
                            tickWatch.Restart();
                            stepsThisTick = 0;
                        }
                    }

                    WaxFluidSimulation.HeadStopBreakdown finalBreakdown =
                        !reachedTarget && firstStopBreakdown.HasValue && Mathf.Abs(firstStopBreakdown.Value.StampHeight - height) <= 1e-4f
                            ? firstStopBreakdown.Value
                            : fluid.CaptureHeadStopBreakdown(lastCandidate, height, TargetGap, 0f, 0f, blockedBySolid);

                    fluid.EvaluateProductForming(TargetGap);
                    WaxPatternFormingOutcome outcome = fluid.PatternFormingOutcome;
                    string formingDetail = fluid.PatternFormingResult.HasValue
                        ? fluid.PatternFormingResult.Value.ToString()
                        : "NA";

                    fluid.Positions.GetData(positionsBuffer, 0, 0, fluid.Count);
                    ParticlePressMetrics particleMetrics = MeasureParticlePressMetrics(
                        positionsBuffer, fluid.Count, head.Heightfield, height, fluid.CollisionRadius, fluid.ParticleSpacing);
                    LocalFillMetrics localFill = MeasureLocalFill(fluid.FormedStamp?.LocalFill, head.Heightfield);

                    RenderedFormingMetrics rendered;
                    (float residual, float formed, float shoulder, float connectionResidual, float maxShift,
                        float connection, float redistribution)? volumeBalance;
                    using (var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, FormedStampBlendOverride = 1f })
                    {
                        Require(density.Error == null, $"[{Tag}] 密度レンダラー初期化失敗: {density.Error}");
                        density.EnableDepthCapture();
                        density.SetPressedSurface(height, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                        NativeArray<Vector2> depth = WaxImprintChecks.ReadImprintDepth(
                            camera, request, density, Tag, out int depthSize);
                        rendered = MeasureRenderedForming(depth, depthSize, head.Heightfield, height);
                        volumeBalance = density.ReadFormingVolumeBalance(includeComponents: false);
                    }

                    var result = new ConditionResult
                    {
                        WaitSeconds = waitSeconds,
                        PourEnd = pourEndSnapshot,
                        PressStart = pressStartSnapshot,
                        PressStartPreviewLimitMm = pressStartPreviewLimit,
                        PressSteps = pressSteps,
                        PressBoostSteps = pressBoostSteps,
                        ReachedTarget = reachedTarget,
                        BlockedBySolid = blockedBySolid,
                        FirstStopStep = firstStopStep,
                        ActualGapMm = height,
                        FinalBreakdown = finalBreakdown,
                        FormingOutcome = outcome,
                        FormingDetail = formingDetail,
                        ParticleMetrics = particleMetrics,
                        LocalFill = localFill,
                        Rendered = rendered,
                        VolumeBalance = volumeBalance,
                    };
                    results.Add(result);
                    LogConditionDetail(result);

                    yield return null;
                    tickWatch.Restart();
                }

                LogSummary(results, targetParticleCount, pouredCount, meltSteps, pourSteps);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                stage?.Dispose();
                fluid?.Dispose();
                WaxStampHead.DestroyGenerated(generatedHead);
                if (solver != null) UnityEngine.Object.DestroyImmediate(solver);
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }
            }
        }

        private static PoolThermalSnapshot MeasurePoolThermal(
            WaxFluidSimulation fluid, Vector4[] positions, Vector4[] thermal)
        {
            fluid.ReadThermalSummary(false);
            int count = fluid.Count;
            if (count <= 0)
            {
                return new PoolThermalSnapshot(
                    0, fluid.BaseTemperature,
                    ThermalStats.Empty, ThermalStats.Empty, ThermalStats.Empty, ThermalStats.Empty, ThermalStats.Empty);
            }

            fluid.ReadParticleSnapshot(positions, thermal);
            float spacing = fluid.ParticleSpacing;
            float bottomLimitY = WaxFluidSimulation.DomainMin.y + fluid.CollisionRadius + spacing;
            float stampRadiusSq = WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;

            var colMaxY = new Dictionary<Vector2Int, float>();
            double poolTemp = 0.0;
            int poolSolid = 0;
            int exposedCount = 0;
            double exposedTemp = 0.0;
            int exposedSolid = 0;
            int bottomCount = 0;
            double bottomTemp = 0.0;
            int bottomSolid = 0;
            int footCount = 0;
            double footTemp = 0.0;
            int footSolid = 0;

            for (int i = 0; i < count; i++)
            {
                Vector4 p = positions[i];
                Vector4 t = thermal[i];
                bool isSolid = t.z > 0.5f;

                poolTemp += t.x;
                if (isSolid) poolSolid++;

                if (t.w >= 0.5f)
                {
                    exposedCount++;
                    exposedTemp += t.x;
                    if (isSolid) exposedSolid++;
                }

                if (p.y <= bottomLimitY)
                {
                    bottomCount++;
                    bottomTemp += t.x;
                    if (isSolid) bottomSolid++;
                }

                if (p.x * p.x + p.z * p.z < stampRadiusSq)
                {
                    footCount++;
                    footTemp += t.x;
                    if (isSolid) footSolid++;
                }

                var cell = new Vector2Int(Mathf.FloorToInt(p.x / spacing), Mathf.FloorToInt(p.z / spacing));
                if (!colMaxY.TryGetValue(cell, out float existingMax) || p.y > existingMax)
                    colMaxY[cell] = p.y;
            }

            int upperCount = 0;
            double upperTemp = 0.0;
            int upperSolid = 0;
            for (int i = 0; i < count; i++)
            {
                Vector4 p = positions[i];
                var cell = new Vector2Int(Mathf.FloorToInt(p.x / spacing), Mathf.FloorToInt(p.z / spacing));
                if (p.y < colMaxY[cell] - spacing) continue;

                Vector4 t = thermal[i];
                upperCount++;
                upperTemp += t.x;
                if (t.z > 0.5f) upperSolid++;
            }

            return new PoolThermalSnapshot(
                count,
                fluid.BaseTemperature,
                MakeStats(count, poolTemp, poolSolid),
                MakeStats(upperCount, upperTemp, upperSolid),
                MakeStats(exposedCount, exposedTemp, exposedSolid),
                MakeStats(bottomCount, bottomTemp, bottomSolid),
                MakeStats(footCount, footTemp, footSolid));
        }

        private static ThermalStats MakeStats(int count, double tempSum, int solidCount)
        {
            if (count <= 0) return ThermalStats.Empty;
            return new ThermalStats(count, tempSum / count, solidCount / (double)count);
        }

        private static ParticlePressMetrics MeasureParticlePressMetrics(
            Vector4[] positions, int count, Texture2D heightfield, float referenceGapMm,
            float collisionRadius, float spacing)
        {
            float stampRadiusSq = WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;
            int footprintCount = 0;
            int recessReachCount = 0;
            var footprintColumns = new Dictionary<Vector2Int, float>();

            for (int i = 0; i < count; i++)
            {
                Vector4 p = positions[i];
                if (p.x * p.x + p.z * p.z >= stampRadiusSq) continue;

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
            return new ParticlePressMetrics(
                footprintCount,
                recessReachCount,
                PercentileSorted(tops, 0.05f),
                PercentileSorted(tops, 0.50f),
                PercentileSorted(tops, 0.95f));
        }

        private static LocalFillMetrics MeasureLocalFill(Texture2D localFill, Texture2D heightfield)
        {
            if (localFill == null || heightfield == null) return LocalFillMetrics.Missing;

            var fillPixels = localFill.GetPixelData<ushort>(0);
            var targetPixels = heightfield.GetPixelData<ushort>(0);
            float radiusSquared = WaxStampHeightfield.FormingRadius * WaxStampHeightfield.FormingRadius;
            int filled = 0;
            int full = 0;
            int total = 0;
            double depthSum = 0.0;

            for (int z = 0; z < WaxStampHeightfield.Size; z++)
            for (int x = 0; x < WaxStampHeightfield.Size; x++)
            {
                if (WaxStampHeightfield.TexelCenter(x, z).sqrMagnitude >= radiusSquared) continue;
                int index = z * WaxStampHeightfield.Size + x;
                ushort target = targetPixels[index];
                float targetDepth = target * WaxStampHeightfield.DepthUnit;
                if (targetDepth < RecessDepthThreshold) continue;

                total++;
                ushort fill = fillPixels[index];
                if (fill > 0) filled++;
                if (fill >= target) full++;
                depthSum += Math.Min(fill * (double)WaxStampHeightfield.DepthUnit, targetDepth);
            }

            if (total <= 0) return LocalFillMetrics.Missing;
            return new LocalFillMetrics(
                true, filled, full, total,
                filled / (double)total,
                full / (double)total,
                depthSum / total);
        }

        private static RenderedFormingMetrics MeasureRenderedForming(
            NativeArray<Vector2> depth, int size, Texture2D heightfield, float referenceHeightMm)
        {
            var targetPixels = heightfield.GetPixelData<ushort>(0);
            float radiusSquared = WaxStampHeightfield.FormingRadius * WaxStampHeightfield.FormingRadius;

            int totalTargetTexels = 0;
            int validTexels = 0;
            int missingTexels = 0;
            double reliefSum = 0.0;
            double reliefMax = double.NegativeInfinity;
            double targetDepthSum = 0.0;

            for (int z = 0; z < WaxStampHeightfield.Size; z++)
            for (int x = 0; x < WaxStampHeightfield.Size; x++)
            {
                Vector2 point = WaxStampHeightfield.TexelCenter(x, z);
                if (point.sqrMagnitude >= radiusSquared) continue;
                float targetDepth = targetPixels[z * WaxStampHeightfield.Size + x] * WaxStampHeightfield.DepthUnit;
                if (targetDepth < RecessDepthThreshold) continue;

                totalTargetTexels++;
                targetDepthSum += targetDepth;

                int px = Mathf.FloorToInt((point.x / (2f * ViewHalfHeight) + 0.5f) * size);
                int py = Mathf.FloorToInt((point.y / (2f * ViewHalfHeight) + 0.5f) * size);
                if ((uint)px >= (uint)size || (uint)py >= (uint)size)
                {
                    missingTexels++;
                    continue;
                }

                float eyeDepth = depth[py * size + px].x;
                if (eyeDepth <= 0f || !float.IsFinite(eyeDepth))
                {
                    missingTexels++;
                    continue;
                }

                double relief = Math.Max(0.0, CameraY - (double)eyeDepth - referenceHeightMm);
                validTexels++;
                reliefSum += relief;
                if (relief > reliefMax) reliefMax = relief;
            }

            int branchPoints = 0;
            int branchTransferred = 0;
            int branchMissing = 0;
            var branchErrors = new List<double>();
            foreach (WaxStampTestPattern.Line line in WaxStampTestPattern.Branches)
            {
                float length = Vector2.Distance(line.Start, line.End);
                const float endMargin = 0.22f;
                int count = Mathf.Max(1, Mathf.CeilToInt((length - 2f * endMargin) / 0.125f));
                for (int i = 0; i < count; i++)
                {
                    float distance = Mathf.Lerp(endMargin, length - endMargin, (i + 0.5f) / count);
                    Vector2 point = Vector2.Lerp(line.Start, line.End, distance / length);
                    int px = Mathf.FloorToInt((point.x / (2f * ViewHalfHeight) + 0.5f) * size);
                    int py = Mathf.FloorToInt((point.y / (2f * ViewHalfHeight) + 0.5f) * size);
                    branchPoints++;
                    if ((uint)px >= (uint)size || (uint)py >= (uint)size)
                    {
                        branchMissing++;
                        continue;
                    }

                    float eyeDepth = depth[py * size + px].x;
                    if (eyeDepth <= 0f || !float.IsFinite(eyeDepth))
                    {
                        branchMissing++;
                        continue;
                    }

                    float relief = CameraY - eyeDepth - referenceHeightMm;
                    if (relief >= 0.8f * WaxStampTestPattern.Depth) branchTransferred++;
                    float targetRelief = WaxStampHeightfield.Sample(heightfield, point);
                    branchErrors.Add(Math.Abs((double)relief - targetRelief));
                }
            }
            branchErrors.Sort();

            return new RenderedFormingMetrics(
                totalTargetTexels,
                validTexels,
                missingTexels,
                totalTargetTexels > 0 ? validTexels / (double)totalTargetTexels : double.NaN,
                validTexels > 0 ? reliefSum / validTexels : double.NaN,
                totalTargetTexels > 0 ? reliefSum / totalTargetTexels : double.NaN,
                validTexels > 0 ? reliefMax : double.NaN,
                totalTargetTexels > 0 ? targetDepthSum / totalTargetTexels : double.NaN,
                branchPoints,
                branchTransferred,
                branchMissing,
                branchPoints > 0 ? branchTransferred / (double)branchPoints : double.NaN,
                branchErrors.Count > 0 ? PercentileSorted(branchErrors, 0.95) : double.NaN);
        }

        private static void LogPourEndSnapshot(
            int targetParticleCount, int meltSteps, float meltedSpoonTemp, float meltedWaxTemp,
            float meltedSolidFraction, int pourSteps, float pourEndSpoonTemp,
            WaxFluidSimulation fluid, PoolThermalSnapshot s)
        {
            var sb = new StringBuilder(1024);
            sb.AppendLine($"[{Tag} 注ぎ完了] 溶融={meltSteps}step({F(meltSteps * Dt, "F2")}s) スプーン={F(meltedSpoonTemp, "F2")}℃ 蝋平均={F(meltedWaxTemp, "F2")}℃ 固化={Pct(meltedSolidFraction)}");
            sb.AppendLine(
                $"[{Tag} 注ぎ完了] 注ぎ={pourSteps}step({F(pourSteps * Dt, "F2")}s) 注ぎ後スプーン={F(pourEndSpoonTemp, "F2")}℃ "
                + $"捕捉粒子={s.ParticleCount}/{targetParticleCount} 台={F(s.BaseTempC, "F2")}℃ "
                + $"融点={F(fluid.MeltingTemperature, "F1")}℃ 固化点={F(fluid.SolidificationTemperature, "F1")}℃");
            sb.AppendLine($"[{Tag} 注ぎ完了] {FormatThermalSnapshot("直後", s)}");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static void LogConditionDetail(ConditionResult r)
        {
            string status = r.ReachedTarget ? "到達" : "停止";
            string reachedText = r.ReachedTarget ? "YES" : "NO";
            string gapDiffText = float.IsFinite(r.ActualGapMm)
                ? (r.ActualGapMm - TargetGap).ToString("+0.0000;-0.0000;0.0000", CultureInfo.InvariantCulture)
                : "NA";
            string firstStopText = r.FirstStopStep.HasValue ? r.FirstStopStep.Value.ToString(CultureInfo.InvariantCulture) : "NA";
            string balanceText = r.VolumeBalance.HasValue
                ? $"Ω={F(r.VolumeBalance.Value.formed, "F2")}mm³ 肩={F(r.VolumeBalance.Value.shoulder, "F2")}mm³ 残差={F(r.VolumeBalance.Value.residual, "F2")}mm³ 最大シフト={F(r.VolumeBalance.Value.maxShift, "F3")}mm"
                : "NA";
            string localFillText = r.LocalFill.HasLocalFill
                ? $"filled={Pct(r.LocalFill.FilledRatio)}({r.LocalFill.FilledTexels}/{r.LocalFill.TotalTexels}) full={Pct(r.LocalFill.FullRatio)}({r.LocalFill.FullTexels}/{r.LocalFill.TotalTexels}) meanDepth={F(r.LocalFill.MeanDepthMm, "F3")}mm"
                : "NA";

            var sb = new StringBuilder(1536);
            sb.AppendLine(
                $"[{Tag} 待{F(r.WaitSeconds, "F0")}s] {FormatThermalSnapshot("注ぎ直後", r.PourEnd)}");
            sb.AppendLine(
                $"[{Tag} 待{F(r.WaitSeconds, "F0")}s] {FormatThermalSnapshot("押印直前", r.PressStart)}");
            sb.AppendLine(
                $"[{Tag} 待{F(r.WaitSeconds, "F0")}s] 押印={status} 目標gap到達={reachedText} steps={r.PressSteps}(boost={r.PressBoostSteps}) "
                + $"実gap={F(r.ActualGapMm, "F4")}mm (目標={F(TargetGap, "F2")}mm, 差={gapDiffText}mm, 開始PreviewLimit={F(r.PressStartPreviewLimitMm, "F4")}mm, 初回停止step={firstStopText})");
            sb.AppendLine(r.FinalBreakdown.FormatLine($"[{Tag} 待{F(r.WaitSeconds, "F0")}s 停止内訳]"));
            sb.AppendLine(
                $"[{Tag} 待{F(r.WaitSeconds, "F0")}s 成形] outcome={r.FormingOutcome} ({r.FormingDetail}) / "
                + $"LocalFill: {localFillText} / 体積差: {balanceText}");
            sb.AppendLine(
                $"[{Tag} 待{F(r.WaitSeconds, "F0")}s 描画] 被覆={Pct(r.Rendered.Coverage)}({r.Rendered.ValidTexels}/{r.Rendered.TotalTargetTexels}, 欠測={r.Rendered.MissingTexels}) "
                + $"深さ平均={F(r.Rendered.ReliefMeanMm, "F3")}mm 欠測0換算平均={F(r.Rendered.ReliefZeroImputedMeanMm, "F3")}mm 最大={F(r.Rendered.ReliefMaxMm, "F3")}mm 目標平均={F(r.Rendered.TargetDepthMeanMm, "F3")}mm / "
                + $"枝中心線連続率={Pct(r.Rendered.BranchContinuity)}({r.Rendered.BranchTransferred}/{r.Rendered.BranchPoints}, 欠測={r.Rendered.BranchMissing}) 誤差p95={F(r.Rendered.BranchErrorP95Mm, "F3")}mm");
            sb.AppendLine(
                $"[{Tag} 待{F(r.WaitSeconds, "F0")}s 粒子] footprint={r.ParticleMetrics.FootprintCount} 凹部到達={r.ParticleMetrics.RecessReachCount} "
                + $"top(p5/p50/p95/p95-p5)={F(r.ParticleMetrics.TopP5Mm, "F3")}/{F(r.ParticleMetrics.TopP50Mm, "F3")}/{F(r.ParticleMetrics.TopP95Mm, "F3")}/{F(r.ParticleMetrics.TopSpreadMm, "F3")}mm");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static void LogSummary(
            List<ConditionResult> results, int targetParticleCount, int pouredCount, int meltSteps, int pourSteps)
        {
            ConditionResult base0 = results.Count > 0 ? results[0] : null;
            double baseCoverage = base0 != null ? base0.Rendered.Coverage : double.NaN;
            double baseDepthCov0 = base0 != null ? base0.Rendered.ReliefZeroImputedMeanMm : double.NaN;
            double baseDepthMean = base0 != null ? base0.Rendered.ReliefMeanMm : double.NaN;
            double baseBranchCont = base0 != null ? base0.Rendered.BranchContinuity : double.NaN;

            var sb = new StringBuilder(4096);
            sb.AppendLine(
                $"[{Tag} まとめ] 条件: 5粒 / Fine 0.50mm / Tenacious / Marble / ろうそく炉100℃ / 注ぎ走査OFF / 壁OFF / "
                + $"捕捉={pouredCount}/{targetParticleCount}粒 / 溶融={meltSteps}step / 注ぎ={pourSteps}step / 目標gap={F(TargetGap, "F2")}mm / "
                + $"上層=列topから1粒子間隔(0.50mm)以内 / LocalFill=FormedStamp.LocalFill(対象depth>={F(RecessDepthThreshold, "F2")}mm) / 描画被覆・深さ=深度キャプチャ(1024x1024, Blend=1.0)");
            sb.AppendLine(
                "wait_s | pour_mean(C) | pour_top(C) | pour_solid(%) | pre_mean(C) | pre_top(C) | pre_solid(%) | pre_top_solid(%) | "
                + "press_steps | actual_gap(mm) | reached_1.1mm | status | outcome | local_fill(%) | depth_mean(mm) | depth_cov0(mm) | depth_ratio0(%) | coverage(%) | cov_diff0(pt) | branch_cont(%) | recess_n");
            for (int i = 0; i < results.Count; i++)
            {
                ConditionResult r = results[i];
                string status = r.ReachedTarget ? "到達" : "停止";
                string reached = r.ReachedTarget ? "YES" : "NO";
                string localFillPct = r.LocalFill.HasLocalFill ? F(r.LocalFill.FilledRatio * 100.0, "F1") : "NA";
                string depthRatio0Pct = double.IsFinite(baseDepthCov0) && baseDepthCov0 > 1e-6 && double.IsFinite(r.Rendered.ReliefZeroImputedMeanMm)
                    ? F((r.Rendered.ReliefZeroImputedMeanMm / baseDepthCov0) * 100.0, "F1")
                    : "NA";
                string covDiff0Pt = double.IsFinite(baseCoverage) && double.IsFinite(r.Rendered.Coverage)
                    ? ((r.Rendered.Coverage - baseCoverage) * 100.0).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)
                    : "NA";
                sb.AppendLine(
                    $"{F(r.WaitSeconds, "F0"),6} | {F(r.PourEnd.Pool.MeanTempC, "F2"),12} | {F(r.PourEnd.UpperLayer.MeanTempC, "F2"),11} | "
                    + $"{F(r.PourEnd.Pool.SolidFraction * 100.0, "F1"),13} | {F(r.PressStart.Pool.MeanTempC, "F2"),11} | "
                    + $"{F(r.PressStart.UpperLayer.MeanTempC, "F2"),10} | {F(r.PressStart.Pool.SolidFraction * 100.0, "F1"),12} | "
                    + $"{F(r.PressStart.UpperLayer.SolidFraction * 100.0, "F1"),16} | {r.PressSteps,11} | "
                    + $"{F(r.ActualGapMm, "F4"),14} | {reached,13} | {status,-4} | {r.FormingOutcome,-17} | "
                    + $"{localFillPct,13} | {F(r.Rendered.ReliefMeanMm, "F3"),14} | {F(r.Rendered.ReliefZeroImputedMeanMm, "F3"),14} | "
                    + $"{depthRatio0Pct,15} | {F(r.Rendered.Coverage * 100.0, "F1"),11} | {covDiff0Pt,13} | "
                    + $"{F(r.Rendered.BranchContinuity * 100.0, "F1"),14} | {r.ParticleMetrics.RecessReachCount,8}");
            }

            if (results.Count > 0)
            {
                int reachedCount = 0;
                var gapList = new StringBuilder();
                var progression = new StringBuilder();
                for (int i = 0; i < results.Count; i++)
                {
                    ConditionResult r = results[i];
                    if (r.ReachedTarget) reachedCount++;
                    string reached = r.ReachedTarget ? "YES" : "NO";
                    if (i > 0)
                    {
                        gapList.Append(", ");
                        progression.Append(" | ");
                    }
                    gapList.Append($"{F(r.WaitSeconds, "F0")}s={F(r.ActualGapMm, "F4")}mm({reached})");
                    string covText = double.IsFinite(r.Rendered.Coverage) ? F(r.Rendered.Coverage * 100.0, "F1") + "%" : "NA";
                    progression.Append(
                        $"{F(r.WaitSeconds, "F0")}s:gap={F(r.ActualGapMm, "F3")}mm({reached})/cov={covText}/d0={F(r.Rendered.ReliefZeroImputedMeanMm, "F3")}mm/dm={F(r.Rendered.ReliefMeanMm, "F3")}mm");
                }
                sb.AppendLine(
                    $"[{Tag} まとめ 押印到達] 目標gap={F(TargetGap, "F2")}mm 到達={reachedCount}/{results.Count}条件 / 実gap一覧: {gapList}");

                ConditionResult firstCoverageDrop = null;
                ConditionResult firstDepthCov0Drop = null;
                ConditionResult firstDepthMeanDrop = null;
                ConditionResult firstBranchDrop = null;
                ConditionResult firstFormingDegrade = null;
                var degradeReasons = new List<string>(3);

                for (int i = 1; i < results.Count; i++)
                {
                    ConditionResult r = results[i];
                    bool missingRendered = r.Rendered.TotalTargetTexels > 0 && r.Rendered.ValidTexels == 0;
                    bool missingBranch = r.Rendered.BranchPoints > 0 && r.Rendered.BranchMissing == r.Rendered.BranchPoints;

                    bool coverageDropped = IsFractionDrop(baseCoverage, r.Rendered.Coverage, false, CoverageDropThreshold);
                    bool depthCov0Dropped = IsRelativeDepthDrop(baseDepthCov0, r.Rendered.ReliefZeroImputedMeanMm, missingRendered, DepthDropRatioThreshold);
                    bool depthMeanDropped = IsRelativeDepthDrop(baseDepthMean, r.Rendered.ReliefMeanMm, missingRendered, DepthDropRatioThreshold);
                    bool branchDropped = IsFractionDrop(baseBranchCont, r.Rendered.BranchContinuity, missingBranch, BranchContinuityDropThreshold);

                    if (firstCoverageDrop == null && coverageDropped) firstCoverageDrop = r;
                    if (firstDepthCov0Drop == null && depthCov0Dropped) firstDepthCov0Drop = r;
                    if (firstDepthMeanDrop == null && depthMeanDropped) firstDepthMeanDrop = r;
                    if (firstBranchDrop == null && branchDropped) firstBranchDrop = r;
                    if (firstFormingDegrade == null && (coverageDropped || depthCov0Dropped || depthMeanDropped))
                    {
                        firstFormingDegrade = r;
                        if (coverageDropped) degradeReasons.Add("被覆率");
                        if (depthCov0Dropped) degradeReasons.Add("欠測0換算深さ");
                        if (depthMeanDropped) degradeReasons.Add("有効深さ");
                    }
                }

                double lastWait = results[results.Count - 1].WaitSeconds;
                bool hasCovBaseline = double.IsFinite(baseCoverage);
                bool hasDepth0Baseline = double.IsFinite(baseDepthCov0) && baseDepthCov0 > 1e-6;
                bool hasDepthMeanBaseline = double.IsFinite(baseDepthMean) && baseDepthMean > 1e-6;
                bool hasBranchBaseline = double.IsFinite(baseBranchCont);
                bool hasAnyFormingBaseline = hasCovBaseline || hasDepth0Baseline || hasDepthMeanBaseline;

                string overallText = !hasAnyFormingBaseline
                    ? "NA(基準なし)"
                    : firstFormingDegrade != null
                        ? $"待{F(firstFormingDegrade.WaitSeconds, "F0")}s (要因={string.Join("/", degradeReasons)})"
                        : $"なし(待{F(lastWait, "F0")}sまで維持)";
                string covDropText = FormatDropOnset(hasCovBaseline, firstCoverageDrop, lastWait);
                string d0DropText = FormatDropOnset(hasDepth0Baseline, firstDepthCov0Drop, lastWait);
                string dmDropText = FormatDropOnset(hasDepthMeanBaseline, firstDepthMeanDrop, lastWait);
                string branchDropText = FormatDropOnset(hasBranchBaseline, firstBranchDrop, lastWait);

                sb.AppendLine(
                    $"[{Tag} まとめ 成形限界] 基準=待{F(base0.WaitSeconds, "F0")}s(被覆={Pct(baseCoverage)}, 欠測0換算深さ={F(baseDepthCov0, "F3")}mm, 有効深さ={F(baseDepthMean, "F3")}mm, 枝連続={Pct(baseBranchCont)}) / "
                    + $"判定基準: 被覆率-{F(CoverageDropThreshold * 100.0, "F1")}pt以上 または 深さ-{F(DepthDropRatioThreshold * 100.0, "F1")}%以上");
                sb.AppendLine(
                    $"[{Tag} まとめ 成形限界] 崩れ開始={overallText} | 初回低下水準: 被覆率={covDropText} / 欠測0換算深さ={d0DropText} / 有効深さ={dmDropText} / 枝連続率={branchDropText}");
                sb.AppendLine($"[{Tag} まとめ 推移] {progression}");
            }

            sb.AppendLine($"[{Tag} まとめ] 環境: GPU={SystemInfo.graphicsDeviceName} / API={SystemInfo.graphicsDeviceType} / Unity={Application.unityVersion}");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static bool IsFractionDrop(double baseline, double current, bool missingNow, double threshold)
        {
            if (!double.IsFinite(baseline)) return false;
            if (missingNow) return true;
            return double.IsFinite(current) && (baseline - current) >= threshold;
        }

        private static bool IsRelativeDepthDrop(double baseline, double current, bool missingNow, double dropRatio)
        {
            if (!double.IsFinite(baseline) || baseline <= 1e-6) return false;
            if (missingNow) return true;
            return double.IsFinite(current) && current <= baseline * (1.0 - dropRatio);
        }

        private static string FormatDropOnset(bool hasBaseline, ConditionResult firstDrop, double lastWait)
        {
            if (!hasBaseline) return "NA(基準なし)";
            if (firstDrop == null) return $"なし(待{F(lastWait, "F0")}sまで維持)";
            return $"待{F(firstDrop.WaitSeconds, "F0")}s";
        }

        private static string FormatThermalSnapshot(string label, PoolThermalSnapshot s)
        {
            return $"{label}(n={s.ParticleCount}, 台={F(s.BaseTempC, "F2")}℃): "
                + $"池平均={F(s.Pool.MeanTempC, "F2")}℃ 固化={Pct(s.Pool.SolidFraction)} | "
                + $"上層(n={s.UpperLayer.Count})={F(s.UpperLayer.MeanTempC, "F2")}℃ 固化={Pct(s.UpperLayer.SolidFraction)} | "
                + $"露出(n={s.ExposedSurface.Count})={F(s.ExposedSurface.MeanTempC, "F2")}℃ 固化={Pct(s.ExposedSurface.SolidFraction)} | "
                + $"下層(n={s.BottomLayer.Count})={F(s.BottomLayer.MeanTempC, "F2")}℃ 固化={Pct(s.BottomLayer.SolidFraction)} | "
                + $"印面内(n={s.Footprint.Count})={F(s.Footprint.MeanTempC, "F2")}℃ 固化={Pct(s.Footprint.SolidFraction)}";
        }

        private static string FormatWaitList()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < WaitSecondsList.Length; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append(F(WaitSecondsList[i], "F0"));
                sb.Append('s');
            }
            return sb.ToString();
        }

        private static bool UpdateProgress(string info, float progress)
        {
            if (Application.isBatchMode) return false;
            return EditorUtility.DisplayCancelableProgressBar(ProgressTitle, info, Mathf.Clamp01(progress));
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

        private static double PercentileSorted(List<double> sorted, double q)
        {
            if (sorted.Count == 0) return double.NaN;
            if (sorted.Count == 1) return sorted[0];
            double index = Math.Max(0.0, Math.Min(1.0, q)) * (sorted.Count - 1);
            int low = (int)Math.Floor(index);
            int high = Math.Min(sorted.Count - 1, low + 1);
            return sorted[low] + (sorted[high] - sorted[low]) * (index - low);
        }

        private static string F(double value, string format)
            => double.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string F(float value, string format)
            => float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string Pct(double fraction)
            => double.IsFinite(fraction) ? F(fraction * 100.0, "F1") + "%" : "NA";
    }
}
#endif
