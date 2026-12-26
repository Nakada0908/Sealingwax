using System;
using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal sealed class WaxHeadDefinition
    {
        internal string HeadId;
        internal float RadiusMm;
        internal float DiameterMm => RadiusMm * 2f;
        internal long PriceYen;
        internal bool IsDefaultOwned;
    }

    internal static class WaxHeadCatalog
    {
        internal static WaxHeadDefinition Default { get; } = new()
        {
            HeadId = "default",
            RadiusMm = 12.5f,
            PriceYen = 0,
            IsDefaultOwned = true,
        };

        internal static IReadOnlyList<WaxHeadDefinition> All { get; } = Array.AsReadOnly(new WaxHeadDefinition[]
        {
            Default,
            new() { HeadId = "small", RadiusMm = 10.0f, PriceYen = 800, IsDefaultOwned = false },
            new() { HeadId = "large", RadiusMm = 15.0f, PriceYen = 1200, IsDefaultOwned = false },
        });

        internal static WaxHeadDefinition Find(string headId)
        {
            if (string.IsNullOrEmpty(headId)) return null;
            foreach (var head in All)
                if (head.HeadId == headId) return head;
            return null;
        }

        internal static WaxHeadDefinition EquippedDefinition(WaxProductState state)
            => state == null ? Default : Find(state.EquippedHeadId) ?? Default;
    }
}
