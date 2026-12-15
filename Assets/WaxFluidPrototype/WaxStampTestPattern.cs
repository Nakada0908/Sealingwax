using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal static class WaxStampTestPattern
    {
        internal const int Size = 512;
        internal const float Diameter = 2f * WaxFluidSimulation.StampRadius;
        internal const float ProtectedRadius = 9.5f;
        internal const float DepthRange = 2f;
        internal const float Depth = 0.60f;

        internal readonly struct Line
        {
            internal readonly Vector2 Start, End;
            internal readonly float Width;

            internal Line(Vector2 start, Vector2 end, float width)
            {
                Start = start;
                End = end;
                Width = width;
            }

            internal bool Contains(Vector2 point)
            {
                Vector2 along = (End - Start).normalized;
                Vector2 local = point - Start;
                float distance = Vector2.Dot(local, along);
                return distance >= 0f && distance <= (End - Start).magnitude
                    && Mathf.Abs(local.x * along.y - local.y * along.x) <= 0.5f * Width;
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
            var texture = new Texture2D(Size, Size, GraphicsFormat.R16_UNorm, TextureCreationFlags.None)
            {
                name = "Snowflake stamp test heightfield",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new ushort[Size * Size];
            ushort engraved = (ushort)Mathf.RoundToInt(ushort.MaxValue * Depth / DepthRange);
            Rasterize(branches);
            Rasterize(bars);
            texture.SetPixelData(pixels, 0);
            texture.Apply(updateMipmaps: false); // Keep the texels for the CPU release-contact check.
            return texture;

            void Rasterize(Line[] lines)
            {
                const float pitch = Diameter / Size;
                foreach (Line line in lines)
                {
                    Vector2 min = Vector2.Min(line.Start, line.End) - Vector2.one * (line.Width * 0.5f);
                    Vector2 max = Vector2.Max(line.Start, line.End) + Vector2.one * (line.Width * 0.5f);
                    for (int y = Mathf.Max(0, Mathf.FloorToInt(min.y / pitch + Size * 0.5f));
                        y < Mathf.Min(Size, Mathf.CeilToInt(max.y / pitch + Size * 0.5f)); y++)
                    for (int x = Mathf.Max(0, Mathf.FloorToInt(min.x / pitch + Size * 0.5f));
                        x < Mathf.Min(Size, Mathf.CeilToInt(max.x / pitch + Size * 0.5f)); x++)
                    {
                        var point = new Vector2(x + 0.5f - Size * 0.5f, y + 0.5f - Size * 0.5f) * pitch;
                        if (point.sqrMagnitude <= ProtectedRadius * ProtectedRadius && line.Contains(point))
                            pixels[y * Size + x] = engraved;
                    }
                }
            }
        }

        internal static float Sample(Texture2D texture, Vector2 local)
        {
            if (local.sqrMagnitude >= WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius) return 0f;
            Vector2 texel = (local / Diameter + Vector2.one * 0.5f) * Size - Vector2.one * 0.5f;
            int x = Mathf.FloorToInt(texel.x);
            int y = Mathf.FloorToInt(texel.y);
            var pixels = texture.GetPixelData<ushort>(0);
            float bottom = Mathf.Lerp(Read(x, y), Read(x + 1, y), texel.x - x);
            float top = Mathf.Lerp(Read(x, y + 1), Read(x + 1, y + 1), texel.x - x);
            return Mathf.Lerp(bottom, top, texel.y - y) * (DepthRange / ushort.MaxValue);

            ushort Read(int column, int row) => pixels[Mathf.Clamp(row, 0, Size - 1) * Size + Mathf.Clamp(column, 0, Size - 1)];
        }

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
                Add(0f, 0f, 3f, 0f, 1.70f);
                Add(3f, 0f, 7.55f, 0f, 1.50f);
                Add(7.55f, 0f, 8.65f, 0f, 0.50f);
                Add(8.65f, 0f, 9.48f, 0f, 0.30f);
                for (int side = -1; side <= 1; side += 2)
                {
                    Add(3.15f, 0f, 5.25f, side * 1.80f, 1.10f);
                    Add(5.25f, side * 1.80f, 5.95f, side * 2.38f, 0.75f);
                    Add(5.2f, 0f, 7.2f, side * 1.37f, 0.75f);
                    Add(7.2f, side * 1.37f, 7.7f, side * 1.82f, 0.50f);
                    Add(7.7f, side * 1.82f, 8.4f, side * 2.35f, 0.30f);
                    Add(4.7f, side * 1.34f, 4.9f, side * 2.50f, 0.30f);
                }

                void Add(float x, float z, float endX, float endZ, float width)
                    => lines.Add(new Line(along * x + across * z, along * endX + across * endZ, width));
            }
            return lines.ToArray();
        }
    }
}
