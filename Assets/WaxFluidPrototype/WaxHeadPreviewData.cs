namespace Sealingwax.Prototype
{
    internal static class WaxHeadPreviewData
    {
        internal const int PreviewSize = 96;
        private const int BakeSize = WaxHeadPatternData.BakeSize;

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
