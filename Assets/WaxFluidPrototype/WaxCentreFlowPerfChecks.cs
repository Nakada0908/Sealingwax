#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;
using Debug = UnityEngine.Debug;

namespace Sealingwax.Prototype
{
    // 項目161：中心集中と melting 相カクつきの再現計測（へら＋棒、Fine 0.50mm × 8粒 = 27,000粒子）。
    // 計測専用。ソルバ・デモ・既定値は一切変更しない。新規 UAV なし。
    public static class WaxCentreFlowPerfChecks
    {
        private const string Menu = "シーリングワックス/検証/161 中心集中とカクつき計測";
        private const string Tag = "161";

        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const int StepsPerSecond = 120;
        private const int StirDurationSeconds = 30;
        private const int StirDurationSteps = StirDurationSeconds * StepsPerSecond;
        private const int MaxStepsPerFrame = 8; // WaxFluidDemo.MaxStepsPerFrame と同値
        private const float StirringSpeed = WaxFluidDemo.DefaultStirringSpeed;
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight;
        private const int BubbleSeed = 6202;

        // 描画設定（WaxFluidDemo / 項目143 と同じ固定カメラ）
        private const int ViewportWidth = 1280;
        private const int ViewportHeight = 720;
        private const float CameraOrthoSize = 32f;

        // 溶融準備フェーズ（全溶融まで加熱のみ）
        private const int MeltStepsPerTick = 12;
        private const int MaxMeltSteps = 3000; // 安全上限（25.0s）

        // 中心集中・近傍数の定義
        private const float CentreRadiusMm = 5.0f;
        private const float CentreRadiusSqMm = CentreRadiusMm * CentreRadiusMm;
        private const int SampleParticleCount = 512;

        private const double FrameBudgetBaseDelta = 1.0 / 60.0;

        // 8粒パレット（多色にして colorIsUniform == false とし、混色パスも動作させる）
        private static readonly int[] EightBeadPaletteIndices =
        {
            WaxParticleColor.RedIndex,
            WaxParticleColor.RedIndex,
            WaxParticleColor.GoldIndex,
            WaxParticleColor.GoldIndex,
            WaxParticleColor.GoldIndex,
            WaxParticleColor.RedIndex,
            WaxParticleColor.GoldIndex,
            WaxParticleColor.GoldIndex,
        };

        private static readonly (WaxStirrerShape shape, string label)[] Conditions =
        {
            (WaxStirrerShape.Spatula, "へら"),
            (WaxStirrerShape.Rod, "棒"),
        };

        private static IEnumerator<object> activeRun;

        private sealed class LoadAccumulator
        {
            public readonly List<int> Steps = new();
            public readonly List<double> FrameMs = new();

            public int Count => FrameMs.Count;

            public void Clear()
            {
                Steps.Clear();
                FrameMs.Clear();
            }

            public void Record(int steps, double frameMs)
            {
                Steps.Add(steps);
                FrameMs.Add(frameMs);
            }

            public LoadSummary Summarize()
            {
                int n = FrameMs.Count;
                if (n == 0)
                {
                    return new LoadSummary(0, double.NaN, double.NaN, double.NaN, double.NaN, 0, 0);
                }

                double stepSum = 0.0;
                int stepMax = 0;
                int cappedCount = 0;
                double frameSumMs = 0.0;
                var sortedFrames = new List<double>(FrameMs);

                for (int i = 0; i < n; i++)
                {
                    int s = Steps[i];
                    stepSum += s;
                    if (s > stepMax) stepMax = s;
                    if (s >= MaxStepsPerFrame) cappedCount++;
                    frameSumMs += FrameMs[i];
                }

                sortedFrames.Sort();
                double frameAvg = frameSumMs / n;
                double frameP95 = PercentileSorted(sortedFrames, 0.95);
                double avgFps = frameSumMs > 0.0 ? 1000.0 * n / frameSumMs : double.NaN;
                double stepAvg = stepSum / n;
                return new LoadSummary(n, avgFps, frameAvg, frameP95, stepAvg, stepMax, cappedCount);
            }
        }

        private readonly struct LoadSummary
        {
            public readonly int Frames;
            public readonly double AvgFps;
            public readonly double FrameAvgMs;
            public readonly double FrameP95Ms;
            public readonly double StepAvg;
            public readonly int StepMax;
            public readonly int CappedCount;

            public LoadSummary(
                int frames,
                double avgFps,
                double frameAvgMs,
                double frameP95Ms,
                double stepAvg,
                int stepMax,
                int cappedCount)
            {
                Frames = frames;
                AvgFps = avgFps;
                FrameAvgMs = frameAvgMs;
                FrameP95Ms = frameP95Ms;
                StepAvg = stepAvg;
                StepMax = stepMax;
                CappedCount = cappedCount;
            }
        }

