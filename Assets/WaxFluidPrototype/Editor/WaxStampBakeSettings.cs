using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Registration belongs to the Editor. Runtime prefabs depend only on the baked heightfield and display assets.
    internal sealed class WaxStampBakeSettings : ScriptableObject
    {
        private const string SettingsFolder = WaxStampBaker.AssetsRoot + "/Editor/StampBakeSettings";
        [SerializeField] private string sourceGuid;
        [SerializeField] private string stem;
        [SerializeField] private float signedDepth = WaxStampTestPattern.Depth;
        [SerializeField] private WaxStampBottomDirection bottomDirection;

        internal string SourcePath => AssetDatabase.GUIDToAssetPath(sourceGuid);
        internal float SignedDepth => signedDepth;
        internal WaxStampBottomDirection BottomDirection => bottomDirection;

        internal static WaxStampBakeSettings Find(string sourcePath)
        {
            string guid = AssetDatabase.AssetPathToGUID(sourcePath);
            return AssetDatabase.LoadAssetAtPath<WaxStampBakeSettings>($"{SettingsFolder}/{guid}.asset");
        }

        internal static GameObject Model(string path) => string.IsNullOrEmpty(path)
            ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);

        internal static WaxStampBakePreview Convert(string path, float depth, WaxStampBottomDirection direction)
        {
            if (IsPng(path)) return WaxStampPng.Convert(path, depth);
            GameObject model = Model(path);
            if (model == null) throw new InvalidDataException("変換元の静的メッシュが見つかりません。");
            return WaxStampFbx.Convert(model, direction);
        }

        internal static bool IsPng(string path) => string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase);

        internal static WaxStampHead Write(string sourcePath, float depth, WaxStampBottomDirection direction, WaxStampBakePreview preview)
        {
            var settings = Find(sourcePath);
            string guid = AssetDatabase.AssetPathToGUID(sourcePath);
            string label = Path.GetFileNameWithoutExtension(sourcePath);
            string output = settings == null
                ? $"{WaxStampBaker.AssetsRoot}/GeneratedStamps/{label}-{guid.Substring(0, 8)}/{label}"
                : settings.stem;
            var head = WaxStampBaker.Write(output, label, preview, Model(sourcePath));
            if (settings == null)
            {
                WaxStampBaker.EnsureFolder(SettingsFolder);
                settings = CreateInstance<WaxStampBakeSettings>();
                settings.sourceGuid = guid;
                settings.stem = output;
                AssetDatabase.CreateAsset(settings, $"{SettingsFolder}/{guid}.asset");
            }
            settings.signedDepth = depth;
            settings.bottomDirection = direction;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            return head;
        }

        internal static void RebakeSources(HashSet<string> changed)
        {
            if (!AssetDatabase.IsValidFolder(SettingsFolder)) return;
            foreach (string guid in AssetDatabase.FindAssets("t:WaxStampBakeSettings", new[] { SettingsFolder }))
            {
                var settings = AssetDatabase.LoadAssetAtPath<WaxStampBakeSettings>(AssetDatabase.GUIDToAssetPath(guid));
                if (settings == null || !changed.Contains(settings.SourcePath)) continue;
                string path = settings.SourcePath;
                try
                {
                    var preview = Convert(path, settings.SignedDepth, settings.BottomDirection);
                    preview.LogWarnings(settings);
                    if (preview.CanBake)
                        WaxStampBaker.Write(settings.stem, Path.GetFileNameWithoutExtension(path), preview, Model(path));
                    else
                        Debug.LogError($"[ヘッド生成] 再ベイクを中止しました。{path}", settings);
                }
                catch (Exception error)
                {
                    Debug.LogException(error, settings);
                }
            }
        }
    }

    internal sealed class WaxStampSourcePostprocessor : AssetPostprocessor
    {
        private static readonly HashSet<string> Pending = new();

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (string path in imported) Queue(path);
            foreach (string path in moved) Queue(path);
            if (Pending.Count == 0) return;
            EditorApplication.delayCall -= Rebake;
            EditorApplication.delayCall += Rebake;
        }

        private static void Queue(string path)
        {
            if (path.StartsWith(WaxStampBaker.AssetsRoot + "/GeneratedStamps/", StringComparison.Ordinal)
                || path.StartsWith(WaxStampBaker.ProductFolder + "/", StringComparison.Ordinal))
                return;
            if (WaxStampBakeSettings.Find(path) != null) Pending.Add(path);
        }

        private static void Rebake()
        {
            var changed = new HashSet<string>(Pending);
            Pending.Clear();
            WaxStampBakeSettings.RebakeSources(changed);
        }
    }
}
