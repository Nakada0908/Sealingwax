#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;
using Debug = UnityEngine.Debug;

namespace Sealingwax.Prototype
{
    // 項目172：計測側の押印が 1.4mm で止まる件の切り分け（計測とログの追加のみ・挙動変更なし）。
    // 項目166 と同一の標準条件（5粒 / Fine 0.50mm / Tenacious / Marble / ろうそく炉100℃ / 壁OFF / 待ち0s / 目標gap=1.1mm）で
    //   1) 通常条件 (normal)：一点注ぎ（PourScan OFF）
    //   2) 冷却凍結の対照条件 (thermal_frozen)：1) と完全同一の注ぎ完了状態から温度・熱交換を凍結して押印
    //   3) 広げ注ぎ条件 (spread_pour)：円軌道走査（PourScan ON, r=5.0mm, 周期2.5s）で注いでから押印
    // の3条件を測り、実gap・到達可否・押印step数・押印開始時の温度/実効粘度/池形状・停止理由と支持割合を記録する。
    // ソルバの定数・停止条件・シェーダー・実プレイ挙動は変更しない。新規 UAV なし。
    public static class WaxPressStopDiscriminationChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/計測（143〜172）/押印1.4mm停止の切り分け（172）";
        private const string Tag = "172";
        private const string ProgressTitle = "172 押印1.4mm停止の切り分け";

        private const double TickBudgetMs = 50.0;
        private const int MaxAsyncStepsPerTick = 8;

        // 項目166 と同一の標準条件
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

        // WaxFluid.compute:FindSolidStampHeight と同一のヒストグラム定義
        private const int HistogramBins = 256;
        private const float HistogramBinSize = 0.1f;

        private static IEnumerator<object> activeRun;

        private readonly struct ThermalRegionStats
        {
            public readonly int Count;
            public readonly double MeanTempC;
            public readonly double SolidFraction;
            public readonly double MeanViscosity;

            public ThermalRegionStats(int count, double meanTempC, double solidFraction, double meanViscosity)
            {
                Count = count;
                MeanTempC = meanTempC;
                SolidFraction = solidFraction;
                MeanViscosity = meanViscosity;
            }

            public static ThermalRegionStats Empty => new(0, double.NaN, double.NaN, double.NaN);
        }

        private readonly struct PoolSnapshot
        {
            public readonly int ParticleCount;
            public readonly float BaseTempC;
            public readonly ThermalRegionStats Pool;
            public readonly ThermalRegionStats UpperLayer;
            public readonly ThermalRegionStats ExposedSurface;
            public readonly ThermalRegionStats BottomLayer;
            public readonly ThermalRegionStats Footprint;
            public readonly int LiquidCount;
            public readonly double LiquidMeanViscosity;
            public readonly double ViscosityP50;
            public readonly double ViscosityP95;
            public readonly double ViscosityAtMeanTemp;
            public readonly float PoolPeakTopMm;
            public readonly float FootprintTopP50Mm;
            public readonly float FootprintTopP95Mm;
            public readonly float RadiusP50Mm;
            public readonly float RadiusP95Mm;
            public readonly float MeanXMm;
            public readonly float MeanZMm;

            public PoolSnapshot(
                int particleCount,
                float baseTempC,
                ThermalRegionStats pool,
                ThermalRegionStats upperLayer,
                ThermalRegionStats exposedSurface,
                ThermalRegionStats bottomLayer,
                ThermalRegionStats footprint,
                int liquidCount,
                double liquidMeanViscosity,
                double viscosityP50,
                double viscosityP95,
                double viscosityAtMeanTemp,
                float poolPeakTopMm,
                float footprintTopP50Mm,
                float footprintTopP95Mm,
                float radiusP50Mm,
                float radiusP95Mm,
                float meanXMm,
                float meanZMm)
            {
                ParticleCount = particleCount;
                BaseTempC = baseTempC;
                Pool = pool;
                UpperLayer = upperLayer;
                ExposedSurface = exposedSurface;
                BottomLayer = bottomLayer;
                Footprint = footprint;
                LiquidCount = liquidCount;
                LiquidMeanViscosity = liquidMeanViscosity;
                ViscosityP50 = viscosityP50;
                ViscosityP95 = viscosityP95;
                ViscosityAtMeanTemp = viscosityAtMeanTemp;
                PoolPeakTopMm = poolPeakTopMm;
                FootprintTopP50Mm = footprintTopP50Mm;
                FootprintTopP95Mm = footprintTopP95Mm;
                RadiusP50Mm = radiusP50Mm;
                RadiusP95Mm = radiusP95Mm;
                MeanXMm = meanXMm;
                MeanZMm = meanZMm;
            }
        }

