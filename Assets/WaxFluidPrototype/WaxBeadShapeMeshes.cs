using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxBeadShapeMeshes : IDisposable
    {
        private readonly Mesh sphere;
        private readonly Dictionary<string, Mesh> meshes = new();

        internal WaxBeadShapeMeshes(Mesh sphere)
        {
            this.sphere = sphere;
        }

        internal Mesh Get(string shapeId)
        {
            if (shapeId == "sphere") return sphere;
            if (WaxShopCatalog.FindMould(shapeId) == null) shapeId = WaxShopCatalog.ShapeId;
            if (meshes.TryGetValue(shapeId, out Mesh mesh)) return mesh;

            Vector2[] outline = shapeId switch
            {
                "heart" => Heart(),
                "star" => RadialOutline(10, i => i % 2 == 0 ? 0.5f : 0.23f),
                "sunflower" => RadialOutline(96, i => 0.45f + 0.05f * Mathf.Cos(i * Mathf.PI / 4f)),
                "duck" => Duck(),
                _ => RadialOutline(8, i => 0.5f)
            };
            mesh = Extrude(shapeId, outline);
            meshes.Add(shapeId, mesh);
            return mesh;
        }

        public void Dispose()
        {
            foreach (Mesh mesh in meshes.Values)
                UnityEngine.Rendering.CoreUtils.Destroy(mesh);
            meshes.Clear();
        }

        // XZ 平面で +Z から反時計回りに輪郭を並べる。
        private static Vector2[] RadialOutline(int count, Func<int, float> radius)
        {
            var points = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                float angle = 2f * Mathf.PI * i / count;
                points[i] = radius(i) * new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle));
            }
            return points;
        }

        private static Vector2[] Heart()
        {
            var points = new Vector2[64];
            for (int i = 0; i < points.Length; i++)
            {
                float t = 2f * Mathf.PI * i / points.Length;
                float sin = Mathf.Sin(t);
                float x = -16f * sin * sin * sin;
                float z = 13f * Mathf.Cos(t) - 5f * Mathf.Cos(2f * t)
                    - 2f * Mathf.Cos(3f * t) - Mathf.Cos(4f * t);
                points[i] = new Vector2(x, z);
            }
            return points;
        }

        private static Vector2[] Duck()
        {
            // くちばし、頭、首、尾、胴の順に一続きの輪郭にする。
            return new Vector2[]
            {
                new(0.5f, 0.14f), new(0.46f, 0.20f), new(0.35f, 0.22f),
                new(0.31f, 0.31f), new(0.23f, 0.37f), new(0.12f, 0.38f),
                new(0.02f, 0.34f), new(-0.04f, 0.26f), new(-0.05f, 0.16f),
                new(0.00f, 0.07f), new(-0.15f, 0.04f), new(-0.32f, 0.07f),
                new(-0.50f, 0.18f), new(-0.45f, -0.03f), new(-0.36f, -0.17f),
                new(-0.21f, -0.25f), new(0.00f, -0.28f), new(0.19f, -0.24f),
                new(0.32f, -0.15f), new(0.37f, -0.04f), new(0.34f, 0.06f),
                new(0.29f, 0.09f), new(0.43f, 0.09f)
            };
        }

        private static Mesh Extrude(string shapeId, Vector2[] outline)
        {
            int count = outline.Length;
            Vector2 min = outline[0], max = outline[0];
            foreach (Vector2 point in outline)
            {
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            Vector2 center = (min + max) * 0.5f;
            float diameter = Mathf.Max(max.x - min.x, max.y - min.y);

            // 上下面と側面で頂点を分け、柱の稜線を平らな面のまま保つ。
            var vertices = new Vector3[6 * count];
            var triangles = new List<int>();
            for (int i = 0; i < count; i++)
            {
                Vector2 point = (outline[i] - center) / diameter;
                vertices[i] = new Vector3(point.x, -0.5f, point.y);
                vertices[count + i] = new Vector3(point.x, 0.5f, point.y);
            }
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                int side = 2 * count + 4 * i;
                vertices[side] = vertices[i];
                vertices[side + 1] = vertices[count + i];
                vertices[side + 2] = vertices[count + next];
                vertices[side + 3] = vertices[next];
                triangles.Add(side);
                triangles.Add(side + 1);
                triangles.Add(side + 2);
                triangles.Add(side);
                triangles.Add(side + 2);
                triangles.Add(side + 3);
            }
            AddCaps(outline, triangles);
            var mesh = new Mesh { name = shapeId, vertices = vertices, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            return mesh;
        }

        // 凹部を横切らない三角形を輪郭から順に切り出す。
        private static void AddCaps(Vector2[] outline, List<int> triangles)
        {
            int count = outline.Length;
            var remaining = new List<int>(count);
            for (int i = 0; i < count; i++) remaining.Add(i);
            int index = 0;
            while (remaining.Count >= 3)
            {
                int a = remaining[(index + remaining.Count - 1) % remaining.Count];
                int b = remaining[index];
                int c = remaining[(index + 1) % remaining.Count];
                if (!IsEar(outline, remaining, a, b, c))
                {
                    index++;
                    if (index == remaining.Count)
                        throw new InvalidOperationException("ビーズの輪郭を三角形に分割できません。");
                    continue;
                }
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
                triangles.Add(count + c);
                triangles.Add(count + b);
                triangles.Add(count + a);
                remaining.RemoveAt(index);
                index = 0;
            }
        }

        private static bool IsEar(Vector2[] outline, List<int> remaining, int a, int b, int c)
        {
            if (Cross(outline[a], outline[b], outline[c]) <= 0f) return false;
            foreach (int p in remaining)
            {
                if (p == a || p == b || p == c) continue;
                if (Cross(outline[a], outline[b], outline[p]) >= 0f &&
                    Cross(outline[b], outline[c], outline[p]) >= 0f &&
                    Cross(outline[c], outline[a], outline[p]) >= 0f) return false;
            }
            return true;
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 c)
        {
            Vector2 ab = b - a;
            Vector2 ac = c - a;
            return ab.x * ac.y - ab.y * ac.x;
        }
    }
}
