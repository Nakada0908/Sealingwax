using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private enum CutView { Original, Part, Together }

        private WaxCutPattern cutPattern;
        private WaxCutResult cutResult;
        private Vector3[] cutMissingCells = Array.Empty<Vector3>();
        private CutView cutView;
        private float? cutImprintOffset;
        private string cutMessage;
        private ComputeBuffer cutPositions;
        private ComputeBuffer cutColors;
        private ComputeBuffer cutGlitter;
        private ComputeBuffer cutBubbles;
        private int cutDrawCount;
        private int cutBubbleDrawCount;
        private Bounds cutDrawBounds;

        private readonly PanelText<(Vector3 size, int part, int outside, int missing, int bubbles, decimal particleGrams)> cutSummaryText = new();

        private void DrawCutPatternControls()
        {
            DrawLabel("07-1 柄を切り出す（仮）");
            GUILayout.BeginHorizontal();
            if (DrawButton(cutPattern == WaxCutPattern.Groove ? "溝の帯（選択中）" : "溝の帯"))
                cutPattern = WaxCutPattern.Groove;
            if (DrawButton(cutPattern == WaxCutPattern.Circle ? "ヘッドの円（選択中）" : "ヘッドの円"))
                cutPattern = WaxCutPattern.Circle;
            GUILayout.EndHorizontal();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !pressed && !releasing && stampHeight >= RaisedStampHeight
                && (!densityRenderer.HasPlacedSheet || pressBeganAt >= 0f);
            if (DrawButton("固まった蝋を切り出す")) CutWax();
            GUI.enabled = enabled;
            if (pressed || releasing) DrawLabel("冷やしてヘッドを上げると切り出せます。");
            if (cutMessage != null) DrawLabel(cutMessage);
            if (cutResult == null) return;

            GUILayout.BeginHorizontal();
            if (DrawButton("切り出し前")) SetCutView(CutView.Original);
            if (DrawButton("パーツのみ")) SetCutView(CutView.Part);
            if (DrawButton("両方（左が切り出し前）")) SetCutView(CutView.Together);
            GUILayout.EndHorizontal();
            Vector3 size = cutResult.PartBounds.size + Vector3.one * (2f * VisualRadius);
            DrawLabel(cutSummaryText.Get((size, cutResult.PartCount, cutResult.Positions.Length - cutResult.PartCount,
                cutResult.MissingCells.Length, cutResult.BubbleCount, fluid.ParticleGrams), static v =>
                $"外寸の目安 {v.size.x:F1} × {v.size.z:F1}mm／厚さ {v.size.y:F1}mm\n"
                + $"パーツ {v.part * v.particleGrams:F3}g／外側 {v.outside * v.particleGrams:F3}g\n"
                + $"閉塞による欠け（計測）{v.missing}区画／残留気泡 {v.bubbles}個"), wrappedLabelStyle);
        }

        private void CutWax()
        {
            WaxCutResult result = fluid.CutPattern(cutPattern, cutImprintOffset ?? stampOffset, fluid.GrooveWidth, cutMissingCells);
            if (result == null)
            {
                cutMessage = "輪郭内に固まった蝋がありません。";
                return;
            }
            cutResult = result;
            cutMessage = cutPattern == WaxCutPattern.Groove ? "溝の帯を切り出しました。" : "ヘッドの円を切り出しました。";
            paused = true;
            accumulator = 0f;
            showHead = false;
            SetCutView(CutView.Together);
        }

        private void SetCutView(CutView view)
        {
            if (cutResult == null) return;
            cutView = view;
            if (view != CutView.Original)
            {
                // 仮: 切断面は境界の粒子をそのまま描く。充填・補間用の粒子は追加しない。
                cutPositions ??= new ComputeBuffer(fluid.Capacity * 2, sizeof(float) * 4);
                cutColors ??= new ComputeBuffer(fluid.Capacity * 2, WaxParticleColor.BufferStride);
                cutBubbles ??= new ComputeBuffer(WaxFluidSimulation.BubbleCapacity * 2,
                    System.Runtime.InteropServices.Marshal.SizeOf<WaxBubble>());
                bool together = view == CutView.Together;
                var positions = new Vector4[cutResult.PartCount + (together ? cutResult.Positions.Length : 0)];
                var colors = new WaxColorState[positions.Length];
                var glitter = cutResult.GlitterUnits != null ? new Vector3Int[positions.Length] : null;
                var bubbles = new WaxBubble[WaxFluidSimulation.BubbleCapacity * (together ? 2 : 1)];
                cutDrawCount = cutBubbleDrawCount = 0;
                float partShift = 0f;
                if (together)
                {
                    float originalRight = cutResult.Positions[0].x;
                    foreach (Vector4 position in cutResult.Positions) originalRight = Mathf.Max(originalRight, position.x);
                    // 仮: 左右の粒子表面の間を3mm空ける。移動するのは描画用のコピーだけ。
                    partShift = originalRight - cutResult.PartBounds.min.x + 2f * VisualRadius + 3f;
                    AppendCutDisplay(false, -partShift * 0.5f, positions, colors, glitter, bubbles);
                    partShift *= 0.5f;
                }
                AppendCutDisplay(true, partShift, positions, colors, glitter, bubbles);
                cutDrawBounds.Expand(2f * VisualRadius);
                cutPositions.SetData(positions);
                cutColors.SetData(colors);
                if (glitter != null)
                {
                    cutGlitter ??= new ComputeBuffer(fluid.Capacity * 2, WaxGlitter.BufferStride);
                    cutGlitter.SetData(glitter);
                }
                if (cutBubbleDrawCount > 0) cutBubbles.SetData(bubbles, 0, 0, cutBubbleDrawCount);
            }
            BindCutDisplay();
            PositionCamera();
            ResetMeasurements();
        }

        private void AppendCutDisplay(bool onlyPart, float shift, Vector4[] positions, WaxColorState[] colors,
            Vector3Int[] glitter, WaxBubble[] bubbles)
        {
            for (int i = 0; i < cutResult.Positions.Length; i++)
            {
                if (onlyPart && !cutResult.InPart[i]) continue;
                Vector4 position = cutResult.Positions[i];
                position.x += shift;
                if (cutDrawCount == 0) cutDrawBounds = new Bounds(position, Vector3.zero);
                else cutDrawBounds.Encapsulate((Vector3)position);
                colors[cutDrawCount] = cutResult.Colors[i];
                if (glitter != null) glitter[cutDrawCount] = cutResult.GlitterUnits[i];
                positions[cutDrawCount++] = position;
            }
            foreach (WaxBubble original in cutResult.Bubbles)
            {
                if (onlyPart ? !cutResult.ContainsBubble(original) : original.Phase != 1 && original.Phase != 2) continue;
                WaxBubble display = original;
                display.PositionRadius.x += shift;
                bubbles[cutBubbleDrawCount++] = display;
            }
        }

        private bool ShowingCutBuffers => cutResult != null && cutView != CutView.Original;

        private void BindCutDisplay()
        {
            ComputeBuffer positions = ShowingCutBuffers ? cutPositions : fluid.Positions;
            ComputeBuffer colors = ShowingCutBuffers ? cutColors : fluid.ColorUnits;
            particleProperties.SetBuffer("_WaxPositions", positions);
            particleProperties.SetBuffer("_WaxColorUnits", colors);
            bubbleProperties?.SetBuffer("_Bubbles", ShowingCutBuffers ? cutBubbles : fluid.Bubbles);
            surfaceRenderer.SetParticleBuffers(positions, colors, ShowingCutBuffers ? cutDrawCount : 0);
            densityRenderer.SetParticleBuffers(positions, colors, ShowingCutBuffers ? cutDrawCount : 0,
                ShowingCutBuffers && cutResult.GlitterUnits != null ? cutGlitter : null,
                ShowingCutBuffers && cutResult.HasGlue);
        }

        private void ClearCutResult()
        {
            if (cutResult != null)
            {
                cutResult = null;
                BindCutDisplay();
                PositionCamera();
            }
            cutMessage = null;
        }
    }
}
