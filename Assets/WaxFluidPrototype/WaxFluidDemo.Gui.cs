using UnityEngine;

namespace Sealingwax.Prototype
{
    // Overall/close-view panel layout; controls and measurements are drawn by their partial files.
    public sealed partial class WaxFluidDemo
    {
        private void OnGUI()
        {
            if (closeView && startupError == null && fluid != null)
            {
                DrawCloseViewControls();
                return;
            }
            const float margin = 16f;
            const float panelGap = 16f;
            const float controlPanelWidth = 420f;
            float controlPanelHeight = meltingMode ? 920f : 960f;
            const float measurementPanelWidth = 500f;
            float measurementPanelHeight = meltingMode ? 970f : 1120f;
            const float valueLabelWidth = 210f;
            float panelScale = Mathf.Min(1f,
                Screen.width / (controlPanelWidth + measurementPanelWidth + panelGap + margin * 2f),
                Screen.height / (Mathf.Max(controlPanelHeight, measurementPanelHeight) + margin * 2f));
            Matrix4x4 previousGuiMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(panelScale, panelScale, 1f)) * previousGuiMatrix;
            var wrappedLabelStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };

            GUILayout.BeginArea(new Rect(margin, margin, controlPanelWidth, controlPanelHeight), GUI.skin.box);
            controlsScroll = GUILayout.BeginScrollView(controlsScroll);
            if (startupError != null)
            {
                GUILayout.Label(startupError, wrappedLabelStyle);
            }
            else if (fluid != null)
            {
                statusStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 16 };
                GUILayout.Label("操作", statusStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(meltingMode ? "押印試験に切替" : "押印試験（選択中）"))
                {
                    SelectTrialMode(false);
                }
                if (GUILayout.Button(meltingMode ? "溶かす試験（選択中）" : "溶かす試験に切替"))
                {
                    SelectTrialMode(true);
                }
                GUILayout.EndHorizontal();
                DrawThermalControls();
                DrawSolidificationControls();
                if (meltingMode)
                {
                    DrawMeltingControls();
                }
                else
                {
                    DrawTrappedAirControls(wrappedLabelStyle);
                    if (DoublePressActive)
                    {
                        GUILayout.Label($"封蝋の蝋 {fluid.Count * WaxBeadMelting.GramsPerParticle:F3}g／端材 {fluid.OffcutCount * WaxBeadMelting.GramsPerParticle:F3}g");
                    }
                    else
                    {
                        GUILayout.Label(fluid.IsTrappedAirTrial ? "蝋：開放／閉塞の同量比較用 1.5g"
                            : fluid.IsSolidificationTrial ? "蝋：片面温め直し用の単色・固化蝋 1.5g"
                            : fluid.HasPouredInitialState
                            ? $"蝋：注いだ蝋 {fluid.Count * WaxBeadMelting.GramsPerParticle:F3}g | {fluid.Count:N0} 粒子"
                            : $"蝋：{(lowAmount ? "少量" : "十分")} | {fluid.Count:N0} 粒子");
                        GUILayout.Label(fluid.IsTrappedAirTrial ? "初期色：赤0.6g・金0.9g（同じ物性）"
                            : fluid.IsSolidificationTrial ? "初期色：赤のみ（この試験の投入量は赤1.5g）"
                            : fluid.HasPouredInitialState
                            ? "赤と金：注いだときの色を引き継ぎ"
                            : "初期色：赤と金を左右に分離（同じ物性）");
                    }
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("1 蝋：十分"))
                    {
                        SelectAmount(false);
                    }
                    if (GUILayout.Button("2 蝋：少量"))
                    {
                        SelectAmount(true);
                    }
                    GUILayout.EndHorizontal();
                    if (fluid.HasPouredInitialState)
                    {
                        GUILayout.Label("十分／少量を選ぶと従来の試験に戻ります。");
                    }
                    GUILayout.Space(4f);
                    DrawStampWorkControls();
                    GUILayout.Label($"経過 {simulatedTime:F1}秒");
                    GUILayout.Space(4f);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"傾き {stampTiltDegrees:F0}°", GUILayout.Width(valueLabelWidth));
                    if (GUILayout.Button("Q 傾き－"))
                    {
                        AdjustStampTilt(-StampTiltStepDegrees);
                    }
                    if (GUILayout.Button("E 傾き＋"))
                    {
                        AdjustStampTilt(StampTiltStepDegrees);
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"押す位置 {stampOffset:F0}mm（仮）", GUILayout.Width(valueLabelWidth));
                    if (GUILayout.Button("A 左へ"))
                    {
                        AdjustStampOffset(-StampOffsetStep);
                    }
                    if (GUILayout.Button("D 右へ"))
                    {
                        AdjustStampOffset(StampOffsetStep);
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"押す速さ {PressSpeeds[pressSpeedIndex]:F0}mm/s", GUILayout.Width(valueLabelWidth));
                    if (GUILayout.Button("S 速さ"))
                    {
                        CyclePressSpeed();
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"溝 幅{fluid.GrooveWidth:F1}×深さ{WaxFluidSimulation.GrooveDepth:F1}mm", GUILayout.Width(valueLabelWidth));
                    if (GUILayout.Button("G 溝幅"))
                    {
                        CycleGrooveWidth();
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"最小隙間設定 {LoweredStampHeights[gapIndex]:F1}mm（仮）", GUILayout.Width(valueLabelWidth));
                    if (GUILayout.Button("B 隙間"))
                    {
                        CycleGap();
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Label($"隙間 中央 {stampHeight:F2}／平面端 {CurrentHeadPlaneMinimumGap:F2}mm");
                }
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                GUILayout.Label(surfaceMode ? "表面表示" : "粒子表示", GUILayout.Width(valueLabelWidth));
                if (GUILayout.Button(surfaceMode ? "F 粒子表示" : "F 表面表示"))
                {
                    ToggleDisplayMode();
                }
                GUILayout.EndHorizontal();
                if (GUILayout.Button("X 近接確認（筋・押し跡・気泡）"))
                {
                    ToggleCloseView();
                }
                GUILayout.Label($"粒子間隔 {WaxFluidSimulation.Spacing:F2}mm | 衝突半径 {WaxFluidSimulation.ParticleRadius:F2}mm");
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("R リセット"))
                {
                    ResetTrial();
                }
                if (GUILayout.Button(paused ? "P 再開" : "P 一時停止"))
                {
                    TogglePause();
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(topView ? "V 斜め視点" : "V 真上視点"))
                {
                    ToggleCamera();
                }
                if (!meltingMode && GUILayout.Button(showHead ? "H ヘッドを隠す" : "H ヘッドを表示"))
                {
                    ToggleHead();
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            if (startupError == null && fluid != null)
            {
                float measurementPanelX = Screen.width / panelScale - margin - measurementPanelWidth;
                GUILayout.BeginArea(new Rect(measurementPanelX, margin, measurementPanelWidth, measurementPanelHeight), GUI.skin.box);
                measurementsScroll = GUILayout.BeginScrollView(measurementsScroll);
                if (meltingMode)
                {
                    DrawMeltingMass(wrappedLabelStyle);
                }
                else
                {
                    GUILayout.Label("蝋の流体試作 02-3 計測", statusStyle);
                    var timing = frameWindow.Summarize();
                    GUILayout.Label($"フレーム時間 ({frameWindow.Count}/{WaxFluidFrameWindow.Capacity})：中央値 {timing.median:F2}／p95 {timing.p95:F2}ms", wrappedLabelStyle);
                    GUILayout.Label($"{demoCamera.pixelWidth}×{demoCamera.pixelHeight} | レンダースケール {RenderScale:F2}", wrappedLabelStyle);
                    GUILayout.Label($"60fps目標の余裕（p95）：{(frameWindow.Count > 0 ? (WaxFluidFrameWindow.BudgetMs - timing.p95).ToString("F2") : "--")}ms（待ち時間含む）", wrappedLabelStyle);
                }
                GUILayout.Space(4f);
                DrawColorTotals(wrappedLabelStyle);
                GUILayout.Space(4f);
                DrawBubbleStatus(wrappedLabelStyle);
                GUILayout.Space(4f);
                DrawThermalStatus(wrappedLabelStyle);
                if (!meltingMode) DrawHeadReleaseStatus(wrappedLabelStyle);
                if (!meltingMode) DrawTrappedAirStatus(wrappedLabelStyle);
                GUILayout.Space(4f);
                if (GUILayout.Button("M 計測結果を出す"))
                {
                    DumpMeasurement("manual");
                    ResetMeasurements();
                }
                GUILayout.Label(meltingMode
                    ? "押印試験へは注いだ蝋の位置・量を引き継ぎます。R／溶かす試験への切替：空のスプーンに戻す。"
                    : DoublePressActive
                        ? "二度押しは固化までヘッドを下げたまま冷却します。R：最初の押印に戻す。"
                        : "押し切ると自動停止・ヘッド非表示。冷やすボタンで待ち、上げるボタンで離型。R：同じ設定で再実行。", wrappedLabelStyle);
                if (!meltingMode)
                {
                    GUILayout.Label("試験・表示設定の変更で300フレーム分の計測をクリアします。", wrappedLabelStyle);
                }
                if (surfaceRenderer.Error != null)
                {
                    GUILayout.Label(surfaceRenderer.Error, wrappedLabelStyle);
                }
                GUILayout.EndScrollView();
                GUILayout.EndArea();
            }

            GUI.matrix = previousGuiMatrix;
        }

        private void DrawCloseViewControls()
        {
            const float width = 640f;
            const float height = 490f;
            float scale = Mathf.Min(1f, Screen.width / (width + 32f), Screen.height / (height + 32f));
            Matrix4x4 previousGuiMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f)) * previousGuiMatrix;
            GUILayout.BeginArea(new Rect((Screen.width / scale - width) * 0.5f, 16f, width, height), GUI.skin.box);
            closeControlsScroll = GUILayout.BeginScrollView(closeControlsScroll);
            GUILayout.Label("近接確認：筋・押し跡・気泡。注ぐ・押す設定は全体表示に戻して操作できます。");
            GUILayout.Label($"蝋の平均温度（仮）{fluid.Temperature:F1}℃／固化 {fluid.SolidFraction:P1}／平均粘度（仮）{fluid.AverageViscosity:F3}");
            if (!meltingMode)
            {
                DrawStampWorkControls();
                DrawHeadReleaseStatus(new GUIStyle(GUI.skin.label) { wordWrap = true }, true);
                DrawTrappedAirStatus(new GUIStyle(GUI.skin.label) { wordWrap = true }, true);
            }
            DrawReheatButtons();
            DrawBubbleStatus(new GUIStyle(GUI.skin.label) { wordWrap = true }, true);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(surfaceMode ? "F 粒子表示" : "F 表面表示")) ToggleDisplayMode();
            if (GUILayout.Button(topView ? "V 斜め視点" : "V 真上視点")) ToggleCamera();
            if (GUILayout.Button("X 全体表示に戻る")) ToggleCloseView();
            GUILayout.EndHorizontal();
            if (surfaceMode && surfaceRenderer.Error == null)
            {
                GUILayout.BeginHorizontal();
                // 仮の調整範囲。表面表示のみに適用する。
                GUILayout.Label("艶");
                surfaceRenderer.Gloss = GUILayout.HorizontalSlider(surfaceRenderer.Gloss, 0f, 1f);
                GUILayout.Label("縁の丸み");
                surfaceRenderer.Rim = GUILayout.HorizontalSlider(surfaceRenderer.Rim, 0f, 1f);
                GUILayout.Label("刻印の陰影");
                surfaceRenderer.Relief = GUILayout.HorizontalSlider(surfaceRenderer.Relief, 0f, 1f);
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(paused ? "P 再開" : "P 一時停止")) TogglePause();
            if (GUILayout.Button("R リセット")) ResetTrial();
            if (!meltingMode && GUILayout.Button(showHead ? "H ヘッドを隠す" : "H ヘッドを表示")) ToggleHead();
            GUILayout.EndHorizontal();
            if (surfaceRenderer.Error != null) GUILayout.Label(surfaceRenderer.Error);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.matrix = previousGuiMatrix;
        }
    }
}
