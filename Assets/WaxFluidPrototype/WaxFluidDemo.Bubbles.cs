using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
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
            bubbleProperties.SetBuffer("_Bubbles", fluid.Bubbles);
        }

        private void DrawBubbles()
        {
            if (!showBubbles || bubbleMaterial == null || fluid.Count == 0) return;
            int count = ShowingCutBuffers ? cutBubbleDrawCount : WaxFluidSimulation.BubbleCapacity;
            if (count == 0) return;
            bubbleProperties.SetInt("_SelectedBubble", ShowingCutBuffers ? -1 : selectedBubble);
            bubbleProperties.SetInt("_FrozenBubblesOnly", frozenBubblesOnly ? 1 : 0);
            bubbleProperties.SetInt("_WaxCloseView", closeView ? 1 : 0);
            var parameters = new RenderParams(bubbleMaterial)
            {
                camera = demoCamera,
                worldBounds = ShowingCutBuffers ? cutDrawBounds : new Bounds(new Vector3(0f, 21f, 0f), new Vector3(64f, 44f, 64f)),
                matProps = bubbleProperties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderPrimitives(parameters, MeshTopology.Triangles, 6, count);
        }

        private bool MatchesBubbleFilter(WaxBubble bubble)
            => bubble.Phase != 0 && (!frozenBubblesOnly || (bubble.Phase == 2 && bubble.Poured));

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
            GUILayout.Label("06-2 注ぐ前からある気泡（仮）");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(showBubbles ? "気泡の透視表示を隠す" : "気泡を透視表示する"))
            {
                showBubbles = !showBubbles;
                ResetMeasurements();
            }
            if (GUILayout.Button(frozenBubblesOnly ? "すべての気泡を確認" : "印影に残った気泡を確認"))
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
            DrawBubbleControls();
            GUILayout.Label($"移動中 {fluid.MobileBubbleCount}個／固化残留 {fluid.FrozenBubbleCount}個／抜けた泡 {fluid.EscapedBubbleCount}個", wrappedStyle);
            GUILayout.Label($"注いだ泡 {fluid.PouredBubbleCount}個（脱出を含む）／印影の固化残留 {fluid.FrozenPouredBubbleCount}個", wrappedStyle);
            if (selectedBubble < 0 || !MatchesBubbleFilter(fluid.BubbleSamples[selectedBubble])) SelectBubble(1);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("前の気泡")) SelectBubble(-1);
            if (GUILayout.Button("次の気泡")) SelectBubble(1);
            if (GUILayout.Button("気泡を今すぐ計測")) fluid.ReadBubbles();
            GUILayout.EndHorizontal();
            if (selectedBubble >= 0)
            {
                WaxBubble bubble = fluid.BubbleSamples[selectedBubble];
                Vector4 p = bubble.PositionRadius;
                string state = bubble.Phase == 3 ? "抜けた位置" : bubble.Phase == 2 ? "固化残留" : "移動中";
                string source = bubble.State.w == 2f ? "注ぐ時" : "混ぜる時";
                GUILayout.Label($"気泡番号 {selectedBubble + 1}：{state}／{(bubble.Poured ? "注いだ蝋" : "スプーン内")}／{source}に発生\n"
                    + $"位置 横{p.x:F2}・高さ{p.y:F2}・奥行{p.z:F2}mm／直径 {bubble.Diameter:F2}mm（仮）", wrappedStyle);
            }
            else GUILayout.Label(frozenBubblesOnly ? "注いだ蝋に固化残留した気泡はまだありません。" : "気泡はまだ発生していません。", wrappedStyle);
            if (bubbleDisplayError != null) GUILayout.Label(bubbleDisplayError, wrappedStyle);
            if (compact) return;
            GUILayout.Label("内部を透視：青＝移動、橙＝固化残留、白＝選択中。全体表示は最小半径2画素、近接表示は記録した半径。表面・粒子表示で共通。", wrappedStyle);
            GUILayout.Label("泡は蝋と一緒に移動し、液体中で浮上します。表面で抜けるか、固化して同じ位置に残ります。温め直すと再び動きます。", wrappedStyle);
            GUILayout.Label($"発生記録 {fluid.BornBubbleCount}／{WaxFluidSimulation.BubbleCapacity}件、乱数 {fluid.BubbleSeed}。上限後は新規発生を停止、抜けた泡の番号もリセットまで保持。", wrappedStyle);
            if (GUILayout.Button("乱数を替えて最初から（溶かす試験）"))
            {
                fluid.SetBubbleSeed(unchecked(fluid.BubbleSeed + 1));
                meltingMode = true;
                ResetTrial();
            }
            GUILayout.Label("発生率・寸法・浮上・表面判定は仮。気泡の体積分だけ蝋を削る処理や圧力の反作用はありません。", wrappedStyle);
        }
    }
}