        private readonly struct SpatialSample
        {
            public readonly int TotalCount;
            public readonly int InSpoonCount;
            public readonly int CentreCount;
            public readonly double CentrePercent;
            public readonly int NeighborMax;
            public readonly double NeighborAvg;
            public readonly int CandidateMax;
            public readonly int MaxCellCount;

            public SpatialSample(
                int totalCount,
                int inSpoonCount,
                int centreCount,
                int neighborMax,
                double neighborAvg,
                int candidateMax,
                int maxCellCount)
            {
                TotalCount = totalCount;
                InSpoonCount = inSpoonCount;
                CentreCount = centreCount;
                CentrePercent = inSpoonCount > 0 ? 100.0 * centreCount / inSpoonCount : double.NaN;
                NeighborMax = neighborMax;
                NeighborAvg = neighborAvg;
                CandidateMax = candidateMax;
                MaxCellCount = maxCellCount;
            }
        }

        private readonly struct ProbeSample
        {
            public readonly double UnsplitStepMs;
            public readonly double PassSumMs;
            public readonly double DensityPbfMs;
            public readonly double ViscosityMs;
            public readonly double TemperatureMs;
            public readonly double ColorExchangeMs;
            public readonly double OtherPhysicsMs;
            public readonly double RenderFrameMs;

            public ProbeSample(
                double unsplitStepMs,
                WaxFluidSimulation.StepPassTiming timing,
                double renderFrameMs)
            {
                UnsplitStepMs = unsplitStepMs;
                PassSumMs = timing.SumMs;
                DensityPbfMs = timing.DensityPbfMs;
                ViscosityMs = timing.ViscosityMs;
                TemperatureMs = timing.TemperatureMs;
                ColorExchangeMs = timing.ColorExchangeMs;
                OtherPhysicsMs = timing.OtherPhysicsMs;
                RenderFrameMs = renderFrameMs;
            }
        }

        private sealed class ProbeAccumulator
        {
            public int Count;
            private double unsplitSum;
            private double passSum;
            private double densitySum;
            private double viscositySum;
            private double temperatureSum;
            private double colorSum;
            private double otherSum;
            private double renderSum;

            public void Record(ProbeSample s)
            {
                Count++;
                unsplitSum += s.UnsplitStepMs;
                passSum += s.PassSumMs;
                densitySum += s.DensityPbfMs;
                viscositySum += s.ViscosityMs;
                temperatureSum += s.TemperatureMs;
                colorSum += s.ColorExchangeMs;
                otherSum += s.OtherPhysicsMs;
                renderSum += s.RenderFrameMs;
            }

            public double AvgUnsplitMs => Count > 0 ? unsplitSum / Count : double.NaN;
            public double AvgPassSumMs => Count > 0 ? passSum / Count : double.NaN;
            public double AvgDensityMs => Count > 0 ? densitySum / Count : double.NaN;
            public double AvgViscosityMs => Count > 0 ? viscositySum / Count : double.NaN;
            public double AvgTemperatureMs => Count > 0 ? temperatureSum / Count : double.NaN;
            public double AvgColorMs => Count > 0 ? colorSum / Count : double.NaN;
            public double AvgOtherMs => Count > 0 ? otherSum / Count : double.NaN;
            public double AvgRenderMs => Count > 0 ? renderSum / Count : double.NaN;
        }

        private sealed class CpuSpatialGrid
        {
            private readonly Vector3 domainMin;
            private readonly Vector3Int gridSize;
            private readonly float supportSq;
            private readonly float inverseSupport;
            private readonly int[] cellHeads;
            private readonly int[] cellCounts;
            private readonly int[] next;
            private readonly List<int> occupiedCells = new();

            public CpuSpatialGrid(Vector3 domainMin, Vector3Int gridSize, float support, int capacity)
            {
                this.domainMin = domainMin;
                this.gridSize = gridSize;
                supportSq = support * support;
                inverseSupport = 1f / support;
                int totalCells = gridSize.x * gridSize.y * gridSize.z;
                cellHeads = new int[totalCells];
                cellCounts = new int[totalCells];
                Array.Fill(cellHeads, -1);
                next = new int[capacity];
            }

