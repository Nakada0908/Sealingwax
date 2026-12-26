using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using System.Globalization;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;
#endif

namespace Sealingwax.Prototype
{
    internal readonly struct WaxImprintProfile
    {
        internal const int SectionCount = 5;
        private const float MinimumRelief = 0.5f;
        internal const float StripWidth = 2.5f;
        internal const float FirstZ = -SectionCount * StripWidth * 0.5f;

        internal readonly int RaisedSections;
        internal readonly float MeanHeight;
        internal readonly float MaxHeight;
        internal readonly float MeanWidth;
        internal readonly float? RaisedTop; // Particle height after removing the stamp slope.
        internal bool Detected => RaisedSections >= 3;

        // Optional measurements for the validation menus, including strips that fail detection.
        internal readonly Section[] Sections;

        internal sealed class Section
        {
            internal readonly (float y, float x, float z, int count)[] Peaks;
            internal float Left, Right;
            internal float Shoulder = float.NaN;
            internal float Top = float.NegativeInfinity;
            internal float Height = float.NaN, Width = float.NaN;
            internal bool Raised;

            // As in 09-7, sample 4 <= |x| <= 7 mm. Average occupied column tops so
            // the lower particle layers do not pull the flat reference down.
            private const int FlatBinsPerSide = 4;
            internal readonly float[] FlatTops = new float[2 * FlatBinsPerSide];

            internal Section(int bins)
            {
                Peaks = new (float, float, float, int)[bins];
                Array.Fill(FlatTops, float.NegativeInfinity);
            }

            internal void RecordFlat(float x, float y)
            {
                float distance = Mathf.Abs(x);
                if (!(distance >= 4f && distance <= 7f)) return;
                int bin = Mathf.Min(FlatBinsPerSide - 1, Mathf.FloorToInt((distance - 4f) * FlatBinsPerSide / 3f));
                if (x > 0f) bin += FlatBinsPerSide;
                FlatTops[bin] = Mathf.Max(FlatTops[bin], y);
            }
        }

        private WaxImprintProfile(int raisedSections, float meanHeight, float maxHeight, float meanWidth, float? raisedTop,
            Section[] sections)
        {
            RaisedSections = raisedSections;
            MeanHeight = meanHeight;
            MaxHeight = maxHeight;
            MeanWidth = meanWidth;
            RaisedTop = raisedTop;
            Sections = sections;
        }

        internal string Summary => $"{(Detected ? "凸部あり" : "凸部を確認できず")} "
            + $"（{RaisedSections}/{SectionCount}断面、高さ {MeanHeight:F2} mm／幅 {MeanWidth:F2} mm）";

        internal float[] FlatReferenceValues()
        {
            if (Sections == null) return null;
            var values = new float[SectionCount];
            for (int i = 0; i < SectionCount; i++)
            {
                float sum = 0f;
                int count = 0;
                foreach (float top in Sections[i].FlatTops)
                {
                    if (float.IsNegativeInfinity(top)) continue;
                    sum += top;
                    count++;
                }
                values[i] = count > 0 ? sum / count : float.NaN;
            }
            return values;
        }

        internal static WaxImprintProfile Read(WaxFluidSimulation fluid, float offset, float tilt, bool captureSections = false)
        {
            var positions = new Vector4[fluid.Count];
            fluid.Positions.GetData(positions, 0, 0, positions.Length);
            return Measure(positions, fluid.GrooveWidth, offset, tilt, captureSections);
        }

#if UNITY_EDITOR
        internal static WaxImprintProfile ReadSurface(NativeArray<Vector2> pixels, int width, int height,
            float halfSize, float cameraY, float grooveWidth, bool flatReference = false, float[] flatReferenceOverride = null)
        {
            // The validation camera looks straight down at the centered, level imprint.
            float pixelSize = 2f * halfSize / height;
            return Measure(SurfacePositions(), grooveWidth, 0f, 0f, captureSections: true,
                flatReference: flatReference, flatReferenceOverride: flatReferenceOverride);

            IEnumerable<Vector4> SurfacePositions()
            {
                for (int z = 0; z < height; z++)
                for (int x = 0; x < width; x++)
                {
                    float depth = pixels[z * width + x].x;
                    if (depth <= 0f) continue;
                    yield return new Vector4((x + 0.5f - width * 0.5f) * pixelSize, cameraY - depth,
                        (z + 0.5f - height * 0.5f) * pixelSize, 0f);
                }
            }
        }
#endif

        private static WaxImprintProfile Measure(IEnumerable<Vector4> positions, float width, float offset, float tilt,
            bool captureSections, bool flatReference = false, float[] flatReferenceOverride = null)
        {
            // Walk five transverse strips in the center of the stamp. Compare top
            // heights against the higher of the two adjacent shoulders.
            int grooveBins = Mathf.Max(1, Mathf.CeilToInt(width / WaxFluidSimulation.Spacing));
            int bins = grooveBins + 4;
            float binWidth = width / grooveBins;
            float left = -width * 0.5f - 2f * binWidth;
            float slope = Mathf.Tan(tilt);
            var tops = new float[SectionCount * bins];
            Array.Fill(tops, float.NegativeInfinity);
            var sections = captureSections ? new Section[SectionCount] : null;
            if (sections != null)
                for (int i = 0; i < SectionCount; i++) sections[i] = new Section(bins);

            foreach (Vector4 position in positions)
            {
                float x = position.x - offset;
                int bin = Mathf.FloorToInt((x - left) / binWidth);
                int section = Mathf.FloorToInt((position.z - FirstZ) / StripWidth);
                if ((uint)section >= (uint)SectionCount) continue;
                float y = position.y - slope * x;
                var detail = sections?[section];
                if (detail != null && (float.IsNaN(y) || float.IsInfinity(y))) detail = null;
                detail?.RecordFlat(x, y);
                if ((uint)bin >= (uint)bins) continue;
                int index = section * bins + bin;
                tops[index] = Mathf.Max(tops[index], y);
                if (detail != null)
                {
                    ref var peak = ref detail.Peaks[bin];
                    peak.count++;
                    if (y == tops[index]) (peak.y, peak.x, peak.z) = (y, x, position.z);
                }
            }

            int raisedSections = 0;
            float heightTotal = 0f, maxHeight = 0f, widthTotal = 0f;
            float? raisedTop = null;
            for (int section = 0; section < SectionCount; section++)
            {
                int index = section * bins;
                float leftShoulder = Mathf.Max(tops[index], tops[index + 1]);
                float rightShoulder = Mathf.Max(tops[index + bins - 2], tops[index + bins - 1]);
                var detail = sections?[section];
                if (detail != null)
                {
                    detail.Left = leftShoulder;
                    detail.Right = rightShoulder;
                    for (int bin = 2; bin < 2 + grooveBins; bin++)
                        detail.Top = Mathf.Max(detail.Top, tops[index + bin]);
                }
                bool hasShoulder = !float.IsNegativeInfinity(leftShoulder) && !float.IsNegativeInfinity(rightShoulder);
                float shoulder = hasShoulder ? Mathf.Max(leftShoulder, rightShoulder) : float.NaN;
                if (hasShoulder && detail != null) detail.Shoulder = shoulder;

                // 描画側はスプラット/ぼかしで隣接肩が約1mm持ち上がるため、09-7 の描画判定だけ平坦基準を使う（2026-12-15 の [09-7 診断] 実測に基づく）。
                // 固定基準（flatReferenceOverride）は 09-7 の研磨前後比較でのみ指定する。
                float reference;
                if (flatReference)
                {
                    if (flatReferenceOverride != null)
                    {
                        reference = flatReferenceOverride[section];
                    }
                    else
                    {
                        float sum = 0f;
                        int count = 0;
                        if (detail != null)
                        {
                            foreach (float top in detail.FlatTops)
                            {
                                if (float.IsNegativeInfinity(top)) continue;
                                sum += top;
                                count++;
                            }
                        }
                        reference = count > 0 ? sum / count : float.NaN;
                    }
                    if (float.IsNaN(reference)) continue;
                }
                else
                {
                    if (!hasShoulder) continue;
                    reference = shoulder;
                }

                int run = 0, longestRun = 0;
                float height = 0f;
                for (int bin = 2; bin < 2 + grooveBins; bin++)
                {
                    float relief = tops[index + bin] - reference;
                    height = Mathf.Max(height, relief);
                    run = relief >= MinimumRelief ? run + 1 : 0;
                    longestRun = Mathf.Max(longestRun, run);
                }
                maxHeight = Mathf.Max(maxHeight, height);
                float raisedWidth = longestRun * binWidth;
                if (detail != null && !float.IsNegativeInfinity(detail.Top))
                {
                    detail.Height = height;
                    detail.Width = raisedWidth;
                }
                // Count a ridge only if at least half the designed width rises
                // above both shoulders. A stray high particle cannot pass a 3 mm groove.
                if (longestRun * 2 < grooveBins) continue;
                if (detail != null) detail.Raised = true;
                raisedSections++;
                raisedTop = Mathf.Max(raisedTop ?? float.NegativeInfinity, reference + height);
                heightTotal += height;
                widthTotal += raisedWidth;
            }

            float divisor = Mathf.Max(1, raisedSections);
            return new WaxImprintProfile(raisedSections, heightTotal / divisor, maxHeight, widthTotal / divisor, raisedTop, sections);
        }
    }

#if UNITY_EDITOR
    public static class WaxImprintChecks
    {
        [MenuItem("シーリングワックス/検証/過去の検証/B・S・その他/解像度：押印後の凹凸")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.SetWaxKind(WaxKind.Runny);
            var profile = PressAndRelease(fluid);
            if (!profile.Detected) LogSections("凹凸", "粒子判定で終了", profile);
            Require(profile.Detected, $"押印・固化・離型後の断面：{profile.Summary}");
            Debug.Log($"解像度の検証に合格しました。幅3 mmの溝で{profile.Summary}、最大高 {profile.MaxHeight:F2} mm。");
            ReportRenderedRelief(fluid, profile);
        }

