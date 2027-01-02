using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // スプーンと拡大表示で、形ごとに同じ表示メッシュを共有する。
    internal sealed class WaxBeadModels
    {
        internal static readonly IReadOnlyDictionary<string, string> Files = new Dictionary<string, string>
        {
            [WaxShopCatalog.ShapeId] = "wax_grain_octagon_506.glb",
            ["sphere"] = "wax_grain_sphere_507.glb",
            ["heart"] = "wax_grain_heart_508.glb",
            ["star"] = "wax_grain_star_509.glb",
            ["sunflower"] = "wax_grain_sunflower_510.glb",
            ["duck"] = "wax_grain_duck_511.glb",
            ["paw"] = "wax_grain_paw_512.glb",
        };

        private readonly Func<string, Task<GltfImport>> load;
        private readonly Dictionary<string, Task<(Mesh Mesh, float Smoothness)>> loads = new();
        private bool disposed;

        internal WaxBeadModels(Func<string, Task<GltfImport>> load = null)
        {
            this.load = load ?? WaxModelCatalog.LoadGltfFromStreamingAssetsAsync;
        }

        internal Task Loading => Task.WhenAll(loads.Values);

        internal (Mesh Mesh, float Smoothness) Get(string shapeId)
        {
            if (disposed) return default;
            shapeId = WaxShopCatalog.NormalizeShapeId(shapeId);
            if (!Files.TryGetValue(shapeId, out string file)) return default;
            if (!loads.TryGetValue(shapeId, out var pending))
            {
                pending = LoadAsync(shapeId, file);
                loads.Add(shapeId, pending);
            }
            return pending.IsCompletedSuccessfully ? pending.Result : default;
        }

        private async Task<(Mesh Mesh, float Smoothness)> LoadAsync(string shapeId, string file)
        {
            try
            {
                using var model = await load($"WorkshopProps/{file}");
                if (model == null || disposed) return default;

                // 506〜512 は変換のない単一ノード・単一メッシュ。
                Mesh source = model.GetMesh(0, 0);
                var wax = model.GetSourceMaterial()?.PbrMetallicRoughness;
                if (source == null || wax == null) return default;
                return (Normalize(shapeId, source), 1f - wax.roughnessFactor);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[ワックス粒] {file} の読み込みに失敗しました。{error.Message}");
                return default;
            }
        }

        private static Mesh Normalize(string shapeId, Mesh source)
        {
            // 生成メッシュと同じく、中心を原点にして XZ の最大幅と Y の厚みを各1にする。
            Bounds bounds = source.bounds;
            float width = Mathf.Max(bounds.size.x, bounds.size.z);
            float height = bounds.size.y;
            if (!(width > 0f && height > 0f)) return null;

            Vector3[] vertices = source.vertices;
            Vector3[] normals = source.normals;
            if (vertices.Length == 0 || normals.Length != vertices.Length) return null;
            Vector3 dimensions = new(width, height, width);
            Vector3 scale = new(1f / width, 1f / height, 1f / width);
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = Vector3.Scale(vertices[i] - bounds.center, scale);
                // 非一様な拡縮に合わせて法線には逆倍率を掛ける。
                normals[i] = Vector3.Scale(normals[i], dimensions).normalized;
            }

            // glTFast の破棄後も座り計算で頂点を参照できるよう、独立したメッシュを作る。
            return new Mesh { name = shapeId, vertices = vertices, normals = normals, triangles = source.triangles };
        }

        internal void Dispose()
        {
            disposed = true;
            foreach (var pending in loads.Values)
                if (pending.IsCompletedSuccessfully && pending.Result.Mesh != null)
                    CoreUtils.Destroy(pending.Result.Mesh);
            loads.Clear();
        }
    }
}