            private Vector3Int CellOf(Vector3 p)
            {
                int cx = Mathf.Clamp(Mathf.FloorToInt((p.x - domainMin.x) * inverseSupport), 0, gridSize.x - 1);
                int cy = Mathf.Clamp(Mathf.FloorToInt((p.y - domainMin.y) * inverseSupport), 0, gridSize.y - 1);
                int cz = Mathf.Clamp(Mathf.FloorToInt((p.z - domainMin.z) * inverseSupport), 0, gridSize.z - 1);
                return new Vector3Int(cx, cy, cz);
            }

            private int Flatten(int x, int y, int z) => x + gridSize.x * (y + gridSize.y * z);

            public SpatialSample Measure(Vector4[] positions, int count, Matrix4x4 worldToSpoon, int sampleCount)
            {
                if (count <= 0)
                {
                    return new SpatialSample(0, 0, 0, 0, double.NaN, 0, 0);
                }

                occupiedCells.Clear();
                int maxCell = 0;
                int inSpoonCount = 0;
                int centreCount = 0;

                for (int i = 0; i < count; i++)
                {
                    Vector4 p = positions[i];
                    if (p.w < 0.5f)
                    {
                        inSpoonCount++;
                        Vector3 local = worldToSpoon.MultiplyPoint3x4(new Vector3(p.x, p.y, p.z));
                        float rSq = local.x * local.x + local.z * local.z;
                        if (rSq <= CentreRadiusSqMm) centreCount++;
                    }

                    Vector3Int c = CellOf(new Vector3(p.x, p.y, p.z));
                    int flat = Flatten(c.x, c.y, c.z);
                    int head = cellHeads[flat];
                    if (head < 0) occupiedCells.Add(flat);
                    next[i] = head;
                    cellHeads[flat] = i;
                    int cellCount = cellCounts[flat] + 1;
                    cellCounts[flat] = cellCount;
                    if (cellCount > maxCell) maxCell = cellCount;
                }

                int samples = Math.Min(sampleCount, count);
                int nbrMax = 0;
                long nbrSum = 0;
                int candMax = 0;

                for (int s = 0; s < samples; s++)
                {
                    int idx = (int)((long)s * count / samples);
                    Vector4 pv = positions[idx];
                    float px = pv.x;
                    float py = pv.y;
                    float pz = pv.z;
                    Vector3Int center = CellOf(new Vector3(px, py, pz));
                    int minX = Math.Max(0, center.x - 1);
                    int maxX = Math.Min(gridSize.x - 1, center.x + 1);
                    int minY = Math.Max(0, center.y - 1);
                    int maxY = Math.Min(gridSize.y - 1, center.y + 1);
                    int minZ = Math.Max(0, center.z - 1);
                    int maxZ = Math.Min(gridSize.z - 1, center.z + 1);

                    int nbrCount = 0;
                    int candCount = 0;

                    for (int z = minZ; z <= maxZ; z++)
                    for (int y = minY; y <= maxY; y++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        int flat = Flatten(x, y, z);
                        candCount += cellCounts[flat];
                        int j = cellHeads[flat];
                        while (j >= 0)
                        {
                            if (j != idx)
                            {
                                Vector4 qv = positions[j];
                                float dx = px - qv.x;
                                float dy = py - qv.y;
                                float dz = pz - qv.z;
                                float d2 = dx * dx + dy * dy + dz * dz;
                                if (d2 < supportSq) nbrCount++;
                            }
                            j = next[j];
                        }
                    }

                    if (nbrCount > nbrMax) nbrMax = nbrCount;
                    nbrSum += nbrCount;
                    if (candCount > candMax) candMax = candCount;
                }

                for (int i = 0; i < occupiedCells.Count; i++)
                {
                    int flat = occupiedCells[i];
                    cellHeads[flat] = -1;
                    cellCounts[flat] = 0;
                }

                double nbrAvg = samples > 0 ? nbrSum / (double)samples : double.NaN;
                return new SpatialSample(count, inSpoonCount, centreCount, nbrMax, nbrAvg, candMax, maxCell);
            }
        }

        private sealed class ConditionResult
        {
            public string Label;
            public int ParticleCount;
            public float NeighborSupportMm;
            public int MeltSteps;
            public LoadSummary TotalLoad;
            public int SlowestSecond;
            public double SlowestSecondFps = double.NaN;
            public double SlowestSecondP95Ms = double.NaN;
            public SpatialSample StartSpatial;
            public SpatialSample EndSpatial;
            public double MaxCentrePercent = double.NaN;
            public int MaxCentreSecond;
            public int PeakNeighborMax;
            public int PeakNeighborSecond;
            public int PeakMaxCell;
            public int PeakMaxCellSecond;
            public ProbeAccumulator Probes = new();
            public float EndSpoonTemp;
            public float EndWaxTemp;
            public float EndSolidPercent;
            public bool Completed;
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