        [MenuItem("シーリングワックス/検証/過去の検証/09/09-7 表面の滑らかさ")]
        public static void RunSurfaceSmoothness()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                "09-7 の検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            var particles = PressAndRelease(fluid);
            ReportRenderedRelief(fluid, particles, checkPolish: true);
        }

        [MenuItem("シーリングワックス/検証/過去の検証/09/09-8 ふちの滑らかさ")]
        public static void RunRimSmoothness()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                "09-8 の検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            var particles = PressAndRelease(fluid);
            ReportRenderedRelief(fluid, particles, checkRim: true);
        }

        [MenuItem("シーリングワックス/検証/過去の検証/09/09-9 ふちのうねりの発生段階")]
        public static void RunRimOutlineStages()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                "09-9 の計測には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");

            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            // Reuse the 15 pour setup. The prearranged 09-8 block cannot measure waviness from pouring.
            using (var stage = new WaxMeltingStage(null, lit, fluid))
                WaxThermalChecks.PrepareSpoonPour(fluid, stage, WaxKind.Tenacious);
            const float dt = WaxFluidSimulation.StepSeconds;
            const float raisedHeight = WaxFluidDemo.RaisedStampHeight;
            float tilt = 0f;
            for (int step = 1; step <= Mathf.RoundToInt(4f / dt); step++)
            {
                if (tilt < 75f)
                {
                    tilt = Mathf.Min(75f, 80f * (step * dt));
                    fluid.SetSpoonPose(tilt, 0f);
                }
                fluid.Step(false, raisedHeight, 0f);
            }
            Require(fluid.CapturePouredWax(), "[09-9] トレイに注いだ蝋がありません。");
            // Use the normal handoff to the press. It keeps the poured positions, velocity and heat.
            fluid.Reset();

            const float halfSize = 35f;
            const float cameraY = 50f;
            const int size = 896; // Same pixel pitch as 09-8, with space for the full tray pour.
            var cameraObject = new GameObject("09-9 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                var request = ConfigureImprintCamera(camera, target, halfSize, cameraY);
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "09-9 の検証カメラを URP で描画できません。");
                // Use one density renderer setup across the pour, press, wait and lift.
                // Isolate the outline and height warps from the pressed-surface blur and polish.
                using var density = new WaxDensityFieldRenderer(camera, fluid)
                {
                    Enabled = true,
                    BlurRadius = WaxDensityFieldRenderer.LegacyRimProfileBlurRadius,
                    OutlineSmoothingOverride = 0f,
                    RimHeightSmoothingOverride = 0f,
                    UseMatteRim = false
                };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();
                var directions = RimOutlineDirections();
                var positions = new Vector4[fluid.Capacity];
                var thermal = new Vector4[fluid.Capacity];
                float grooveHalfWidth = fluid.GrooveWidth * 0.5f;
                Debug.Log(MeasureStages());

                string MeasureStages()
                {
                    var log = new StringBuilder("[09-9] 診断のみ（合否なし）。注ぎ・押し出しで生じたうねりと冷却待ち中の増加を比較。");
                    log.AppendLine().Append(FormattableString.Invariant($"輪郭平滑化は注ぎ完了時はオフ、押印直後からヘッド上昇後までオン（強さ {density.OutlineSmoothingStrength:F2}、既定 {WaxDensityFieldRenderer.DefaultOutlineSmoothingStrength:F2}）。"));
                    log.AppendLine().Append(FormattableString.Invariant($"ふち高さの平滑化は注ぎ完了時はオフ、押印直後からヘッド上昇後までオン（強さ {density.RimHeightSmoothingStrength:F2}、既定 {WaxDensityFieldRenderer.DefaultRimHeightSmoothingStrength:F2}）。"));
                    // Azimuth is 0° at +X (spout side) and increases toward +Z. The centered groove
                    // spans |X| < GrooveWidth / 2, so its ends lie at 90° and 270°.
                    log.AppendLine().Append("方位 0°=+X（注ぎ口側）、90°=+Z、溝端=90°/270°。半径・高さ・差分=mm、Δpress=押印直後との差。")
                        .AppendLine().Append(FormattableString.Invariant($"Δ=粒子中心−描画（生値）。固化=粒子数/固化率/平均℃、溝=|x|<{grooveHalfWidth:0.##}mm。"));
                    fluid.ReadThermalSummary(measureHeadContact: true);
                    var (pourRms, _, _, pourRadii, pourHeights) = Capture();
                    log.AppendLine().Append(FormattableString.Invariant(
                        $"注ぎ完了（トレイ） RMS {Mm(pourRms)} 平均 {fluid.Temperature:F1}℃（{fluid.Count}粒子）"));
                    // Save the pour diagnostics now and print them once the press baseline is known.
                    var pourParticles = new StringBuilder();
                    AppendParticleRimDiagnostics(pourParticles, positions, thermal, fluid.Count, pourRadii, grooveHalfWidth, pourComplete: true);

                    void AppendPourDiagnostics(float[] baseline)
                    {
                        AppendRenderedRimDiagnostics(log, pourRadii, baseline);
                        AppendRenderedRimHeightDiagnostics(log, pourHeights);
                        log.Append(pourParticles);
                    }

                    // Like 24, use the normal two-stage descent from PR #90, including the final 2 mm.
                    // 09-8's short, pinned 22 mm/s stroke is specific to its comparison fixture.
                    // The centered, level fixture leaves the user's rim bounds for offset presses untested.
                    const float gap = WaxFluidSimulation.RimPressGap;
                    float height = raisedHeight;
                    fluid.ReadPressStart(0f, 0f);
                    while (height > gap)
                    {
                        float speed = WaxFluidDemo.PressApproachSpeed(height, gap, WaxFluidDemo.DefaultPressSpeed);
                        float candidate = Mathf.MoveTowards(height, gap, speed * dt);
                        height = fluid.Step(true, candidate, 0f);
                        if (height > candidate)
                        {
                            AppendPourDiagnostics(null);
                            return log.AppendLine().Append("所見 未計測（固化蝋でヘッドが止まり、押し切りに未到達）").ToString();
                        }
                    }

                    // Poll the actual solid fractions each solver step. Capture the first observation at
                    // or above each threshold and lift as soon as the usual head-contact rule allows it.
                    // Several thresholds reached in the same step share one capture and label.
                    density.OutlineSmoothingOverride = 1f;
                    density.RimHeightSmoothingOverride = 1f;
                    var thresholds = new[] { 0.25f, 0.50f, 0.75f, fluid.HeadReleaseSolidFraction };
                    int nextThreshold = 0;
                    int waitSteps = 0;
                    double pressRms = double.NaN, peakRms = double.NegativeInfinity;
                    float[] pressRadii = null;
                    (double rms, int size, Vector2[] depth) beforeLift;
                    while (true)
                    {
                        fluid.ReadThermalSummary(measureHeadContact: true);
                        string phase = waitSteps == 0 ? "押印直後・待機開始" : "";
                        while (nextThreshold < thresholds.Length && fluid.SolidFraction >= thresholds[nextThreshold])
                        {
                            phase += (phase.Length == 0 ? "待機 " : "・")
                                + thresholds[nextThreshold++].ToString("0%", CultureInfo.InvariantCulture);
                        }
                        bool release = fluid.CanReleaseHead;
                        if (release) phase += phase.Length == 0 ? "離型直前" : "・離型直前";
                        if (phase.Length > 0)
                        {
                            var frame = Capture();
                            if (waitSteps == 0)
                            {
                                pressRms = frame.rms;
                                pressRadii = frame.radii;
                                AppendPourDiagnostics(pressRadii);
                            }
                            peakRms = Math.Max(peakRms, frame.rms);
                            string contact = fluid.HeadContactSolidFraction?.ToString("0.0%", CultureInfo.InvariantCulture) ?? "NA";
                            log.AppendLine().Append(FormattableString.Invariant($"{phase} {waitSteps * dt:F2}s RMS {Mm(frame.rms)}"))
                                .Append(FormattableString.Invariant($" 平均 {fluid.Temperature:F1}℃ SolidFraction={fluid.SolidFraction:0.0%}"))
                                .Append($" HeadContactSolidFraction={contact}");
                            AppendRenderedRimDiagnostics(log, frame.radii, pressRadii);
                            AppendRenderedRimHeightDiagnostics(log, frame.heights);
                            AppendParticleRimDiagnostics(log, positions, thermal, fluid.Count, frame.radii, grooveHalfWidth);
                            if (release)
                            {
                                beforeLift = (frame.rms, frame.size, frame.depth);
                                // Compare the same particles before the next solver step, with the radial warp fixed.
                                density.RimHeightSmoothingOverride = 0f;
                                var heightOff = Capture(readParticles: false);
                                density.RimHeightSmoothingOverride = 1f;
                                float radiusChange = frame.radii != null && heightOff.radii != null
                                    ? MaxOutlineRadiusChange(heightOff.radii, frame.radii) : float.NaN;
                                double heightChange = MaxRimHeightChange(heightOff.heights, frame.heights);
                                log.AppendLine().Append($"離型直前・同一粒子で比較（高さワープ オン／オフ）"
                                    + $" 輪郭の最大半径差 {Mm(radiusChange)} ふちの最大高さ差 {Mm(heightChange)}");
                                AppendRenderedRimHeightDiagnostics(log, heightOff.heights, "高さワープ オフ ふち高さ");
                                break;
                            }
                        }
                        if (waitSteps >= WaxHeadReleaseChecks.MaximumWaitSteps)
                            return log.AppendLine().Append("所見 未計測（120秒で離型条件に未到達）").ToString();
                        fluid.Step(true, gap, 0f);
                        waitSteps++;
                    }

                    while (height < raisedHeight)
                    {
                        height = Mathf.MoveTowards(height, raisedHeight, WaxFluidDemo.DefaultPressSpeed * dt);
                        fluid.Step(height < raisedHeight, height, 0f, releasing: true);
                    }
                    fluid.ReadThermalSummary(measureHeadContact: true);
                    var raised = Capture();
                    string liftChange = beforeLift.size != raised.size || double.IsNaN(beforeLift.rms) || double.IsNaN(raised.rms)
                        ? "比較不可" : $"{CountSilhouetteChanges(beforeLift.depth, raised.depth)}画素";
                    log.AppendLine().Append($"ヘッド上昇後 RMS {Mm(raised.rms)} 輪郭差 {liftChange}");
                    AppendRenderedRimDiagnostics(log, raised.radii, pressRadii);
                    AppendRenderedRimHeightDiagnostics(log, raised.heights);
                    AppendParticleRimDiagnostics(log, positions, thermal, fluid.Count, raised.radii, grooveHalfWidth);

                    // Use the half-pixel radial sampling step for the descriptive verdict.
                    double resolution = halfSize / beforeLift.size;
                    double growth = peakRms - pressRms;
                    string atPress = double.IsNaN(pressRms) ? "押印直後の輪郭欠測"
                        : pressRms > resolution ? "押印直後にうねりあり（注ぎ＋押し出しの段階）"
                        : "押印直後のうねりは計測刻み以内";
                    string atWait = waitSteps == 0 ? "押し切り時点で離型条件に到達"
                        : double.IsNaN(growth) ? "待機中の増加を比較できず"
                        : growth > resolution ? "冷却待ち中に増加" : "冷却待ち中の増加は計測刻み以内";
                    return log.AppendLine().Append($"所見 {atPress}／{atWait}（待機中の最大増分 {Mm(growth)}）").ToString();
                }

                (double rms, int size, Vector2[] depth, float[] radii, float[] heights) Capture(bool readParticles = true)
                {
                    if (readParticles) fluid.ReadParticleSnapshot(positions, thermal);
                    var depth = ReadImprintDepth(camera, request, density, "09-9", out int depthSize).ToArray();
                    // Keep the groove-end azimuths, as in 09-8's outline check. The Fourier modes
                    // use uniform samples around the whole outline. Any groove-end cut-ins count as silhouette.
                    var radii = OutlineFitsFrame(depth, depthSize)
                        ? ReadOutlineRadii(depth, depthSize, halfSize, directions, innerRadius: 2.5f) : null;
                    return (radii != null ? OutlineLobeRms(radii) : double.NaN, depthSize, depth, radii,
                        ReadRimHeights(depth, depthSize, radii));
                }

                float[] ReadRimHeights(Vector2[] depth, int depthSize, float[] radii)
                {
                    if (radii == null) return null;

                    // Sample the shoulder 0.75 mm inside each measured edge. Its height is less sensitive
                    // to pixel-scale shifts than the steep silhouette slope, and represents the visible rim from the side.
                    const float shoulderInset = 0.75f;
                    float pixelSize = 2f * halfSize / depthSize;
                    Vector2 center = Vector2.one * (0.5f * depthSize - 0.5f);
                    var heights = new float[radii.Length];
                    for (int section = 0; section < heights.Length; section++)
                    {
                        if (radii[section] == 0f)
                        {
                            heights[section] = float.NaN;
                            continue;
                        }
                        Vector2 texel = directions[section] * (radii[section] - shoulderInset) / pixelSize + center;
                        int x = Mathf.FloorToInt(texel.x), z = Mathf.FloorToInt(texel.y);
                        int index = z * depthSize + x;
                        float a = depth[index].x, b = depth[index + 1].x;
                        float c = depth[index + depthSize].x, d = depth[index + depthSize + 1].x;
                        heights[section] = a > 0f && b > 0f && c > 0f && d > 0f
                            ? cameraY - Mathf.Lerp(Mathf.Lerp(a, b, texel.x - x), Mathf.Lerp(c, d, texel.x - x), texel.y - z)
                            : float.NaN;
                    }
                    return heights;
                }

                string Mm(double value) => double.IsNaN(value) ? "NA" : FormattableString.Invariant($"{value:F4}mm");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static void AppendRenderedRimDiagnostics(StringBuilder log, float[] radii, float[] pressRadii)
        {
            log.AppendLine().Append("描画 A0–8=");
            if (radii == null || Array.IndexOf(radii, 0f) >= 0)
            {
                log.Append("NA R[min,max]=NA Δpress[min,max]=NA");
                log.AppendLine().Append("描画 RMS 9+=NA 9–16=NA 17–32=NA 33–128=NA");
                return;
            }

            for (int mode = 0; mode <= 8; mode++)
            {
                double cosine = 0.0, sine = 0.0;
                for (int section = 0; section < radii.Length; section++)
                {
                    double phase = 2.0 * Math.PI * mode * section / radii.Length;
                    cosine += radii[section] * Math.Cos(phase);
                    sine += radii[section] * Math.Sin(phase);
                }
                double amplitude = mode == 0 ? cosine : 2.0 * Math.Sqrt(cosine * cosine + sine * sine);
                if (mode > 0) log.Append('/');
                log.Append((amplitude / radii.Length).ToString("F4", CultureInfo.InvariantCulture));
            }

            int minRadius = 0, maxRadius = 0, minDelta = 0, maxDelta = 0;
            bool hasBaseline = pressRadii != null && Array.IndexOf(pressRadii, 0f) < 0;
            for (int section = 1; section < radii.Length; section++)
            {
                if (radii[section] < radii[minRadius]) minRadius = section;
                if (radii[section] > radii[maxRadius]) maxRadius = section;
                if (!hasBaseline) continue;
                if (Delta(section) < Delta(minDelta)) minDelta = section;
                if (Delta(section) > Delta(maxDelta)) maxDelta = section;
            }
            log.Append(FormattableString.Invariant($" R[min,max]={radii[minRadius]:F4}@{RimAzimuth(minRadius)}/{radii[maxRadius]:F4}@{RimAzimuth(maxRadius)} Δpress[min,max]="));
            log.Append(hasBaseline ? $"{SignedRimRadiusAt(Delta(minDelta), minDelta)}/{SignedRimRadiusAt(Delta(maxDelta), maxDelta)}" : "NA");

            int nyquist = radii.Length / 2;
            double power9To16 = BandPower(9, 16);
            double power17To32 = BandPower(17, 32);
            double power33ToNyquist = BandPower(33, nyquist);
            log.AppendLine().Append(FormattableString.Invariant(
                $"描画 RMS 9+={Rms(power9To16 + power17To32 + power33ToNyquist):F4}mm 9–16={Rms(power9To16):F4}mm 17–32={Rms(power17To32):F4}mm 33–128={Rms(power33ToNyquist):F4}mm"));

            float Delta(int section) => radii[section] - pressRadii[section];
            double Rms(double power) => Math.Sqrt(power) / radii.Length;

            double BandPower(int first, int last)
            {
                double power = 0.0;
                // Only the Nyquist bin has no distinct negative-frequency partner in these bands.
                for (int mode = first; mode <= last; mode++)
                    power += (mode == nyquist ? 1.0 : 2.0) * HarmonicPower(radii, mode, 0.0);
                return power;
            }
        }

        private static void AppendRenderedRimHeightDiagnostics(StringBuilder log, float[] heights, string label = "描画 ふち高さ")
        {
            log.AppendLine().Append(label).Append(" A0–8=");
            int missing = 0;
            if (heights != null)
                foreach (float height in heights)
                    if (float.IsNaN(height)) missing++;
            // A full-circle spectrum needs every azimuth. Keep partial data for the on/off comparison.
            if (heights == null || missing > 0)
            {
                log.Append("NA");
                log.AppendLine().Append(label).Append(" RMS 3–8=NA 9–16=NA 17–32=NA 33–128=NA");
                if (missing > 0) log.Append($" 欠測 {missing}/{heights.Length}方位");
                return;
            }

            double sum = 0.0;
            foreach (float height in heights) sum += height;
            log.Append((sum / heights.Length).ToString("F4", CultureInfo.InvariantCulture));
            for (int mode = 1; mode <= 8; mode++)
            {
                double amplitude = 2.0 * Math.Sqrt(HarmonicPower(heights, mode, 0.0)) / heights.Length;
                log.Append('/').Append(amplitude.ToString("F4", CultureInfo.InvariantCulture));
            }

            int nyquist = heights.Length / 2;
            log.AppendLine().Append(FormattableString.Invariant(
                $"{label} RMS 3–8={BandRms(3, 8):F4}mm 9–16={BandRms(9, 16):F4}mm 17–32={BandRms(17, 32):F4}mm 33–128={BandRms(33, nyquist):F4}mm"));

            double BandRms(int first, int last)
            {
                double power = 0.0;
                // Only the Nyquist bin has no distinct negative-frequency partner in these bands.
                for (int mode = first; mode <= last; mode++)
                    power += (mode == nyquist ? 1.0 : 2.0) * HarmonicPower(heights, mode, 0.0);
                return Math.Sqrt(power) / heights.Length;
            }
        }

        private static double MaxRimHeightChange(float[] reference, float[] heights)
        {
            if (reference == null || heights == null) return double.NaN;
            double maxChange = double.NaN;
            for (int section = 0; section < heights.Length; section++)
            {
                float change = Mathf.Abs(heights[section] - reference[section]);
                if (!float.IsNaN(change) && (double.IsNaN(maxChange) || change > maxChange)) maxChange = change;
            }
            return maxChange;
        }

        private static void AppendParticleRimDiagnostics(StringBuilder log, Vector4[] positions, Vector4[] thermal,
            int count, float[] renderedRadii, float grooveHalfWidth, bool pourComplete = false)
        {
            var radii = new float[RimOutlineSections];
            RimThermalRegion interior = default, middle = default, rim = default;
            RimThermalRegion bottom = default, midHeight = default, top = default;
            RimThermalRegion groove = default, outsideGroove = default;
            // The pour pool is about 3 mm thick. Once pressed, split the 1.8 mm gap in half.
            float bottomHeight = pourComplete ? 1f : WaxFluidSimulation.RimPressGap * 0.5f;
            for (int i = 0; i < count; i++)
            {
                Vector4 state = thermal[i];
                if (state.y < 0.5f) continue;
                Vector4 position = positions[i];
                float radius = Mathf.Sqrt(position.x * position.x + position.z * position.z);
                // Round atan2 to the nearest 09-9 outline direction about world XZ (0,0).
                double turns = Math.Atan2(position.z, position.x) / (2.0 * Math.PI);
                int section = (int)Math.Floor((turns + 1.0) * radii.Length + 0.5) % radii.Length;
                radii[section] = Mathf.Max(radii[section], radius);

                if (radius <= 6f) interior.Add(state);
                else if (radius <= 10f) middle.Add(state);
                else rim.Add(state);

                if (position.y < bottomHeight) bottom.Add(state);
                else if (pourComplete && position.y < 2f) midHeight.Add(state);
                else top.Add(state);

                if (Mathf.Abs(position.x) < grooveHalfWidth) groove.Add(state);
                else outsideGroove.Add(state);
            }

            // The rendered 0.5-density contour sits roughly one particle radius beyond the raw
            // centres (~0.44 mm visual, ~0.355 mm collision). Compare stage changes using raw radii.
            double total = 0.0, deltaTotal = 0.0, deltaPower = 0.0, peakDelta = 0.0;
            int occupied = 0, paired = 0, peakSection = 0;
            for (int section = 0; section < radii.Length; section++)
            {
                if (radii[section] == 0f) continue;
                total += radii[section];
                occupied++;
                if (renderedRadii == null || renderedRadii[section] == 0f) continue;
                double delta = (double)radii[section] - renderedRadii[section];
                deltaTotal += delta;
                deltaPower += delta * delta;
                if (paired == 0 || Math.Abs(delta) > Math.Abs(peakDelta))
                {
                    peakDelta = delta;
                    peakSection = section;
                }
                paired++;
            }

            // Empty sectors have no measured radius. The DFT requires a complete set of samples.
            string mean = occupied == 0 ? "NA" : (total / occupied).ToString("F4", CultureInfo.InvariantCulture);
            double rms = OutlineLobeRms(radii);
            string rmsText = double.IsNaN(rms) ? "NA" : rms.ToString("F4", CultureInfo.InvariantCulture);
            log.AppendLine().Append($"粒子 Rmean={mean} RMS3–8={rmsText} bins={occupied}/{radii.Length} pairs={paired}");
            log.Append(paired == 0 ? " Δmean=NA ΔRMS=NA Δpeak=NA"
                : FormattableString.Invariant($" Δmean={deltaTotal / paired:+0.0000;-0.0000;0.0000} ΔRMS={Math.Sqrt(deltaPower / paired):F4} Δpeak={SignedRimRadiusAt(peakDelta, peakSection)}"));
            log.AppendLine().Append($"固化 r≤6={interior} 6<r≤10={middle} r>10={rim}")
                .AppendLine().Append(pourComplete ? $"固化 y<1={bottom} 1≤y<2={midHeight} y≥2={top}"
                    : $"固化 y<0.9={bottom} y≥0.9={top}")
                .AppendLine().Append($"固化 溝={groove} 溝外={outsideGroove}");
        }

        private static string RimAzimuth(int section) =>
            FormattableString.Invariant($"{section * (360.0 / RimOutlineSections):F1}°");

        private static string SignedRimRadiusAt(double value, int section) =>
            FormattableString.Invariant($"{value:+0.0000;-0.0000;0.0000}@{RimAzimuth(section)}");

        private struct RimThermalRegion
        {
            private int count, solid;
            private double temperature;

            internal void Add(Vector4 state)
            {
                count++;
                if (state.z > 0.5f) solid++;
                temperature += state.x;
            }

            public override string ToString() => count == 0 ? "0/NA/NA"
                : FormattableString.Invariant($"{count}/{solid / (double)count:0.0%}/{temperature / count:F1}");
        }

        private static WaxImprintProfile PressAndRelease(WaxFluidSimulation fluid)
        {
            fluid.ResetTrappedAirTrial(false);
            Require(!WaxImprintProfile.Read(fluid, 0f, 0f).Detected, "押す前の平らな蝋を凸部として検出しました。");

            const float pressedHeight = WaxFluidDemo.AirTrialEndHeight;
            const float travelPerStep = WaxFluidDemo.AirTrialPressSpeed * WaxFluidSimulation.StepSeconds;
            float height = WaxFluidDemo.AirTrialStartHeight;
            while (height > pressedHeight)
            {
                height = Mathf.MoveTowards(height, pressedHeight, travelPerStep);
                fluid.Step(true, height, 0f);
            }
            // Match the 05-3 cooling limit and readback cadence.
            for (int interval = 0; interval < WaxHeadReleaseChecks.MaximumWaitSteps / 60 && !fluid.CanReleaseHead; interval++)
            {
                for (int step = 0; step < 60; step++) fluid.Step(true, pressedHeight, 0f);
                fluid.ReadThermalSummary();
            }
            Require(fluid.CanReleaseHead, "押印した蝋が120秒以内に固まりません。");

            const float raisedHeight = WaxFluidDemo.RaisedStampHeight;
            while (height < raisedHeight)
            {
                height = Mathf.MoveTowards(height, raisedHeight, travelPerStep);
                fluid.Step(height < raisedHeight, height, 0f, releasing: true);
            }

            Require(fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m
                && fluid.ReadColorTotals() == WaxParticleColor.BatchColorUnits,
                "押印・離型で質量または色の総量が変わりました。");
            return WaxImprintProfile.Read(fluid, 0f, 0f, captureSections: true);
        }

        private static void LogSections(string tag, string method, WaxImprintProfile particles, WaxImprintProfile depth = default)
        {
            var log = new StringBuilder($"[{tag} 診断] {method}（mm、左→右 Y@(X,Z)#有効数、肩=左/右/基準、"
                + "平坦=4≤|X|≤7 の区画最高点平均、Δ=深度−粒子、NA=欠測）");
            for (int i = 0; i < WaxImprintProfile.SectionCount; i++)
            {
                float z = WaxImprintProfile.FirstZ + i * WaxImprintProfile.StripWidth;
                var p = particles.Sections[i];
                log.AppendLine().Append($"帯{i + 1} Z=[{Mm(z)},{Mm(z + WaxImprintProfile.StripWidth)}) 粒子 ");
                AppendSection(p);
                if (depth.Sections == null) continue;
                var d = depth.Sections[i];
                log.Append(" | 深度 ");
                AppendSection(d);
                log.Append($" | Δ頂/肩/高={Mm(d.Top - p.Top)}/{Mm(d.Shoulder - p.Shoulder)}/{Mm(d.Height - p.Height)}");
            }
            Debug.Log(log.ToString());

            void AppendSection(WaxImprintProfile.Section section)
            {
                int occupied = 0, samples = 0;
                foreach (var peak in section.Peaks)
                {
                    if (peak.count == 0)
                    {
                        log.Append("NA#0 ");
                        continue;
                    }
                    log.Append($"{Mm(peak.y)}@({Mm(peak.x)},{Mm(peak.z)})#{peak.count} ");
                    occupied++;
                    samples += peak.count;
                }

                var left = section.Peaks[0];
                var right = section.Peaks[^1];
                float outerLeft = left.count > 0 ? left.y : float.NaN;
                float outerRight = right.count > 0 ? right.y : float.NaN;
                float outer = left.count > 0 && right.count > 0 ? Mathf.Max(outerLeft, outerRight) : float.NaN;
                float sum = 0f;
                int count = 0;
                foreach (float top in section.FlatTops)
                {
                    if (float.IsNegativeInfinity(top)) continue;
                    sum += top;
                    count++;
                }
                float flat = count > 0 ? sum / count : float.NaN;
                log.Append($"有効={occupied}/{section.Peaks.Length}区画({samples}点) 頂={Mm(section.Top)}")
                    .Append($" 現行肩={Mm(section.Left)}/{Mm(section.Right)}/{Mm(section.Shoulder)}")
                    .Append($" 高={Mm(section.Height)} 連続幅={Mm(section.Width)} 検出={section.Raised}")
                    .Append($" 外側肩={Mm(outerLeft)}/{Mm(outerRight)}/{Mm(outer)} 頂−外側={Mm(section.Top - outer)}")
                    .Append($" 平坦={Mm(flat)}({count}/{section.FlatTops.Length}) 頂−平坦={Mm(section.Top - flat)}");
            }

            string Mm(float value) => float.IsNaN(value) || float.IsInfinity(value)
                ? "NA" : value.ToString("F4", CultureInfo.InvariantCulture);
        }

        private static void ReportRenderedRelief(WaxFluidSimulation fluid, WaxImprintProfile particles,
            bool checkPolish = false, bool checkRim = false)
        {
            // Keep the same pixel pitch, with more room for the full rim of an elongated seal.
            int size = checkRim ? 640 : 512;
            float halfSize = checkRim ? 25f : 20f;
            const float cameraY = 50f;
            var cameraObject = new GameObject("押印後の凹凸 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                var request = ConfigureImprintCamera(camera, target, halfSize, cameraY);
                if (checkRim)
                {
                    Require(RenderPipeline.SupportsRenderRequest(camera, request), "09-8 の検証カメラを URP で描画できません。");
                    ComparePressedRim(camera, request, fluid, halfSize, cameraY, particles);
                    return;
                }
                if (checkPolish)
                {
                    Require(RenderPipeline.SupportsRenderRequest(camera, request), "09-7 の検証カメラを URP で描画できません。");
                    ComparePressedSurface(camera, request, fluid, halfSize, cameraY, particles);
                    return;
                }
                if (!SystemInfo.supportsAsyncGPUReadback || !RenderPipeline.SupportsRenderRequest(camera, request))
                {
                    Debug.LogWarning("描画深度の計測には URP の検証カメラ描画と GPU 読み戻しが必要です。");
                    return;
                }

                using (var surface = new WaxFluidSurfaceRenderer(camera, fluid) { Enabled = true })
                {
                    if (surface.Error != null) Debug.LogWarning(surface.Error);
                    else
                    {
                        surface.EnableDepthCapture();
                        foreach (float strength in new[] { 0f, WaxFluidSurfaceRenderer.DefaultAnisotropyStrength })
                        {
                            surface.AnisotropyStrength = strength;
                            RenderPipeline.SubmitRenderRequest(camera, request);
                            ReportDepth(surface.CapturedDepth, $"異方性 {strength:F2}");
                        }
                    }
                }

                using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                if (density.Error != null)
                {
                    Debug.LogWarning(density.Error);
                    return;
                }
                density.EnableDepthCapture();
                density.UseEdgePreservingBlur = false;
                foreach (var (strength, radius) in new[]
                {
                    (0f, WaxDensityFieldRenderer.LegacyRimProfileBlurRadius),
                    (0.5f, WaxDensityFieldRenderer.LegacyRimProfileBlurRadius),
                    (0.75f, WaxDensityFieldRenderer.LegacyRimProfileBlurRadius),
                    (WaxDensityFieldRenderer.DefaultBlurStrength, WaxDensityFieldRenderer.LegacyRimProfileBlurRadius),
                    (WaxDensityFieldRenderer.DefaultBlurStrength, WaxDensityFieldRenderer.MaxBlurRadius)
                })
                {
                    ReportDensityDepth(strength, radius, "等方ぼかし");
                }

                // Compare range weighting on the same taps, at the same blur strength and radius.
                density.UseEdgePreservingBlur = true;
                density.UseRimRounding = false;
                foreach (float edgeStrength in new[] { 0f, WaxDensityFieldRenderer.DefaultEdgePreservationStrength })
                {
                    density.EdgePreservationStrength = edgeStrength;
                    string method = edgeStrength > 0f ? $"エッジ保持オン {edgeStrength:F2}" : "エッジ保持オフ（範囲重みなし）";
                    ReportDensityDepth(WaxDensityFieldRenderer.DefaultBlurStrength, WaxDensityFieldRenderer.DefaultBlurRadius, method);
                }

                density.UseRimRounding = true;
                density.EdgePreservationStrength = WaxDensityFieldRenderer.DefaultEdgePreservationStrength;
                ReportDensityDepth(WaxDensityFieldRenderer.DefaultBlurStrength, WaxDensityFieldRenderer.DefaultBlurRadius,
                    $"ふち平滑化オン／幅 {density.RimWidth:F2} mm／強さ {density.RimStrength:F2}");

                void ReportDensityDepth(float strength, float radius, string method)
                {
                    density.BlurStrength = strength;
                    density.BlurRadius = radius;
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    ReportDepth(density.CapturedDepth, $"レイマーチ {method}／ぼかし強さ {strength:F2}／半径 {radius:F3} mm");
                }

                // Measure each rendered surface with the same section rules as the particle check.
                void ReportDepth(RenderTexture depth, string method)
                {
                    if (depth == null)
                    {
                        Debug.LogWarning($"描画後の表面深度が見つかりません（{method}）。");
                        return;
                    }
                    var readback = AsyncGPUReadback.Request(depth);
                    readback.WaitForCompletion();
                    if (readback.hasError)
                    {
                        Debug.LogWarning($"描画後の表面深度を読み取れません（{method}）。");
                        return;
                    }
                    WaxImprintProfile profile;
                    if (depth.graphicsFormat == UnityEngine.Experimental.Rendering.GraphicsFormat.R32G32B32A32_SFloat)
                    {
                        var rgba = readback.GetData<Vector4>();
                        var converted = new NativeArray<Vector2>(rgba.Length, Allocator.Temp);
                        for (int i = 0; i < rgba.Length; i++) converted[i] = new Vector2(rgba[i].x, 0f);
                        profile = WaxImprintProfile.ReadSurface(converted, depth.width, depth.height,
                            halfSize, cameraY, fluid.GrooveWidth);
                        converted.Dispose();
                    }
                    else
                    {
                        profile = WaxImprintProfile.ReadSurface(readback.GetData<Vector2>(), depth.width, depth.height,
                            halfSize, cameraY, fluid.GrooveWidth);
                    }
                    LogSections("凹凸", method, particles, profile);
                    Debug.Log($"描画後の幅3 mm溝（{method}）：{profile.Summary}、最大高 {profile.MaxHeight:F2} mm。");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        internal static UniversalRenderPipeline.SingleCameraRequest ConfigureImprintCamera(
            Camera camera, RenderTexture target, float halfSize, float cameraY)
        {
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = halfSize;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            camera.cullingMask = 0;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.transform.SetPositionAndRotation(Vector3.up * cameraY, Quaternion.Euler(90f, 0f, 0f));
            camera.targetTexture = target;
            camera.GetUniversalAdditionalCameraData();
            return new UniversalRenderPipeline.SingleCameraRequest { destination = target };
        }

        private static void ComparePressedSurface(Camera camera, UniversalRenderPipeline.SingleCameraRequest request,
            WaxFluidSimulation fluid, float halfSize, float cameraY, WaxImprintProfile particles)
        {
            const float headHeight = WaxFluidDemo.AirTrialEndHeight;
            const float shoulderHeightLimit = 0.40f;
            using var density = new WaxDensityFieldRenderer(camera, fluid)
            {
                Enabled = true,
                BlurRadius = WaxDensityFieldRenderer.LegacyRimProfileBlurRadius,
                UsePressedRimPolish = false
            };
            Require(density.Error == null, density.Error);
            density.EnableDepthCapture();
            density.SetPressedSurface(headHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
            var before = Capture(0f);
            float[] fixedReference = before.profile.FlatReferenceValues();
            var after = Capture(WaxDensityFieldRenderer.DefaultPressedSurfacePolish, fixedReference);
            int size = density.CapturedDepth.height;
            float pixelSize = 2f * halfSize / size;
            int silhouetteChanges = 0, shoulderPixels = 0, rimSections = 0;
            int offPlaneBefore = 0, offPlaneAfter = 0;
            double sumBefore = 0, squaresBefore = 0, sumAfter = 0, squaresAfter = 0;
            float maxDeviationBefore = 0f, maxDeviationAfter = 0f;
            float rimBefore = 0f, rimAfter = 0f, maxRimChange = 0f;

            for (int z = 0; z < size; z++)
            {
                int row = z * size;
                float worldZ = (z + 0.5f - size * 0.5f) * pixelSize;
                int left = size, right = -1;
                for (int x = 0; x < size; x++)
                {
                    float oldDepth = before.depth[row + x].x;
                    float newDepth = after.depth[row + x].x;
                    if ((oldDepth > 0f) != (newDepth > 0f)) silhouetteChanges++;
                    if (oldDepth <= 0f) continue;
                    left = Mathf.Min(left, x);
                    right = x;
                    float absX = Mathf.Abs((x + 0.5f - size * 0.5f) * pixelSize);
                    if (Mathf.Abs(worldZ) > 5f || absX < 4f || absX > 7f || newDepth <= 0f) continue;
                    float oldY = cameraY - oldDepth - headHeight;
                    float newY = cameraY - newDepth - headHeight;
                    // Include pronounced height excursions in the diagnostics while
                    // keeping the existing RMS acceptance sample.
                    float oldDeviation = Mathf.Abs(oldY), newDeviation = Mathf.Abs(newY);
                    maxDeviationBefore = Mathf.Max(maxDeviationBefore, oldDeviation);
                    maxDeviationAfter = Mathf.Max(maxDeviationAfter, newDeviation);
                    if (newDeviation > shoulderHeightLimit) offPlaneAfter++;
                    if (oldDeviation > shoulderHeightLimit)
                    {
                        offPlaneBefore++;
                        continue;
                    }

                    sumBefore += oldY;
                    squaresBefore += oldY * oldY;
                    sumAfter += newY;
                    squaresAfter += newY * newY;
                    shoulderPixels++;
                }

                if (Mathf.Abs(worldZ) > 5f) continue;
                int outer = Mathf.RoundToInt(0.18f / pixelSize);
                int inner = Mathf.RoundToInt(1.1f / pixelSize);
                if (right - left <= 2 * inner) continue;
                MeasureRim(row + left, 1);
                MeasureRim(row + right, -1);

                void MeasureRim(int edge, int inward)
                {
                    int outerIndex = edge + inward * outer;
                    int innerIndex = edge + inward * inner;
                    float oldOuter = before.depth[outerIndex].x, oldInner = before.depth[innerIndex].x;
                    float newOuter = after.depth[outerIndex].x, newInner = after.depth[innerIndex].x;
                    if (Mathf.Min(oldOuter, oldInner) <= 0f || Mathf.Min(newOuter, newInner) <= 0f) return;
                    rimBefore += Mathf.Abs(oldOuter - oldInner);
                    rimAfter += Mathf.Abs(newOuter - newInner);
                    float change = Mathf.Max(Mathf.Abs(newOuter - oldOuter), Mathf.Abs(newInner - oldInner));
                    maxRimChange = Mathf.Max(maxRimChange, change);
                    rimSections++;
                }
            }

            Require(shoulderPixels > 100 && rimSections > 10, "09-7 の平面またはふちの測定範囲に十分な蝋がありません。");
            double oldRms = Rms(sumBefore, squaresBefore);
            double newRms = Rms(sumAfter, squaresAfter);
            Debug.Log($"[09-7 診断] 肩の基準面からの最大偏差 {maxDeviationBefore:F3} → {maxDeviationAfter:F3} mm、"
                + $"偏差 {shoulderHeightLimit:F2} mm 超 {offPlaneBefore} → {offPlaneAfter} 画素"
                + "（両方の描画に蝋がある位置、4≤|X|≤7 mm、|Z|≤5 mm）。");
            Debug.Log($"[09-7] 平面の高さ RMS {oldRms:F4} → {newRms:F4} mm（{shoulderPixels}画素）／"
                + $"溝の平均高 {before.profile.MeanHeight:F3} → {after.profile.MeanHeight:F3} mm、"
                + $"最大高 {before.profile.MaxHeight:F3} → {after.profile.MaxHeight:F3} mm、幅 "
                + $"{before.profile.MeanWidth:F3} → {after.profile.MeanWidth:F3} mm、断面 "
                + $"{before.profile.RaisedSections} → {after.profile.RaisedSections}／"
                + $"ふちの平均高低差 {rimBefore / rimSections:F3} → {rimAfter / rimSections:F3} mm、"
                + $"ふちの最大変化 {maxRimChange:F3} mm、輪郭の変化 {silhouetteChanges}画素。");
            Require(newRms <= Math.Max(0.012, oldRms * 0.60), "09-7 平面の高さのばらつきが十分に下がっていません。");
            Require(before.profile.Detected,
                $"09-7 研磨前の溝の検出が {before.profile.RaisedSections} 断面で、必要な 3 断面に届きませんでした。");
            Require(after.profile.RaisedSections == before.profile.RaisedSections
                && Mathf.Abs(after.profile.MeanHeight - before.profile.MeanHeight) <= 0.05f
                && Mathf.Abs(after.profile.MaxHeight - before.profile.MaxHeight) <= 0.05f
                && Mathf.Abs(after.profile.MeanWidth - before.profile.MeanWidth) <= 0.05f,
                "09-7 平滑化で溝の読み取り結果が変わりました。");
            Require(silhouetteChanges == 0 && maxRimChange <= 0.03f, "09-7 平滑化でふちの高さまたは輪郭が変わりました。");

            double Rms(double sum, double squares)
            {
                double mean = sum / shoulderPixels;
                return Math.Sqrt(Math.Max(0, squares / shoulderPixels - mean * mean));
            }

            (WaxImprintProfile profile, Vector2[] depth) Capture(float polish, float[] referenceOverride = null)
            {
                density.PressedSurfacePolish = polish;
                RenderPipeline.SubmitRenderRequest(camera, request);
                var depth = density.CapturedDepth;
                Require(depth != null && depth.width == depth.height, "09-7 の正方形の描画深度が見つかりません。");
                var readback = AsyncGPUReadback.Request(depth);
                readback.WaitForCompletion();
                Require(!readback.hasError, "09-7 の描画深度を読み取れません。");
                NativeArray<Vector2> pixels = readback.GetData<Vector2>();
                var ownProfile = WaxImprintProfile.ReadSurface(pixels, depth.width, depth.height, halfSize, cameraY, fluid.GrooveWidth,
                    flatReference: true);
                LogSections("09-7", $"面研磨 {polish:F2}", particles, ownProfile);
                var profile = referenceOverride != null
                    ? WaxImprintProfile.ReadSurface(pixels, depth.width, depth.height, halfSize, cameraY, fluid.GrooveWidth,
                        flatReference: true, flatReferenceOverride: referenceOverride)
                    : ownProfile;
                return (profile, pixels.ToArray());
            }
        }

        private static void ComparePressedRim(Camera camera, UniversalRenderPipeline.SingleCameraRequest request,
            WaxFluidSimulation fluid, float halfSize, float cameraY, WaxImprintProfile particles)
        {
            const int sections = RimOutlineSections;
            const int minimumSamples = 100;
            const double minimumSampleRatio = 0.95;
            const float reliefTolerance = 0.05f; // Same mean, peak and width tolerances as 09-7.
            // R-1 through R-5 are provisional (仮) pending PC measurements.
            const double lobeRatio = 0.5;
            const double outlineLobeLimit = 0.12;
            const double meanRadiusTolerance = 0.25;
            const float maxRadiusTolerance = 1f;
            const double mode2Ratio = 1.1;
            const double mode2Epsilon = 0.01;
            const float rimHeightTolerance = 0.05f;
            const double heightLobeLimit = 0.10;
            const int firstRimTrack = 2, lastRimTrack = 4;
            var insets = new[] { 0.18f, 0.40f, 0.75f, 1.10f, 1.45f, 1.80f, 2.15f, 2.50f };
            const float originalRadius = WaxDensityFieldRenderer.LegacyRimProfileBlurRadius;
            // A–D and the R-4/R-5 budgets compare the original rim treatment in every capture.
            using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, RimHeightSmoothingOverride = 0f };
            float defaultRadius = density.BlurRadius;
            if (density.Error != null) throw new InvalidOperationException(density.Error);
            density.EnableDepthCapture();
            density.SetPressedSurface(WaxFluidDemo.AirTrialEndHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
            bool polishSwitchesCorrect = true;
            var before = Capture("A", originalRadius, false);
            var widerOnly = Capture("B", defaultRadius, false);
            var originalPolished = Capture("C", originalRadius, true);
            var after = Capture("D", defaultRadius, true);
            int size = density.CapturedDepth.height;
            float pixelSize = 2f * halfSize / size;
            var directions = RimOutlineDirections();

            var radiiA = OutlineRadii(before.depth);
            var radiiB = OutlineRadii(widerOnly.depth);
            var radiiC = OutlineRadii(originalPolished.depth);
            var radiiD = OutlineRadii(after.depth);
            // Follow each capture's edge so radial motion and height change are measured separately.
            var reference = RimHeights(before.depth, radiiA);
            var legacy = Report(before, reference, originalRadius, false);
            var wide = Report(widerOnly, RimHeights(widerOnly.depth, radiiB), defaultRadius, false);
            var legacyPolished = Report(originalPolished, RimHeights(originalPolished.depth, radiiC), originalRadius, true);
            var current = Report(after, RimHeights(after.depth, radiiD), defaultRadius, true);
            double outlineA = OutlineLobeRms(radiiA), outlineB = OutlineLobeRms(radiiB);
            double outlineC = OutlineLobeRms(radiiC), outlineD = OutlineLobeRms(radiiD);
            double meanA = OutlineMeanRadius(radiiA), meanB = OutlineMeanRadius(radiiB);
            double meanC = OutlineMeanRadius(radiiC), meanD = OutlineMeanRadius(radiiD);
            double mode2A = OutlineMode2Amplitude(radiiA), mode2B = OutlineMode2Amplitude(radiiB);
            double mode2C = OutlineMode2Amplitude(radiiC), mode2D = OutlineMode2Amplitude(radiiD);
            double meanRadiusChange = Math.Abs(meanD - meanA);
            float maxRadiusChange = MaxOutlineRadiusChange(radiiA, radiiD);
            double heightA = HeightLobeRms(legacy.heights), heightB = HeightLobeRms(wide.heights);
            double heightC = HeightLobeRms(legacyPolished.heights), heightD = HeightLobeRms(current.heights);

            bool passesR1 = outlineD <= lobeRatio * outlineA && outlineD <= outlineLobeLimit;
            bool passesR2 = meanRadiusChange <= meanRadiusTolerance && maxRadiusChange <= maxRadiusTolerance;
            bool passesR3 = mode2D <= mode2Ratio * mode2A + mode2Epsilon;
            bool passesR4 = legacyPolished.heightChange <= rimHeightTolerance && current.heightChange <= rimHeightTolerance;
            bool passesR5 = heightD <= lobeRatio * heightA && heightD <= heightLobeLimit;
            // As the edge moves, some insets enter or leave the valid region near the groove ends.
            bool samplesC = legacyPolished.samples >= minimumSamples && legacyPolished.samples >= minimumSampleRatio * legacy.samples;
            bool samplesD = current.samples >= minimumSamples && current.samples >= minimumSampleRatio * legacy.samples;
            bool grooveC = PreservesGroove(originalPolished.profile), grooveD = PreservesGroove(after.profile);

            Debug.Log($"[09-8] 合格基準（R-1〜R-5 は仮）：D の輪郭うねり RMS は A の {lobeRatio:P0} 以下かつ {outlineLobeLimit:F2} mm 以下、"
                + $"A→D の平均半径差は {meanRadiusTolerance:F2} mm 以下、最大半径差は {maxRadiusTolerance:F2} mm 以下、"
                + $"D の楕円成分は A の {mode2Ratio:F1} 倍＋{mode2Epsilon:F2} mm 以下、"
                + $"C/D のふちの最大高さ変化は {rimHeightTolerance:F2} mm 以下、"
                + $"D のふち高うねり RMS は A の {lobeRatio:P0} 以下かつ {heightLobeLimit:F2} mm 以下。"
                + $" 溝の平均高・最大高・平均幅の差は各 {reliefTolerance:F2} mm 以下で断面数を維持。"
                + $" 測定点は各 {minimumSamples} 点以上で C/D は A の {minimumSampleRatio:P0} 以上。"
                + $" 輪郭平滑化の強さ {density.OutlineSmoothingStrength:F2}（既定 {WaxDensityFieldRenderer.DefaultOutlineSmoothingStrength:F2}）。"
                + " ふち高さの平滑化は A–D 共通でオフ。");
            Debug.Log($"[09-8 診断] R-1 (仮) {Result(passesR1)} 輪郭半径のうねり RMS（3〜8 周期、mm）"
                + $" A={outlineA:F4} B={outlineB:F4} C={outlineC:F4} D={outlineD:F4} D上限={Math.Min(lobeRatio * outlineA, outlineLobeLimit):F4}\n"
                + $"R-2 (仮) {Result(passesR2)} 平均半径（mm） A={meanA:F4} B={meanB:F4} C={meanC:F4} D={meanD:F4}"
                + $" A→D 平均差={meanRadiusChange:F4}/{meanRadiusTolerance:F2} 最大差={maxRadiusChange:F4}/{maxRadiusTolerance:F2}\n"
                + $"R-3 (仮) {Result(passesR3)} 楕円成分（2 周期、mm） A={mode2A:F4} B={mode2B:F4} C={mode2C:F4} D={mode2D:F4}"
                + $" D上限={mode2Ratio * mode2A + mode2Epsilon:F4}\n"
                + $"R-4 (仮) {Result(passesR4)} ふちの最大高さ変化（mm） C={legacyPolished.heightChange:F4} D={current.heightChange:F4}"
                + $" 上限={rimHeightTolerance:F2}\n"
                + $"R-5 (仮) {Result(passesR5)} ふち高のうねり RMS（3〜8 周期、mm）"
                + $" A={heightA:F4} B={heightB:F4} C={heightC:F4} D={heightD:F4} D上限={Math.Min(lobeRatio * heightA, heightLobeLimit):F4}");
            // The warp moves the sampling tracks, mixing short-wave residual changes with edge motion.
            // Keep the detrended RMS for comparison and use R-5 for the height waviness gate.
            Debug.Log($"[09-8 診断] 短波長 RMS(mm) A={Full(legacy.rms)} B={Full(wide.rms)} C={Full(legacyPolished.rms)} D={Full(current.rms)}"
                + $" C/A={Ratio(legacyPolished.rms)} D/A={Ratio(current.rms)}\n"
                + $"点数 A={legacy.samples} B={wide.samples} C={legacyPolished.samples} D={current.samples} C/D判定={samplesC}/{samplesD}\n"
                + $"A溝検出={before.profile.Detected} C/D溝維持={grooveC}/{grooveD}\n"
                + "Aからの欠測差（+欠測増/-欠測減、方位0〜255@内側mm）"
                + $" B {MissingChanges(wide.heights, wide.rmsValid)}"
                + $" C {MissingChanges(legacyPolished.heights, legacyPolished.rmsValid)}"
                + $" D {MissingChanges(current.heights, current.rmsValid)}");
            Require(Mathf.Abs(defaultRadius - 1.5f) < 1e-6f, "[09-8] ぼかし半径の既定値は 1.500 mm です。");
            Require(Mathf.Abs(fluid.GrooveWidth - 3f) < 1e-6f, "[09-8] 検証には幅 3.00 mm の溝が必要です。");
            Require(polishSwitchesCorrect, "[09-8] 押印ふち平滑化のオン／オフを切り替えられません。");
            Require(OutlineFitsFrame(before.depth, size) && OutlineFitsFrame(widerOnly.depth, size)
                && OutlineFitsFrame(originalPolished.depth, size) && OutlineFitsFrame(after.depth, size),
                "[09-8] 検証カメラにふちの全周が収まっていません。");
            Require(legacy.samples >= minimumSamples && wide.samples >= minimumSamples && samplesC && samplesD,
                $"[09-8] ふちの高さ測定点が不足しています（各 {minimumSamples} 点以上、C/D は A の {minimumSampleRatio:P0} 以上）。");
            Require(grooveC && grooveD,
                $"[09-8] ふちの平滑化で溝の高さ、幅、または検出断面数が変わりました（許容 {reliefTolerance:F2} mm）。");
            Require(passesR1, "[09-8] R-1 輪郭半径のうねり RMS が仮の基準を満たしませんでした。");
            Require(passesR2, "[09-8] R-2 平均半径差または最大半径差が仮の基準を満たしませんでした。");
            Require(passesR3, "[09-8] R-3 輪郭の楕円成分が仮の基準を満たしませんでした。");
            Require(passesR4, "[09-8] R-4 ふちの最大高さ変化が仮の基準を満たしませんでした。");
            Require(passesR5, "[09-8] R-5 ふち高のうねり RMS が仮の基準を満たしませんでした。");
            Debug.Log("[09-8] PASS R-1〜R-5、溝の凹凸、測定点数。");

            string Full(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
            string Ratio(double rms) => legacy.rms > 0.0 ? Full(rms / legacy.rms) : "NA";
            string Result(bool passes) => passes ? "PASS" : "FAIL";

            // A missing height can also invalidate neighboring residuals. Equal sample
            // counts do not imply that the same angular positions were measured.
            string MissingChanges(float[,] heights, bool[,] rmsValid)
            {
                var heightChanges = new List<string>();
                var rmsChanges = new List<string>();
                for (int section = 0; section < sections; section++)
                for (int track = 0; track < insets.Length; track++)
                {
                    bool missing = float.IsNaN(heights[section, track]);
                    if (missing != float.IsNaN(reference[section, track]))
                        heightChanges.Add(Position(missing));
                    if (rmsValid[section, track] != legacy.rmsValid[section, track])
                        rmsChanges.Add(Position(!rmsValid[section, track]));

                    string Position(bool lost) => (lost ? "+" : "-") + section + "@"
                        + insets[track].ToString("F2", CultureInfo.InvariantCulture);
                }
                return $"高さ={heightChanges.Count}[{string.Join(",", heightChanges)}]"
                    + $" RMS={rmsChanges.Count}[{string.Join(",", rmsChanges)}]";
            }

            bool PreservesGroove(WaxImprintProfile profile) => before.profile.Detected
                && profile.RaisedSections == before.profile.RaisedSections
                && Mathf.Abs(profile.MeanHeight - before.profile.MeanHeight) <= reliefTolerance
                && Mathf.Abs(profile.MaxHeight - before.profile.MaxHeight) <= reliefTolerance
                && Mathf.Abs(profile.MeanWidth - before.profile.MeanWidth) <= reliefTolerance;

            Vector2 ToTexel(Vector2 world) => world / pixelSize + Vector2.one * (0.5f * size - 0.5f);

            float[] OutlineRadii(Vector2[] depth) => ReadOutlineRadii(depth, size, halfSize, directions, insets[^1]);

            float[,] RimHeights(Vector2[] depth, float[] radii)
            {
                var heights = new float[sections, insets.Length];
                for (int section = 0; section < sections; section++)
                for (int track = 0; track < insets.Length; track++)
                {
                    Vector2 direction = directions[section];
                    Vector2 edge = direction * radii[section];
                    // The two groove ends interrupt the rim. Skip the full stack of tracks there.
                    float grooveInset = Mathf.Abs(edge.x) - insets[^1] * Mathf.Abs(direction.x) - 0.5f * fluid.GrooveWidth;
                    heights[section, track] = grooveInset > 2.25f
                        ? ReadHeight(ToTexel(edge - direction * insets[track]), depth)
                        : float.NaN;
                }
                return heights;
            }

            float ReadHeight(Vector2 texel, Vector2[] depth)
            {
                int x = Mathf.FloorToInt(texel.x), z = Mathf.FloorToInt(texel.y);
                int index = z * size + x;
                float a = depth[index].x, b = depth[index + 1].x;
                float c = depth[index + size].x, d = depth[index + size + 1].x;
                if (Mathf.Min(Mathf.Min(a, b), Mathf.Min(c, d)) <= 0f) return float.NaN;
                return cameraY - Mathf.Lerp(Mathf.Lerp(a, b, texel.x - x), Mathf.Lerp(c, d, texel.x - x), texel.y - z);
            }

            double HeightLobeRms(float[,] heights)
            {
                var samples = new float[sections];
                double squares = 0.0;
                for (int track = firstRimTrack; track <= lastRimTrack; track++)
                {
                    double sum = 0.0;
                    int valid = 0;
                    for (int section = 0; section < sections; section++)
                    {
                        float height = heights[section, track];
                        samples[section] = height;
                        if (float.IsNaN(height)) continue;
                        sum += height;
                        valid++;
                    }
                    if (valid == 0) return double.NaN;
                    // Approximate a full-circle DFT across the gaps at the groove ends.
                    // Subtract the valid mean and scale the valid sums by sections / valid.
                    double rms = LobeRms(samples, sum / valid, valid);
                    squares += rms * rms;
                }
                return Math.Sqrt(squares / (lastRimTrack - firstRimTrack + 1));
            }

            (double rms, int samples, float heightChange, float[,] heights, bool[,] rmsValid) Report(
                (WaxImprintProfile profile, Vector2[] depth) frame, float[,] heights, float radius, bool polish)
            {
                var rmsValid = new bool[sections, insets.Length];
                double squares = 0;
                int samples = 0;
                float maxHeightChange = float.NaN;
                int silhouetteChanges = CountSilhouetteChanges(before.depth, frame.depth);

                for (int section = 0; section < sections; section++)
                for (int track = 0; track < insets.Length; track++)
                {
                    float height = heights[section, track];
                    float change = Mathf.Abs(height - reference[section, track]);
                    if (!float.IsNaN(change) && (float.IsNaN(maxHeightChange) || change > maxHeightChange))
                        maxHeightChange = change;
                    // Detrend the rounded flank (0.75 to 1.45 mm inward) along the rim.
                    // The symmetric neighbors remove slow changes of the local height.
                    if (track < firstRimTrack || track > lastRimTrack) continue;
                    float inner = At(-2) + At(2), outer = At(-4) + At(4);
                    float residual = height - (4f * inner + outer) / 10f;
                    if (float.IsNaN(residual)) continue;
                    rmsValid[section, track] = true;
                    squares += residual * residual;
                    samples++;

                    float At(int shift) => heights[(section + shift + sections) % sections, track];
                }
                double rms = samples > 0 ? Math.Sqrt(squares / samples) : double.NaN;
                Debug.Log($"[09-8] 半径 {radius:F3} mm／押印ふち平滑化 {(polish ? "オン" : "オフ")}："
                    + $"ふちの高さ RMS {rms:F4} mm（{samples} 点）／溝の平均高 {frame.profile.MeanHeight:F3} mm、"
                    + $"最大高 {frame.profile.MaxHeight:F3} mm、平均幅 {frame.profile.MeanWidth:F3} mm、"
                    + $"断面 {frame.profile.RaisedSections}／旧設定からふちの最大高さ変化 {maxHeightChange:F3} mm、"
                    + $"輪郭の変化 {silhouetteChanges} 画素。");
                return (rms, samples, maxHeightChange, heights, rmsValid);
            }

            (WaxImprintProfile profile, Vector2[] depth) Capture(string label, float radius, bool polish)
            {
                density.BlurRadius = radius;
                density.UsePressedRimPolish = polish;
                polishSwitchesCorrect &= density.PressedRimPolishActive == polish;
                var pixels = ReadImprintDepth(camera, request, density, "09-8", out int depthSize);
                var profile = WaxImprintProfile.ReadSurface(pixels, depthSize, depthSize, halfSize, cameraY, fluid.GrooveWidth);
                LogSections("09-8", $"{label} 半径 {radius:F3} mm／ふち研磨 {(polish ? "オン" : "オフ")}", particles, profile);
                return (profile, pixels.ToArray());
            }
        }

        private const int RimOutlineSections = 256; // Must match OutlineSections in WaxDensityFieldRenderer.DensityPass.cs.

        internal static Vector2[] RimOutlineDirections()
        {
            var directions = new Vector2[RimOutlineSections];
            for (int section = 0; section < directions.Length; section++)
            {
                float angle = 2f * Mathf.PI * section / directions.Length;
                directions[section] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            return directions;
        }

        internal static float[] ReadOutlineRadii(Vector2[] depth, int size, float halfSize, Vector2[] directions, float innerRadius)
        {
            float pixelSize = 2f * halfSize / size;
            Vector2 center = Vector2.one * (0.5f * size - 0.5f);
            var radii = new float[directions.Length];
            for (int section = 0; section < radii.Length; section++)
            {
                Vector2 direction = directions[section];
                float far = (halfSize - pixelSize) / Mathf.Max(Mathf.Abs(direction.x), Mathf.Abs(direction.y));
                for (float radius = far; radius > innerRadius; radius -= 0.5f * pixelSize)
                {
                    Vector2 texel = direction * radius / pixelSize + center;
                    int x = Mathf.RoundToInt(texel.x), z = Mathf.RoundToInt(texel.y);
                    if (depth[z * size + x].x <= 0f) continue;
                    radii[section] = radius;
                    break;
                }
            }
            return radii;
        }

        private static double OutlineLobeRms(float[] radii)
        {
            return Array.IndexOf(radii, 0f) >= 0 ? double.NaN : LobeRms(radii, 0.0, radii.Length);
        }

        private static double OutlineMeanRadius(float[] radii)
        {
            double sum = 0.0;
            foreach (float radius in radii)
            {
                if (radius == 0f) return double.NaN;
                sum += radius;
            }
            return sum / radii.Length;
        }

        private static double OutlineMode2Amplitude(float[] radii)
        {
            return Array.IndexOf(radii, 0f) >= 0 ? double.NaN : 2.0 * Math.Sqrt(HarmonicPower(radii, 2, 0.0)) / radii.Length;
        }

        private static float MaxOutlineRadiusChange(float[] reference, float[] radii)
        {
            float change = 0f;
            for (int section = 0; section < radii.Length; section++)
            {
                if (reference[section] == 0f || radii[section] == 0f) return float.NaN;
                change = Mathf.Max(change, Mathf.Abs(radii[section] - reference[section]));
            }
            return change;
        }

        private static double LobeRms(float[] samples, double mean, int validCount)
        {
            // Use modes 3–8 to omit the mean and the first two angular modes.
            double power = 0.0;
            for (int mode = 3; mode <= 8; mode++)
                power += HarmonicPower(samples, mode, mean);
            return Math.Sqrt(2.0 * power) / validCount;
        }

        private static double HarmonicPower(float[] samples, int mode, double mean)
        {
            double cosine = 0.0, sine = 0.0;
            for (int section = 0; section < samples.Length; section++)
            {
                if (float.IsNaN(samples[section])) continue;
                double value = samples[section] - mean;
                double phase = 2.0 * Math.PI * mode * section / samples.Length;
                cosine += value * Math.Cos(phase);
                sine += value * Math.Sin(phase);
            }
            return cosine * cosine + sine * sine;
        }

        private static bool OutlineFitsFrame(Vector2[] depth, int size)
        {
            for (int i = 0; i < size; i++)
                if (!(depth[i].x <= 0f && depth[(size - 1) * size + i].x <= 0f
                    && depth[i * size].x <= 0f && depth[i * size + size - 1].x <= 0f)) return false;
            return true;
        }

        private static int CountSilhouetteChanges(Vector2[] before, Vector2[] after)
        {
            int changes = 0;
            for (int i = 0; i < after.Length; i++)
                if ((before[i].x > 0f) != (after[i].x > 0f)) changes++;
            return changes;
        }

        internal static NativeArray<Vector2> ReadImprintDepth(Camera camera, UniversalRenderPipeline.SingleCameraRequest request,
            WaxDensityFieldRenderer density, string tag, out int size)
        {
            RenderPipeline.SubmitRenderRequest(camera, request);
            var depth = density.CapturedDepth;
            Require(depth != null && depth.width == depth.height, $"[{tag}] 正方形の描画深度が見つかりません。");
            size = depth.width;
            var readback = AsyncGPUReadback.Request(depth);
            readback.WaitForCompletion();
            Require(!readback.hasError, $"[{tag}] 描画深度を読み取れません。");
            return readback.GetData<Vector2>();
        }
    }

    public sealed partial class WaxFluidDemo
    {
        [MenuItem("シーリングワックス/検証/過去の検証/10〜29/24 完成シールの見た目")]
        public static void CheckFinishedSealAppearance()
        {
            Require(SystemInfo.supportsComputeShaders, "24 の検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var simulation = new WaxFluidSimulation();
            simulation.Initialize(shader);
            simulation.ResetMelting();
            // One solid particle outside the stamp footprint lets the real head controller complete its travel.
            var particle = new Vector4(18f, WaxFluidSimulation.ParticleRadius, 0f, 1f);
            Require(simulation.TryAppendParticles(new[] { particle }, 1, null, WaxThermalModel.AmbientTemperature)
                && simulation.CapturePouredWax(), "24 の検証用の蝋を準備できません。");
            simulation.Reset();

            var host = new GameObject("24 完成シールの見た目") { hideFlags = HideFlags.HideAndDontSave };
            host.SetActive(false);
            try
            {
                var demo = host.AddComponent<WaxFluidDemo>();
                demo.fluid = simulation;
                demo.demoCamera = host.AddComponent<Camera>();
                using var surface = new WaxFluidSurfaceRenderer(demo.demoCamera, simulation);
                using var density = new WaxDensityFieldRenderer(demo.demoCamera, simulation) { Enabled = true };
                Require(density.Error == null, density.Error);
                demo.surfaceRenderer = surface;
                demo.densityRenderer = density;
                demo.CheckFinishedImprintPhases();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private void CheckFinishedImprintPhases()
        {
            var properties = new MaterialPropertyBlock();
            UpdateImprintPresentation();
            CheckRim("待機中", 0f);

            TogglePress();
            stampOffset = 1.25f;
            stampTiltDegrees = 3f;
            float tilt = stampTiltDegrees * Mathf.Deg2Rad;
            float fullHeight = MinimumStampHeight(tilt);
            // The recorded pose can still belong to an earlier press at the full-press endpoint.
            cutImprintHeight = fullHeight + 1f;
            cutImprintOffset = -stampOffset;
            cutImprintTilt = -stampTiltDegrees;

            CheckDescent("下降開始", 0f);
            var descent = new (float gap, float fade)[]
            {
                (4f, 0f), (2.75f, 0.15625f), (2f, 0.5f), (1.25f, 0.84375f), (0.5f, 1f), (0.03f, 1f)
            };
            foreach (var (gap, fade) in descent)
            {
                stampHeight = fullHeight + gap;
                CheckDescent($"下降中（押し切り面まで {gap:F2} mm）", fade);
            }

            Advance();
            Require(pressed && fullPressAt >= 0f, "[24] 押し切りに到達しませんでした。");

            Vector4 finishedPlane = LivePlane();
            CheckPhase("押印中", finishedPlane, 1f, finished: true, released: false);

            TogglePress();
            // The head can move horizontally and tilt independently of the recorded imprint.
            stampOffset += 1f;
            stampTiltDegrees = 0f;
            Advance();
            Require(releasing && stampHeight > finishedPlane.y, "[24] ヘッドの上昇を確認できませんでした。");
            CheckPhase("上昇中", finishedPlane, 1f, finished: true, released: false);

            float travel = PressSpeeds[releaseSpeedIndex] * WaxFluidSimulation.StepSeconds;
            int steps = Mathf.CeilToInt((RaisedStampHeight - stampHeight) / travel) + 1;
            for (int step = 0; step < steps && releasing; step++) Advance();
            Require(!releasing && stampHeight == RaisedStampHeight, "[24] ヘッドが待機位置に戻りませんでした。");
            CheckPhase("上昇後", finishedPlane, 1f, finished: true, released: true);
            Debug.Log("[24] PASS 下降中にふち研磨とぼかし半径が滑らかに変化し、押し切り後は完成時の効果と押印面の姿勢が維持されました。");

            Vector4 LivePlane() => new(stampOffset, stampHeight, Mathf.Tan(tilt), fluid.GrooveWidth * 0.5f);

            void CheckDescent(string phase, float fade)
            {
                Require(pressed && fullPressAt < 0f && stampHeight > fullHeight, $"[24] {phase}のヘッドが下降中の状態にありません。");
                CheckPhase(phase, LivePlane(), fade, finished: false, released: false);
            }

            void CheckPhase(string phase, Vector4 expectedPlane, float fade, bool finished, bool released)
            {
                UpdateImprintPresentation();
                Require(densityRenderer.PressedSurfacePolishActive, $"[24] {phase}に面研磨が無効です。");
                CheckRim(phase, fade);
                Same(expectedPlane, densityRenderer.PressedSurfacePlane, $"[24] {phase}の研磨面の姿勢が異なります。");
                Require(!densityRenderer.Details.Equals(default(WaxSurfaceDetails))
                    && densityRenderer.Details.Equals(surfaceRenderer.Details), $"[24] {phase}の表面詳細が正しく設定されていません。");
                densityRenderer.Details.ApplyTo(properties);
                Same(expectedPlane, properties.GetVector("_WaxImprint"), $"[24] {phase}の表面詳細に使う押印面の姿勢が異なります。");
                Require(HasFinishedImprint == finished, $"[24] {phase}の完成表示の条件が異なります。");
                Require(HasReleasedImprint == released, $"[24] {phase}の離型後診断の条件が異なります。");
            }

            void CheckRim(string phase, float fade)
            {
                float weight = densityRenderer.PressedRimPolishWeight;
                float radius = densityRenderer.PressedRimBlurRadius;
                float expectedRadius = Mathf.Lerp(WaxDensityFieldRenderer.DefaultBlurRadius, WaxDensityFieldRenderer.RimProfileBlurRadius, fade);
                Require(densityRenderer.PressedRimPolishActive == (fade > 0f) && Mathf.Abs(weight - fade) < 1e-5f,
                    $"[24] {phase}のふち研磨の重みは {fade:F5} のはずですが {weight:F5} でした。");
                Require(Mathf.Abs(radius - expectedRadius) < 1e-5f,
                    $"[24] {phase}のふちのぼかし半径は {expectedRadius:F5} mm のはずですが {radius:F5} mm でした。");
                Debug.Log($"[24] {phase}：ふち研磨の重み {weight:F3}、ふちのぼかし半径 {radius:F3} mm。");
            }
        }
    }
#endif
}
