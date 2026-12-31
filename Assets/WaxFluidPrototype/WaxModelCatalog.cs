using System;
using System.Collections.Generic;
using System.Linq;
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

        internal static IReadOnlyList<WaxModelEntry> All { get; } = Load();
        internal static IReadOnlyList<string> Series { get; } = Array.AsReadOnly(
            All.Select(entry => entry.Series).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());

        internal static WaxModelEntry Find(int number) =>
            All.FirstOrDefault(entry => entry.Number == number);

        internal static Texture2D LoadThumbnail(int number) =>
            Resources.Load<Texture2D>($"ModelCatalog/Thumbs/{number}");

        internal static string ModelResourcePath(int number) => $"ModelCatalog/Models/{number}";

        internal static GameObject LoadModel(int number) =>
            Resources.Load<GameObject>(ModelResourcePath(number));

        internal static bool IsInDisplayPool(int number) => Find(number) != null && LoadModel(number) != null;

        // 図鑑を開くだけのときは GLB を読み込まない。
        internal static IReadOnlyList<WaxModelEntry> DisplayPool =>
            All.Where(entry => LoadModel(entry.Number) != null).ToArray();

        internal static IReadOnlyList<WaxModelEntry> ByCategory(WaxModelCategory category) =>
            All.Where(entry => entry.Category == category).ToArray();

        internal static IReadOnlyList<WaxModelEntry> SearchSeries(string query) =>
            string.IsNullOrEmpty(query) ? All : All.Where(entry =>
                entry.Series.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();

        internal static IReadOnlyList<WaxModelEntry> SearchName(string query) =>
            string.IsNullOrEmpty(query) ? All : All.Where(entry =>
                entry.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();

        private static IReadOnlyList<WaxModelEntry> Load()
        {
            var asset = Resources.Load<TextAsset>("ModelCatalog/catalog");
            if (asset == null) throw new InvalidOperationException("モデルカタログが見つかりません。");

            var catalog = JsonUtility.FromJson<CatalogDto>(asset.text);
            if (catalog?.entries == null) throw new FormatException("モデルカタログの entries がありません。");

            var categories = Labels.ToDictionary(pair => pair.Value, pair => pair.Key);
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