        private readonly struct SupportHistogramSnapshot
        {
            public readonly int RequiredK;
            public readonly float GpuSolidStampHeightMm;
            public readonly float CpuSolidStampHeightMm;
            public readonly bool CheckedSolidStampHeight;
            public readonly bool UsedFixedPoolSurface;
            public readonly int StopBinIndex;
            public readonly int SupportAtStopBin;
            public readonly int SupportAboveCandidate;
            public readonly int SupportAboveTarget;
            public readonly int TotalPositiveSolid;
            public readonly int FootprintSolidCount;
            public readonly float ReferenceCandidateMm;

            public double SupportAtStopRatio => RequiredK > 0 ? SupportAtStopBin / (double)RequiredK : double.NaN;
            public double SupportAboveCandidateRatio => RequiredK > 0 ? SupportAboveCandidate / (double)RequiredK : double.NaN;
            public double SupportAboveTargetRatio => RequiredK > 0 ? SupportAboveTarget / (double)RequiredK : double.NaN;
            public double TotalPositiveRatio => RequiredK > 0 ? TotalPositiveSolid / (double)RequiredK : double.NaN;

            public SupportHistogramSnapshot(
                int requiredK,
                float gpuSolidStampHeightMm,
                float cpuSolidStampHeightMm,
                bool checkedSolidStampHeight,
                bool usedFixedPoolSurface,
                int stopBinIndex,
                int supportAtStopBin,
                int supportAboveCandidate,
                int supportAboveTarget,
                int totalPositiveSolid,
                int footprintSolidCount,
                float referenceCandidateMm)
            {
                RequiredK = requiredK;
                GpuSolidStampHeightMm = gpuSolidStampHeightMm;
                CpuSolidStampHeightMm = cpuSolidStampHeightMm;
                CheckedSolidStampHeight = checkedSolidStampHeight;
                UsedFixedPoolSurface = usedFixedPoolSurface;
                StopBinIndex = stopBinIndex;
                SupportAtStopBin = supportAtStopBin;
                SupportAboveCandidate = supportAboveCandidate;
                SupportAboveTarget = supportAboveTarget;
                TotalPositiveSolid = totalPositiveSolid;
                FootprintSolidCount = footprintSolidCount;
                ReferenceCandidateMm = referenceCandidateMm;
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

        private sealed class ConditionResult
        {
            public string Id;
            public string Label;
            public int TargetParticleCount;
            public int PouredCount;
            public int MeltSteps;
            public int PourSteps;
            public bool PourScanEnabled;
            public bool ThermalFrozen;
            public PoolSnapshot PourEnd;
            public PoolSnapshot PressStart;
            public PoolSnapshot PressEnd;
            public SupportHistogramSnapshot PressStartSupport;
            public SupportHistogramSnapshot? FirstStopSupport;
            public SupportHistogramSnapshot FinalSupport;
            public float PressStartPreviewLimitMm;
            public int PressSteps;
            public int PressBoostSteps;
            public bool ReachedTarget;
            public bool BlockedBySolid;
            public bool SupportStopTriggered;
            public string StopReason;
            public int? FirstStopStep;
            public float ActualGapMm;
            public WaxFluidSimulation.HeadStopBreakdown FinalBreakdown;
            public WaxPatternFormingOutcome FormingOutcome;
            public string FormingDetail;
            public LocalFillMetrics LocalFill;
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

            Debug.Log(
                $"[{Tag}] 計測開始: 標準条件（5粒 / Fine 0.50mm / Tenacious / Marble / ろうそく炉100℃ / 壁OFF / 待ち0s / 目標gap={F(TargetGap, "F2")}mm） "
                + "条件=normal / thermal_frozen / spread_pour");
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
            ComputeShader solver = null;
            WaxStampHead generatedHead = null;
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;

            try
            {
                solver = UnityEngine.Object.Instantiate(shader);
                WaxStampHead head = WaxStampHead.LoadSnowflake(out generatedHead);
                fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
                fluid.Initialize(solver);
                fluid.SetStampMode(WaxStampMode.Product, head);
                fluid.SetBaseKind(WaxBaseKind.Marble);
                fluid.SetWaxKind(WaxKind.Tenacious);
                fluid.SetFurnace(WaxFurnace.Candle);
                fluid.SetFluorineSpoon(false);
                fluid.SetSpoonWallAdhesionEnabled(false);
                fluid.SetContainerWallEnabled(false);
                fluid.SetColorExchange(0f, fluid.ColorStirringExchange);

                stage = new WaxMeltingStage(null, lit, fluid);
                var results = new List<ConditionResult>(3);

                // --- 準備A：一点注ぎ（normal / thermal_frozen で完全同一の注ぎ完了状態を共有） ---
                int pointTargetCount = 0;
                int pointMeltSteps = 0;
                int pointPourSteps = 0;
                bool pointCancelled = false;
                foreach (object _ in MeltAndPour(
                    fluid, stage, lit, pourScanEnabled: false,
                    progressLabel: "一点注ぎ準備", progressBase: 0.00f, progressSpan: 0.30f, tickWatch,
                    (targetCount, meltSteps, pourSteps) =>
                    {
                        pointTargetCount = targetCount;
                        pointMeltSteps = meltSteps;
                        pointPourSteps = pourSteps;
                    },
                    () => pointCancelled = true))
                {
                    yield return null;
                }
                if (pointCancelled) yield break;

                Require(fluid.CapturePouredWax(), $"[{Tag}] 一点注ぎ後の蝋が流出しませんでした。");
                int pointPouredCount = fluid.Count;
                var positionsBuffer = new Vector4[pointPouredCount];
                var thermalBuffer = new Vector4[pointPouredCount];

                // --- 条件1：通常条件 (normal) ---
                ConditionResult normalResult = null;
                bool cancelled = false;
                foreach (object _ in RunPressCondition(
                    id: "normal",
                    label: "通常(一点注ぎ・待ち0s)",
                    fluid, head, positionsBuffer, thermalBuffer,
                    targetParticleCount: pointTargetCount,
                    pouredCount: pointPouredCount,
                    meltSteps: pointMeltSteps,
                    pourSteps: pointPourSteps,
                    pourScanEnabled: false,
                    freezeThermal: false,
                    progressBase: 0.30f, progressSpan: 0.12f, tickWatch,
                    r => normalResult = r,
                    () => cancelled = true))
                {
                    yield return null;
                }
                if (cancelled) yield break;
                results.Add(normalResult);
                LogConditionDetail(normalResult);

                yield return null;
                tickWatch.Restart();

                // --- 条件2：冷却凍結の対照条件 (thermal_frozen) ---
                ConditionResult frozenResult = null;
                foreach (object _ in RunPressCondition(
                    id: "thermal_frozen",
                    label: "冷却凍結対照(一点注ぎ・温度固定・待ち0s)",
                    fluid, head, positionsBuffer, thermalBuffer,
                    targetParticleCount: pointTargetCount,
                    pouredCount: pointPouredCount,
                    meltSteps: pointMeltSteps,
                    pourSteps: pointPourSteps,
                    pourScanEnabled: false,
                    freezeThermal: true,
                    progressBase: 0.42f, progressSpan: 0.12f, tickWatch,
                    r => frozenResult = r,
                    () => cancelled = true))
                {
                    yield return null;
                }
                if (cancelled) yield break;
                results.Add(frozenResult);
                LogConditionDetail(frozenResult);

                yield return null;
                tickWatch.Restart();

                // --- 準備B：広げ注ぎ（PourScan ON、円軌道 r=5.0mm、周期2.5s） ---
                int spreadTargetCount = 0;
                int spreadMeltSteps = 0;
                int spreadPourSteps = 0;
                bool spreadCancelled = false;
                foreach (object _ in MeltAndPour(
                    fluid, stage, lit, pourScanEnabled: true,
                    progressLabel: "広げ注ぎ準備", progressBase: 0.54f, progressSpan: 0.30f, tickWatch,
                    (targetCount, meltSteps, pourSteps) =>
                    {
                        spreadTargetCount = targetCount;
                        spreadMeltSteps = meltSteps;
                        spreadPourSteps = pourSteps;
                    },
                    () => spreadCancelled = true))
                {
                    yield return null;
                }
                if (spreadCancelled) yield break;

                Require(fluid.CapturePouredWax(), $"[{Tag}] 広げ注ぎ後の蝋が流出しませんでした。");
                int spreadPouredCount = fluid.Count;
                if (positionsBuffer.Length < spreadPouredCount)
                {
                    positionsBuffer = new Vector4[spreadPouredCount];
                    thermalBuffer = new Vector4[spreadPouredCount];
                }

                // --- 条件3：広げ注ぎ条件 (spread_pour) ---
                ConditionResult spreadResult = null;
                foreach (object _ in RunPressCondition(
                    id: "spread_pour",
                    label: "広げ注ぎ(円走査r=5.0mm・待ち0s)",
                    fluid, head, positionsBuffer, thermalBuffer,
                    targetParticleCount: spreadTargetCount,
                    pouredCount: spreadPouredCount,
                    meltSteps: spreadMeltSteps,
                    pourSteps: spreadPourSteps,
                    pourScanEnabled: true,
                    freezeThermal: false,
                    progressBase: 0.84f, progressSpan: 0.16f, tickWatch,
                    r => spreadResult = r,
                    () => cancelled = true))
                {
                    yield return null;
                }
                if (cancelled) yield break;
                results.Add(spreadResult);
                LogConditionDetail(spreadResult);

                LogSummary(results, fluid.SolidStampMinSupport);
            }
            finally
            {
                fluid?.SetThermalFrozenForMeasurement(false);
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                stage?.Dispose();
                fluid?.Dispose();
                WaxStampHead.DestroyGenerated(generatedHead);
                if (solver != null) UnityEngine.Object.DestroyImmediate(solver);
            }
        }

        private static IEnumerable<object> MeltAndPour(
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            Shader lit,
            bool pourScanEnabled,
            string progressLabel,
            float progressBase,
            float progressSpan,
            Stopwatch tickWatch,
            Action<int, int, int> onComplete,
            Action onCancel)
        {
            _ = lit;
            fluid.SetThermalFrozenForMeasurement(false);
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Tenacious);
            fluid.SetFurnace(WaxFurnace.Candle);
            fluid.SetFluorineSpoon(false);
            fluid.SetSpoonWallAdhesionEnabled(false);
            fluid.SetContainerWallEnabled(false);
            fluid.SetPourScanEnabled(pourScanEnabled);
            fluid.SetColorExchange(0f, fluid.ColorStirringExchange);
            fluid.SetBubbleSeed(BubbleSeed);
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

            // フェーズ1：全溶融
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
                        $"{progressLabel}: 全溶融 ({fluid.Count}/{targetParticleCount}粒, {meltSteps}step)",
                        progressBase + progressSpan * 0.50f * (meltSteps / (float)MaxMeltSteps)))
                    {
                        Debug.Log($"[{Tag}] {progressLabel} の全溶融中に中断しました。");
                        onCancel();
                        yield break;
                    }
                    yield return null;
                    tickWatch.Restart();
                    stepsThisTick = 0;
                }
            }
            Require(beads.SolidGrams == 0m && fluid.Count == targetParticleCount,
                $"[{Tag}] {progressLabel}: {MaxMeltSteps} ステップ以内に全溶融しませんでした (solid={beads.SolidGrams}g, count={fluid.Count}/{targetParticleCount})。");

            yield return null;
            tickWatch.Restart();

            // フェーズ2：注ぎ（4.0s、炉から離れて加熱 OFF）
            int pourSteps = Mathf.RoundToInt(PourDuration / Dt);
            float angle = 0f;
            float offsetX = 0f;
            float offsetZ = 0f;
            stepsThisTick = 0;
            for (int step = 1; step <= pourSteps; step++)
            {
                float elapsed = step * Dt;
                float nextAngle = angle < MaxSpoonTiltDegrees
                    ? Mathf.Min(MaxSpoonTiltDegrees, SpoonTiltDegreesPerSecond * elapsed)
                    : angle;
                if (nextAngle > 0f) beads.Heating = false;

                Vector2 scan = pourScanEnabled && nextAngle > 0f
                    ? WaxFluidSimulation.ComputePourScanOffset(nextAngle, elapsed, enabled: true)
                    : Vector2.zero;

                if (nextAngle != angle || scan.x != offsetX || scan.y != offsetZ)
                {
                    angle = nextAngle;
                    offsetX = scan.x;
                    offsetZ = scan.y;
                    fluid.SetSpoonPose(angle, offsetX, offsetZ);
                }

                beads.Step(Dt, fluid.Kind, Emit);
                stage.StepBeadDrop(beads, Dt);
                fluid.SetSpoonTemperature(beads.SpoonTemperature);
                fluid.Step(false, RaisedHeight, 0f);
                stepsThisTick++;

                if (stepsThisTick >= MaxAsyncStepsPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                {
                    if (UpdateProgress(
                        $"{progressLabel}: 注ぎ t={F(elapsed, "F1")}s / {F(PourDuration, "F1")}s",
                        progressBase + progressSpan * (0.50f + 0.50f * (step / (float)pourSteps))))
                    {
                        Debug.Log($"[{Tag}] {progressLabel} の注ぎ中に中断しました。");
                        onCancel();
                        yield break;
                    }
                    yield return null;
                    tickWatch.Restart();
                    stepsThisTick = 0;
                }
            }

            yield return null;
            tickWatch.Restart();

            onComplete(targetParticleCount, meltSteps, pourSteps);
        }

        private static IEnumerable<object> RunPressCondition(
            string id,
            string label,
            WaxFluidSimulation fluid,
            WaxStampHead head,
            Vector4[] positionsBuffer,
            Vector4[] thermalBuffer,
            int targetParticleCount,
            int pouredCount,
            int meltSteps,
            int pourSteps,
            bool pourScanEnabled,
            bool freezeThermal,
            float progressBase,
            float progressSpan,
            Stopwatch tickWatch,
            Action<ConditionResult> onComplete,
            Action onCancel)
        {
            fluid.SetThermalFrozenForMeasurement(false);
            fluid.Reset();
            fluid.SetSpoonPose(0f, 0f, 0f);

            PoolSnapshot pourEndSnapshot = MeasurePoolSnapshot(fluid, positionsBuffer, thermalBuffer);

            if (freezeThermal)
            {
                fluid.SetThermalFrozenForMeasurement(true);
            }

            try
            {
                // 待ち 0 秒。押印開始直前の熱状態・実効粘度・支持ヒストグラムを取得
                PoolSnapshot pressStartSnapshot = MeasurePoolSnapshot(fluid, positionsBuffer, thermalBuffer);

                fluid.ReadPressStart(0f, 0f);
                float pressStartPreviewLimit = fluid.PreviewStampHeight(TargetGap, 0f, 0f);
                SupportHistogramSnapshot pressStartSupport = MeasureSupportHistogram(
                    fluid, head.Heightfield, positionsBuffer, thermalBuffer,
                    referenceCandidateMm: TargetGap,
                    gpuSolidStampHeightMm: fluid.LastSolidStampHeight,
                    checkedSolidStampHeight: true,
                    usedFixedPoolSurface: false);

                float height = RaisedHeight;
                int pressSteps = 0;
                int pressBoostSteps = 0;
                bool blockedBySolid = false;
                bool reachedTarget = false;
                bool everStopped = false;
                bool anyCheckedSupportStop = false;
                bool anyFixedPoolStop = false;
                int? firstStopStep = null;
                WaxFluidSimulation.HeadStopBreakdown? firstStopBreakdown = null;
                SupportHistogramSnapshot? firstStopSupport = null;
                int stagnantSteps = 0;
                float lastCandidate = RaisedHeight;
                int stepsThisTick = 0;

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
                    if (stopped)
                    {
                        everStopped = true;
                        if (fluid.LastStepUsedFixedPoolSurface) anyFixedPoolStop = true;
                        else if (fluid.LastStepCheckedSolidStampHeight) anyCheckedSupportStop = true;

                        if (!blockedBySolid && !firstStopBreakdown.HasValue)
                        {
                            firstStopStep = pressSteps;
                            firstStopBreakdown = fluid.CaptureHeadStopBreakdown(
                                candidate, nextHeight, TargetGap, 0f, 0f, blockedBySolid: true);
                            firstStopSupport = MeasureSupportHistogram(
                                fluid, head.Heightfield, positionsBuffer, thermalBuffer,
                                referenceCandidateMm: candidate,
                                gpuSolidStampHeightMm: fluid.LastSolidStampHeight,
                                checkedSolidStampHeight: fluid.LastStepCheckedSolidStampHeight,
                                usedFixedPoolSurface: fluid.LastStepUsedFixedPoolSurface);
                        }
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
                            $"[{id}] 押印降下中 gap={F(height, "F2")}mm ({pressSteps}step)",
                            progressBase + progressSpan * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap))))
                        {
                            Debug.Log($"[{Tag}] [{id}] 押印中に中断しました。");
                            onCancel();
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                bool finalUsedFixedPoolSurface = fluid.LastStepUsedFixedPoolSurface;
                bool finalCheckedSupport = fluid.LastStepCheckedSolidStampHeight;
                float finalGpuSolidHeight = fluid.LastSolidStampHeight;

                WaxFluidSimulation.HeadStopBreakdown finalBreakdown =
                    !reachedTarget && firstStopBreakdown.HasValue && Mathf.Abs(firstStopBreakdown.Value.StampHeight - height) <= 1e-4f
                        ? firstStopBreakdown.Value
                        : fluid.CaptureHeadStopBreakdown(lastCandidate, height, TargetGap, 0f, 0f, blockedBySolid);

                PoolSnapshot pressEndSnapshot = MeasurePoolSnapshot(fluid, positionsBuffer, thermalBuffer);
                SupportHistogramSnapshot finalSupport = MeasureSupportHistogram(
                    fluid, head.Heightfield, positionsBuffer, thermalBuffer,
                    referenceCandidateMm: lastCandidate,
                    gpuSolidStampHeightMm: finalGpuSolidHeight,
                    checkedSolidStampHeight: finalCheckedSupport,
                    usedFixedPoolSurface: finalUsedFixedPoolSurface);

                fluid.EvaluateProductForming(TargetGap);
                WaxPatternFormingOutcome outcome = fluid.PatternFormingOutcome;
                string formingDetail = fluid.PatternFormingResult.HasValue
                    ? fluid.PatternFormingResult.Value.ToString()
                    : "NA";
                LocalFillMetrics localFill = MeasureLocalFill(fluid.FormedStamp?.LocalFill, head.Heightfield);

                string stopReason;
                bool supportStopTriggered;
                if (reachedTarget)
                {
                    stopReason = "目標gap到達";
                    supportStopTriggered = false;
                }
                else if (finalUsedFixedPoolSurface || (everStopped && anyFixedPoolStop && !anyCheckedSupportStop))
                {
                    stopReason = "全固化キャッシュ停止";
                    supportStopTriggered = false;
                }
                else if (blockedBySolid || anyCheckedSupportStop)
                {
                    stopReason = "支持ベース停止(項目137)";
                    supportStopTriggered = true;
                }
                else
                {
                    stopReason = "上限step到達(未停滞)";
                    supportStopTriggered = false;
                }

                var result = new ConditionResult
                {
                    Id = id,
                    Label = label,
                    TargetParticleCount = targetParticleCount,
                    PouredCount = pouredCount,
                    MeltSteps = meltSteps,
                    PourSteps = pourSteps,
                    PourScanEnabled = pourScanEnabled,
                    ThermalFrozen = freezeThermal,
                    PourEnd = pourEndSnapshot,
                    PressStart = pressStartSnapshot,
                    PressEnd = pressEndSnapshot,
                    PressStartSupport = pressStartSupport,
                    FirstStopSupport = firstStopSupport,
                    FinalSupport = finalSupport,
                    PressStartPreviewLimitMm = pressStartPreviewLimit,
                    PressSteps = pressSteps,
                    PressBoostSteps = pressBoostSteps,
                    ReachedTarget = reachedTarget,
                    BlockedBySolid = blockedBySolid,
                    SupportStopTriggered = supportStopTriggered,
                    StopReason = stopReason,
                    FirstStopStep = firstStopStep,
                    ActualGapMm = height,
                    FinalBreakdown = finalBreakdown,
                    FormingOutcome = outcome,
                    FormingDetail = formingDetail,
                    LocalFill = localFill,
                };
                onComplete(result);
            }
            finally
            {
                if (freezeThermal) fluid.SetThermalFrozenForMeasurement(false);
            }
        }

        private static PoolSnapshot MeasurePoolSnapshot(
            WaxFluidSimulation fluid, Vector4[] positions, Vector4[] thermal)
        {
            fluid.ReadThermalSummary(false);
            int count = fluid.Count;
            if (count <= 0)
            {
                return new PoolSnapshot(
                    0, fluid.BaseTemperature,
                    ThermalRegionStats.Empty, ThermalRegionStats.Empty, ThermalRegionStats.Empty,
                    ThermalRegionStats.Empty, ThermalRegionStats.Empty,
                    0, double.NaN, double.NaN, double.NaN, double.NaN,
                    float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);
            }

            fluid.ReadParticleSnapshot(positions, thermal);
            float spacing = fluid.ParticleSpacing;
            float radius = fluid.CollisionRadius;
            float bottomLimitY = WaxFluidSimulation.DomainMin.y + radius + spacing;
            float stampRadiusSq = WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;

            var colMaxY = new Dictionary<Vector2Int, float>();
            var footprintColMaxTop = new Dictionary<Vector2Int, float>();
            var allViscosities = new List<double>(count);
            var radii = new List<float>(count);

            double poolTemp = 0.0, poolVisc = 0.0;
            int poolSolid = 0;
            int liquidCount = 0;
            double liquidVisc = 0.0;
            int exposedCount = 0, exposedSolid = 0;
            double exposedTemp = 0.0, exposedVisc = 0.0;
            int bottomCount = 0, bottomSolid = 0;
            double bottomTemp = 0.0, bottomVisc = 0.0;
            int footCount = 0, footSolid = 0;
            double footTemp = 0.0, footVisc = 0.0;
            double sumX = 0.0, sumZ = 0.0;
            float peakTop = float.NegativeInfinity;

            for (int i = 0; i < count; i++)
            {
                Vector4 p = positions[i];
                Vector4 t = thermal[i];
                bool isSolid = t.z > 0.5f;
                double visc = WaxThermalModel.ViscosityAt(t.x, fluid.Kind);
                float top = p.y + radius;
                float rSq = p.x * p.x + p.z * p.z;

                sumX += p.x;
                sumZ += p.z;
                if (top > peakTop) peakTop = top;
                allViscosities.Add(visc);
                radii.Add(Mathf.Sqrt(rSq));

                poolTemp += t.x;
                poolVisc += visc;
                if (isSolid)
                {
                    poolSolid++;
                }
                else
                {
                    liquidCount++;
                    liquidVisc += visc;
                }

                if (t.w >= 0.5f)
                {
                    exposedCount++;
                    exposedTemp += t.x;
                    exposedVisc += visc;
                    if (isSolid) exposedSolid++;
                }

                if (p.y <= bottomLimitY)
                {
                    bottomCount++;
                    bottomTemp += t.x;
                    bottomVisc += visc;
                    if (isSolid) bottomSolid++;
                }

                var cell = new Vector2Int(Mathf.FloorToInt(p.x / spacing), Mathf.FloorToInt(p.z / spacing));
                if (!colMaxY.TryGetValue(cell, out float existingMax) || p.y > existingMax)
                    colMaxY[cell] = p.y;

                if (rSq < stampRadiusSq)
                {
                    footCount++;
                    footTemp += t.x;
                    footVisc += visc;
                    if (isSolid) footSolid++;
                    if (!footprintColMaxTop.TryGetValue(cell, out float existingTop) || top > existingTop)
                        footprintColMaxTop[cell] = top;
                }
            }

            int upperCount = 0, upperSolid = 0;
            double upperTemp = 0.0, upperVisc = 0.0;
            for (int i = 0; i < count; i++)
            {
                Vector4 p = positions[i];
                var cell = new Vector2Int(Mathf.FloorToInt(p.x / spacing), Mathf.FloorToInt(p.z / spacing));
                if (p.y < colMaxY[cell] - spacing) continue;

                Vector4 t = thermal[i];
                double visc = WaxThermalModel.ViscosityAt(t.x, fluid.Kind);
                upperCount++;
                upperTemp += t.x;
                upperVisc += visc;
                if (t.z > 0.5f) upperSolid++;
            }

            allViscosities.Sort();
            radii.Sort();
            var footTops = new List<float>(footprintColMaxTop.Values);
            footTops.Sort();

            double meanTemp = poolTemp / count;
            double viscAtMeanTemp = WaxThermalModel.ViscosityAt((float)meanTemp, fluid.Kind);

            return new PoolSnapshot(
                count,
                fluid.BaseTemperature,
                MakeRegionStats(count, poolTemp, poolSolid, poolVisc),
                MakeRegionStats(upperCount, upperTemp, upperSolid, upperVisc),
                MakeRegionStats(exposedCount, exposedTemp, exposedSolid, exposedVisc),
                MakeRegionStats(bottomCount, bottomTemp, bottomSolid, bottomVisc),
                MakeRegionStats(footCount, footTemp, footSolid, footVisc),
                liquidCount,
                liquidCount > 0 ? liquidVisc / liquidCount : double.NaN,
                PercentileSorted(allViscosities, 0.50),
                PercentileSorted(allViscosities, 0.95),
                viscAtMeanTemp,
                peakTop,
                PercentileSorted(footTops, 0.50f),
                PercentileSorted(footTops, 0.95f),
                PercentileSorted(radii, 0.50f),
                PercentileSorted(radii, 0.95f),
                (float)(sumX / count),
                (float)(sumZ / count));
        }

        private static ThermalRegionStats MakeRegionStats(int count, double tempSum, int solidCount, double viscSum)
        {
            if (count <= 0) return ThermalRegionStats.Empty;
            return new ThermalRegionStats(count, tempSum / count, solidCount / (double)count, viscSum / count);
        }

        internal static string FormatMixedStop(WaxFluidSimulation fluid, Texture2D heightfield,
            Vector4[] positionsBeforeStep, int step, float candidate, float height, float target,
            WaxMixedBatchTrace trace, string stage)
        {
            // CaptureHeadStopBreakdown のプレビューは GPU の読み戻し値を更新する。
            float gpuHeight = fluid.LastStepCheckedSolidStampHeight ? fluid.LastSolidStampHeight : float.NaN;
            var breakdown = fluid.CaptureHeadStopBreakdown(candidate, height, target, 0f, 0f, blockedBySolid: true);
            var thermal = new Vector4[fluid.Count];
            var kinds = new uint[fluid.Count];
            // 移動後も温度と相は支持判定時の値を保持する。
            fluid.ThermalState.GetData(thermal, 0, 0, fluid.Count);
            fluid.ReadParticleKinds(kinds);
            var bins = new int[HistogramBins];
            var particles = new List<(int index, int bin)>();
            var support = MeasureSupportHistogram(fluid, heightfield, positionsBeforeStep, thermal,
                candidate, gpuHeight, fluid.LastStepCheckedSolidStampHeight, fluid.LastStepUsedFixedPoolSurface,
                target, bins, particles);

            var histogram = Enumerable.Range(0, bins.Length).Where(b => bins[b] > 0)
                .Select(b => $"{b}={bins[b]}");
            // 停止ビン以上の固体が支持を担う。同じ高さ帯の液体も比較用に集計する。
            var groups = particles.Where(p => p.bin >= support.StopBinIndex)
                .GroupBy(p => (kind: (WaxKind)kinds[p.index], liquid: thermal[p.index].z <= 0.5f))
                .Select(g => $"{g.Key.kind}/{(g.Key.liquid ? "液体" : "固体")}={g.Count()}"
                    + $"(平均{F(g.Average(p => thermal[p.index].x), "F2")}℃)");
            string region = support.StopBinIndex >= 0 ? "停止ビン以上" : "正値全体（支持不足）";
            var supportingIds = particles.Where(p => support.StopBinIndex >= 0 && p.bin >= support.StopBinIndex
                && thermal[p.index].z > 0.5f).Select(p => p.index);
            return breakdown.FormatLine($"[239b4 {stage} step={step} 目標={F(target, "F2")}mm]")
                + "\n" + FormatSupport("支持", support, target)
                + $"\nCPU固体ヒストグラム（0.1mm刻み、非空ビン=粒子数）[{string.Join(", ", histogram)}]"
                + $"\n{region}の種類・相（支持対象は固体）[{string.Join(", ", groups)}]"
                + "\n" + trace.Format(heightfield, positionsBeforeStep, height, step, supportingIds);
        }

        private static SupportHistogramSnapshot MeasureSupportHistogram(
            WaxFluidSimulation fluid,
            Texture2D heightfield,
            Vector4[] positions,
            Vector4[] thermal,
            float referenceCandidateMm,
            float gpuSolidStampHeightMm,
            bool checkedSolidStampHeight,
            bool usedFixedPoolSurface)
        {
            fluid.ReadThermalSummary(false);
            fluid.ReadParticleSnapshot(positions, thermal);
            return MeasureSupportHistogram(fluid, heightfield, positions, thermal, referenceCandidateMm,
                gpuSolidStampHeightMm, checkedSolidStampHeight, usedFixedPoolSurface, TargetGap,
                new int[HistogramBins], null);
        }

        // WaxFluid.compute:FindSolidStampHeight と同一の 256ビン × 0.1mm ヒストグラムを CPU 側で再構成する。
        private static SupportHistogramSnapshot MeasureSupportHistogram(
            WaxFluidSimulation fluid, Texture2D heightfield, Vector4[] positions, Vector4[] thermal,
            float referenceCandidateMm, float gpuSolidStampHeightMm, bool checkedSolidStampHeight,
            bool usedFixedPoolSurface, float targetGap, int[] histogram, List<(int index, int bin)> positiveParticles)
        {
            int count = fluid.Count;
            int requiredK = Math.Max(1, fluid.SolidStampMinSupport);
            if (count <= 0)
            {
                return new SupportHistogramSnapshot(
                    requiredK, gpuSolidStampHeightMm, 0f, checkedSolidStampHeight, usedFixedPoolSurface,
                    -1, 0, 0, 0, 0, 0, referenceCandidateMm);
            }

            float collisionRadius = fluid.CollisionRadius;
            float limit = WaxFluidSimulation.StampRadius + collisionRadius;
            float limitSq = limit * limit;
            int startIndex = Mathf.Clamp(fluid.MountedPartCount, 0, count);
            int totalPositive = 0;
            int footprintSolid = 0;
            int supportAboveCandidate = 0;
            int supportAboveTarget = 0;

            for (int i = startIndex; i < count; i++)
            {
                bool solid = thermal[i].z > 0.5f;
                if (!solid && positiveParticles == null) continue;
                Vector4 p = positions[i];
                if (p.w >= WaxFluidSimulation.OutsideTrayParticle) continue;
                float rSq = p.x * p.x + p.z * p.z;
                if (rSq >= limitSq) continue;

                if (solid) footprintSolid++;
                float recess = WaxStampHeightfield.Sample(heightfield, new Vector2(p.x, p.z));
                float zoneOffset = Mathf.Min(recess + WaxFluidSimulation.SolidStampZoneDepth, WaxFluidSimulation.StampThickness);
                float particleLimit = p.y + collisionRadius - zoneOffset;
                if (particleLimit <= 0f) continue;

                float scaled = Mathf.Clamp(
                    Mathf.Floor(particleLimit / HistogramBinSize),
                    0f,
                    HistogramBins - 1);
                positiveParticles?.Add((i, (int)scaled));
                if (!solid) continue;

                totalPositive++;
                if (particleLimit > referenceCandidateMm) supportAboveCandidate++;
                if (particleLimit > targetGap) supportAboveTarget++;
                histogram[(int)scaled]++;
            }

            int cumulative = 0;
            int stopBinIndex = -1;
            int supportAtStopBin = 0;
            float cpuSolidStampHeight = 0f;
            for (int b = HistogramBins - 1; b >= 0; b--)
            {
                cumulative += histogram[b];
                if (cumulative >= requiredK)
                {
                    stopBinIndex = b;
                    supportAtStopBin = cumulative;
                    cpuSolidStampHeight = (b + 1) * HistogramBinSize;
                    break;
                }
            }

            if (stopBinIndex < 0)
            {
                supportAtStopBin = cumulative;
            }

            return new SupportHistogramSnapshot(
                requiredK,
                gpuSolidStampHeightMm,
                cpuSolidStampHeight,
                checkedSolidStampHeight,
                usedFixedPoolSurface,
                stopBinIndex,
                supportAtStopBin,
                supportAboveCandidate,
                supportAboveTarget,
                totalPositive,
                footprintSolid,
                referenceCandidateMm);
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

        private static void LogConditionDetail(ConditionResult r)
        {
            string status = r.ReachedTarget ? "到達" : "停止";
            string firstStopText = r.FirstStopStep.HasValue ? r.FirstStopStep.Value.ToString(CultureInfo.InvariantCulture) : "NA";
            double deltaTemp = r.PressEnd.Pool.MeanTempC - r.PressStart.Pool.MeanTempC;
            string localFillText = r.LocalFill.HasLocalFill
                ? $"filled={Pct(r.LocalFill.FilledRatio)}({r.LocalFill.FilledTexels}/{r.LocalFill.TotalTexels}) full={Pct(r.LocalFill.FullRatio)}({r.LocalFill.FullTexels}/{r.LocalFill.TotalTexels}) meanDepth={F(r.LocalFill.MeanDepthMm, "F3")}mm"
                : "NA";

            var sb = new StringBuilder(2048);
            sb.AppendLine($"[{Tag} {r.Id}] {r.Label} / scan={r.PourScanEnabled} / freezeThermal={r.ThermalFrozen} / 捕捉={r.PouredCount}/{r.TargetParticleCount}粒 (溶融={r.MeltSteps}step, 注ぎ={r.PourSteps}step)");
            sb.AppendLine($"[{Tag} {r.Id}] {FormatSnapshot("注ぎ直後", r.PourEnd)}");
            sb.AppendLine($"[{Tag} {r.Id}] {FormatSnapshot("押印開始", r.PressStart)}");
            sb.AppendLine($"[{Tag} {r.Id}] {FormatSnapshot("押印終了", r.PressEnd)} / ΔT={F(deltaTemp, "+0.00;-0.00;0.00")}℃");
            sb.AppendLine(
                $"[{Tag} {r.Id}] 押印={status} 停止理由={r.StopReason} 支持停止発火={r.SupportStopTriggered} "
                + $"steps={r.PressSteps}(boost={r.PressBoostSteps}) 実gap={F(r.ActualGapMm, "F4")}mm "
                + $"(目標={F(TargetGap, "F2")}mm, 開始PreviewLimit={F(r.PressStartPreviewLimitMm, "F4")}mm, 初回停止step={firstStopText})");
            sb.AppendLine($"[{Tag} {r.Id}] {FormatSupport("押印開始時支持", r.PressStartSupport)}");
            if (r.FirstStopSupport.HasValue)
                sb.AppendLine($"[{Tag} {r.Id}] {FormatSupport("初回停止時支持", r.FirstStopSupport.Value)}");
            else
                sb.AppendLine($"[{Tag} {r.Id}] 初回停止時支持: NA (停止なし)");
            sb.AppendLine($"[{Tag} {r.Id}] {FormatSupport("最終時点支持", r.FinalSupport)}");
            sb.AppendLine(r.FinalBreakdown.FormatLine($"[{Tag} {r.Id} 停止内訳]"));
            sb.AppendLine($"[{Tag} {r.Id} 成形] outcome={r.FormingOutcome} ({r.FormingDetail}) / LocalFill: {localFillText}");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static void LogSummary(List<ConditionResult> results, int requiredK)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine(
                $"[{Tag} まとめ] 条件: 5粒 / Fine 0.50mm / Tenacious / Marble / ろうそく炉100℃ / 壁OFF / 待ち0s / 目標gap={F(TargetGap, "F2")}mm / K={requiredK} "
                + "(上層=列topから1粒子間隔以内 / 支持割合=ヒストグラム累積支持数または候補超過数 / K)");
            sb.AppendLine(
                "condition | freeze | scan | actual_gap(mm) | reached | steps | stop_reason | support_stop | "
                + "start_mean(C) | start_top(C) | end_mean(C) | dT(C) | start_mu_mean | start_mu_liq | start_mu_p50 | start_mu_p95 | "
                + "start_solid(%) | stop_support/K | cand_support/K | >1.1_support/K | pos_solid/K | peak_top(mm) | r_p95(mm) | outcome");
            for (int i = 0; i < results.Count; i++)
            {
                ConditionResult r = results[i];
                SupportHistogramSnapshot keySupport = r.FirstStopSupport ?? r.FinalSupport;
                double deltaTemp = r.PressEnd.Pool.MeanTempC - r.PressStart.Pool.MeanTempC;
                sb.AppendLine(
                    $"{r.Id,-14} | {(r.ThermalFrozen ? "ON" : "OFF"),-6} | {(r.PourScanEnabled ? "ON" : "OFF"),-4} | "
                    + $"{F(r.ActualGapMm, "F4"),14} | {(r.ReachedTarget ? "Y" : "N"),-7} | {r.PressSteps,5} | "
                    + $"{r.StopReason} | {(r.SupportStopTriggered ? "Y" : "N"),-12} | "
                    + $"{F(r.PressStart.Pool.MeanTempC, "F2"),13} | {F(r.PressStart.UpperLayer.MeanTempC, "F2"),12} | "
                    + $"{F(r.PressEnd.Pool.MeanTempC, "F2"),11} | {F(deltaTemp, "+0.00;-0.00;0.00"),5} | "
                    + $"{F(r.PressStart.Pool.MeanViscosity, "F4"),13} | {F(r.PressStart.LiquidMeanViscosity, "F4"),12} | "
                    + $"{F(r.PressStart.ViscosityP50, "F4"),12} | {F(r.PressStart.ViscosityP95, "F4"),12} | "
                    + $"{F(r.PressStart.Pool.SolidFraction * 100.0, "F1"),14} | "
                    + $"{keySupport.SupportAtStopBin}/{keySupport.RequiredK}({Pct(keySupport.SupportAtStopRatio)}) | "
                    + $"{keySupport.SupportAboveCandidate}/{keySupport.RequiredK}({Pct(keySupport.SupportAboveCandidateRatio)}) | "
                    + $"{keySupport.SupportAboveTarget}/{keySupport.RequiredK}({Pct(keySupport.SupportAboveTargetRatio)}) | "
                    + $"{keySupport.TotalPositiveSolid}/{keySupport.RequiredK}({Pct(keySupport.TotalPositiveRatio)}) | "
                    + $"{F(r.PressStart.PoolPeakTopMm, "F3"),12} | {F(r.PressStart.RadiusP95Mm, "F3"),9} | {r.FormingOutcome}");
            }
            sb.AppendLine($"[{Tag} まとめ] 環境: GPU={SystemInfo.graphicsDeviceName} / API={SystemInfo.graphicsDeviceType} / Unity={Application.unityVersion}");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static string FormatSnapshot(string label, PoolSnapshot s)
        {
            return $"{label}(n={s.ParticleCount}, 台={F(s.BaseTempC, "F2")}℃): "
                + $"池平均={F(s.Pool.MeanTempC, "F2")}℃ 固化={Pct(s.Pool.SolidFraction)} μ平均={F(s.Pool.MeanViscosity, "F4")} "
                + $"μ液体(n={s.LiquidCount})={F(s.LiquidMeanViscosity, "F4")} μ(p50/p95)={F(s.ViscosityP50, "F4")}/{F(s.ViscosityP95, "F4")} μ(T平均)={F(s.ViscosityAtMeanTemp, "F4")} | "
                + $"上面(n={s.UpperLayer.Count})={F(s.UpperLayer.MeanTempC, "F2")}℃ 固化={Pct(s.UpperLayer.SolidFraction)} μ={F(s.UpperLayer.MeanViscosity, "F4")} | "
                + $"露出(n={s.ExposedSurface.Count})={F(s.ExposedSurface.MeanTempC, "F2")}℃ 固化={Pct(s.ExposedSurface.SolidFraction)} | "
                + $"印面内(n={s.Footprint.Count})={F(s.Footprint.MeanTempC, "F2")}℃ 固化={Pct(s.Footprint.SolidFraction)} μ={F(s.Footprint.MeanViscosity, "F4")} | "
                + $"下層(n={s.BottomLayer.Count})={F(s.BottomLayer.MeanTempC, "F2")}℃ 固化={Pct(s.BottomLayer.SolidFraction)} | "
                + $"形状 peak={F(s.PoolPeakTopMm, "F3")}mm top(p50/p95)={F(s.FootprintTopP50Mm, "F3")}/{F(s.FootprintTopP95Mm, "F3")}mm r(p50/p95)={F(s.RadiusP50Mm, "F3")}/{F(s.RadiusP95Mm, "F3")}mm center=({F(s.MeanXMm, "F2")},{F(s.MeanZMm, "F2")})mm";
        }

        private static string FormatSupport(string label, SupportHistogramSnapshot s, float targetGap = TargetGap)
        {
            string binText = s.StopBinIndex >= 0
                ? $"bin{s.StopBinIndex}({F(s.StopBinIndex * HistogramBinSize, "F1")}-{F((s.StopBinIndex + 1) * HistogramBinSize, "F1")}mm)"
                : "none";
            return $"{label}: gpuH={F(s.GpuSolidStampHeightMm, "F4")}mm cpuH={F(s.CpuSolidStampHeightMm, "F4")}mm "
                + $"checked={s.CheckedSolidStampHeight} fixedPool={s.UsedFixedPoolSurface} stopBin={binText} | "
                + $"stop支持={s.SupportAtStopBin}/{s.RequiredK}({Pct(s.SupportAtStopRatio)}) "
                + $"cand({F(s.ReferenceCandidateMm, "F3")}mm)超過={s.SupportAboveCandidate}/{s.RequiredK}({Pct(s.SupportAboveCandidateRatio)}) "
                + $">{F(targetGap, "F1")}mm={s.SupportAboveTarget}/{s.RequiredK}({Pct(s.SupportAboveTargetRatio)}) "
                + $"正値固化={s.TotalPositiveSolid}/{s.RequiredK}({Pct(s.TotalPositiveRatio)}) (印面内固化={s.FootprintSolidCount})";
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
