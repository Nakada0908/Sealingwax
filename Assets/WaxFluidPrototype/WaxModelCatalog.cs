using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Networking;

namespace Sealingwax.Prototype
{
    internal enum WaxModelCategory
    {
        Furnace,
        Spoon,
        Handle,
        Head,
        Mat,
        Spatula,
        Mould,
        Other,
    }

    internal sealed class WaxModelEntry
    {
        internal readonly int Number;
        internal readonly string Series;
        internal readonly string Name;
        internal readonly WaxModelCategory Category;
        internal readonly string Glb;
        internal readonly Vector3? SizeMm;

        internal WaxModelEntry(int number, string series, string name, WaxModelCategory category,
            string glb, Vector3? sizeMm)
        {
            Number = number;
            Series = series;
            Name = name;
            Category = category;
            Glb = glb;
            SizeMm = sizeMm;
        }
    }

    internal static class WaxModelCatalog
    {
        [Serializable]
        private sealed class CatalogDto
        {
            [SerializeField] internal EntryDto[] entries = null;
        }

        [Serializable]
        private sealed class EntryDto
        {
            [SerializeField] internal int number = 0;
            [SerializeField] internal string series = null;
            [SerializeField] internal string name = null;
            [SerializeField] internal string category = null;
            [SerializeField] internal string glb = null;
            [SerializeField] internal float[] size_mm = null;
        }

        private static readonly Dictionary<WaxModelCategory, string> Labels = new()
        {
            [WaxModelCategory.Furnace] = "炉",
            [WaxModelCategory.Spoon] = "スプーン",
            [WaxModelCategory.Handle] = "ハンドル",
            [WaxModelCategory.Head] = "ヘッド",
            [WaxModelCategory.Mat] = "マット",
            [WaxModelCategory.Spatula] = "ヘラ",
            [WaxModelCategory.Mould] = "型",
            [WaxModelCategory.Other] = "その他",
        };

        internal static string CategoryLabel(WaxModelCategory category) => Labels[category];

        internal const string ModelsRelativeDirectory = "ModelCatalog/Models";

        // Resources.Load やファイル読み込み、Application.streamingAssetsPath は静的初期化子からは呼べないため、
        // カタログとモデルの読み込みは初回アクセス時／呼び出し時に遅延させる。
        private static bool loaded;
        private static IReadOnlyList<WaxModelEntry> all;
        private static IReadOnlyList<string> series;
        private static Dictionary<int, WaxModelEntry> byNumber;
        private static Dictionary<WaxModelCategory, IReadOnlyList<WaxModelEntry>> entriesByCategory;
        private static readonly Dictionary<int, GltfImport> loadedModels = new();
        private static readonly Dictionary<int, Task<GltfImport>> pendingLoads = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            ClearModelCache();
            pendingLoads.Clear();
        }

        internal static IReadOnlyList<WaxModelEntry> All
        {
            get { EnsureLoaded(); return all; }
        }

        internal static IReadOnlyList<string> Series
        {
            get { EnsureLoaded(); return series; }
        }

        private static void EnsureLoaded()
        {
            if (loaded) return;

            var entries = Load();
            var numberIndex = new Dictionary<int, WaxModelEntry>(entries.Count);
            var seriesSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seriesList = new List<string>();
            var grouped = new Dictionary<WaxModelCategory, List<WaxModelEntry>>();

            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (!numberIndex.ContainsKey(entry.Number)) numberIndex.Add(entry.Number, entry);
                if (seriesSeen.Add(entry.Series)) seriesList.Add(entry.Series);
                if (!grouped.TryGetValue(entry.Category, out var bucket))
                {
                    bucket = new List<WaxModelEntry>();
                    grouped.Add(entry.Category, bucket);
                }
                bucket.Add(entry);
            }

            var byCategory = new Dictionary<WaxModelCategory, IReadOnlyList<WaxModelEntry>>(grouped.Count);
            foreach (var pair in grouped)
                byCategory.Add(pair.Key, pair.Value.AsReadOnly());

