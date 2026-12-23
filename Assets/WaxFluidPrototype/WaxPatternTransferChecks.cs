#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxPatternTransferChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/09/09-10 雪の結晶の転写限界と粒子負荷";
        private const string Tag = "09-10";
        private const float Step = WaxFluidSimulation.StepSeconds;
        private const float Raised = WaxFluidDemo.RaisedStampHeight;
        private const float Gap = WaxFluidSimulation.RimPressGap;
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 18f;
        private const int StepsPerFrame = 2;
        private const int MaxPressSteps = 4 * 120;
        private const float InitialTemperature = 95f;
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

        private static IEnumerable<object> RunTrials(ComputeShader shader)
        {
            var host = new GameObject($"{Tag} 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var frameTarget = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            var depthTarget = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
            try
            {
                var camera = host.GetComponent<Camera>();
                foreach (WaxParticleResolution resolution in new[] { WaxParticleResolution.Standard, WaxParticleResolution.Fine })
                {
                    using var fluid = new WaxFluidSimulation(resolution);
                    fluid.Initialize(shader);
                    fluid.SetPatternStamp(true);
                    using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                    Require(density.Error == null, density.Error);
                    var request = WaxImprintChecks.ConfigureImprintCamera(camera, frameTarget, ViewHalfHeight, CameraY);
                    Require(RenderPipeline.SupportsRenderRequest(camera, request), $"[{Tag}] URP の描画リクエストに対応していません。");
                    var frames = new WaxFluidFrameWindow();
                    int timedSteps = 0;
                    float height = Raised;

                    // Warm up a complete stroke, then repeat the same two-stage descent for 300 editor
                    // frame intervals. Capture/readback for the metrics and trial resets are outside this window.
                    for (int stroke = 0; stroke == 0 || frames.Count < WaxFluidFrameWindow.Capacity; stroke++)
                    {
                        PreparePress();
                        frames.SkipInterval();
                        yield return null;
                        if (stroke > 0) frames.Record(Time.realtimeSinceStartupAsDouble);
                        for (int steps = 0; steps < MaxPressSteps && height > Gap && frames.Count < WaxFluidFrameWindow.Capacity;)
                        {
                            for (int i = 0; i < StepsPerFrame && height > Gap; i++, steps++)
                            {
                                Descend();
                                if (stroke > 0) timedSteps++;
                            }
                            density.SetPressedSurface(height, 0f, 0f, fluid.GrooveWidth, WaxFluidDemo.PressedRimFade(height - Gap));
                            RenderPipeline.SubmitRenderRequest(camera, request);
                            yield return null;
                            if (stroke > 0) frames.Record(Time.realtimeSinceStartupAsDouble);
                        }
                    }

                    var timing = frames.Summarize();
                    float renderScale = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline
                        ? pipeline.renderScale : 1f;
                    float summarySpacing = fluid.ParticleSpacing;
                    int summaryCount = fluid.Count;
                    var summaryRows = new List<SummaryRow>();
                    var log = new StringBuilder(FormattableString.Invariant(
                        $"[{Tag}] 診断のみ（合否なし） 粒子間隔 {fluid.ParticleSpacing:F2} mm／{fluid.Count:N0} 粒子／1.5 g／初温 {InitialTemperature:F0} ℃／Tenacious・大理石／水平・中央／隙間目標 {Gap:F2} mm"));
                    log.AppendLine().Append(FormattableString.Invariant(
                        $"下降中の Editor フレーム間隔（1920×1080 ターゲット・密度場＋レイマーチ・暖機後・{SystemInfo.graphicsDeviceType}） renderScale={renderScale:F2} N={frames.Count} 中央値={timing.median:F3} ms p95={timing.p95:F3} ms 16.667 ms 超={timing.overBudget} 固定ステップ={timedSteps}（最大 {StepsPerFrame}/フレーム）"));
                    log.AppendLine().Append("中心線連続率は押印平面から 0.48 mm（0.60 mm の80%）以上の点／全点。"
                        + "上面高さ誤差 p95 は目標平面＋0.60 mm からの絶対誤差（実測点、欠測数は併記）。目安 95%／0.10 mm。");
                    log.AppendLine().Append("粒子側は中心線直交断面の幅内・前後各0.5粒子間隔にある最高粒子中心＋衝突半径。"
                        + "表示側は真上の密度レイマーチ深度。離型後を主結果とする。");

                    request = WaxImprintChecks.ConfigureImprintCamera(camera, depthTarget, ViewHalfHeight, CameraY);
                    density.EnableDepthCapture();
                    density.EnableGridCapture();
                    PreparePress();
                    for (int steps = 0; height > Gap && steps < MaxPressSteps; steps++)
                    {
                        Descend();
                        if (steps % 8 == 7) yield return null;
                    }
                    float imprintHeight = height;
                    log.AppendLine().Append(FormattableString.Invariant(
                        $"押印平面 {imprintHeight:F3} mm（{(height <= Gap ? "押し切り到達" : "固化停止を含む下降上限")}）"));
                    Capture(height <= Gap ? "押し切り直後" : "下降終了時", imprintHeight, includeDisplayComparison: false);

                    int waitSteps = 0;
                    fluid.ReadThermalSummary(measureHeadContact: true);
                    while (!fluid.CanReleaseHead && waitSteps < WaxHeadReleaseChecks.MaximumWaitSteps)
                    {
                        for (int i = 0; i < 8; i++, waitSteps++) height = fluid.Step(true, imprintHeight, 0f);
                        yield return null;
                        fluid.ReadThermalSummary(measureHeadContact: true);
                    }
                    log.AppendLine().Append(FormattableString.Invariant(
                        $"冷却待機 {waitSteps * Step:F2} s／固化率 {fluid.SolidFraction:P1}／離型条件 {(fluid.CanReleaseHead ? "到達" : "上限で離型")}"));
                    Capture("離型直前", imprintHeight, includeDisplayComparison: false);
                    for (int i = 0; height < Raised; i++)
                    {
                        height = Mathf.MoveTowards(height, Raised, WaxFluidDemo.DefaultPressSpeed * Step);
                        fluid.Step(height < Raised, height, 0f, releasing: true);
                        if (i % 8 == 7) yield return null;
                    }
                    Capture("離型後（主結果）", imprintHeight, includeDisplayComparison: true, summaryRows);
                    Debug.Log(log.ToString());
                    Debug.Log(BuildSummary(summarySpacing, summaryCount, summaryRows));

                    void PreparePress()
                    {
                        fluid.Reset(usePresetAmount: true);
                        fluid.SetAllParticleTemperaturesForDebug(InitialTemperature);
                        fluid.ReadPressStart(0f, 0f);
                        height = Raised;
                    }

                    void Descend()
                    {
                        float speed = WaxFluidDemo.PressApproachSpeed(height, Gap, WaxFluidDemo.DefaultPressSpeed);
                        height = fluid.Step(true, Mathf.MoveTowards(height, Gap, speed * Step), 0f);
                    }

                    void Capture(string stage, float plane, bool includeDisplayComparison, List<SummaryRow> rows = null)
                    {
                        log.AppendLine().Append(stage);
                        var particles = Positions(fluid);
                        AppendWidths(log, "粒子側", plane, (line, point) =>
                        {
                            Vector2 along = (line.End - line.Start).normalized;
                            Vector2 across = new(-along.y, along.x);
                            float top = float.NaN;
                            foreach (Vector4 particle in particles)
                            {
                                Vector2 delta = new Vector2(particle.x, particle.z) - point;
                                if (Mathf.Abs(Vector2.Dot(delta, along)) > fluid.ParticleSpacing * 0.5f
                                    || Mathf.Abs(Vector2.Dot(delta, across)) > line.Width * 0.5f) continue;
                                float surface = particle.y + fluid.CollisionRadius;
                                if (float.IsNaN(top) || surface > top) top = surface;
                            }
                            return top;
                        }, rows);

                        density.SetPressedSurface(plane, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                        ReadDisplay(density, "実寸固定・中央保護", plane, rows);
                        if (!includeDisplayComparison) return;

                        density.ProtectPatternSurface = false;
                        ReadDisplay(density, "実寸固定・標準処理", plane, rows);
                        density.BlurStrength = density.ColorCutoff = density.PressedSurfacePolish = 0f;
                        density.UsePressedRimPolish = false;
                        density.OutlineSmoothingOverride = density.RimHeightSmoothingOverride = 0f;
                        ReadDisplay(density, "実寸固定・ぼかし／研磨／ワープ前", plane, rows);

                        if (!fluid.FineParticles) return;
                        density.Enabled = false;
                        using var linked = new WaxDensityFieldRenderer(camera, fluid, linkSamplingToParticles: true) { Enabled = true };
                        Require(linked.Error == null, linked.Error);
                        linked.EnableDepthCapture();
                        linked.EnableGridCapture();
                        linked.SetPressedSurface(plane, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                        ReadDisplay(linked, "粒子間隔連動・中央保護", plane, rows);
                    }

                    void ReadDisplay(WaxDensityFieldRenderer renderer, string treatment, float plane, List<SummaryRow> rows = null)
                    {
                        var depth = WaxImprintChecks.ReadImprintDepth(camera, request, renderer, Tag, out int size);
                        log.AppendLine().Append(FormattableString.Invariant(
                            $"表示側 {treatment} 基準ボクセル={renderer.BaseVoxelSize:F3} mm 実効ボクセル={renderer.CapturedVoxelSize:F3} mm splat={renderer.SplatRadius:F3} mm ぼかし半径={(renderer.BlurStrength > 0f ? renderer.BlurRadius : 0f):F3} mm"));
                        AppendWidths(log, treatment, plane, (_, point) =>
                        {
                            Vector2 pixel = (point / (2f * ViewHalfHeight) + Vector2.one * 0.5f) * size;
                            float eyeDepth = depth[Mathf.FloorToInt(pixel.y) * size + Mathf.FloorToInt(pixel.x)].x;
                            return eyeDepth > 0f ? CameraY - eyeDepth : float.NaN;
                        }, rows);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(frameTarget);
                UnityEngine.Object.DestroyImmediate(depthTarget);
            }
        }

        private readonly struct SummaryRow
        {
            public readonly string Source;
            public readonly float Width;
            public readonly int Transferred;
            public readonly int Total;
            public readonly float P95;

            public SummaryRow(string source, float width, int transferred, int total, float p95)
            {
                Source = source;
                Width = width;
                Transferred = transferred;
                Total = total;
                P95 = p95;
            }
        }

        private static string BuildSummary(float spacing, int count, List<SummaryRow> rows)
        {
            var summary = new StringBuilder(FormattableString.Invariant(
                $"[{Tag} まとめ] 粒子間隔 {spacing:F2} mm／{count:N0} 粒子／初温 {InitialTemperature:F0} ℃／隙間目標 {Gap:F2} mm"));
            var order = new List<string>();
            var grouped = new Dictionary<string, List<SummaryRow>>();
            foreach (var row in rows)
            {
                if (!grouped.TryGetValue(row.Source, out var list))
                {
                    list = new List<SummaryRow>();
                    grouped[row.Source] = list;
                    order.Add(row.Source);
                }
                list.Add(row);
            }
            foreach (string source in order)
            {
                summary.Append('\n').Append(source == "粒子側" ? "離型後・結晶 粒子側" : $"離型後・結晶 表示側 {source}");
                foreach (var row in grouped[source])
                {
                    float continuity = row.Transferred / (float)row.Total;
                    string p95Text = float.IsNaN(row.P95) ? "NA" : FormattableString.Invariant($"{row.P95:F3} mm");
                    summary.Append(' ').Append(FormattableString.Invariant(
                        $"幅{row.Width:F2}: {continuity:P1}／p95 {p95Text}"));
                }
            }
            return summary.ToString();
        }

        private static void AppendWidths(StringBuilder log, string source, float plane,
            Func<WaxStampTestPattern.Line, Vector2, float> readTop, List<SummaryRow> summaryRows = null)
        {
            foreach (var bar in WaxStampTestPattern.Bars)
            {
                Append("バー", new[] { bar });
                Append("結晶", WaxStampTestPattern.Branches);

                void Append(string feature, IReadOnlyList<WaxStampTestPattern.Line> lines)
                {
                    int total = 0, transferred = 0;
                    var errors = new List<float>();
                    foreach (var line in lines)
                    {
                        if (line.Width != bar.Width) continue;
                        float length = Vector2.Distance(line.Start, line.End);
                        // Stay away from the end caps and nearby branch joints.
                        const float endMargin = 0.22f;
                        int count = Mathf.Max(1, Mathf.CeilToInt((length - 2f * endMargin) / 0.125f));
                        for (int i = 0; i < count; i++)
                        {
                            float distance = Mathf.Lerp(endMargin, length - endMargin, (i + 0.5f) / count);
                            float top = readTop(line, Vector2.Lerp(line.Start, line.End, distance / length));
                            total++;
                            if (!float.IsFinite(top)) continue;
                            float relief = top - plane;
                            if (relief >= WaxStampTestPattern.Depth * 0.8f) transferred++;
                            errors.Add(Mathf.Abs(relief - WaxStampTestPattern.Depth));
                        }
                    }
                    errors.Sort();
                    float p95Value = errors.Count == 0 ? float.NaN : errors[Mathf.CeilToInt(0.95f * errors.Count) - 1];
                    string p95 = errors.Count == 0 ? "NA" : FormattableString.Invariant($"{p95Value:F3} mm");
                    log.AppendLine().Append(FormattableString.Invariant(
                        $"  {source} {feature} 幅={bar.Width:F2} mm 中心線連続率={transferred / (float)total:P1} ({transferred}/{total}) 上面高さ誤差p95={p95} 欠測={total - errors.Count}"));
                    if (summaryRows != null && feature == "結晶")
                        summaryRows.Add(new SummaryRow(source, bar.Width, transferred, total, p95Value));
                }
            }
        }
    }
}
#endif
