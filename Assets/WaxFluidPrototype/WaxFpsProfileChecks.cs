#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;
using Debug = UnityEngine.Debug;

namespace Sealingwax.Prototype
{
    // S-4（項目49）：60fps 最適化のパス別時間計測（Play 停止中・Tick 駆動）。
    // 実プレイ相当の条件（Fine 0.50mm・8ビーズ・多色・雪の結晶ヘッド・押印完了状態）を構築し、
    // 最適化前（ベースライン）と最適化後（現行）を同一固定シーンで連続計測して
    // [S-4 計測]（パス別 avg/p95）と [S-4 まとめ]（前後差・60fps 予算対比）を出力する。
    public static class WaxFpsProfileChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/B・S・その他/S-4 パス別時間計測";
        private const string Tag = "S-4";

        // 実プレイ相当の固定シーン条件（Fine 0.50mm、8ビーズ = 27,000粒子、Tenacious、大理石、雪の結晶ヘッド）
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const int BeadCount = WaxBeadMelting.MaximumBeads; // 8ビーズ（Fine 0.50mm で 27,000粒子、注ぎ後約26,000粒子）
        private const float SettleDuration = 1.0f;
        private const float PourDuration = 4.0f;
        private const float PourMargin = 10f; // 融点 + 10℃（Tenacious = 80℃）
        private const float TargetGap = WaxFluidSimulation.RimPressGap; // 1.8 mm
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight; // 28.0 mm
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed; // 22.0 mm/s
        private const int MaxPressSteps = 4 * 120;
        private const int BubbleSeed = 6202;

        // 計測設定（60fps = 物理2ステップ + 描画1回 / フレーム）
        private const int PhysicsStepsPerFrame = 2;
        private const int ViewportWidth = 1280;
        private const int ViewportHeight = 720;
        private const float CameraOrthoSize = 20f;
        private const int WarmupFrames = 5;
        private const int MeasuredFrames = 30;
        private const double FrameBudgetMs = WaxFluidFrameWindow.BudgetMs; // 16.667 ms
        private const double TickBudgetMs = 50.0;

        private static IEnumerator<object> activeRun;

        private readonly struct PassGroupSpec
        {
            public readonly string Label;
            public readonly string[] SamplerNames;

            public PassGroupSpec(string label, params string[] samplerNames)
            {
                Label = label;
                SamplerNames = samplerNames;
            }
        }

        private static readonly PassGroupSpec[] DensityAndDrawGroups =
        {
            new PassGroupSpec("密度: 境界算出 (FindBounds)", "Wax density: particle bounds"),
            new PassGroupSpec("密度: クリア (ClearVolume)", "Wax density: clear active volume"),
            new PassGroupSpec("密度: スプラット (Splat)", "Wax density: splat particles"),
            new PassGroupSpec("密度: 正規化 (Normalize)", "Wax density: normalize volume"),
            new PassGroupSpec("密度: シルエット (Footprint+RimMask)",
                "Wax density: project footprint", "Wax density: build edge distances"),
            new PassGroupSpec("密度: ブラー (X+Y+Z)",
                "Wax density: blur X", "Wax density: blur Y", "Wax density: blur Z"),
            new PassGroupSpec("密度: 押印面・ふち研磨 (Polish)",
                "Wax density: pressed surface", "Wax density: pressed rim"),
            new PassGroupSpec("密度: 輪郭・ふち高さ補正 (Outline+RimHeight)",
                "Wax density: smooth outline", "Wax density: smooth rim height"),
            new PassGroupSpec("密度: 成形適用 (FormedStamp)", "Wax density: form product stamp"),
            new PassGroupSpec("密度: 気泡削り (CarveBubblePits)", "Wax density: carve bubble pits"),
            new PassGroupSpec("レイマーチ描画 (Raymarch)", "Wax density: raymarch and shade"),
        };

        private readonly struct PassStats
        {
            public readonly double AvgMs;
            public readonly double P95Ms;

            public PassStats(double avgMs, double p95Ms)
            {
                AvgMs = avgMs;
                P95Ms = p95Ms;
            }
        }

        private sealed class PhaseResult
        {
            public string Label;
            public bool UsedGpuTimestamps;
            public PassStats FrameTotal;
            public PassStats PhysicsTotal;
            public PassStats RenderTotal;
            public PassStats OtherTotal;
            public PassStats[] SubPasses;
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

