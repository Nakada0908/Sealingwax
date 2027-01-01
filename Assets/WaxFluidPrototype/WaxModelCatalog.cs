using System;
using System.Collections.Generic;
using UnityEngine;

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

        // Resources.Load は MonoBehaviour のコンストラクタや静的初期化子からは呼べないため、
        // カタログの読み込みは静的コンストラクタでは行わず、初回アクセス時に遅延させる。
        private static bool loaded;
        private static IReadOnlyList<WaxModelEntry> all;
        private static IReadOnlyList<string> series;
        private static Dictionary<int, WaxModelEntry> byNumber;
        private static Dictionary<WaxModelCategory, IReadOnlyList<WaxModelEntry>> entriesByCategory;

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

        internal static string ModelResourcePath(int number) => $"ModelCatalog/Models/{number}";

        internal static GameObject LoadModel(int number) =>
            Resources.Load<GameObject>(ModelResourcePath(number));

        internal static bool IsInDisplayPool(int number) => Find(number) != null && LoadModel(number) != null;

        // 図鑑を開くだけのときは GLB を読み込まない。
        internal static IReadOnlyList<WaxModelEntry> DisplayPool
        {
            get
            {
                var pool = new List<WaxModelEntry>();
                for (int i = 0; i < All.Count; i++)
                {
                    var entry = All[i];
                    if (LoadModel(entry.Number) != null) pool.Add(entry);
                }
                return pool.AsReadOnly();
            }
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
