using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxStampBottomDirection { Auto, NegativeY, PositiveY, NegativeX, PositiveX, NegativeZ, PositiveZ }

    internal static class WaxStampFbx
    {
        private const float Radius = WaxStampHeightfield.Radius;
        private const float LandTolerance = 0.035f; // mm, determines the flat outer band.
        private static readonly Vector3[] BottomDirections =
            { Vector3.down, Vector3.up, Vector3.left, Vector3.right, Vector3.back, Vector3.forward };

        private sealed class Candidate
        {
            internal Quaternion Rotation;
            internal Vector3 Origin;
            internal float Scale, Land, Score;
            internal TileIndex Rays;
            internal bool Ambiguous;
        }

        internal static WaxStampBakePreview Convert(GameObject source, WaxStampBottomDirection direction)
        {
            var result = new WaxStampBakePreview();
            if (source.GetComponentInChildren<SkinnedMeshRenderer>(true) != null)
            {
                result.Fail("静的メッシュを選択してください。スキニングされたメッシュが含まれています。");
                return result;
            }
            ReadGeometry(source, out var vertices, out var indices);
            if (indices.Count == 0)
            {
                result.Fail("底面を推定できる三角形メッシュがありません。");
                return result;
            }

            Candidate selected = null;
            for (int axis = 0; axis < BottomDirections.Length; axis++)
            {
                if (direction != WaxStampBottomDirection.Auto && axis != (int)direction - 1) continue;
                Candidate candidate = Fit(vertices, indices, BottomDirections[axis]);
                if (candidate == null) continue;
                if (selected == null || candidate.Score > selected.Score)
                {
                    candidate.Ambiguous = selected != null && candidate.Score - selected.Score < 0.10f;
                    selected = candidate;
                }
                else if (selected.Score - candidate.Score < 0.10f) selected.Ambiguous = true;
            }

            if (selected == null)
            {
                result.Fail("25 mm 円形底面の基準平面が見つかりません。外周ランドの連続性と底面方向を確認してください。");
                return result;
            }
            if (selected.Ambiguous)
                result.Fail("底面候補が複数あります。「底面方向」でローカル軸を指定してください。");
            result.DisplayRotation = selected.Rotation;
            result.DisplayOffset = -selected.Origin * selected.Scale - Vector3.up * selected.Land;
            result.DisplayScale = selected.Scale;
            SampleSurface(selected, result);
            return result;
        }

        private static void ReadGeometry(GameObject source, out List<Vector3> vertices, out List<int> indices)
        {
            vertices = new List<Vector3>();
            indices = new List<int>();
            Matrix4x4 worldToRoot = source.transform.worldToLocalMatrix;
            foreach (var filter in source.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Matrix4x4 toRoot = worldToRoot * filter.transform.localToWorldMatrix;
                using var meshes = MeshUtility.AcquireReadOnlyMeshData(filter.sharedMesh);
                Mesh.MeshData mesh = meshes[0];
                using var positions = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
                mesh.GetVertices(positions);
                int first = vertices.Count;
                foreach (var point in positions) vertices.Add(toRoot.MultiplyPoint3x4(point));
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    var descriptor = mesh.GetSubMesh(sub);
                    if (descriptor.topology != MeshTopology.Triangles) continue;
                    using var triangles = new NativeArray<int>(descriptor.indexCount, Allocator.Temp);
                    mesh.GetIndices(triangles, sub);
                    foreach (int index in triangles) indices.Add(first + index);
                }
            }
        }

        private static Candidate Fit(List<Vector3> vertices, List<int> indices, Vector3 outward)
        {
            Vector3 inward = -outward;
            Vector3 forward = Mathf.Abs(inward.z) > 0.5f ? Vector3.up : Vector3.forward;
            Quaternion rotation = Quaternion.Inverse(Quaternion.LookRotation(forward, inward));
            var points = vertices.ConvertAll(point => rotation * point);
            Vector3 min = points[indices[0]], max = min;
            foreach (int index in indices)
            {
                min = Vector3.Min(min, points[index]);
                max = Vector3.Max(max, points[index]);
            }

            Vector3 span = max - min;
            float diameter = 0.5f * (span.x + span.z);
            if (diameter <= 1e-6f || Mathf.Abs(span.x - span.z) > 0.08f * diameter) return null;
            float scale = WaxStampHeightfield.Diameter / diameter;
            var origin = new Vector3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f);
            var indexer = new TileIndex(points.ConvertAll(point => (point - origin) * scale), indices);

            const int bearings = 72;
            float[] rings = { 0.83f, 0.895f, 0.95f, 0.975f, 0.985f, 0.993f };
            var outerHits = new List<(float height, int bearing)>();
            int nearEdge = 0, outside = 0;
            for (int i = 0; i < bearings; i++)
            {
                float angle = 2f * Mathf.PI * i / bearings;
                var radial = Radius * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                if (float.IsFinite(indexer.Hit(radial * 0.975f))) nearEdge++;
                if (float.IsFinite(indexer.Hit(radial * 1.035f))) outside++;
                foreach (float ring in rings)
                {
                    float hit = indexer.Hit(radial * ring);
                    if (float.IsFinite(hit)) outerHits.Add((hit, i));
                }
            }
            if (nearEdge < 0.85f * bearings || outside > 0.12f * bearings || outerHits.Count == 0) return null;

            // Find the most populated height band, then take its median. A spike or a
            // beveled point on the outer silhouette cannot set the reference height.
            outerHits.Sort((a, b) => a.height.CompareTo(b.height));
            int start = 0, end = 0, bestStart = 0, bestEnd = 0;
            while (start < outerHits.Count)
            {
                while (end < outerHits.Count && outerHits[end].height - outerHits[start].height <= 2f * LandTolerance) end++;
                if (end - start > bestEnd - bestStart)
                {
                    bestStart = start;
                    bestEnd = end;
                }
                start++;
            }
            var supported = new HashSet<int>();
            for (int i = bestStart; i < bestEnd; i++) supported.Add(outerHits[i].bearing);
            // Reject a reference height measured on only a few arcs.
            int support = supported.Count;
            if (support < 0.85f * bearings || bestEnd - bestStart < 1.4f * bearings) return null;
            float land = outerHits[(bestStart + bestEnd) / 2].height;

            int relief = 0, bad = 0, samples = 0;
            for (int z = -9; z <= 9; z++)
            for (int x = -9; x <= 9; x++)
            {
                if (x * x + z * z > 81) continue;
                float depth = indexer.Hit(new Vector2(x, z)) - land;
                samples++;
                if (!float.IsFinite(depth) || depth < -LandTolerance || depth > WaxStampHeightfield.DepthRange + LandTolerance)
                    bad++;
                else if (depth > LandTolerance) relief++;
            }
            // Prefer a usable recessed face over its plain back. Ambiguous pairs require an axis.
            float score = (float)support / bearings + 0.25f * (bestEnd - bestStart) / outerHits.Count
                + Mathf.Min(0.35f, 4f * relief / samples) - 3f * bad / samples;
            return new Candidate { Rotation = rotation, Origin = origin, Scale = scale, Land = land, Score = score, Rays = indexer };
        }

        private static void SampleSurface(Candidate candidate, WaxStampBakePreview result)
        {
            const float maxDepth = WaxStampHeightfield.DepthRange;
            const float pitch = WaxStampHeightfield.Pitch;
            const int size = WaxStampHeightfield.Size;
            const float roundingTolerance = 2f * WaxStampHeightfield.DepthUnit;
            int samples = 0, negative = 0, deeplyNegative = 0, overRange = 0, missing = 0;
            bool reliefOutsideFormingDisk = false;
            var marks = result.Marks = new byte[size * size];
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                Vector2 center = WaxStampHeightfield.TexelCenter(x, z);
                if (center.sqrMagnitude >= Radius * Radius) continue;
                int index = z * size + x;
                // Ignore the tessellated silhouette when assessing the area of holes.
                bool inner = center.sqrMagnitude < (Radius - 2f * pitch) * (Radius - 2f * pitch);
                float sum = 0f;
                for (int dz = -1; dz <= 1; dz += 2)
                for (int dx = -1; dx <= 1; dx += 2)
                {
                    Vector2 point = center + new Vector2(dx, dz) * (pitch * 0.25f);
                    if (point.sqrMagnitude >= Radius * Radius) continue;
                    if (inner) samples++;
                    float depth = candidate.Rays.Hit(point) - candidate.Land;
                    if (!float.IsFinite(depth))
                    {
                        if (inner)
                        {
                            missing++;
                            marks[index] |= 4;
                        }
                        continue;
                    }
                    if (depth < -roundingTolerance)
                    {
                        if (inner) negative++;
                        if (inner && depth < -LandTolerance) deeplyNegative++;
                        marks[index] |= 1;
                    }
                    if (depth > LandTolerance
                        && point.sqrMagnitude >= WaxStampHeightfield.FormingRadius * WaxStampHeightfield.FormingRadius)
                        reliefOutsideFormingDisk = true;
                    if (depth > maxDepth + WaxStampHeightfield.DepthUnit)
                    {
                        if (inner) overRange++;
                        marks[index] |= 2;
                    }
                    sum += Mathf.Clamp(depth, 0f, maxDepth);
                }
                result.Depth[index] = sum * 0.25f;
            }

            Warn(negative, deeplyNegative > 0.03f * samples, "基準面より下（赤）");
            Warn(overRange, overRange > 0.03f * samples, "深さ 2 mm 超（黄）");
            Warn(missing, missing > 0.015f * samples, "円内のレイ未ヒット（紫）");
            if (reliefOutsideFormingDisk) result.Warn("半径 10 mm を越える凹部は、蝋量による確実な転写の対象領域外です。");

            void Warn(int count, bool invalid, string message)
            {
                if (count == 0) return;
                float fraction = (float)count / samples;
                string detail = $"{message} {fraction:P2}（{count} サンプル）。";
                if (invalid) result.Fail(detail);
                else result.Warn(detail);
            }
        }

        // A vertical ray only needs triangles whose XZ bounds overlap its tile.
        // Barycentric intersection in projected coordinates is independent of winding.
        private sealed class TileIndex
        {
            private const int Tiles = 32;
            private const float Extent = Radius * 1.08f;
            private readonly List<Triangle>[] buckets = new List<Triangle>[Tiles * Tiles];

            private readonly struct Triangle
            {
                internal readonly Vector3 A, U, V;
                internal readonly float InverseArea;

                internal Triangle(Vector3 a, Vector3 b, Vector3 c)
                {
                    A = a;
                    U = b - a;
                    V = c - a;
                    float area = U.x * V.z - U.z * V.x;
                    InverseArea = Mathf.Abs(area) > 1e-10f ? 1f / area : 0f;
                }

                internal float Hit(Vector2 point)
                {
                    float x = point.x - A.x, z = point.y - A.z;
                    float u = (x * V.z - z * V.x) * InverseArea;
                    float v = (U.x * z - U.z * x) * InverseArea;
                    const float epsilon = 1e-5f;
                    return u >= -epsilon && v >= -epsilon && u + v <= 1f + epsilon
                        ? A.y + u * U.y + v * V.y : float.PositiveInfinity;
                }
            }

            internal TileIndex(List<Vector3> vertices, List<int> indices)
            {
                for (int i = 0; i < indices.Count; i += 3)
                {
                    Vector3 a = vertices[indices[i]], b = vertices[indices[i + 1]], c = vertices[indices[i + 2]];
                    var triangle = new Triangle(a, b, c);
                    if (triangle.InverseArea == 0f) continue;
                    Vector3 min = Vector3.Min(a, Vector3.Min(b, c)), max = Vector3.Max(a, Vector3.Max(b, c));
                    int xMax = Tile(max.x), zMax = Tile(max.z);
                    for (int z = Tile(min.z); z <= zMax; z++)
                    for (int x = Tile(min.x); x <= xMax; x++)
                    {
                        int tile = z * Tiles + x;
                        (buckets[tile] ??= new List<Triangle>()).Add(triangle);
                    }
                }
            }

            internal float Hit(Vector2 point)
            {
                float lowest = float.PositiveInfinity;
                var triangles = buckets[Tile(point.y) * Tiles + Tile(point.x)];
                if (triangles != null)
                    foreach (var triangle in triangles) lowest = Mathf.Min(lowest, triangle.Hit(point));
                return lowest;
            }

            private static int Tile(float position)
                => Mathf.Clamp(Mathf.FloorToInt((position / (2f * Extent) + 0.5f) * Tiles), 0, Tiles - 1);
        }
    }
}