            Debug.Log($"[{Tag}] パス別時間計測開始: Fine 0.50mm / {BeadCount}ビーズ / {ViewportWidth}x{ViewportHeight} / 各{MeasuredFrames}フレーム（Tick駆動）");
            activeRun = RunProfile(shader, lit).GetEnumerator();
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

        private static IEnumerable<object> RunProfile(ComputeShader shader, Shader lit)
        {
            var host = new GameObject($"{Tag} 計測カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(ViewportWidth, ViewportHeight, 24, RenderTextureFormat.ARGB32);
            WaxStampHead generatedHead = null;
            ComputeShader solver = null;
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;
            WaxDensityFieldRenderer density = null;
            var tickWatch = Stopwatch.StartNew();

            try
            {
                solver = UnityEngine.Object.Instantiate(shader);
                var camera = host.GetComponent<Camera>();
                UniversalRenderPipeline.SingleCameraRequest request = ConfigureProfileCamera(camera, target);
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{Tag}] URP の描画リクエストに対応していません。");

                WaxStampHead head = WaxStampHead.LoadSnowflake(out generatedHead);
                fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
                fluid.Initialize(solver);
                fluid.SetStampMode(WaxStampMode.Product, head);
                fluid.SetColorExchange(0f, fluid.ColorStirringExchange);
                stage = new WaxMeltingStage(null, lit, fluid);

                // --- 1. 実プレイ相当の固定シーン構築（Fine 0.50mm、8ビーズ、注ぎ→押印完了） ---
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

                var batch = new WaxBeadMelting(fluid.PortionsPerBead);
                var paletteIndices = new int[BeadCount];
                for (int i = 0; i < BeadCount; i++)
                    paletteIndices[i] = WaxParticleColor.DefaultBeadPaletteIndex(i % WaxBeadMelting.BeadsPerBatch);
                Require(batch.AddBatch(paletteIndices: paletteIndices),
                    $"[{Tag}] ビーズバッチを準備できません。");

                for (int bead = 0; bead < BeadCount; bead++)
                {
                    Require(stage.Emit(bead, 0, fluid.PortionsPerBead, pourTemperature, batch),
                        $"[{Tag}] 計測用のビーズ（{bead + 1}/{BeadCount}）を準備できません。");
                }

                // 静置フェーズ（1.0s）
                int settleSteps = Mathf.RoundToInt(SettleDuration / Dt);
                tickWatch.Restart();
                for (int step = 1; step <= settleSteps; step++)
                {
                    fluid.Step(false, RaisedHeight, 0f);
                    if (tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress("シーン構築: 静置中...", 0.08f * (step / (float)settleSteps)))
                        {
                            Debug.Log($"[{Tag}] 計測を中断しました（静置中）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                    }
                }

                // 注ぎフェーズ（4.0s）
                int pourSteps = Mathf.RoundToInt(PourDuration / Dt);
                float angle = 0f;
                tickWatch.Restart();
                for (int step = 1; step <= pourSteps; step++)
                {
                    angle = Mathf.MoveTowards(angle, 75f, 80f * Dt);
                    fluid.SetSpoonPose(angle, 0f);
                    fluid.Step(false, RaisedHeight, 0f);
                    if (tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress("シーン構築: 注ぎ中...", 0.08f + 0.22f * (step / (float)pourSteps)))
                        {
                            Debug.Log($"[{Tag}] 計測を中断しました（注ぎ中）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                    }
                }

                Require(fluid.ReadPouredCount() > 0, $"[{Tag}] 注いだ蝋を検出できません。");
                int pouredParticleCount = fluid.Count;
                yield return null;

                // 押印降下フェーズ（ギャップ 1.8mm まで）
                float height = RaisedHeight;
                tickWatch.Restart();
                for (int step = 1; step <= MaxPressSteps; step++)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                    float candidate = Mathf.Max(TargetGap, Mathf.MoveTowards(height, TargetGap, speed * Dt));
                    height = fluid.Step(true, candidate, 0f, 0f, false);
                    if (height <= TargetGap + 0.001f || height > candidate + 0.001f) break;
                    if (tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress("シーン構築: 押印中...", 0.30f + 0.15f * (step / (float)MaxPressSteps)))
                        {
                            Debug.Log($"[{Tag}] 計測を中断しました（押印中）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                    }
                }

                float pressFinalHeight = height;
                fluid.EvaluateProductForming(pressFinalHeight);
                yield return null;

                // --- 2. 密度レンダラー構築（実プレイ既定設定・押印完了状態） ---
                density = new WaxDensityFieldRenderer(camera, fluid)
                {
                    Enabled = true,
                    UseMatteRim = true,
                    FormedStampBlendOverride = 1f,
                };
                Require(density.Error == null, $"[{Tag}] 密度レンダラーの初期化に失敗しました: {density.Error}");
                density.SetPressedSurface(pressFinalHeight, 0f, 0f, fluid.GrooveWidth, 1f);
                density.MatteStamp = new Vector4(0f, pressFinalHeight, 0f, WaxFluidSimulation.StampRadius);
                density.EnableGridCapture();

                // 成形ショルダーの初回確定とグリッド情報の取得
                RenderPipeline.SubmitRenderRequest(camera, request);
                SyncTexture(target);
                Vector4[] grid = density.CapturedGridData;
                float voxelSizeMm = grid[0].w;
                Vector3Int activeGridVoxels = new Vector3Int(
                    Mathf.RoundToInt(grid[1].x),
                    Mathf.RoundToInt(grid[1].y),
                    Mathf.RoundToInt(grid[1].z));
                yield return null;

                // --- 3. 最適化前（ベースライン）計測 ---
                PhaseResult beforeResult = null;
                foreach (object stepObj in MeasurePhase(
                    "最適化前", disableOptimizations: true,
                    fluid, density, camera, request, target, pressFinalHeight,
                    progressStart: 0.48f, progressSpan: 0.25f,
                    onComplete: r => beforeResult = r))
                {
                    yield return stepObj;
                }
                if (beforeResult == null) yield break;

                // --- 4. 最適化後（現行）計測 ---
                PhaseResult afterResult = null;
                foreach (object stepObj in MeasurePhase(
                    "最適化後", disableOptimizations: false,
                    fluid, density, camera, request, target, pressFinalHeight,
                    progressStart: 0.73f, progressSpan: 0.25f,
                    onComplete: r => afterResult = r))
                {
                    yield return stepObj;
                }
                if (afterResult == null) yield break;

                // --- 5. ログ出力（[S-4 計測] と [S-4 まとめ]） ---
                LogPhaseResult(beforeResult, pouredParticleCount, activeGridVoxels, voxelSizeMm);
                LogPhaseResult(afterResult, pouredParticleCount, activeGridVoxels, voxelSizeMm);
                LogSummary(beforeResult, afterResult, pouredParticleCount, pressFinalHeight, activeGridVoxels, voxelSizeMm);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                if (fluid != null) fluid.DisableS4Optimizations = false;
                if (density != null) density.DisableS4Optimizations = false;
                density?.Dispose();
                stage?.Dispose();
                fluid?.Dispose();
                WaxStampHead.DestroyGenerated(generatedHead);
                if (solver != null) UnityEngine.Object.DestroyImmediate(solver);
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static IEnumerable<object> MeasurePhase(
            string label,
            bool disableOptimizations,
            WaxFluidSimulation fluid,
            WaxDensityFieldRenderer density,
            Camera camera,
            UniversalRenderPipeline.SingleCameraRequest request,
            RenderTexture target,
            float pressFinalHeight,
            float progressStart,
            float progressSpan,
            Action<PhaseResult> onComplete)
        {
            fluid.DisableS4Optimizations = disableOptimizations;
            density.DisableS4Optimizations = disableOptimizations;

            var recorders = new Recorder[DensityAndDrawGroups.Length][];
            for (int g = 0; g < DensityAndDrawGroups.Length; g++)
            {
                string[] names = DensityAndDrawGroups[g].SamplerNames;
                recorders[g] = new Recorder[names.Length];
                for (int s = 0; s < names.Length; s++)
                {
                    Recorder rec = Recorder.Get(names[s]);
                    rec.enabled = true;
                    recorders[g][s] = rec;
                }
            }

            try
            {
                // 暖機（GPU クロック・RenderGraph プール安定化）
                for (int w = 0; w < WarmupFrames; w++)
                {
                    if (UpdateProgress(label + " 暖機中 (" + (w + 1) + "/" + WarmupFrames + ")", progressStart))
                    {
                        Debug.Log($"[{Tag}] 計測を中断しました（{label} 暖機中）。");
                        yield break;
                    }
                    RunSimulatedFrame(fluid, camera, request, target, pressFinalHeight,
                        out _, out _, out _);
                    yield return null;
                }

                var frameTotals = new double[MeasuredFrames];
                var physicsTotals = new double[MeasuredFrames];
                var renderTotals = new double[MeasuredFrames];
                var otherTotals = new double[MeasuredFrames];
                var subPassGpu = new double[DensityAndDrawGroups.Length][];
                var subPassCpu = new double[DensityAndDrawGroups.Length][];
                for (int g = 0; g < DensityAndDrawGroups.Length; g++)
                {
                    subPassGpu[g] = new double[MeasuredFrames];
                    subPassCpu[g] = new double[MeasuredFrames];
                }

                int gpuTimestampHits = 0;

                for (int f = 0; f < MeasuredFrames; f++)
                {
                    if (UpdateProgress(
                        label + " 計測中 (" + (f + 1) + "/" + MeasuredFrames + ")",
                        progressStart + progressSpan * ((f + 1f) / MeasuredFrames)))
                    {
                        Debug.Log($"[{Tag}] 計測を中断しました（{label} {f + 1}/{MeasuredFrames}）。");
                        yield break;
                    }

                    RunSimulatedFrame(fluid, camera, request, target, pressFinalHeight,
                        out double physicsMs, out double renderMs, out double cpuOverheadMs);

                    bool anyGpuThisFrame = false;
                    for (int g = 0; g < DensityAndDrawGroups.Length; g++)
                    {
                        long gpuNs = 0L;
                        long cpuNs = 0L;
                        for (int s = 0; s < recorders[g].Length; s++)
                        {
                            Recorder rec = recorders[g][s];
                            if (rec.gpuSampleBlockCount > 0 && rec.gpuElapsedNanoseconds > 0)
                            {
                                gpuNs += rec.gpuElapsedNanoseconds;
                                anyGpuThisFrame = true;
                            }
                            if (rec.sampleBlockCount > 0 && rec.elapsedNanoseconds > 0)
                            {
                                cpuNs += rec.elapsedNanoseconds;
                            }
                        }
                        subPassGpu[g][f] = gpuNs / 1_000_000.0;
                        subPassCpu[g][f] = cpuNs / 1_000_000.0;
                    }
                    if (anyGpuThisFrame) gpuTimestampHits++;

                    physicsTotals[f] = physicsMs;
                    renderTotals[f] = renderMs;
                    otherTotals[f] = cpuOverheadMs;
                    frameTotals[f] = physicsMs + renderMs + cpuOverheadMs;

                    // 1フレーム/Tick でエディタを固めない
                    yield return null;
                }

                bool usedGpu = gpuTimestampHits > MeasuredFrames / 2;
                var subStats = new PassStats[DensityAndDrawGroups.Length];
                for (int g = 0; g < DensityAndDrawGroups.Length; g++)
                {
                    subStats[g] = ComputeStats(usedGpu ? subPassGpu[g] : subPassCpu[g]);
                }

                onComplete(new PhaseResult
                {
                    Label = label,
                    UsedGpuTimestamps = usedGpu,
                    FrameTotal = ComputeStats(frameTotals),
                    PhysicsTotal = ComputeStats(physicsTotals),
                    RenderTotal = ComputeStats(renderTotals),
                    OtherTotal = ComputeStats(otherTotals),
                    SubPasses = subStats,
                });
            }
            finally
            {
                for (int g = 0; g < recorders.Length; g++)
                {
                    for (int s = 0; s < recorders[g].Length; s++)
                    {
                        recorders[g][s].enabled = false;
                    }
                }
            }
        }

        private static void RunSimulatedFrame(
            WaxFluidSimulation fluid,
            Camera camera,
            UniversalRenderPipeline.SingleCameraRequest request,
            RenderTexture target,
            float pressFinalHeight,
            out double physicsMs,
            out double renderMs,
            out double cpuOverheadMs)
        {
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < PhysicsStepsPerFrame; i++)
            {
                fluid.Step(true, pressFinalHeight, 0f, 0f, false);
            }
            SyncBuffer(fluid.Positions);
            watch.Stop();
            physicsMs = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            fluid.UpdateColorTotals();
            fluid.UpdateBubbleSummary();
            watch.Stop();
            cpuOverheadMs = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            RenderPipeline.SubmitRenderRequest(camera, request);
            SyncTexture(target);
            watch.Stop();
            renderMs = watch.Elapsed.TotalMilliseconds;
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

        private static UniversalRenderPipeline.SingleCameraRequest ConfigureProfileCamera(Camera camera, RenderTexture target)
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

        private static PassStats ComputeStats(double[] values)
        {
            if (values == null || values.Length == 0) return new PassStats(double.NaN, double.NaN);
            var sorted = new double[values.Length];
            double sum = 0.0;
            for (int i = 0; i < values.Length; i++)
            {
                sorted[i] = values[i];
                sum += values[i];
            }
            Array.Sort(sorted);
            double avg = sum / sorted.Length;
            int p95Index = Mathf.Clamp((int)Math.Ceiling(sorted.Length * 0.95) - 1, 0, sorted.Length - 1);
            return new PassStats(avg, sorted[p95Index]);
        }

        private static bool UpdateProgress(string info, float progress)
        {
            if (Application.isBatchMode) return false;
            return EditorUtility.DisplayCancelableProgressBar("S-4 パス別時間計測", info, Mathf.Clamp01(progress));
        }

        private static void LogPhaseResult(
            PhaseResult result, int particleCount, Vector3Int activeGrid, float voxelSizeMm)
        {
            string subMethod = result.UsedGpuTimestamps
                ? "Recorder GPUタイムスタンプ"
                : "Recorder CPUディスパッチ時間（GPUタイムスタンプ非対応環境）";

            var sb = new StringBuilder();
            sb.AppendLine($"[{Tag} 計測] === {result.Label} ===");
            sb.AppendLine($"[{Tag} 計測] 条件: Fine 0.50mm / {BeadCount}ビーズ / 注ぎ後粒子={particleCount} / "
                + $"解像度={ViewportWidth}x{ViewportHeight} / 物理={PhysicsStepsPerFrame}ステップ/フレーム / N={MeasuredFrames}");
            sb.AppendLine($"[{Tag} 計測] グリッド: {activeGrid.x}x{activeGrid.y}x{activeGrid.z} (voxel={F(voxelSizeMm, "F3")}mm) / サブパス計測法={subMethod}");
            sb.AppendLine($"[{Tag} 計測]   フレーム合計(GPU同期)    avg={F(result.FrameTotal.AvgMs, "F3")}ms  p95={F(result.FrameTotal.P95Ms, "F3")}ms  (予算16.667ms比 {F(result.FrameTotal.P95Ms / FrameBudgetMs * 100.0, "F1")}%)");
            sb.AppendLine($"[{Tag} 計測]   物理ステップ合計(2step)  avg={F(result.PhysicsTotal.AvgMs, "F3")}ms  p95={F(result.PhysicsTotal.P95Ms, "F3")}ms");
            sb.AppendLine($"[{Tag} 計測]   描画合計(密度+レイマーチ) avg={F(result.RenderTotal.AvgMs, "F3")}ms  p95={F(result.RenderTotal.P95Ms, "F3")}ms");
            sb.AppendLine($"[{Tag} 計測]   その他(読み戻し/制御)    avg={F(result.OtherTotal.AvgMs, "F3")}ms  p95={F(result.OtherTotal.P95Ms, "F3")}ms");

            double subSumAvg = 0.0;
            for (int g = 0; g < DensityAndDrawGroups.Length; g++)
            {
                PassStats st = result.SubPasses[g];
                subSumAvg += st.AvgMs;
                sb.AppendLine($"[{Tag} 計測]     - {DensityAndDrawGroups[g].Label,-38} avg={F(st.AvgMs, "F3")}ms  p95={F(st.P95Ms, "F3")}ms");
            }
            double renderResidualAvg = Math.Max(0.0, result.RenderTotal.AvgMs - subSumAvg);
            sb.AppendLine($"[{Tag} 計測]     - {"描画その他 (同期・URPオーバーヘッド等)",-38} avg={F(renderResidualAvg, "F3")}ms");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static void LogSummary(
            PhaseResult before, PhaseResult after, int particleCount, float pressFinalHeight,
            Vector3Int activeGrid, float voxelSizeMm)
        {
            double frameAvgDelta = after.FrameTotal.AvgMs - before.FrameTotal.AvgMs;
            double frameP95Delta = after.FrameTotal.P95Ms - before.FrameTotal.P95Ms;
            double frameAvgPct = before.FrameTotal.AvgMs > 0.0 ? frameAvgDelta / before.FrameTotal.AvgMs * 100.0 : 0.0;
            double frameP95Pct = before.FrameTotal.P95Ms > 0.0 ? frameP95Delta / before.FrameTotal.P95Ms * 100.0 : 0.0;

            double physAvgDelta = after.PhysicsTotal.AvgMs - before.PhysicsTotal.AvgMs;
            double physP95Delta = after.PhysicsTotal.P95Ms - before.PhysicsTotal.P95Ms;
            double renderAvgDelta = after.RenderTotal.AvgMs - before.RenderTotal.AvgMs;
            double renderP95Delta = after.RenderTotal.P95Ms - before.RenderTotal.P95Ms;

            var sb = new StringBuilder();
            sb.AppendLine($"[{Tag} まとめ] Fine 0.50mm ({particleCount}粒子, 押印高さ={F(pressFinalHeight, "F3")}mm, グリッド={activeGrid.x}x{activeGrid.y}x{activeGrid.z}@{F(voxelSizeMm, "F3")}mm)");
            sb.AppendLine($"[{Tag} まとめ] 計測方法: 物理・描画合計=GPU同期実測(Stopwatch+1要素Readback) / サブパス="
                + (after.UsedGpuTimestamps ? "GPUタイムスタンプ(Recorder)" : "CPUディスパッチ時間(Recorder)"));
            sb.AppendLine($"[{Tag} まとめ] フレーム合計: avg {F(before.FrameTotal.AvgMs, "F3")}ms → {F(after.FrameTotal.AvgMs, "F3")}ms ({Signed(frameAvgDelta)}ms, {Signed(frameAvgPct)}%) / "
                + $"p95 {F(before.FrameTotal.P95Ms, "F3")}ms → {F(after.FrameTotal.P95Ms, "F3")}ms ({Signed(frameP95Delta)}ms, {Signed(frameP95Pct)}%)");
            sb.AppendLine($"[{Tag} まとめ] 物理(2step): avg {F(before.PhysicsTotal.AvgMs, "F3")}ms → {F(after.PhysicsTotal.AvgMs, "F3")}ms ({Signed(physAvgDelta)}ms) / "
                + $"p95 {F(before.PhysicsTotal.P95Ms, "F3")}ms → {F(after.PhysicsTotal.P95Ms, "F3")}ms ({Signed(physP95Delta)}ms)");
            sb.AppendLine($"[{Tag} まとめ] 描画合計   : avg {F(before.RenderTotal.AvgMs, "F3")}ms → {F(after.RenderTotal.AvgMs, "F3")}ms ({Signed(renderAvgDelta)}ms) / "
                + $"p95 {F(before.RenderTotal.P95Ms, "F3")}ms → {F(after.RenderTotal.P95Ms, "F3")}ms ({Signed(renderP95Delta)}ms)");
            sb.AppendLine($"[{Tag} まとめ] 60fps予算(16.667ms)対比: 最適化前 p95={F(before.FrameTotal.P95Ms / FrameBudgetMs * 100.0, "F1")}% → "
                + $"最適化後 p95={F(after.FrameTotal.P95Ms / FrameBudgetMs * 100.0, "F1")}%");

            for (int g = 0; g < DensityAndDrawGroups.Length; g++)
            {
                double bAvg = before.SubPasses[g].AvgMs;
                double aAvg = after.SubPasses[g].AvgMs;
                double dAvg = aAvg - bAvg;
                if (Math.Abs(dAvg) >= 0.005 || bAvg >= 0.05 || aAvg >= 0.05)
                {
                    sb.AppendLine($"[{Tag} まとめ]   差分 {DensityAndDrawGroups[g].Label,-36}: "
                        + $"avg {F(bAvg, "F3")}ms → {F(aAvg, "F3")}ms ({Signed(dAvg)}ms)");
                }
            }
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static string F(double value, string format)
            => double.IsNaN(value) ? "NA" : value.ToString(format, CultureInfo.InvariantCulture);

        private static string Signed(double value)
        {
            if (double.IsNaN(value)) return "NA";
            return value >= 0.0
                ? "+" + value.ToString("F3", CultureInfo.InvariantCulture)
                : value.ToString("F3", CultureInfo.InvariantCulture);
        }
    }
}
#endif
