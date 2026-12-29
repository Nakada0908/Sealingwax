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

    internal sealed class WaxHeadSizeVisualSpec
    {
        internal readonly string SizeId;
        internal readonly float NominalDiameterMm;
        internal readonly WaxHeadModelDefinition Model;
        internal readonly float VisualScale;

        internal WaxHeadSizeVisualSpec(string sizeId, float nominalDiameterMm,
            WaxHeadModelDefinition model, float visualScale)
        {
            SizeId = sizeId;
            NominalDiameterMm = nominalDiameterMm;
            Model = model;
            VisualScale = visualScale;
        }
    }

    internal readonly struct WaxHeadHeldVisual
    {
        internal readonly WaxHeadModelDefinition Model;
        internal readonly float ScaleFactor;
        internal bool IsValid => Model != null;

        internal WaxHeadHeldVisual(WaxHeadModelDefinition model, float scaleFactor)
        {
            Model = model;
            ScaleFactor = scaleFactor;
        }
    }

    internal static class WaxHeadModelCatalog
    {
        internal const float DefaultHandleMountHeightMm = 11f;
        internal const float ModelScale = 1000f;
        internal const float BlankRoundReferenceDiameterMm = 25f;
        internal const string BlankRoundResourcePath = "HeadModels/blank_round_head_25";

        // 290: 全柄ヘッド・円形サイズヘッドが使い回す共通の無地丸ヘッド（Ø25.0×総高11.0mm、押面完全平面）。
        internal static readonly WaxHeadModelDefinition BlankRoundModel = new(
            "blank-round-25", "無地ヘッド（Ø25）", BlankRoundResourcePath,
            Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm);

        // 290: サイズ別見た目・拡縮係数の単一定義箇所。将来の大・小 GLB 納品時はここを差し替える。
        internal static readonly IReadOnlyList<WaxHeadSizeVisualSpec> BlankRoundSizeSpecs = Array.AsReadOnly(new[]
        {
            new WaxHeadSizeVisualSpec("small", 20f, BlankRoundModel, 20f / BlankRoundReferenceDiameterMm),
            new WaxHeadSizeVisualSpec("medium", 25f, BlankRoundModel, 25f / BlankRoundReferenceDiameterMm),
            new WaxHeadSizeVisualSpec("large", 30f, BlankRoundModel, 30f / BlankRoundReferenceDiameterMm),
        });

        // 280 互換の3件。290 により保持見た目は専用 GLB から共通無地ヘッド GLB へ置き換える（柄の成形データは変更なし）。
        internal static readonly IReadOnlyList<WaxHeadModelDefinition> All = Array.AsReadOnly(new[]
        {
            new WaxHeadModelDefinition("model-029", "蜂", BlankRoundResourcePath,
                Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm),
            new WaxHeadModelDefinition("model-035", "ペガサス", BlankRoundResourcePath,
                Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm),
            new WaxHeadModelDefinition("model-047", "バラ窓", BlankRoundResourcePath,
                Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm),
        });

        internal static readonly IReadOnlyList<WaxHeadModelDefinition> BlankShapeModels = Array.AsReadOnly(new[]
        {
            new WaxHeadModelDefinition("blank-004", "楕円ヘッド（無地）", "HeadModels/blank_oval_head",
                Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm),
            new WaxHeadModelDefinition("blank-010", "四角ヘッド（無地）", "HeadModels/blank_square_head",
                Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm),
            new WaxHeadModelDefinition("blank-016", "六角ヘッド（無地）", "HeadModels/blank_hex_head",
                Vector3.zero, Quaternion.identity, DefaultHandleMountHeightMm),
        });

        internal static WaxHeadModelDefinition Find(string headId)
        {
            if (string.IsNullOrEmpty(headId)) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i].HeadId == headId) return All[i];
            for (int i = 0; i < BlankShapeModels.Count; i++)
                if (BlankShapeModels[i].HeadId == headId) return BlankShapeModels[i];
            return null;
        }

        internal static WaxHeadModelDefinition FindBlankShape(string headId)
        {
            if (string.IsNullOrEmpty(headId)) return null;
            for (int i = 0; i < BlankShapeModels.Count; i++)
                if (BlankShapeModels[i].HeadId == headId) return BlankShapeModels[i];
            return null;
        }

        internal static WaxHeadSizeVisualSpec FindBlankRoundSizeSpec(float diameterMm)
        {
            for (int i = 0; i < BlankRoundSizeSpecs.Count; i++)
            {
                if (Mathf.Abs(BlankRoundSizeSpecs[i].NominalDiameterMm - diameterMm) <= 0.01f)
                    return BlankRoundSizeSpecs[i];
            }
            return null;
        }

        internal static float SizeScaleFactor(float diameterMm)
        {
            var spec = FindBlankRoundSizeSpec(diameterMm);
            if (spec != null) return spec.VisualScale;
            return diameterMm > 0f ? diameterMm / BlankRoundReferenceDiameterMm : 1f;
        }

        internal static WaxHeadHeldVisual ResolveHeldVisual(WaxHeadDefinition head)
        {
            if (head == null) return default;
            string key = string.IsNullOrEmpty(head.ModelKey) ? head.HeadId : head.ModelKey;
            var blankShape = FindBlankShape(key);
            if (blankShape != null) return new WaxHeadHeldVisual(blankShape, 1f);

            var spec = FindBlankRoundSizeSpec(head.DiameterMm);
            if (spec != null) return new WaxHeadHeldVisual(spec.Model, spec.VisualScale);
            return new WaxHeadHeldVisual(BlankRoundModel, SizeScaleFactor(head.DiameterMm));
        }

        internal static WaxHeadHeldVisual EquippedHeldVisual(WaxProductState state)
            => ResolveHeldVisual(WaxHeadCatalog.EquippedDefinition(state));

        internal static WaxHeadModelDefinition EquippedModel(WaxProductState state)
        {
            var equipped = WaxHeadCatalog.EquippedDefinition(state);
            if (equipped == null) return null;
            return Find(string.IsNullOrEmpty(equipped.ModelKey) ? equipped.HeadId : equipped.ModelKey);
        }
    }
}
