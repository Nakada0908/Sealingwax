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
    // S-3（項目48）：密度しきい値とレイマーチ段数の掃引（検証専用・通常プレイの既定値は変更しない）。
    // 標準の注ぎ→押印で作った固定シール状態に対して、しきい値 {0.35, 0.425, 0.50, 0.575, 0.65} ×
    // 段数 {32, 64, 128}（現行 64 の 0.5倍・1倍・2倍）を Tick 駆動で1組み合わせずつ描画し、
    // 基準列（中心・内側・ふち）の上面高さの差（参照: しきい値 0.50・段数 128）と
    // 描画パスの実測時間（CPU+GPU 同期中央値）を記録する。
    public static class WaxRaymarchSweepChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/B・S・その他/S-3 閾値・段数の掃引";
        private const string Tag = "S-3";

        // 基準シーン（項目132/133 と同じ標準の注ぎ→押印条件：5ビーズ・Tenacious・大理石・雪の結晶ヘッド・ギャップ1.8mm）
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float SettleDuration = 1.0f;
        private const float PourDuration = 4.0f;
        private const float PourMargin = 10f; // 融点 + 10℃（Tenacious = 80℃）
        private const float TargetGap = WaxFluidSimulation.RimPressGap; // 1.8 mm
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight; // 28.0 mm
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed; // 22.0 mm/s
        private const int MaxPressSteps = 4 * 120;
        private const int BubbleSeed = 6202;

        // 描画・計測設定
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 22f;
        private const int RenderTargetSize = 512;
        private const float InnerColumnRadiusMm = 6.0f;
        private const float RimColumnInsetMm = 1.25f;
        private const float OutlineInnerRadiusMm = 2.5f;
        private const int TimingRepeats = 5;
        private const double TickBudgetMs = 50.0;

        // 掃引条件（現行既定値: しきい値 0.50, 段数 64）
        private static readonly float[] Thresholds = { 0.35f, 0.425f, 0.50f, 0.575f, 0.65f };
        private static readonly int[] StepCounts = { 32, 64, 128 };
        private const float ReferenceThreshold = 0.50f;
        private const int ReferenceSteps = 128;
        private const int DefaultSteps = 64;

        private static readonly Vector2[] CardinalDirections =
        {
            new Vector2(1f, 0f),
            new Vector2(-1f, 0f),
            new Vector2(0f, 1f),
            new Vector2(0f, -1f),
        };

        private static IEnumerator<object> activeRun;

        private enum ColumnKind
        {
            Center,
            Inner,
            Rim,
        }

        private readonly struct ReferenceColumn
        {
            public readonly string Name;
            public readonly ColumnKind Kind;
            public readonly Vector2 WorldXZ;

            public ReferenceColumn(string name, ColumnKind kind, Vector2 worldXZ)
            {
                Name = name;
                Kind = kind;
                WorldXZ = worldXZ;
            }
        }

        private readonly struct SweepRow
        {
            public readonly float Threshold;
            public readonly int Steps;
            public readonly double RmsDiffMm;
            public readonly double MaxDiffMm;
            public readonly double MeanDiffMm;
            public readonly double CenterDiffMm;
            public readonly double RimRmsDiffMm;
            public readonly int ValidColumns;
            public readonly int TotalColumns;
            public readonly double MedianMs;
            public readonly double MeanMs;

            public SweepRow(
                float threshold, int steps,
                double rmsDiffMm, double maxDiffMm, double meanDiffMm,
                double centerDiffMm, double rimRmsDiffMm,
                int validColumns, int totalColumns,
                double medianMs, double meanMs)
            {
                Threshold = threshold;
                Steps = steps;
                RmsDiffMm = rmsDiffMm;
                MaxDiffMm = maxDiffMm;
                MeanDiffMm = meanDiffMm;
                CenterDiffMm = centerDiffMm;
                RimRmsDiffMm = rimRmsDiffMm;
                ValidColumns = validColumns;
                TotalColumns = totalColumns;
                MedianMs = medianMs;
                MeanMs = meanMs;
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

            Debug.Log($"[{Tag}] 掃引開始: しきい値 {Thresholds.Length}通り × 段数 {StepCounts.Length}通り = {Thresholds.Length * StepCounts.Length}条件（Tick駆動・1条件/Tick）");
            activeRun = RunSweep(shader, lit).GetEnumerator();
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
                Debug.Log($"[{Tag}] PlayMode 切替のため掃引を安全に中断しました。");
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

        private static IEnumerable<object> RunSweep(ComputeShader shader, Shader lit)
        {
            var host = new GameObject($"{Tag} 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(RenderTargetSize, RenderTargetSize, 24, RenderTextureFormat.ARGB32);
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
                UniversalRenderPipeline.SingleCameraRequest request =
                    WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{Tag}] URP の描画リクエストに対応していません。");

                WaxStampHead head = WaxStampHead.LoadSnowflake(out generatedHead);
                fluid = new WaxFluidSimulation();
                fluid.Initialize(solver);
                fluid.SetStampMode(WaxStampMode.Product, head);
                stage = new WaxMeltingStage(null, lit, fluid);

                // --- 1. 基準シーン構築（標準の注ぎ→押印） ---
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
                {
                    Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, pourTemperature),
                        $"[{Tag}] 計測用のビーズを準備できません。");
                }

                // 静置フェーズ（1.0s）
                int settleSteps = Mathf.RoundToInt(SettleDuration / Dt);
                tickWatch.Restart();
                for (int step = 1; step <= settleSteps; step++)
                {
                    fluid.Step(false, RaisedHeight, 0f);
                    if (tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress("静置中...", 0.05f * (step / (float)settleSteps)))
                        {
                            Debug.Log($"[{Tag}] 掃引を中断しました（静置中）。");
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
                    float elapsed = step * Dt;
                    if (angle < 75f)
                    {
                        angle = Mathf.Min(75f, 80f * elapsed);
                        fluid.SetSpoonPose(angle, 0f);
                    }
                    fluid.Step(false, RaisedHeight, 0f);
                    if (tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress("注ぎ中 t=" + F(elapsed, "F1") + "s / " + F(PourDuration, "F1") + "s",
                            0.05f + 0.25f * (step / (float)pourSteps)))
                        {
                            Debug.Log($"[{Tag}] 掃引を中断しました（注ぎ中）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                    }
                }

                // 押印フェーズ
                Require(fluid.CapturePouredWax(), $"[{Tag}] 注ぎ後の蝋が流出しません。");
                fluid.Reset();
                fluid.ReadPressStart(0f, 0f);

                float height = RaisedHeight;
                int pressStep = 0;
                int stagnantSteps = 0;
                tickWatch.Restart();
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

                    if (reachedGap || stagnantSteps >= 6) break;
                    if (tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        float pressFrac = Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap));
                        if (UpdateProgress("押印中 gap=" + F(height, "F2") + "mm", 0.30f + 0.15f * pressFrac))
                        {
                            Debug.Log($"[{Tag}] 掃引を中断しました（押印中）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                    }
                }
                float pressFinalHeight = height;

                // 描画準備前に1フレーム譲る
                yield return null;

                // --- 2. レイマーチレンダラ構築（通常プレイ既定値は変更せず、検証用インスタンスのみ一時設定） ---
                // 成形オーバーレイ（解析的な FirstFormedHit）を中心列から除外し、
                // 密度ボリュームのレイマーチ等値面そのものを中心〜ふちの全列で評価する。
                density = new WaxDensityFieldRenderer(camera, fluid)
                {
                    Enabled = true,
                    FormingOverlayEnabled = false,
                };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();
                density.EnableGridCapture();
                density.SetPressedSurface(pressFinalHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);

                // ウォームアップ描画（RT 確保・初回シェーダ実行を計測から分離）
                density.DensityThreshold = ReferenceThreshold;
                density.RaymarchSteps = ReferenceSteps;
                RenderAndReadDepth(camera, request, density, out _);
                yield return null;

                // --- 3. 参照条件（しきい値 0.50, 段数 128）を計測し、基準列を確定 ---
                density.DensityThreshold = ReferenceThreshold;
                density.RaymarchSteps = ReferenceSteps;
                Vector2[] refDepth = MeasureDepthAndTime(camera, request, density, out int depthSize, out double refMedianMs, out _);
                Vector4[] grid = density.CapturedGridData;
                float voxelSizeMm = grid[0].w;
                Vector3 activeGridVoxels = new Vector3(grid[1].x, grid[1].y, grid[1].z);

                ReferenceColumn[] columns = BuildReferenceColumns(refDepth, depthSize, out float meanRimRadiusMm);
                double[] refHeights = SampleColumnHeights(refDepth, depthSize, columns);
                yield return null;

                // --- 4. 5しきい値 × 3段数 = 15組み合わせを 1条件/Tick で掃引 ---
                int totalCombos = Thresholds.Length * StepCounts.Length;
                var rows = new List<SweepRow>(totalCombos);
                int comboIndex = 0;

                for (int ti = 0; ti < Thresholds.Length; ti++)
                {
                    float threshold = Thresholds[ti];
                    for (int si = 0; si < StepCounts.Length; si++)
                    {
                        int steps = StepCounts[si];
                        comboIndex++;

                        if (UpdateProgress(
                            "掃引中 (" + comboIndex + "/" + totalCombos + ") しきい値=" + F(threshold, "F3") + " 段数=" + steps,
                            0.45f + 0.55f * ((comboIndex - 1f) / totalCombos)))
                        {
                            Debug.Log($"[{Tag}] 掃引を中断しました（{comboIndex}/{totalCombos}）。");
                            yield break;
                        }

                        density.DensityThreshold = threshold;
                        density.RaymarchSteps = steps;
                        Vector2[] depth = MeasureDepthAndTime(camera, request, density, out int curSize, out double medianMs, out double meanMs);
                        Require(curSize == depthSize, $"[{Tag}] 深度解像度が変化しました ({curSize} != {depthSize})。");

                        double[] heights = SampleColumnHeights(depth, curSize, columns);
                        SweepRow row = EvaluateRow(threshold, steps, columns, refHeights, heights, medianMs, meanMs);
                        rows.Add(row);
                        LogSweepRow(row, refMedianMs);

                        yield return null;
                    }
                }

                // --- 5. まとめ出力 ---
                LogSummary(rows, columns, pressFinalHeight, voxelSizeMm, activeGridVoxels, meanRimRadiusMm, refMedianMs);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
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

        private static bool UpdateProgress(string info, float progress)
        {
            if (Application.isBatchMode) return false;
            return EditorUtility.DisplayCancelableProgressBar("S-3 閾値・段数の掃引", info, Mathf.Clamp01(progress));
        }

        private static Vector2[] RenderAndReadDepth(
            Camera camera, UniversalRenderPipeline.SingleCameraRequest request,
            WaxDensityFieldRenderer density, out int size)
        {
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture depth = density.CapturedDepth;
            Require(depth != null && depth.width == depth.height, $"[{Tag}] 正方形の描画深度が見つかりません。");
            size = depth.width;
            AsyncGPUReadbackRequest readback = AsyncGPUReadback.Request(depth);
            readback.WaitForCompletion();
            Require(!readback.hasError, $"[{Tag}] 描画深度を読み取れません。");
            return readback.GetData<Vector2>().ToArray();
        }

        private static Vector2[] MeasureDepthAndTime(
            Camera camera, UniversalRenderPipeline.SingleCameraRequest request,
            WaxDensityFieldRenderer density, out int size, out double medianMs, out double meanMs)
        {
            var samples = new double[TimingRepeats];
            Vector2[] lastDepth = null;
            size = 0;
            var watch = new Stopwatch();
            for (int i = 0; i < TimingRepeats; i++)
            {
                watch.Restart();
                lastDepth = RenderAndReadDepth(camera, request, density, out size);
                watch.Stop();
                samples[i] = watch.Elapsed.TotalMilliseconds;
            }

            double sum = 0.0;
            for (int i = 0; i < samples.Length; i++) sum += samples[i];
            meanMs = sum / samples.Length;
            Array.Sort(samples);
            medianMs = samples[samples.Length / 2];
            return lastDepth;
        }

        private static ReferenceColumn[] BuildReferenceColumns(Vector2[] refDepth, int size, out float meanRimRadiusMm)
        {
            float[] edgeRadii = WaxImprintChecks.ReadOutlineRadii(
                refDepth, size, ViewHalfHeight, CardinalDirections, OutlineInnerRadiusMm);
            var list = new List<ReferenceColumn>(9)
            {
                new ReferenceColumn("中心", ColumnKind.Center, Vector2.zero),
                new ReferenceColumn("内側+X", ColumnKind.Inner, new Vector2(InnerColumnRadiusMm, 0f)),
                new ReferenceColumn("内側-X", ColumnKind.Inner, new Vector2(-InnerColumnRadiusMm, 0f)),
                new ReferenceColumn("内側+Z", ColumnKind.Inner, new Vector2(0f, InnerColumnRadiusMm)),
                new ReferenceColumn("内側-Z", ColumnKind.Inner, new Vector2(0f, -InnerColumnRadiusMm)),
            };

            string[] rimNames = { "ふち+X", "ふち-X", "ふち+Z", "ふち-Z" };
            float rimSum = 0f;
            int rimCount = 0;
            for (int i = 0; i < CardinalDirections.Length; i++)
            {
                float edgeR = edgeRadii[i];
                float sampleR = edgeR > OutlineInnerRadiusMm + RimColumnInsetMm
                    ? edgeR - RimColumnInsetMm
                    : 13.0f;
                if (edgeR > 0f)
                {
                    rimSum += sampleR;
                    rimCount++;
                }
                list.Add(new ReferenceColumn(rimNames[i], ColumnKind.Rim, CardinalDirections[i] * sampleR));
            }
            meanRimRadiusMm = rimCount > 0 ? rimSum / rimCount : float.NaN;
            return list.ToArray();
        }

        private static double[] SampleColumnHeights(Vector2[] depth, int size, ReferenceColumn[] columns)
        {
            float pixelSize = 2f * ViewHalfHeight / size;
            Vector2 center = Vector2.one * (0.5f * size - 0.5f);
            var heights = new double[columns.Length];
            for (int i = 0; i < columns.Length; i++)
            {
                Vector2 texel = columns[i].WorldXZ / pixelSize + center;
                heights[i] = SampleHeightBilinear(depth, size, texel);
            }
            return heights;
        }

        private static double SampleHeightBilinear(Vector2[] depth, int size, Vector2 texel)
        {
            int x = Mathf.FloorToInt(texel.x);
            int z = Mathf.FloorToInt(texel.y);
            if (x < 0 || z < 0 || x >= size - 1 || z >= size - 1) return double.NaN;
            int index = z * size + x;
            float a = depth[index].x;
            float b = depth[index + 1].x;
            float c = depth[index + size].x;
            float d = depth[index + size + 1].x;
            if (Mathf.Min(Mathf.Min(a, b), Mathf.Min(c, d)) <= 0f) return double.NaN;
            float fx = texel.x - x;
            float fz = texel.y - z;
            float eyeDepth = Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fz);
            return CameraY - eyeDepth;
        }

        private static SweepRow EvaluateRow(
            float threshold, int steps,
            ReferenceColumn[] columns, double[] refHeights, double[] heights,
            double medianMs, double meanMs)
        {
            double sqSum = 0.0;
            double maxAbs = 0.0;
            double signedSum = 0.0;
            int valid = 0;

            double centerDiff = double.NaN;
            double rimSqSum = 0.0;
            int rimValid = 0;

            for (int i = 0; i < columns.Length; i++)
            {
                if (double.IsNaN(refHeights[i]) || double.IsNaN(heights[i])) continue;
                double diff = heights[i] - refHeights[i];
                double absDiff = Math.Abs(diff);
                sqSum += diff * diff;
                if (absDiff > maxAbs) maxAbs = absDiff;
                signedSum += diff;
                valid++;

                if (columns[i].Kind == ColumnKind.Center) centerDiff = diff;
                else if (columns[i].Kind == ColumnKind.Rim)
                {
                    rimSqSum += diff * diff;
                    rimValid++;
                }
            }

            double rms = valid > 0 ? Math.Sqrt(sqSum / valid) : double.NaN;
            double maxOut = valid > 0 ? maxAbs : double.NaN;
            double meanOut = valid > 0 ? signedSum / valid : double.NaN;
            double rimRms = rimValid > 0 ? Math.Sqrt(rimSqSum / rimValid) : double.NaN;

            return new SweepRow(
                threshold, steps,
                rms, maxOut, meanOut,
                centerDiff, rimRms,
                valid, columns.Length,
                medianMs, meanMs);
        }

        private static void LogSweepRow(SweepRow row, double refMedianMs)
        {
            double stepScale = row.Steps / (double)DefaultSteps;
            double timeRatio = refMedianMs > 0.0 ? row.MedianMs / refMedianMs : double.NaN;
            string line = "[S-3 掃引] しきい値=" + F(row.Threshold, "F3")
                + " 段数=" + row.Steps.ToString(CultureInfo.InvariantCulture)
                + " (" + F(stepScale, "F1") + "x)"
                + " | RMS=" + F(row.RmsDiffMm, "F4") + "mm"
                + " 最大差=" + F(row.MaxDiffMm, "F4") + "mm"
                + " 平均差=" + FSigned(row.MeanDiffMm, "F4") + "mm"
                + " | 中心差=" + FSigned(row.CenterDiffMm, "F4") + "mm"
                + " ふちRMS=" + F(row.RimRmsDiffMm, "F4") + "mm"
                + " 有効列=" + row.ValidColumns.ToString(CultureInfo.InvariantCulture)
                + "/" + row.TotalColumns.ToString(CultureInfo.InvariantCulture)
                + " | 描画中央値=" + F(row.MedianMs, "F2") + "ms"
                + " (平均=" + F(row.MeanMs, "F2") + "ms 参照比=" + F(timeRatio, "F2") + ")";
            Debug.Log(line);
        }

        private static void LogSummary(
            List<SweepRow> rows, ReferenceColumn[] columns,
            float pressFinalHeight, float voxelSizeMm, Vector3 activeGridVoxels,
            float meanRimRadiusMm, double refMedianMs)
        {
            var sb = new StringBuilder();
            sb.Append("[S-3 まとめ] ")
                .Append("参照=(しきい値=").Append(F(ReferenceThreshold, "F3"))
                .Append(", 段数=").Append(ReferenceSteps.ToString(CultureInfo.InvariantCulture))
                .Append(") 押印gap=").Append(F(pressFinalHeight, "F2")).Append("mm")
                .Append(" voxel=").Append(F(voxelSizeMm, "F4")).Append("mm")
                .Append(" activeGrid=(").Append(F(activeGridVoxels.x, "F0"))
                .Append("x").Append(F(activeGridVoxels.y, "F0"))
                .Append("x").Append(F(activeGridVoxels.z, "F0")).Append(")")
                .Append(" 基準列=").Append(columns.Length.ToString(CultureInfo.InvariantCulture))
                .Append("本(中心1/内側r=").Append(F(InnerColumnRadiusMm, "F1"))
                .Append("mm×4/ふち平均r=").Append(F(meanRimRadiusMm, "F2")).Append("mm×4)")
                .Append(" 計測反復=").Append(TimingRepeats.ToString(CultureInfo.InvariantCulture))
                .Append("回/条件 参照描画中央値=").Append(F(refMedianMs, "F2")).Append("ms");

            // 現行しきい値 0.50 における段数比較
            sb.AppendLine();
            sb.Append("  [段数比較 @しきい値 0.500]");
            for (int i = 0; i < rows.Count; i++)
            {
                SweepRow r = rows[i];
                if (Mathf.Abs(r.Threshold - ReferenceThreshold) > 1e-4f) continue;
                sb.Append(" | 段数").Append(r.Steps.ToString(CultureInfo.InvariantCulture))
                    .Append(": RMS=").Append(F(r.RmsDiffMm, "F4")).Append("mm")
                    .Append(" 最大=").Append(F(r.MaxDiffMm, "F4")).Append("mm")
                    .Append(" ").Append(F(r.MedianMs, "F2")).Append("ms");
            }

            // 現行段数 64 におけるしきい値比較
            sb.AppendLine();
            sb.Append("  [しきい値比較 @段数 64]");
            for (int i = 0; i < rows.Count; i++)
            {
                SweepRow r = rows[i];
                if (r.Steps != DefaultSteps) continue;
                sb.Append(" | ").Append(F(r.Threshold, "F3"))
                    .Append(": RMS=").Append(F(r.RmsDiffMm, "F4")).Append("mm")
                    .Append(" 平均=").Append(FSigned(r.MeanDiffMm, "F4")).Append("mm")
                    .Append(" ").Append(F(r.MedianMs, "F2")).Append("ms");
            }

            Debug.Log(sb.ToString());
        }

        private static string F(double value, string format = "F3") =>
            double.IsNaN(value) || double.IsInfinity(value)
                ? "NA"
                : value.ToString(format, CultureInfo.InvariantCulture);

        private static string FSigned(double value, string format = "F3") =>
            double.IsNaN(value) || double.IsInfinity(value)
                ? "NA"
                : (value >= 0.0 ? "+" : "") + value.ToString(format, CultureInfo.InvariantCulture);
    }
}
#endif
