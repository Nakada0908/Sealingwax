using UnityEngine;

namespace Sealingwax.Prototype
{
    // Operation panels for head release, melting, thermal settings and reheating.
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<float> releaseSpeedText = new();
        private readonly PanelText<(double time, bool paused)> meltingElapsedText = new();
        private readonly PanelText<float> stirringSpeedText = new();
        private readonly PanelText<float> spoonTiltText = new();
        private readonly PanelText<float> pourOffsetText = new();

        private static double RoundDisplayTime(float time) => System.Math.Round(time, 1);

        private string imprintMeasurement;

        private void DrawHeadReleaseControls()
        {
            GUILayout.BeginHorizontal();
            if (DrawButton(pressed ? "Space ヘッドを上げる" : "Space ヘッドを押す")) TogglePress();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && pressed && fullPressAt >= 0f;
            if (DrawButton("下げたまま冷やす"))
            {
                paused = false;
                accumulator = 0f;
                showHead = true;
                ResetMeasurements();
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            if (DrawButton(releaseSpeedText.Get(PressSpeeds[releaseSpeedIndex], static v => $"上げる速さ {v:F0}mm/s（仮・切替）")))
            {
                releaseSpeedIndex = (releaseSpeedIndex + 1) % PressSpeeds.Length;
                ResetMeasurements();
            }
            GUI.enabled = enabled && !pressed && !releasing && fullPressAt >= 0f && fluid.CanReleaseHead;
            if (DrawButton("固まった刻印の凹凸を計測"))
            {
                // Only read back positions on explicit request, after cooling and release.
                var profile = WaxImprintProfile.Read(fluid, cutImprintOffset ?? stampOffset, cutImprintTilt * Mathf.Deg2Rad);
                imprintMeasurement = profile.Summary;
            }
            GUI.enabled = enabled;
            if (imprintMeasurement != null) DrawLabel(imprintMeasurement);
        }

        private void DrawMeltingControls()
        {
            DrawLabel("ビーズ5粒＝1シール分 1.5g（1粒0.3g）");
            DrawLabel("初期色：赤2粒・金3粒を隣り合わせ（同じ物性）");
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && !beadMelting.HasBatch;
            if (DrawButton("ビーズを入れる（5粒）") && beadMelting.AddBatch())
            {
                UpdateTrialPresentation();
                ResetMeasurements();
            }
            GUI.enabled = previousEnabled && beadMelting.HasBatch;
            if (DrawButton(beadMelting.Heating ? "加熱を止める" : "加熱する"))
            {
                beadMelting.Heating = !beadMelting.Heating;
                ResetMeasurements();
            }
            GUI.enabled = previousEnabled;
            DrawLabel("投入は1回分まで。入れ直すときはリセット。");
            DrawLabel(meltingElapsedText.Get((RoundDisplayTime(simulatedTime), paused),
                static v => $"経過 {v.time:F1}秒{(v.paused ? "（一時停止中）" : "")}"));
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (DrawButton(stirring ? "C 混ぜるのを止める" : "C 混ぜる"))
            {
                ToggleStirring();
            }
            if (DrawButton("S 混ぜる速さを切り替え"))
            {
                CycleStirringSpeed();
            }
            GUILayout.EndHorizontal();
            DrawLabel(stirringSpeedText.Get(stirringSpeed, static v => $"混ぜる速さ {v:F1} rad/s"));
            SetStirringSpeed(GUILayout.HorizontalSlider(stirringSpeed, MinimumStirringSpeed, MaximumStirringSpeed));
            DrawLabel("混ぜる時間で色の筋から均一へ（交換速度は仮）。");
            DrawLabel(spoonTiltText.Get(spoonTiltDegrees, static v => $"スプーンの傾き（仮）：{v:F0}°"));
            GUILayout.BeginHorizontal();
            if (DrawButton("Q 傾き－"))
            {
                AdjustSpoon(-SpoonTiltStepDegrees, 0f);
            }
            if (DrawButton("E 傾き＋"))
            {
                AdjustSpoon(SpoonTiltStepDegrees, 0f);
            }
            if (DrawButton("Z 水平に戻す"))
            {
                AdjustSpoon(-spoonTiltDegrees, 0f);
            }
            GUILayout.EndHorizontal();
            DrawLabel(pourOffsetText.Get(pourOffset, static v => $"注ぐ位置のずらし（仮）：{v:F0}mm"));
            GUILayout.BeginHorizontal();
            if (DrawButton("A 注ぐ位置を左へ"))
            {
                AdjustSpoon(0f, -PourOffsetStep);
            }
            if (DrawButton("D 注ぐ位置を右へ"))
            {
                AdjustSpoon(0f, PourOffsetStep);
            }
            GUILayout.EndHorizontal();
            DrawLabel("傾ける角度・時間で量を調整。水平に戻すと止まります。");
            GUILayout.Space(4f);
        }

        private void DrawThermalControls()
        {
            DrawLabel("05-1 温度と粘度（すべて仮設定）");
            GUILayout.BeginHorizontal();
            if (DrawButton(fluid.Kind == WaxKind.Runny ? "サラサラな蝋（選択中）" : "サラサラな蝋"))
                SelectWaxKind(WaxKind.Runny);
            if (DrawButton(fluid.Kind == WaxKind.Tenacious ? "粘り強い蝋（選択中）" : "粘り強い蝋"))
                SelectWaxKind(WaxKind.Tenacious);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (DrawButton(fluid.BaseKind == WaxBaseKind.Marble ? "大理石（選択中）" : "大理石"))
                SelectBaseKind(WaxBaseKind.Marble);
            if (DrawButton(fluid.BaseKind == WaxBaseKind.SiliconeMat ? "シリコンマット（選択中）" : "シリコンマット"))
                SelectBaseKind(WaxBaseKind.SiliconeMat);
            GUILayout.EndHorizontal();
            DrawLabel("同じ初期状態の比較は選択後にリセット。");
        }

        private void DrawSolidificationControls()
        {
            DrawLabel("05-2 固まり方（仮設定）");
            if (DrawButton("単色の固化蝋を用意（赤1.5g・片面試験）"))
            {
                meltingMode = false;
                fluid.ResetSolidificationTrial();
                stampTiltDegrees = 0f;
                stampOffset = 0f;
                gapIndex = 0;
                grooveWidthIndex = 0;
                fluid.SetGrooveWidth(GrooveWidths[grooveWidthIndex]);
                UpdateGrooveGuide();
                ResetTrial();
                if (surfaceRenderer.Error == null) surfaceMode = true;
            }
            DrawReheatButtons();
            DrawLabel("世界の中心で左右を分け、注いだ蝋だけを照射。");
            DrawLabel("片面を温める→押す→加熱を止めて再開→冷やす。");
            DrawLabel("待ち時間比較：十分／少量で、待ってから押す。");
        }

        private void DrawReheatButtons()
        {
            GUILayout.BeginHorizontal();
            if (DrawButton(fluid.ReheatSide < 0 ? "左半分を加熱中" : "左半分を温める")) StartReheating(-1);
            if (DrawButton(fluid.ReheatSide > 0 ? "右半分を加熱中" : "右半分を温める")) StartReheating(1);
            if (DrawButton("温め直しを止める"))
            {
                fluid.SetReheating(0);
                ResetMeasurements();
            }
            GUILayout.EndHorizontal();
        }
    }
}
