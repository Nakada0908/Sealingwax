using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxHeadShapeKind : byte
    {
        Circle = 0,
        Ellipse = 1,
        Square = 2,
        Hexagon = 3,
        Custom = 4,
    }

    internal sealed class WaxHeadOutline
    {
        internal const int SampleCount = 64;
        internal const int PackedVectorCount = SampleCount / 4;
        internal const float PatternOutlineMarginMm = 1.0f;
        internal const float MinDerivedRadiusMm = 2.0f;
        private const float TwoPi = 2f * Mathf.PI;
        private const float Sqrt3 = 1.7320508075688772f;
        private const float CircularMinMaxRatio = 0.92f;
        private const float CircularSpanThresholdMm = 0.25f;

        private enum AnalyticKind : byte
        {
            None = 0,
            Ellipse = 1,
            RoundedSquare = 2,
            RegularHexagon = 3,
        }

        internal static readonly WaxHeadOutline DefaultCircle = Circle(WaxFluidSimulation.StampRadius);

        private readonly float[] radii;
        private readonly Vector4[] packed;
        private readonly AnalyticKind analyticKind;
        private readonly float paramA;
        private readonly float paramB;
        private readonly float paramC;

        internal bool IsCircle { get; }
        internal WaxHeadShapeKind ShapeKind { get; }
        internal float MinRadius { get; }
        internal float MaxRadius { get; }
        internal Vector4[] Packed => packed;
        internal float this[int index] => radii[index];

        internal WaxHeadOutline(float[] samples, bool isCircle)
            : this(samples, isCircle, AnalyticKind.None, 0f, 0f, 0f, null, null)
        {
        }

        private WaxHeadOutline(float[] samples, bool isCircle, AnalyticKind analyticKind,
            float paramA, float paramB, float paramC, float? exactMinRadius, float? exactMaxRadius)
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
            MinRadius = exactMinRadius ?? min;
            MaxRadius = exactMaxRadius ?? max;
            IsCircle = isCircle;
            this.analyticKind = isCircle ? AnalyticKind.None : analyticKind;
            ShapeKind = isCircle
                ? WaxHeadShapeKind.Circle
                : analyticKind switch
                {
                    AnalyticKind.Ellipse => WaxHeadShapeKind.Ellipse,
                    AnalyticKind.RoundedSquare => WaxHeadShapeKind.Square,
                    AnalyticKind.RegularHexagon => WaxHeadShapeKind.Hexagon,
                    _ => WaxHeadShapeKind.Custom,
                };
            this.paramA = paramA;
            this.paramB = paramB;
            this.paramC = paramC;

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
            float sqrMag = local.sqrMagnitude;
            if (sqrMag <= 1e-12f) return radii[0];
            if (analyticKind != AnalyticKind.None)
            {
                float invLen = 1f / Mathf.Sqrt(sqrMag);
                return EvaluateAnalytic(local.x * invLen, local.y * invLen);
            }
            return SampleAngle(Mathf.Atan2(local.y, local.x));
        }

        internal float SampleAngle(float radians)
        {
            if (IsCircle) return radii[0];
            if (analyticKind != AnalyticKind.None)
                return EvaluateAnalytic(Mathf.Cos(radians), Mathf.Sin(radians));
            float u = radians / TwoPi;
            u -= Mathf.Floor(u);
            float s = u * SampleCount;
            int i0 = ((int)s) & (SampleCount - 1);
            int i1 = (i0 + 1) & (SampleCount - 1);
            return Mathf.Lerp(radii[i0], radii[i1], s - Mathf.Floor(s));
        }

        private float EvaluateAnalytic(float cosTheta, float sinTheta) => analyticKind switch
        {
            AnalyticKind.Ellipse => EvaluateEllipse(cosTheta, sinTheta, paramA, paramB),
            AnalyticKind.RoundedSquare => EvaluateRoundedSquare(cosTheta, sinTheta, paramA, paramB, paramC),
            AnalyticKind.RegularHexagon => EvaluateRegularHexagon(cosTheta, sinTheta, paramA, paramB, paramC),
            _ => radii[0],
        };

        private static float EvaluateEllipse(float cosTheta, float sinTheta, float semiAxisX, float semiAxisZ)
        {
            float bx = semiAxisZ * cosTheta;
            float az = semiAxisX * sinTheta;
            return (semiAxisX * semiAxisZ) / Mathf.Sqrt(bx * bx + az * az);
        }

        private static float EvaluateRoundedSquare(float cosTheta, float sinTheta,
            float halfWidth, float cornerRadius, float flatHalf)
        {
            float u = Mathf.Abs(cosTheta);
            float v = Mathf.Abs(sinTheta);
            float m = Mathf.Max(u, v);
            float n = Mathf.Min(u, v);
            float rBox = halfWidth / m;
            if (rBox * n <= flatHalf)
                return rBox;
            float diff = u - v;
            float disc = Mathf.Max(0f, cornerRadius * cornerRadius - flatHalf * flatHalf * diff * diff);
            return flatHalf * (u + v) + Mathf.Sqrt(disc);
        }

        private static float EvaluateRegularHexagon(float cosTheta, float sinTheta,
            float apothem, float cosRot, float sinRot)
        {
            float cx = Mathf.Abs(cosTheta * cosRot + sinTheta * sinRot);
            float sz = Mathf.Abs(sinTheta * cosRot - cosTheta * sinRot);
            float denom = Mathf.Max(sz, 0.5f * (Sqrt3 * cx + sz));
            return apothem / denom;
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
                samples[i] = EvaluateEllipse(Mathf.Cos(theta), Mathf.Sin(theta), semiAxisX, semiAxisZ);
            }
            return new WaxHeadOutline(
                samples,
                isCircle: Mathf.Approximately(semiAxisX, semiAxisZ),
                AnalyticKind.Ellipse,
                semiAxisX,
                semiAxisZ,
                0f,
                Mathf.Min(semiAxisX, semiAxisZ),
                Mathf.Max(semiAxisX, semiAxisZ));
        }

        internal static WaxHeadOutline RoundedSquare(float halfWidth, float cornerRadius)
        {
            float c = Mathf.Clamp(cornerRadius, 0f, halfWidth);
            float s = halfWidth - c;
            var samples = new float[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                float theta = TwoPi * i / SampleCount;
                samples[i] = EvaluateRoundedSquare(Mathf.Cos(theta), Mathf.Sin(theta), halfWidth, c, s);
            }
            return new WaxHeadOutline(
                samples,
                isCircle: false,
                AnalyticKind.RoundedSquare,
                halfWidth,
                c,
                s,
                halfWidth,
                s * Mathf.Sqrt(2f) + c);
        }

        internal static WaxHeadOutline RegularHexagon(float apothem, float rotationRadians = 0f)
        {
            float cosRot = Mathf.Cos(rotationRadians);
            float sinRot = Mathf.Sin(rotationRadians);
            var samples = new float[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                float theta = TwoPi * i / SampleCount;
                samples[i] = EvaluateRegularHexagon(Mathf.Cos(theta), Mathf.Sin(theta), apothem, cosRot, sinRot);
            }
            return new WaxHeadOutline(
                samples,
                isCircle: false,
                AnalyticKind.RegularHexagon,
                apothem,
                cosRot,
                sinRot,
                apothem,
                apothem * (2f / Sqrt3));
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
