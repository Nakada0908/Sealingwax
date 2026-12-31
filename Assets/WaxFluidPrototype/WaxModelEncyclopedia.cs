using System.Collections.Generic;
using System.Linq;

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
            }
            else
            {
                var matches = new HashSet<WaxModelEntry>(WaxModelCatalog.SearchSeries(query));
                matches.UnionWith(WaxModelCatalog.SearchName(query));
                Results = candidates.Where(matches.Contains).ToArray();
            }

            if (!Results.Contains(Selected)) Selected = null;
        }

        internal void Select(int number)
        {
            Selected = Results.FirstOrDefault(entry => entry.Number == number);
        }
    }
}
