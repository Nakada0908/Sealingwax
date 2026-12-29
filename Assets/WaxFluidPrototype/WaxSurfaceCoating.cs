using System;
using System.Collections.Generic;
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
    // Seal-local premultiplied linear RGBA coating texture for snapped and freehand pen strokes (no UAV, shader SRV only).
    internal sealed class WaxFreehandPenLayer : IDisposable
    {
        internal const int Resolution = 512;
        internal const float HalfExtent = 25f; // mm from seal origin (50 mm span; texel ~0.098 mm << 0.375 mm voxel).
        internal const float Extent = HalfExtent * 2f;
        internal const float TexelSize = Extent / Resolution;
        internal const float MinRadius = 0.15f; // mm
        internal const float MaxRadius = 5.0f; // mm
        internal const float DefaultRadius = 1.2f; // mm
        internal const float SnapRadiusMultiplier = 1.5f;

        private Texture2D texture;
        private Color[] pixels;
        private float[] strokeCoverage;
        private readonly List<int> touchedTexels = new();

        internal Vector2 Origin { get; private set; }
        internal bool HasStrokes { get; private set; }
        internal Texture2D Texture => texture;
        internal Vector4 ShaderBounds => HasStrokes && texture != null
            ? new Vector4(Origin.x, Origin.y, 1f / Extent, Resolution)
            : Vector4.zero;

        internal void SetOrigin(Vector2 origin)
        {
            if (!HasStrokes) Origin = origin;
        }

        internal void PaintSegment(Vector2 startWorldXZ, Vector2 endWorldXZ, float radius, WaxPenColor color,
            WaxFreehandSurfacePicker surfacePicker)
        {
            if (surfacePicker == null || !surfacePicker.IsValid || surfacePicker.Origin != Origin) return;
            PaintLocalSegment(startWorldXZ - Origin, endWorldXZ - Origin, radius, color, surfacePicker);
        }

        internal void PaintLocalSegment(Vector2 startLocalXZ, Vector2 endLocalXZ, float radius, WaxPenColor color,
            WaxFreehandSurfacePicker surfacePicker)
        {
            if (surfacePicker == null || !surfacePicker.IsValid) return;
            float clampedRadius = Mathf.Clamp(radius, MinRadius, MaxRadius);
            float snapDistance = clampedRadius * SnapRadiusMultiplier;
            float step = Mathf.Min(TexelSize, clampedRadius * 0.5f);
            int steps = Mathf.CeilToInt(Vector2.Distance(startLocalXZ, endLocalXZ) / step);
            Vector2Int previous = new(-1, -1);
            for (int i = 0; i <= steps; i++)
            {
                Vector2 point = steps == 0 ? startLocalXZ : Vector2.Lerp(startLocalXZ, endLocalXZ, (float)i / steps);
                Vector2 center;
                int region;
                if (surfacePicker.TrySnapToGrooveLocal(point, snapDistance, out Vector2Int snapped))
                {
                    if (snapped == previous) continue;
                    previous = snapped;
                    center = snapped;
                    region = surfacePicker.PaintRegionAt(snapped.y * Resolution + snapped.x);
                }
                else
                {
                    if (!surfacePicker.CanPaintAtLocal(point)) continue;
                    previous = new Vector2Int(-1, -1);
                    center = (point + Vector2.one * HalfExtent) / TexelSize - Vector2.one * 0.5f;
                    region = WaxFreehandSurfacePicker.Rim;
                }
                EnsureAllocated();
                AddDab(center, clampedRadius, region, surfacePicker);
            }

            if (touchedTexels.Count == 0) return;
            NativeArray<Color32> raw = texture.GetRawTextureData<Color32>();
            Vector3 rgb = ColorRgb(color);
            foreach (int index in touchedTexels)
            {
                float srcA = strokeCoverage[index];
                Color dst = pixels[index];
                float inv = 1f - srcA;
                // Premultiplied Source-Over keeps the existing color order and smooth texture edges.
                float outR = rgb.x * srcA + dst.r * inv;
                float outG = rgb.y * srcA + dst.g * inv;
                float outB = rgb.z * srcA + dst.b * inv;
                float outA = srcA + dst.a * inv;
                pixels[index] = new Color(outR, outG, outB, outA);
                raw[index] = new Color32(ToByte(outR), ToByte(outG), ToByte(outB), ToByte(outA));
                strokeCoverage[index] = 0f;
            }
            touchedTexels.Clear();
            HasStrokes = true;
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        internal Vector4 ShaderBoundsForWorldOrigin(Vector2 worldOriginXZ) => HasStrokes && texture != null
            ? new Vector4(worldOriginXZ.x, worldOriginXZ.y, 1f / Extent, Resolution)
            : Vector4.zero;

        internal Color32 SampleLocalPixel(Vector2 localXZ)
        {
            if (texture == null || !HasStrokes) return default;
            Vector2 texel = (localXZ + Vector2.one * HalfExtent) / TexelSize;
            int x = Mathf.Clamp(Mathf.FloorToInt(texel.x), 0, Resolution - 1);
            int z = Mathf.Clamp(Mathf.FloorToInt(texel.y), 0, Resolution - 1);
            return texture.GetRawTextureData<Color32>()[z * Resolution + x];
        }

        internal byte[] CopyRawPixels()
        {
            if (!HasStrokes || texture == null) return null;
            NativeArray<Color32> raw = texture.GetRawTextureData<Color32>();
            var bytes = new byte[Resolution * Resolution * 4];
            for (int i = 0; i < raw.Length; i++)
            {
                Color32 pixel = raw[i];
                int offset = i * 4;
                bytes[offset] = pixel.r;
                bytes[offset + 1] = pixel.g;
                bytes[offset + 2] = pixel.b;
                bytes[offset + 3] = pixel.a;
            }
            return bytes;
        }

        internal void LoadRawPixels(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                Clear();
                return;
            }
            const int expectedLength = Resolution * Resolution * 4;
            if (bytes.Length != expectedLength)
                throw new FormatException($"ペンレイヤーのバイト長が不正です: {bytes.Length} (expected {expectedLength})");
            EnsureAllocated();
            NativeArray<Color32> raw = texture.GetRawTextureData<Color32>();
            bool hasAny = false;
            const float inv255 = 1f / 255f;
            for (int i = 0; i < pixels.Length; i++)
            {
                int offset = i * 4;
                byte r = bytes[offset];
                byte g = bytes[offset + 1];
                byte b = bytes[offset + 2];
                byte a = bytes[offset + 3];
                if (a > 0) hasAny = true;
                raw[i] = new Color32(r, g, b, a);
                pixels[i] = new Color(r * inv255, g * inv255, b * inv255, a * inv255);
            }
            Array.Clear(strokeCoverage, 0, strokeCoverage.Length);
            touchedTexels.Clear();
            HasStrokes = hasAny;
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        private void AddDab(Vector2 center, float radius, int region, WaxFreehandSurfacePicker surfacePicker)
        {
            float reach = radius / TexelSize;
            float feather = Mathf.Max(TexelSize * 1.5f, Mathf.Min(0.22f, radius * 0.25f));
            float innerRadius = Mathf.Max(0f, radius - feather);
            float radiusSq = radius * radius;
            for (int z = Mathf.Max(0, Mathf.CeilToInt(center.y - reach));
                z <= Mathf.Min(Resolution - 1, Mathf.FloorToInt(center.y + reach)); z++)
            for (int x = Mathf.Max(0, Mathf.CeilToInt(center.x - reach));
                x <= Mathf.Min(Resolution - 1, Mathf.FloorToInt(center.x + reach)); x++)
            {
                int index = z * Resolution + x;
                if (surfacePicker.PaintRegionAt(index) != region) continue;
                float dx = (x - center.x) * TexelSize;
                float dz = (z - center.y) * TexelSize;
                float distSq = dx * dx + dz * dz;
                if (distSq >= radiusSq) continue;

                float alpha = 1f - SmoothStep(innerRadius, radius, Mathf.Sqrt(distSq));
                // Use the union of the brush dabs to avoid repeatedly compositing their feather.
                if (alpha <= strokeCoverage[index]) continue;
                if (strokeCoverage[index] == 0f) touchedTexels.Add(index);
                strokeCoverage[index] = alpha;
            }
        }

        internal static Vector3 ColorRgb(WaxPenColor color) => color switch
        {
            WaxPenColor.Ivory => new Vector3(0.94f, 0.89f, 0.76f),
            WaxPenColor.Blue => new Vector3(0.14f, 0.46f, 0.92f),
            _ => new Vector3(0.98f, 0.68f, 0.24f)
        };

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
            strokeCoverage = null;
            touchedTexels.Clear();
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
            strokeCoverage = new float[pixels.Length];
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

    // Cached CPU heightmap for ray projection and a mask for paintable surface and pen snapping.
    internal sealed class WaxFreehandSurfacePicker
    {
        internal const int GridSize = 128;
        private const float HalfExtent = WaxFreehandPenLayer.HalfExtent;
        private const float Extent = WaxFreehandPenLayer.Extent;
        private const float CellSize = Extent / GridSize;
        private const int RimAzimuthBins = 720;
        private const float RimPeakFraction = 0.5f;
        private const float RimPeakMinReliefMm = 0.05f;
        // Same recess threshold used by the former TracePen heightfield mask.
        private const float PatternDepthThreshold = 0.05f; // mm
        // Positive IDs identify connected grooves. Only the rim and labeled grooves accept paint.
        internal const int Rim = 0;
        private const int UnlabeledGroove = -1;
        private const int OutsideSurface = -2;
        private const int Land = -3;

        private float[] heights;
        private Vector4[] readbackBuffer;
        private Vector2 origin;
        private float maxHeight;
        private int[] grooveComponents;
        private readonly float[] peakRelief = new float[RimAzimuthBins];
        private float fallbackHeight;

        internal bool IsValid { get; private set; }
        internal Vector2 Origin => origin;
        internal float FallbackHeight => fallbackHeight;

        internal void Invalidate() => IsValid = false;

        internal float[] CopyHeights()
        {
            if (!IsValid || heights == null) return null;
            var copy = new float[heights.Length];
            Array.Copy(heights, copy, heights.Length);
            return copy;
        }

        internal int[] CopyPaintMask()
        {
            if (!IsValid || grooveComponents == null) return null;
            var copy = new int[grooveComponents.Length];
            Array.Copy(grooveComponents, copy, grooveComponents.Length);
            return copy;
        }

        internal void LoadLocalData(float[] localHeights, int[] paintMask, float localFallbackHeight)
        {
            const int expectedHeights = GridSize * GridSize;
            const int expectedMask = WaxFreehandPenLayer.Resolution * WaxFreehandPenLayer.Resolution;
            if (localHeights == null || localHeights.Length != expectedHeights)
                throw new FormatException($"ローカル高さ配列の長さが不正です: {localHeights?.Length ?? 0} (expected {expectedHeights})");
            if (paintMask == null || paintMask.Length != expectedMask)
                throw new FormatException($"塗布マスク配列の長さが不正です: {paintMask?.Length ?? 0} (expected {expectedMask})");

            heights ??= new float[expectedHeights];
            grooveComponents ??= new int[expectedMask];
            Array.Copy(localHeights, heights, expectedHeights);
            Array.Copy(paintMask, grooveComponents, expectedMask);

            float highest = 0f;
            for (int i = 0; i < heights.Length; i++)
                if (heights[i] > highest) highest = heights[i];

            origin = Vector2.zero;
            fallbackHeight = localFallbackHeight;
            maxHeight = Mathf.Max(localFallbackHeight, highest) + 0.5f;
            IsValid = true;
        }

        internal void Build(WaxFluidSimulation fluid, Vector2 originXZ, float referenceHeight, float particleRadius,
            Texture2D imprintHeightfield, float tiltRadians)
        {
            BuildHeights(fluid, originXZ, referenceHeight, particleRadius);
            if (IsValid)
                BuildPaintMask(fluid, imprintHeightfield, referenceHeight + particleRadius - fluid.CollisionRadius,
                    Mathf.Tan(tiltRadians));
        }

        internal void BuildHeights(WaxFluidSimulation fluid, Vector2 originXZ, float referenceHeight, float particleRadius)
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

            maxHeight = Mathf.Max(referenceHeight, highest) + 0.5f;
            IsValid = true;
        }

        private void BuildPaintMask(WaxFluidSimulation fluid, Texture2D imprintHeightfield, float landHeight, float slope)
        {
            const int resolution = WaxFreehandPenLayer.Resolution;
            const float pitch = WaxFreehandPenLayer.TexelSize;
            grooveComponents ??= new int[resolution * resolution];
            WaxFormedStamp formed = fluid.FormedStamp;
            bool hasFormedPattern = formed != null && formed.Heightfield == imprintHeightfield;
            WaxHeadOutline outline = hasFormedPattern ? formed.Outline
                : (fluid.ActiveStampOutline ?? WaxHeadOutline.DefaultCircle);
            const float radiansPerBin = 2f * Mathf.PI / RimAzimuthBins;
            for (int bin = 0; bin < RimAzimuthBins; bin++)
            {
                float angle = bin * radiansPerBin;
                var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float rimStartRadius = outline.SampleAngle(angle);
                float peak = 0f;
                for (float r = rimStartRadius; r <= HalfExtent; r += CellSize)
                {
                    Vector2 offset = dir * r;
                    float surface = SampleHeight(origin.x + offset.x, origin.y + offset.y);
                    if (surface <= 0f) continue;
                    float relief = surface - (landHeight + slope * offset.x);
                    peak = Mathf.Max(peak, relief);
                }
                peakRelief[bin] = peak;
            }

            for (int z = 0; z < resolution; z++)
            for (int x = 0; x < resolution; x++)
            {
                int index = z * resolution + x;
                var local = new Vector2((x + 0.5f) * pitch - HalfExtent, (z + 0.5f) * pitch - HalfExtent);
                float surface = SampleHeight(origin.x + local.x, origin.y + local.y);
                if (surface <= 0f)
                {
                    grooveComponents[index] = OutsideSurface;
                    continue;
                }
                float landAtX = landHeight + slope * local.x;
                float outlineRadius = outline.Sample(local);
                if (local.sqrMagnitude >= outlineRadius * outlineRadius)
                {
                    // Outside the head, use the nearest azimuth's peak above the press plane
                    // so the lower slope and skirt stay unpaintable even where the rim is low.
                    float angle = Mathf.Atan2(local.y, local.x);
                    int bin = (Mathf.RoundToInt(angle / radiansPerBin) + RimAzimuthBins) % RimAzimuthBins;
                    float peak = peakRelief[bin];
                    grooveComponents[index] = peak > RimPeakMinReliefMm
                        && surface - landAtX > RimPeakFraction * peak ? Rim : Land;
                    continue;
                }

                float depth = imprintHeightfield != null
                    ? WaxStampHeightfield.Sample(imprintHeightfield, local)
                    : Mathf.Abs(local.x) < fluid.GrooveWidth * 0.5f ? WaxFluidSimulation.GrooveDepth : 0f;
                if (depth < PatternDepthThreshold)
                {
                    // The raised shoulder can extend one particle spacing inside the head.
                    float shoulderRadius = Mathf.Max(0f, outlineRadius - fluid.ParticleSpacing);
                    bool raisedShoulder = local.sqrMagnitude >= shoulderRadius * shoulderRadius
                        && surface >= landAtX + fluid.ParticleSpacing * 0.5f;
                    grooveComponents[index] = raisedShoulder ? Rim : Land;
                    continue;
                }

                // Deep recesses must actually contain raised wax. Allow one particle spacing
                // of uncertainty in the height grid. Shallow details are resolved by the head mask;
                // the product's formed surface can also supply relief between particle centers.
                float minimumRelief = Mathf.Max(0f, depth - fluid.ParticleSpacing);
                bool hasRelief = minimumRelief == 0f || surface >= landAtX + minimumRelief;
                if (hasFormedPattern && WaxStampHeightfield.Sample(formed.LocalFill, local) >= PatternDepthThreshold)
                    hasRelief = true;
                grooveComponents[index] = hasRelief ? UnlabeledGroove : Land;
            }
            LabelGrooves();
        }

        // Keep a brush dab on the groove it snapped to, even when a separate line is
        // within the brush radius. Eight-connected pixels keep diagonal lines continuous.
        private void LabelGrooves()
        {
            const int resolution = WaxFreehandPenLayer.Resolution;
            var queue = new List<int>();
            int component = 0;
            for (int i = 0; i < grooveComponents.Length; i++)
            {
                if (grooveComponents[i] != UnlabeledGroove) continue;
                component++;
                queue.Clear();
                queue.Add(i);
                grooveComponents[i] = component;
                for (int j = 0; j < queue.Count; j++)
                {
                    int x = queue[j] % resolution;
                    int z = queue[j] / resolution;
                    for (int nz = Mathf.Max(0, z - 1); nz <= Mathf.Min(resolution - 1, z + 1); nz++)
                    for (int nx = Mathf.Max(0, x - 1); nx <= Mathf.Min(resolution - 1, x + 1); nx++)
                    {
                        int index = nz * resolution + nx;
                        if (grooveComponents[index] != UnlabeledGroove) continue;
                        grooveComponents[index] = component;
                        queue.Add(index);
                    }
                }
            }
        }

        internal int PaintRegionAt(int index) => grooveComponents[index];

        internal int PaintRegionAtLocal(Vector2 localXZ)
        {
            const int resolution = WaxFreehandPenLayer.Resolution;
            Vector2 texel = (localXZ + Vector2.one * HalfExtent) / WaxFreehandPenLayer.TexelSize;
            int x = Mathf.FloorToInt(texel.x);
            int z = Mathf.FloorToInt(texel.y);
            if (!IsValid || x < 0 || x >= resolution || z < 0 || z >= resolution
                || SampleHeightLocal(localXZ.x, localXZ.y) <= 0f) return OutsideSurface;
            return PaintRegionAt(z * resolution + x);
        }

        internal bool CanPaintAt(Vector2 worldXZ) => CanPaintAtLocal(worldXZ - origin);

        internal bool CanPaintAtLocal(Vector2 localXZ) => PaintRegionAtLocal(localXZ) >= Rim;

        internal bool TrySnapToGroove(Vector2 worldXZ, float distance, out Vector2Int snapped)
            => TrySnapToGrooveLocal(worldXZ - origin, distance, out snapped);

        internal bool TrySnapToGrooveLocal(Vector2 localXZ, float distance, out Vector2Int snapped)
        {
            snapped = default;
            // Land can attract a stroke to a nearby groove, but a rim stroke stays freehand.
            int region = PaintRegionAtLocal(localXZ);
            if (region == OutsideSurface || region == Rim) return false;

            const int resolution = WaxFreehandPenLayer.Resolution;
            const float pitch = WaxFreehandPenLayer.TexelSize;
            Vector2 texel = (localXZ + Vector2.one * HalfExtent) / pitch - Vector2.one * 0.5f;
            float reach = distance / pitch;
            float bestSquared = reach * reach;
            int nearestX = Mathf.Clamp(Mathf.RoundToInt(texel.x), 0, resolution - 1);
            int nearestZ = Mathf.Clamp(Mathf.RoundToInt(texel.y), 0, resolution - 1);
            var nearest = new Vector2(nearestX, nearestZ);
            if ((PaintRegionAt(nearestZ * resolution + nearestX) > 0) && (nearest - texel).sqrMagnitude <= bestSquared)
            {
                snapped = new Vector2Int(nearestX, nearestZ);
                return true;
            }

            bool found = false;
            for (int z = Mathf.Max(0, Mathf.CeilToInt(texel.y - reach));
                z <= Mathf.Min(resolution - 1, Mathf.FloorToInt(texel.y + reach)); z++)
            for (int x = Mathf.Max(0, Mathf.CeilToInt(texel.x - reach));
                x <= Mathf.Min(resolution - 1, Mathf.FloorToInt(texel.x + reach)); x++)
            {
                if (PaintRegionAt(z * resolution + x) <= 0) continue;
                float squared = (new Vector2(x, z) - texel).sqrMagnitude;
                if (squared > bestSquared) continue;
                bestSquared = squared;
                snapped = new Vector2Int(x, z);
                found = true;
            }
            return found;
        }

        internal bool TryProjectWorldToLocal(Ray worldRay, Vector3 pieceWorldPosition, out Vector2 localXZ)
        {
            var localRay = new Ray(worldRay.origin - pieceWorldPosition, worldRay.direction);
            return TryProjectLocal(localRay, out localXZ, requireInsideBounds: true);
        }

        internal bool TryProjectLocal(Ray localRay, out Vector2 localXZ, bool requireInsideBounds = false)
        {
            Vector3 o = localRay.origin;
            Vector3 d = localRay.direction;
            if (d.x * d.x + d.z * d.z < 1e-8f)
            {
                localXZ = new Vector2(o.x, o.z);
                return !requireInsideBounds || IsInsideLocalBounds(localXZ);
            }

            if (IsValid && TryIntersectLocalBox(o, d, out float tEntry, out float tExit))
            {
                const float Step = 0.25f;
                float tStart = Mathf.Max(0f, tEntry);
                float prevT = tStart;
                for (float t = tStart; t <= tExit + Step * 0.5f; t += Step)
                {
                    float sampleT = Mathf.Min(t, tExit);
                    Vector3 p = o + d * sampleT;
                    float surfaceY = SampleHeightLocal(p.x, p.z);
                    if (surfaceY > 0f && p.y <= surfaceY)
                    {
                        float lo = prevT;
                        float hi = sampleT;
                        for (int iter = 0; iter < 6; iter++)
                        {
                            float mid = 0.5f * (lo + hi);
                            Vector3 mp = o + d * mid;
                            float mh = SampleHeightLocal(mp.x, mp.z);
                            if (mh > 0f && mp.y <= mh) hi = mid;
                            else lo = mid;
                        }
                        Vector3 hit = o + d * hi;
                        localXZ = new Vector2(hit.x, hit.z);
                        return !requireInsideBounds || IsInsideLocalBounds(localXZ);
                    }
                    prevT = sampleT;
                }
            }

            if (Mathf.Abs(d.y) <= 1e-6f)
            {
                localXZ = default;
                return false;
            }
            float planeT = (fallbackHeight - o.y) / d.y;
            if (planeT < 0f)
            {
                localXZ = default;
                return false;
            }
            Vector3 planeHit = o + d * planeT;
            localXZ = new Vector2(planeHit.x, planeHit.z);
            return !requireInsideBounds || IsInsideLocalBounds(localXZ);
        }

        internal bool TryProject(Ray ray, out Vector2 worldXZ)
        {
            var localRay = new Ray(new Vector3(ray.origin.x - origin.x, ray.origin.y, ray.origin.z - origin.y), ray.direction);
            if (!TryProjectLocal(localRay, out Vector2 localXZ, requireInsideBounds: false))
            {
                worldXZ = default;
                return false;
            }
            worldXZ = localXZ + origin;
            return true;
        }

        private static bool IsInsideLocalBounds(Vector2 localXZ)
            => Mathf.Abs(localXZ.x) <= HalfExtent && Mathf.Abs(localXZ.y) <= HalfExtent;

        internal float SampleHeight(float worldX, float worldZ)
            => SampleHeightLocal(worldX - origin.x, worldZ - origin.y);

        internal float SampleHeightLocal(float localX, float localZ)
        {
            if (!IsValid) return -1f;
            float fx = (localX + HalfExtent) / CellSize - 0.5f;
            float fz = (localZ + HalfExtent) / CellSize - 0.5f;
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

        private bool TryIntersectLocalBox(Vector3 o, Vector3 d, out float tEntry, out float tExit)
        {
            tEntry = float.NegativeInfinity;
            tExit = float.PositiveInfinity;
            return IntersectSlab(o.x, d.x, -HalfExtent, HalfExtent, ref tEntry, ref tExit)
                && IntersectSlab(o.y, d.y, 0f, maxHeight, ref tEntry, ref tExit)
                && IntersectSlab(o.z, d.z, -HalfExtent, HalfExtent, ref tEntry, ref tExit)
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
