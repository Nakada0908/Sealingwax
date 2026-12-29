using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxMouldCavity
    {
        internal const int MaxVertices = 128;
        internal const int MaxPackedVectors = MaxVertices / 2;
        internal const float DiameterMm = 9.0f;
        internal const float RadiusMm = DiameterMm * 0.5f;
        internal const float WallHeightMm = 6.0f;

        internal string ShapeId { get; }
        internal bool IsCircle { get; }
        internal Vector2 CenterXZ { get; }
        internal Vector2[] Vertices { get; }
        internal Vector4[] PackedVertices { get; }
        internal Vector2 InteriorPoint { get; }
        internal Vector4 ShaderParams => new(CenterXZ.x, CenterXZ.y, RadiusMm, WallHeightMm);
        internal Vector4 ShaderInterior => new(InteriorPoint.x, InteriorPoint.y, 0f, 0f);

        private WaxMouldCavity(string shapeId, bool isCircle, Vector2 centerXZ, Vector2[] vertices,
            Vector4[] packedVertices, Vector2 interiorPoint)
        {
            ShapeId = shapeId;
            IsCircle = isCircle;
            CenterXZ = centerXZ;
            Vertices = vertices;
            PackedVertices = packedVertices;
            InteriorPoint = interiorPoint;
        }

        internal static WaxMouldCavity Create(string shapeId, Vector2? centerXZOverride = null)
        {
            var centerXZ = centerXZOverride ?? new Vector2(WaxWorkbenchStage.MouldCenter.x, WaxWorkbenchStage.MouldCenter.z);
            var packed = new Vector4[MaxPackedVectors];
            if (shapeId == "sphere")
            {
                return new WaxMouldCavity(shapeId, isCircle: true, centerXZ,
                    Array.Empty<Vector2>(), packed, Vector2.zero);
            }

            if (string.IsNullOrEmpty(shapeId) || !WaxBeadShapeMeshes.Outlines.TryGetValue(shapeId, out Vector2[] outline))
            {
                shapeId = WaxShopCatalog.ShapeId;
                outline = WaxBeadShapeMeshes.Outlines[shapeId];
            }

            // 項目274の輪郭正規化（WaxBeadShapeMeshes.Extrude）と同じ基準で直径 DiameterMm に合わせる。
            Vector2 min = outline[0];
            Vector2 max = outline[0];
            for (int i = 1; i < outline.Length; i++)
            {
                min = Vector2.Min(min, outline[i]);
                max = Vector2.Max(max, outline[i]);
            }
            Vector2 origin = (min + max) * 0.5f;
            float diameter = Mathf.Max(max.x - min.x, max.y - min.y);
            float scale = diameter > 0f ? DiameterMm / diameter : 1f;

            var scaled = new Vector2[outline.Length];
            for (int i = 0; i < outline.Length; i++)
                scaled[i] = (outline[i] - origin) * scale;

            if (SignedArea(scaled) < 0f)
                Array.Reverse(scaled);

            if (scaled.Length > MaxVertices)
            {
                var decimated = new Vector2[MaxVertices];
                for (int i = 0; i < MaxVertices; i++)
                    decimated[i] = scaled[i * scaled.Length / MaxVertices];
                scaled = decimated;
            }

            for (int i = 0; i < scaled.Length; i++)
            {
                int slot = i >> 1;
                if ((i & 1) == 0)
                {
                    packed[slot].x = scaled[i].x;
                    packed[slot].y = scaled[i].y;
                }
                else
                {
                    packed[slot].z = scaled[i].x;
                    packed[slot].w = scaled[i].y;
                }
            }

            Vector2 interior = FindInteriorPoint(scaled);
            return new WaxMouldCavity(shapeId, isCircle: false, centerXZ, scaled, packed, interior);
        }

        internal bool IsInsideLocal(Vector2 localXZ)
        {
            if (IsCircle)
                return localXZ.sqrMagnitude <= RadiusMm * RadiusMm;

            bool inside = false;
            int n = Vertices.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = Vertices[i];
                Vector2 b = Vertices[(i + 1) % n];
                if ((a.y > localXZ.y) != (b.y > localXZ.y))
                {
                    float intersectX = a.x + (localXZ.y - a.y) * (b.x - a.x) / (b.y - a.y);
                    if (localXZ.x < intersectX) inside = !inside;
                }
            }
            return inside;
        }

        internal float SignedDistanceLocal(Vector2 localXZ)
        {
            if (IsCircle)
                return RadiusMm - localXZ.magnitude;

            bool inside = false;
            float minDistSq = float.PositiveInfinity;
            int n = Vertices.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = Vertices[i];
                Vector2 b = Vertices[(i + 1) % n];
                if ((a.y > localXZ.y) != (b.y > localXZ.y))
                {
                    float intersectX = a.x + (localXZ.y - a.y) * (b.x - a.x) / (b.y - a.y);
                    if (localXZ.x < intersectX) inside = !inside;
                }
                Vector2 ab = b - a;
                float lenSq = ab.sqrMagnitude;
                float t = lenSq > 1e-10f ? Mathf.Clamp01(Vector2.Dot(localXZ - a, ab) / lenSq) : 0f;
                Vector2 diff = localXZ - (a + t * ab);
                float dSq = diff.sqrMagnitude;
                if (dSq < minDistSq) minDistSq = dSq;
            }
            float dist = Mathf.Sqrt(minDistSq);
            return inside ? dist : -dist;
        }

        internal bool ContainsWorldXZ(float worldX, float worldZ)
        {
            var local = new Vector2(worldX - CenterXZ.x, worldZ - CenterXZ.y);
            if (local.sqrMagnitude > RadiusMm * RadiusMm + 1e-4f) return false;
            return IsInsideLocal(local);
        }

        internal bool ContainsParticle(Vector4 position)
            => position.w >= 0.5f && position.w < WaxFluidSimulation.OutsideTrayParticle
                && ContainsWorldXZ(position.x, position.z);

        internal Vector2[] BuildLatticeSlots(float spacing, float margin)
        {
            var slots = new List<Vector2>();
            int extent = Mathf.CeilToInt(RadiusMm / spacing);
            for (int iz = -extent; iz <= extent; iz++)
            for (int ix = -extent; ix <= extent; ix++)
            {
                var p = new Vector2(ix * spacing, iz * spacing);
                if (p.sqrMagnitude > RadiusMm * RadiusMm + 1e-4f) continue;
                if (SignedDistanceLocal(p) >= margin)
                    slots.Add(p);
            }
            if (slots.Count == 0)
                return new[] { InteriorPoint };

            Vector2 anchor = InteriorPoint;
            slots.Sort((a, b) =>
            {
                int dist = (a - anchor).sqrMagnitude.CompareTo((b - anchor).sqrMagnitude);
                if (dist != 0) return dist;
                int z = a.y.CompareTo(b.y);
                return z != 0 ? z : a.x.CompareTo(b.x);
            });
            return slots.ToArray();
        }

        private static float SignedArea(Vector2[] polygon)
        {
            float sum = 0f;
            int n = polygon.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = polygon[i];
                Vector2 b = polygon[(i + 1) % n];
                sum += a.x * b.y - b.x * a.y;
            }
            return sum * 0.5f;
        }

        private static Vector2 FindInteriorPoint(Vector2[] polygon)
        {
            const int gridHalf = 8;
            float bestSd = float.NegativeInfinity;
            Vector2 best = Vector2.zero;
            for (int iz = -gridHalf; iz <= gridHalf; iz++)
            for (int ix = -gridHalf; ix <= gridHalf; ix++)
            {
                var p = new Vector2(ix * RadiusMm / gridHalf, iz * RadiusMm / gridHalf);
                bool inside = false;
                float minDistSq = float.PositiveInfinity;
                int n = polygon.Length;
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = polygon[i];
                    Vector2 b = polygon[(i + 1) % n];
                    if ((a.y > p.y) != (b.y > p.y))
                    {
                        float intersectX = a.x + (p.y - a.y) * (b.x - a.x) / (b.y - a.y);
                        if (p.x < intersectX) inside = !inside;
                    }
                    Vector2 ab = b - a;
                    float lenSq = ab.sqrMagnitude;
                    float t = lenSq > 1e-10f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
                    float dSq = (p - (a + t * ab)).sqrMagnitude;
                    if (dSq < minDistSq) minDistSq = dSq;
                }
                float sd = inside ? Mathf.Sqrt(minDistSq) : -Mathf.Sqrt(minDistSq);
                if (sd > bestSd)
                {
                    bestSd = sd;
                    best = p;
                }
            }
            return best;
        }
    }
}
