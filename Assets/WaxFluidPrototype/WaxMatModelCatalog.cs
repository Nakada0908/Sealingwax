using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxMatModelDefinition
    {
        internal readonly string Id;
        internal readonly string DisplayName;
        internal readonly string ResourcePath;
        internal readonly float WidthMm;
        internal readonly float DepthMm;
        internal readonly float ThicknessMm;
        internal readonly Vector3 OffsetMm;
        internal readonly Quaternion Rotation;

        internal WaxMatModelDefinition(string id, string displayName, string resourcePath,
            float widthMm, float depthMm, float thicknessMm, Vector3 offsetMm, Quaternion rotation)
        {
            Id = id;
            DisplayName = displayName;
            ResourcePath = resourcePath;
            WidthMm = widthMm;
            DepthMm = depthMm;
            ThicknessMm = thicknessMm;
            OffsetMm = offsetMm;
            Rotation = rotation;
        }
    }

    internal static class WaxMatModelCatalog
    {
        internal const string DefaultId = "none";
        internal static readonly WaxMatModelDefinition Default = new(
            DefaultId, "なし／標準の作業台", null, 0f, 0f, 0f, Vector3.zero, Quaternion.identity);

        // 全3点の GLB は底面中央が原点・上面が +2.8 mm 平面のため、厚み分だけ沈めて上面を作業面 y=0 mm と面一にする。
        internal static readonly IReadOnlyList<WaxMatModelDefinition> All = Array.AsReadOnly(new[]
        {
            Default,
            Mat("006", "シリコンマット", "silicone_release_mat", 128f, 94f, 2.8f),
            Mat("034", "マット（飛行機）", "airplane_mat_034", 130f, 95f, 2.8f),
            Mat("046", "マット（ゴシック）", "gothic_mat_046", 130f, 95f, 2.8f),
        });

        private static WaxMatModelDefinition Mat(string id, string displayName, string file,
            float widthMm, float depthMm, float thicknessMm)
            => new(id, displayName, "MatModels/" + file, widthMm, depthMm, thicknessMm,
                new Vector3(0f, -thicknessMm, 0f), Quaternion.identity);

        internal static WaxMatModelDefinition Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i].Id == id) return All[i];
            return null;
        }

        internal static WaxMatModelDefinition EquippedModel(WaxProductState state)
            => Find(state?.EquippedMatId) ?? Default;

        internal static bool TryEquip(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, WaxMatModelDefinition model)
        {
            if (state == null || transactions == null || !All.Contains(model)) return false;
            return transactions.TryCommit(transactionId, () =>
            {
                state.EquippedMatId = model.Id;
                return true;
            });
        }
    }
}
