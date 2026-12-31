using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal sealed class WaxModelEncyclopedia
    {
        internal string Query { get; private set; } = "";
        internal WaxModelCategory? Category { get; private set; }
        internal IReadOnlyList<WaxModelEntry> Results { get; private set; } = WaxModelCatalog.All;
        internal WaxModelEntry Selected { get; private set; }

        internal void Filter(string query, WaxModelCategory? category)
        {
            if (Query == query && Category == category) return;

            Query = query;
            Category = category;
            var candidates = category.HasValue ? WaxModelCatalog.ByCategory(category.Value) : WaxModelCatalog.All;
            if (string.IsNullOrEmpty(query))
            {
                Results = candidates;
                if (Selected != null && category.HasValue && Selected.Category != category.Value) Selected = null;
                return;
            }

            var filtered = new List<WaxModelEntry>();
            bool selectedKept = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                var entry = candidates[i];
                if (!WaxModelCatalog.MatchesQuery(entry, query)) continue;
                filtered.Add(entry);
                if (entry == Selected) selectedKept = true;
            }

            Results = filtered.AsReadOnly();
            if (!selectedKept) Selected = null;
        }

        internal void Select(int number)
        {
            for (int i = 0; i < Results.Count; i++)
            {
                if (Results[i].Number == number)
                {
                    Selected = Results[i];
                    return;
                }
            }
            Selected = null;
        }
    }
}
