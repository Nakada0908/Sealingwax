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
    // 項目143：中心窪み＋溶融時カクツキの切り分け計測（Play 停止中・Tick 駆動・1条件完結）。
    // 自動攪拌で溶かす標準シナリオ（5粒・Fine 0.50mm・Tenacious）を実行し、
    // 中心滞留・上面高さ（開始/中間/終了）・溶融負荷（投入中/投入後）・主要GPUパスを
    // 1回の [143 まとめ] ログに集約して出力する。計算式・定数・本番挙動は変えない。
    public static class WaxCentreMeltingMeasurementChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/計測（143〜172）/中心滞留と溶融負荷（143）";
        private const string Tag = "143";

        // 標準シナリオ条件（5粒・Fine 0.50mm・Tenacious・自動攪拌）
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const int MaxStepsPerFrame = 8; // WaxFluidDemo.MaxStepsPerFrame と同値（private のためローカル定義）
        private const float StirringSpeed = WaxFluidDemo.DefaultStirringSpeed;
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight;
        private const int BubbleSeed = 6202;

        // 描画設定（WaxFluidDemo の斜め視点に近い固定カメラ）
        private const int ViewportWidth = 1280;
        private const int ViewportHeight = 720;
        private const float CameraOrthoSize = 32f;

        // 中心滞留・上面高さの定義
        // 攪拌軌道半径 8.0mm - 棒影響半径 5.25mm = 2.75mm（棒が直接届かない中心域）
        private const float CentreRadiusMm = 2.75f;
        private const float BottomLayerFactor = 1.5f; // 底面 + 1.5 * spacing 以内（Fine で +0.75mm）
        private const float SurfaceColumnSizeMm = 0.50f;
        private const float SurfaceCentreMinMm = 0f;
        private const float SurfaceCentreMaxMm = 3f;
        private const float SurfaceOuterMinMm = 6f;
        private const float SurfaceOuterMaxMm = 12f;

        // 観測窓
        private const int MaxPreheatSteps = 1200; // 安全上限（10.0s）
        private const int PreheatStepsPerTick = 60;
        private const int PostEmissionSteps = 6 * 120; // 投入完了後 6.0s（720ステップ）
        private const int ResidenceSampleIntervalSteps = 12; // 0.10s 刻み

        // パス計測プローブのトリガー（通常フレームとは別 Tick で実行）
        private static readonly float[] DuringEmissionProbeFractions = { 0.25f, 0.50f, 0.75f, 0.95f };
        private const int DuringEmissionProbePairsPerTrigger = 2;
        private static readonly int[] PostEmissionProbeSteps = { 60, 360, 660 }; // 0.5s / 3.0s / 5.5s
        private const int PostEmissionProbePairsPerTrigger = 3;

        private const double FrameBudgetBaseDelta = 1.0 / 60.0;

        private static IEnumerator<object> activeRun;

        private sealed class LoadAccumulator
        {
            public readonly List<int> Steps = new();
            public readonly List<double> FrameMs = new();
            public float FpsSmoothed;
            public float FrameMsSmoothed;

            public void Record(int steps, double frameMs, double effectiveDeltaSeconds)
            {
                Steps.Add(steps);
                FrameMs.Add(frameMs);
                if (effectiveDeltaSeconds > 0.0)
                {
                    float delta = (float)effectiveDeltaSeconds;
                    if (FpsSmoothed <= 0f)
                    {
                        FpsSmoothed = 1f / delta;
                        FrameMsSmoothed = delta * 1000f;
                    }
                    else
                    {
                        FpsSmoothed = Mathf.Lerp(FpsSmoothed, 1f / delta, 0.05f);
                        FrameMsSmoothed = Mathf.Lerp(FrameMsSmoothed, delta * 1000f, 0.05f);
                    }
                }
            }
        }

        private sealed class PassAccumulator
        {
            public readonly List<double> DensityMs = new();
            public readonly List<double> ViscosityMs = new();
            public readonly List<double> TemperatureMs = new();
            public readonly List<double> ColorExchangeMs = new();
            public readonly List<double> OtherPhysicsMs = new();
            public readonly List<double> UnsplitStepMs = new();
            public readonly List<double> RenderFrameMs = new();

            public void Record(WaxFluidSimulation.StepPassTiming timing, double unsplitStepMs, double renderFrameMs)
            {
                DensityMs.Add(timing.DensityPbfMs);
                ViscosityMs.Add(timing.ViscosityMs);
                TemperatureMs.Add(timing.TemperatureMs);
                ColorExchangeMs.Add(timing.ColorExchangeMs);
                OtherPhysicsMs.Add(timing.OtherPhysicsMs);
                UnsplitStepMs.Add(unsplitStepMs);
                RenderFrameMs.Add(renderFrameMs);
            }
        }

        private sealed class ResidenceTracker
        {
            private readonly Dictionary<int, double> activeRun = new();
            private readonly Dictionary<int, double> maxStayById = new();
            private readonly HashSet<int> persistentIds = new();
            private readonly HashSet<int> currentSet = new();
            private readonly List<int> exitBuffer = new();
            private bool initialized;
            private int lastStep;
            private int sampleCount;
            private long occupancySum;
            private int entries;
            private int exits;

            public int Entries => entries;
            public int Exits => exits;
            public int UniqueIds => maxStayById.Count;
            public int PersistentCount => initialized ? persistentIds.Count : 0;
            public int SampleCount => sampleCount;
            public double AverageOccupancy => sampleCount > 0 ? occupancySum / (double)sampleCount : double.NaN;

            public void Sample(Vector4[] positions, Matrix4x4 worldToSpoon, float bottomBandMm, int step)
            {
                currentSet.Clear();
                for (int i = 0; i < positions.Length; i++)
                {
                    Vector4 p = positions[i];
                    if (p.w >= 0.5f) continue;
                    Vector3 local = worldToSpoon.MultiplyPoint3x4(p);
                    float rSq = local.x * local.x + local.z * local.z;
                    if (rSq >= CentreRadiusMm * CentreRadiusMm) continue;
                    float floorY = WaxMeltingStage.Floor(local.x, local.z);
                    if (local.y - floorY > bottomBandMm) continue;
                    currentSet.Add(i);
                }

                sampleCount++;
                occupancySum += currentSet.Count;

                if (!initialized)
                {
                    initialized = true;
                    lastStep = step;
                    foreach (int id in currentSet)
                    {
                        activeRun[id] = 0.0;
                        maxStayById[id] = 0.0;
                        persistentIds.Add(id);
                    }
                    return;
                }

                double dt = Math.Max(0.0, (step - lastStep) * (double)Dt);
                lastStep = step;

                exitBuffer.Clear();
                foreach (KeyValuePair<int, double> pair in activeRun)
                {
                    if (!currentSet.Contains(pair.Key))
                    {
                        exitBuffer.Add(pair.Key);
                    }
                }
                for (int i = 0; i < exitBuffer.Count; i++)
                {
                    activeRun.Remove(exitBuffer[i]);
                    exits++;
                }

                foreach (int id in currentSet)
                {
                    if (activeRun.TryGetValue(id, out double stay))
                    {
                        stay += dt;
                        activeRun[id] = stay;
                        if (stay > maxStayById[id]) maxStayById[id] = stay;
                    }
                    else
                    {
                        activeRun[id] = dt;
                        entries++;
                        if (!maxStayById.TryGetValue(id, out double prevMax) || dt > prevMax)
                        {
                            maxStayById[id] = dt;
                        }
                    }
                }

                persistentIds.IntersectWith(currentSet);
            }

            public (double maxSeconds, double medianSeconds) SummarizeStay()
            {
                if (maxStayById.Count == 0) return (double.NaN, double.NaN);
                var stays = new List<double>(maxStayById.Values);
                stays.Sort();
                double max = stays[stays.Count - 1];
                double median = MedianSorted(stays);
                return (max, median);
            }
        }

        private readonly struct SurfaceHeightSample
        {
            public readonly double CentreMedianMm;
            public readonly double OuterMedianMm;
            public readonly double DiffMm;

            public SurfaceHeightSample(double centreMedianMm, double outerMedianMm)
            {
                CentreMedianMm = centreMedianMm;
                OuterMedianMm = outerMedianMm;
                DiffMm = double.IsNaN(centreMedianMm) || double.IsNaN(outerMedianMm)
                    ? double.NaN
                    : centreMedianMm - outerMedianMm;
            }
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

            Debug.Log($"[{Tag}] 計測開始: Fine 0.50mm / 5粒 / 自動攪拌 {StirringSpeed:F2}rad/s / {ViewportWidth}x{ViewportHeight}（Tick駆動）");
            activeRun = RunMeasurement(shader, lit).GetEnumerator();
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

        private static IEnumerable<object> RunMeasurement(ComputeShader shader, Shader lit)
        {
            var host = new GameObject($"{Tag} 計測カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var lightObject = new GameObject($"{Tag} 計測ライト", typeof(Light)) { hideFlags = HideFlags.HideAndDontSave };
            lightObject.transform.SetParent(host.transform, false);
            var stageParent = new GameObject($"{Tag} 計測ステージ") { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(ViewportWidth, ViewportHeight, 24, RenderTextureFormat.ARGB32);
            ComputeShader solver = null;
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;
            WaxDensityFieldRenderer density = null;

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

                // 標準シナリオ：Fine 0.50mm / 5粒 / Tenacious / Candle / 自動攪拌 2.25 rad/s
                fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
                fluid.Initialize(solver);
                fluid.SetBaseKind(WaxBaseKind.Marble);
                fluid.ResetMelting();
                fluid.SetWaxKind(WaxKind.Tenacious);
                fluid.SetFurnace(WaxFurnace.Candle);
                fluid.SetFluorineSpoon(false);
                fluid.SetSpoonWallAdhesionEnabled(false);
                fluid.SetColorExchange(0f, fluid.ColorStirringExchange);
                fluid.SetBubbleSeed(BubbleSeed);

                stage = new WaxMeltingStage(stageParent.transform, lit, fluid);
                stage.ResetTools();

                var beads = new WaxBeadMelting(fluid.PortionsPerBead)
                {
                    TemperatureLimit = fluid.TemperatureLimit,
                };
                Require(beads.AddBatch(), $"[{Tag}] 5粒バッチの準備に失敗しました。");
                stage.BeginBeadDrop(beads);
                beads.Heating = true;

                Func<int, int, int, bool> emit = (bead, first, count) =>
                    stage.Emit(bead, first, count, beads.Temperature, beads);

                density = new WaxDensityFieldRenderer(camera, fluid)
                {
                    Enabled = true,
                    UseMatteRim = true,
                };
                Require(density.Error == null, $"[{Tag}] 密度レンダラーの初期化に失敗しました: {density.Error}");
                density.SetPressedSurface(null, 0f, 0f, fluid.GrooveWidth, 0f);
                density.MatteStamp = Vector4.zero;

                int targetParticleCount = beads.BatchParticleCount;

                // --- フェーズ 0：予熱（粒子 0 の間、負荷集計外） ---
                int preheatSteps = 0;
                while (fluid.Count == 0 && preheatSteps < MaxPreheatSteps)
                {
                    int batchLimit = Mathf.Min(PreheatStepsPerTick, MaxPreheatSteps - preheatSteps);
                    for (int i = 0; i < batchLimit && fluid.Count == 0; i++)
                    {
                        AdvanceOneStep(fluid, stage, beads, emit, profilePasses: false);
                        preheatSteps++;
                    }
                    if (UpdateProgress($"予熱中... ({preheatSteps}/{MaxPreheatSteps} step)", 0.05f * (preheatSteps / (float)MaxPreheatSteps)))
                    {
                        Debug.Log($"[{Tag}] 計測を中断しました（予熱中）。");
                        yield break;
                    }
                    yield return null;
                }
                Require(fluid.Count > 0, $"[{Tag}] 予熱 {MaxPreheatSteps} ステップ以内に粒子が放出されませんでした。");

                var duringLoad = new LoadAccumulator();
                var duringPasses = new PassAccumulator();
                var postLoad = new LoadAccumulator();
                var postPasses = new PassAccumulator();
                var residence = new ResidenceTracker();

                var frameWatch = new Stopwatch();
                var probeWatch = new Stopwatch();

                // --- フェーズ 1：投入中（beads.SolidGrams > 0m） ---
                double accumulator = 0.0;
                double lastFrameWallSeconds = FrameBudgetBaseDelta;
                int nextDuringProbeIndex = 0;
                int pendingDuringProbePairs = 0;

                while (beads.SolidGrams > 0m || pendingDuringProbePairs > 0)
                {
                    if (pendingDuringProbePairs > 0 && beads.SolidGrams > 0m)
                    {
                        // 専用プローブ Tick：lastFrameWallSeconds と accumulator を汚染しない
                        RunPassProbeTick(fluid, stage, beads, emit, camera, request, target, probeWatch, duringPasses);
                        pendingDuringProbePairs--;
                        if (UpdateProgress(
                            $"投入中 パス計測 ({fluid.Count}/{targetParticleCount}粒)",
                            0.05f + 0.45f * (fluid.Count / (float)targetParticleCount)))
                        {
                            Debug.Log($"[{Tag}] 計測を中断しました（投入中パス計測）。");
                            yield break;
                        }
                        yield return null;
                        continue;
                    }
                    pendingDuringProbePairs = 0;
                    if (beads.SolidGrams <= 0m) break;

                    double effectiveDelta = Math.Max(FrameBudgetBaseDelta, lastFrameWallSeconds);
                    accumulator = Math.Min(accumulator + effectiveDelta, MaxStepsPerFrame * (double)Dt);
                    int stepsThisFrame = 0;

                    frameWatch.Restart();
                    while (accumulator >= Dt && beads.SolidGrams > 0m)
                    {
                        AdvanceOneStep(fluid, stage, beads, emit, profilePasses: false);
                        accumulator -= Dt;
                        stepsThisFrame++;
                    }
                    RunFrameReadbacksAndRender(fluid, stage, beads, camera, request, target);
                    frameWatch.Stop();

                    double frameMs = frameWatch.Elapsed.TotalMilliseconds;
                    lastFrameWallSeconds = frameWatch.Elapsed.TotalSeconds;
                    if (stepsThisFrame > 0)
                    {
                        duringLoad.Record(stepsThisFrame, frameMs, effectiveDelta);
                    }

                    // 25/50/75/95% 到達時に別 Tick でパス計測プローブを実行予約
                    while (nextDuringProbeIndex < DuringEmissionProbeFractions.Length
                        && fluid.Count >= Mathf.CeilToInt(targetParticleCount * DuringEmissionProbeFractions[nextDuringProbeIndex]))
                    {
                        pendingDuringProbePairs += DuringEmissionProbePairsPerTrigger;
                        nextDuringProbeIndex++;
                    }

                    if (UpdateProgress(
                        $"投入中 ({fluid.Count}/{targetParticleCount}粒, {stepsThisFrame}step, {frameMs:F1}ms)",
                        0.05f + 0.45f * (fluid.Count / (float)targetParticleCount)))
                    {
                        Debug.Log($"[{Tag}] 計測を中断しました（投入中）。");
                        yield break;
                    }
                    yield return null;
                }

                // --- フェーズ 2：投入完了後（全量・6.0s = 720ステップ） ---
                float bottomBandMm = BottomLayerFactor * fluid.ParticleSpacing;
                float theoreticalPlaneMm = WaxMeltingStage.PoolSurfaceY(fluid.Count, fluid.ParticleSpacing);
                Vector4[] initPos = Positions(fluid);
                Matrix4x4 initWorldToSpoon = fluid.SpoonToWorld.inverse;
                SurfaceHeightSample startSurface = MeasureSurfaceHeights(initPos, initWorldToSpoon, fluid.CollisionRadius);
                SurfaceHeightSample? midSurface = null;
                SurfaceHeightSample? endSurface = null;
                residence.Sample(initPos, initWorldToSpoon, bottomBandMm, 0);

                int postSimSteps = 0;
                int nextResidenceSampleStep = ResidenceSampleIntervalSteps;
                int nextPostProbeIndex = 0;
                int pendingPostProbePairs = 0;
                accumulator = 0.0;
                lastFrameWallSeconds = FrameBudgetBaseDelta;

                while (postSimSteps < PostEmissionSteps || pendingPostProbePairs > 0)
                {
                    if (pendingPostProbePairs > 0 && postSimSteps < PostEmissionSteps)
                    {
                        // 専用プローブ Tick：lastFrameWallSeconds と accumulator を汚染しない
                        int advanced = RunPassProbeTick(fluid, stage, beads, emit, camera, request, target, probeWatch, postPasses);
                        postSimSteps += advanced;
                        pendingPostProbePairs--;
                    }
                    else
                    {
                        pendingPostProbePairs = 0;
                        if (postSimSteps >= PostEmissionSteps) break;

                        double effectiveDelta = Math.Max(FrameBudgetBaseDelta, lastFrameWallSeconds);
                        accumulator = Math.Min(accumulator + effectiveDelta, MaxStepsPerFrame * (double)Dt);
                        int stepsThisFrame = 0;

                        frameWatch.Restart();
                        while (accumulator >= Dt && postSimSteps < PostEmissionSteps)
                        {
                            AdvanceOneStep(fluid, stage, beads, emit, profilePasses: false);
                            accumulator -= Dt;
                            stepsThisFrame++;
                            postSimSteps++;
                        }
                        RunFrameReadbacksAndRender(fluid, stage, beads, camera, request, target);
                        frameWatch.Stop();

                        double frameMs = frameWatch.Elapsed.TotalMilliseconds;
                        lastFrameWallSeconds = frameWatch.Elapsed.TotalSeconds;
                        if (stepsThisFrame > 0)
                        {
                            postLoad.Record(stepsThisFrame, frameMs, effectiveDelta);
                        }
                    }

                    // 中心滞留と上面高さのサンプリングは frameWatch の外で実施する
                    bool needMid = !midSurface.HasValue && postSimSteps >= PostEmissionSteps / 2;
                    bool needEnd = postSimSteps >= PostEmissionSteps;
                    bool needResidence = postSimSteps >= nextResidenceSampleStep || needEnd;
                    if (needResidence || needMid || needEnd)
                    {
                        Vector4[] snap = Positions(fluid);
                        Matrix4x4 worldToSpoon = fluid.SpoonToWorld.inverse;
                        if (needResidence)
                        {
                            residence.Sample(snap, worldToSpoon, bottomBandMm, postSimSteps);
                            while (nextResidenceSampleStep <= postSimSteps)
                            {
                                nextResidenceSampleStep += ResidenceSampleIntervalSteps;
                            }
                        }
                        if (needMid) midSurface = MeasureSurfaceHeights(snap, worldToSpoon, fluid.CollisionRadius);
                        if (needEnd) endSurface = MeasureSurfaceHeights(snap, worldToSpoon, fluid.CollisionRadius);
                    }

                    while (nextPostProbeIndex < PostEmissionProbeSteps.Length
                        && postSimSteps >= PostEmissionProbeSteps[nextPostProbeIndex])
                    {
                        pendingPostProbePairs += PostEmissionProbePairsPerTrigger;
                        nextPostProbeIndex++;
                    }

                    if (UpdateProgress(
                        $"投入完了後 観測中 ({postSimSteps * Dt:F2}/{PostEmissionSteps * Dt:F2}s)",
                        0.50f + 0.50f * (postSimSteps / (float)PostEmissionSteps)))
                    {
                        Debug.Log($"[{Tag}] 計測を中断しました（投入完了後）。");
                        yield break;
                    }
                    yield return null;
                }

                // --- まとめログ出力（1回の Debug.Log のみ） ---
                LogSummary(
                    fluid.Count,
                    bottomBandMm,
                    theoreticalPlaneMm,
                    residence,
                    startSurface,
                    midSurface,
                    endSurface,
                    duringLoad,
                    postLoad,
                    duringPasses,
                    postPasses);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                if (fluid != null) fluid.ProfileStepPasses = false;
                density?.Dispose();
                stage?.Dispose();
                fluid?.Dispose();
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

        private static void AdvanceOneStep(
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            WaxBeadMelting beads,
            Func<int, int, int, bool> emit,
            bool profilePasses)
        {
            beads.Step(Dt, fluid.Kind, emit);
            stage.StepBeadDrop(beads, Dt);
            fluid.SetSpoonTemperature(beads.SpoonTemperature);
            stage.StepStirrer(true, StirringSpeed);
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

        private static int RunPassProbeTick(
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            WaxBeadMelting beads,
            Func<int, int, int, bool> emit,
            Camera camera,
            UniversalRenderPipeline.SingleCameraRequest request,
            RenderTexture target,
            Stopwatch watch,
            PassAccumulator passes)
        {
            // 非分割 1 step（GPU 完了待ち込み）
            watch.Restart();
            AdvanceOneStep(fluid, stage, beads, emit, profilePasses: false);
            SyncBuffer(fluid.Positions);
            watch.Stop();
            double unsplitMs = watch.Elapsed.TotalMilliseconds;

            // パス分割 1 step（#if UNITY_EDITOR フックで各パスを同期計測）
            AdvanceOneStep(fluid, stage, beads, emit, profilePasses: true);
            WaxFluidSimulation.StepPassTiming timing = fluid.LastStepPassTiming;

            // 描画 1 frame（GPU 完了待ち込み）
            stage.Update(true, beads);
            watch.Restart();
            RenderPipeline.SubmitRenderRequest(camera, request);
            SyncTexture(target);
            watch.Stop();
            double renderMs = watch.Elapsed.TotalMilliseconds;

            passes.Record(timing, unsplitMs, renderMs);
            return 2;
        }

        private static SurfaceHeightSample MeasureSurfaceHeights(
            Vector4[] positions, Matrix4x4 worldToSpoon, float collisionRadius)
        {
            var columns = new Dictionary<Vector2Int, float>();
            for (int i = 0; i < positions.Length; i++)
            {
                Vector4 p = positions[i];
                if (p.w >= 0.5f) continue;
                Vector3 local = worldToSpoon.MultiplyPoint3x4(p);
                var cell = new Vector2Int(
                    Mathf.FloorToInt(local.x / SurfaceColumnSizeMm),
                    Mathf.FloorToInt(local.z / SurfaceColumnSizeMm));
                float top = local.y + collisionRadius;
                if (!columns.TryGetValue(cell, out float existing) || top > existing)
                {
                    columns[cell] = top;
                }
            }

            var centreHeights = new List<double>();
            var outerHeights = new List<double>();
            foreach (KeyValuePair<Vector2Int, float> entry in columns)
            {
                float cx = (entry.Key.x + 0.5f) * SurfaceColumnSizeMm;
                float cz = (entry.Key.y + 0.5f) * SurfaceColumnSizeMm;
                float r = Mathf.Sqrt(cx * cx + cz * cz);
                if (r >= SurfaceCentreMinMm && r < SurfaceCentreMaxMm)
                {
                    centreHeights.Add(entry.Value);
                }
                else if (r >= SurfaceOuterMinMm && r < SurfaceOuterMaxMm)
                {
                    outerHeights.Add(entry.Value);
                }
            }

            double centreMedian = Median(centreHeights);
            double outerMedian = Median(outerHeights);
            return new SurfaceHeightSample(centreMedian, outerMedian);
        }

        private static void LogSummary(
            int finalParticleCount,
            float bottomBandMm,
            float theoreticalPlaneMm,
            ResidenceTracker residence,
            SurfaceHeightSample startSurface,
            SurfaceHeightSample? midSurface,
            SurfaceHeightSample? endSurface,
            LoadAccumulator duringLoad,
            LoadAccumulator postLoad,
            PassAccumulator duringPasses,
            PassAccumulator postPasses)
        {
            (double stayMax, double stayMedian) = residence.SummarizeStay();
            var sb = new StringBuilder();
            sb.AppendLine($"[{Tag} まとめ] 条件: Fine 0.50mm / 5粒({finalParticleCount}粒) / Tenacious / 自動攪拌{F(StirringSpeed, "F2")}rad/s / {ViewportWidth}x{ViewportHeight}(ortho={F(CameraOrthoSize, "F0")}) / 投入後観測={F(PostEmissionSteps * Dt, "F1")}s({F(ResidenceSampleIntervalSteps * Dt, "F2")}s刻み)");
            sb.AppendLine($"[{Tag} まとめ] 中心滞留(r<{F(CentreRadiusMm, "F2")}mm・底面+{F(bottomBandMm, "F2")}mm以内): 連続滞留 max={FS(stayMax)} / median={FS(stayMedian)} / 全期間居座り={residence.PersistentCount}粒 / 入れ替わり 流入={residence.Entries}回・流出={residence.Exits}回(ユニーク={residence.UniqueIds}粒, 平均在籍={F(residence.AverageOccupancy, "F1")}粒)");
            sb.AppendLine($"[{Tag} まとめ] 上面高さ(中心0-3mm vs 外周6-12mm, 中央値mm): 開始時={FormatSurface(startSurface)} / 中間={FormatSurface(midSurface)} / 終了時={FormatSurface(endSurface)} / 理論平面={F(theoreticalPlaneMm, "F2")}mm");
            sb.AppendLine(FormatLoadLine("投入中", duringLoad));
            sb.AppendLine(FormatLoadLine("投入後", postLoad));
            sb.AppendLine(FormatPassLine("投入中", duringPasses));
            sb.AppendLine(FormatPassLine("投入後", postPasses));
            sb.AppendLine($"[{Tag} まとめ] 環境: GPU={SystemInfo.graphicsDeviceName} / API={SystemInfo.graphicsDeviceType} / Unity={Application.unityVersion}");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static string FormatSurface(SurfaceHeightSample? sample)
        {
            if (!sample.HasValue) return "NA vs NA(差NA)";
            SurfaceHeightSample s = sample.Value;
            return $"{F(s.CentreMedianMm, "F2")} vs {F(s.OuterMedianMm, "F2")}(差{Signed(s.DiffMm, "F2")})";
        }

        private static string FormatLoadLine(string phaseLabel, LoadAccumulator load)
        {
            int n = load.FrameMs.Count;
            if (n == 0)
            {
                return $"[{Tag} まとめ] 溶融負荷[{phaseLabel}]: frames=0 / 実ステップ avg=NA p95=NA max=NA(上限{MaxStepsPerFrame}=0/0, 上位25%遅フレーム平均steps=NA) / frame時間 p95=NA(中央値NA, 実効avgFPS=NA, HUD相当EMA=NA)";
            }

            double stepSum = 0.0;
            int cappedCount = 0;
            int stepMax = 0;
            var sortedSteps = new List<int>(load.Steps);
            var sortedFrames = new List<double>(load.FrameMs);
            var frameIndices = new int[n];
            double frameSumMs = 0.0;

            for (int i = 0; i < n; i++)
            {
                int s = load.Steps[i];
                stepSum += s;
                if (s >= MaxStepsPerFrame) cappedCount++;
                if (s > stepMax) stepMax = s;
                frameSumMs += load.FrameMs[i];
                frameIndices[i] = i;
            }

            sortedSteps.Sort();
            sortedFrames.Sort();
            double stepAvg = stepSum / n;
            int stepP95 = PercentileSortedInt(sortedSteps, 0.95);
            double frameP95 = PercentileSorted(sortedFrames, 0.95);
            double frameMedian = MedianSorted(sortedFrames);
            double effectiveAvgFps = frameSumMs > 0.0 ? 1000.0 * n / frameSumMs : double.NaN;

            Array.Sort(frameIndices, (a, b) => load.FrameMs[b].CompareTo(load.FrameMs[a]));
            int slowCount = Math.Max(1, (int)Math.Ceiling(n * 0.25));
            double slowStepSum = 0.0;
            for (int i = 0; i < slowCount; i++) slowStepSum += load.Steps[frameIndices[i]];
            double slowStepAvg = slowStepSum / slowCount;

            string hudText = load.FpsSmoothed > 0f
                ? $"{F(load.FpsSmoothed, "F1")}fps・{F(load.FrameMsSmoothed, "F1")}ms"
                : "NA";

            return $"[{Tag} まとめ] 溶融負荷[{phaseLabel}]: frames={n} / 実ステップ avg={F(stepAvg, "F2")} p95={stepP95} max={stepMax}(上限{MaxStepsPerFrame}={cappedCount}/{n}, 上位25%遅フレーム平均steps={F(slowStepAvg, "F2")}) / frame時間 p95={F(frameP95, "F2")}ms(中央値{F(frameMedian, "F2")}ms, 実効avgFPS={F(effectiveAvgFps, "F1")}, HUD相当EMA={hudText})";
        }

        private static string FormatPassLine(string phaseLabel, PassAccumulator passes)
        {
            int n = passes.DensityMs.Count;
            if (n == 0)
            {
                return $"[{Tag} まとめ] 主要GPUパス[{phaseLabel}](N=0回, 1step GPU同期avg ms): 密度(PBFx3)=NA / 粘度=NA / 温度=NA / 混色=NA / その他物理=NA (非分割1step=NA, 描画1frame=NA)";
            }

            return $"[{Tag} まとめ] 主要GPUパス[{phaseLabel}](N={n}回, 1step GPU同期avg ms): "
                + $"密度(PBFx3)={F(Average(passes.DensityMs), "F2")} / "
                + $"粘度={F(Average(passes.ViscosityMs), "F2")} / "
                + $"温度={F(Average(passes.TemperatureMs), "F2")} / "
                + $"混色={F(Average(passes.ColorExchangeMs), "F2")} / "
                + $"その他物理={F(Average(passes.OtherPhysicsMs), "F2")} "
                + $"(非分割1step={F(Average(passes.UnsplitStepMs), "F2")}, 描画1frame={F(Average(passes.RenderFrameMs), "F2")})";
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
            return EditorUtility.DisplayCancelableProgressBar("143 中心滞留と溶融負荷", info, Mathf.Clamp01(progress));
        }

        private static double Average(List<double> values)
        {
            if (values == null || values.Count == 0) return double.NaN;
            double sum = 0.0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            return sum / values.Count;
        }

        private static double Median(List<double> values)
        {
            if (values == null || values.Count == 0) return double.NaN;
            values.Sort();
            return MedianSorted(values);
        }

        private static double MedianSorted(List<double> sorted)
        {
            int n = sorted.Count;
            if (n == 0) return double.NaN;
            return n % 2 == 0
                ? (sorted[n / 2 - 1] + sorted[n / 2]) * 0.5
                : sorted[n / 2];
        }

        private static double PercentileSorted(List<double> sorted, double q)
        {
            int n = sorted.Count;
            if (n == 0) return double.NaN;
            int idx = Mathf.Clamp((int)Math.Ceiling(n * q) - 1, 0, n - 1);
            return sorted[idx];
        }

        private static int PercentileSortedInt(List<int> sorted, double q)
        {
            int n = sorted.Count;
            if (n == 0) return 0;
            int idx = Mathf.Clamp((int)Math.Ceiling(n * q) - 1, 0, n - 1);
            return sorted[idx];
        }

        private static string F(double value, string format)
            => double.IsNaN(value) ? "NA" : value.ToString(format, CultureInfo.InvariantCulture);

        private static string FS(double value)
            => double.IsNaN(value) ? "NA" : value.ToString("F2", CultureInfo.InvariantCulture) + "s";

        private static string Signed(double value, string format)
        {
            if (double.IsNaN(value)) return "NA";
            return value >= 0.0
                ? "+" + value.ToString(format, CultureInfo.InvariantCulture)
                : value.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
#endif
