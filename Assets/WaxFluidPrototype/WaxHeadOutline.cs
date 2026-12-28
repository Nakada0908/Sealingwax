using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxHeadOutline
    {
        internal const int SampleCount = 64;
        internal const int PackedVectorCount = SampleCount / 4;
        internal const float PatternOutlineMarginMm = 1.0f;
        internal const float MinDerivedRadiusMm = 2.0f;
        private const float TwoPi = 2f * Mathf.PI;
        private const float CircularMinMaxRatio = 0.92f;
        private const float CircularSpanThresholdMm = 0.25f;

        internal static readonly WaxHeadOutline DefaultCircle = Circle(WaxFluidSimulation.StampRadius);

        private readonly float[] radii;
        private readonly Vector4[] packed;

        internal bool IsCircle { get; }
        internal float MinRadius { get; }
        internal float MaxRadius { get; }
        internal Vector4[] Packed => packed;
        internal float this[int index] => radii[index];

        internal WaxHeadOutline(float[] samples, bool isCircle)
        {
            if (samples == null || samples.Length != SampleCount)
                throw new System.ArgumentException($"輪郭サンプルは {SampleCount} 要素である必要があります。", nameof(samples));

            radii = new float[SampleCount];
            float min = float.PositiveInfinity;
            float max = float.NegativeInfinity;
            for (int i = 0; i < SampleCount; i++)
            {
                float r = samples[i];
                radii[i] = r;
                if (r < min) min = r;
                if (r > max) max = r;
            }
            MinRadius = min;
            MaxRadius = max;
            IsCircle = isCircle;

            packed = new Vector4[PackedVectorCount];
            for (int i = 0; i < PackedVectorCount; i++)
            {
                int baseIndex = i * 4;
                packed[i] = new Vector4(
                    radii[baseIndex],
                    radii[baseIndex + 1],
                    radii[baseIndex + 2],
                    radii[baseIndex + 3]);
            }
        }

        internal float Sample(Vector2 local)
        {
            if (IsCircle) return radii[0];
            if (local.sqrMagnitude <= 1e-12f) return radii[0];
            return SampleAngle(Mathf.Atan2(local.y, local.x));
        }

        internal float SampleAngle(float radians)
        {
            if (IsCircle) return radii[0];
            float u = radians / TwoPi;
            u -= Mathf.Floor(u);
            float s = u * SampleCount;
            int i0 = ((int)s) & (SampleCount - 1);
            int i1 = (i0 + 1) & (SampleCount - 1);
            return Mathf.Lerp(radii[i0], radii[i1], s - Mathf.Floor(s));
        }

        internal static WaxHeadOutline Circle(float radius)
        {
            var samples = new float[SampleCount];
            for (int i = 0; i < SampleCount; i++) samples[i] = radius;
            return new WaxHeadOutline(samples, isCircle: true);
        }

        internal static WaxHeadOutline Ellipse(float semiAxisX, float semiAxisZ)
        {
            var samples = new float[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                float theta = TwoPi * i / SampleCount;
                float c = Mathf.Cos(theta);
                float s = Mathf.Sin(theta);
                float bx = semiAxisZ * c;
                float az = semiAxisX * s;
                samples[i] = (semiAxisX * semiAxisZ) / Mathf.Sqrt(bx * bx + az * az);
            }
            return new WaxHeadOutline(samples, isCircle: Mathf.Approximately(semiAxisX, semiAxisZ));
        }

        internal static WaxHeadOutline RoundedSquare(float halfWidth, float cornerRadius)
        {
            float c = Mathf.Clamp(cornerRadius, 0f, halfWidth);
            float s = halfWidth - c;
            var samples = new float[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                float theta = TwoPi * i / SampleCount;
                float u = Mathf.Abs(Mathf.Cos(theta));
                float v = Mathf.Abs(Mathf.Sin(theta));
                float m = Mathf.Max(u, v);
                float n = Mathf.Min(u, v);
                float rBox = halfWidth / m;
                if (rBox * n <= s)
                {
                    samples[i] = rBox;
                }
                else
                {
                    float diff = u - v;
                    float disc = Mathf.Max(0f, c * c - s * s * diff * diff);
                    samples[i] = s * (u + v) + Mathf.Sqrt(disc);
                }
            }
            return new WaxHeadOutline(samples, isCircle: false);
        }

        internal static WaxHeadOutline RegularHexagon(float apothem, float rotationRadians = 0f)
        {
            float sqrt3 = Mathf.Sqrt(3f);
            var samples = new float[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                float a = TwoPi * i / SampleCount - rotationRadians;
                float cx = Mathf.Abs(Mathf.Cos(a));
                float sz = Mathf.Abs(Mathf.Sin(a));
                float denom = Mathf.Max(sz, 0.5f * (sqrt3 * cx + sz));
                samples[i] = apothem / denom;
            }
            return new WaxHeadOutline(samples, isCircle: false);
        }

        internal static WaxHeadOutline FromHeightfield(Texture2D texture, float fallbackRadius = WaxStampHeightfield.Radius)
        {
            if (texture == null || !WaxStampHeightfield.IsCompatible(texture))
                return Circle(fallbackRadius);
            var pixels = texture.GetPixelData<ushort>(0);
            var copy = new ushort[pixels.Length];
            for (int i = 0; i < pixels.Length; i++) copy[i] = pixels[i];
            return FromHeightfield(copy, fallbackRadius);
        }

        internal static WaxHeadOutline FromHeightfield(ushort[] pixels, float fallbackRadius = WaxStampHeightfield.Radius)
        {
            const int size = WaxStampHeightfield.Size;
            if (pixels == null || pixels.Length != size * size)
                return Circle(fallbackRadius);

            var maxR = new float[SampleCount];
            bool anySupport = false;
            for (int z = 0; z < size; z++)
            {
                int row = z * size;
                for (int x = 0; x < size; x++)
                {
                    if (pixels[row + x] == 0) continue;
                    Vector2 local = WaxStampHeightfield.TexelCenter(x, z);
                    float r = local.magnitude;
                    if (r <= 1e-5f || r >= fallbackRadius) continue;
                    float u = Mathf.Atan2(local.y, local.x) / TwoPi;
                    u -= Mathf.Floor(u);
                    int bin = Mathf.FloorToInt(u * SampleCount + 0.5f) & (SampleCount - 1);
                    if (r > maxR[bin]) maxR[bin] = r;
                    anySupport = true;
                }
            }

            if (!anySupport) return Circle(fallbackRadius);

            int zeroCount = 0;
            float minR = float.PositiveInfinity;
            float maxAll = 0f;
            for (int i = 0; i < SampleCount; i++)
            {
                float r = maxR[i];
                if (r <= 0f)
                {
                    zeroCount++;
                }
                else
                {
                    if (r < minR) minR = r;
                    if (r > maxAll) maxAll = r;
                }
            }

            if (zeroCount == 0 && maxAll > 0f && minR / maxAll >= CircularMinMaxRatio)
                return Circle(fallbackRadius);

            // Fill empty azimuth bins by circular linear interpolation between nearest non-zero bins.
            if (zeroCount > 0)
            {
                var filled = new float[SampleCount];
                for (int i = 0; i < SampleCount; i++)
                {
                    if (maxR[i] > 0f)
                    {
                        filled[i] = maxR[i];
                        continue;
                    }
                    int leftDist = 0;
                    float leftVal = 0f;
                    for (int d = 1; d < SampleCount; d++)
                    {
                        float v = maxR[(i - d + SampleCount) & (SampleCount - 1)];
                        if (v > 0f)
                        {
                            leftDist = d;
                            leftVal = v;
                            break;
                        }
                    }
                    int rightDist = 0;
                    float rightVal = 0f;
                    for (int d = 1; d < SampleCount; d++)
                    {
                        float v = maxR[(i + d) & (SampleCount - 1)];
                        if (v > 0f)
                        {
                            rightDist = d;
                            rightVal = v;
                            break;
                        }
                    }
                    int span = leftDist + rightDist;
                    filled[i] = span > 0 ? Mathf.Lerp(leftVal, rightVal, (float)leftDist / span) : fallbackRadius;
                }
                maxR = filled;
            }

            for (int i = 0; i < SampleCount; i++)
                maxR[i] = Mathf.Clamp(maxR[i] + PatternOutlineMarginMm, MinDerivedRadiusMm, fallbackRadius);

            // Apply circular [1, 2, 1] / 4 binomial smoothing three times.
            var scratch = new float[SampleCount];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 0; i < SampleCount; i++)
                {
                    float prev = maxR[(i - 1 + SampleCount) & (SampleCount - 1)];
                    float curr = maxR[i];
                    float next = maxR[(i + 1) & (SampleCount - 1)];
                    scratch[i] = Mathf.Clamp(0.25f * (prev + 2f * curr + next), MinDerivedRadiusMm, fallbackRadius);
                }
                var tmp = maxR;
                maxR = scratch;
                scratch = tmp;
            }

            float smoothedMin = float.PositiveInfinity;
            float smoothedMax = 0f;
            for (int i = 0; i < SampleCount; i++)
            {
                if (maxR[i] < smoothedMin) smoothedMin = maxR[i];
                if (maxR[i] > smoothedMax) smoothedMax = maxR[i];
            }
            if (smoothedMax - smoothedMin < CircularSpanThresholdMm)
                return Circle(fallbackRadius);

            return new WaxHeadOutline(maxR, isCircle: false);
        }
    }
}
