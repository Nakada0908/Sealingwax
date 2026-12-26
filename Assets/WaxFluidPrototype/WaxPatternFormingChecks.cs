#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxPatternFormingChecks
    {
        private const string Menu = "シーリングワックス/検証/個別チェック/09-11 雪の結晶（製品）の確実な転写";
        private const string Tag = "09-11";
        private const float Step = WaxFluidSimulation.StepSeconds;
        private const float Gap = WaxFluidSimulation.RimPressGap;
        private const float Raised = WaxFluidDemo.RaisedStampHeight;
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 18f;
        private const float InitialTemperature = 95f;
        private const float OffsetPileX = 9f;
        private const int LocalSectors = 8;
        internal const int MaxPressSteps = 4 * 120;
        private static readonly string[] DensityStageNames =
        {
            "スプラット・正規化後", "ぼかし後", "ふち補正後", "輪郭・高さワープ後",
            "成形合成後", "項目104パス後", "気泡削り後（最終）"
        };
        private static IEnumerator<object> trials;

        [MenuItem(Menu)]
        public static void Run()
        {
            if (!CanRun()) return;
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                $"[{Tag}] Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, $"[{Tag}] 流体ソルバーが見つかりません。");
            trials = RunTrials(shader).GetEnumerator();
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem(Menu, true)]
        private static bool CanRun() => trials == null && !EditorApplication.isPlayingOrWillChangePlaymode;

        private static void Tick()
        {
            try
            {
                if (!trials.MoveNext()) Stop();
            }
            catch (Exception error)
            {
                Stop();
                Debug.LogException(error);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) Stop();
        }

        private static void Stop()
        {
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            trials?.Dispose();
            trials = null;
        }

        internal static void PrepareFormingPile(WaxFluidSimulation fluid, bool lowAmount = false,
            int? presetParticleLimit = null)
        {
            fluid.Reset(lowAmount: lowAmount, usePresetAmount: true, presetParticleLimit: presetParticleLimit);
            fluid.SetAllParticleTemperaturesForDebug(InitialTemperature);
        }

        private static IEnumerable<object> RunTrials(ComputeShader shader)
        {
            var host = new GameObject($"{Tag} 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
            WaxStampHead generated = null;
            ComputeShader solver = null;
            RTHandle[] stageCaptures = null;
            try
            {
                // The check spans Editor frames and keeps its binding state local to this trial.
                solver = UnityEngine.Object.Instantiate(shader);
                var camera = host.GetComponent<Camera>();
                var request = WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                Require(RenderPipeline.SupportsRenderRequest(camera, request), $"[{Tag}] URP の描画リクエストに対応していません。");
                var head = WaxStampHead.LoadSnowflake(out generated);
                using var fluid = new WaxFluidSimulation(WaxParticleResolution.Standard);
                fluid.Initialize(solver);
                fluid.SetStampMode(WaxStampMode.Product, head);
                using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, FormedStampBlendOverride = 1f };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();
                density.EnableGridCapture();

                int? reducedCount = null;
                (bool displayed, float continuity, float p95) enough = default;
                (bool partial, float continuity, int filled, int full, int total) shortage = default;
                var summaries = new List<string>();
                foreach (bool sufficient in new[] { true, false })
                {
                    string trial = sufficient ? "A（十分）" : "B（不足）";
                    PrepareFormingPile(fluid, !sufficient, reducedCount);
                    fluid.ReadPressStart(0f, 0f);
                    float height = Raised;
                    for (int steps = 0; height > Gap && steps < MaxPressSteps; steps++)
                    {
                        float speed = WaxFluidDemo.PressApproachSpeed(height, Gap, WaxFluidDemo.DefaultPressSpeed);
                        height = fluid.Step(true, Mathf.MoveTowards(height, Gap, speed * Step), 0f);
                        if (steps % 8 == 7 && height > Gap) yield return null;
                    }

                    fluid.EvaluateProductForming(Gap);
                    var result = fluid.PatternFormingResult;
                    Debug.Log(FormattableString.Invariant(
                        $"[{Tag}] {trial} 粒子間隔={fluid.ParticleSpacing:F2} mm 粒子数={fluid.Count} 押印平面={height:F3} mm 体積判定 {result?.ToString() ?? "未到達"}"));
                    Require(result.HasValue, $"[{Tag}] {trial} 押し切りに到達していません。");
                    density.SetPressedSurface(height, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                    RenderPipeline.SubmitRenderRequest(camera, request); // Capture the shoulder before cooling steps.
                    var balance = density.ReadFormingVolumeBalance(includeComponents: true);
                    if (balance.HasValue)
                        Debug.Log(FormattableString.Invariant(
                            $"[{Tag}] {trial} 密度場の体積差 Ω={balance.Value.formed:F2} mm³ 肩={balance.Value.shoulder:F2} mm³ 残差={balance.Value.residual:F2} mm³ 接続残差最大={balance.Value.connectionResidual:F3} mm 最大シフト={balance.Value.maxShift:F3} mm"));
                    if (sufficient)
                    {
                        var pressDepth = WaxImprintChecks.ReadImprintDepth(camera, request, density, Tag, out int pressSize);
                        Debug.Log($"[{Tag}] {trial} 径方向プロファイル（押印直後） 上面高さ(mm) {FormatRadialProfile(pressDepth, pressSize)}");
                    }

                    int waitSteps = 0;
                    fluid.ReadThermalSummary(measureHeadContact: true);
                    while (!fluid.CanReleaseHead && waitSteps < WaxHeadReleaseChecks.MaximumWaitSteps)
                    {
                        for (int i = 0; i < 8; i++, waitSteps++) height = fluid.Step(true, Gap, 0f);
                        yield return null;
                        fluid.ReadThermalSummary(measureHeadContact: true);
                    }
                    bool releaseReady = fluid.CanReleaseHead;
                    for (int i = 0; height < Raised; i++)
                    {
                        height = Mathf.MoveTowards(height, Raised, WaxFluidDemo.DefaultPressSpeed * Step);
                        fluid.Step(height < Raised, height, 0f, releasing: true);
                        if (i % 8 == 7) yield return null;
                    }

                    if (sufficient)
                    {
                        stageCaptures = CreateDensityStageCaptures();
                        density.SetDensityStageCaptures(stageCaptures);
                    }
                    density.EnableDensityVolumeCapture();
                    var depth = WaxImprintChecks.ReadImprintDepth(camera, request, density, Tag, out int size);
                    density.DisableDensityVolumeCapture();
                    density.SetDensityStageCaptures(null);
                    if (sufficient)
                    {
                        // Radial profile of the released surface across the forming
                        // boundary, from the same depth capture used below.
                        Debug.Log($"[{Tag}] {trial} 径方向プロファイル 上面高さ(mm) {FormatRadialProfile(depth, size)}");
                        Debug.Log(WaxRimTipMeasurement.Measure(depth, size, ViewHalfHeight, CameraY,
                            density.CapturedVoxelSize));
                    }
                    var volume = density.CapturedDensityVolume;
                    if (volume == null || volume.dimension != TextureDimension.Tex3D)
                    {
                        if (sufficient)
                            Debug.Log(WaxRimCrossSectionMeasurement.Missing("断面計測用の密度ボリュームが見つかりません。"));
                        Debug.Log(WaxRimGrainMeasurement.Missing(trial, fluid.Count, "密度ボリュームが見つかりません。"));
                        Debug.Log(WaxRimMultiHeightMeasurement.Missing(trial, fluid.Count, "密度ボリュームが見つかりません。"));
                    }
                    else
                    {
                        // A plain 3D readback contains only the first slice on PC.
                        int sliceSize = volume.width * volume.height;
                        using var volumeData = new NativeArray<Vector4>(sliceSize * volume.volumeDepth, Allocator.Temp);
                        bool readbackError = false;
                        for (int z = 0; z < volume.volumeDepth && !readbackError; z++)
                        {
                            var sliceReadback = AsyncGPUReadback.Request(volume, 0, 0, volume.width,
                                0, volume.height, z, 1, GraphicsFormat.R32G32B32A32_SFloat);
                            sliceReadback.WaitForCompletion();
                            if (sliceReadback.hasError) { readbackError = true; break; }
                            sliceReadback.GetData<Vector4>().CopyTo(volumeData.GetSubArray(z * sliceSize, sliceSize));
                        }
                        if (sufficient)
                            Debug.Log(readbackError
                                ? WaxRimCrossSectionMeasurement.Missing("断面計測用の密度ボリュームを読み取れません。")
                                : WaxRimCrossSectionMeasurement.Measure(depth, size, ViewHalfHeight,
                                    volumeData, volume.width, volume.height, volume.volumeDepth,
                                    density.CapturedGridData, density.DensityThreshold));
                        Debug.Log(readbackError
                            ? WaxRimGrainMeasurement.Missing(trial, fluid.Count, "密度ボリュームを読み取れません。")
                            : WaxRimGrainMeasurement.Measure(trial, fluid.Count, depth, size, ViewHalfHeight,
                                volumeData, volume.width, volume.height, volume.volumeDepth,
                                density.CapturedGridData, density.DensityThreshold));
                        Debug.Log(readbackError
                            ? WaxRimMultiHeightMeasurement.Missing(trial, fluid.Count, "密度ボリュームを読み取れません。")
                            : WaxRimMultiHeightMeasurement.Measure(trial, fluid.Count, depth, size, ViewHalfHeight,
                                volumeData, volume.width, volume.height, volume.volumeDepth,
                                density.CapturedGridData, density.DensityThreshold));
                    }
                    if (sufficient)
                    {
                        Debug.Log(MeasureDensityStages(depth, size, density, stageCaptures));
                        foreach (var capture in stageCaptures) capture.Release();
                        stageCaptures = null;
                    }
                    int points = 0, transferred = 0;
                    var errors = new List<float>();
                    foreach (var line in WaxStampTestPattern.Branches)
                    {
                        float length = Vector2.Distance(line.Start, line.End);
                        const float endMargin = 0.22f;
                        int count = Mathf.Max(1, Mathf.CeilToInt((length - 2f * endMargin) / 0.125f));
                        for (int i = 0; i < count; i++)
                        {
                            float distance = Mathf.Lerp(endMargin, length - endMargin, (i + 0.5f) / count);
                            Vector2 point = Vector2.Lerp(line.Start, line.End, distance / length);
                            Vector2 pixel = (point / (2f * ViewHalfHeight) + Vector2.one * 0.5f) * size;
                            float eyeDepth = depth[Mathf.FloorToInt(pixel.y) * size + Mathf.FloorToInt(pixel.x)].x;
                            points++;
                            if (eyeDepth <= 0f || !float.IsFinite(eyeDepth)) continue;
                            float relief = CameraY - eyeDepth - Gap;
                            if (relief >= 0.8f * WaxStampTestPattern.Depth) transferred++;
                            float targetRelief = WaxStampHeightfield.Sample(head.Heightfield, point);
                            errors.Add(Mathf.Abs(relief - targetRelief));
                        }
                    }

                    float continuity = transferred / (float)points;
                    errors.Sort();
                    float p95 = errors.Count > 0 ? errors[Mathf.CeilToInt(0.95f * errors.Count) - 1] : float.NaN;
                    Debug.Log(FormattableString.Invariant(
                        $"[{Tag}] {trial} 離型後 中心線連続率={continuity:P2} ({transferred}/{points}) 上面高さ誤差p95={p95:F3} mm 欠測={points - errors.Count} 冷却={waitSteps * Step:F2} s 離型条件={releaseReady}"));
                    string balanceSummary = balance.HasValue
                        ? FormattableString.Invariant(
                            $"密度場の体積差 Ω={balance.Value.formed:F2} mm³ 肩={balance.Value.shoulder:F2} mm³ 残差={balance.Value.residual:F2} mm³ 必要量(内側の不足量)={-balance.Value.formed:F2} mm³ C={balance.Value.connection:F2} mm³ D={balance.Value.redistribution:F2} mm³ 接続残差最大={balance.Value.connectionResidual:F3} mm 最大シフト={balance.Value.maxShift:F3} mm")
                        : "密度場の体積差=なし";
                    string reason = result.Value.Formed ? string.Empty : " 理由=蝋量不足";
                    summaries.Add(FormattableString.Invariant(
                        $"{trial} {balanceSummary} 中心線連続率={continuity:P2} ({transferred}/{points}) 上面高さ誤差p95={p95:F3} mm 欠測={points - errors.Count} 成形={result.Value.Formed}{reason}"));

                    if (sufficient)
                    {
                        enough = (result.Value.Formed && fluid.FormedStamp != null && balance.HasValue, continuity, p95);
                        // Bound the entire B batch by 60% of A's measured need, even if every
                        // particle belongs to the pressed pool. Use the low preset's drop profile.
                        reducedCount = Mathf.Max(1, Mathf.FloorToInt(0.60f * result.Value.Required / fluid.ParticleVolume));
                    }
                    else
                    {
                        var fill = MeasureLocalFill(fluid.FormedStamp?.LocalFill, head.Heightfield);
                        shortage = (!result.Value.Formed && result.Value.Shortfall > 0f
                            && fluid.FormedStamp != null && fill.filled > 0 && fill.full < fill.total,
                            continuity, fill.filled, fill.full, fill.total);
                    }
                }
                var localFill = new List<string>();
                float centralNegativeXDepth = float.NaN;
                float shiftedNegativeXDepth = float.NaN;
                float centralNegativeXWax = float.NaN;
                float shiftedNegativeXWax = float.NaN;
                foreach (float pileOffset in new[] { 0f, OffsetPileX })
                {
                    string trial = pileOffset == 0f ? "中央" : FormattableString.Invariant($"山を+Xへ{pileOffset:F1} mm");
                    PrepareFormingPile(fluid);
                    if (pileOffset != 0f)
                    {
                        // Move only the trial's initial pile; the product head remains at the origin.
                        var initial = new Vector4[fluid.Count];
                        fluid.Positions.GetData(initial, 0, 0, initial.Length);
                        for (int i = 0; i < initial.Length; i++) initial[i].x += pileOffset;
                        fluid.Positions.SetData(initial, 0, 0, initial.Length);
                    }
                    fluid.ReadPressStart(0f, 0f);
                    float height = Raised;
                    for (int steps = 0; height > Gap && steps < MaxPressSteps; steps++)
                    {
                        float speed = WaxFluidDemo.PressApproachSpeed(height, Gap, WaxFluidDemo.DefaultPressSpeed);
                        height = fluid.Step(true, Mathf.MoveTowards(height, Gap, speed * Step), 0f);
                        if (steps % 8 == 7 && height > Gap) yield return null;
                    }
                    fluid.EvaluateProductForming(Gap);
                    density.SetPressedSurface(height, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                    var depth = WaxImprintChecks.ReadImprintDepth(camera, request, density, Tag, out int size);
                    var positions = new Vector4[fluid.Count];
                    fluid.Positions.GetData(positions, 0, 0, positions.Length);
                    var report = FormatLocalFill(trial, height, fluid.PatternFormingResult, positions,
                        fluid.ParticleVolume, head.Heightfield, depth, size);
                    localFill.Add(report.text);
                    if (pileOffset == 0f)
                    {
                        centralNegativeXDepth = report.meanDepthCoverage[4];
                        centralNegativeXWax = report.waxVolume[4];
                    }
                    else
                    {
                        shiftedNegativeXDepth = report.meanDepthCoverage[4];
                        shiftedNegativeXWax = report.waxVolume[4];
                    }
                }
                Debug.Log($"[95 局所充填] 押し切り直後、柄円内、0°=+X、角度は+Z方向。蝋量は粒子位置、成形深さは押印平面からの描画上面高（柄の目標深さ>0.05 mm の点）。\n{string.Join("\n", localFill)}");
                Require(shiftedNegativeXWax < centralNegativeXWax * 0.6f,
                    $"[{Tag}] ずらし試行の−X側で蝋量の減少を再現できません。");
                // The 0.10 mm difference is above R16 depth quantization and capture noise.
                // The means here count unformed (missing) samples as depth 0: a point
                // the wax never reached forms nothing, so a measured-only mean hides
                // exactly the shortage this assertion exists to catch (the shifted
                // sector's shortfall shows up as missing samples, not shallower ones).
                Require(float.IsFinite(centralNegativeXDepth) && float.IsFinite(shiftedNegativeXDepth)
                    && centralNegativeXDepth - shiftedNegativeXDepth >= 0.10f,
                    $"[{Tag}] 局所充填の成形深さ差が 0.10 mm 未満です（欠測は深さ0換算）。中央={centralNegativeXDepth:F3} mm ずらし={shiftedNegativeXDepth:F3} mm");
                // No-contact check: when no wax contacts the forming disk, local fill is all zero
                // and no formed stamp is created.
                fluid.Reset(lowAmount: true, usePresetAmount: true, presetParticleLimit: 1);
                fluid.SetAllParticleTemperaturesForDebug(InitialTemperature);
                var far = new Vector4[fluid.Count];
                fluid.Positions.GetData(far, 0, 0, far.Length);
                for (int i = 0; i < far.Length; i++)
                {
                    far[i].x = WaxFluidSimulation.StampRadius + 5f;
                    far[i].z = 0f;
                }
                fluid.Positions.SetData(far, 0, 0, far.Length);
                fluid.Step(true, Gap, 0f);
                fluid.EvaluateProductForming(Gap);
                bool noContactEmpty = fluid.PatternFormingResult.HasValue
                    && fluid.PatternFormingResult.Value.Supply == 0f
                    && fluid.FormedStamp == null;

                Require(enough.displayed, $"[{Tag}] 十分な蝋で形成した形状が離型後に表示されません。");
                Require(enough.continuity >= 0.95f && enough.p95 <= 0.10f, $"[{Tag}] 十分試行の転写が目安を下回りました。");
                Require(shortage.partial, FormattableString.Invariant(
                    $"[{Tag}] 不足試行で部分充填のスタンプが形成されません（充填={shortage.filled}/{shortage.total}, 満充填={shortage.full}/{shortage.total}）。"));
                Require(shortage.continuity < enough.continuity, $"[{Tag}] 不足試行で転写の差を検出できません。");
                Require(noContactEmpty, $"[{Tag}] 無接触試行で充填 0（スタンプなし）になりません。");
                Debug.Log($"[{Tag}] PASS 雪の結晶（製品）の確実な転写と蝋不足");
                Debug.Log($"[{Tag} まとめ] PASS\n{string.Join("\n", summaries)}");
            }
            finally
            {
                if (stageCaptures != null)
                    foreach (var capture in stageCaptures) capture?.Release();
                WaxStampHead.DestroyGenerated(generated);
                UnityEngine.Object.DestroyImmediate(solver);
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static RTHandle[] CreateDensityStageCaptures()
        {
            var descriptor = new RenderTextureDescriptor(128, 96, GraphicsFormat.R16G16B16A16_SFloat, 0)
            {
                dimension = TextureDimension.Tex3D,
                volumeDepth = 128,
                msaaSamples = 1,
                enableRandomWrite = false
            };
            var captures = new RTHandle[DensityStageNames.Length];
            try
            {
                for (int i = 0; i < captures.Length; i++)
                    captures[i] = RTHandles.Alloc(descriptor, filterMode: FilterMode.Point,
                        name: $"09-11 item 108 stage {i + 1}");
                return captures;
            }
            catch
            {
                foreach (var capture in captures) capture?.Release();
                throw;
            }
        }

        private static string MeasureDensityStages(NativeArray<Vector2> depth, int size,
            WaxDensityFieldRenderer density, RTHandle[] captures)
        {
            var log = new StringBuilder("[108 段別] 診断のみ（合否なし）。09-11 A（十分）の同一離型後フレーム。深度輪郭・格子・しきい値は全段共通。");
            log.AppendLine().Append("スプラット段はクリア・加算・正規化を同一パスで実行するため正規化後。ぼかし段はX/Y/Zを同一パスで実行するためZ後。ふち補正段は表面・ふちの補正後、ワープ段は輪郭・高さの両ワープ後。条件付きパスが無効ならその段は前段と同じ密度。");
            Vector4[] grid = density.CapturedGridData;
            for (int stage = 0; stage < captures.Length; stage++)
            {
                var volume = captures[stage]?.rt;
                if (volume == null || volume.dimension != TextureDimension.Tex3D)
                {
                    log.AppendLine().Append($"{DensityStageNames[stage]}: 外壁角度中央値=NA 外縁曲率半径中央値=NA 有効方位数=0/256, 0/256（密度なし）");
                    continue;
                }
                int sliceSize = volume.width * volume.height;
                using var volumeData = new NativeArray<Vector4>(sliceSize * volume.volumeDepth, Allocator.Temp);
                bool readbackError = false;
                for (int z = 0; z < volume.volumeDepth; z++)
                {
                    var slice = AsyncGPUReadback.Request(volume, 0, 0, volume.width,
                        0, volume.height, z, 1, GraphicsFormat.R32G32B32A32_SFloat);
                    slice.WaitForCompletion();
                    if (slice.hasError) { readbackError = true; break; }
                    slice.GetData<Vector4>().CopyTo(volumeData.GetSubArray(z * sliceSize, sliceSize));
                }
                if (readbackError)
                {
                    log.AppendLine().Append($"{DensityStageNames[stage]}: 外壁角度中央値=NA 外縁曲率半径中央値=NA 有効方位数=0/256, 0/256（読み戻し失敗）");
                    continue;
                }
                string report = WaxRimCrossSectionMeasurement.Measure(depth, size, ViewHalfHeight,
                    volumeData, volume.width, volume.height, volume.volumeDepth, grid, density.DensityThreshold);
                ExtractStageMetric(report, "外壁角度", out string angle, out string angleValid);
                ExtractStageMetric(report, "外縁曲率半径", out string curvature, out string curvatureValid);
                log.AppendLine().Append($"{DensityStageNames[stage]}: 外壁角度中央値={angle} 外縁曲率半径中央値={curvature} 有効方位数={angleValid}, {curvatureValid}");
            }
            return log.ToString();
        }

        private static void ExtractStageMetric(string report, string label, out string median, out string valid)
        {
            median = "NA";
            valid = "0/256";
            foreach (string line in report.Split('\n'))
            {
                if (!line.StartsWith(label + ":", StringComparison.Ordinal)) continue;
                int start = line.IndexOf("中央値=", StringComparison.Ordinal) + "中央値=".Length;
                int end = line.IndexOf(" p95=", start, StringComparison.Ordinal);
                int count = line.IndexOf("有効=", StringComparison.Ordinal);
                if (end > start) median = line.Substring(start, end - start);
                if (count >= 0) valid = line.Substring(count + "有効=".Length).Trim();
                return;
            }
        }

        private static (string text, float[] meanDepthCoverage, float[] waxVolume) FormatLocalFill(string trial, float height, WaxPatternFormingResult? result,
            Vector4[] positions, float particleVolume, Texture2D heightfield, NativeArray<Vector2> depth, int size)
        {
            var particleCounts = new int[LocalSectors];
            var reliefSums = new double[LocalSectors];
            var reliefMax = new float[LocalSectors];
            var samples = new int[LocalSectors];
            var missing = new int[LocalSectors];
            var meanDepth = new float[LocalSectors];
            var meanDepthCoverage = new float[LocalSectors];
            var waxVolume = new float[LocalSectors];
            float radiusSquared = WaxStampHeightfield.FormingRadius * WaxStampHeightfield.FormingRadius;
            foreach (Vector4 particle in positions)
            {
                var point = new Vector2(particle.x, particle.z);
                if (particle.y < WaxFluidSimulation.DomainMin.y || point.sqrMagnitude >= radiusSquared) continue;
                particleCounts[LocalSector(point)]++;
            }

            // Sample the same captured depth used by the existing imprint check, only where
            // the product heightfield asks for relief. Invalid depth samples are counted separately.
            var target = heightfield.GetPixelData<ushort>(0);
            for (int z = 0; z < WaxStampHeightfield.Size; z++)
            for (int x = 0; x < WaxStampHeightfield.Size; x++)
            {
                var point = WaxStampHeightfield.TexelCenter(x, z);
                if (point.sqrMagnitude >= radiusSquared || target[z * WaxStampHeightfield.Size + x] * WaxStampHeightfield.DepthUnit < 0.05f)
                    continue;
                int sector = LocalSector(point);
                int px = Mathf.FloorToInt((point.x / (2f * ViewHalfHeight) + 0.5f) * size);
                int py = Mathf.FloorToInt((point.y / (2f * ViewHalfHeight) + 0.5f) * size);
                float eyeDepth = depth[py * size + px].x;
                if (eyeDepth <= 0f || !float.IsFinite(eyeDepth))
                {
                    missing[sector]++;
                    continue;
                }
                float relief = Mathf.Max(0f, CameraY - eyeDepth - height);
                reliefSums[sector] += relief;
                reliefMax[sector] = Mathf.Max(reliefMax[sector], relief);
                samples[sector]++;
            }

            var report = new StringBuilder(FormattableString.Invariant(
                $"{trial} 押印平面={height:F3} mm 体積判定={result?.ToString() ?? "未到達"}"));
            for (int sector = 0; sector < LocalSectors; sector++)
            {
                meanDepth[sector] = samples[sector] > 0 ? (float)(reliefSums[sector] / samples[sector]) : float.NaN;
                int coverageSamples = samples[sector] + missing[sector];
                meanDepthCoverage[sector] = coverageSamples > 0 ? (float)(reliefSums[sector] / coverageSamples) : float.NaN;
                waxVolume[sector] = particleCounts[sector] * particleVolume;
                string average = samples[sector] > 0
                    ? (reliefSums[sector] / samples[sector]).ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                    : "-";
                string coverageAverage = coverageSamples > 0
                    ? meanDepthCoverage[sector].ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                    : "-";
                string maximum = samples[sector] > 0
                    ? reliefMax[sector].ToString("F3", System.Globalization.CultureInfo.InvariantCulture) : "-";
                report.AppendLine();
                report.Append(FormattableString.Invariant(
                    $"  セクター{sector} ({sector * 45}°±22.5°): 蝋量={particleCounts[sector] * particleVolume:F2} mm³ 粒子={particleCounts[sector]} 成形深さ平均={average} mm 欠測0換算平均={coverageAverage} mm 最大={maximum} mm 深さ標本={samples[sector]} 欠測={missing[sector]}"));
            }
            return (report.ToString(), meanDepthCoverage, waxVolume);
        }

        private static (int filled, int full, int total) MeasureLocalFill(Texture2D localFill, Texture2D heightfield)
        {
            if (localFill == null || heightfield == null) return (0, 0, 0);
            var fillPixels = localFill.GetPixelData<ushort>(0);
            var targetPixels = heightfield.GetPixelData<ushort>(0);
            float radiusSquared = WaxStampHeightfield.FormingRadius * WaxStampHeightfield.FormingRadius;
            int filled = 0, full = 0, total = 0;
            for (int z = 0; z < WaxStampHeightfield.Size; z++)
            for (int x = 0; x < WaxStampHeightfield.Size; x++)
            {
                if (WaxStampHeightfield.TexelCenter(x, z).sqrMagnitude >= radiusSquared) continue;
                int index = z * WaxStampHeightfield.Size + x;
                ushort target = targetPixels[index];
                if (target * WaxStampHeightfield.DepthUnit < 0.05f) continue;
                total++;
                ushort fill = fillPixels[index];
                if (fill > 0) filled++;
                if (fill >= target) full++;
            }
            return (filled, full, total);
        }

        private static int LocalSector(Vector2 point)
        {
            float angle = Mathf.Atan2(point.y, point.x) * Mathf.Rad2Deg;
            return Mathf.FloorToInt((angle + 22.5f + 360f) / 45f) % LocalSectors;
        }

        private static string FormatRadialProfile(Unity.Collections.NativeArray<Vector2> depth, int size)
        {
            const int profileBins = 24; // r = 9.0 .. 15.0 mm in 0.25 mm bins.
            var profileSum = new double[profileBins];
            var profileCount = new int[profileBins];
            for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                float eye = depth[py * size + px].x;
                if (eye <= 0f || !float.IsFinite(eye)) continue;
                var point = new Vector2((px + 0.5f) / size - 0.5f, (py + 0.5f) / size - 0.5f)
                    * (2f * ViewHalfHeight);
                float r = point.magnitude;
                if (r < 9f || r >= 15f) continue;
                int bin = Mathf.Min(profileBins - 1, (int)((r - 9f) / 0.25f));
                profileSum[bin] += CameraY - eye;
                profileCount[bin]++;
            }
            var profileText = new System.Text.StringBuilder();
            for (int bin = 0; bin < profileBins; bin++)
            {
                if (bin > 0) profileText.Append(' ');
                string value = profileCount[bin] > 0
                    ? (profileSum[bin] / profileCount[bin]).ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                    : "-";
                profileText.Append(FormattableString.Invariant($"{9f + bin * 0.25f:F2}:{value}"));
            }
            return profileText.ToString();
        }
    }
}
#endif
