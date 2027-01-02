using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // スプーンの内面と外底、炉の支持部を同じ水平座標で比較する。単位は mm。
    internal sealed class WaxSpoonSurface
    {
        private const int SamplesPerMm = 4;
        private const int RadiusMm = 19;
        private const int Radius = RadiusMm * SamplesPerMm;
        private const int Size = Radius * 2 + 1;
        private readonly float[,] top = new float[Size, Size];
        private readonly float[,] bottom = new float[Size, Size];

        private WaxSpoonSurface()
        {
            for (int x = 0; x < Size; x++)
            for (int z = 0; z < Size; z++)
            {
                top[x, z] = float.NegativeInfinity;
                bottom[x, z] = float.PositiveInfinity;
            }
        }

        private static int Index(float mm) => Mathf.Clamp(Mathf.RoundToInt(mm * SamplesPerMm) + Radius, 0, Size - 1);

        internal float TopAt(float x, float z)
        {
            float u = Mathf.Clamp(x * SamplesPerMm + Radius, 0f, Size - 1);
            float v = Mathf.Clamp(z * SamplesPerMm + Radius, 0f, Size - 1);
            int i = Mathf.Min((int)u, Size - 2);
            int j = Mathf.Min((int)v, Size - 2);
            float a = Mathf.Lerp(top[i, j], top[i + 1, j], u - i);
            float b = Mathf.Lerp(top[i, j + 1], top[i + 1, j + 1], u - i);
            float height = Mathf.Lerp(a, b, v - j);
            return float.IsFinite(height) ? height : top[Index(x), Index(z)];
        }

        internal float MaximumOverlap(WaxSpoonSurface furnace, float spoonOriginY)
        {
            float overlap = float.NegativeInfinity;
            for (int x = 0; x < Size; x++)
            for (int z = 0; z < Size; z++)
                overlap = Mathf.Max(overlap, furnace.top[x, z] - bottom[x, z] - spoonOriginY);
            return overlap;
        }

        internal static WaxSpoonSurface Measure(Transform frame, GameObject model, Vector3 origin = default)
        {
            var surface = new WaxSpoonSurface();
            surface.Add(frame, model, origin);
            return surface;
        }

        internal void Add(Transform frame, GameObject model, Vector3 origin)
        {
            VisitTriangles(frame, model, origin, AddTriangle);
        }

        internal static void VisitTriangles(Transform frame, GameObject model, Vector3 origin,
            Action<Vector3, Vector3, Vector3> visit)
        {
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                Matrix4x4 toFrame = Matrix4x4.Translate(-origin) * frame.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                Vector3[] vertices = mesh.vertices;
                for (int i = 0; i < vertices.Length; i++)
                    vertices[i] = toFrame.MultiplyPoint3x4(vertices[i]);
                int[] triangles = mesh.triangles;
                for (int i = 0; i < triangles.Length; i += 3)
                    visit(vertices[triangles[i]], vertices[triangles[i + 1]], vertices[triangles[i + 2]]);
            }
        }

        private void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 u = b - a;
            Vector3 v = c - a;
            float det = u.x * v.z - u.z * v.x;
            if (Mathf.Abs(det) < 1e-6f) return;
            Vector3 min = Vector3.Min(a, Vector3.Min(b, c));
            Vector3 max = Vector3.Max(a, Vector3.Max(b, c));
            if (min.x > RadiusMm || max.x < -RadiusMm || min.z > RadiusMm || max.z < -RadiusMm) return;
            int maxX = Index(max.x);
            int maxZ = Index(max.z);
            for (int x = Index(min.x); x <= maxX; x++)
            for (int z = Index(min.z); z <= maxZ; z++)
            {
                float dx = (x - Radius) / (float)SamplesPerMm - a.x;
                float dz = (z - Radius) / (float)SamplesPerMm - a.z;
                float s = (dx * v.z - dz * v.x) / det;
                float t = (dz * u.x - dx * u.z) / det;
                if (s < -1e-5f || t < -1e-5f || s + t > 1.00001f) continue;
                float y = a.y + s * u.y + t * v.y;
                top[x, z] = Mathf.Max(top[x, z], y);
                bottom[x, z] = Mathf.Min(bottom[x, z], y);
            }
        }
    }
}
