using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Resources.Load 経由の共有サムネイルを遅延読み込み・キャッシュする。
    // 共有アセットのため Clear では Destroy せず参照だけ手放す。
    internal sealed class WaxModelThumbnailCache
    {
        private readonly Func<int, Texture2D> thumbnailLoader;
        private readonly Dictionary<int, Texture2D> cache = new();

        internal WaxModelThumbnailCache(Func<int, Texture2D> thumbnailLoader = null)
        {
            this.thumbnailLoader = thumbnailLoader;
        }

        internal bool ContainsCached(int catalogNumber) => cache.ContainsKey(catalogNumber);

        internal Texture2D Get(int catalogNumber)
        {
            if (catalogNumber <= 0) return null;
            if (cache.TryGetValue(catalogNumber, out Texture2D cached))
            {
                // 元々 null（欠番・未存在）はそのまま再返却し、毎フレーム Resources.Load し直さない。
                if (ReferenceEquals(cached, null) || cached != null) return cached;
            }

            var loader = thumbnailLoader ?? WaxModelCatalog.LoadThumbnail;
            Texture2D loaded = loader(catalogNumber);
            cache[catalogNumber] = loaded;
            return loaded;
        }

        internal void Clear() => cache.Clear();
    }

    internal readonly struct WaxFurnaceGridItem
    {
        internal readonly WaxFurnaceDefinition Furnace;
        internal readonly int? CatalogNumber;
        internal readonly bool IsEquipped;
        internal readonly bool IsOwned;
        internal readonly bool CanInteract;
        internal readonly string Label;

        internal WaxFurnaceGridItem(
            WaxFurnaceDefinition furnace,
            int? catalogNumber,
            bool isEquipped,
            bool isOwned,
            bool canInteract,
            string label)
        {
            Furnace = furnace;
            CatalogNumber = catalogNumber;
            IsEquipped = isEquipped;
            IsOwned = isOwned;
            CanInteract = canInteract;
            Label = label;
        }

        internal Texture2D ResolveThumbnail(WaxModelThumbnailCache cache) =>
            CatalogNumber.HasValue && cache != null ? cache.Get(CatalogNumber.Value) : null;

        internal bool UsesNameFallback(WaxModelThumbnailCache cache) =>
            ResolveThumbnail(cache) == null;
    }

    internal readonly struct WaxEncyclopediaGridItem
    {
        internal readonly WaxModelEntry Entry;
        internal readonly int CatalogNumber;
        internal readonly string Label;

        internal WaxEncyclopediaGridItem(WaxModelEntry entry, int catalogNumber, string label)
        {
            Entry = entry;
            CatalogNumber = catalogNumber;
            Label = label;
        }

        internal Texture2D ResolveThumbnail(WaxModelThumbnailCache cache) =>
            Entry != null && cache != null ? cache.Get(CatalogNumber) : null;

        internal bool UsesNameFallback(WaxModelThumbnailCache cache) =>
            ResolveThumbnail(cache) == null;
    }

    // 炉一覧・図鑑で共通利用するアイコン＋名前グリッドのレイアウト定数と構築処理。
    // 静的初期化子からは Resources.Load を直接・間接とも呼ばない。
    internal static class WaxIconGrid
    {
        internal const float GridGap = 4f;
        internal const int FurnaceColumns = 5;
        internal const float FurnaceCellWidth = 116f;
        internal const float FurnaceCellHeight = 176f;
        internal const float FurnaceThumbnailHeight = 84f;
        internal const int EncyclopediaColumns = 4;
        internal const float EncyclopediaCellWidth = 112f;
        internal const float EncyclopediaCellHeight = 148f;
        internal const float EncyclopediaThumbnailHeight = 76f;
        internal const string ModelCatalogKeyPrefix = "pkg60-";

        internal static bool TryResolveCatalogNumberFromModelKey(string modelKey, out int catalogNumber)
        {
            catalogNumber = 0;
            if (string.IsNullOrEmpty(modelKey)
                || !modelKey.StartsWith(ModelCatalogKeyPrefix, StringComparison.Ordinal))
                return false;

            string suffix = modelKey.Substring(ModelCatalogKeyPrefix.Length);
            if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
                || parsed <= 0)
                return false;

            catalogNumber = parsed;
            return true;
        }

        internal static bool TryResolveFurnaceCatalogNumber(WaxFurnaceDefinition furnace, out int catalogNumber)
        {
            if (furnace == null)
            {
                catalogNumber = 0;
                return false;
            }
            return TryResolveCatalogNumberFromModelKey(furnace.ModelKey, out catalogNumber);
        }

        internal static string FormatFurnaceCellLabel(
            WaxFurnaceDefinition furnace, bool isEquipped, bool isOwned)
        {
            if (furnace == null) return "";
            string action = isEquipped ? "装備中" : isOwned ? "装備" : $"購入 {furnace.PriceYen:N0}円";
            return string.IsNullOrEmpty(furnace.Note)
                ? $"{furnace.DisplayName}\n{action}"
                : $"{furnace.DisplayName}\n{furnace.Note}\n{action}";
        }

        internal static string FormatEncyclopediaCellLabel(WaxModelEntry entry)
        {
            if (entry == null) return "";
            return string.IsNullOrEmpty(entry.Series)
                || string.Equals(entry.Series, entry.Name, StringComparison.Ordinal)
                ? $"{entry.Number} {entry.Name}"
                : $"{entry.Number} {entry.Series}\n{entry.Name}";
        }

        internal static List<WaxFurnaceGridItem> BuildFurnaceItems(WaxProductState state) =>
            BuildFurnaceItems(WaxFurnaceCatalog.All, state);

        internal static List<WaxFurnaceGridItem> BuildFurnaceItems(
            IReadOnlyList<WaxFurnaceDefinition> furnaces, WaxProductState state)
        {
            var items = new List<WaxFurnaceGridItem>(furnaces?.Count ?? 0);
            FillFurnaceItems(furnaces, state, items);
            return items;
        }

        internal static void FillFurnaceItems(
            IReadOnlyList<WaxFurnaceDefinition> furnaces,
            WaxProductState state,
            List<WaxFurnaceGridItem> destination)
        {
            destination.Clear();
            if (furnaces == null || furnaces.Count == 0) return;
            if (destination.Capacity < furnaces.Count) destination.Capacity = furnaces.Count;

            WaxFurnaceDefinition equipped = WaxFurnaceCatalog.EquippedDefinition(state);
            for (int i = 0; i < furnaces.Count; i++)
            {
                WaxFurnaceDefinition furnace = furnaces[i];
                if (furnace == null) continue;
                bool isEquipped = furnace == equipped;
                bool isOwned = WaxFurnaceCatalog.IsOwned(state, furnace.FurnaceId);
                bool canInteract = !isEquipped && (isOwned || (state != null && furnace.PriceYen <= state.MoneyYen));
                int? catalogNumber = TryResolveFurnaceCatalogNumber(furnace, out int number) ? number : (int?)null;
                string label = FormatFurnaceCellLabel(furnace, isEquipped, isOwned);
                destination.Add(new WaxFurnaceGridItem(furnace, catalogNumber, isEquipped, isOwned, canInteract, label));
            }
        }

        internal static List<WaxEncyclopediaGridItem> BuildEncyclopediaItems(IReadOnlyList<WaxModelEntry> entries)
        {
            var items = new List<WaxEncyclopediaGridItem>(entries?.Count ?? 0);
            FillEncyclopediaItems(entries, items);
            return items;
        }

        internal static void FillEncyclopediaItems(
            IReadOnlyList<WaxModelEntry> entries, List<WaxEncyclopediaGridItem> destination)
        {
            destination.Clear();
            if (entries == null || entries.Count == 0) return;
            if (destination.Capacity < entries.Count) destination.Capacity = entries.Count;

            for (int i = 0; i < entries.Count; i++)
            {
                WaxModelEntry entry = entries[i];
                if (entry == null) continue;
                destination.Add(new WaxEncyclopediaGridItem(
                    entry, entry.Number, FormatEncyclopediaCellLabel(entry)));
            }
        }

        internal static (int firstRow, int lastRow, int totalRows) ComputeVisibleRowRange(
            int itemCount, int columns, float scrollY, float viewportHeight, float rowHeight)
        {
            if (itemCount <= 0 || columns <= 0 || rowHeight <= 0f) return (0, 0, 0);
            int totalRows = (itemCount + columns - 1) / columns;
            int firstRow = Mathf.Clamp(Mathf.FloorToInt(scrollY / rowHeight), 0, totalRows);
            int lastRow = Mathf.Clamp(Mathf.CeilToInt((scrollY + viewportHeight) / rowHeight), firstRow, totalRows);
            return (firstRow, lastRow, totalRows);
        }
    }
}
