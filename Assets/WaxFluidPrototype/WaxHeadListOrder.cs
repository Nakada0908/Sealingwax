using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadListOrder
    {
        internal static List<WaxHeadDefinition> Sort(IReadOnlyList<WaxHeadDefinition> definitions, WaxProductState state)
        {
            var result = new List<WaxHeadDefinition>(definitions.Count);
            for (int i = 0; i < definitions.Count; i++)
                if (definitions[i].HeadId == state.EquippedHeadId) result.Add(definitions[i]);
            for (int i = 0; i < definitions.Count; i++)
                if (definitions[i].HeadId != state.EquippedHeadId && IsOwned(definitions[i], state)) result.Add(definitions[i]);
            for (int i = 0; i < definitions.Count; i++)
                if (definitions[i].HeadId != state.EquippedHeadId && !IsOwned(definitions[i], state)) result.Add(definitions[i]);
            return result;
        }

        internal static bool IsOwned(WaxHeadDefinition head, WaxProductState state)
            => head.IsDefaultOwned || state.OwnedHeadIds.Contains(head.HeadId);
    }
}
