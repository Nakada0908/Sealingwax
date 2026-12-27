using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxFurnaceModelDefinition
    {
        internal string ModelKey;
        internal string ResourcePath;
        internal float SupportHeightMm;
        internal bool HasCandle;
        internal Vector3 CandleOffsetMm;
    }

    internal static class WaxFurnaceModelCatalog
    {
        internal const float ModelScale = 0.001f;
        internal const string CandleResourcePath = "FurnaceModels/tea-light";

        internal static WaxFurnaceModelDefinition Default { get; } = new()
        {
            ModelKey = "pkg54-wooden",
            ResourcePath = "FurnaceModels/wooden-standard",
            SupportHeightMm = 37.6f,
            HasCandle = true,
            CandleOffsetMm = Vector3.zero,
        };

        internal static IReadOnlyList<WaxFurnaceModelDefinition> All { get; } = Array.AsReadOnly(new WaxFurnaceModelDefinition[]
        {
            Default,
            new()
            {
                ModelKey = "pkg59-quiet-kiln",
                ResourcePath = "FurnaceModels/quiet-kiln",
                SupportHeightMm = 37.6f,
                HasCandle = true,
                CandleOffsetMm = Vector3.zero,
            },
            new()
            {
                ModelKey = "pkg48-astral",
                ResourcePath = "FurnaceModels/astral",
                SupportHeightMm = 80.0f,
                HasCandle = false,
                CandleOffsetMm = Vector3.zero,
            },
        });

        internal static WaxFurnaceModelDefinition Find(string modelKey)
        {
            if (string.IsNullOrEmpty(modelKey)) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i].ModelKey == modelKey) return All[i];
            return null;
        }

        internal static WaxFurnaceModelDefinition ForFurnace(WaxFurnaceDefinition furnace)
            => furnace == null ? Default : Find(furnace.ModelKey) ?? Default;

        internal static WaxFurnaceModelDefinition EquippedModel(WaxProductState state)
            => ForFurnace(WaxFurnaceCatalog.EquippedDefinition(state));
    }
}
