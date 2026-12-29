using UnityEngine;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadPreviewData
    {
        internal const int PreviewSize = 96;
        private const int BakeSize = WaxHeadPatternData.BakeSize;
        private const float MinIconExtentMm = 15.5f;
        private const float IconExtentPaddingMm = 0.5f;

        internal static byte[] BuildColours(byte[] luminance1024)
        {
            if (luminance1024 == null || luminance1024.Length != BakeSize * BakeSize) return null;
            return BuildCircle(PreviewSize / 2f, luminance1024);
        }

        internal static byte[] BuildSwatch(float diameterMm)
        {
            // 大ヘッドの直径30mmをプレビューの幅に合わせる。
            return BuildCircle(PreviewSize * diameterMm / 60f, null);
        }

        internal static byte[] BuildOutlineSwatch(WaxHeadOutline outline)
        {
            if (outline == null || outline.IsCircle)
                return BuildSwatch(outline != null ? outline.MaxRadius * 2f : 25f);

            const float mmPerPixel = 30f / PreviewSize;
            var colours = new byte[PreviewSize * PreviewSize * 3];
            for (int y = 0; y < PreviewSize; y++)
            {
                float dz = -(y + 0.5f - PreviewSize / 2f) * mmPerPixel;
                for (int x = 0; x < PreviewSize; x++)
                {
                    float dx = (x + 0.5f - PreviewSize / 2f) * mmPerPixel;
                    int offset = (y * PreviewSize + x) * 3;
                    float limit = outline.Sample(new UnityEngine.Vector2(dx, dz));
                    if (dx * dx + dz * dz > limit * limit)
                    {
                        colours[offset] = colours[offset + 1] = colours[offset + 2] = 224;
                        continue;
                    }
                    colours[offset] = 158;
                    colours[offset + 1] = 26;
                    colours[offset + 2] = 31;
                }
            }
            return colours;
        }

        private static byte[] BuildCircle(float radius, byte[] luminance)
        {
            var colours = new byte[PreviewSize * PreviewSize * 3];
            for (int y = 0; y < PreviewSize; y++)
            {
                float dy = y + 0.5f - PreviewSize / 2f;
                for (int x = 0; x < PreviewSize; x++)
                {
                    float dx = x + 0.5f - PreviewSize / 2f;
                    int offset = (y * PreviewSize + x) * 3;
                    if (dx * dx + dy * dy > radius * radius)
                    {
                        colours[offset] = colours[offset + 1] = colours[offset + 2] = 224;
                        continue;
                    }

                    float depth = luminance == null ? 0f : 1f - AverageLuminance(luminance, x, y) / 255f;
                    float brightness = 1f - 0.65f * depth;
                    colours[offset] = (byte)(158 * brightness);
                    colours[offset + 1] = (byte)(26 * brightness);
                    colours[offset + 2] = (byte)(31 * brightness);
                }
            }
            return colours;
        }

        internal static byte[] BuildIconRgba(WaxHeadDefinition head, byte[] luminance1024)
        {
            if (head == null || !(head.RadiusMm > 0f)) return null;
            if (luminance1024 != null && luminance1024.Length != BakeSize * BakeSize) return null;

            WaxHeadOutline outline = head.Outline ?? WaxHeadOutline.Circle(head.RadiusMm);
            float maxExtent = Mathf.Max(MinIconExtentMm, outline.MaxRadius + IconExtentPaddingMm);
            float mmPerPixel = (maxExtent * 2f) / PreviewSize;
            float half = PreviewSize * 0.5f;
            float patternRadius = WaxStampHeightfield.Radius;
            float halfPixel = 0.5f * mmPerPixel;
            float invScale = 0.5f / patternRadius;

            const int pixelCount = PreviewSize * PreviewSize;
            var alpha = new float[pixelCount];
            var edgeDists = new float[pixelCount];
            var patternHeight = new float[pixelCount];
            var totalHeight = new float[pixelCount];

            for (int y = 0; y < PreviewSize; y++)
            {
                float dz = -(y + 0.5f - half) * mmPerPixel;
                int rowOffset = y * PreviewSize;
                for (int x = 0; x < PreviewSize; x++)
                {
                    float dx = (x + 0.5f - half) * mmPerPixel;
                    int idx = rowOffset + x;
                    float r = Mathf.Sqrt(dx * dx + dz * dz);
                    float limit = outline.Sample(new Vector2(dx, dz));
                    float edgeDist = limit - r;
                    edgeDists[idx] = edgeDist;
                    alpha[idx] = Mathf.Clamp01(edgeDist / (mmPerPixel * 1.2f) + 0.5f);

                    float patH = 0f;
                    if (luminance1024 != null)
                    {
                        float u0 = (dx - halfPixel) * invScale + 0.5f;
                        float u1 = (dx + halfPixel) * invScale + 0.5f;
                        float v0 = (-(dz + halfPixel)) * invScale + 0.5f;
                        float v1 = (-(dz - halfPixel)) * invScale + 0.5f;
                        if (u1 > 0f && u0 < 1f && v1 > 0f && v0 < 1f)
                        {
                            int left = Mathf.Clamp(Mathf.FloorToInt(u0 * BakeSize), 0, BakeSize - 1);
                            int right = Mathf.Clamp(Mathf.CeilToInt(u1 * BakeSize), left + 1, BakeSize);
                            int top = Mathf.Clamp(Mathf.FloorToInt(v0 * BakeSize), 0, BakeSize - 1);
                            int bottom = Mathf.Clamp(Mathf.CeilToInt(v1 * BakeSize), top + 1, BakeSize);
                            int sum = 0;
                            int minLum = 255;
                            int count = 0;
                            for (int row = top; row < bottom; row++)
                            {
                                int srcRow = row * BakeSize;
                                for (int col = left; col < right; col++)
                                {
                                    int lum = luminance1024[srcRow + col];
                                    sum += lum;
                                    if (lum < minLum) minLum = lum;
                                    count++;
                                }
                            }
                            if (count > 0)
                            {
                                float avgDepth = 1f - (sum / (float)count) / 255f;
                                float maxDepth = 1f - minLum / 255f;
                                patH = 0.55f * avgDepth + 0.45f * maxDepth;
                            }
                        }
                    }

                    patternHeight[idx] = patH;
                    float rim = SmoothStep(0f, 0.55f, edgeDist) * (1f - SmoothStep(0.55f, 1.55f, edgeDist));
                    totalHeight[idx] = Mathf.Clamp01(Mathf.Max(patH, 0.35f * rim));
                }
            }

            // 左上光源（画面座標：右 +X・下 +Y・手前 +Z）
            const float lx = -0.55f;
            const float ly = -0.65f;
            const float lz = 0.85f;
            float invLightLen = 1f / Mathf.Sqrt(lx * lx + ly * ly + lz * lz);
            float lightX = lx * invLightLen;
            float lightY = ly * invLightLen;
            float lightZ = lz * invLightLen;

            var rgba = new byte[pixelCount * 4];
            for (int y = 0; y < PreviewSize; y++)
            {
                int rowOffset = y * PreviewSize;
                int yUp = y > 0 ? y - 1 : y;
                int yDown = y < PreviewSize - 1 ? y + 1 : y;
                for (int x = 0; x < PreviewSize; x++)
                {
                    int idx = rowOffset + x;
                    int dst = idx * 4;
                    float a = alpha[idx];
                    if (a <= 0f)
                    {
                        rgba[dst] = 0;
                        rgba[dst + 1] = 0;
                        rgba[dst + 2] = 0;
                        rgba[dst + 3] = 0;
                        continue;
                    }

                    int xLeft = x > 0 ? x - 1 : x;
                    int xRight = x < PreviewSize - 1 ? x + 1 : x;
                    float nx = (totalHeight[rowOffset + xLeft] - totalHeight[rowOffset + xRight]) * 2.5f;
                    float ny = (totalHeight[yUp * PreviewSize + x] - totalHeight[yDown * PreviewSize + x]) * 2.5f;
                    const float nz = 1f;
                    float invN = 1f / Mathf.Sqrt(nx * nx + ny * ny + nz * nz);
                    float diffuse = Mathf.Clamp01((nx * lightX + ny * lightY + nz * lightZ) * invN);
                    float shade = 0.72f + 0.46f * diffuse;
                    float edgeDarken = Mathf.Lerp(0.76f, 1f, SmoothStep(0f, 0.75f, edgeDists[idx]));
                    float factor = shade * edgeDarken;

                    float patBlend = 0.62f * patternHeight[idx];
                    float cr = Mathf.Lerp(142f, 236f, patBlend) * factor;
                    float cg = Mathf.Lerp(24f, 152f, patBlend) * factor;
                    float cb = Mathf.Lerp(30f, 140f, patBlend) * factor;

                    rgba[dst] = (byte)Mathf.Clamp(Mathf.RoundToInt(cr), 0, 255);
                    rgba[dst + 1] = (byte)Mathf.Clamp(Mathf.RoundToInt(cg), 0, 255);
                    rgba[dst + 2] = (byte)Mathf.Clamp(Mathf.RoundToInt(cb), 0, 255);
                    rgba[dst + 3] = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                }
            }
            return rgba;
        }

        internal static byte[] ConvertRgbToRgba(byte[] rgb24)
        {
            const int expected = PreviewSize * PreviewSize * 3;
            if (rgb24 == null || rgb24.Length != expected) return null;
            const int pixels = PreviewSize * PreviewSize;
            var rgba = new byte[pixels * 4];
            for (int i = 0; i < pixels; i++)
            {
                int src = i * 3;
                int dst = i * 4;
                rgba[dst] = rgb24[src];
                rgba[dst + 1] = rgb24[src + 1];
                rgba[dst + 2] = rgb24[src + 2];
                rgba[dst + 3] = 255;
            }
            return rgba;
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float AverageLuminance(byte[] luminance, int x, int y)
        {
            // 隣り合う画素で境界を共有し、1024行・列を重複なく分割する。
            int left = x * BakeSize / PreviewSize;
            int right = (x + 1) * BakeSize / PreviewSize;
            int top = y * BakeSize / PreviewSize;
            int bottom = (y + 1) * BakeSize / PreviewSize;
            int sum = 0;
            for (int row = top; row < bottom; row++)
                for (int column = left; column < right; column++)
                    sum += luminance[row * BakeSize + column];
            return (float)sum / ((right - left) * (bottom - top));
        }
    }
}
