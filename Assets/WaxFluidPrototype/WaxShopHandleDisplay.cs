using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 項目387：ショップ陳列（および同じ表示経路を使うショップ検査プレビュー）において、
    // ハンドルモデルの下端に付属するスタンプヘッド状の真鍮台座ノードを非表示にする。
    // GLB 本体・カタログ・図鑑・工房側の装備表示には影響させない。
    internal static class WaxShopHandleDisplay
    {
        internal const float BottomYMaxMm = 1.0f;
        internal const float PedestalMinHeightMm = 5.0f;
        internal const float PedestalMaxHeightMm = 20.0f;
        internal const float PedestalMinDiameterMm = 14.5f;
        internal const float StudDownMinYThresholdMm = -1.0f;
        internal const float CompanionYMarginMm = 0.5f;
        internal const float FusionGuardMarginMm = 1.5f;

        private static readonly string[] PedestalIncludeKeywords =
        {
            "foot",
            "heel",
            "ferrule",
        };

        private static readonly string[] PedestalExcludeKeywords =
        {
            "crown",
            "wrist",
            "walnut",
            "grip",
            "core",
            "stud",
            "ring",
            "piping",
            "molding",
            "bead",
            "capital",
            "scrolls",
        };

        private readonly struct MeshNodeMetrics
        {
            internal readonly MeshFilter Filter;
            internal readonly float MinY;
            internal readonly float MaxY;
            internal readonly float Height;
            internal readonly float Diameter;

            internal MeshNodeMetrics(MeshFilter filter, float minY, float maxY, float height, float diameter)
            {
                Filter = filter;
                MinY = minY;
                MaxY = maxY;
                Height = height;
                Diameter = diameter;
            }
        }

        internal static bool IsPedestalBaseNodeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;

            bool included = false;
            for (int i = 0; i < PedestalIncludeKeywords.Length; i++)
            {
                if (name.IndexOf(PedestalIncludeKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    included = true;
                    break;
                }
            }
            if (!included) return false;

            for (int i = 0; i < PedestalExcludeKeywords.Length; i++)
            {
                if (name.IndexOf(PedestalExcludeKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }
            return true;
        }

        internal static int HideAttachedHeadForDisplay(GameObject modelRoot)
        {
            if (modelRoot == null) return 0;

            var filters = modelRoot.GetComponentsInChildren<MeshFilter>(includeInactive: true);
            var nodes = new List<MeshNodeMetrics>(filters.Length);
            Transform rootTransform = modelRoot.transform;
            float scaleToMm = WaxFurnaceModelCatalog.ModelScale;
            float overallMinY = float.PositiveInfinity;

            for (int i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                if (filter == null || filter.sharedMesh == null) continue;

                Bounds bounds = WaxLayoutMarkers.MeasureLocalBounds(filter.transform, rootTransform, includeInactive: true);
                float minY = bounds.min.y * scaleToMm;
                float maxY = bounds.max.y * scaleToMm;
                float height = bounds.size.y * scaleToMm;
                float diameter = Mathf.Max(bounds.size.x, bounds.size.z) * scaleToMm;
                if (minY < overallMinY) overallMinY = minY;
                nodes.Add(new MeshNodeMetrics(filter, minY, maxY, height, diameter));
            }

            if (nodes.Count < 2) return 0;
            if (overallMinY < StudDownMinYThresholdMm) return 0;

            var hiddenIndices = new HashSet<int>();
            float pedestalTopY = float.NegativeInfinity;
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (!IsPedestalBaseNodeName(node.Filter.gameObject.name)) continue;
                if (node.MinY > BottomYMaxMm) continue;
                if (node.Height < PedestalMinHeightMm || node.Height > PedestalMaxHeightMm) continue;
                if (node.Diameter < PedestalMinDiameterMm) continue;

                hiddenIndices.Add(i);
                if (node.MaxY > pedestalTopY) pedestalTopY = node.MaxY;
            }

            if (hiddenIndices.Count == 0) return 0;

            // 台座の垂直範囲内に収まる付属トリム（例：#264 の Foot fillet、#426 の Foot lip）もまとめて隠す。
            for (int i = 0; i < nodes.Count; i++)
            {
                if (hiddenIndices.Contains(i)) continue;
                var node = nodes[i];
                if (node.MinY >= -CompanionYMarginMm && node.MaxY <= pedestalTopY + CompanionYMarginMm)
                    hiddenIndices.Add(i);
            }

            // 安全ガード：全メッシュ非表示を防止する。
            if (hiddenIndices.Count >= nodes.Count) return 0;

            // 融合ガード：残余メッシュが台座下端側へ貫通している場合（例：#162 の Rolled brass collars）は
            // 宙に浮いたリングが残るため非表示化を中止する。
            for (int i = 0; i < nodes.Count; i++)
            {
                if (hiddenIndices.Contains(i)) continue;
                if (nodes[i].MinY < pedestalTopY - FusionGuardMarginMm)
                    return 0;
            }

            int hiddenCount = 0;
            foreach (int index in hiddenIndices)
            {
                var filter = nodes[index].Filter;
                if (filter == null) continue;
                if (filter.transform.childCount == 0)
                {
                    if (filter.gameObject.activeSelf)
                        filter.gameObject.SetActive(false);
                    hiddenCount++;
                }
                else
                {
                    var renderer = filter.GetComponent<Renderer>();
                    if (renderer != null)
                    {
                        renderer.enabled = false;
                        hiddenCount++;
                    }
                }
            }
            return hiddenCount;
        }
    }
}
