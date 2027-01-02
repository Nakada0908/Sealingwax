using System;
using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal enum WaxHeadListSort
    {
        Default,
        Name,
    }

    internal sealed class WaxHeadSizeCategory
    {
        internal string Id { get; }
        internal string DisplayName { get; }
        internal float MinDiameterMm { get; }
        internal float MaxDiameterMm { get; }

        internal WaxHeadSizeCategory(string id, string displayName, float minDiameterMm, float maxDiameterMm)
        {
            Id = id;
            DisplayName = displayName;
            MinDiameterMm = minDiameterMm;
            MaxDiameterMm = maxDiameterMm;
        }

        internal bool Matches(WaxHeadDefinition head)
            => head != null && head.DiameterMm >= MinDiameterMm && head.DiameterMm < MaxDiameterMm;
    }

    internal sealed class WaxHeadShapeCategory
    {
        private readonly Func<WaxHeadDefinition, bool> predicate;

        internal string Id { get; }
        internal string DisplayName { get; }

        internal WaxHeadShapeCategory(string id, string displayName, Func<WaxHeadDefinition, bool> predicate)
        {
            Id = id;
            DisplayName = displayName;
            this.predicate = predicate;
        }

        internal bool Matches(WaxHeadDefinition head)
            => head != null && predicate(head);
    }

    internal readonly struct WaxHeadListFilter
    {
        internal readonly string SearchText;
        internal readonly string SizeCategoryId;
        internal readonly string ShapeCategoryId;
        internal readonly WaxHeadListSort SortMode;

        internal WaxHeadListFilter(string searchText = null, string sizeCategoryId = null,
            string shapeCategoryId = null, WaxHeadListSort sortMode = WaxHeadListSort.Default)
        {
            SearchText = searchText;
            SizeCategoryId = sizeCategoryId;
            ShapeCategoryId = shapeCategoryId;
            SortMode = sortMode;
        }
    }

    internal static class WaxHeadListQuery
    {
        internal const string CircleShapeId = "circle";
        internal const string NonCircleShapeId = "non-circle";

        internal static IReadOnlyList<WaxHeadSizeCategory> SizeCategories { get; } = Array.AsReadOnly(new[]
        {
            new WaxHeadSizeCategory("small", "小", 0f, 22f),
            new WaxHeadSizeCategory("medium", "中", 22f, 28f),
            new WaxHeadSizeCategory("large", "大", 28f, float.PositiveInfinity),
        });

        private static IReadOnlyList<WaxHeadShapeCategory> defaultShapeCategories;

        // WaxHeadCatalog.All は WaxBalance（Resources.Load）へ連鎖するため、初回アクセス時に遅延構築する。
        internal static IReadOnlyList<WaxHeadShapeCategory> DefaultShapeCategories =>
            defaultShapeCategories ??= BuildShapeCategories(WaxHeadCatalog.All);

        internal static WaxHeadShapeKind ShapeKindOf(WaxHeadDefinition head)
            => head?.Outline == null ? WaxHeadShapeKind.Circle : head.Outline.ShapeKind;

        internal static bool IsCircular(WaxHeadDefinition head)
            => ShapeKindOf(head) == WaxHeadShapeKind.Circle;

        internal static string ShapeDisplayName(WaxHeadShapeKind kind) => kind switch
        {
            WaxHeadShapeKind.Circle => "円",
            WaxHeadShapeKind.Ellipse => "楕円",
            WaxHeadShapeKind.Square => "四角",
            WaxHeadShapeKind.Hexagon => "六角",
            _ => "その他形",
        };

        private static string ShapeCategoryId(WaxHeadShapeKind kind) => kind switch
        {
            WaxHeadShapeKind.Circle => CircleShapeId,
            WaxHeadShapeKind.Ellipse => "ellipse",
            WaxHeadShapeKind.Square => "square",
            WaxHeadShapeKind.Hexagon => "hexagon",
            _ => "custom",
        };

        internal static IReadOnlyList<WaxHeadShapeCategory> BuildShapeCategories(
            IReadOnlyList<WaxHeadDefinition> definitions)
        {
            var categories = new List<WaxHeadShapeCategory>
            {
                new(CircleShapeId, "円", IsCircular),
                new(NonCircleShapeId, "非円形", head => !IsCircular(head)),
            };

            if (definitions != null)
            {
                var seenKinds = new HashSet<WaxHeadShapeKind>();
                for (int i = 0; i < definitions.Count; i++)
                {
                    var kind = ShapeKindOf(definitions[i]);
                    if (kind == WaxHeadShapeKind.Circle || !seenKinds.Add(kind)) continue;
                    var captured = kind;
                    categories.Add(new WaxHeadShapeCategory(
                        ShapeCategoryId(captured),
                        ShapeDisplayName(captured),
                        head => ShapeKindOf(head) == captured));
                }
            }

            return categories.AsReadOnly();
        }

        internal static WaxHeadSizeCategory ClassifySize(WaxHeadDefinition head,
            IReadOnlyList<WaxHeadSizeCategory> categories = null)
        {
            if (head == null) return null;
            var table = categories ?? SizeCategories;
            for (int i = 0; i < table.Count; i++)
                if (table[i].Matches(head)) return table[i];
            return null;
        }

        internal static bool MatchesName(WaxHeadDefinition head, string searchText)
        {
            if (head == null) return false;
            if (string.IsNullOrWhiteSpace(searchText)) return true;
            string query = searchText.Trim();
            return head.DisplayName != null &&
                head.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static bool ContainsAsciiLetter(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) return true;
            }
            return false;
        }

        internal static List<WaxHeadDefinition> FilterAndSort(
            IReadOnlyList<WaxHeadDefinition> definitions,
            WaxProductState state,
            WaxHeadListFilter filter,
            IReadOnlyList<WaxHeadSizeCategory> sizeCategories = null,
            IReadOnlyList<WaxHeadShapeCategory> shapeCategories = null)
        {
            var result = new List<WaxHeadDefinition>();
            if (definitions == null || definitions.Count == 0) return result;

            WaxHeadSizeCategory sizeFilter = null;
            if (!string.IsNullOrEmpty(filter.SizeCategoryId))
            {
                sizeFilter = FindSizeCategory(sizeCategories ?? SizeCategories, filter.SizeCategoryId);
                if (sizeFilter == null) return result;
            }

            WaxHeadShapeCategory shapeFilter = null;
            if (!string.IsNullOrEmpty(filter.ShapeCategoryId))
            {
                shapeFilter = FindShapeCategory(shapeCategories ?? DefaultShapeCategories, filter.ShapeCategoryId);
                if (shapeFilter == null) return result;
            }

            for (int i = 0; i < definitions.Count; i++)
            {
                var head = definitions[i];
                if (head == null) continue;
                if (!MatchesName(head, filter.SearchText)) continue;
                if (sizeFilter != null && !sizeFilter.Matches(head)) continue;
                if (shapeFilter != null && !shapeFilter.Matches(head)) continue;
                result.Add(head);
            }

            if (filter.SortMode == WaxHeadListSort.Name)
            {
                result.Sort(CompareByName);
                return result;
            }

            return state != null ? WaxHeadListOrder.Sort(result, state) : result;
        }

        private static WaxHeadSizeCategory FindSizeCategory(IReadOnlyList<WaxHeadSizeCategory> categories, string id)
        {
            for (int i = 0; i < categories.Count; i++)
                if (categories[i].Id == id) return categories[i];
            return null;
        }

        private static WaxHeadShapeCategory FindShapeCategory(IReadOnlyList<WaxHeadShapeCategory> categories, string id)
        {
            for (int i = 0; i < categories.Count; i++)
                if (categories[i].Id == id) return categories[i];
            return null;
        }

        private static int CompareByName(WaxHeadDefinition a, WaxHeadDefinition b)
        {
            int compare = string.CompareOrdinal(a.DisplayName, b.DisplayName);
            return compare != 0 ? compare : string.CompareOrdinal(a.HeadId, b.HeadId);
        }
    }
}
