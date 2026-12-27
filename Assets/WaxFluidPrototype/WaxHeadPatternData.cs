using UnityEngine;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadPatternData
    {
        internal const int BakeSize = 1024;
        internal const float PatternMaxDepthMm = 0.60f; // 暫定。既存の雪柄テストと同じ深さ

        internal static ushort[] ConvertBakeLuminance(byte[] luminance)
        {
            if (luminance == null || luminance.Length != BakeSize * BakeSize) return null;

            const int size = WaxStampHeightfield.Size;
            var pixels = new ushort[size * size];
            const float invBlock = 1f / (4f * 255f);

            for (int z = 0; z < size; z++)
            {
                int srcY = (size - 1 - z) * 2;
                int row0 = srcY * BakeSize;
                int row1 = (srcY + 1) * BakeSize;
                int dstRow = z * size;
                for (int x = 0; x < size; x++)
                {
                    int srcX = x * 2;
                    int depthSum = (255 - luminance[row0 + srcX])
                        + (255 - luminance[row0 + srcX + 1])
                        + (255 - luminance[row1 + srcX])
                        + (255 - luminance[row1 + srcX + 1]);
                    float depthMm = depthSum * invBlock * PatternMaxDepthMm;
                    pixels[dstRow + x] = (ushort)Mathf.Clamp(
                        Mathf.RoundToInt(depthMm / WaxStampHeightfield.DepthUnit), 0, ushort.MaxValue);
                }
            }

            return pixels;
        }
    }
}