            Debug.Log($"[{Tag}] 計測開始: Fine 0.50mm / 8粒(27,000粒子) / Tenacious / Candle(100℃) / へら→棒 各{StirDurationSeconds}s / {ViewportWidth}x{ViewportHeight}");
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
            var host = new GameObject($"{Tag} 計測カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var lightObject = new GameObject($"{Tag} 計測ライト", typeof(Light)) { hideFlags = HideFlags.HideAndDontSave };
            lightObject.transform.SetParent(host.transform, false);
            var stageParent = new GameObject($"{Tag} 計測ステージ") { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(ViewportWidth, ViewportHeight, 24, RenderTextureFormat.ARGB32);
            ComputeShader solver = null;

            try
            {
                solver = UnityEngine.Object.Instantiate(shader);
                var camera = host.GetComponent<Camera>();
                UniversalRenderPipeline.SingleCameraRequest request = ConfigureCamera(camera, target);
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{Tag}] URP の描画リクエストに対応していません。");

                Light key = lightObject.GetComponent<Light>();
                key.type = LightType.Directional;
                key.intensity = 1.35f;
                lightObject.transform.rotation = Quaternion.Euler(48f, -35f, 0f);

                var results = new List<ConditionResult>(Conditions.Length);
                for (int c = 0; c < Conditions.Length; c++)
                {
                    (WaxStirrerShape shape, string label) = Conditions[c];
                    var result = new ConditionResult { Label = label };
                    foreach (object step in RunSingleCondition(
                        solver, lit, camera, request, target, stageParent.transform,
                        shape, label, c, Conditions.Length, result))
                    {
                        yield return step;
                    }
                    if (!result.Completed) yield break;
                    results.Add(result);
                }

                LogFinalSummary(results);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                if (solver != null) UnityEngine.Object.DestroyImmediate(solver);
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }
                if (stageParent != null) UnityEngine.Object.DestroyImmediate(stageParent);
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static IEnumerable<object> RunSingleCondition(
            ComputeShader solver,
            Shader lit,
            Camera camera,
            UniversalRenderPipeline.SingleCameraRequest request,
            RenderTexture target,
            Transform stageParent,
            WaxStirrerShape shape,
            string label,
            int conditionIndex,
            int conditionCount,
            ConditionResult result)
        {
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;
            WaxDensityFieldRenderer density = null;

            try
            {
                fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
                fluid.Initialize(solver);
                fluid.SetBaseKind(WaxBaseKind.Marble);
                fluid.ResetMelting();
                fluid.SetWaxKind(WaxKind.Tenacious);
                fluid.SetFurnace(WaxFurnace.Candle);
                fluid.SetFluorineSpoon(false);
                fluid.SetSpoonWallAdhesionEnabled(false);
                fluid.SetSpoonSpillEnabled(false);
                fluid.SetContainerWallEnabled(false);
                fluid.SetColorExchange(0f, fluid.ColorStirringExchange);
                fluid.SetBubbleSeed(BubbleSeed);
                fluid.SetStirrerShape(shape);

                stage = new WaxMeltingStage(stageParent, lit, fluid);
                stage.ResetTools();

                var beads = new WaxBeadMelting(fluid.PortionsPerBead)
                {
                    TemperatureLimit = fluid.TemperatureLimit,
                };
                Require(beads.AddBatch(paletteIndices: EightBeadPaletteIndices),
                    $"[{Tag}] {label}: 8粒バッチの準備に失敗しました。");
                int expectedParticles = 8 * WaxBeadMelting.FineParticlesPerBead;
                Require(beads.BatchParticleCount == expectedParticles,
                    $"[{Tag}] {label}: 粒子数想定外 {beads.BatchParticleCount} != {expectedParticles}");
                stage.BeginBeadDrop(beads);
                beads.Heating = true;

                Func<int, int, int, bool> emit = (bead, first, count) =>
                    stage.Emit(bead, first, count, beads.Temperature, beads);

                density = new WaxDensityFieldRenderer(camera, fluid)
                {
                    Enabled = true,
                    UseMatteRim = true,
                };
                Require(density.Error == null, $"[{Tag}] {label}: 密度レンダラーの初期化に失敗しました: {density.Error}");
                density.SetPressedSurface(null, 0f, 0f, fluid.GrooveWidth, 0f);
                density.MatteStamp = Vector4.zero;

                int targetParticleCount = beads.BatchParticleCount;
                result.ParticleCount = targetParticleCount;
                result.NeighborSupportMm = fluid.NeighborSupport;

                float baseProgress = conditionIndex / (float)conditionCount;
                float sliceProgress = 1f / conditionCount;

                // --- フェーズ 1：加熱して全溶融（攪拌オフ） ---
                int meltSteps = 0;
                while ((beads.SolidGrams > 0m || fluid.Count < targetParticleCount) && meltSteps < MaxMeltSteps)
                {
                    int batchLimit = Mathf.Min(MeltStepsPerTick, MaxMeltSteps - meltSteps);
                    for (int i = 0; i < batchLimit && (beads.SolidGrams > 0m || fluid.Count < targetParticleCount); i++)
                    {
                        AdvanceOneStep(fluid, stage, beads, emit, stirring: false, profilePasses: false);
                        meltSteps++;
                    }
                    float frac = meltSteps / (float)MaxMeltSteps;
                    if (UpdateProgress(
                        $"[{conditionIndex + 1}/{conditionCount} {label}] 全溶融準備中 ({fluid.Count}/{targetParticleCount}粒, {meltSteps}step)",
                        baseProgress + sliceProgress * (0.15f * frac)))
                    {
                        Debug.Log($"[{Tag}] {label}: 全溶融準備中に中断しました。");
                        yield break;
                    }
                    yield return null;
                }
                Require(beads.SolidGrams == 0m && fluid.Count == targetParticleCount,
                    $"[{Tag}] {label}: {MaxMeltSteps} ステップ以内に全溶融しませんでした (solid={beads.SolidGrams}g, count={fluid.Count}/{targetParticleCount})。");
                result.MeltSteps = meltSteps;

                var positionBuffer = new Vector4[targetParticleCount];
                var spatialGrid = new CpuSpatialGrid(
                    WaxFluidSimulation.DomainMin,
                    fluid.GridSize,
                    fluid.NeighborSupport,
                    targetParticleCount);

                // --- 開始時 (t=00s) スナップショット ---
                fluid.ReadThermalSummary(false);
                fluid.Positions.GetData(positionBuffer, 0, 0, fluid.Count);
                SpatialSample startSpatial = spatialGrid.Measure(
                    positionBuffer, fluid.Count, fluid.SpoonToWorld.inverse, SampleParticleCount);
                result.StartSpatial = startSpatial;
                result.MaxCentrePercent = startSpatial.CentrePercent;
                result.MaxCentreSecond = 0;
                result.PeakNeighborMax = startSpatial.NeighborMax;
                result.PeakNeighborSecond = 0;
                result.PeakMaxCell = startSpatial.MaxCellCount;
                result.PeakMaxCellSecond = 0;

                Debug.Log(
                    $"[{Tag} {label} t=00s] 全溶融完了(meltSteps={meltSteps}) | "
                    + $"温度 スプーン={F(beads.SpoonTemperature, "F1")}℃ 蝋平均={F(fluid.Temperature, "F1")}℃ 固化={F(fluid.SolidFraction * 100f, "F1")}% | "
                    + $"中心(r<={F(CentreRadiusMm, "F0")}mm)={startSpatial.CentreCount}/{startSpatial.InSpoonCount}({F(startSpatial.CentrePercent, "F1")}%) | "
                    + $"近傍(標本{SampleParticleCount},h={F(fluid.NeighborSupport, "F2")}mm) max={startSpatial.NeighborMax} avg={F(startSpatial.NeighborAvg, "F1")}(candMax={startSpatial.CandidateMax},maxCell={startSpatial.MaxCellCount})");

                // --- フェーズ 2：自動かき混ぜ 30 秒間の計測 ---
                var secLoad = new LoadAccumulator();
                var totalLoad = new LoadAccumulator();
                var frameWatch = new Stopwatch();
                var probeWatch = new Stopwatch();

                int stirSteps = 0;
                int nextSampleSecond = 1;
                bool pendingSecondSample = false;
                double accumulator = 0.0;
                double lastFrameWallSeconds = FrameBudgetBaseDelta;

                while (stirSteps < StirDurationSteps || nextSampleSecond <= StirDurationSeconds)
                {
                    if (pendingSecondSample)
                    {
                        pendingSecondSample = false;
                        int sec = nextSampleSecond;
                        nextSampleSecond++;

                        LoadSummary secSummary = secLoad.Summarize();
                        secLoad.Clear();
                        if (!double.IsNaN(secSummary.AvgFps)
                            && (double.IsNaN(result.SlowestSecondFps) || secSummary.AvgFps < result.SlowestSecondFps))
                        {
                            result.SlowestSecond = sec;
                            result.SlowestSecondFps = secSummary.AvgFps;
                            result.SlowestSecondP95Ms = secSummary.FrameP95Ms;
                        }

                        // frameWatch 外で中心集中・近傍数計測（CPU 空間グリッド）
                        int count = fluid.Count;
                        fluid.Positions.GetData(positionBuffer, 0, 0, count);
                        SpatialSample spatial = spatialGrid.Measure(
                            positionBuffer, count, fluid.SpoonToWorld.inverse, SampleParticleCount);

                        if (!double.IsNaN(spatial.CentrePercent)
                            && (double.IsNaN(result.MaxCentrePercent) || spatial.CentrePercent > result.MaxCentrePercent))
                        {
                            result.MaxCentrePercent = spatial.CentrePercent;
                            result.MaxCentreSecond = sec;
                        }
                        if (spatial.NeighborMax > result.PeakNeighborMax)
                        {
                            result.PeakNeighborMax = spatial.NeighborMax;
                            result.PeakNeighborSecond = sec;
                        }
                        if (spatial.MaxCellCount > result.PeakMaxCell)
                        {
                            result.PeakMaxCell = spatial.MaxCellCount;
                            result.PeakMaxCellSecond = sec;
                        }
                        result.EndSpatial = spatial;

                        // 別 Tick で step 時間内訳プローブ（lastFrameWallSeconds と accumulator を汚染しない）
                        ProbeSample probe = RunPassProbe(
                            fluid, stage, beads, emit, camera, request, target, probeWatch);
                        result.Probes.Record(probe);
                        if (stirSteps < StirDurationSteps) stirSteps += 2;

                        Debug.Log(
                            $"[{Tag} {label} t={sec:D2}s] "
                            + $"frames={secSummary.Frames} frameAvg={F(secSummary.FrameAvgMs, "F2")}ms frameP95={F(secSummary.FrameP95Ms, "F2")}ms "
                            + $"steps/f={F(secSummary.StepAvg, "F2")}(max={secSummary.StepMax},cap{MaxStepsPerFrame}={secSummary.CappedCount}/{secSummary.Frames}) | "
                            + $"中心(r<={F(CentreRadiusMm, "F0")}mm)={spatial.CentreCount}/{spatial.InSpoonCount}({F(spatial.CentrePercent, "F1")}%) | "
                            + $"近傍(標本{SampleParticleCount}) max={spatial.NeighborMax} avg={F(spatial.NeighborAvg, "F1")}(candMax={spatial.CandidateMax},maxCell={spatial.MaxCellCount}) | "
                            + $"step(ms) 非分割={F(probe.UnsplitStepMs, "F2")} pass計={F(probe.PassSumMs, "F2")}"
                            + $"(PBF={F(probe.DensityPbfMs, "F2")} 粘度={F(probe.ViscosityMs, "F2")} 温度={F(probe.TemperatureMs, "F2")} 混色={F(probe.ColorExchangeMs, "F2")} 他={F(probe.OtherPhysicsMs, "F2")}) "
                            + $"描画={F(probe.RenderFrameMs, "F2")}");

                        if (UpdateProgress(
                            $"[{conditionIndex + 1}/{conditionCount} {label}] 計測 {sec}/{StirDurationSeconds}s",
                            baseProgress + sliceProgress * (0.15f + 0.85f * (sec / (float)StirDurationSeconds))))
                        {
                            Debug.Log($"[{Tag}] {label}: 計測中に中断しました (t={sec}s)。");
                            yield break;
                        }
                        yield return null;
                        continue;
                    }

                    if (stirSteps >= StirDurationSteps) break;

                    double effectiveDelta = Math.Max(FrameBudgetBaseDelta, lastFrameWallSeconds);
                    accumulator = Math.Min(accumulator + effectiveDelta, MaxStepsPerFrame * (double)Dt);
                    int stepsThisFrame = 0;

                    frameWatch.Restart();
                    while (accumulator >= Dt && stirSteps < StirDurationSteps)
                    {
                        AdvanceOneStep(fluid, stage, beads, emit, stirring: true, profilePasses: false);
                        accumulator -= Dt;
                        stepsThisFrame++;
                        stirSteps++;
                    }
                    RunFrameReadbacksAndRender(fluid, stage, beads, camera, request, target);
                    frameWatch.Stop();

                    double frameMs = frameWatch.Elapsed.TotalMilliseconds;
                    lastFrameWallSeconds = frameWatch.Elapsed.TotalSeconds;
                    if (stepsThisFrame > 0)
                    {
                        secLoad.Record(stepsThisFrame, frameMs);
                        totalLoad.Record(stepsThisFrame, frameMs);
                    }

                    if (nextSampleSecond <= StirDurationSeconds && stirSteps >= nextSampleSecond * StepsPerSecond)
                    {
                        pendingSecondSample = true;
                    }

                    float stirFrac = stirSteps / (float)StirDurationSteps;
                    if (UpdateProgress(
                        $"[{conditionIndex + 1}/{conditionCount} {label}] 攪拌中 {stirSteps * Dt:F1}/{StirDurationSeconds}s ({stepsThisFrame}step, {frameMs:F1}ms)",
                        baseProgress + sliceProgress * (0.15f + 0.85f * stirFrac)))
                    {
                        Debug.Log($"[{Tag}] {label}: 攪拌計測中に中断しました。");
                        yield break;
                    }
                    yield return null;
                }

                fluid.ReadThermalSummary(false);
                result.TotalLoad = totalLoad.Summarize();
                result.EndSpoonTemp = beads.SpoonTemperature;
                result.EndWaxTemp = fluid.Temperature;
                result.EndSolidPercent = fluid.SolidFraction * 100f;
                result.Completed = true;
            }
            finally
            {
                if (fluid != null) fluid.ProfileStepPasses = false;
                density?.Dispose();
                stage?.Dispose();
                fluid?.Dispose();
            }
        }

        private static void AdvanceOneStep(
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            WaxBeadMelting beads,
            Func<int, int, int, bool> emit,
            bool stirring,
            bool profilePasses)
        {
            beads.Step(Dt, fluid.Kind, emit);
            stage.StepBeadDrop(beads, Dt);
            fluid.SetSpoonTemperature(beads.SpoonTemperature);
            stage.StepStirrer(stirring, StirringSpeed);
            fluid.ProfileStepPasses = profilePasses;
            try
            {
                fluid.Step(false, RaisedHeight, 0f);
            }
            finally
            {
                fluid.ProfileStepPasses = false;
            }
        }

        private static void RunFrameReadbacksAndRender(
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            WaxBeadMelting beads,
            Camera camera,
            UniversalRenderPipeline.SingleCameraRequest request,
            RenderTexture target)
        {
            fluid.UpdatePouredCount();
            fluid.UpdateColorTotals();
            fluid.UpdateThermalSummary(false);
            fluid.UpdateBubbleSummary();
            stage.Update(true, beads);
            RenderPipeline.SubmitRenderRequest(camera, request);
            SyncTexture(target);
        }

        private static ProbeSample RunPassProbe(
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            WaxBeadMelting beads,
            Func<int, int, int, bool> emit,
            Camera camera,
            UniversalRenderPipeline.SingleCameraRequest request,
            RenderTexture target,
            Stopwatch watch)
        {
            // 非分割 1 step（GPU 完了待ち込み）
            watch.Restart();
            AdvanceOneStep(fluid, stage, beads, emit, stirring: true, profilePasses: false);
            SyncBuffer(fluid.Positions);
            watch.Stop();
            double unsplitMs = watch.Elapsed.TotalMilliseconds;

            // パス分割 1 step（#if UNITY_EDITOR フックで各パスを同期計測）
            AdvanceOneStep(fluid, stage, beads, emit, stirring: true, profilePasses: true);
            WaxFluidSimulation.StepPassTiming timing = fluid.LastStepPassTiming;

            // 描画 1 frame（GPU 完了待ち込み）
            stage.Update(true, beads);
            watch.Restart();
            RenderPipeline.SubmitRenderRequest(camera, request);
            SyncTexture(target);
            watch.Stop();
            double renderMs = watch.Elapsed.TotalMilliseconds;

            return new ProbeSample(unsplitMs, timing, renderMs);
        }

        private static void LogFinalSummary(List<ConditionResult> results)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[{Tag} まとめ] 条件: Fine 0.50mm / 8粒(27,000粒) / Tenacious / Candle(100℃) / 自動攪拌{F(StirringSpeed, "F2")}rad/s / {StirDurationSeconds}s / {ViewportWidth}x{ViewportHeight}(ortho={F(CameraOrthoSize, "F0")}) / 近傍標本=均等抽出{SampleParticleCount}粒");
            for (int i = 0; i < results.Count; i++)
            {
                ConditionResult r = results[i];
                LoadSummary l = r.TotalLoad;
                ProbeAccumulator p = r.Probes;
                sb.AppendLine(
                    $"[{Tag} まとめ] [{r.Label}] FPS相当={F(l.AvgFps, "F1")}(frameAvg={F(l.FrameAvgMs, "F2")}ms, p95={F(l.FrameP95Ms, "F2")}ms, 最遅1s帯 t={r.SlowestSecond:D2}s:{F(r.SlowestSecondFps, "F1")}fps/p95={F(r.SlowestSecondP95Ms, "F2")}ms) / "
                    + $"steps/f avg={F(l.StepAvg, "F2")} max={l.StepMax}(cap{MaxStepsPerFrame}={l.CappedCount}/{l.Frames}) / frames={l.Frames}");
                sb.AppendLine(
                    $"[{Tag} まとめ] [{r.Label}] 中心粒子比(r<={F(CentreRadiusMm, "F0")}mm): {F(r.StartSpatial.CentrePercent, "F1")}% → {F(r.EndSpatial.CentrePercent, "F1")}% (最大 {F(r.MaxCentrePercent, "F1")}% @t={r.MaxCentreSecond:D2}s) / "
                    + $"近傍数最大(標本{SampleParticleCount},h={F(r.NeighborSupportMm, "F2")}mm): {r.StartSpatial.NeighborMax} → {r.EndSpatial.NeighborMax} (ピーク {r.PeakNeighborMax} @t={r.PeakNeighborSecond:D2}s) / "
                    + $"maxCell: {r.StartSpatial.MaxCellCount} → {r.EndSpatial.MaxCellCount} (ピーク {r.PeakMaxCell} @t={r.PeakMaxCellSecond:D2}s)");
                sb.AppendLine(
                    $"[{Tag} まとめ] [{r.Label}] step時間平均(N={p.Count}回, ms): 非分割={F(p.AvgUnsplitMs, "F2")} pass計={F(p.AvgPassSumMs, "F2")} "
                    + $"(PBF={F(p.AvgDensityMs, "F2")} 粘度={F(p.AvgViscosityMs, "F2")} 温度={F(p.AvgTemperatureMs, "F2")} 混色={F(p.AvgColorMs, "F2")} 他={F(p.AvgOtherMs, "F2")}) 描画={F(p.AvgRenderMs, "F2")} / "
                    + $"終了時状態: スプーン={F(r.EndSpoonTemp, "F1")}℃ 蝋平均={F(r.EndWaxTemp, "F1")}℃ 固化={F(r.EndSolidPercent, "F1")}%");
            }
            sb.AppendLine($"[{Tag} まとめ] 環境: GPU={SystemInfo.graphicsDeviceName} / API={SystemInfo.graphicsDeviceType} / Unity={Application.unityVersion}");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static void SyncBuffer(ComputeBuffer buffer)
        {
            AsyncGPUReadbackRequest req = AsyncGPUReadback.Request(buffer, 16, 0);
            req.WaitForCompletion();
        }

        private static void SyncTexture(RenderTexture rt)
        {
            AsyncGPUReadbackRequest req = AsyncGPUReadback.Request(rt, 0, 0, 1, 0, 1, 0, 1);
            req.WaitForCompletion();
        }

        private static UniversalRenderPipeline.SingleCameraRequest ConfigureCamera(Camera camera, RenderTexture target)
        {
            camera.orthographic = true;
            camera.orthographicSize = CameraOrthoSize;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 200f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.065f, 0.081f, 0.105f);
            camera.aspect = ViewportWidth / (float)ViewportHeight;
            camera.transform.position = new Vector3(58f, 52f, -72f);
            camera.transform.LookAt(new Vector3(0f, 5f, 0f));
            return new UniversalRenderPipeline.SingleCameraRequest { destination = target };
        }

        private static bool UpdateProgress(string info, float progress)
        {
            if (Application.isBatchMode) return false;
            return EditorUtility.DisplayCancelableProgressBar("161 中心集中とカクつき計測", info, Mathf.Clamp01(progress));
        }

        private static double PercentileSorted(List<double> sorted, double q)
        {
            int n = sorted.Count;
            if (n == 0) return double.NaN;
            int idx = Mathf.Clamp((int)Math.Ceiling(n * q) - 1, 0, n - 1);
            return sorted[idx];
        }

        private static string F(double value, string format)
            => double.IsNaN(value) ? "NA" : value.ToString(format, CultureInfo.InvariantCulture);
    }
}
#endif
