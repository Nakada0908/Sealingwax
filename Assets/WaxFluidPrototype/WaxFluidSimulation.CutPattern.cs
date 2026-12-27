using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxCutPattern { Groove, Circle }

    // 添字は切り出し前の粒子番号。外側（端材・未固化蝋）も同じ記録内に残す。
    internal sealed class WaxCutResult
    {
        internal readonly Vector4[] Positions;
        internal readonly WaxColorState[] Colors;
        internal readonly uint[] Kinds;
        internal readonly bool HasGlue;
        internal readonly Vector3Int[] GlitterUnits;
        internal readonly Vector4[] ThermalState;
        internal readonly WaxBubble[] Bubbles;
        internal readonly bool[] InPart;
        internal readonly Vector3[] MissingCells;
        internal readonly int PartCount;
        internal readonly int BubbleCount;
        internal readonly Bounds PartBounds;

        internal WaxCutResult(Vector4[] positions, WaxColorState[] colors, Vector3Int[] glitterUnits, Vector4[] thermalState,
            uint[] kinds, WaxBubble[] bubbles, WaxCutPattern pattern, float centerX, float grooveWidth,
            IReadOnlyList<Vector3> missingCells)
        {
            Positions = positions;
            Colors = colors;
            Kinds = kinds;
            HasGlue = System.Array.Exists(colors, static color => color.GlueCloudiness > 0);
            GlitterUnits = glitterUnits;
            ThermalState = thermalState;
            Bubbles = bubbles;
            InPart = new bool[positions.Length];
            var bounds = new Bounds();
            int count = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                if (thermalState[i].z <= 0.5f || !Contains(pattern, positions[i], centerX, grooveWidth)) continue;
                InPart[i] = true;
                if (count++ == 0) bounds = new Bounds(positions[i], Vector3.zero);
                else bounds.Encapsulate((Vector3)positions[i]);
            }
            PartCount = count;
            PartBounds = bounds;

            int bubbleCount = 0;
            foreach (WaxBubble bubble in bubbles)
                if (ContainsBubble(bubble)) bubbleCount++;
            BubbleCount = bubbleCount;

            var retainedCells = new List<Vector3>();
            foreach (Vector3 cell in missingCells)
                if (Contains(pattern, cell, centerX, grooveWidth)) retainedCells.Add(cell);
            MissingCells = retainedCells.ToArray();
        }

        internal bool ContainsBubble(WaxBubble bubble)
            => bubble.Phase == 2 && bubble.Host >= 0 && bubble.Host < InPart.Length && InPart[bubble.Host];

        private static bool Contains(WaxCutPattern pattern, Vector3 position, float centerX, float grooveWidth)
        {
            // 仮: 上から見た水平輪郭を厚み方向に貫通させる。粒子中心で判定し、境界を含む（許容差0mm）。
            // 円は直径25mmのヘッド外周。溝はその円と既存の溝幅の交差。
            float x = position.x - centerX;
            return x * x + position.z * position.z <= WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius
                && (pattern == WaxCutPattern.Circle || Mathf.Abs(x) <= grooveWidth * 0.5f);
        }
    }

    internal sealed partial class WaxFluidSimulation
    {
        internal WaxCutResult CutPattern(WaxCutPattern pattern, float centerX, float grooveWidth,
            IReadOnlyList<Vector3> missingCells)
        {
            if (spoonActive || Count == 0 || UsesPatternStamp) return null;
            InvalidateFormedStamp("切り出し");
            // ボタン操作時の同期読み戻し。ソルバーのバッファと気泡の追従先番号は書き換えない。
            var positions = new Vector4[Count];
            var colors = new WaxColorState[Count];
            var kinds = new uint[Count];
            System.Array.Copy(particleKinds, kinds, Count);
            var thermal = new Vector4[Count];
            var bubbles = new WaxBubble[BubbleCapacity];
            Positions.GetData(positions, 0, 0, Count);
            ColorUnits.GetData(colors, 0, 0, Count);
            ThermalState.GetData(thermal, 0, 0, Count);
            Bubbles.GetData(bubbles);
            var result = new WaxCutResult(positions, colors, CaptureGlitter(), thermal, kinds, bubbles,
                pattern, centerX, grooveWidth, missingCells);
            return result.PartCount > 0 ? result : null;
        }

        internal Vector3[] CaptureCutMissingCells(float height, float tilt, float offset)
        {
            if (!ClosedGrooveEnds || !TrappedAir.HasSample) return System.Array.Empty<Vector3>();
            float slope = Mathf.Tan(tilt);
            var cells = new List<Vector3>();
            for (int i = 0; i < TrappedAir.SampleCount; i++)
            {
                if (!TrappedAir.IsTrapped(i)) continue;
                Vector3 local = TrappedAir.LocalPoint(i);
                cells.Add(new Vector3(local.x + offset, height + slope * local.x + local.y, local.z));
            }
            return cells.ToArray();
        }
    }
}
