using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal static class WaxStampDisplayMesh
    {
        internal static Mesh Build(Texture2D texture)
        {
            const int segments = WaxStampHeightfield.Size;
            const int row = segments + 1;
            const float radius = WaxStampHeightfield.Radius;
            var vertices = new List<Vector3>(row * row + 12 * segments + 1);
            var indices = new List<int>(segments * segments * 6 + 12 * segments * 3);
            var outline = new List<Vector3>(4 * segments);
            for (int z = 0; z <= segments; z++)
            for (int x = 0; x <= segments; x++)
            {
                // Map the underside grid onto a disk, with the square perimeter exactly
                // on the circle. Keep the relief and the data in the same X/Z orientation.
                float u = 2f * x / segments - 1f, v = 2f * z / segments - 1f;
                var local = radius * new Vector2(u * Mathf.Sqrt(1f - 0.5f * v * v), v * Mathf.Sqrt(1f - 0.5f * u * u));
                float y = x == 0 || x == segments || z == 0 || z == segments
                    ? 0f : WaxStampHeightfield.Sample(texture, local);
                vertices.Add(new Vector3(local.x, y, local.y));
                if (x == segments || z == segments) continue;
                int here = z * row + x, next = here + row;
                indices.Add(here); indices.Add(here + 1); indices.Add(next);
                indices.Add(next); indices.Add(here + 1); indices.Add(next + 1);
            }

            for (int i = 0; i < segments; i++) outline.Add(vertices[i]);
            for (int i = 0; i < segments; i++) outline.Add(vertices[i * row + segments]);
            for (int i = 0; i < segments; i++) outline.Add(vertices[segments * row + segments - i]);
            for (int i = 0; i < segments; i++) outline.Add(vertices[(segments - i) * row]);
            int sideStart = vertices.Count;
            Vector3 lift = WaxFluidSimulation.StampThickness * Vector3.up;
            foreach (var position in outline)
            {
                vertices.Add(position);
                vertices.Add(position + lift);
            }
            int capStart = vertices.Count;
            foreach (var position in outline) vertices.Add(position + lift);
            int capCenter = vertices.Count;
            vertices.Add(lift);

            for (int i = 0; i < outline.Count; i++)
            {
                int next = (i + 1) % outline.Count;
                int a = sideStart + i * 2, b = sideStart + next * 2;
                indices.Add(a); indices.Add(a + 1); indices.Add(b);
                indices.Add(b); indices.Add(a + 1); indices.Add(b + 1);
                indices.Add(capCenter); indices.Add(capStart + next); indices.Add(capStart + i);
            }
            var mesh = new Mesh { name = "Stamp Display", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
