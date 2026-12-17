#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxPatternFormingChecks
    {
        private const string Menu = "シーリングワックス/検証/09-11 雪の結晶（製品）の確実な転写";
        private const string Tag = "09-11";
        private const float Step = WaxFluidSimulation.StepSeconds;
        private const float Gap = WaxFluidSimulation.RimPressGap;
        private const float Raised = WaxFluidDemo.RaisedStampHeight;
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 18f;
        private const float InitialTemperature = 95f;
        private const int MaxPressSteps = 4 * 120;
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
            var target = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
            WaxStampHead generated = null;
            ComputeShader solver = null;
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
                using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();
                density.EnableGridCapture();

                int? reducedCount = null;
                (bool displayed, float continuity, float p95) enough = default;
                (bool rejected, float continuity) shortage = default;
                var summaries = new List<string>();
                foreach (bool sufficient in new[] { true, false })
                {
                    string trial = sufficient ? "A（十分）" : "B（不足）";
                    fluid.Reset(lowAmount: !sufficient, usePresetAmount: true, presetParticleLimit: reducedCount);
                    fluid.SetAllParticleTemperaturesForDebug(InitialTemperature);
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

                    var depth = WaxImprintChecks.ReadImprintDepth(camera, request, density, Tag, out int size);
                    if (sufficient)
                    {
                        // Radial profile of the released surface across the forming
                        // boundary, from the same depth capture used below.
                        Debug.Log($"[{Tag}] {trial} 径方向プロファイル 上面高さ(mm) {FormatRadialProfile(depth, size)}");
                        Debug.Log(WaxRimTipMeasurement.Measure(depth, size, ViewHalfHeight, CameraY,
                            density.CapturedVoxelSize));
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
                        shortage = (!result.Value.Formed && result.Value.Shortfall > 0f && fluid.FormedStamp == null, continuity);
                    }
                }
                Require(enough.displayed, $"[{Tag}] 十分な蝋で形成した形状が離型後に表示されません。");
                Require(enough.continuity >= 0.95f && enough.p95 <= 0.10f, $"[{Tag}] 十分試行の転写が目安を下回りました。");
                Require(shortage.rejected, $"[{Tag}] 蝋が不足した場合は成形しません。");
                Require(shortage.continuity < enough.continuity, $"[{Tag}] 不足試行で転写の差を検出できません。");
                Debug.Log($"[{Tag}] PASS 雪の結晶（製品）の確実な転写と蝋不足");
                Debug.Log($"[{Tag} まとめ] PASS\n{string.Join("\n", summaries)}");
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
                UnityEngine.Object.DestroyImmediate(solver);
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(target);
            }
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
