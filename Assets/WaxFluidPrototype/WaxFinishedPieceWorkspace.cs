using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // 完成台上に置かれた完成品をローカルメッシュ＋塗りテクスチャで描画するプレゼンター。
    internal sealed class WaxFinishedPiecePresenter : IDisposable
    {
        private static readonly int FreehandPenTexId = Shader.PropertyToID("_FreehandPenTex");
        private static readonly int FreehandPenResolutionId = Shader.PropertyToID("_FreehandPenResolution");
        private static readonly Color DefaultWaxColor = new(0.65f, 0.15f, 0.15f, 1f);

        private readonly GameObject pieceObject;
        private readonly MeshFilter meshFilter;
        private readonly MeshRenderer meshRenderer;
        private readonly Material material;
        private readonly MaterialPropertyBlock properties = new();
        private Mesh mesh;

        internal GameObject PieceObject => pieceObject;
        internal Vector3 WorldPosition => pieceObject != null ? pieceObject.transform.position : Vector3.zero;
        internal bool IsVisible => pieceObject != null && pieceObject.activeSelf;

        internal WaxFinishedPiecePresenter(Transform parent)
        {
            pieceObject = new GameObject("完成台の完成品");
            if (parent != null)
                pieceObject.transform.SetParent(parent, worldPositionStays: true);
            pieceObject.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            pieceObject.transform.localScale = Vector3.one;
            pieceObject.SetActive(false);

            meshFilter = pieceObject.AddComponent<MeshFilter>();
            meshRenderer = pieceObject.AddComponent<MeshRenderer>();
            meshRenderer.shadowCastingMode = ShadowCastingMode.On;
            meshRenderer.receiveShadows = true;

            Shader shader = Resources.Load<Shader>("WaxFinishedPiece")
                ?? Shader.Find("Sealingwax/Prototype Finished Piece")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard");
            if (shader != null)
            {
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                meshRenderer.sharedMaterial = material;
            }
            SyncPaintTexture(null);
        }

        internal void SetWorldPosition(Vector3 worldPosition)
        {
            if (pieceObject == null) return;
            pieceObject.transform.SetPositionAndRotation(worldPosition, Quaternion.identity);
            pieceObject.transform.localScale = Vector3.one;
        }

        internal void SetVisible(bool visible)
        {
            if (pieceObject != null && pieceObject.activeSelf != visible)
                pieceObject.SetActive(visible);
        }

        internal void SyncPaintTexture(WaxFreehandPenLayer penLayer)
        {
            if (meshRenderer == null) return;
            bool hasPen = penLayer != null && penLayer.HasStrokes && penLayer.Texture != null;
            properties.SetTexture(FreehandPenTexId, hasPen ? penLayer.Texture : Texture2D.blackTexture);
            properties.SetFloat(FreehandPenResolutionId, hasPen ? WaxFreehandPenLayer.Resolution : 0f);
            meshRenderer.SetPropertyBlock(properties);
        }

        internal void RebuildMesh(WaxFinishedPiece piece, WaxFreehandSurfacePicker picker)
        {
            if (meshFilter == null) return;
            Mesh next = BuildMesh(piece, picker);
            if (mesh != null) CoreUtils.Destroy(mesh);
            mesh = next;
            meshFilter.sharedMesh = mesh;
        }

        private static Mesh BuildMesh(WaxFinishedPiece piece, WaxFreehandSurfacePicker picker)
        {
            Color baseColor = DefaultWaxColor;
            if (piece != null && !piece.ColourTotals.IsZero)
            {
                long count = piece.ParticleCount > 0 ? piece.ParticleCount : WaxBeadMelting.DefaultBatchParticles;
                baseColor = piece.ColourTotals.MeanColor(count);
                baseColor.a = 1f;
            }

            const float halfExtent = WaxFreehandPenLayer.HalfExtent;
            const float extent = WaxFreehandPenLayer.Extent;

            if (picker != null && picker.IsValid)
            {
                float[] localHeights = picker.CopyHeights();
                if (localHeights != null && localHeights.Length == WaxFreehandSurfacePicker.GridSize * WaxFreehandSurfacePicker.GridSize)
                    return BuildHeightGridMesh(localHeights, WaxFreehandSurfacePicker.GridSize, halfExtent, extent, baseColor);
            }

            if (piece != null && piece.HeightMapBase64 != null)
            {
                float[,] snapshot = WaxFinishedPiece.RestoreHeightMap(piece.HeightMapBase64);
                if (snapshot != null)
                {
                    int n = WaxFinishedPiece.SnapshotResolution;
                    var flat = new float[n * n];
                    for (int z = 0; z < n; z++)
                    for (int x = 0; x < n; x++)
                        flat[z * n + x] = snapshot[z, x] > 0f ? snapshot[z, x] : -1f;
                    float span = piece.SizeMm > 0f ? piece.SizeMm : WaxFinishedPiece.SnapshotSizeMm;
                    return BuildHeightGridMesh(flat, n, span * 0.5f, span, baseColor);
                }
            }

            return new Mesh { name = "FinishedPieceEmpty" };
        }

        private static Mesh BuildHeightGridMesh(float[] heights, int gridSize, float meshHalfExtent, float meshExtent, Color baseColor)
        {
            float cellSize = meshExtent / gridSize;
            const float uvExtent = WaxFreehandPenLayer.Extent;
            const float uvHalfExtent = WaxFreehandPenLayer.HalfExtent;

            var vertices = new List<Vector3>(gridSize * gridSize);
            var uvs = new List<Vector2>(gridSize * gridSize);
            var colors = new List<Color>(gridSize * gridSize);
            var triangles = new List<int>(gridSize * gridSize * 6);
            var vertexIndex = new int[gridSize * gridSize];
            for (int i = 0; i < vertexIndex.Length; i++) vertexIndex[i] = -1;

            for (int z = 0; z < gridSize; z++)
            for (int x = 0; x < gridSize; x++)
            {
                int cell = z * gridSize + x;
                float h = heights[cell];
                if (h <= 0f) continue;

                float lx = (x + 0.5f) * cellSize - meshHalfExtent;
                float lz = (z + 0.5f) * cellSize - meshHalfExtent;
                vertexIndex[cell] = vertices.Count;
                vertices.Add(new Vector3(lx, h, lz));
                uvs.Add(new Vector2((lx + uvHalfExtent) / uvExtent, (lz + uvHalfExtent) / uvExtent));
                colors.Add(baseColor);
            }

            // 上面（+Y 向き：Unity 左手座標系で CCW 外向き法線）
            for (int z = 0; z < gridSize - 1; z++)
            for (int x = 0; x < gridSize - 1; x++)
            {
                int i00 = vertexIndex[z * gridSize + x];
                int i10 = vertexIndex[z * gridSize + x + 1];
                int i01 = vertexIndex[(z + 1) * gridSize + x];
                int i11 = vertexIndex[(z + 1) * gridSize + x + 1];
                if (i00 >= 0 && i10 >= 0 && i01 >= 0 && i11 >= 0)
                {
                    triangles.Add(i00);
                    triangles.Add(i01);
                    triangles.Add(i10);
                    triangles.Add(i10);
                    triangles.Add(i01);
                    triangles.Add(i11);
                }
            }

            // 外周スカート（y = 0 まで下ろして側面の穴を防ぐ）
            void AddSkirtEdge(int ax, int az, int bx, int bz)
            {
                int ia = zCellIndex(ax, az, gridSize, vertexIndex);
                int ib = zCellIndex(bx, bz, gridSize, vertexIndex);
                if (ia < 0 || ib < 0) return;
                Vector3 pa = vertices[ia];
                Vector3 pb = vertices[ib];
                Vector2 uva = uvs[ia];
                Vector2 uvb = uvs[ib];
                int v0 = vertices.Count;
                vertices.Add(pa);
                vertices.Add(pb);
                vertices.Add(new Vector3(pa.x, 0f, pa.z));
                vertices.Add(new Vector3(pb.x, 0f, pb.z));
                uvs.Add(uva);
                uvs.Add(uvb);
                uvs.Add(uva);
                uvs.Add(uvb);
                colors.Add(baseColor);
                colors.Add(baseColor);
                colors.Add(baseColor);
                colors.Add(baseColor);
                triangles.Add(v0);
                triangles.Add(v0 + 1);
                triangles.Add(v0 + 2);
                triangles.Add(v0 + 1);
                triangles.Add(v0 + 3);
                triangles.Add(v0 + 2);
            }

            for (int z = 0; z < gridSize - 1; z++)
            for (int x = 0; x < gridSize - 1; x++)
            {
                if (vertexIndex[z * gridSize + x] < 0) continue;
                bool hasLeft = x > 0 && vertexIndex[z * gridSize + x - 1] >= 0;
                bool hasRight = x + 1 < gridSize && vertexIndex[z * gridSize + x + 1] >= 0;
                bool hasBack = z > 0 && vertexIndex[(z - 1) * gridSize + x] >= 0;
                bool hasFront = z + 1 < gridSize && vertexIndex[(z + 1) * gridSize + x] >= 0;
                if (!hasBack && hasRight) AddSkirtEdge(x, z, x + 1, z);
                if (!hasFront && hasRight) AddSkirtEdge(x + 1, z, x, z);
                if (!hasLeft && hasFront) AddSkirtEdge(x, z + 1, x, z);
                if (!hasRight && hasFront) AddSkirtEdge(x, z, x, z + 1);
            }

            var built = new Mesh
            {
                name = "FinishedPiece",
                indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                hideFlags = HideFlags.HideAndDontSave,
            };
            built.SetVertices(vertices);
            built.SetUVs(0, uvs);
            built.SetColors(colors);
            built.SetTriangles(triangles, 0);
            built.RecalculateNormals();
            built.RecalculateBounds();
            return built;
        }

        private static int zCellIndex(int x, int z, int gridSize, int[] vertexIndex)
        {
            if (x < 0 || x >= gridSize || z < 0 || z >= gridSize) return -1;
            return vertexIndex[z * gridSize + x];
        }

        public void Dispose()
        {
            if (mesh != null)
            {
                CoreUtils.Destroy(mesh);
                mesh = null;
            }
            if (material != null)
            {
                CoreUtils.Destroy(material);
            }
            if (pieceObject != null)
            {
                CoreUtils.Destroy(pieceObject);
            }
        }
    }

    // 完成台上の完成品1件の塗り編集ワークスペース。入力・描画・永続化を完成品ローカル座標で完結させる。
    internal sealed class WaxFinishedPieceWorkspace : IDisposable
    {
        private WaxFinishedPiece activePiece;
        private readonly WaxFreehandPenLayer penLayer = new();
        private readonly WaxFreehandSurfacePicker surfacePicker = new();
        private readonly WaxFinishedPiecePresenter presenter;
        private Vector3 pieceWorldPosition;

        internal WaxFinishedPiece ActivePiece => activePiece;
        internal WaxFreehandPenLayer PenLayer => penLayer;
        internal WaxFreehandSurfacePicker SurfacePicker => surfacePicker;
        internal WaxFinishedPiecePresenter Presenter => presenter;
        internal Vector3 PieceWorldPosition => pieceWorldPosition;
        internal bool HasPaintablePiece =>
            activePiece != null && activePiece.Location == WaxPieceLocation.Hand && surfacePicker.IsValid;
        internal bool HasStrokes => HasPaintablePiece && penLayer.HasStrokes;

        internal WaxFinishedPieceWorkspace(Transform parent)
        {
            presenter = new WaxFinishedPiecePresenter(parent);
        }

        internal void BindPiece(WaxFinishedPiece piece, Vector3 worldPosition)
        {
            if (piece == null || piece.Location != WaxPieceLocation.Hand
                || piece.PaintData == null || !piece.PaintData.TryRestoreSurfacePicker(surfacePicker))
            {
                Unbind();
                return;
            }

            activePiece = piece;
            piece.PaintData.RestorePenLayer(penLayer);
            pieceWorldPosition = worldPosition;
            presenter.SetWorldPosition(worldPosition);
            presenter.RebuildMesh(piece, surfacePicker);
            presenter.SyncPaintTexture(penLayer);
            presenter.SetVisible(true);
        }

        internal void Unbind()
        {
            activePiece = null;
            surfacePicker.Invalidate();
            penLayer.Clear();
            presenter.SyncPaintTexture(null);
            presenter.SetVisible(false);
        }

        internal void UpdateWorldPosition(Vector3 worldPosition)
        {
            pieceWorldPosition = worldPosition;
            presenter.SetWorldPosition(worldPosition);
        }

        internal void SyncFromProductState(WaxProductState state, Vector3 worldPosition, long? preferredPieceId = null)
        {
            if (state == null)
            {
                Unbind();
                return;
            }

            WaxFinishedPiece target = null;
            if (preferredPieceId.HasValue)
            {
                var preferred = state.FindPiece(preferredPieceId.Value);
                if (IsPaintableCandidate(preferred)) target = preferred;
            }
            if (target == null && activePiece != null)
            {
                var current = state.FindPiece(activePiece.PieceId);
                if (IsPaintableCandidate(current)) target = current;
            }
            if (target == null)
            {
                var pieces = state.FinishedPieces;
                for (int i = pieces.Count - 1; i >= 0; i--)
                {
                    if (!IsPaintableCandidate(pieces[i])) continue;
                    target = pieces[i];
                    break;
                }
            }

            if (target == null)
            {
                Unbind();
                return;
            }
            if (ReferenceEquals(target, activePiece) && surfacePicker.IsValid)
            {
                UpdateWorldPosition(worldPosition);
                return;
            }
            BindPiece(target, worldPosition);
        }

        private static bool IsPaintableCandidate(WaxFinishedPiece piece)
            => piece != null && piece.Location == WaxPieceLocation.Hand
                && piece.PaintData != null && piece.PaintData.HasPaintSurface;

        internal bool TryRaycastWorld(Ray worldRay, out Vector2 localXZ)
        {
            localXZ = default;
            if (!HasPaintablePiece) return false;
            return surfacePicker.TryProjectWorldToLocal(worldRay, pieceWorldPosition, out localXZ);
        }

        internal bool TryPaintLocalSegment(Vector2 startLocalXZ, Vector2 endLocalXZ, float radius,
            WaxPenColor color, bool persistToPiece = true)
        {
            if (!HasPaintablePiece) return false;
            penLayer.PaintLocalSegment(startLocalXZ, endLocalXZ, radius, color, surfacePicker);
            if (persistToPiece) activePiece.SyncPaintFromLayer(penLayer);
            presenter.SyncPaintTexture(penLayer);
            return true;
        }

        internal bool TryPaintWorldRaySegment(Ray startWorldRay, Ray endWorldRay, float radius,
            WaxPenColor color, bool persistToPiece = true)
        {
            if (!TryRaycastWorld(startWorldRay, out Vector2 startLocalXZ)) return false;
            if (!TryRaycastWorld(endWorldRay, out Vector2 endLocalXZ)) return false;
            return TryPaintLocalSegment(startLocalXZ, endLocalXZ, radius, color, persistToPiece);
        }

        internal void CommitPaintToPiece()
        {
            if (HasPaintablePiece) activePiece.SyncPaintFromLayer(penLayer);
        }

        internal bool TryClearPaint(bool persistToPiece = true)
        {
            if (!HasPaintablePiece) return false;
            penLayer.Clear();
            if (persistToPiece) activePiece.ClearPaint();
            presenter.SyncPaintTexture(penLayer);
            return true;
        }

        public void Dispose()
        {
            activePiece = null;
            surfacePicker.Invalidate();
            penLayer.Dispose();
            presenter.Dispose();
        }
    }
}
