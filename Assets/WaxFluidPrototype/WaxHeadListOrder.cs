using System.Collections.Generic;
using System.Linq;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadListOrder
    {
        internal static List<WaxHeadDefinition> Sort(IReadOnlyList<WaxHeadDefinition> definitions, WaxProductState state)
        {
            return definitions.OrderBy(head => head.HeadId == state.EquippedHeadId ? 0 : IsOwned(head, state) ? 1 : 2)
                .ToList();
        }

        internal static bool IsOwned(WaxHeadDefinition head, WaxProductState state)
            => head.IsDefaultOwned || state.OwnedHeadIds.Contains(head.HeadId);
    }
}
