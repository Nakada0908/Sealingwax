using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private static readonly int BubblesId = Shader.PropertyToID("_Bubbles");
        private static readonly int SelectedBubbleId = Shader.PropertyToID("_SelectedBubble");
        private static readonly int FrozenBubblesOnlyId = Shader.PropertyToID("_FrozenBubblesOnly");
        private static readonly int WaxCloseViewId = Shader.PropertyToID("_WaxCloseView");

        private readonly PanelText<(int mobile, int frozen, int escaped, int poured, int frozenPoured)> bubbleCountsText = new();
        private readonly PanelText<(int number, string state, bool poured, string source, Vector4 position, float diameter)> selectedBubbleText = new();
        private readonly PanelText<(int born, int seed)> bubbleHistoryText = new();

        private void CreateBubbleDisplay()
        {
            Shader shader = Resources.Load<Shader>("WaxBubbles");
            if (shader == null || !shader.isSupported)
            {
                bubbleDisplayError = "気泡の透視表示シェーダーを使用できません。数値で追跡できます。";
                return;
            }
            bubbleMaterial = new Material(shader) { enableInstancing = true };
            bubbleProperties = new MaterialPropertyBlock();
            bubbleProperties.SetBuffer(BubblesId, fluid.ReadOnlyBubbles);
        }

        private void ObserveEscapePit()
        {
            if (DoublePressActive || ShowingCutBuffers) return;
            if (escapePit.Observe(fluid.BubbleSamples) && !meltingMode)
                pouredPit = escapePit.ForReplay();
            if (pressed || releasing)
                escapePit.CheckHeadContact(stampHeight, Mathf.Tan(stampTiltDegrees * Mathf.Deg2Rad), stampOffset);
        }

        private void InvalidateSurfaceDetails()
        {
            pressWrinkleStrength = 0f;
            escapePit.Invalidate();
        }

        private void DrawBubbles()
        {
            if (!showBubbles || bubbleMaterial == null || fluid.Count == 0) return;
            // Stamp mode starts with a synchronous bubble snapshot. Only the spoon can
            // emit new bubbles, so an empty stamp buffer stays empty until the next reset.
            if (!ShowingCutBuffers && !fluid.SpoonActive && fluid.BornBubbleCount == 0) return;
            int count = ShowingCutBuffers ? cutBubbleDrawCount : WaxFluidSimulation.BubbleCapacity;
            if (count == 0) return;
            bubbleProperties.SetInt(SelectedBubbleId, ShowingCutBuffers ? -1 : selectedBubble);
            bubbleProperties.SetInt(FrozenBubblesOnlyId, frozenBubblesOnly ? 1 : 0);
            bubbleProperties.SetInt(WaxCloseViewId, closeView ? 1 : 0);
            var parameters = new RenderParams(bubbleMaterial)
            {
                camera = demoCamera,
                worldBounds = ShowingCutBuffers ? cutDrawBounds : ActiveDrawBounds,
                matProps = bubbleProperties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderPrimitives(parameters, MeshTopology.Triangles, 6, count);
        }

        private bool MatchesBubbleFilter(WaxBubble bubble)
            => bubble.Phase != 0 && bubble.Phase != 4 && (!frozenBubblesOnly || (bubble.Phase == 2 && bubble.Poured));

        private void SelectBubble(int direction)
        {
            for (int step = 1; step <= WaxFluidSimulation.BubbleCapacity; step++)
            {
                int index = (selectedBubble + direction * step + WaxFluidSimulation.BubbleCapacity * 2)
                    % WaxFluidSimulation.BubbleCapacity;
                if (!MatchesBubbleFilter(fluid.BubbleSamples[index])) continue;
                selectedBubble = index;
                return;
            }
            selectedBubble = -1;
        }

        private void DrawBubbleControls()
        {
            GUILayout.BeginHorizontal();
            if (DrawButton(showBubbles ? "気泡の透視表示を隠す" : "気泡を透視表示する"))
            {
                showBubbles = !showBubbles;
                ResetMeasurements();
            }
            if (DrawButton(frozenBubblesOnly ? "すべての気泡を確認" : "印影に残った気泡を確認"))
            {
                frozenBubblesOnly = !frozenBubblesOnly;
                fluid.ReadBubbles();
                SelectBubble(1);
                showBubbles = true;
                ResetMeasurements();
            }
            GUILayout.EndHorizontal();
        }

        private void DrawBubbleStatus(GUIStyle wrappedStyle, bool compact = false)
        {
            DrawLabel("注ぐ前からある気泡（06-2・仮）", compact ? null : statusStyle);
            DrawBubbleControls();
            DrawLabel(bubbleCountsText.Get((fluid.MobileBubbleCount, fluid.FrozenBubbleCount, fluid.EscapedBubbleCount,
                fluid.PouredBubbleCount, fluid.FrozenPouredBubbleCount), static v =>
                $"移動中 {v.mobile}個／固化残留 {v.frozen}個／抜けた泡 {v.escaped}個\n"
                + $"注いだ泡 {v.poured}個（脱出を含む）／印影の固化残留 {v.frozenPoured}個"), wrappedStyle);
            if (fluid.BornBubbleCount == 0) selectedBubble = -1;
            else if (selectedBubble < 0 || !MatchesBubbleFilter(fluid.BubbleSamples[selectedBubble])) SelectBubble(1);
            GUILayout.BeginHorizontal();
            if (DrawButton("前の気泡")) SelectBubble(-1);
            if (DrawButton("次の気泡")) SelectBubble(1);
            if (DrawButton("気泡を今すぐ計測")) fluid.ReadBubbles();
            GUILayout.EndHorizontal();
            if (selectedBubble >= 0)
            {
                WaxBubble bubble = fluid.BubbleSamples[selectedBubble];
                string state = bubble.Phase == 4 ? "ヒーター除去" : bubble.Phase == 3 ? "抜けた位置" : bubble.Phase == 2 ? "固化残留" : "移動中";
                string source = bubble.State.w == 3f ? "ヒーター過熱" : bubble.State.w == 2f ? "注ぐ時" : "混ぜる時";
                DrawLabel(selectedBubbleText.Get((selectedBubble + 1, state, bubble.Poured, source, bubble.PositionRadius, bubble.Diameter),
                    static v => $"気泡番号 {v.number}：{v.state}／{(v.poured ? "注いだ蝋" : "スプーン内")}／{v.source}に発生\n"
                        + $"位置 横{v.position.x:F2}・高さ{v.position.y:F2}・奥行{v.position.z:F2}mm／直径 {v.diameter:F2}mm（仮）"), wrappedStyle);
            }
            else DrawLabel(frozenBubblesOnly ? "注いだ蝋に固化残留した気泡はまだありません。" : "気泡はまだ発生していません。", wrappedStyle);
            if (bubbleDisplayError != null) DrawLabel(bubbleDisplayError, wrappedStyle);
            if (compact) return;
            DrawLabel("内部を透視：青＝移動、橙＝固化残留、白＝選択中。全体表示は最小半径2画素、近接表示は記録した半径。表面・粒子表示で共通。", wrappedStyle);
            DrawLabel("泡は蝋と一緒に移動し、液体中で浮上します。表面で抜けるか、固化して同じ位置に残ります。温め直すと再び動きます。", wrappedStyle);
            DrawLabel(bubbleHistoryText.Get((fluid.BornBubbleCount, fluid.BubbleSeed), static v =>
                $"発生記録 {v.born}／{WaxFluidSimulation.BubbleCapacity}件、乱数 {v.seed}。上限後は新規発生を停止、抜けた泡の番号もリセットまで保持。"), wrappedStyle);
            if (DrawButton("乱数を替えて最初から（溶かす試験）") && !SheetReturnBlocked)
            {
                fluid.SetBubbleSeed(unchecked(fluid.BubbleSeed + 1));
                meltingMode = true;
                ResetTrial();
            }
            DrawLabel("発生率・寸法・浮上・表面判定は仮。気泡の体積分だけ蝋を削る処理や圧力の反作用はありません。", wrappedStyle);
        }
    }
}
