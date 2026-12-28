using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxHeadModelDefinition
    {
        internal readonly string HeadId;
        internal readonly string DisplayName;
        internal readonly string ResourcePath;
        internal readonly Vector3 OffsetMm;
        internal readonly Quaternion Rotation;
        internal readonly float HandleMountHeightMm;

        internal WaxHeadModelDefinition(string headId, string displayName, string resourcePath,
            Vector3 offsetMm, Quaternion rotation, float handleMountHeightMm)
        {
            HeadId = headId;
            DisplayName = displayName;
            ResourcePath = resourcePath;
            OffsetMm = offsetMm;
            Rotation = rotation;
            HandleMountHeightMm = handleMountHeightMm;
        }
    }

    internal static class WaxHeadModelCatalog
    {
        internal const float DefaultHandleMountHeightMm = 11f;

        // 全3点は PressFace=(0,0,0)、HandleMount=(0,11,0) mm。glTFast の X 反転が 278 の柄向きと一致する。
        internal static readonly IReadOnlyList<WaxHeadModelDefinition> All = Array.AsReadOnly(new[]
        {
            new WaxHeadModelDefinition("model-029", "蜂", "HeadModels/bee_honeycomb_head_029",
                Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm),
            new WaxHeadModelDefinition("model-035", "ペガサス", "HeadModels/airplane_head_035",
                Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm),
            new WaxHeadModelDefinition("model-047", "バラ窓", "HeadModels/gothic_head_047",
                Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm),
        });

        internal static WaxHeadModelDefinition Find(string headId)
        {
            if (string.IsNullOrEmpty(headId)) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i].HeadId == headId) return All[i];
            return null;
        }

        internal static WaxHeadModelDefinition EquippedModel(WaxProductState state)
            => Find(WaxHeadCatalog.EquippedDefinition(state)?.HeadId);
    }
}
