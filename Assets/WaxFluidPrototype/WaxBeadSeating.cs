using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 表示座標はスプーンローカルの mm。炉の外底判定とは独立に、内面と粒の三角形を比較する。
    internal sealed class WaxBeadSeating
    {
        private const int Radius = 19;
        private const int Size = Radius * 2 + 1;
        private const float VertexClearance = 0.04f;
        private const float MeshClearance = 0.005f;
        private readonly List<Triangle>[,] cells = new List<Triangle>[Size, Size];
        private readonly float[,] cellHeights = new float[Size, Size];
        private readonly WaxSpoonSurface customFloor;
        private readonly Dictionary<Mesh, (Vector3[] Vertices, int[] Indices)> meshes = new();
        private Vector3[] points = System.Array.Empty<Vector3>();

        internal WaxBeadSeating(Transform frame, GameObject bowl, WaxSpoonSurface customFloor)
        {
            this.customFloor = customFloor;
            WaxSpoonSurface.VisitTriangles(frame, bowl, Vector3.zero, AddTriangle);
        }

        // 小型のボウルでは投入表示と同じ比率で粒と配置半径を縮める。
        internal static float FitScale(string modelId) => modelId switch
        {
            "008" => 0.85f,
            "014" => 0.60f,
            "033" or "045" => 0.95f,
            _ => 1f,
        };

        internal static float MaxRadial(Vector3 scale)
        {
            float baseWidth = WaxMeltingStage.BeadBaseDiameterMm * WaxBeadShapeMeshes.VisualWidthScale;
            float extraHalfWidth = Mathf.Max(0f, (Mathf.Max(scale.x, scale.z) - baseWidth) * 0.5f);
            return Mathf.Max(0f, 11f - extraHalfWidth);
        }

        internal Vector3 Place(Mesh mesh, Vector3 position, Vector3 scale, Quaternion rotation, float fit)
        {
            Vector2 center = new(position.x, position.z);
            if (customFloor != null) center = Vector2.ClampMagnitude(center, MaxRadial(scale)) * fit;
            float height = CenterHeight(mesh, center, scale * fit, rotation);
            return new Vector3(center.x, height + position.y * fit, center.y);
        }

        private static int Cell(float coordinate) => Mathf.Clamp(Mathf.FloorToInt(coordinate) + Radius, 0, Size - 1);

        private void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            var triangle = new Triangle(a, b, c);
            if (!triangle.HasArea || triangle.Min.x > Radius || triangle.Max.x < -Radius
                || triangle.Min.z > Radius || triangle.Max.z < -Radius) return;

            int maxX = Cell(triangle.Max.x);
            int maxZ = Cell(triangle.Max.z);
            for (int x = Cell(triangle.Min.x); x <= maxX; x++)
            for (int z = Cell(triangle.Min.z); z <= maxZ; z++)
            {
                cells[x, z] ??= new List<Triangle>();
                cells[x, z].Add(triangle);
                cellHeights[x, z] = Mathf.Max(cellHeights[x, z], triangle.Max.y);
            }
        }

        internal float CenterHeight(Mesh mesh, Vector2 center, Vector3 scale, Quaternion rotation)
        {
            if (!meshes.TryGetValue(mesh, out var geometry))
            {
                geometry = (mesh.vertices, mesh.triangles);
                meshes.Add(mesh, geometry);
            }

            // 374の頂点間隔を下限にし、実メッシュの接点がさらに高い場合だけ持ち上げる。
            float height = float.NegativeInfinity;
            if (points.Length < geometry.Vertices.Length) points = new Vector3[geometry.Vertices.Length];
            for (int i = 0; i < geometry.Vertices.Length; i++)
            {
                Vector3 point = rotation * Vector3.Scale(geometry.Vertices[i], scale);
                point.x += center.x;
                point.z += center.y;
                points[i] = point;
                float floor = customFloor?.TopAt(point.x, point.z) ?? WaxMeltingStage.Floor(point.x, point.z);
                if (!float.IsFinite(floor)) floor = WaxMeltingStage.Floor(point.x, point.z);
                height = Mathf.Max(height, floor - point.y + VertexClearance);
            }

            for (int i = 0; i < geometry.Indices.Length; i += 3)
            {
                var bead = new Triangle(points[geometry.Indices[i]], points[geometry.Indices[i + 1]],
                    points[geometry.Indices[i + 2]]);
                if (!bead.HasArea) continue;
                int maxX = Cell(bead.Max.x);
                int maxZ = Cell(bead.Max.z);
                for (int x = Cell(bead.Min.x); x <= maxX; x++)
                for (int z = Cell(bead.Min.z); z <= maxZ; z++)
                {
                    var cell = cells[x, z];
                    if (cell == null || cellHeights[x, z] - bead.Min.y + MeshClearance <= height) continue;
                    foreach (var bowl in cell)
                    {
                        if (bowl.Max.y - bead.Min.y + MeshClearance <= height
                            || bowl.Min.x > bead.Max.x || bowl.Max.x < bead.Min.x
                            || bowl.Min.z > bead.Max.z || bowl.Max.z < bead.Min.z) continue;
                        height = Mathf.Max(height, bowl.RequiredHeight(bead) + MeshClearance);
                    }
                }
            }
            return height;
        }

        // 二つの面の高さの差は投影の重なり内で線形。最大値は頂点か辺の交点にある。
        private readonly struct Triangle
        {
            private readonly Vector3 a, b, c;
            private readonly float determinant;
            internal readonly Vector3 Min, Max;
            internal bool HasArea => Mathf.Abs(determinant) > 1e-8f;

            internal Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                this.a = a;
                this.b = b;
                this.c = c;
                determinant = Cross(b - a, c - a);
                Min = Vector3.Min(a, Vector3.Min(b, c));
                Max = Vector3.Max(a, Vector3.Max(b, c));
            }

            private static float Cross(Vector3 u, Vector3 v) => u.x * v.z - u.z * v.x;

            private float HeightAt(Vector3 point)
            {
                Vector3 delta = point - a;
                float s = Cross(delta, c - a) / determinant;
                float t = Cross(b - a, delta) / determinant;
                if (s < -1e-5f || t < -1e-5f || s + t > 1.00001f) return float.NaN;
                return a.y + s * (b.y - a.y) + t * (c.y - a.y);
            }

            internal float RequiredHeight(Triangle bead)
            {
                float height = float.NegativeInfinity;
                Include(ref height, a.y - bead.HeightAt(a));
                Include(ref height, b.y - bead.HeightAt(b));
                Include(ref height, c.y - bead.HeightAt(c));
                Include(ref height, HeightAt(bead.a) - bead.a.y);
                Include(ref height, HeightAt(bead.b) - bead.b.y);
                Include(ref height, HeightAt(bead.c) - bead.c.y);
                IncludeEdges(ref height, a, b, bead);
                IncludeEdges(ref height, b, c, bead);
                IncludeEdges(ref height, c, a, bead);
                return height;
            }

            private static void Include(ref float height, float value)
            {
                if (value > height) height = value;
            }

            private static void IncludeEdges(ref float height, Vector3 start, Vector3 end, Triangle bead)
            {
                Vector3 edge = end - start;
                IncludeCrossing(ref height, start, edge, bead.a, bead.b - bead.a);
                IncludeCrossing(ref height, start, edge, bead.b, bead.c - bead.b);
                IncludeCrossing(ref height, start, edge, bead.c, bead.a - bead.c);
            }

            private static void IncludeCrossing(ref float height, Vector3 start, Vector3 edge,
                Vector3 otherStart, Vector3 otherEdge)
            {
                float det = Cross(edge, otherEdge);
                if (Mathf.Abs(det) < 1e-8f) return;
                Vector3 delta = otherStart - start;
                float t = Cross(delta, otherEdge) / det;
                float u = Cross(delta, edge) / det;
                if (t < 0f || t > 1f || u < 0f || u > 1f) return;
                Include(ref height, start.y + t * edge.y - otherStart.y - u * otherEdge.y);
            }
        }
    }
}
