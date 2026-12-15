using System;
using System.IO;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal static class WaxStampPng
    {
        internal static WaxStampBakePreview Convert(string path, float signedDepth)
        {
            // Decode the source bytes into a linear readable texture. Importer sRGB, compression,
            // max size and alpha processing must not alter the grayscale data used for engraving.
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: true);
            try
            {
                if (!ImageConversion.LoadImage(decoded, File.ReadAllBytes(path)))
                    throw new InvalidDataException("PNG の画素を読み取れません。");
                return Resample(decoded.GetPixels32(), decoded.width, decoded.height, signedDepth);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(decoded);
            }
        }

        private static WaxStampBakePreview Resample(Color32[] source, int width, int height, float signedDepth)
        {
            var result = new WaxStampBakePreview();
            var values = new float[source.Length];
            int minX = width, minZ = height, maxX = -1, maxZ = -1;
            float amplitude = Mathf.Min(Mathf.Abs(signedDepth), WaxStampHeightfield.DepthRange);
            for (int z = 0; z < height; z++)
            for (int x = 0; x < width; x++)
            {
                int index = z * width + x;
                Color32 pixel = source[index];
                // Complement in byte space to keep pure white and transparent pixels exactly flat.
                float gray = signedDepth >= 0f
                    ? (255 - pixel.r) * 0.2126f + (255 - pixel.g) * 0.7152f + (255 - pixel.b) * 0.0722f
                    : pixel.r * 0.2126f + pixel.g * 0.7152f + pixel.b * 0.0722f;
                values[index] = amplitude * gray * pixel.a / (255f * 255f);
                if (values[index] <= 0f) continue;
                minX = Mathf.Min(minX, x);
                maxX = Mathf.Max(maxX, x);
                minZ = Mathf.Min(minZ, z);
                maxZ = Mathf.Max(maxZ, z);
            }

            if (maxX < 0)
            {
                result.Warn("凹部がありません。平坦なヘッドになります。");
                return result;
            }

            var center = new Vector2((minX + maxX + 1) * 0.5f, (minZ + maxZ + 1) * 0.5f);
            float maxRadiusSquared = 0f;
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
            {
                if (values[z * width + x] <= 0f) continue;
                // Allow for one input pixel of bilinear support beyond the center.
                Vector2 extent = new(Mathf.Abs(x + 0.5f - center.x) + 1f, Mathf.Abs(z + 0.5f - center.y) + 1f);
                maxRadiusSquared = Mathf.Max(maxRadiusSquared, extent.sqrMagnitude);
            }

            float scale = (WaxStampHeightfield.FormingRadius - WaxStampHeightfield.Pitch)
                / Mathf.Sqrt(maxRadiusSquared);
            float sourcePitch = WaxStampHeightfield.Pitch / scale;
            const int size = WaxStampHeightfield.Size;
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                Vector2 local = WaxStampHeightfield.TexelCenter(x, z);
                if (local.sqrMagnitude >= WaxStampHeightfield.FormingRadius * WaxStampHeightfield.FormingRadius) continue;
                Vector2 point = center + local / scale;
                result.Depth[z * size + x] = sourcePitch > 1f ? AreaMean(point) : Bilinear(point);
            }
            return result;

            float Read(int x, int z) => x >= minX && x <= maxX && z >= minZ && z <= maxZ ? values[z * width + x] : 0f;

            float Bilinear(Vector2 point)
            {
                Vector2 sample = point - Vector2.one * 0.5f;
                int x = Mathf.FloorToInt(sample.x), z = Mathf.FloorToInt(sample.y);
                return Mathf.Lerp(Mathf.Lerp(Read(x, z), Read(x + 1, z), sample.x - x),
                    Mathf.Lerp(Read(x, z + 1), Read(x + 1, z + 1), sample.x - x), sample.y - z);
            }

            float AreaMean(Vector2 point)
            {
                Vector2 lo = point - Vector2.one * (0.5f * sourcePitch);
                Vector2 hi = point + Vector2.one * (0.5f * sourcePitch);
                float sum = 0f;
                int endZ = Mathf.Min(maxZ + 1, Mathf.CeilToInt(hi.y));
                int endX = Mathf.Min(maxX + 1, Mathf.CeilToInt(hi.x));
                for (int z = Mathf.Max(minZ, Mathf.FloorToInt(lo.y)); z < endZ; z++)
                {
                    float overlapZ = Mathf.Min(z + 1, hi.y) - Mathf.Max(z, lo.y);
                    for (int x = Mathf.Max(minX, Mathf.FloorToInt(lo.x)); x < endX; x++)
                    {
                        float overlapX = Mathf.Min(x + 1, hi.x) - Mathf.Max(x, lo.x);
                        sum += overlapZ * overlapX * values[z * width + x];
                    }
                }
                return sum / (sourcePitch * sourcePitch);
            }
        }
    }
}
