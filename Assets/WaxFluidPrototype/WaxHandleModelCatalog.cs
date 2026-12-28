using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxHandleModelDefinition
    {
        internal readonly string Id;
        internal readonly string DisplayName;
        internal readonly string ResourcePath;
        internal readonly Vector3 OffsetMm;
        internal readonly Quaternion Rotation;

        internal WaxHandleModelDefinition(string id, string displayName, string resourcePath,
            Vector3 offsetMm, Quaternion rotation)
        {
            Id = id;
            DisplayName = displayName;
            ResourcePath = resourcePath;
            OffsetMm = offsetMm;
            Rotation = rotation;
        }
    }

    internal static class WaxHandleModelCatalog
    {
        internal const string DefaultId = "standard";
        internal static readonly WaxHandleModelDefinition Default = new(
            DefaultId, "標準ハンドル", null, Vector3.zero, Quaternion.identity);

        // 003/009/015 は HeadMount=(0,0,0)・スタッド下向き (-Y)。
        // 020/032/038/044 は底面原点・スタッド上向き (+Y) のため、X軸まわりに 180° 反転し座面高さを +Y に補正する。
        internal static readonly IReadOnlyList<WaxHandleModelDefinition> All = Array.AsReadOnly(new[]
        {
            Default,
            new WaxHandleModelDefinition("003", "六面ハンドル", "HandleModels/six_facet_handle",
                Vector3.zero, Quaternion.identity),
            new WaxHandleModelDefinition("009", "陶器パームノブ", "HandleModels/ceramic_palm_knob",
                Vector3.zero, Quaternion.identity),
            new WaxHandleModelDefinition("015", "穴あき携帯ハンドル", "HandleModels/portable_pierced_handle",
                Vector3.zero, Quaternion.identity),
            new WaxHandleModelDefinition("020", "革巻きハンドル", "HandleModels/leather_wrap_handle_020",
                new Vector3(0f, 48f, 0f), Quaternion.Euler(180f, 0f, 0f)),
            new WaxHandleModelDefinition("032", "ハンドル（飛行機）", "HandleModels/airplane_handle_032",
                new Vector3(0f, 46f, 0f), Quaternion.Euler(180f, 0f, 0f)),
            new WaxHandleModelDefinition("038", "ハンドル（歯車）", "HandleModels/gear_handle_038",
                new Vector3(0f, 42f, 0f), Quaternion.Euler(180f, 0f, 0f)),
            new WaxHandleModelDefinition("044", "ハンドル（ゴシック）", "HandleModels/gothic_handle_044",
                new Vector3(0f, 46f, 0f), Quaternion.Euler(180f, 0f, 0f)),
        });

        internal static WaxHandleModelDefinition Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i].Id == id) return All[i];
            return null;
        }

        internal static WaxHandleModelDefinition EquippedModel(WaxProductState state)
            => Find(state?.EquippedHandleId) ?? Default;

        internal static bool TryEquip(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, WaxHandleModelDefinition model)
        {
            if (state == null || transactions == null || !All.Contains(model)) return false;
            return transactions.TryCommit(transactionId, () =>
            {
                state.EquippedHandleId = model.Id;
                return true;
            });
        }
    }
}
