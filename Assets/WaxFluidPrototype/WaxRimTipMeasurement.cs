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

    // Separate from item 96: its depth-only summit measurement and statistics stay identical.
    internal static class WaxRimCrossSectionMeasurement
    {
        private const float InnerReach = 3f;
        private const float OuterReach = 3f;

        internal static string Missing(string reason) => "[100 ふち断面] 診断のみ（合否なし）。" + reason
            + "\n外壁角度: 中央値=NA p95=NA 有効=0/256"
            + "\n外縁曲率半径: 中央値=NA p95=NA 有効=0/256";

        internal static string Measure(NativeArray<Vector2> depth, int size, float halfSize,
            NativeArray<Vector4> volume, int width, int height, int slices, Vector4[] grid, float threshold)
        {
            var log = new StringBuilder("[100 ふち断面] 診断のみ（合否なし）。離型後の最終描画密度場から256方位の半径×高さ等値線を計測。");
            var directions = WaxImprintChecks.RimOutlineDirections();
            float voxel = grid != null && grid.Length >= 2 ? grid[0].w : float.NaN;
            if (grid == null || grid.Length < 2)
                return Missing($"格子情報がありません (grid={(grid == null ? "null" : grid.Length.ToString())})。");
            if (!float.IsFinite(voxel) || voxel <= 0f)
                return Missing($"ボクセル幅が不正です (voxel={voxel})。");
            if (size <= 0 || width <= 0 || height <= 0 || slices <= 0)
                return Missing($"寸法が不正です (size={size}, volume={width}x{height}x{slices})。");
            if (volume.Length != width * height * slices)
                return Missing($"密度ボリュームの要素数が一致しません (実={volume.Length}, 期待={width * height * slices})。");
            if (!float.IsFinite(threshold) || threshold <= 0f)
                return Missing($"密度しきい値が不正です (threshold={threshold})。");

            float radialStep = voxel * 0.5f;
            float heightStep = voxel * 0.5f;
            float bottomY = Mathf.Max(WaxFluidSimulation.DomainMin.y + voxel, grid[0].y + 2f * voxel);
            float topY = grid[0].y + (Mathf.Min(height, Mathf.RoundToInt(grid[1].y)) - 2f) * voxel;
            int heightCount = Mathf.Max(0, Mathf.FloorToInt((topY - bottomY) / heightStep) + 1);
            int radiusCount = Mathf.CeilToInt((InnerReach + OuterReach) / radialStep) + 1;
            var pixels = depth.ToArray();
            var edges = WaxImprintChecks.ReadOutlineRadii(pixels, size, halfSize, directions, 2.5f);
            var crossing = new CrossingSampler(volume, width, height, slices, grid, threshold, radialStep, radiusCount);
            var angles = new List<float>();
            var curvatures = new List<float>();
            var rows = new StringBuilder();
            for (int section = 0; section < directions.Length; section++)
            {
                float edge = edges[section];
                Vector2 direction = directions[section];
                float viewLimit = (halfSize - 2f * halfSize / size)
                    / Mathf.Max(Mathf.Abs(direction.x), Mathf.Abs(direction.y));
                float wallAngle = float.NaN, cornerRadius = float.NaN;
                int runStart = -1, runEnd = -1, bestStart = -1, bestEnd = -1;
                var radii = new float[heightCount];
                for (int i = 0; i < heightCount; i++)
                {
                    radii[i] = edge > InnerReach && edge < viewLimit - voxel
                        ? crossing.OuterCrossing(direction, edge, bottomY + i * heightStep) : float.NaN;
                    if (float.IsFinite(radii[i]))
                    {
                        if (runStart < 0) runStart = i;
                        runEnd = i;
                    }
                    else if (runStart >= 0)
                    {
                        KeepLongestRun();
                        runStart = -1;
                    }
                }
                if (runStart >= 0) KeepLongestRun();

                if (bestEnd - bestStart >= 8)
                {
                    int middle = (bestStart + bestEnd) / 2;
                    wallAngle = TangentAngle(middle);
                    if (float.IsFinite(wallAngle)) angles.Add(wallAngle);

                    // The corner is the upper transition whose tangent is nearest 45°.
                    // A one-voxel secant on each side damps half-voxel sampling noise.
                    float bestDeviation = float.PositiveInfinity;
                    for (int i = middle; i <= bestEnd - 2; i++)
                    {
                        float tangent = TangentAngle(i);
                        if (tangent < 15f || tangent > 75f) continue;
                        float deviation = Mathf.Abs(tangent - 45f);
                        if (deviation >= bestDeviation) continue;
                        float slope = (radii[i + 2] - radii[i - 2]) / (4f * heightStep);
                        float second = (radii[i - 2] - 2f * radii[i] + radii[i + 2])
                            / (4f * heightStep * heightStep);
                        float bend = Mathf.Abs(second) / Mathf.Pow(1f + slope * slope, 1.5f);
                        if (!float.IsFinite(bend) || bend <= 1e-4f) continue;
                        cornerRadius = 1f / bend;
                        bestDeviation = deviation;
                    }
                    if (float.IsFinite(cornerRadius)) curvatures.Add(cornerRadius);
                }
                rows.AppendLine().Append(FormattableString.Invariant(
                    $"{section * 360f / directions.Length:F3}°: 外壁角度={Metric(wallAngle)}° 外縁曲率半径={Metric(cornerRadius)}mm 等値線点数={Mathf.Max(0, bestEnd - bestStart + 1)}"));

                void KeepLongestRun()
                {
                    if (runEnd - runStart > bestEnd - bestStart)
                    {
                        bestStart = runStart;
                        bestEnd = runEnd;
                    }
                }

                float TangentAngle(int index)
                {
                    if (index - 2 < bestStart || index + 2 > bestEnd) return float.NaN;
                    float slope = (radii[index + 2] - radii[index - 2]) / (4f * heightStep);
                    return float.IsFinite(slope) ? Mathf.Atan2(1f, Mathf.Abs(slope)) * Mathf.Rad2Deg : float.NaN;
                }
            }

            log.AppendLine().Append(FormattableString.Invariant(
                $"密度しきい値={threshold:F3}、実ボクセル幅={voxel:F4}mm、半径・高さ刻み={radialStep:F4}mm。半径探索=深度輪郭の内側{InnerReach:F1}mmから外側{OuterReach:F1}mm、高さ探索={bottomY:F3}〜{topY:F3}mm。"));
            log.AppendLine().Append("外壁角度は最長の連続等値線の中段で水平から測る接線角。外縁曲率半径は上半分で接線が45°に最も近い点の局所曲率の逆数。");
            AppendStats("外壁角度", angles, "°");
            AppendStats("外縁曲率半径", curvatures, "mm");
            log.Append("方位別断面（欠測=NA）").Append(rows);
            return log.ToString();

            void AppendStats(string label, List<float> values, string unit)
            {
                values.Sort();
                string median = values.Count == 0 ? "NA" : Percentile(values, 0.5f) + unit;
                string p95 = values.Count == 0 ? "NA" : Percentile(values, 0.95f) + unit;
                log.AppendLine().Append(FormattableString.Invariant(
                    $"{label}: 中央値={median} p95={p95} 有効={values.Count}/{directions.Length}"));
            }
        }

        // Shared with item 120 so both diagnostics use the same density threshold crossing.
        internal static float[] ReadOuterRadii(NativeArray<Vector2> depth, int size, float halfSize,
            NativeArray<Vector4> volume, int width, int height, int slices, Vector4[] grid,
            float threshold, Vector2[] directions, float y)
        {
            float voxel = grid[0].w;
            float radialStep = voxel * 0.5f;
            int radiusCount = Mathf.CeilToInt((InnerReach + OuterReach) / radialStep) + 1;
            var crossing = new CrossingSampler(volume, width, height, slices, grid, threshold, radialStep, radiusCount);
            var edges = WaxImprintChecks.ReadOutlineRadii(depth.ToArray(), size, halfSize, directions, 2.5f);
            var result = new float[directions.Length];
            for (int section = 0; section < directions.Length; section++)
            {
                float edge = edges[section];
                Vector2 direction = directions[section];
                float viewLimit = (halfSize - 2f * halfSize / size)
                    / Mathf.Max(Mathf.Abs(direction.x), Mathf.Abs(direction.y));
                result[section] = edge > InnerReach && edge < viewLimit - voxel
                    ? crossing.OuterCrossing(direction, edge, y) : float.NaN;
            }
            return result;
        }

        private readonly struct CrossingSampler
        {
            private readonly NativeArray<Vector4> volume;
            private readonly int width, height, slices, radiusCount;
            private readonly Vector4[] grid;
            private readonly float threshold, radialStep, voxel;

            internal CrossingSampler(NativeArray<Vector4> volume, int width, int height, int slices,
                Vector4[] grid, float threshold, float radialStep, int radiusCount)
            {
                this.volume = volume;
                this.width = width;
                this.height = height;
                this.slices = slices;
                this.grid = grid;
                this.threshold = threshold;
                this.radialStep = radialStep;
                this.radiusCount = radiusCount;
                voxel = grid[0].w;
            }

            internal float OuterCrossing(Vector2 direction, float edge, float y)
            {
                float outer = edge + OuterReach;
                float outside = SampleDensity(direction * outer, y);
                if (!float.IsFinite(outside) || outside >= threshold) return float.NaN;
                // Bracket with the previous sample, matching item 100's corrected crossing.
                float prevR = outer;
                for (int i = 1; i < radiusCount; i++)
                {
                    float inner = Mathf.Max(edge - InnerReach, outer - i * radialStep);
                    float inside = SampleDensity(direction * inner, y);
                    if (!float.IsFinite(inside)) return float.NaN;
                    if (inside >= threshold)
                        return Mathf.Lerp(inner, prevR, (inside - threshold) / (inside - outside));
                    outside = inside;
                    prevR = inner;
                }
                return float.NaN;
            }

            private float SampleDensity(Vector2 xz, float y)
            {
                float x = (xz.x - grid[0].x) / voxel - 0.5f;
                float gy = (y - grid[0].y) / voxel - 0.5f;
                float z = (xz.y - grid[0].z) / voxel - 0.5f;
                int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(gy), iz = Mathf.FloorToInt(z);
                if (ix < 0 || iy < 0 || iz < 0 || ix + 1 >= Mathf.Min(width, grid[1].x)
                    || iy + 1 >= Mathf.Min(height, grid[1].y) || iz + 1 >= Mathf.Min(slices, grid[1].z))
                    return float.NaN;
                int index = (iz * height + iy) * width + ix;
                int nextZ = height * width;
                float fx = x - ix, fy = gy - iy, fz = z - iz;
                float lower = Mathf.Lerp(
                    Mathf.Lerp(volume[index].x, volume[index + 1].x, fx),
                    Mathf.Lerp(volume[index + width].x, volume[index + width + 1].x, fx), fy);
                float upper = Mathf.Lerp(
                    Mathf.Lerp(volume[index + nextZ].x, volume[index + nextZ + 1].x, fx),
                    Mathf.Lerp(volume[index + nextZ + width].x, volume[index + nextZ + width + 1].x, fx), fy);
                return Mathf.Lerp(lower, upper, fz);
            }
        }

        private static string Metric(float value) => float.IsFinite(value)
            ? value.ToString("F3", CultureInfo.InvariantCulture) : "NA";

        private static string Percentile(List<float> sorted, float fraction)
        {
            float index = (sorted.Count - 1) * fraction;
            int lower = Mathf.FloorToInt(index), upper = Mathf.CeilToInt(index);
            return Metric(Mathf.Lerp(sorted[lower], sorted[upper], index - lower));
        }
    }

    internal static class WaxRimGrainMeasurement
    {
        private const int Sections = 512;
        private const float SampleY = WaxFluidSimulation.RimPressGap * 0.5f;

        internal static string Missing(string trial, int count, string reason) =>
            FormattableString.Invariant($"[120 ガビ計測] {trial} 粒子数={count} 診断のみ（合否なし）。{reason} 平均半径=NA 隣接差RMS=NA 高周波RMS=NA 主波長=NA 有効=0/{Sections}");

        internal static string Measure(string trial, int count, NativeArray<Vector2> depth, int size,
            float halfSize, NativeArray<Vector4> volume, int width, int height, int slices,
            Vector4[] grid, float threshold)
        {
            if (grid == null || grid.Length < 2 || !float.IsFinite(grid[0].w) || grid[0].w <= 0f
                || size <= 0 || depth.Length != size * size || width <= 0 || height <= 0 || slices <= 0
                || volume.Length != width * height * slices || !float.IsFinite(threshold) || threshold <= 0f)
                return Missing(trial, count, "格子・深度・密度の入力が不正です。");

            var directions = new Vector2[Sections];
            for (int i = 0; i < Sections; i++)
            {
                float angle = 2f * Mathf.PI * i / Sections;
                directions[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            var radii = WaxRimCrossSectionMeasurement.ReadOuterRadii(depth, size, halfSize,
                volume, width, height, slices, grid, threshold, directions, SampleY);
            int valid = 0, adjacent = 0;
            double sum = 0d, differenceSquares = 0d;
            for (int i = 0; i < Sections; i++)
            {
                if (!float.IsFinite(radii[i])) continue;
                valid++;
                sum += radii[i];
                float next = radii[(i + 1) % Sections];
                if (!float.IsFinite(next)) continue;
                adjacent++;
                differenceSquares += (next - radii[i]) * (double)(next - radii[i]);
            }
            double mean = valid > 0 ? sum / valid : double.NaN;
            double pitch = 2d * Math.PI * mean / Sections;
            double minimumWavelength = Math.Max(0.6d, 2d * Math.Max(pitch, grid[0].w));
            double adjacentRms = adjacent > 0 ? Math.Sqrt(differenceSquares / adjacent) : double.NaN;
            double highRms = double.NaN, peakWavelength = double.NaN;
            var bandSquares = new double[3];
            if (valid == Sections && pitch > 0d)
            {
                // Subtract a circular 4 mm running mean before resolving short wavelengths.
                int window = Math.Max(3, (int)Math.Round(4d / pitch) | 1);
                var high = new double[Sections];
                double highSquares = 0d;
                for (int i = 0; i < Sections; i++)
                {
                    double local = 0d;
                    for (int j = -window / 2; j <= window / 2; j++)
                        local += radii[(i + j + Sections) % Sections];
                    high[i] = radii[i] - local / window;
                    highSquares += high[i] * high[i];
                }
                highRms = Math.Sqrt(highSquares / Sections);
                double strongest = 0d;
                for (int frequency = 1; frequency <= Sections / 2; frequency++)
                {
                    double wavelength = Sections * pitch / frequency;
                    if (wavelength < minimumWavelength || wavelength >= 4d) continue;
                    double real = 0d, imaginary = 0d;
                    for (int i = 0; i < Sections; i++)
                    {
                        double phase = 2d * Math.PI * frequency * i / Sections;
                        real += high[i] * Math.Cos(phase);
                        imaginary += high[i] * Math.Sin(phase);
                    }
                    double power = (real * real + imaginary * imaginary) * 2d / (Sections * Sections);
                    int band = wavelength < 1d ? 0 : wavelength < 2d ? 1 : 2;
                    bandSquares[band] += power;
                    if (power > strongest)
                    {
                        strongest = power;
                        peakWavelength = wavelength;
                    }
                }
            }
            string metric(double value) => double.IsFinite(value) ? value.ToString("F3", CultureInfo.InvariantCulture) : "NA";
            string bandText(int i) => valid == Sections ? metric(Math.Sqrt(bandSquares[i])) : "NA";
            return FormattableString.Invariant(
                $"[120 ガビ計測] {trial} 粒子数={count} 診断のみ（合否なし）。離型後の最終描画密度場、y={SampleY:F3}mm、しきい値={threshold:F3}、512方位。平均半径={metric(mean)}mm 隣接差RMS={metric(adjacentRms)}mm 高周波RMS(4mm移動平均差)={metric(highRms)}mm 主波長({metric(minimumWavelength)}〜4mm)={metric(peakWavelength)}mm 帯域RMS(下限〜1/1〜2/2〜4mm)={bandText(0)}/{bandText(1)}/{bandText(2)}mm 方位刻み={metric(pitch)}mm ボクセル幅={grid[0].w:F3}mm 有効={valid}/{Sections} 隣接={adjacent}/{Sections}。波長は欠測なしの場合のみ算出、下限は方位・格子の各2標本幅以上。");
        }
    }
}
#endif
