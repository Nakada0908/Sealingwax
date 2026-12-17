#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Collections;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Diagnostic only. The pressed snowflake, renderer settings and release rule belong to 09-11.
    internal static class WaxRimTipMeasurement
    {
        private const float ProfileInset = 3f; // mm inward from the 09-9 silhouette.

        internal static string Measure(NativeArray<Vector2> depth, int size, float halfSize, float cameraY, float voxel)
        {
            var log = new StringBuilder("[96 先端計測] 診断のみ（合否なし）。製品雪結晶の離型後、描画深度の256方位を計測。");
            if (!float.IsFinite(voxel) || voxel <= 0f)
                return log.AppendLine().Append("実ボクセル幅を取得できず、全方位を欠測としました。").ToString();

            float pixel = 2f * halfSize / size;
            float step = pixel * 0.5f; // Match 09-9's radial sampling pitch.
            var directions = WaxImprintChecks.RimOutlineDirections();
            var pixels = depth.ToArray();
            var edges = WaxImprintChecks.ReadOutlineRadii(pixels, size, halfSize, directions, 2.5f);
            var widths1 = new List<float>();
            var widths2 = new List<float>();
            var angles = new List<float>();
            var curvatures = new List<float>();
            var rows = new StringBuilder();
            int peaks = 0;

            for (int section = 0; section < directions.Length; section++)
            {
                float edge = edges[section];
                float peakRadius = float.NaN, peakHeight = float.NaN;
                float width1 = float.NaN, width2 = float.NaN, angle = float.NaN, curvatureRadius = float.NaN;
                if (edge > ProfileInset)
                {
                    float start = edge - ProfileInset;
                    int count = Mathf.CeilToInt((ProfileInset + voxel) / step) + 1;
                    var heights = new float[count];
                    int peak = -1;
                    for (int i = 0; i < count; i++)
                    {
                        float radius = start + i * step;
                        heights[i] = HeightAt(radius, directions[section]);
                        if (float.IsFinite(heights[i]) && (peak < 0 || heights[i] > heights[peak])) peak = i;
                    }

                    // A peak on the search boundary is not a resolved rim summit.
                    if (peak > 0 && peak < count - 1
                        && float.IsFinite(heights[peak - 1]) && float.IsFinite(heights[peak + 1]))
                    {
                        peaks++;
                        peakRadius = start + peak * step;
                        peakHeight = heights[peak];
                        float inner1 = Crossing(peak, -1, peakHeight - voxel);
                        float outer1 = Crossing(peak, +1, peakHeight - voxel);
                        float inner2 = Crossing(peak, -1, peakHeight - 2f * voxel);
                        float outer2 = Crossing(peak, +1, peakHeight - 2f * voxel);
                        if (float.IsFinite(inner1) && float.IsFinite(outer1))
                        {
                            width1 = outer1 - inner1;
                            // The two secants from the summit to the δ=1 voxel crossings.
                            angle = (Mathf.Atan2(peakRadius - inner1, voxel)
                                + Mathf.Atan2(outer1 - peakRadius, voxel)) * Mathf.Rad2Deg;
                            widths1.Add(width1);
                            angles.Add(angle);
                        }
                        if (float.IsFinite(inner2) && float.IsFinite(outer2))
                        {
                            width2 = outer2 - inner2;
                            widths2.Add(width2);
                        }

                        // Central finite differences at one actual voxel on either side of the summit.
                        float left = HeightAt(peakRadius - voxel, directions[section]);
                        float right = HeightAt(peakRadius + voxel, directions[section]);
                        if (float.IsFinite(left) && float.IsFinite(right))
                        {
                            float slope = (right - left) / (2f * voxel);
                            float second = (left - 2f * peakHeight + right) / (voxel * voxel);
                            float bend = -second / Mathf.Pow(1f + slope * slope, 1.5f);
                            if (bend > 0f && float.IsFinite(bend))
                            {
                                curvatureRadius = 1f / bend;
                                if (float.IsFinite(curvatureRadius)) curvatures.Add(curvatureRadius);
                            }
                        }
                    }

                    float Crossing(int from, int direction, float target)
                    {
                        for (int i = from + direction; i >= 0 && i < heights.Length; i += direction)
                        {
                            float near = heights[i - direction], far = heights[i];
                            if (!float.IsFinite(near) || !float.IsFinite(far)) break;
                            if (far > target) continue;
                            float fraction = Mathf.Approximately(near, far) ? 0f : (near - target) / (near - far);
                            return start + (i - direction + direction * fraction) * step;
                        }
                        return float.NaN;
                    }
                }
                rows.AppendLine().Append(FormattableString.Invariant(
                    $"{section * 360f / directions.Length:F3}°, {Metric(peakRadius)}, {Metric(peakHeight)}, {Metric(width1)}, {Metric(width2)}, {Metric(angle)}, {Metric(curvatureRadius)}"));
            }

            log.AppendLine().Append(FormattableString.Invariant(
                $"実ボクセル幅={voxel:F4}mm、δ1={voxel:F4}mm、δ2={2f * voxel:F4}mm、半径刻み={step:F4}mm、探索=輪郭から内側{ProfileInset:F1}mm。"));
            log.AppendLine().Append($"山頂={peaks}/{directions.Length}方位。欠測は各指標の件数に含めず、合否にも使いません。");
            AppendStats("δ1幅", widths1, "mm");
            AppendStats("δ2幅", widths2, "mm");
            AppendStats("頂角（δ1の両側割線）", angles, "°");
            AppendStats("頂部曲率半径", curvatures, "mm");
            log.AppendLine().Append("方位°, 山頂半径mm, 山頂高さmm, δ1幅mm, δ2幅mm, 頂角°, 曲率半径mm（欠測=NA）")
                .Append(rows);
            return log.ToString();

            float HeightAt(float radius, Vector2 direction)
            {
                Vector2 texel = direction * (radius / pixel) + Vector2.one * (0.5f * size - 0.5f);
                int x = Mathf.FloorToInt(texel.x), z = Mathf.FloorToInt(texel.y);
                if (x < 0 || z < 0 || x + 1 >= size || z + 1 >= size) return float.NaN;
                int index = z * size + x;
                float a = pixels[index].x, b = pixels[index + 1].x;
                float c = pixels[index + size].x, d = pixels[index + size + 1].x;
                if (a <= 0f || b <= 0f || c <= 0f || d <= 0f
                    || !float.IsFinite(a) || !float.IsFinite(b) || !float.IsFinite(c) || !float.IsFinite(d))
                    return float.NaN;
                return cameraY - Mathf.Lerp(Mathf.Lerp(a, b, texel.x - x),
                    Mathf.Lerp(c, d, texel.x - x), texel.y - z);
            }

            void AppendStats(string label, List<float> values, string unit)
            {
                values.Sort();
                string median = values.Count == 0 ? "NA" : Percentile(values, 0.5f) + unit;
                string p95 = values.Count == 0 ? "NA" : Percentile(values, 0.95f) + unit;
                log.AppendLine().Append(FormattableString.Invariant(
                    $"{label}: 中央値={median} p95={p95} 有効={values.Count}/{directions.Length}"));
            }
        }

        private static string Metric(float value) => float.IsFinite(value)
            ? value.ToString("F3", CultureInfo.InvariantCulture) : "NA";

        private static string Percentile(List<float> sorted, float fraction)
        {
            if (sorted.Count == 0) return "NA";
            // Linear interpolation between neighboring order statistics, including the median.
            float index = (sorted.Count - 1) * fraction;
            int lower = Mathf.FloorToInt(index), upper = Mathf.CeilToInt(index);
            return Metric(Mathf.Lerp(sorted[lower], sorted[upper], index - lower));
        }
    }

    // The depth capture gives the visible top and silhouette, but not the hidden outer wall.
    // Keep this diagnostic separate so item 96's search range and statistics stay identical.
    internal static class WaxRimCrossSectionMeasurement
    {
        private const float InnerReach = 3f;
        private const float OuterReach = 3f;

        internal static string Measure(NativeArray<Vector2> depth, int size, float halfSize, float cameraY, float voxel)
        {
            var log = new StringBuilder("[100 ふち断面] 診断のみ（合否なし）。離型後、256方位の可視上面を内肩から輪郭外のトレイ基準位置まで採取。");
            if (!float.IsFinite(voxel) || voxel <= 0f || size <= 0)
                return log.AppendLine().Append("実ボクセル幅または深度画像を取得できず、全方位を欠測としました。")
                    .AppendLine().Append("外壁角度: 中央値=NA p95=NA 有効=0/256")
                    .AppendLine().Append("外縁曲率半径: 中央値=NA p95=NA 有効=0/256").ToString();

            float pixel = 2f * halfSize / size;
            float step = voxel * 0.5f;
            var directions = WaxImprintChecks.RimOutlineDirections();
            var pixels = depth.ToArray();
            var edges = WaxImprintChecks.ReadOutlineRadii(pixels, size, halfSize, directions, 2.5f);
            int profiles = 0;
            var rows = new StringBuilder();
            for (int section = 0; section < directions.Length; section++)
            {
                float edge = edges[section];
                if (edge <= InnerReach || edge + OuterReach >= halfSize)
                {
                    rows.AppendLine().Append(FormattableString.Invariant($"{section * 360f / directions.Length:F3}°: 欠測"));
                    continue;
                }

                float start = edge - InnerReach;
                int count = Mathf.CeilToInt((InnerReach + OuterReach) / step) + 1;
                float peakHeight = float.NegativeInfinity, peakRadius = float.NaN;
                float lastRadius = float.NaN, lastHeight = float.NaN, firstBare = float.NaN;
                var samples = new StringBuilder();
                var heights = new float[count];
                int lastVisibleIndex = -1;
                for (int i = 0; i < count; i++)
                {
                    float radius = Mathf.Min(start + i * step, edge + OuterReach);
                    Vector2 texel = directions[section] * (radius / pixel) + Vector2.one * (0.5f * size - 0.5f);
                    int x = Mathf.RoundToInt(texel.x), z = Mathf.RoundToInt(texel.y);
                    float eyeDepth = x >= 0 && x < size && z >= 0 && z < size
                        ? pixels[z * size + x].x : float.NaN;
                    float height = eyeDepth > 0f && float.IsFinite(eyeDepth) ? cameraY - eyeDepth : float.NaN;
                    heights[i] = height;
                    if (i > 0) samples.Append(' ');
                    samples.Append(FormattableString.Invariant($"{radius:F3}:{Metric(height)}"));
                    if (float.IsFinite(height) && radius <= edge && height > peakHeight)
                    {
                        peakHeight = height;
                        peakRadius = radius;
                    }
                    if (float.IsFinite(height)) lastVisibleIndex = i;
                }
                if (lastVisibleIndex >= 0)
                {
                    lastRadius = Mathf.Min(start + lastVisibleIndex * step, edge + OuterReach);
                    lastHeight = heights[lastVisibleIndex];
                    if (lastVisibleIndex + 1 < count)
                        firstBare = Mathf.Min(start + (lastVisibleIndex + 1) * step, edge + OuterReach);
                }
                if (float.IsFinite(peakRadius) && float.IsFinite(firstBare)) profiles++;
                rows.AppendLine().Append(FormattableString.Invariant(
                    $"{section * 360f / directions.Length:F3}°: 内肩={start:F3}:{Metric(heights[0])} 山頂={Metric(peakRadius)}:{Metric(peakHeight)} 最外可視={Metric(lastRadius)}:{Metric(lastHeight)} トレイ基準開始={Metric(firstBare)}:{WaxFluidSimulation.DomainMin.y:F3} 上面列mm(半径:高さ)={samples}"));
            }

            log.AppendLine().Append(FormattableString.Invariant(
                $"半径刻み={step:F4}mm、探索=輪郭の内側{InnerReach:F1}mmから外側{OuterReach:F1}mm。上面列のNAは蝋の描画深度がない位置。"));
            log.AppendLine().Append(FormattableString.Invariant(
                $"可視上面と輪郭外のトレイ基準を確認できた方位={profiles}/{directions.Length}。トレイ基準Y={WaxFluidSimulation.DomainMin.y:F3}mmは深度測定値ではありません。"));
            log.AppendLine().Append("3D密度格子の値はチェックから読めません。輪郭とトレイの間の外壁は深度画像では不可視のため、角度・曲率は欠測です。");
            log.AppendLine().Append($"外壁角度: 中央値=NA p95=NA 有効=0/{directions.Length}");
            log.AppendLine().Append($"外縁曲率半径: 中央値=NA p95=NA 有効=0/{directions.Length}");
            log.Append("方位別断面（欠測=NA）").Append(rows);
            return log.ToString();
        }

        private static string Metric(float value) => float.IsFinite(value)
            ? value.ToString("F3", CultureInfo.InvariantCulture) : "NA";
    }
}
#endif
