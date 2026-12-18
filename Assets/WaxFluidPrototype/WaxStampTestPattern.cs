using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal static class WaxStampTestPattern
    {
        internal const int Size = WaxStampHeightfield.Size;
        internal const float Diameter = WaxStampHeightfield.Diameter;
        internal const float ProtectedRadius = WaxStampHeightfield.Radius;
        internal const float DepthRange = WaxStampHeightfield.DepthRange;
        internal const float Depth = 0.60f;

        internal readonly struct Line
        {
            internal readonly Vector2 Start, End;
            internal readonly float WidthStart, WidthEnd;
            internal float Width => Mathf.Max(WidthStart, WidthEnd);

            internal Line(Vector2 start, Vector2 end, float width) : this(start, end, width, width) { }

            internal Line(Vector2 start, Vector2 end, float widthStart, float widthEnd)
            {
                Start = start;
                End = end;
                WidthStart = widthStart;
                WidthEnd = widthEnd;
            }

            internal bool Contains(Vector2 point)
            {
                Vector2 along = (End - Start).normalized;
                Vector2 local = point - Start;
                float distance = Vector2.Dot(local, along);
                return distance >= 0f && distance <= (End - Start).magnitude
                    && Mathf.Abs(local.x * along.y - local.y * along.x) <= 0.5f * Width;
            }

            internal float DistanceTo(Vector2 point) => DistanceTo(point, out _);

            internal float DistanceTo(Vector2 point, out float s)
            {
                Vector2 ab = End - Start;
                float lengthSq = ab.sqrMagnitude;
                if (lengthSq <= 0f)
                {
                    s = 0f;
                    return Vector2.Distance(point, Start);
                }
                s = Mathf.Clamp01(Vector2.Dot(point - Start, ab) / lengthSq);
                return Vector2.Distance(point, Start + ab * s);
            }
        }

        // Every bar runs radially from 7.05 to 9.35 mm in a different gap between main branches.
        private static readonly (float angle, float width)[] BarLayout =
            { (30f, 1.70f), (90f, 1.50f), (150f, 1.10f), (210f, 0.75f), (270f, 0.50f), (330f, 0.30f) };
        private static readonly Line[] bars = System.Array.ConvertAll(BarLayout,
            bar => new Line(7.05f * Direction(bar.angle), 9.35f * Direction(bar.angle), bar.width));
        private static readonly Line[] branches = CreateBranches();
        internal static IReadOnlyList<Line> Bars => bars;
        internal static IReadOnlyList<Line> Branches => branches;

        internal static Texture2D Create()
        {
            var texture = WaxStampHeightfield.CreateTexture(RasterizeHeightfield(includeBars: true), "Snowflake stamp test heightfield");
            texture.hideFlags = HideFlags.HideAndDontSave;
            return texture;
        }

        internal static ushort[] RasterizeHeightfield(bool includeBars)
        {
            var pixels = new ushort[Size * Size];
            ushort engraved = (ushort)Mathf.RoundToInt(ushort.MaxValue * Depth / DepthRange);
            Rasterize(branches);
            if (includeBars) Rasterize(bars);
            return pixels;

            void Rasterize(Line[] lines)
            {
                const float pitch = Diameter / Size;
                foreach (Line line in lines)
                {
                    float boxHalf = line.Width * 0.5f;
                    Vector2 min = Vector2.Min(line.Start, line.End) - Vector2.one * boxHalf;
                    Vector2 max = Vector2.Max(line.Start, line.End) + Vector2.one * boxHalf;
                    for (int y = Mathf.Max(0, Mathf.FloorToInt(min.y / pitch + Size * 0.5f));
                        y < Mathf.Min(Size, Mathf.CeilToInt(max.y / pitch + Size * 0.5f)); y++)
                    for (int x = Mathf.Max(0, Mathf.FloorToInt(min.x / pitch + Size * 0.5f));
                        x < Mathf.Min(Size, Mathf.CeilToInt(max.x / pitch + Size * 0.5f)); x++)
                    {
                        var point = new Vector2(x + 0.5f - Size * 0.5f, y + 0.5f - Size * 0.5f) * pitch;
                        if (point.sqrMagnitude > ProtectedRadius * ProtectedRadius) continue;
                        float q = line.DistanceTo(point, out float s);
                        float halfW = 0.5f * Mathf.Lerp(line.WidthStart, line.WidthEnd, s);
                        if (q >= halfW) continue;
                        float t = q / halfW;
                        float f = 0.5f + 0.5f * Mathf.Cos(Mathf.PI * t);
                        float candidateDepth = Depth * f;
                        ushort candidate = (ushort)Mathf.Clamp(
                            Mathf.RoundToInt(ushort.MaxValue * candidateDepth / DepthRange), 0, engraved);
                        int index = y * Size + x;
                        if (candidate > pixels[index]) pixels[index] = candidate;
                    }
                }
            }
        }

        internal static float Sample(Texture2D texture, Vector2 local) => WaxStampHeightfield.Sample(texture, local);

        private static Vector2 Direction(float degrees)
        {
            float angle = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }

        private static Line[] CreateBranches()
        {
            var lines = new List<Line>();
            for (int arm = 0; arm < 6; arm++)
            {
                Vector2 along = Direction(60f * arm);
                Vector2 across = new(-along.y, along.x);
                Add(0f, 0f, 3f, 0f, 1.70f, 1.50f);
                Add(3f, 0f, 7.55f, 0f, 1.50f, 0.55f);
                Add(7.55f, 0f, 8.65f, 0f, 0.55f, 0.32f);
                Add(8.65f, 0f, 9.48f, 0f, 0.32f, 0.10f);
                for (int side = -1; side <= 1; side += 2)
                {
                    Add(3.15f, 0f, 5.25f, side * 1.80f, 1.10f, 0.78f);
                    Add(5.25f, side * 1.80f, 5.95f, side * 2.38f, 0.78f, 0.12f);
                    Add(5.2f, 0f, 7.2f, side * 1.37f, 0.75f, 0.52f);
                    Add(7.2f, side * 1.37f, 7.7f, side * 1.82f, 0.52f, 0.32f);
                    Add(7.7f, side * 1.82f, 8.4f, side * 2.35f, 0.32f, 0.10f);
                    Add(4.7f, side * 1.34f, 4.9f, side * 2.50f, 0.30f, 0.10f);
                }

                void Add(float x, float z, float endX, float endZ, float widthStart, float widthEnd)
                    => lines.Add(new Line(along * x + across * z, along * endX + across * endZ, widthStart, widthEnd));
            }
            return lines.ToArray();
        }
    }
}
