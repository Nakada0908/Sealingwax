using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // Each coating supplies a shape and a tint. The default value clears both shader vectors.
    internal readonly struct WaxCoatingVectors
    {
        private readonly Vector4 shape;
        private readonly Vector4 tint;

        internal WaxCoatingVectors(Vector4 shape, Vector4 tint)
        {
            this.shape = shape;
            this.tint = tint;
        }

        internal void ApplyTo(MaterialPropertyBlock properties, int shapeProperty, int tintProperty)
        {
            properties.SetVector(shapeProperty, shape);
            properties.SetVector(tintProperty, tint);
        }
    }

    internal enum WaxPowderColor { Ivory, Gold, Blue }

    internal readonly struct WaxPowderCoating
    {
        internal const float MinRadius = 2f;
        internal const float MaxRadius = 20f;
        internal const float DefaultRadius = 8f;
        private const float EdgeWidth = 0.65f; // mm, feathered inside the selected radius.

        internal readonly WaxPowderColor Color;
        internal readonly Vector2 Center;
        internal readonly float Radius;

        internal WaxPowderCoating(WaxPowderColor color, Vector2 center, float radius)
        {
            Color = color;
            Center = center;
            Radius = Mathf.Clamp(radius, MinRadius, MaxRadius);
        }

        internal WaxCoatingVectors ShaderVectors
        {
            get
            {
                float inner = Radius - EdgeWidth;
                var brush = new Vector4(Center.x, Center.y, inner * inner, Radius * Radius);
                return new WaxCoatingVectors(brush, Tint);
            }
        }

        private Vector4 Tint => Color switch
        {
            WaxPowderColor.Gold => new Vector4(0.87f, 0.58f, 0.20f, 0f),
            WaxPowderColor.Blue => new Vector4(0.21f, 0.52f, 0.84f, 0f),
            _ => new Vector4(0.87f, 0.81f, 0.68f, 0f)
        };
    }

    internal enum WaxPenColor { Gold, Ivory, Blue }
    internal enum WaxPenMode { Freehand, AutoTrace }
    internal enum WaxPenPattern { StraightGroove, StampHeightfield }
    internal enum WaxPenTarget { Pattern, Rim, Both, None }

    internal readonly struct WaxPenCoating
    {
        internal const float MinHeightTolerance = 0.10f; // mm below the raised top
        internal const float MaxHeightTolerance = 0.50f;
        internal const float DefaultHeightTolerance = 0.40f;

        internal readonly WaxPenColor Color;
        internal readonly WaxPenPattern Pattern;
        internal readonly WaxPenTarget Target;
        internal readonly float Offset;
        internal readonly float Tilt;
        internal readonly float Width;
        internal readonly float MinimumHeight;
        internal readonly Texture2D Heightfield;

        private WaxPenCoating(WaxPenColor color, WaxPenPattern pattern, WaxPenTarget target,
            float offset, float tilt, float width, float minimumHeight, Texture2D heightfield)
        {
            Color = color;
            Pattern = pattern;
            Target = target;
            Offset = offset;
            Tilt = tilt;
            Width = width;
            MinimumHeight = minimumHeight;
            Heightfield = heightfield;
        }

        internal static WaxPenCoating ReadImprint(WaxFluidSimulation fluid, WaxPenColor color, WaxPenPattern pattern,
            float offset, float tilt, float stampHeight, float heightTolerance, WaxPenTarget target = WaxPenTarget.Pattern,
            Texture2D heightfield = null, float maximumRecessDepth = WaxFluidSimulation.GrooveDepth)
        {
            var profile = WaxImprintProfile.Read(fluid, offset, tilt);
            // The default density crossing is near the outer particle centers. If the ridge
            // is too incomplete to measure, keep the pen at the designed top of the imprint.
            bool usesHeightfield = pattern == WaxPenPattern.StampHeightfield;
            float recessDepth = usesHeightfield ? maximumRecessDepth : WaxFluidSimulation.GrooveDepth;
            float top = profile.RaisedTop ?? (stampHeight + recessDepth - fluid.CollisionRadius);
            float minimumHeight = top - Mathf.Clamp(heightTolerance, MinHeightTolerance, MaxHeightTolerance);
            return new WaxPenCoating(color, pattern, target, offset, tilt, fluid.GrooveWidth, minimumHeight,
                usesHeightfield ? heightfield : null);
        }

        internal WaxCoatingVectors ShaderVectors
        {
            get
            {
                bool hasPattern = Pattern == WaxPenPattern.StraightGroove
                    || (Pattern == WaxPenPattern.StampHeightfield && Heightfield != null);
                bool tracePattern = hasPattern
                    && (Target == WaxPenTarget.Pattern || Target == WaxPenTarget.Both);
                bool traceRim = Target == WaxPenTarget.Rim || Target == WaxPenTarget.Both;
                if (!tracePattern && !traceRim) return default;

                // Zero width disables the pattern. A negative squared radius enables the rim.
                const float radiusSquared = WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;
                var trace = new Vector4(Offset, Mathf.Tan(Tilt), MinimumHeight, tracePattern ? Width * 0.5f : 0f);
                return new WaxCoatingVectors(trace, Tint(traceRim ? -radiusSquared : radiusSquared));
            }
        }

        internal static Vector3 ColorRgb(WaxPenColor color) => color switch
        {
            WaxPenColor.Ivory => new Vector3(0.94f, 0.89f, 0.76f),
            WaxPenColor.Blue => new Vector3(0.14f, 0.46f, 0.92f),
            _ => new Vector3(0.98f, 0.68f, 0.24f)
        };

        private Vector4 Tint(float signedRadiusSquared)
        {
            Vector3 rgb = ColorRgb(Color);
            return new Vector4(rgb.x, rgb.y, rgb.z, signedRadiusSquared);
        }
    }

    // Seal-local premultiplied linear RGBA coating texture for freehand pen strokes (no UAV, shader SRV only).
    internal sealed class WaxFreehandPenLayer : IDisposable
    {
        internal const int Resolution = 512;
        internal const float HalfExtent = 25f; // mm from seal origin (50 mm span; texel ~0.098 mm << 0.375 mm voxel).
        internal const float Extent = HalfExtent * 2f;
        internal const float TexelSize = Extent / Resolution;
        internal const float MinRadius = 0.15f; // mm
        internal const float MaxRadius = 5.0f; // mm
        internal const float DefaultRadius = 1.2f; // mm

        private Texture2D texture;
        private Color[] pixels;

        internal Vector2 Origin { get; private set; }
        internal bool HasStrokes { get; private set; }
        internal Texture2D Texture => texture;
        internal Vector4 ShaderBounds => HasStrokes && texture != null
            ? new Vector4(Origin.x, Origin.y, 1f / Extent, 1f)
            : Vector4.zero;

        internal void SetOrigin(Vector2 origin)
        {
            if (!HasStrokes) Origin = origin;
        }

        internal void PaintSegment(Vector2 startWorldXZ, Vector2 endWorldXZ, float radius, WaxPenColor color,
            WaxFreehandSurfacePicker surfacePicker = null, float minimumHeight = 0f)
        {
            float clampedRadius = Mathf.Clamp(radius, MinRadius, MaxRadius);
            Vector2 a = startWorldXZ - Origin;
            Vector2 b = endWorldXZ - Origin;
            float minX = Mathf.Min(a.x, b.x) - clampedRadius;
            float maxX = Mathf.Max(a.x, b.x) + clampedRadius;
            float minZ = Mathf.Min(a.y, b.y) - clampedRadius;
            float maxZ = Mathf.Max(a.y, b.y) + clampedRadius;
            if (maxX < -HalfExtent || minX > HalfExtent || maxZ < -HalfExtent || minZ > HalfExtent) return;

            int ixMin = Mathf.Max(0, Mathf.FloorToInt((minX + HalfExtent) / TexelSize));
            int ixMax = Mathf.Min(Resolution - 1, Mathf.CeilToInt((maxX + HalfExtent) / TexelSize));
            int izMin = Mathf.Max(0, Mathf.FloorToInt((minZ + HalfExtent) / TexelSize));
            int izMax = Mathf.Min(Resolution - 1, Mathf.CeilToInt((maxZ + HalfExtent) / TexelSize));
            if (ixMin > ixMax || izMin > izMax) return;

            EnsureAllocated();
            NativeArray<Color32> raw = texture.GetRawTextureData<Color32>();
            Vector3 rgb = WaxPenCoating.ColorRgb(color);
            Vector2 ab = b - a;
            float abLenSq = Vector2.Dot(ab, ab);
            float feather = Mathf.Max(TexelSize * 1.5f, Mathf.Min(0.22f, clampedRadius * 0.25f));
            float innerRadius = Mathf.Max(0f, clampedRadius - feather);
            float radiusSq = clampedRadius * clampedRadius;
            bool modified = false;

            for (int iz = izMin; iz <= izMax; iz++)
            {
                float localZ = (iz + 0.5f) * TexelSize - HalfExtent;
                int rowOffset = iz * Resolution;
                for (int ix = ixMin; ix <= ixMax; ix++)
                {
                    float localX = (ix + 0.5f) * TexelSize - HalfExtent;
                    float dx = localX - a.x;
                    float dz = localZ - a.y;
                    float t = abLenSq > 1e-8f ? Mathf.Clamp01((dx * ab.x + dz * ab.y) / abLenSq) : 0f;
                    float cx = dx - ab.x * t;
                    float cz = dz - ab.y * t;
                    float distSq = cx * cx + cz * cz;
                    if (distSq >= radiusSq) continue;

                    float dist = Mathf.Sqrt(distSq);
                    float srcA = dist <= innerRadius ? 1f : 1f - SmoothStep(innerRadius, clampedRadius, dist);
                    if (surfacePicker != null)
                    {
                        float height = surfacePicker.SampleHeight(Origin.x + localX, Origin.y + localZ);
                        if (height <= 0f) continue;
                        srcA *= SmoothStep(minimumHeight - 0.05f, minimumHeight + 0.05f, height);
                    }
                    if (srcA <= 0f) continue;

                    int index = rowOffset + ix;
                    Color dst = pixels[index];
                    float inv = 1f - srcA;
                    // Premultiplied Source-Over avoids dark bilinear fringes and supports smooth recoloring.
                    float outR = rgb.x * srcA + dst.r * inv;
                    float outG = rgb.y * srcA + dst.g * inv;
                    float outB = rgb.z * srcA + dst.b * inv;
                    float outA = srcA + dst.a * inv;
                    pixels[index] = new Color(outR, outG, outB, outA);
                    raw[index] = new Color32(ToByte(outR), ToByte(outG), ToByte(outB), ToByte(outA));
                    modified = true;
                }
            }

            if (modified)
            {
                HasStrokes = true;
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            }
        }

        internal bool CompositeTrace(NativeArray<Color32> trace)
        {
            if (trace.Length != Resolution * Resolution) return false;
            EnsureAllocated();
            NativeArray<Color32> raw = texture.GetRawTextureData<Color32>();
            bool modified = false;
            for (int i = 0; i < trace.Length; i++)
            {
                Color32 src = trace[i];
                if (src.a == 0) continue;
                float alpha = src.a / 255f;
                Color dst = pixels[i];
                float inv = 1f - alpha;
                float r = src.r / 255f + dst.r * inv;
                float g = src.g / 255f + dst.g * inv;
                float b = src.b / 255f + dst.b * inv;
                float a = alpha + dst.a * inv;
                pixels[i] = new Color(r, g, b, a);
                raw[i] = new Color32(ToByte(r), ToByte(g), ToByte(b), ToByte(a));
                modified = true;
            }
            if (!modified) return true;
            HasStrokes = true;
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return true;
        }

        internal void Clear()
        {
            HasStrokes = false;
            if (pixels != null) Array.Clear(pixels, 0, pixels.Length);
            if (texture != null)
            {
                NativeArray<Color32> raw = texture.GetRawTextureData<Color32>();
                for (int i = 0; i < raw.Length; i++) raw[i] = default;
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            }
        }

        public void Dispose()
        {
            HasStrokes = false;
            pixels = null;
            if (texture != null)
            {
                CoreUtils.Destroy(texture);
                texture = null;
            }
        }

        private void EnsureAllocated()
        {
            if (texture != null && pixels != null) return;
            pixels = new Color[Resolution * Resolution];
            texture = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, mipChain: false, linear: true)
            {
                name = "WaxFreehandPenLayer",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            NativeArray<Color32> raw = texture.GetRawTextureData<Color32>();
            for (int i = 0; i < raw.Length; i++) raw[i] = default;
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float span = edge1 - edge0;
            if (span <= 1e-6f) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / span);
            return t * t * (3f - 2f * t);
        }

        private static byte ToByte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value * 255f), 0, 255);
    }

    // Cached CPU heightmap of the solidified seal for parallax-free ray projection in oblique camera views.
    internal sealed class WaxFreehandSurfacePicker
    {
        private const int GridSize = 128;
        private const float HalfExtent = WaxFreehandPenLayer.HalfExtent;
        private const float Extent = WaxFreehandPenLayer.Extent;
        private const float CellSize = Extent / GridSize;

        private float[] heights;
        private Vector4[] readbackBuffer;
        private Vector2 origin;
        private float maxHeight;
        private float highestSurfaceHeight;
        private float fallbackHeight;

        internal bool IsValid { get; private set; }
        internal float MaximumSurfaceHeight => IsValid ? highestSurfaceHeight : 0f;

        internal void Invalidate() => IsValid = false;

        internal void Build(WaxFluidSimulation fluid, Vector2 originXZ, float referenceHeight, float particleRadius)
        {
            origin = originXZ;
            fallbackHeight = referenceHeight;
            maxHeight = Mathf.Max(referenceHeight, 1f) + 0.5f;
            if (fluid == null || fluid.Count <= 0 || fluid.Positions == null)
            {
                IsValid = false;
                return;
            }

            heights ??= new float[GridSize * GridSize];
            for (int i = 0; i < heights.Length; i++) heights[i] = -1f;

            int count = fluid.Count;
            if (readbackBuffer == null || readbackBuffer.Length < count)
                readbackBuffer = new Vector4[count];
            fluid.Positions.GetData(readbackBuffer, 0, 0, count);

            float splatRadius = particleRadius * 1.2f;
            float splatRadiusSq = splatRadius * splatRadius;
            float highest = 0f;
            for (int i = 0; i < count; i++)
            {
                Vector4 p = readbackBuffer[i];
                float localX = p.x - originXZ.x;
                float localZ = p.z - originXZ.y;
                if (localX < -HalfExtent - splatRadius || localX > HalfExtent + splatRadius
                    || localZ < -HalfExtent - splatRadius || localZ > HalfExtent + splatRadius)
                    continue;

                float top = p.y + particleRadius;
                if (top > highest) highest = top;

                int ixMin = Mathf.Max(0, Mathf.FloorToInt((localX - splatRadius + HalfExtent) / CellSize));
                int ixMax = Mathf.Min(GridSize - 1, Mathf.CeilToInt((localX + splatRadius + HalfExtent) / CellSize));
                int izMin = Mathf.Max(0, Mathf.FloorToInt((localZ - splatRadius + HalfExtent) / CellSize));
                int izMax = Mathf.Min(GridSize - 1, Mathf.CeilToInt((localZ + splatRadius + HalfExtent) / CellSize));
                for (int iz = izMin; iz <= izMax; iz++)
                {
                    float cz = (iz + 0.5f) * CellSize - HalfExtent - localZ;
                    int row = iz * GridSize;
                    for (int ix = ixMin; ix <= ixMax; ix++)
                    {
                        float cx = (ix + 0.5f) * CellSize - HalfExtent - localX;
                        if (cx * cx + cz * cz > splatRadiusSq) continue;
                        int idx = row + ix;
                        if (top > heights[idx]) heights[idx] = top;
                    }
                }
            }

            highestSurfaceHeight = highest;
            maxHeight = Mathf.Max(referenceHeight, highest) + 0.5f;
            IsValid = true;
        }

        internal bool TryProject(Ray ray, out Vector2 worldXZ)
        {
            Vector3 o = ray.origin;
            Vector3 d = ray.direction;
            if (d.x * d.x + d.z * d.z < 1e-8f)
            {
                worldXZ = new Vector2(o.x, o.z);
                return true;
            }

            if (IsValid && TryIntersectBox(o, d, out float tEntry, out float tExit))
            {
                const float Step = 0.25f;
                float tStart = Mathf.Max(0f, tEntry);
                float prevT = tStart;
                for (float t = tStart; t <= tExit + Step * 0.5f; t += Step)
                {
                    float sampleT = Mathf.Min(t, tExit);
                    Vector3 p = o + d * sampleT;
                    float surfaceY = SampleHeight(p.x, p.z);
                    if (surfaceY > 0f && p.y <= surfaceY)
                    {
                        float lo = prevT;
                        float hi = sampleT;
                        for (int iter = 0; iter < 6; iter++)
                        {
                            float mid = 0.5f * (lo + hi);
                            Vector3 mp = o + d * mid;
                            float mh = SampleHeight(mp.x, mp.z);
                            if (mh > 0f && mp.y <= mh) hi = mid;
                            else lo = mid;
                        }
                        Vector3 hit = o + d * hi;
                        worldXZ = new Vector2(hit.x, hit.z);
                        return true;
                    }
                    prevT = sampleT;
                }
            }

            if (Mathf.Abs(d.y) <= 1e-6f)
            {
                worldXZ = default;
                return false;
            }
            float planeT = (fallbackHeight - o.y) / d.y;
            if (planeT < 0f)
            {
                worldXZ = default;
                return false;
            }
            Vector3 planeHit = o + d * planeT;
            worldXZ = new Vector2(planeHit.x, planeHit.z);
            return true;
        }

        internal float SampleHeight(float worldX, float worldZ)
        {
            if (!IsValid) return -1f;
            float fx = (worldX - origin.x + HalfExtent) / CellSize - 0.5f;
            float fz = (worldZ - origin.y + HalfExtent) / CellSize - 0.5f;
            if (fx < -0.5f || fx > GridSize - 0.5f || fz < -0.5f || fz > GridSize - 0.5f) return -1f;

            int x0 = Mathf.Clamp(Mathf.FloorToInt(fx), 0, GridSize - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt(fz), 0, GridSize - 1);
            int x1 = Mathf.Min(x0 + 1, GridSize - 1);
            int z1 = Mathf.Min(z0 + 1, GridSize - 1);
            float tx = Mathf.Clamp01(fx - x0);
            float tz = Mathf.Clamp01(fz - z0);

            float sum = 0f;
            float weight = 0f;
            Accumulate(z0 * GridSize + x0, (1f - tx) * (1f - tz), ref sum, ref weight);
            Accumulate(z0 * GridSize + x1, tx * (1f - tz), ref sum, ref weight);
            Accumulate(z1 * GridSize + x0, (1f - tx) * tz, ref sum, ref weight);
            Accumulate(z1 * GridSize + x1, tx * tz, ref sum, ref weight);
            return weight > 0f ? sum / weight : -1f;
        }

        private void Accumulate(int index, float w, ref float sum, ref float weight)
        {
            float h = heights[index];
            if (h > 0f && w > 0f)
            {
                sum += h * w;
                weight += w;
            }
        }

        private bool TryIntersectBox(Vector3 o, Vector3 d, out float tEntry, out float tExit)
        {
            tEntry = float.NegativeInfinity;
            tExit = float.PositiveInfinity;
            return IntersectSlab(o.x, d.x, origin.x - HalfExtent, origin.x + HalfExtent, ref tEntry, ref tExit)
                && IntersectSlab(o.y, d.y, 0f, maxHeight, ref tEntry, ref tExit)
                && IntersectSlab(o.z, d.z, origin.y - HalfExtent, origin.y + HalfExtent, ref tEntry, ref tExit)
                && tExit >= 0f;
        }

        private static bool IntersectSlab(float origin, float dir, float min, float max,
            ref float tEntry, ref float tExit)
        {
            if (Mathf.Abs(dir) < 1e-6f) return origin >= min && origin <= max;
            float inv = 1f / dir;
            float t0 = (min - origin) * inv;
            float t1 = (max - origin) * inv;
            if (t0 > t1) (t0, t1) = (t1, t0);
            if (t0 > tEntry) tEntry = t0;
            if (t1 < tExit) tExit = t1;
            return tEntry <= tExit;
        }
    }
}