            all = entries;
            series = seriesList.AsReadOnly();
            byNumber = numberIndex;
            entriesByCategory = byCategory;
            loaded = true;
        }

        internal static WaxModelEntry Find(int number)
        {
            EnsureLoaded();
            return byNumber.TryGetValue(number, out var entry) ? entry : null;
        }

        internal static Texture2D LoadThumbnail(int number) =>
            Resources.Load<Texture2D>($"ModelCatalog/Thumbs/{number}");

        internal static string ModelRelativePath(int number) => $"{ModelsRelativeDirectory}/{number}.glb";

        internal static string ModelFilePath(int number) =>
            Path.Combine(Application.streamingAssetsPath, "ModelCatalog", "Models", $"{number}.glb");

        internal static bool IsStreamingAssetsUriBased()
        {
            string root = Application.streamingAssetsPath;
            return !string.IsNullOrEmpty(root) && root.Contains("://");
        }

        internal static string ModelUri(int number) => StreamingAssetUri(ModelRelativePath(number));

        private static string StreamingAssetUri(string relativePath)
        {
            string root = Application.streamingAssetsPath;
            if (IsStreamingAssetsUriBased())
                return $"{root.TrimEnd('/')}/{relativePath}";
            return new Uri(Path.GetFullPath(Path.Combine(root, relativePath))).AbsoluteUri;
        }

        internal static bool HasModelFile(int number)
        {
            if (number <= 0) return false;
            if (IsStreamingAssetsUriBased()) return Find(number) != null;
            string path = ModelFilePath(number);
            return !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        internal static bool IsInDisplayPool(int number) => Find(number) != null && HasModelFile(number);

        // 図鑑を開くだけのときや一覧取得時は GLB を読み込まない（ファイル実在確認のみ）。
        internal static IReadOnlyList<WaxModelEntry> DisplayPool
        {
            get
            {
                var pool = new List<WaxModelEntry>();
                for (int i = 0; i < All.Count; i++)
                {
                    var entry = All[i];
                    if (HasModelFile(entry.Number)) pool.Add(entry);
                }
                return pool.AsReadOnly();
            }
        }

        internal static bool IsModelCached(int number) =>
            loadedModels.TryGetValue(number, out var gltf) && gltf != null && gltf.LoadingDone;

        internal static void ClearModelCache()
        {
            foreach (var pair in loadedModels)
                pair.Value?.Dispose();
            loadedModels.Clear();
        }

        internal static async Task<GltfImport> LoadModelAsync(int number, CancellationToken cancellationToken = default)
        {
            if (number <= 0 || cancellationToken.IsCancellationRequested) return null;

            if (loadedModels.TryGetValue(number, out var cached) && cached != null && cached.LoadingDone)
                return cached;

            if (pendingLoads.TryGetValue(number, out var existingTask))
            {
                var shared = await existingTask;
                return cancellationToken.IsCancellationRequested ? null : shared;
            }

            Task<GltfImport> loadTask = LoadGltfFromStreamingAssetsAsync(ModelRelativePath(number));
            pendingLoads[number] = loadTask;
            try
            {
                GltfImport loadedGltf = await loadTask;
                if (loadedGltf != null && loadedGltf.LoadingDone)
                {
                    if (loadedModels.TryGetValue(number, out var prev) && !ReferenceEquals(prev, loadedGltf))
                        prev?.Dispose();
                    loadedModels[number] = loadedGltf;
                }
                return cancellationToken.IsCancellationRequested ? null : loadedGltf;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[モデルカタログ] {number}.glb の読み込みに失敗しました: {error.Message}");
                return null;
            }
            finally
            {
                if (pendingLoads.TryGetValue(number, out var current) && ReferenceEquals(current, loadTask))
                    pendingLoads.Remove(number);
            }
        }

        internal static async Task<GameObject> InstantiateModelAsync(
            int number,
            Transform parent,
            CancellationToken cancellationToken = default)
        {
            bool hadParent = parent != null;
            GltfImport gltf = await LoadModelAsync(number, cancellationToken);
            if (gltf == null || cancellationToken.IsCancellationRequested || (hadParent && parent == null))
                return null;

            var container = new GameObject(number.ToString("D3"));
            if (parent != null) container.transform.SetParent(parent, false);
            try
            {
                bool ok = await gltf.InstantiateMainSceneAsync(container.transform, cancellationToken);
                if (!ok || cancellationToken.IsCancellationRequested || (hadParent && parent == null))
                {
                    DestroyObject(container);
                    return null;
                }
                return container;
            }
            catch (OperationCanceledException)
            {
                DestroyObject(container);
                return null;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[モデルカタログ] {number}.glb の生成に失敗しました: {error.Message}");
                DestroyObject(container);
                return null;
            }
        }

        private static async Task<byte[]> ReadModelBytesAsync(string relativePath, string uri)
        {
            if (!IsStreamingAssetsUriBased())
            {
                string filePath = Path.Combine(Application.streamingAssetsPath, relativePath);
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                    return null;
            }

            using var request = UnityWebRequest.Get(uri);
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone)
                await Task.Yield();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[GLB] {relativePath} の取得に失敗しました ({uri}): {request.error}");
                return null;
            }

            byte[] data = request.downloadHandler?.data;
            if (data == null || data.Length == 0)
            {
                Debug.LogWarning($"[GLB] {relativePath} のデータが空です ({uri})。");
                return null;
            }
            return data;
        }

        // 商品番号によるキャッシュを介さずに読み込む。返したモデルの破棄は呼び出し側が担う。
        internal static async Task<GltfImport> LoadGltfFromStreamingAssetsAsync(string relativePath)
        {
            GltfImport gltf = null;
            try
            {
                string uri = StreamingAssetUri(relativePath);
                byte[] bytes = await ReadModelBytesAsync(relativePath, uri);
                if (bytes == null) return null;

                // EditMode では DontDestroyOnLoad の既定 DeferAgent が停止し得るため UninterruptedDeferAgent を使う。
                IDeferAgent deferAgent = Application.isPlaying ? null : new UninterruptedDeferAgent();
                gltf = new GltfImport(deferAgent: deferAgent);
                bool ok = await gltf.LoadGltfBinary(bytes, new Uri(uri));
                if (!ok || !gltf.LoadingDone)
                {
                    gltf.Dispose();
                    Debug.LogWarning($"[GLB] {relativePath} の glTFast 解析に失敗しました。");
                    return null;
                }
                return gltf;
            }
            catch (Exception error)
            {
                gltf?.Dispose();
                Debug.LogWarning($"[GLB] {relativePath} の読み込み中に例外が発生しました: {error.Message}");
                return null;
            }
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        internal static IReadOnlyList<WaxModelEntry> ByCategory(WaxModelCategory category)
        {
            EnsureLoaded();
            return entriesByCategory.TryGetValue(category, out var entries) ? entries : Array.Empty<WaxModelEntry>();
        }

        internal static bool ContainsIgnoreCase(string text, string query) =>
            text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

        internal static bool MatchesQuery(WaxModelEntry entry, string query) =>
            ContainsIgnoreCase(entry.Series, query) || ContainsIgnoreCase(entry.Name, query);

        internal static IReadOnlyList<WaxModelEntry> SearchSeries(string query) =>
            SearchBy(query, entry => entry.Series);

        internal static IReadOnlyList<WaxModelEntry> SearchName(string query) =>
            SearchBy(query, entry => entry.Name);

        private static IReadOnlyList<WaxModelEntry> SearchBy(string query, Func<WaxModelEntry, string> selector)
        {
            if (string.IsNullOrEmpty(query)) return All;
            var matches = new List<WaxModelEntry>();
            for (int i = 0; i < All.Count; i++)
            {
                var entry = All[i];
                if (ContainsIgnoreCase(selector(entry), query)) matches.Add(entry);
            }
            return matches.AsReadOnly();
        }

        private static IReadOnlyList<WaxModelEntry> Load()
        {
            var asset = Resources.Load<TextAsset>("ModelCatalog/catalog");
            if (asset == null) throw new InvalidOperationException("モデルカタログが見つかりません。");

            var catalog = JsonUtility.FromJson<CatalogDto>(asset.text);
            if (catalog?.entries == null) throw new FormatException("モデルカタログの entries がありません。");

            var categories = new Dictionary<string, WaxModelCategory>(Labels.Count);
            foreach (var pair in Labels)
                categories.Add(pair.Value, pair.Key);

            var entries = new List<WaxModelEntry>(catalog.entries.Length);
            foreach (var dto in catalog.entries)
            {
                if (!categories.TryGetValue(dto.category, out var category))
                    throw new FormatException($"モデル {dto.number} のカテゴリが不明です。{dto.category}");

                Vector3? size = null;
                if (dto.size_mm != null && dto.size_mm.Length != 0)
                {
                    if (dto.size_mm.Length != 3)
                        throw new FormatException($"モデル {dto.number} の寸法が不正です。");
                    size = new Vector3(dto.size_mm[0], dto.size_mm[1], dto.size_mm[2]);
                }
                entries.Add(new WaxModelEntry(dto.number, dto.series, dto.name, category, dto.glb, size));
            }
            return entries.AsReadOnly();
        }
    }
}
