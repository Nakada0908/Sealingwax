using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Sealingwax.Prototype
{
    internal sealed class WaxStampBakePreview
    {
        internal readonly float[] Depth = new float[WaxStampHeightfield.Size * WaxStampHeightfield.Size];
        internal byte[] Marks;
        internal Quaternion DisplayRotation;
        internal Vector3 DisplayOffset;
        internal float DisplayScale;
        internal bool CanBake { get; private set; } = true;
        internal readonly List<string> Warnings = new();

        internal void Warn(string message) => Warnings.Add(message);

        internal void Fail(string message)
        {
            CanBake = false;
            Warn(message);
        }

        internal Texture2D MakePreviewTexture()
        {
            const int size = WaxStampHeightfield.Size;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point
            };
            var pixels = new Color32[Depth.Length];
            var dot = new Vector2(-7.7f, 5.8f);
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                int index = z * size + x;
                Vector2 local = WaxStampHeightfield.TexelCenter(x, z);
                byte gray = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(Depth[index] / WaxStampHeightfield.DepthRange));
                var color = new Color32(gray, gray, gray, 255);
                if (local.sqrMagnitude >= WaxStampHeightfield.Radius * WaxStampHeightfield.Radius)
                    color = new Color32(44, 48, 55, 255);
                byte mark = Marks?[index] ?? 0;
                if ((mark & 1) != 0) color = new Color32(234, 79, 76, 255);
                if ((mark & 2) != 0) color = new Color32(255, 210, 85, 255);
                if ((mark & 4) != 0) color = new Color32(176, 116, 245, 255);
                if ((local - dot).sqrMagnitude < 0.26f * 0.26f) color = new Color32(77, 234, 230, 255);
                pixels[index] = color;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        internal void LogWarnings(Object context)
        {
            foreach (string warning in Warnings) Debug.LogWarning($"[ヘッド生成] {warning}", context);
        }
    }

    internal static class WaxStampBaker
    {
        internal const string Menu = "シーリングワックス/ヘッド生成/";
        internal const string AssetsRoot = "Assets/WaxFluidPrototype";
        internal const string ProductFolder = AssetsRoot + "/Resources/Stamps";

        [MenuItem(Menu + "雪の結晶（製品）を焼成")]
        private static void BakeSnowflake()
        {
            const string stem = ProductFolder + "/Snowflake";
            var preview = new WaxStampBakePreview();
            ushort[] snowflake = WaxStampTestPattern.RasterizeHeightfield(includeBars: false);
            for (int i = 0; i < snowflake.Length; i++)
                preview.Depth[i] = snowflake[i] * WaxStampHeightfield.DepthUnit;

            var head = Write(stem, "雪の結晶", preview);
            var window = EditorWindow.GetWindow<WaxStampBakeWindow>();
            window.ShowSnowflake(preview);
            Selection.activeObject = head.gameObject;
        }

        internal static WaxStampHead Write(string stem, string label, WaxStampBakePreview preview, GameObject model = null)
        {
            if (!preview.CanBake) throw new InvalidOperationException("プレビューに焼成できない箇所があります。");
            EnsureFolder(Path.GetDirectoryName(stem).Replace('\\', '/'));
            string texturePath = stem + "Heightfield.asset";
            string prefabPath = stem + "Head.prefab";
            var oldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var oldHead = oldPrefab == null ? null : oldPrefab.GetComponent<WaxStampHead>();
            if (oldPrefab != null && oldHead == null)
                throw new InvalidOperationException($"生成先に別の Prefab が存在します。{prefabPath}");
            var texture = WriteHeightfield(texturePath, preview.Depth);
            var host = new GameObject(Path.GetFileName(stem) + "Head");
            try
            {
                var head = host.AddComponent<WaxStampHead>();
                head.Configure(texture, oldHead != null ? oldHead.DisplayName : label, oldHead != null ? oldHead.Price : 0);
                if (model != null) AddModelDisplay(host.transform, model, preview);
                else AddMapDisplay(host.transform, texture, texturePath);
                AssetDatabase.SaveAssets();
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(host, prefabPath, out bool saved);
                if (!saved) throw new IOException($"ヘッドの Prefab を保存できません。{prefabPath}");
                Debug.Log($"[ヘッド生成] {prefabPath} 凹部体積 {head.RecessVolume:F3} mm³", prefab);
                return prefab.GetComponent<WaxStampHead>();
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        private static Texture2D WriteHeightfield(string path, float[] depth)
        {
            const int size = WaxStampHeightfield.Size;
            const float radius = WaxStampHeightfield.Radius;
            var pixels = new ushort[size * size];
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                if (WaxStampHeightfield.TexelCenter(x, z).sqrMagnitude >= radius * radius) continue;
                int index = z * size + x;
                pixels[index] = (ushort)Mathf.RoundToInt(ushort.MaxValue * Mathf.Clamp01(depth[index] / WaxStampHeightfield.DepthRange));
            }

            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing != null && existing is not Texture2D)
                throw new InvalidOperationException($"生成先に別のアセットが存在します。{path}");
            var texture = existing as Texture2D;
            if (texture == null)
            {
                texture = WaxStampHeightfield.CreateTexture(pixels, Path.GetFileNameWithoutExtension(path));
                AssetDatabase.CreateAsset(texture, path);
            }
            else
            {
                texture.filterMode = FilterMode.Bilinear;
                texture.wrapMode = TextureWrapMode.Clamp;
                if (!WaxStampHeightfield.IsCompatible(texture))
                    throw new InvalidOperationException($"生成先の高さマップ形式が一致しません。{path}");
                texture.SetPixelData(pixels, 0);
                texture.Apply(updateMipmaps: false);
                EditorUtility.SetDirty(texture);
            }
            return texture;
        }

        private static void AddMapDisplay(Transform root, Texture2D texture, string texturePath)
        {
            Mesh updated = WaxStampDisplayMesh.Build(texture);
            var mesh = FindSubAsset<Mesh>(texturePath);
            if (mesh == null)
            {
                mesh = updated;
                AssetDatabase.AddObjectToAsset(mesh, texture);
            }
            else
            {
                EditorUtility.CopySerialized(updated, mesh);
                EditorUtility.SetDirty(mesh);
                Object.DestroyImmediate(updated);
            }

            var material = FindSubAsset<Material>(texturePath);
            if (material == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) throw new InvalidOperationException("URP Lit シェーダーが見つかりません。");
                material = new Material(shader) { name = "Stamp Brass" };
                material.SetColor("_BaseColor", new Color(0.81f, 0.54f, 0.22f));
                material.SetFloat("_Metallic", 0.4f);
                material.SetFloat("_Smoothness", 0.53f);
                AssetDatabase.AddObjectToAsset(material, texture);
            }

            var child = new GameObject("Display", typeof(MeshFilter), typeof(MeshRenderer));
            child.transform.SetParent(root, false);
            child.GetComponent<MeshFilter>().sharedMesh = mesh;
            child.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static T FindSubAsset<T>(string path) where T : Object
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is T match) return match;
            return null;
        }

        private static void AddModelDisplay(Transform root, GameObject model, WaxStampBakePreview preview)
        {
            var display = new GameObject("Display").transform;
            display.SetParent(root, false);
            display.SetLocalPositionAndRotation(preview.DisplayOffset, preview.DisplayRotation);
            display.localScale = Vector3.one * preview.DisplayScale;
            CopyMeshHierarchy(model.transform, display);

            static void CopyMeshHierarchy(Transform source, Transform target)
            {
                if (source.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null)
                {
                    target.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    if (source.TryGetComponent(out MeshRenderer renderer))
                        target.gameObject.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
                }
                foreach (Transform original in source)
                {
                    var child = new GameObject(original.name).transform;
                    child.SetParent(target, false);
                    child.SetLocalPositionAndRotation(original.localPosition, original.localRotation);
                    child.localScale = original.localScale;
                    CopyMeshHierarchy(original, child);
                }
            }
        }

        internal static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
