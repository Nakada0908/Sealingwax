using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sealingwax.Prototype
{
    public sealed class WaxFluidDemo : MonoBehaviour
    {
        private const float RaisedStampHeight = 28f;
        internal const float VisualRadius = 0.66f; // 仮表示の半径。衝突半径とは別で、両表示モードで共通。
        private const float StampThickness = 3f;
        private const float MaxStampTiltDegrees = 10f; // 仮置き: 傾きの範囲は ±10°。
        private const float StampTiltStepDegrees = 1f; // 仮置き: 1回の操作で 1°。
        private const int MaxStepsPerFrame = 8;
        // 仮: スプーンの傾き範囲・操作刻み (度)、注ぐ位置の移動範囲・刻み (mm)。
        private const float MaxSpoonTiltDegrees = 75f;
        private const float SpoonTiltStepDegrees = 15f;
        private const float MaxPourOffset = 6f;
        private const float PourOffsetStep = 2f;
        // 仮: ヘッド中心を左右にずらす範囲・刻み (mm)、近接確認の表示範囲。
        private const float MaxStampOffset = 6f;
        private const float StampOffsetStep = 2f;
        private const float CloseViewSize = 20f;
        // 仮: 混ぜる速さは普通・速いの2段階 (rad/s)。
        private static readonly float[] StirringSpeeds = { 1.5f, 3f };

        // 仮置き: 遅い・普通・速いの押す速さ (mm/s)。初期値は普通。
        private static readonly float[] PressSpeeds = { 5f, 22f, 50f };
        // 仮置き: 02-3 の精度・負荷試験用。製品の溝寸法や最小厚みの決定値ではない。
        private static readonly float[] GrooveWidths = { 3f, 1.5f, 1f };
        // 衝突半径 0.53 mm では直径 1.06 mm 未満の隙間に 1 粒も収まらない。
        // 仮置きの 1.1 mm はその幾何学的下限ぎりぎりで、表現可能な厚みを保証しない。
        private static readonly float[] LoweredStampHeights = { 2.3f, 1.5f, 1.1f };

        [SerializeField] private ComputeShader fluidShader = null;
        [SerializeField] private Shader particleShader = null;
        [SerializeField] private Shader litShader = null;

        private WaxFluidSimulation fluid;
        private WaxFluidSurfaceRenderer surfaceRenderer;
        private WaxMeltingStage meltingStage;
        private readonly WaxBeadMelting beadMelting = new();
        private Func<int, int, int, bool> emitMeltedParticles;
        private bool meltingMode;
        private bool stirring;
        private int stirringSpeedIndex;
        private float spoonTiltDegrees;
        private float pourOffset;
        private readonly WaxFluidFrameWindow frameWindow = new();
        private Material waxMaterial;
        private Material trayMaterial;
        private Material stampMaterial;
        private GraphicsBuffer sphereVertices;
        private GraphicsBuffer sphereIndices;
        private MaterialPropertyBlock particleProperties;
        private Camera demoCamera;
        private GameObject stamp;
        private Transform grooveGuide;
        private int indexCount;
        private float accumulator;
        private float stampHeight = RaisedStampHeight;
        private float stampTiltDegrees;
        private float stampOffset;
        private int pressSpeedIndex = 1;
        private int releaseSpeedIndex = 1; // 仮: 上げる速さも既存の 5 / 22 / 50 mm/s を使う。
        private int grooveWidthIndex;
        private int gapIndex;
        private float simulatedTime;
        private bool pressed;
        private bool releasing;
        private float pressBeganAt = -1f;
        private float fullPressAt = -1f;
        private float pressInitialTemperature;
        private string lastReleaseRecord;
        private bool paused;
        private bool showHead = true;
        private bool topView;
        private bool closeView;
        private bool lowAmount;
        private bool surfaceMode;
        private bool captureAtFullPress;
        private Vector2Int measuredResolution;
        private float measuredRenderScale;
        private int measuredVSync;
        private int measuredFrameCap;
        private string startupError;
        private GUIStyle statusStyle;

        private void Start()
        {
            try
            {
                if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsInstancing)
                {
                    throw new InvalidOperationException("This prototype requires compute shaders and GPU instancing.");
                }
                if (fluidShader == null || particleShader == null || litShader == null || !particleShader.isSupported)
                {
                    throw new InvalidOperationException("The prototype scene needs its shaders.");
                }

                fluid = new WaxFluidSimulation();
                fluid.Initialize(fluidShader);
                CreateStage();
                meltingStage = new WaxMeltingStage(transform, litShader, fluid);
                emitMeltedParticles = (bead, first, count) => meltingStage.Emit(bead, first, count, beadMelting.Temperature);
                CreateParticleGeometry();
                surfaceRenderer = new WaxFluidSurfaceRenderer(demoCamera, fluid.Positions, fluid.RedUnits);
                ResetMeasurements();
            }
            catch (Exception error)
            {
                startupError = "流体試作デモを開始できませんでした。\n詳細はコンソールを確認してください。";
                Debug.LogException(error, this);
                ReleaseResources();
            }
        }

        private void Update()
        {
            if (fluid == null)
            {
                return;
            }

            // Record completed frame intervals before applying this frame's inputs.
            CheckMeasurementConditions();
            frameWindow.Record(Time.realtimeSinceStartupAsDouble);
            HandleKeyboard();
            if (!paused)
            {
                accumulator = Mathf.Min(accumulator + Time.unscaledDeltaTime, MaxStepsPerFrame * WaxFluidSimulation.StepSeconds);
                while (!paused && accumulator >= WaxFluidSimulation.StepSeconds)
                {
                    Advance();
                    accumulator -= WaxFluidSimulation.StepSeconds;
                }
                if (paused)
                {
                    accumulator = 0f;
                }
            }

            if (meltingMode)
            {
                fluid.UpdatePouredCount();
            }
            fluid.UpdateColorTotals();
            fluid.UpdateThermalSummary();
            Quaternion stampRotation = Quaternion.Euler(0f, 0f, stampTiltDegrees);
            stamp.transform.localRotation = stampRotation;
            // Rotate around the centre of the underside to match the shader's plane.
            stamp.transform.localPosition = new Vector3(stampOffset, stampHeight, 0f)
                + stampRotation * (Vector3.up * (StampThickness * 0.5f));
            UpdateTrialPresentation();
            if (!surfaceMode)
            {
                DrawParticles();
            }
        }

        private void UpdateTrialPresentation()
        {
            stamp.SetActive(!meltingMode && showHead);
            meltingStage.Update(meltingMode, beadMelting);
            surfaceRenderer.Enabled = surfaceMode && isActiveAndEnabled;
            // Count is the active prefix, including zero before the first bead starts melting.
            surfaceRenderer.ParticleCount = fluid.Count;
        }

        private void OnDestroy()
        {
            ReleaseResources();
        }

        private void OnDisable()
        {
            if (surfaceRenderer != null)
            {
                surfaceRenderer.Enabled = false;
            }
            ResetMeasurements();
        }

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
                    GUILayout.Label(fluid.IsSolidificationTrial ? "蝋：片面温め直し用の単色・固化蝋 1.5g"
                        : fluid.HasPouredInitialState
                        ? $"蝋：注いだ蝋 {fluid.Count * WaxBeadMelting.GramsPerParticle:F3}g | {fluid.Count:N0} 粒子"
                        : $"蝋：{(lowAmount ? "少量" : "十分")} | {fluid.Count:N0} 粒子");
                    GUILayout.Label(fluid.IsSolidificationTrial ? "初期色：赤のみ（この試験の投入量は赤1.5g）"
                        : fluid.HasPouredInitialState
                        ? "赤と金：注いだときの色を引き継ぎ"
                        : "初期色：赤と金を左右に分離（同じ物性）");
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
                    DrawHeadReleaseControls();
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
                if (GUILayout.Button("X 近接確認（筋と押し跡）"))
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
            GUILayout.EndArea();

            if (startupError == null && fluid != null)
            {
                float measurementPanelX = Screen.width / panelScale - margin - measurementPanelWidth;
                GUILayout.BeginArea(new Rect(measurementPanelX, margin, measurementPanelWidth, measurementPanelHeight), GUI.skin.box);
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
                DrawThermalStatus(wrappedLabelStyle);
                if (!meltingMode) DrawHeadReleaseStatus(wrappedLabelStyle);
                GUILayout.Space(4f);
                if (GUILayout.Button("M 計測結果を出す"))
                {
                    DumpMeasurement("manual");
                    ResetMeasurements();
                }
                GUILayout.Label(meltingMode
                    ? "押印試験へは注いだ蝋の位置・量を引き継ぎます。R／溶かす試験への切替：空のスプーンに戻す。"
                    : "押し切ると自動停止・ヘッド非表示。冷やすボタンで待ち、上げるボタンで離型。R：同じ設定で再実行。", wrappedLabelStyle);
                if (!meltingMode)
                {
                    GUILayout.Label("試験・表示設定の変更で300フレーム分の計測をクリアします。", wrappedLabelStyle);
                }
                if (surfaceRenderer.Error != null)
                {
                    GUILayout.Label(surfaceRenderer.Error, wrappedLabelStyle);
                }
                GUILayout.EndArea();
            }

            GUI.matrix = previousGuiMatrix;
        }

        private void DrawCloseViewControls()
        {
            const float width = 640f;
            const float height = 410f;
            float scale = Mathf.Min(1f, Screen.width / (width + 32f), Screen.height / (height + 32f));
            Matrix4x4 previousGuiMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f)) * previousGuiMatrix;
            GUILayout.BeginArea(new Rect((Screen.width / scale - width) * 0.5f, 16f, width, height), GUI.skin.box);
            GUILayout.Label("近接確認：筋と押し跡。注ぐ・押す設定は全体表示に戻して操作できます。");
            GUILayout.Label($"蝋の平均温度（仮）{fluid.Temperature:F1}℃／固化 {fluid.SolidFraction:P1}／平均粘度（仮）{fluid.AverageViscosity:F3}");
            if (!meltingMode)
            {
                DrawHeadReleaseControls();
                DrawHeadReleaseStatus(new GUIStyle(GUI.skin.label) { wordWrap = true }, true);
            }
            DrawReheatButtons();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(surfaceMode ? "F 粒子表示" : "F 表面表示")) ToggleDisplayMode();
            if (GUILayout.Button(topView ? "V 斜め視点" : "V 真上視点")) ToggleCamera();
            if (GUILayout.Button("X 全体表示に戻る")) ToggleCloseView();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(paused ? "P 再開" : "P 一時停止")) TogglePause();
            if (GUILayout.Button("R リセット")) ResetTrial();
            if (!meltingMode && GUILayout.Button(showHead ? "H ヘッドを隠す" : "H ヘッドを表示")) ToggleHead();
            GUILayout.EndHorizontal();
            if (surfaceRenderer.Error != null) GUILayout.Label(surfaceRenderer.Error);
            GUILayout.EndArea();
            GUI.matrix = previousGuiMatrix;
        }

        private void Advance()
        {
            if (meltingMode)
            {
                beadMelting.Step(WaxFluidSimulation.StepSeconds, emitMeltedParticles);
                fluid.SetSpoonTemperature(beadMelting.SpoonTemperature);
                meltingStage.StepStirrer(stirring, StirringSpeeds[stirringSpeedIndex]);
                fluid.Step(false, RaisedStampHeight, 0f);
                simulatedTime += WaxFluidSimulation.StepSeconds;
                return;
            }
            float stampTiltRadians = stampTiltDegrees * Mathf.Deg2Rad;
            // Keep the low edge's gap at the existing press limit, including the collision radius.
            float minimumStampHeight = LoweredStampHeights[gapIndex] + Mathf.Abs(Mathf.Tan(stampTiltRadians))
                * (WaxFluidSimulation.StampRadius + WaxFluidSimulation.ParticleRadius);
            float destination = pressed ? minimumStampHeight : RaisedStampHeight;
            float speed = pressed ? PressSpeeds[pressSpeedIndex] : PressSpeeds[releaseSpeedIndex];
            stampHeight = Mathf.MoveTowards(stampHeight, destination, speed * WaxFluidSimulation.StepSeconds);
            // A tilt change while pressed must not push the underside through the floor.
            stampHeight = Mathf.Max(stampHeight, minimumStampHeight);
            fluid.Step(stampHeight < RaisedStampHeight, stampHeight, stampTiltRadians, stampOffset, releasing);
            simulatedTime += WaxFluidSimulation.StepSeconds;
            if (releasing && stampHeight >= RaisedStampHeight) releasing = false;
            if (pressed && fullPressAt < 0f && stampHeight <= minimumStampHeight) fullPressAt = simulatedTime;
            if (pressed && captureAtFullPress && stampHeight <= minimumStampHeight)
            {
                // Log the preceding running frames, then freeze the exact endpoint, before another step.
                DumpMeasurement("press-complete; preceding running frames");
                captureAtFullPress = false;
                paused = true;
                showHead = false;
                ResetMeasurements();
            }
        }

        private void HandleKeyboard()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (!meltingMode && keyboard.spaceKey.wasPressedThisFrame)
            {
                TogglePress();
            }
            if (keyboard.rKey.wasPressedThisFrame)
            {
                ResetTrial();
            }
            if (keyboard.pKey.wasPressedThisFrame)
            {
                TogglePause();
            }
            if (keyboard.vKey.wasPressedThisFrame)
            {
                ToggleCamera();
            }
            if (keyboard.xKey.wasPressedThisFrame)
            {
                ToggleCloseView();
            }
            if (!meltingMode && keyboard.hKey.wasPressedThisFrame)
            {
                ToggleHead();
            }
            if (keyboard.fKey.wasPressedThisFrame)
            {
                ToggleDisplayMode();
            }
            // 近接確認では画面にある確認用ボタンと同じ操作だけを受け付ける。
            if (closeView)
            {
                return;
            }
            if (!meltingMode && keyboard.digit1Key.wasPressedThisFrame)
            {
                SelectAmount(false);
            }
            if (!meltingMode && keyboard.digit2Key.wasPressedThisFrame)
            {
                SelectAmount(true);
            }
            if (!meltingMode && keyboard.qKey.wasPressedThisFrame)
            {
                AdjustStampTilt(-StampTiltStepDegrees);
            }
            if (!meltingMode && keyboard.eKey.wasPressedThisFrame)
            {
                AdjustStampTilt(StampTiltStepDegrees);
            }
            if (!meltingMode && keyboard.aKey.wasPressedThisFrame)
            {
                AdjustStampOffset(-StampOffsetStep);
            }
            if (!meltingMode && keyboard.dKey.wasPressedThisFrame)
            {
                AdjustStampOffset(StampOffsetStep);
            }
            if (!meltingMode && keyboard.sKey.wasPressedThisFrame)
            {
                CyclePressSpeed();
            }
            if (!meltingMode && keyboard.gKey.wasPressedThisFrame)
            {
                CycleGrooveWidth();
            }
            if (!meltingMode && keyboard.bKey.wasPressedThisFrame)
            {
                CycleGap();
            }
            if (meltingMode)
            {
                if (keyboard.cKey.wasPressedThisFrame)
                {
                    ToggleStirring();
                }
                if (keyboard.sKey.wasPressedThisFrame)
                {
                    CycleStirringSpeed();
                }
                if (keyboard.qKey.wasPressedThisFrame)
                {
                    AdjustSpoon(-SpoonTiltStepDegrees, 0f);
                }
                if (keyboard.eKey.wasPressedThisFrame)
                {
                    AdjustSpoon(SpoonTiltStepDegrees, 0f);
                }
                if (keyboard.zKey.wasPressedThisFrame)
                {
                    AdjustSpoon(-spoonTiltDegrees, 0f);
                }
                if (keyboard.aKey.wasPressedThisFrame)
                {
                    AdjustSpoon(0f, -PourOffsetStep);
                }
                if (keyboard.dKey.wasPressedThisFrame)
                {
                    AdjustSpoon(0f, PourOffsetStep);
                }
            }
            if (keyboard.mKey.wasPressedThisFrame)
            {
                DumpMeasurement("manual");
                ResetMeasurements();
            }
        }

        private void TogglePress()
        {
            if (pressed)
            {
                // 操作時に1回だけ同期し、約0.2秒前の表示値ではなく離型開始直前の状態を記録する。
                fluid.ReadThermalSummary();
                string wait = fullPressAt >= 0f ? $"押し切り後 {simulatedTime - fullPressAt:F3}秒" : "押し途中";
                lastReleaseRecord = $"{wait}／押し始めから {simulatedTime - pressBeganAt:F3}秒\n"
                    + $"固化 {fluid.SolidFraction:P1}／平均 {fluid.Temperature:F1}℃／{ReleaseReadiness}\n"
                    + $"{HeadReleaseSettings}";
                Debug.Log($"[05-3 離型開始の記録]\n{lastReleaseRecord}", this);
                pressed = false;
                releasing = true;
                captureAtFullPress = false;
            }
            else
            {
                fluid.ReadThermalSummary();
                pressInitialTemperature = fluid.Temperature;
                pressBeganAt = simulatedTime;
                fullPressAt = -1f;
                pressed = true;
                releasing = false;
                captureAtFullPress = true;
            }
            paused = false;
            accumulator = 0f;
            showHead = true;
            ResetMeasurements();
        }

        private string ReleaseReadiness => fluid.CanReleaseHead ? "離型の目安：形と色を保持" : "離型の目安：液体が残り、崩れる可能性あり";

        private string HeadReleaseSettings => $"{(fluid.Kind == WaxKind.Runny ? "サラサラな蝋" : "粘り強い蝋")}／"
            + $"{(fluid.BaseKind == WaxBaseKind.Marble ? "大理石" : "シリコンマット")}／{fluid.Count * WaxBeadMelting.GramsPerParticle:F3}g／"
            + $"押す {PressSpeeds[pressSpeedIndex]:F0}・上げる {PressSpeeds[releaseSpeedIndex]:F0}mm/s／押し始め {pressInitialTemperature:F1}℃／"
            + $"溝幅 {fluid.GrooveWidth:F1}・隙間 {LoweredStampHeights[gapIndex]:F1}・位置 {stampOffset:F0}mm／傾き {stampTiltDegrees:F0}度／"
            + $"温め直し {(fluid.ReheatSide == 0 ? "切" : fluid.ReheatSide < 0 ? "左" : "右")}";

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

        private void DrawHeadReleaseStatus(GUIStyle wrappedLabelStyle, bool compact = false)
        {
            GUILayout.Label("05-3 ヘッドを外す（仮）");
            GUILayout.Label(pressBeganAt < 0f ? "まだ押していません。"
                : pressed ? $"押し始めから {simulatedTime - pressBeganAt:F2}秒／"
                    + (fullPressAt < 0f ? "押し途中" : $"押し切り後の待ち時間 {simulatedTime - fullPressAt:F2}秒")
                : releasing ? "ヘッドを上げています。" : "ヘッドを上げ終わりました。", wrappedLabelStyle);
            GUILayout.Label(ReleaseReadiness, wrappedLabelStyle);
            if (!compact)
            {
                GUILayout.Label("目安は全粒子の固化。操作は制限しません。秒数は一時停止を除く計算時間です。", wrappedLabelStyle);
                GUILayout.Label("液体は下面付近から最大2mm引きずられ、離れた後に流れます。固化粒子は位置と色を保持します（仮）。", wrappedLabelStyle);
                GUILayout.Label("直近の離型開始記録（リセット後も保持）：", wrappedLabelStyle);
                GUILayout.Label(lastReleaseRecord ?? "まだ記録がありません。", wrappedLabelStyle);
                GUILayout.Label("設定を選んでリセット→押す→待つ→上げる。記録はコンソールにも残ります。", wrappedLabelStyle);
            }
        }

        private void TogglePause()
        {
            paused = !paused;
            ResetMeasurements();
        }

        private void ToggleHead()
        {
            showHead = !showHead;
            ResetMeasurements();
        }

        private void CycleGrooveWidth()
        {
            grooveWidthIndex = (grooveWidthIndex + 1) % GrooveWidths.Length;
            fluid.SetGrooveWidth(GrooveWidths[grooveWidthIndex]);
            UpdateGrooveGuide();
            ResetTrial();
        }

        private void CycleGap()
        {
            gapIndex = (gapIndex + 1) % LoweredStampHeights.Length;
            ResetTrial();
        }

        private void ToggleDisplayMode()
        {
            if (surfaceRenderer.Error != null)
            {
                Debug.LogWarning(surfaceRenderer.Error, this);
                return;
            }
            surfaceMode = !surfaceMode;
            ResetMeasurements();
        }

        private void AdjustStampTilt(float changeDegrees)
        {
            stampTiltDegrees = Mathf.Clamp(stampTiltDegrees + changeDegrees, -MaxStampTiltDegrees, MaxStampTiltDegrees);
            ResetMeasurements();
        }

        private void CyclePressSpeed()
        {
            pressSpeedIndex = (pressSpeedIndex + 1) % PressSpeeds.Length;
            ResetMeasurements();
        }

        private void AdjustStampOffset(float change)
        {
            stampOffset = Mathf.Clamp(stampOffset + change, -MaxStampOffset, MaxStampOffset);
            if (closeView) PositionCamera();
            ResetMeasurements();
        }

        private void SelectAmount(bool useLowAmount)
        {
            lowAmount = useLowAmount;
            ResetTrial(true);
        }

        private void SelectTrialMode(bool useMelting)
        {
            if (meltingMode == useMelting)
            {
                return;
            }
            if (meltingMode)
            {
                fluid.CapturePouredWax();
            }
            meltingMode = useMelting;
            ResetTrial();
        }

        private void ToggleStirring()
        {
            stirring = !stirring;
            ResetMeasurements();
        }

        private void CycleStirringSpeed()
        {
            stirringSpeedIndex = (stirringSpeedIndex + 1) % StirringSpeeds.Length;
            ResetMeasurements();
        }

        private void AdjustSpoon(float tiltChange, float offsetChange)
        {
            spoonTiltDegrees = Mathf.Clamp(spoonTiltDegrees + tiltChange, 0f, MaxSpoonTiltDegrees);
            pourOffset = Mathf.Clamp(pourOffset + offsetChange, -MaxPourOffset, MaxPourOffset);
            fluid.SetSpoonPose(spoonTiltDegrees, pourOffset);
            UpdateTrialPresentation();
            ResetMeasurements();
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

        private void StartReheating(int side)
        {
            fluid.SetReheating(side);
            paused = false;
            accumulator = 0f;
            ResetMeasurements();
        }

        private void SelectWaxKind(WaxKind kind)
        {
            fluid.SetWaxKind(kind);
            ResetMeasurements();
        }

        private void SelectBaseKind(WaxBaseKind kind)
        {
            fluid.SetBaseKind(kind);
            ResetMeasurements();
        }

        private void DrawThermalStatus(GUIStyle wrappedLabelStyle)
        {
            GUILayout.Label("05-1 温度と粘度／05-2 固まり方（仮）", statusStyle);
            if (meltingMode)
                GUILayout.Label($"スプーン {beadMelting.SpoonTemperature:F1}℃／ビーズ {beadMelting.Temperature:F1}℃");
            GUILayout.Label(fluid.Count > 0
                ? $"蝋の平均温度 {fluid.Temperature:F1}℃／平均粘度 {fluid.AverageViscosity:F3}"
                : "蝋の温度・粘度：まだ粒子がありません。");
            GUILayout.Label($"固化 {fluid.SolidCount:N0}／{fluid.Count:N0} 粒子（{fluid.SolidFraction:P1}）");
            GUILayout.Label($"固化 {WaxThermalModel.SolidificationTemperature:F0}℃以下／再流動 {WaxThermalModel.RemeltingTemperature:F0}℃以上（仮）");
            GUILayout.Label($"片面温め直し：{(fluid.ReheatSide == 0 ? "切" : fluid.ReheatSide < 0 ? "左半分" : "右半分")}／熱源 {WaxThermalModel.ReheatTemperature:F0}℃（仮）");
            GUILayout.Label("固化部は押しても固定。スプーン内では形を保ってスプーンに追従します。", wrappedLabelStyle);
            GUILayout.Label("ヘッドは位置指定の試験です。固化部の反力・破断は扱わず、重なる場合があります。", wrappedLabelStyle);
            GUILayout.Label("粘度係数は大きいほど流れにくい（無次元）。", wrappedLabelStyle);
            if (fluid.ThermalPouredCount > 0)
            {
                string readiness = fluid.PouredTemperature > WaxThermalModel.StampReadyMaximum ? "まだ熱い"
                    : fluid.PouredTemperature >= WaxThermalModel.StampReadyMinimum ? "押し頃" : "冷却中（固化割合も確認）";
                GUILayout.Label($"注いだ蝋の平均 {fluid.PouredTemperature:F1}℃：{readiness}");
            }
            GUILayout.Label($"押印目安 {WaxThermalModel.StampReadyMaximum:F0}～{WaxThermalModel.StampReadyMinimum:F0}℃。経過秒数で冷却を比較できます。目安による操作制限はありません。", wrappedLabelStyle);
            GUILayout.Label($"室温・土台・ヘッド {WaxThermalModel.AmbientTemperature:F0}℃。温度は約0.2秒ごとに計測。", wrappedLabelStyle);
        }

        private void DrawMeltingMass(GUIStyle wrappedLabelStyle)
        {
            decimal liquid = fluid.Count * WaxBeadMelting.GramsPerParticle;
            decimal poured = fluid.PouredCount * WaxBeadMelting.GramsPerParticle;
            decimal solid = beadMelting.SolidGrams;
            decimal total = solid + liquid;
            decimal difference = total - beadMelting.InputGrams;
            GUILayout.Label("蝋の流体試作 03-2 質量確認", statusStyle);
            GUILayout.Label($"投入量：{beadMelting.InputGrams:F3} g");
            GUILayout.Label($"未融解のビーズ：{solid:F3} g");
            GUILayout.Label($"スプーンに残った量（固化蝋も含む）：{liquid - poured:F3} g");
            GUILayout.Label($"注いだ量（落下中を含む）：{poured:F3} g");
            GUILayout.Label($"粒子化した蝋：{liquid:F3} g（うち再固化 {fluid.SolidCount * WaxBeadMelting.GramsPerParticle:F3} g）");
            GUILayout.Label($"合計：{total:F3} g（{(difference == 0m ? "投入量と一致" : "投入量と不一致")}）");
            GUILayout.Label($"投入量との差：{difference:F3} g");
            GUILayout.Label($"ビーズ温度（仮）：{beadMelting.Temperature:F1}℃／融点（仮）{WaxBeadMelting.MeltingTemperature:F0}℃");
            GUILayout.Label($"加熱：{(beadMelting.Heating ? "入" : "切")}／{(paused ? "一時停止中" : "進行中")}");
            GUILayout.Label($"1ビーズ＝{WaxBeadMelting.ParticlesPerBead}液体粒子／1粒子＝{WaxBeadMelting.GramsPerParticle:F3}g", wrappedLabelStyle);
            GUILayout.Label("未融解ビーズ＋スプーン残量＋注いだ量＝投入量。固まっても同じ粒子で量を保持。内訳は約0.2秒ごとに計測。", wrappedLabelStyle);
        }

        private void DrawColorTotals(GUIStyle wrappedLabelStyle)
        {
            long expectedRed = meltingMode
                ? (beadMelting.HasBatch ? WaxParticleColor.BatchRedUnits : 0L)
                : fluid.ExpectedRedUnits;
            long totalUnits = (long)(meltingMode
                ? (beadMelting.HasBatch ? WaxBeadMelting.MaximumParticles : 0)
                : fluid.Count) * WaxParticleColor.Units;
            decimal red = WaxParticleColor.Grams(expectedRed);
            decimal gold = WaxParticleColor.Grams(totalUnits - expectedRed);
            decimal error = WaxParticleColor.Grams(fluid.ColorErrorUnits);
            // Include the un-emitted solid color in melting mode. A readback is compared with
            // its own input snapshot, so newly emitted particles cannot produce a false error.
            GUILayout.Label("04-1 色の総量（固形分＋液体分）", statusStyle);
            GUILayout.Label($"赤：{red + error:F6} g（基準 {red:F6} g）");
            GUILayout.Label($"金：{gold - error:F6} g（基準 {gold:F6} g）");
            GUILayout.Label($"基準との差：赤 {error:F6}／金 {-error:F6} g");
            GUILayout.Label($"許容差 ±{WaxParticleColor.ToleranceGrams:F6} g：{(Math.Abs(error) <= WaxParticleColor.ToleranceGrams ? "範囲内" : "範囲外")}");
            GUILayout.Label("色は約0.2秒ごとに計測。液体分はスプーン内と注いだ分の両方を含みます。", wrappedLabelStyle);
        }

        private void ResetTrial(bool usePresetAmount = false)
        {
            // Preserve stamp tilt, offset and press speed so the same initial state can be replayed.
            beadMelting.Reset();
            stirring = false;
            stirringSpeedIndex = 0;
            spoonTiltDegrees = 0f;
            pourOffset = 0f;
            if (meltingMode)
            {
                fluid.ResetMelting();
            }
            else
            {
                fluid.Reset(lowAmount, usePresetAmount);
            }
            meltingStage.ResetTools();
            accumulator = 0f;
            simulatedTime = 0f;
            stampHeight = RaisedStampHeight;
            pressed = false;
            releasing = false;
            pressBeganAt = -1f;
            fullPressAt = -1f;
            paused = false;
            showHead = true;
            captureAtFullPress = false;
            PositionCamera();
            UpdateTrialPresentation();
            ResetMeasurements();
        }

        private void CreateStage()
        {
            var cameraObject = new GameObject("Wax Camera", typeof(Camera));
            cameraObject.transform.SetParent(transform);
            demoCamera = cameraObject.GetComponent<Camera>();
            demoCamera.orthographic = true;
            demoCamera.orthographicSize = 32f;
            demoCamera.nearClipPlane = 0.1f;
            demoCamera.farClipPlane = 200f;
            demoCamera.clearFlags = CameraClearFlags.SolidColor;
            demoCamera.backgroundColor = new Color(0.065f, 0.081f, 0.105f);
            PositionCamera();

            var lightObject = new GameObject("Wax Key Light", typeof(Light));
            lightObject.transform.SetParent(transform);
            lightObject.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
            Light key = lightObject.GetComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.35f;

            trayMaterial = MakeLitMaterial(new Color(0.19f, 0.27f, 0.33f), 0.24f, 0.05f);
            stampMaterial = MakeLitMaterial(new Color(0.81f, 0.54f, 0.22f), 0.53f, 0.4f);
            GameObject tray = CreateProp("Wax Tray", PrimitiveType.Cube, trayMaterial);
            tray.transform.localPosition = new Vector3(0f, -1f, 0f);
            tray.transform.localScale = new Vector3(62f, 2f, 62f);

            stamp = CreateProp("Grooved Stamp (25 mm; top guide)", PrimitiveType.Cylinder, stampMaterial);
            stamp.transform.localPosition = Vector3.up * (stampHeight + StampThickness * 0.5f);
            stamp.transform.localScale = new Vector3(2f * WaxFluidSimulation.StampRadius, StampThickness * 0.5f, 2f * WaxFluidSimulation.StampRadius);

            // Mark the groove on top so it is visible from both cameras; collision uses the recessed underside.
            grooveGuide = CreateProp("Groove position (z axis)", PrimitiveType.Cube, trayMaterial).transform;
            grooveGuide.localPosition = Vector3.up * (stampHeight + StampThickness + 0.03f);
            grooveGuide.SetParent(stamp.transform, true);
            UpdateGrooveGuide();
        }

        private void UpdateGrooveGuide()
        {
            float halfWidth = fluid.GrooveWidth * 0.5f;
            float guideLength = 2f * Mathf.Sqrt(WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius - halfWidth * halfWidth);
            Vector3 parentScale = stamp.transform.localScale;
            grooveGuide.localScale = new Vector3(fluid.GrooveWidth / parentScale.x, 0.06f / parentScale.y, guideLength / parentScale.z);
        }

        private Material MakeLitMaterial(Color color, float smoothness, float metallic)
        {
            var material = new Material(litShader);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Metallic", metallic);
            return material;
        }

        private GameObject CreateProp(string objectName, PrimitiveType primitive, Material material)
        {
            GameObject prop = GameObject.CreatePrimitive(primitive);
            prop.name = objectName;
            prop.transform.SetParent(transform);
            prop.GetComponent<Collider>().enabled = false;
            prop.GetComponent<MeshRenderer>().sharedMaterial = material;
            return prop;
        }

        private void ToggleCamera()
        {
            topView = !topView;
            PositionCamera();
            ResetMeasurements();
        }

        private void PositionCamera()
        {
            demoCamera.orthographicSize = closeView ? CloseViewSize : 32f;
            Vector3 focus = closeView ? new Vector3(meltingMode ? pourOffset : stampOffset, 0f, 0f) : Vector3.zero;
            Transform view = demoCamera.transform;
            if (topView)
            {
                view.SetPositionAndRotation(focus + new Vector3(0f, 100f, 0f), Quaternion.Euler(90f, 0f, 0f));
            }
            else
            {
                view.position = focus + new Vector3(58f, 52f, -72f);
                view.LookAt(focus + new Vector3(0f, 5f, 0f));
            }
        }

        private void ToggleCloseView()
        {
            closeView = !closeView;
            PositionCamera();
            ResetMeasurements();
        }

        private void CreateParticleGeometry()
        {
            GameObject source = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            source.SetActive(false);
            Mesh sphere = source.GetComponent<MeshFilter>().sharedMesh;
            Destroy(source);
            Vector3[] vertices = sphere.vertices;
            int[] indices = sphere.GetIndices(0);
            indexCount = indices.Length;
            sphereVertices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, vertices.Length, sizeof(float) * 3);
            sphereVertices.SetData(vertices);
            sphereIndices = new GraphicsBuffer(GraphicsBuffer.Target.Index, indexCount, sizeof(int));
            sphereIndices.SetData(indices);

            waxMaterial = new Material(particleShader) { enableInstancing = true };
            particleProperties = new MaterialPropertyBlock();
            particleProperties.SetBuffer("_WaxPositions", fluid.Positions);
            particleProperties.SetBuffer("_WaxRedUnits", fluid.RedUnits);
            particleProperties.SetColor("_WaxRed", WaxParticleColor.Red);
            particleProperties.SetColor("_WaxGold", WaxParticleColor.Gold);
            particleProperties.SetFloat("_WaxColorUnitInverse", 1f / WaxParticleColor.Units);
            particleProperties.SetBuffer("_SphereVertices", sphereVertices);
            particleProperties.SetFloat("_VisualRadius", VisualRadius);
        }

        private void DrawParticles()
        {
            if (fluid.Count == 0)
            {
                return;
            }
            var parameters = new RenderParams(waxMaterial)
            {
                camera = demoCamera,
                worldBounds = new Bounds(new Vector3(0f, 21f, 0f), new Vector3(64f, 44f, 64f)),
                matProps = particleProperties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderPrimitivesIndexed(parameters, MeshTopology.Triangles, sphereIndices, indexCount, 0, fluid.Count);
        }

        private void ReleaseResources()
        {
            meltingStage?.Dispose();
            meltingStage = null;
            surfaceRenderer?.Dispose();
            surfaceRenderer = null;
            fluid?.Dispose();
            fluid = null;
            sphereVertices?.Dispose();
            sphereVertices = null;
            sphereIndices?.Dispose();
            sphereIndices = null;
            Destroy(waxMaterial);
            Destroy(trayMaterial);
            Destroy(stampMaterial);
        }

        private float RenderScale => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline
            ? pipeline.renderScale : 1f;

        // The solver's tilted plane over the fixed world-XZ footprint, rather than the visual cylinder.
        private float CurrentHeadPlaneMinimumGap => stampHeight - Mathf.Abs(Mathf.Tan(stampTiltDegrees * Mathf.Deg2Rad))
            * WaxFluidSimulation.StampRadius;

        private void ResetMeasurements()
        {
            frameWindow.Clear();
            measuredResolution = demoCamera != null ? new Vector2Int(demoCamera.pixelWidth, demoCamera.pixelHeight) : Vector2Int.zero;
            measuredRenderScale = RenderScale;
            measuredVSync = QualitySettings.vSyncCount;
            measuredFrameCap = Application.targetFrameRate;
        }

        private void CheckMeasurementConditions()
        {
            if (measuredResolution.x != demoCamera.pixelWidth || measuredResolution.y != demoCamera.pixelHeight
                || measuredRenderScale != RenderScale || measuredVSync != QualitySettings.vSyncCount
                || measuredFrameCap != Application.targetFrameRate)
            {
                ResetMeasurements();
            }
        }

        private void DumpMeasurement(string reason)
        {
            if (meltingMode)
            {
                int pouredCount = fluid.ReadPouredCount();
                decimal liquid = fluid.Count * WaxBeadMelting.GramsPerParticle;
                decimal poured = pouredCount * WaxBeadMelting.GramsPerParticle;
                Debug.Log($"[WaxFluid 03-2] {reason}\n"
                    + FormattableString.Invariant($"投入量={beadMelting.InputGrams:F3}g 固形分={beadMelting.SolidGrams:F3}g 液体分={liquid:F3}g 合計={beadMelting.SolidGrams + liquid:F3}g 差={beadMelting.SolidGrams + liquid - beadMelting.InputGrams:F3}g\n")
                    + FormattableString.Invariant($"スプーン内液体={liquid - poured:F3}g 注いだ量={poured:F3}g スプーン傾き（仮）={spoonTiltDegrees:F0}度 注ぐ位置ずらし（仮）={pourOffset:F0}mm 混ぜる={stirring} 速さ（仮）={StirringSpeeds[stirringSpeedIndex]:F1}rad/s\n")
                    + FormattableString.Invariant($"有効粒子={fluid.Count}/{fluid.Capacity} 温度（仮）={beadMelting.Temperature:F1}℃ 加熱={beadMelting.Heating} 一時停止={paused} 経過={simulatedTime:F3}秒"), this);
                return;
            }
            var timing = frameWindow.Summarize();
            float lowEdgeGap = stampHeight - Mathf.Abs(Mathf.Tan(stampTiltDegrees * Mathf.Deg2Rad))
                * (WaxFluidSimulation.StampRadius + WaxFluidSimulation.ParticleRadius);
            string statistics = frameWindow.Count > 0
                ? FormattableString.Invariant($"median_ms={timing.median:F3} p95_ms={timing.p95:F3} average_fps={timing.averageFps:F2} over_16.667ms={timing.overBudget} budget_minus_p95_ms={WaxFluidFrameWindow.BudgetMs - timing.p95:F3}")
                : "median_ms=n/a p95_ms=n/a average_fps=n/a over_16.667ms=n/a budget_minus_p95_ms=n/a";
            Debug.Log(FormattableString.Invariant($"[WaxFluid 02-3] {reason}\n")
                + $"frame_interval_samples={frameWindow.Count}/{WaxFluidFrameWindow.Capacity} {statistics}\n"
                + FormattableString.Invariant($"particles={fluid.Count} amount={(fluid.HasPouredInitialState ? "poured" : lowAmount ? "low" : "sufficient")} spacing_mm={WaxFluidSimulation.Spacing:F2} collision_radius_mm={WaxFluidSimulation.ParticleRadius:F2} visual_radius_mm={VisualRadius:F2} iterations={WaxFluidSimulation.Iterations} step_ms={WaxFluidSimulation.StepSeconds * 1000f:F3}\n")
                + FormattableString.Invariant($"groove_width_mm={fluid.GrooveWidth:F1} groove_depth_mm={WaxFluidSimulation.GrooveDepth:F1} selected_min_gap_mm={LoweredStampHeights[gapIndex]:F1} current_center_gap_mm={stampHeight:F3} current_head_plane_min_gap_mm={CurrentHeadPlaneMinimumGap:F3} current_collision_low_edge_gap_mm={lowEdgeGap:F3} (geometry provisional)\n")
                + FormattableString.Invariant($"mode={(surfaceMode ? "surface" : "spheres")} view={(topView ? "top" : "angled")} close_view={closeView} paused={paused} head_visible={showHead} pressed={pressed} tilt_deg={stampTiltDegrees:F0} stamp_offset_mm={stampOffset:F0} speed_mm_s={PressSpeeds[pressSpeedIndex]:F0} simulated_s={simulatedTime:F3}\n")
                + FormattableString.Invariant($"screen={Screen.width}x{Screen.height} camera={demoCamera.pixelWidth}x{demoCamera.pixelHeight} render_scale={RenderScale:F3} render_target_estimate={Mathf.RoundToInt(demoCamera.scaledPixelWidth * RenderScale)}x{Mathf.RoundToInt(demoCamera.scaledPixelHeight * RenderScale)} vSync={QualitySettings.vSyncCount} target_fps={Application.targetFrameRate} editor={Application.isEditor}\n")
                + $"Unity={Application.unityVersion} CPU={SystemInfo.processorType} GPU={SystemInfo.graphicsDeviceName} API={SystemInfo.graphicsDeviceType}\n"
                + "Timing = main-thread wall frame intervals, includes GPU/vSync waits; budget remainder is an estimate. Use PC Profiler for CPU/GPU work times. Solver decision pending human PC review.", this);
        }
    }
}
