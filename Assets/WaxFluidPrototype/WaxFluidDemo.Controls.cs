using UnityEngine;

namespace Sealingwax.Prototype
{
    // Operation panels for head release, melting, thermal settings and reheating.
    public sealed partial class WaxFluidDemo
    {
        private void DrawHeadReleaseControls()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(pressed ? "Space ヘッドを上げる" : "Space ヘッドを押す")) TogglePress();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && pressed && fullPressAt >= 0f;
            if (GUILayout.Button("下げたまま冷やす"))
            {
                paused = false;
                accumulator = 0f;
                showHead = true;
                ResetMeasurements();
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            if (GUILayout.Button($"上げる速さ {PressSpeeds[releaseSpeedIndex]:F0}mm/s（仮・切替）"))
            {
                releaseSpeedIndex = (releaseSpeedIndex + 1) % PressSpeeds.Length;
                ResetMeasurements();
            }
        }

        private void DrawMeltingControls()
        {
            GUILayout.Label("ビーズ5粒＝1シール分 1.5g（1粒0.3g）");
            GUILayout.Label("初期色：赤2粒・金3粒を隣り合わせ（同じ物性）");
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && !beadMelting.HasBatch;
            if (GUILayout.Button("ビーズを入れる（5粒）") && beadMelting.AddBatch())
            {
                UpdateTrialPresentation();
                ResetMeasurements();
            }
            GUI.enabled = previousEnabled && beadMelting.HasBatch;
            if (GUILayout.Button(beadMelting.Heating ? "加熱を止める" : "加熱する"))
            {
                beadMelting.Heating = !beadMelting.Heating;
                ResetMeasurements();
            }
            GUI.enabled = previousEnabled;
            GUILayout.Label("投入は1回分まで。入れ直すときはリセット。");
            GUILayout.Label($"経過 {simulatedTime:F1}秒{(paused ? "（一時停止中）" : "")}");
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(stirring ? "C 混ぜるのを止める" : "C 混ぜる"))
            {
                ToggleStirring();
            }
            if (GUILayout.Button($"S 混ぜる速さ：{(stirringSpeedIndex == 0 ? "普通" : "速い")}（仮）"))
            {
                CycleStirringSpeed();
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("混ぜる時間で色の筋から均一へ（交換速度は仮）。");
            GUILayout.Label($"スプーンの傾き（仮）：{spoonTiltDegrees:F0}°");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Q 傾き－"))
            {
                AdjustSpoon(-SpoonTiltStepDegrees, 0f);
            }
            if (GUILayout.Button("E 傾き＋"))
            {
                AdjustSpoon(SpoonTiltStepDegrees, 0f);
            }
            if (GUILayout.Button("Z 水平に戻す"))
            {
                AdjustSpoon(-spoonTiltDegrees, 0f);
            }
            GUILayout.EndHorizontal();
            GUILayout.Label($"注ぐ位置のずらし（仮）：{pourOffset:F0}mm");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("A 注ぐ位置を左へ"))
            {
                AdjustSpoon(0f, -PourOffsetStep);
            }
            if (GUILayout.Button("D 注ぐ位置を右へ"))
            {
                AdjustSpoon(0f, PourOffsetStep);
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("傾ける角度・時間で量を調整。水平に戻すと止まります。");
            GUILayout.Space(4f);
        }

        private void DrawThermalControls()
        {
            GUILayout.Label("05-1 温度と粘度（すべて仮設定）");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(fluid.Kind == WaxKind.Runny ? "サラサラな蝋（選択中）" : "サラサラな蝋"))
                SelectWaxKind(WaxKind.Runny);
            if (GUILayout.Button(fluid.Kind == WaxKind.Tenacious ? "粘り強い蝋（選択中）" : "粘り強い蝋"))
                SelectWaxKind(WaxKind.Tenacious);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(fluid.BaseKind == WaxBaseKind.Marble ? "大理石（選択中）" : "大理石"))
                SelectBaseKind(WaxBaseKind.Marble);
            if (GUILayout.Button(fluid.BaseKind == WaxBaseKind.SiliconeMat ? "シリコンマット（選択中）" : "シリコンマット"))
                SelectBaseKind(WaxBaseKind.SiliconeMat);
            GUILayout.EndHorizontal();
            GUILayout.Label("同じ初期状態の比較は選択後にリセット。");
        }

        private void DrawSolidificationControls()
        {
            GUILayout.Label("05-2 固まり方（仮設定）");
            if (GUILayout.Button("単色の固化蝋を用意（赤1.5g・片面試験）"))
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
            GUILayout.Label("世界の中心で左右を分け、注いだ蝋だけを照射。");
            GUILayout.Label("片面を温める→押す→加熱を止めて再開→冷やす。");
            GUILayout.Label("待ち時間比較：十分／少量で、待ってから押す。");
        }

        private void DrawReheatButtons()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(fluid.ReheatSide < 0 ? "左半分を加熱中" : "左半分を温める")) StartReheating(-1);
            if (GUILayout.Button(fluid.ReheatSide > 0 ? "右半分を加熱中" : "右半分を温める")) StartReheating(1);
            if (GUILayout.Button("温め直しを止める"))
            {
                fluid.SetReheating(0);
                ResetMeasurements();
            }
            GUILayout.EndHorizontal();
        }
    }
}
