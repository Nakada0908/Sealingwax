using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxSpoonModelDefinition
    {
        internal readonly string Id;
        internal readonly string DisplayName;
        internal readonly string ResourcePath;
        internal readonly Vector3 OffsetMm;
        internal readonly Quaternion Rotation;

        internal WaxSpoonModelDefinition(string id, string displayName, string resourcePath,
            Vector3 offsetMm, Quaternion rotation)
        {
            Id = id;
            DisplayName = displayName;
            ResourcePath = resourcePath;
            OffsetMm = offsetMm;
            Rotation = rotation;
        }
    }

    internal static class WaxSpoonModelCatalog
    {
        internal const string DefaultId = "standard";
        internal static readonly WaxSpoonModelDefinition Default = new(
            DefaultId, "標準スプーン", null, Vector3.zero, Quaternion.identity);

        internal static readonly IReadOnlyList<WaxSpoonModelDefinition> All = Array.AsReadOnly(new[]
        {
            Default,
            Spoon("002", "フラット・ツインスパウト", "flat_twin_spout", 4f, 180f),
            Spoon("008", "レードル（両耳）", "twin_ear_ladle", -2.2f, -90f),
            Spoon("014", "ミニレードル", "mini_portion_ladle", 0.8f, 180f),
            Spoon("033", "スプーン（飛行機）", "airplane_spoon_033", 17.35f - 16.53f, 180f),
            Spoon("039", "スプーン（歯車）", "gear_spoon_039", 1.2f, -90f),
            Spoon("045", "スプーン（ゴシック）", "gothic_spoon_045", 1.18f, 180f),
        });

        // glTFast は X を反転する。柄を上に向け、回転後の TipCenter を攪拌先端に合わせる。
        internal static readonly WaxSpoonModelDefinition Spatula = new(
            "012", "スクレーパー", "SpoonModels/rounded_wax_scraper",
            new Vector3(-0.66f, -WaxFluidSimulation.StirrerLength * 0.5f, 0f),
            Quaternion.Euler(0f, 0f, -90f));

        // glTFast の X 反転後、水平な内底の中心を回転支点に合わせ、主注ぎ口を -X に向ける。
        private static WaxSpoonModelDefinition Spoon(string id, string name, string file,
            float innerBottomMm, float yawDegrees)
            => new(id, name, "SpoonModels/" + file,
                Vector3.up * (WaxFluidSimulation.SpoonBaseHeight - innerBottomMm),
                Quaternion.Euler(0f, yawDegrees, 0f));

        internal static WaxSpoonModelDefinition EquippedModel(WaxProductState state)
        {
            foreach (var model in All)
                if (model.Id == state?.EquippedSpoonId) return model;
            return Default;
        }

        internal static bool TryEquip(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, WaxSpoonModelDefinition model)
        {
            if (state == null || transactions == null || !All.Contains(model)) return false;
            return transactions.TryCommit(transactionId, () =>
            {
                state.EquippedSpoonId = model.Id;
                return true;
            });
        }
    }
}
