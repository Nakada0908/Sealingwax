using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxFurnaceModelDefinition
    {
        internal string ModelKey;
        internal string ResourcePath;
        internal float SupportHeightMm;
        internal bool HasCandle;
        // ステーションを基準とした Unity 座標。炉とティーライトは別々に配置する。
        internal Vector3 ModelOffsetMm;
        internal float ModelYawDegrees;
        internal Vector3 CandleOffsetMm;
        internal WaxFurnace FurnaceKind => HasCandle ? WaxFurnace.Candle : WaxFurnace.Electric;
    }

    internal static class WaxFurnaceModelCatalog
    {
        internal const float ModelScale = 1000f;
        internal const float DisplayScale = 0.75f;
        internal const float EffectiveModelScale = ModelScale * DisplayScale;
        internal const string CandleResourcePath = "FurnaceModels/tea-light";

        internal static WaxFurnaceModelDefinition Default { get; } = new()
        {
            ModelKey = "pkg54-wooden",
            ResourcePath = "FurnaceModels/wooden-standard",
            SupportHeightMm = 37.6f,
            HasCandle = true,
            CandleOffsetMm = Vector3.zero,
        };

        internal static IReadOnlyList<WaxFurnaceModelDefinition> Trial277 { get; } = Array.AsReadOnly(new WaxFurnaceModelDefinition[]
        {
            new()
            {
                ModelKey = "pkg60-001",
                ResourcePath = "FurnaceModels/bridge-warmer",
                SupportHeightMm = 37.6f,
                HasCandle = true,
                CandleOffsetMm = new Vector3(0f, 0.963f, 0f),
            },
            new()
            {
                ModelKey = "pkg60-007",
                ResourcePath = "FurnaceModels/telescoping-warmer",
                SupportHeightMm = 41f,
                HasCandle = true,
            },
            new()
            {
                ModelKey = "pkg60-013",
                ResourcePath = "FurnaceModels/divided-dual-warmer",
                SupportHeightMm = 40f,
                HasCandle = true,
                ModelOffsetMm = new Vector3(-34f, 0f, 0f),
                CandleOffsetMm = new Vector3(0f, 3.05f, 0f),
            },
            new()
            {
                ModelKey = "pkg60-019",
                ResourcePath = "FurnaceModels/cast-iron-arch-furnace",
                SupportHeightMm = 37.6f,
                HasCandle = true,
                CandleOffsetMm = new Vector3(0f, 4f, 0f),
            },
            new()
            {
                ModelKey = "pkg60-030",
                ResourcePath = "FurnaceModels/airplane-furnace",
                SupportHeightMm = 37.6f,
                HasCandle = true,
                ModelOffsetMm = new Vector3(-13.3f, 0f, 0f),
                CandleOffsetMm = new Vector3(0f, 10.4f, 0f),
            },
            new()
            {
                ModelKey = "pkg60-031",
                ResourcePath = "FurnaceModels/airplane-electric",
                SupportHeightMm = 35f,
                HasCandle = false,
                ModelYawDegrees = 35f,
            },
            new()
            {
                ModelKey = "pkg60-036",
                ResourcePath = "FurnaceModels/gear-furnace",
                SupportHeightMm = 37.6f,
                HasCandle = true,
                ModelOffsetMm = new Vector3(-16.5f, 0f, 0f),
                CandleOffsetMm = new Vector3(0f, 4.1f, 0f),
            },
            new()
            {
                ModelKey = "pkg60-037",
                ResourcePath = "FurnaceModels/gear-electric",
                SupportHeightMm = 38f,
                HasCandle = false,
                ModelYawDegrees = -90f,
            },
            new()
            {
                ModelKey = "pkg60-043",
                ResourcePath = "FurnaceModels/gothic-electric",
                SupportHeightMm = 53.5f,
                HasCandle = false,
                ModelYawDegrees = 180f,
            },
            new()
            {
                ModelKey = "pkg60-048",
                ResourcePath = "FurnaceModels/celadon-furnace",
                SupportHeightMm = 37.6f,
                HasCandle = true,
                CandleOffsetMm = new Vector3(0f, 3.35f, 0f),
            },
            new()
            {
                ModelKey = "pkg60-049",
                ResourcePath = "FurnaceModels/celadon-electric",
                SupportHeightMm = 47.6f,
                HasCandle = false,
                ModelYawDegrees = 180f,
            },
        });

        // 284 試験導入（電気炉3点）。
        internal static IReadOnlyList<WaxFurnaceModelDefinition> ElectricTrial284 { get; } = Array.AsReadOnly(new WaxFurnaceModelDefinition[]
        {
            new()
            {
                ModelKey = "pkg60-005",
                ResourcePath = "FurnaceModels/direct-melt-pot",
                SupportHeightMm = 70f,
                HasCandle = false,
                ModelOffsetMm = new Vector3(0f, 0f, -4f),
                ModelYawDegrees = 180f,
            },
            new()
            {
                ModelKey = "pkg60-011",
                ResourcePath = "FurnaceModels/spoon-heater-dock",
                SupportHeightMm = 22.8f,
                HasCandle = false,
                ModelOffsetMm = new Vector3(3f, 0f, 0f),
                ModelYawDegrees = 180f,
            },
            new()
            {
                ModelKey = "pkg60-017",
                ResourcePath = "FurnaceModels/flat-spoon-hotplate",
                SupportHeightMm = 22f,
                HasCandle = false,
                ModelYawDegrees = 90f,
            },
        });

        internal static IReadOnlyList<WaxFurnaceModelDefinition> Trial { get; } = Array.AsReadOnly(
            Trial277.Concat(ElectricTrial284).ToArray());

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
        }.Concat(Trial).ToArray());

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

        internal static float EffectiveSupportHeightMm(WaxFurnaceModelDefinition model)
            => (model ?? Default).SupportHeightMm * DisplayScale;
    }
}
