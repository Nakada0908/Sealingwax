using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sealingwax.Prototype
{
    // Overall/close-view panel layout; controls and measurements are drawn by their partial files.
    public sealed partial class WaxFluidDemo
    {
        private enum ControlTab
        {
            Work, Wax, View,
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            Debug,
#endif
#if UNITY_EDITOR
            Tests,
#endif
            Tools
        }

        private static readonly GUIContent[] StampTabs = CreateControlTabs("押す・離す");
        private static readonly GUIContent[] MeltingTabs = CreateControlTabs("溶かす・注ぐ");

        private static GUIContent[] CreateControlTabs(string workLabel) =>
            new GUIContent[]
            {
                new(workLabel), new("蝋と温度"), new("表示"),
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                new("デバッグ"),
#endif
#if UNITY_EDITOR
                new("検証"),
#endif
                new("道具・装飾")
            };
        private static readonly GUIContent[] RaymarchDebugModeLabels =
            { new("通常色"), new("無照明マスク"), new("実ヒット深度"), new("形状法線"), new("照明法線") };
        private ControlTab controlTab;
        private bool showingMeltingTabs;
        private readonly WaxHeadPreviewCache headPreviews = new();
        private List<(WaxHeadDefinition head, GUIContent content, bool isEquipped, bool isOwned)> listedHeads;
        private Vector2 headListScroll;
        private string headSearchInput = "";
        private WaxHeadListSort headListSort = WaxHeadListSort.Default;
        private string headSizeFilterId;
        private string headShapeFilterId;
        private bool furnaceListOpen;
        private Vector2 furnaceListScroll;
        private readonly WaxModelThumbnailCache modelThumbnails = new();
        private readonly List<WaxFurnaceGridItem> listedFurnaces = new();
        private readonly Dictionary<string, GUIContent> furnaceCellContentCache = new();
        private readonly PanelText<long> furnaceListBalance = new();
        private readonly PanelText<int> furnaceListCountText = new();
        private GUIStyle headCellStyle;
        private GUIStyle iconGridCellLabelStyle;
        private const float HeadCellHeight = 176f;
        private static readonly GUILayoutOption[] HeadCellOptions = { GUILayout.Width(116f), GUILayout.Height(HeadCellHeight) };
        private static readonly GUILayoutOption[] FurnaceCellOptions =
            { GUILayout.Width(WaxIconGrid.FurnaceCellWidth), GUILayout.Height(WaxIconGrid.FurnaceCellHeight) };
        private static readonly GUILayoutOption[] HeaderSmallButtonOptions = { GUILayout.Width(64f), GUILayout.Height(24f) };
        private static readonly GUILayoutOption[] WorkFlowStepExpandOptions = { GUILayout.ExpandWidth(true) };
        private static readonly GUILayoutOption[] HeadSearchInputOptions = { GUILayout.Width(170f), GUILayout.Height(22f) };
        private static readonly GUILayoutOption[] HeadFilterButtonOptions = { GUILayout.Height(22f) };
        private static readonly GUILayoutOption[] HeadClearButtonOptions = { GUILayout.Width(26f), GUILayout.Height(22f) };
        private readonly Dictionary<string, string> headFilterSelectedLabels = new();
        private readonly PanelText<long> headListBalance = new();
        private readonly PanelText<(int shown, int total)> headListCountText = new();

        private readonly PanelText<(int count, int offcuts, decimal particleGrams)> doublePressMassText = new();
        private readonly PanelText<(int count, string amount, decimal particleGrams)> stampMassText = new();
        private readonly PanelText<int> particleCountRangeText = new();
        private string particleCountInput;
        private string particleCountNotice;
        private readonly PanelText<double> stampElapsedText = new();
        private readonly PanelText<float> stampTiltText = new();
        private readonly PanelText<float> stampOffsetText = new();
        private readonly PanelText<float> pressSpeedText = new();
        private readonly PanelText<float> grooveWidthText = new();
        private readonly PanelText<(int mode, string displayName, float depth)> stampPatternDepthText = new();
        private readonly PanelText<float> gapSettingText = new();
        private readonly PanelText<(float center, float edge)> gapText = new();
        private readonly PanelText<(float temperature, float solid, float viscosity)> closeTemperatureText = new();
        private readonly PanelText<float> debugWaxTemperatureText = new();
        private float debugWaxTemperature = WaxThermalModel.DefaultTemperatureLimit;
        private readonly PanelText<float> raymarchColorSmoothingText = new();
        private readonly PanelText<float> raymarchColorCutoffText = new();
        private readonly PanelText<float> debugLightAzimuthText = new();
        private readonly PanelText<float> debugLightElevationText = new();
        private string particleSpacingText;
        private string ParticleSpacingText => particleSpacingText ??=
            $"粒子間隔 {fluid.ParticleSpacing:F2}mm | 衝突半径 {fluid.CollisionRadius:F2}mm"
            + (fluid.FineParticles ? "（実験用・暫定）" : "");

        // Item 128: always-on frame-rate readout at the top of the right panel,
        // for judging particle-count headroom during resolution experiments.
        private float fpsSmoothed;
        private float frameMsSmoothed;
        private readonly PanelText<(double fps, double ms, int count)> fpsText = new();
        private string FpsText => fpsSmoothed > 0f
            ? fpsText.Get((Math.Round(fpsSmoothed, 0), Math.Round(frameMsSmoothed, 1), fluid.ActiveCount),
                static v => $"FPS {v.fps:F0}（{v.ms:F1}ms）粒子 {v.count}")
            : "FPS --";

        private void UpdateFpsReadout()
        {
            if (Event.current.type != EventType.Repaint) return;
            float delta = Time.unscaledDeltaTime;
            if (delta <= 0f) return;
            if (fpsSmoothed <= 0f)
            {
                fpsSmoothed = 1f / delta;
                frameMsSmoothed = delta * 1000f;
                return;
            }
            fpsSmoothed = Mathf.Lerp(fpsSmoothed, 1f / delta, 0.05f);
            frameMsSmoothed = Mathf.Lerp(frameMsSmoothed, delta * 1000f, 0.05f);
        }

        private GUISkin panelSkin;
        private Texture2D panelBackground;
        private Texture2D buttonBackground;
        private Texture2D hoverBackground;
        private Texture2D pressedBackground;
        private GUIStyle wrappedLabelStyle;
        private GUIStyle summaryLabelStyle;
        private GUIStyle summaryValueStyle;
        private GUIStyle workbenchLabelStyle;
        private GUIStyle workFlowStepStyle;
        private GUIStyle workFlowCurrentStepStyle;
        private readonly GUIContent[] workFlowDoneContents = new GUIContent[WaxWorkFlow.StepCount];
        private readonly GUIContent[] workFlowCurrentContents = new GUIContent[WaxWorkFlow.StepCount];
        private readonly GUIContent[] workFlowPendingContents = new GUIContent[WaxWorkFlow.StepCount];
        private readonly GUIContent[] workFlowHintContents = new GUIContent[WaxWorkFlow.StepCount];
        private readonly GUIContent[] framedWorkFlowHintContents = new GUIContent[WaxWorkFlow.StepCount];
        private readonly GUIContent workbenchLabelContent = new();
        private readonly Dictionary<(string file, int line, int index), GUIContent> panelContent = new();
        private float scrollTop;
        private float scrollBottom;

        private static Texture2D CreatePanelBackground(float shade)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixel(0, 0, new Color(shade, shade, shade, 1f));
            texture.Apply(false, true);
            return texture;
        }

        private static void SetPanelState(GUIStyleState state, Texture2D background)
        {
            state.textColor = Color.white;
            state.background = background;
#if UNITY_EDITOR
            state.scaledBackgrounds = Array.Empty<Texture2D>();
#endif
        }

        private void SetPanelButtonStyle(GUIStyle style)
        {
            SetPanelState(style.normal, buttonBackground);
            SetPanelState(style.hover, hoverBackground);
            SetPanelState(style.active, pressedBackground);
            SetPanelState(style.focused, buttonBackground);
            SetPanelState(style.onNormal, pressedBackground);
            SetPanelState(style.onHover, pressedBackground);
            SetPanelState(style.onActive, pressedBackground);
            SetPanelState(style.onFocused, pressedBackground);
        }

        private void PreparePanelStyles()
        {
            panelSkin = Instantiate(GUI.skin);
            panelSkin.hideFlags = HideFlags.HideAndDontSave;
            panelBackground = CreatePanelBackground(0.19f);
            buttonBackground = CreatePanelBackground(0.34f);
            hoverBackground = CreatePanelBackground(0.42f);
            pressedBackground = CreatePanelBackground(0.24f);
            SetPanelState(panelSkin.label.normal, null);
            SetPanelState(panelSkin.box.normal, panelBackground);
            SetPanelButtonStyle(panelSkin.button);
            // IMGUI toolbars can use separate styles for the ends and middle of a button row.
            foreach (string name in new[] { "buttonleft", "buttonmid", "buttonright" })
            {
                GUIStyle style = panelSkin.FindStyle(name);
                if (style != null) SetPanelButtonStyle(style);
            }

            wrappedLabelStyle = new GUIStyle(panelSkin.label) { wordWrap = true };
            iconGridCellLabelStyle = new GUIStyle(panelSkin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                clipping = TextClipping.Clip,
                fontSize = 11,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            statusStyle = new GUIStyle(panelSkin.label) { fontSize = 16 };
            headCellStyle = new GUIStyle(panelSkin.button)
            {
                imagePosition = ImagePosition.ImageAbove,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                margin = new RectOffset(),
                padding = new RectOffset(4, 4, 4, 4)
            };
            summaryLabelStyle = new GUIStyle(statusStyle) { alignment = TextAnchor.MiddleCenter };
            summaryValueStyle = new GUIStyle(summaryLabelStyle) { fontSize = 28, fontStyle = FontStyle.Bold };
            workbenchLabelStyle = new GUIStyle(panelSkin.box)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(6, 6, 2, 2)
            };
            workbenchLabelStyle.normal.background = Texture2D.whiteTexture;
            workFlowStepStyle = new GUIStyle(panelSkin.box)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(2, 2, 3, 3),
                margin = new RectOffset(1, 1, 2, 2)
            };
            workFlowStepStyle.normal.background = Texture2D.whiteTexture;
            workFlowCurrentStepStyle = new GUIStyle(workFlowStepStyle)
            {
                fontStyle = FontStyle.Bold
            };
            for (int i = 0; i < WaxWorkFlow.StepCount; i++)
            {
                var step = (WaxWorkStep)i;
                string label = WaxWorkFlow.Label(step);
                workFlowDoneContents[i] = new GUIContent($"✓{label}");
                workFlowCurrentContents[i] = new GUIContent($"▶{label}");
                workFlowPendingContents[i] = new GUIContent(label);
                workFlowHintContents[i] = new GUIContent(WaxOperationGuide.FormatAtelierNextAction(step, false));
                framedWorkFlowHintContents[i] = new GUIContent(WaxOperationGuide.FormatAtelierNextAction(step, true));
            }
        }

        private Vector2 BeginPanelScroll(Vector2 scroll, float panelHeight)
        {
            scroll = GUILayout.BeginScrollView(scroll);
            // The area height is a conservative upper bound on the scroll viewport.
            scrollTop = scroll.y;
            scrollBottom = scroll.y + panelHeight;
            return scroll;
        }

        // One reusable content per call site, including a slot for each repeated section label.
        private GUIContent GetPanelContent(string text, string file, int line, int index)
        {
            var key = (file, line, index);
            if (!panelContent.TryGetValue(key, out GUIContent content))
            {
                content = new GUIContent();
                panelContent.Add(key, content);
            }
            if (!ReferenceEquals(content.text, text)) content.text = text;
            return content;
        }

        private void DrawLabel(string text, GUIStyle style = null, bool useValueWidth = false, int index = 0,
            [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            style ??= panelSkin.label;
            EventType type = Event.current.type;
            if (type == EventType.Layout)
            {
                GUIContent content = GetPanelContent(text, file, line, index);
                if (useValueWidth) GUILayoutUtility.GetRect(content, style, ValueLabelOptions);
                else GUILayoutUtility.GetRect(content, style);
                return;
            }

            // Consume the same layout entry on every event. Only visible labels need
            // their content looked up again, and only when actually painting them.
            Rect rect = GUILayoutUtility.GetRect(0f, 0f);
            if (type == EventType.Repaint && rect.yMax >= scrollTop && rect.yMin <= scrollBottom)
                GUI.Label(rect, GetPanelContent(text, file, line, index), style);
        }

        private bool DrawButton(string text, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            // GUILayout.Button still processes every event so its control IDs and mouse capture stay stable.
            return GUILayout.Button(GetPanelContent(text, file, line, 0));
        }

        private const int ValueLabelWidth = 210;
        private static readonly GUILayoutOption[] ValueLabelOptions = { GUILayout.Width(ValueLabelWidth) };
#if UNITY_EDITOR
        private static readonly GUILayoutOption[] ParticleCountInputOptions = { GUILayout.Width(85f) };
#endif

        private sealed class PanelText<T> where T : IEquatable<T>
        {
            private T value;
            private string text;

            internal string Get(T current, Func<T, string> format)
            {
                if (text == null || !(value is null ? current is null : value.Equals(current)))
                {
                    value = current;
                    text = format(current);
                }
                return text;
            }
        }

        private void OnGUI()
        {
            if (panelSkin == null) PreparePanelStyles();
            GUI.skin = panelSkin;
            bool overlayWasOpen = inventoryOpen;
            bool encyclopediaWasOpen = encyclopediaOpen;
            bool screenOverlayWasOpen = IsScreenOverlayOpen;
            if (!overlayWasOpen) listedHeads = null;
            if (!ShouldDrawProductionImGui)
            {
                activeGuiPanelCount = 0;
                if (IsEncyclopediaPreviewActive && startupError == null && fluid != null)
                {
                    DrawEncyclopediaPreviewBar();
                    return;
                }
                if (overlayWasOpen && inventoryOpen && startupError == null && fluid != null)
                {
                    DrawInventoryOverlay();
                    return;
                }
                if (screenOverlayWasOpen && !IsBlendingScreenOpen && !inventoryOpen && startupError == null && fluid != null)
                {
                    DrawScreenOverlay();
                    return;
                }
                return;
            }
            UpdateFpsReadout();
            if (IsEncyclopediaPreviewActive && startupError == null && fluid != null)
            {
                DrawEncyclopediaPreviewBar();
                return;
            }
            if (IsBlendingScreenOpen && startupError == null && fluid != null)
            {
                DrawBlendingScreen();
                return;
            }
            if (closeView && startupError == null && fluid != null)
            {
                bool previousCloseEnabled = GUI.enabled;
                if (inventoryOpen) GUI.enabled = false;
                DrawCloseViewControls();
                GUI.enabled = previousCloseEnabled;
                if (inventoryOpen) DrawInventoryOverlay();
                return;
            }
            const float margin = 16f;
            const float panelGap = 16f;
            const float controlPanelWidth = 420f;
            float controlPanelHeight = meltingMode ? 920f : 960f;
            const float measurementPanelWidth = 500f;
            float measurementPanelHeight = meltingMode ? 970f : 1120f;
            float panelScale = Mathf.Min(1f, Mathf.Min(
                Screen.width / (controlPanelWidth + measurementPanelWidth + panelGap + margin * 2f),
                Screen.height / (Mathf.Max(controlPanelHeight, measurementPanelHeight) + margin * 2f)));
            if (Event.current.type == EventType.Repaint
                && startupError == null && fluid != null && workbenchStage != null && demoCamera != null)
            {
                float leftBound = (margin + controlPanelWidth + 8f) * panelScale;
                float rightBound = Screen.width - (margin + measurementPanelWidth + 8f) * panelScale;
                if (showWorkbenchLabels) DrawWorkbenchLabels(leftBound, rightBound);
                if (!inventoryOpen && !screenOverlayWasOpen && !IsViewingFinishedTrayInRealPlay)
                {
                    if (IsFirstPersonMode) DrawFirstPersonHud(leftBound, rightBound);
                    else DrawPlayerZonePrompt(leftBound, rightBound);
                }
            }
            Matrix4x4 previousGuiMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(panelScale, panelScale, 1f)) * previousGuiMatrix;
            bool previousGuiEnabled = GUI.enabled;
            if (inventoryOpen || screenOverlayWasOpen) GUI.enabled = false;
            bool panelEnabled = GUI.enabled;

            activeGuiPanelRects[0] = new Rect(margin * panelScale, margin * panelScale,
                controlPanelWidth * panelScale, controlPanelHeight * panelScale);
            activeGuiPanelCount = 1;
            GUILayout.BeginArea(new Rect(margin, margin, controlPanelWidth, controlPanelHeight), GUI.skin.box);
            if (startupError != null)
            {
                controlsScroll = BeginPanelScroll(controlsScroll, controlPanelHeight);
                DrawLabel(startupError, wrappedLabelStyle);
                GUILayout.EndScrollView();
            }
            else if (fluid != null)
            {
                DrawControlHeader(encyclopediaWasOpen);
                controlsScroll = BeginPanelScroll(controlsScroll, controlPanelHeight);
                DrawControlTab();
                GUILayout.EndScrollView();
                DrawPlaybackControls();
            }
            GUILayout.EndArea();
            GUI.enabled = panelEnabled;

            if (startupError == null && fluid != null)
            {
                float measurementPanelX = Screen.width / panelScale - margin - measurementPanelWidth;
                activeGuiPanelRects[1] = new Rect(measurementPanelX * panelScale, margin * panelScale,
                    measurementPanelWidth * panelScale, measurementPanelHeight * panelScale);
                activeGuiPanelCount = 2;
                GUILayout.BeginArea(new Rect(measurementPanelX, margin, measurementPanelWidth, measurementPanelHeight), GUI.skin.box);
                if (encyclopediaWasOpen) DrawEncyclopediaPanel();
                else DrawMeasurementPanel(measurementPanelHeight);
                GUILayout.EndArea();
            }

            GUI.enabled = previousGuiEnabled;
            GUI.matrix = previousGuiMatrix;
            // 開いた直後のクリックでは、次のLayoutからオーバーレイを描く。
            if (overlayWasOpen && inventoryOpen && startupError == null && fluid != null)
            {
                DrawInventoryOverlay();
            }
            else if (screenOverlayWasOpen && !inventoryOpen && startupError == null && fluid != null)
            {
                DrawScreenOverlay();
            }
        }

        private void DrawMeasurementPanel(float measurementPanelHeight)
        {
            DrawLabel(FpsText, statusStyle);
            DrawMeasurementSummary();
            GUILayout.Label(SheetPlacementStatusText, statusStyle);
            if (SpoonFilmResidueDebugText is string residueDebug)
                DrawLabel(residueDebug, wrappedLabelStyle);
            measurementsScroll = BeginPanelScroll(measurementsScroll, measurementPanelHeight);
            DrawThermalStatus(wrappedLabelStyle);
            GUILayout.Space(8f);
            if (meltingMode) DrawMeltingMass(wrappedLabelStyle);
            else DrawHeadReleaseStatus(wrappedLabelStyle);
            GUILayout.Space(8f);
            DrawColorTotals(wrappedLabelStyle);
            GUILayout.Space(8f);
            DrawBubbleStatus(wrappedLabelStyle);
            if (!meltingMode)
            {
                GUILayout.Space(8f);
                DrawTrappedAirStatus(wrappedLabelStyle);
                GUILayout.Space(8f);
                DrawLabel("フレーム時間と画面設定（02-3）", statusStyle);
                DrawFrameTimingStatus();
            }
            GUILayout.Space(8f);
            DrawFrameMeasurementButton();
            DrawLabel(meltingMode
                ? "押印試験へは注いだ蝋の位置・量を引き継ぎます。R／溶かす試験への切替：空のスプーンに戻す。"
                : DoublePressActive
                    ? "二度押しは固化までヘッドを下げたまま冷却します。R：最初の押印に戻す。"
                    : "押し切った後はヘッドを下げたまま冷却が進みます。上げるボタンで離型。R：同じ設定で再実行。", wrappedLabelStyle);
            if (!meltingMode)
            {
                DrawLabel("試験・表示設定の変更で300フレーム分の計測をクリアします。", wrappedLabelStyle);
            }
            if (SurfaceDisplayError != null)
            {
                DrawLabel(SurfaceDisplayError, wrappedLabelStyle);
            }
            GUILayout.EndScrollView();
        }

        private void DrawControlHeader(bool encyclopediaWasOpen)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("操作", statusStyle);
            if (GUILayout.Toggle(encyclopediaWasOpen, "図鑑", panelSkin.button,
                HeaderSmallButtonOptions) != encyclopediaWasOpen)
                ToggleEncyclopedia();
            if (encyclopediaWasOpen) GUI.enabled = false;
            if (GUILayout.Button("炉一覧", InventoryCloseButtonOptions))
            {
                furnaceListOpen = true;
                furnaceListScroll = Vector2.zero;
                ToggleInventory();
            }
            if (GUILayout.Button("ヘッド一覧", InventoryCloseButtonOptions))
            {
                RefreshHeadList();
                headListScroll = Vector2.zero;
                ToggleInventory();
            }
            if (GUILayout.Button("調合", HeaderSmallButtonOptions))
            {
                TryEnterBlendingScreen();
            }
            GUILayout.EndHorizontal();
            if (gameObject.scene.name == "Atelier" && GUILayout.Button("ショップへ行く"))
            {
                productSave.Save(productState);
                SetFirstPersonCursorLock(false);
                SceneManager.LoadScene("Shop");
            }
            DrawWorkFlowGuide();
            GUILayout.BeginHorizontal();
            if (DrawButton(playMode.Current == WaxPlayMode.PressTrial ? "押印試験（選択中）" : WaxOperationGuide.PressTrialButtonLabel))
            {
                SelectPlayMode(WaxPlayMode.PressTrial);
            }
            if (DrawButton(playMode.Current == WaxPlayMode.MeltingTrial ? "溶かす試験（選択中）" : "溶かす試験"))
            {
                SelectPlayMode(WaxPlayMode.MeltingTrial);
            }
            if (DrawButton(IsFirstPersonMode ? "実プレイ（選択中）" : "実プレイ"))
            {
                SelectPlayMode(WaxPlayMode.FirstPersonPlay);
            }
            GUILayout.EndHorizontal();
            if (IsFirstPersonMode)
            {
                GUILayout.BeginHorizontal();
                if (DrawButton(playMode.IsSeatedFirstPerson ? "座り視点（選択中）" : "座り視点"))
                {
                    SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.Seated);
                }
                if (DrawButton(playMode.IsFreeWalkFirstPerson ? "歩行（選択中）" : "歩行"))
                {
                    SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk);
                }
                if (playMode.IsSeatedFirstPerson && DrawButton("全体を見る"))
                {
                    MoveCameraToHomeStop();
                }
                GUILayout.EndHorizontal();
            }

            GUIContent[] tabs = GetControlTabs();
            var tab = (ControlTab)GUILayout.Toolbar((int)controlTab, tabs, panelSkin.button);
            if (tab != controlTab)
            {
                controlTab = tab;
                controlsScroll = Vector2.zero;
            }
            GUILayout.Space(4f);
        }

        private GUIContent[] GetControlTabs()
        {
            // 固化試験や封蝋の再利用など、切替ボタン以外からも試験モードが変わる。
            if (showingMeltingTabs != meltingMode)
            {
                showingMeltingTabs = meltingMode;
                if (controlTab != ControlTab.Tools) controlTab = ControlTab.Work;
                controlsScroll = Vector2.zero;
            }
            return meltingMode ? MeltingTabs : StampTabs;
        }

        private void DrawWorkFlowGuide()
        {
            WaxWorkStep current = workFlow.CurrentStep;
            Color previousBackground = GUI.backgroundColor;
            Color previousContent = GUI.contentColor;

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < WaxWorkFlow.StepCount; i++)
            {
                var step = (WaxWorkStep)i;
                bool isCurrent = step == current;
                bool isDone = workFlow.IsCompleted(step);
                if (isCurrent)
                {
                    GUI.backgroundColor = new Color(0.76f, 0.50f, 0.12f, 1f);
                    GUI.contentColor = Color.white;
                    GUILayout.Box(workFlowCurrentContents[i], workFlowCurrentStepStyle, WorkFlowStepExpandOptions);
                }
                else if (isDone)
                {
                    GUI.backgroundColor = new Color(0.22f, 0.44f, 0.28f, 1f);
                    GUI.contentColor = Color.white;
                    GUILayout.Box(workFlowDoneContents[i], workFlowStepStyle, WorkFlowStepExpandOptions);
                }
                else
                {
                    GUI.backgroundColor = new Color(0.28f, 0.28f, 0.30f, 1f);
                    GUI.contentColor = new Color(0.80f, 0.80f, 0.82f, 1f);
                    GUILayout.Box(workFlowPendingContents[i], workFlowStepStyle, WorkFlowStepExpandOptions);
                }
            }
            GUI.backgroundColor = previousBackground;
            GUI.contentColor = previousContent;
            GUILayout.EndHorizontal();
            bool placed = fluid.PressFrame.HasValue;
            if (current == WaxWorkStep.Melt && IsAtelierRealPlayUiTarget)
                GUILayout.Label($"次の操作：混ぜるか、F12で実プレイ画面に戻って［{WaxOperationGuide.ProceedToPourButtonLabel}］を押す", wrappedLabelStyle);
            else
                GUILayout.Label((placed ? framedWorkFlowHintContents : workFlowHintContents)[(int)current], wrappedLabelStyle);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && (meltingMode || (!pressed && !releasing && stampHeight >= RaisedStampHeight));
            if (DrawButton(placed ? WaxOperationGuide.RemoveFrameButtonLabel : WaxOperationGuide.PlaceFrameButtonLabel))
            {
                fluid.SetPressFrame(!placed);
                workbenchStage?.UpdatePressFrame(fluid.PressFrame);
            }
            GUI.enabled = enabled;
            GUILayout.EndVertical();
        }

        private void RefreshHeadList()
        {
            var filter = new WaxHeadListFilter(headSearchInput, headSizeFilterId, headShapeFilterId, headListSort);
            var items = WaxHeadListQuery.FilterAndSort(WaxHeadCatalog.All, productState, filter);
            listedHeads = new List<(WaxHeadDefinition, GUIContent, bool, bool)>(items.Count);
            foreach (var head in items)
            {
                bool isEquipped = head.HeadId == productState.EquippedHeadId;
                bool isOwned = WaxHeadListOrder.IsOwned(head, productState);
                string sizeLabel = WaxHeadListQuery.ClassifySize(head)?.DisplayName;
                string sizeText = string.IsNullOrEmpty(sizeLabel)
                    ? $"{head.DiameterMm:0.#}mm"
                    : $"{sizeLabel} {head.DiameterMm:0.#}mm";
                string status = isEquipped ? "装備中"
                    : isOwned ? "所持"
                    : head.HasPattern ? $"鍛冶屋で依頼 {WaxBalanceConfig.ForgeHeadPriceYen:N0}円"
                    : $"未所持 {head.PriceYen:N0}円";
                var content = new GUIContent($"{head.DisplayName}\n{sizeText}\n{status}");
                listedHeads.Add((head, content, isEquipped, isOwned));
            }
        }

        private void DrawHeadList()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(headListBalance.Get(productState.MoneyYen, static yen => $"所持金 {yen:N0}円"), statusStyle);
            GUILayout.Space(8f);
            GUILayout.Label(headListCountText.Get((listedHeads.Count, WaxHeadCatalog.All.Count),
                static v => $"表示 {v.shown}/{v.total}件"), statusStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("ヘッド一覧", InventoryCloseButtonOptions)) ToggleInventory();
            GUILayout.EndHorizontal();

            bool changed = false;

            GUILayout.BeginHorizontal();
            GUILayout.Label("検索:", InventoryChipLabelOptions);
            string nextSearch = GUILayout.TextField(headSearchInput ?? "", 40, HeadSearchInputOptions);
            if (nextSearch != (headSearchInput ?? ""))
            {
                headSearchInput = nextSearch;
                changed = true;
            }
            if (!string.IsNullOrEmpty(headSearchInput) && GUILayout.Button("×", HeadClearButtonOptions))
            {
                headSearchInput = "";
                changed = true;
            }
            GUILayout.Space(8f);
            GUILayout.Label("並び:", InventoryChipLabelOptions);
            if (GUILayout.Button(headListSort == WaxHeadListSort.Default ? "● 既定順" : "既定順", HeadFilterButtonOptions)
                && headListSort != WaxHeadListSort.Default)
            {
                headListSort = WaxHeadListSort.Default;
                changed = true;
            }
            if (GUILayout.Button(headListSort == WaxHeadListSort.Name ? "● 名前順" : "名前順", HeadFilterButtonOptions)
                && headListSort != WaxHeadListSort.Name)
            {
                headListSort = WaxHeadListSort.Name;
                changed = true;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("サイズ:", InventoryChipLabelOptions);
            if (GUILayout.Button(string.IsNullOrEmpty(headSizeFilterId) ? "● すべて" : "すべて", HeadFilterButtonOptions)
                && !string.IsNullOrEmpty(headSizeFilterId))
            {
                headSizeFilterId = null;
                changed = true;
            }
            var sizeCategories = WaxHeadListQuery.SizeCategories;
            for (int i = 0; i < sizeCategories.Count; i++)
            {
                var cat = sizeCategories[i];
                bool selected = headSizeFilterId == cat.Id;
                if (GUILayout.Button(selected ? GetSelectedFilterLabel(cat.DisplayName) : cat.DisplayName, HeadFilterButtonOptions)
                    && !selected)
                {
                    headSizeFilterId = cat.Id;
                    changed = true;
                }
            }
            GUILayout.Space(8f);
            GUILayout.Label("形:", InventoryChipLabelOptions);
            if (GUILayout.Button(string.IsNullOrEmpty(headShapeFilterId) ? "● すべて" : "すべて", HeadFilterButtonOptions)
                && !string.IsNullOrEmpty(headShapeFilterId))
            {
                headShapeFilterId = null;
                changed = true;
            }
            var shapeCategories = WaxHeadListQuery.DefaultShapeCategories;
            for (int i = 0; i < shapeCategories.Count; i++)
            {
                var cat = shapeCategories[i];
                bool selected = headShapeFilterId == cat.Id;
                if (GUILayout.Button(selected ? GetSelectedFilterLabel(cat.DisplayName) : cat.DisplayName, HeadFilterButtonOptions)
                    && !selected)
                {
                    headShapeFilterId = cat.Id;
                    changed = true;
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (changed)
            {
                headListScroll = Vector2.zero;
                RefreshHeadList();
            }

            GUILayout.Space(4f);
            const int columns = 5;
            const float gap = 4f;
            const float rowHeight = HeadCellHeight + gap;
            headListScroll = GUILayout.BeginScrollView(headListScroll, InventoryScrollOptions);
            WaxHeadDefinition clicked = null;
            if (listedHeads.Count == 0)
            {
                GUILayout.Label("条件に一致するヘッドがありません。", wrappedLabelStyle);
            }
            else
            {
                int rows = (listedHeads.Count + columns - 1) / columns;
                int firstRow = Mathf.Clamp(Mathf.FloorToInt(headListScroll.y / rowHeight), 0, rows);
                int lastRow = Mathf.Clamp(Mathf.CeilToInt((headListScroll.y + InventoryHeight) / rowHeight), firstRow, rows);
                Color previousBackground = GUI.backgroundColor;
                Color previousContent = GUI.contentColor;
                // 表示範囲外の行は高さだけ確保し、柄の読み込みをスクロール時まで遅らせる。
                GUILayout.Space(firstRow * rowHeight);
                for (int row = firstRow; row < lastRow; row++)
                {
                    GUILayout.BeginHorizontal();
                    int end = Mathf.Min((row + 1) * columns, listedHeads.Count);
                    for (int index = row * columns; index < end; index++)
                    {
                        if (index > row * columns) GUILayout.Space(gap);
                        var (head, content, isEquipped, isOwned) = listedHeads[index];
                        if (content.image == null) content.image = headPreviews.Get(head);
                        if (isEquipped)
                        {
                            GUI.backgroundColor = new Color(0.76f, 0.50f, 0.12f, 1f);
                            GUI.contentColor = Color.white;
                        }
                        else if (isOwned)
                        {
                            GUI.backgroundColor = new Color(0.28f, 0.44f, 0.30f, 1f);
                            GUI.contentColor = Color.white;
                        }
                        else
                        {
                            GUI.backgroundColor = new Color(0.32f, 0.32f, 0.35f, 1f);
                            GUI.contentColor = new Color(0.84f, 0.84f, 0.88f, 1f);
                        }
                        if (GUILayout.Button(content, headCellStyle, HeadCellOptions)) clicked = head;
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Space(gap);
                }
                GUILayout.Space((rows - lastRow) * rowHeight);
                GUI.backgroundColor = previousBackground;
                GUI.contentColor = previousContent;
            }
            GUILayout.EndScrollView();
            if (clicked != null) SelectListedHead(clicked);
        }

        private string GetSelectedFilterLabel(string displayName)
        {
            if (!headFilterSelectedLabels.TryGetValue(displayName, out string label))
            {
                label = $"● {displayName}";
                headFilterSelectedLabels.Add(displayName, label);
            }
            return label;
        }

        private void SelectListedHead(WaxHeadDefinition head)
        {
            bool owned = WaxHeadListOrder.IsOwned(head, productState);
            if (!owned && (head.HasPattern || head.PriceYen > productState.MoneyYen)) return;

            long transactionId = productState.NextTransactionId++;
            bool committed = owned
                ? WaxHeadPurchase.TryEquipHead(productState, productTransactions, transactionId, head.HeadId)
                : WaxHeadPurchase.TryBuyHead(productState, productTransactions, transactionId, head.HeadId);
            if (!committed) return;

            // 押し切り時に確保した完成品のIDと、一覧で使ったIDの衝突を避ける。
            if (finishTransactionId == transactionId) finishTransactionId = productState.NextTransactionId;
            if (owned && fluid.StampMode == WaxStampMode.Product) ApplyProductStampHead();
            RefreshHeadList();
        }

        private bool DrawIconGridCell(
            GUIContent labelContent,
            Texture2D thumbnail,
            GUILayoutOption[] cellOptions,
            float thumbnailHeight)
        {
            bool clicked = GUILayout.Button(GUIContent.none, headCellStyle, cellOptions);
            Rect cellRect = GUILayoutUtility.GetLastRect();
            if (Event.current.type == EventType.Repaint && cellRect.width > 0f && cellRect.height > 0f)
            {
                const float padding = 4f;
                const float innerGap = 2f;
                float innerWidth = Mathf.Max(0f, cellRect.width - padding * 2f);
                if (thumbnail != null)
                {
                    float imageHeight = Mathf.Min(thumbnailHeight, Mathf.Max(0f, cellRect.height - padding * 3f));
                    Rect imageRect = new(cellRect.x + padding, cellRect.y + padding, innerWidth, imageHeight);
                    GUI.DrawTexture(imageRect, thumbnail, ScaleMode.ScaleToFit, alphaBlend: true);
                    float textY = imageRect.yMax + innerGap;
                    float textHeight = Mathf.Max(0f, cellRect.yMax - padding - textY);
                    Rect textRect = new(cellRect.x + padding, textY, innerWidth, textHeight);
                    GUI.Label(textRect, labelContent, iconGridCellLabelStyle);
                }
                else
                {
                    Rect textRect = new(
                        cellRect.x + padding,
                        cellRect.y + padding,
                        innerWidth,
                        Mathf.Max(0f, cellRect.height - padding * 2f));
                    GUI.Label(textRect, labelContent, iconGridCellLabelStyle);
                }
            }
            return clicked;
        }

        private GUIContent GetFurnaceCellContent(WaxFurnaceGridItem item)
        {
            string key = item.Furnace.FurnaceId;
            if (!furnaceCellContentCache.TryGetValue(key, out GUIContent content))
            {
                content = new GUIContent(item.Label);
                furnaceCellContentCache.Add(key, content);
            }
            else if (content.text != item.Label)
            {
                content.text = item.Label;
            }
            return content;
        }

        private void DrawFurnaceList()
        {
            if (Event.current.type == EventType.Layout || listedFurnaces.Count == 0)
                WaxIconGrid.FillFurnaceItems(WaxFurnaceCatalog.All, productState, listedFurnaces);

            GUILayout.BeginHorizontal();
            GUILayout.Label("炉一覧", statusStyle);
            GUILayout.Space(8f);
            GUILayout.Label(furnaceListBalance.Get(productState.MoneyYen, static yen => $"所持金 {yen:N0}円"), statusStyle);
            GUILayout.Space(8f);
            GUILayout.Label(furnaceListCountText.Get(listedFurnaces.Count, static count => $"表示 {count}件"), statusStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("閉じる (Tab)", InventoryCloseButtonOptions)) ToggleInventory();
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            const int columns = WaxIconGrid.FurnaceColumns;
            const float gap = WaxIconGrid.GridGap;
            const float rowHeight = WaxIconGrid.FurnaceCellHeight + gap;
            bool enabled = GUI.enabled;
            furnaceListScroll = GUILayout.BeginScrollView(furnaceListScroll, InventoryScrollOptions);
            WaxFurnaceDefinition clicked = null;
            if (listedFurnaces.Count == 0)
            {
                GUILayout.Label("炉がありません。", wrappedLabelStyle);
            }
            else
            {
                var (firstRow, lastRow, totalRows) = WaxIconGrid.ComputeVisibleRowRange(
                    listedFurnaces.Count, columns, furnaceListScroll.y, InventoryHeight, rowHeight);
                Color previousBackground = GUI.backgroundColor;
                Color previousContent = GUI.contentColor;
                GUILayout.Space(firstRow * rowHeight);
                for (int row = firstRow; row < lastRow; row++)
                {
                    GUILayout.BeginHorizontal();
                    int end = Mathf.Min((row + 1) * columns, listedFurnaces.Count);
                    for (int index = row * columns; index < end; index++)
                    {
                        if (index > row * columns) GUILayout.Space(gap);
                        WaxFurnaceGridItem item = listedFurnaces[index];
                        if (item.IsEquipped)
                        {
                            GUI.backgroundColor = new Color(0.76f, 0.50f, 0.12f, 1f);
                            GUI.contentColor = Color.white;
                        }
                        else if (item.IsOwned)
                        {
                            GUI.backgroundColor = new Color(0.28f, 0.44f, 0.30f, 1f);
                            GUI.contentColor = Color.white;
                        }
                        else
                        {
                            GUI.backgroundColor = new Color(0.32f, 0.32f, 0.35f, 1f);
                            GUI.contentColor = new Color(0.84f, 0.84f, 0.88f, 1f);
                        }
                        GUI.enabled = enabled && item.CanInteract;
                        Texture2D thumbnail = item.ResolveThumbnail(modelThumbnails);
                        if (DrawIconGridCell(GetFurnaceCellContent(item), thumbnail,
                            FurnaceCellOptions, WaxIconGrid.FurnaceThumbnailHeight))
                        {
                            clicked = item.Furnace;
                        }
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Space(gap);
                }
                GUILayout.Space((totalRows - lastRow) * rowHeight);
                GUI.enabled = enabled;
                GUI.backgroundColor = previousBackground;
                GUI.contentColor = previousContent;
            }
            GUILayout.EndScrollView();
            if (clicked != null) SelectListedFurnace(clicked);
        }

        private void SelectListedFurnace(WaxFurnaceDefinition entry)
        {
            bool owned = WaxFurnaceCatalog.IsOwned(productState, entry.FurnaceId);
            long id = productState.NextTransactionId++;
            bool committed = owned
                ? WaxFurnacePurchase.TryEquipFurnace(productState, productTransactions, id, entry.FurnaceId)
                : WaxFurnacePurchase.TryBuyFurnace(productState, productTransactions, id, entry.FurnaceId);
            if (!committed) return;
            if (finishTransactionId == id) finishTransactionId = productState.NextTransactionId;
            if (owned) ApplyEquippedFurnace();
        }

        private void DrawControlTab()
        {
            switch (controlTab)
            {
                case ControlTab.Work:
                    // スプーンの固化蝋を回収すると、注いだ蝋を引き継いで押印試験に移る場合がある。
                    if (spoonPeelMessage != null) DrawLabel(spoonPeelMessage, wrappedLabelStyle);
                    if (beadReturnMessage != null) DrawLabel(beadReturnMessage, wrappedLabelStyle);
                    DrawMatModelList();
                    if (meltingMode)
                    {
                        bool spoonSettingsEnabled = GUI.enabled;
                        GUI.enabled = spoonSettingsEnabled && !spoonStationMotion.IsMoving;
                        DrawSpoonControls();
                        GUI.enabled = spoonSettingsEnabled;
                        DrawMeltingControls();
                    }
                    else
                    {
                        DrawStampHeadList();
                        DrawHandleModelList();
                        GUILayout.Space(4f);
                        DrawStampAmountControls();
                        DrawStampWorkControls();
                        DrawStampSettings();
                    }
                    break;
                case ControlTab.Wax:
                    DrawThermalControls();
                    break;
                case ControlTab.View:
                    DrawViewControls();
                    break;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                case ControlTab.Debug:
                    DrawDebugCheats();
                    break;
#endif
#if UNITY_EDITOR
                case ControlTab.Tests:
                    DrawDebugTemperatureControls();
                    DrawSolidificationControls();
                    if (!meltingMode && !fluid.UsesPatternStamp) DrawTrappedAirControls(wrappedLabelStyle);
                    if (!meltingMode) DrawPowderControls();
                    break;
#endif
                case ControlTab.Tools:
                    DrawSpoonControls();
                    DrawThinSheetControls();
                    DrawEmbossHeaterControls();
                    DrawUnsoldSealControls();
                    DrawSurfaceCoatingControls();
                    break;
            }
        }

        private void DrawStampHeadList()
        {
            DrawLabel("ヘッド");
            if (DrawButton(fluid.StampMode == WaxStampMode.Product ? "雪の結晶（製品）（選択中）" : "雪の結晶（製品）"))
                SelectStampMode(WaxStampMode.Product);
            if (DrawButton(fluid.StampMode == WaxStampMode.Groove ? "直溝（選択中）" : "直溝"))
                SelectStampMode(WaxStampMode.Groove);
            if (DrawButton(fluid.StampMode == WaxStampMode.SnowflakeTest ? "雪の結晶テスト（検証用）（選択中）" : "雪の結晶テスト（検証用）"))
                SelectStampMode(WaxStampMode.SnowflakeTest);
        }

        private void DrawStampAmountControls()
        {
            if (DoublePressActive)
            {
                DrawLabel(doublePressMassText.Get((fluid.Count, fluid.OffcutCount, fluid.ParticleGrams), static v =>
                    $"封蝋の蝋 {v.count * v.particleGrams:F3}g／端材 {v.offcuts * v.particleGrams:F3}g"));
            }
            else
            {
                DrawLabel(fluid.IsTrappedAirTrial ? "蝋：開放／閉塞の同量比較用 1.5g"
                    : fluid.IsSolidificationTrial ? "蝋：片面温め直し用の単色・固化蝋 1.5g"
                    : stampMassText.Get((fluid.Count, fluid.HasPouredInitialState ? "注いだ蝋"
                        : fluid.IsPresetWax ? (freeParticleCount.HasValue ? "試験プリセット・自由入力"
                            : lowAmount ? "試験プリセット・少量" : "試験プリセット・十分")
                        : "未仕込み", fluid.ParticleGrams),
                        static v => $"蝋：{v.amount} {v.count * v.particleGrams:F3}g | {v.count:N0} 粒子"));
                DrawLabel(fluid.IsTrappedAirTrial ? "初期色：赤0.6g・金0.9g（同じ物性）"
                    : fluid.IsSolidificationTrial ? "初期色：赤のみ（この試験の投入量は赤1.5g）"
                    : fluid.HasPouredInitialState
                    ? "赤と金：注いだときの色を引き継ぎ"
                    : fluid.IsPresetWax ? "初期色：赤と金を左右に分離（同じ物性）" : "蝋を仕込んで注いでください。");
            }
#if UNITY_EDITOR
            GUILayout.BeginHorizontal();
            if (DrawButton("1 蝋：十分"))
            {
                SelectAmount(false);
            }
            if (DrawButton("2 蝋：少量"))
            {
                SelectAmount(true);
            }
            GUILayout.EndHorizontal();
            particleCountInput ??= WaxBeadMelting.BeadsPerBatch.ToString();
            GUILayout.BeginHorizontal();
            DrawLabel(particleCountRangeText.Get(BeadCapacity, static capacity => $"粒（ビーズ）の数（1〜{capacity:N0}）"));
            string input = GUILayout.TextField(particleCountInput, 20, ParticleCountInputOptions);
            if (input != particleCountInput)
            {
                particleCountInput = input;
                particleCountNotice = null;
            }
            if (DrawButton("この粒数で開始"))
            {
                if (TryReadParticleCount(particleCountInput, BeadCapacity, out int beads, out bool clamped))
                {
                    particleCountInput = beads.ToString();
                    if (!SelectBeadCount(beads))
                    {
                        particleCountNotice = "開始できません。返却先の在庫容量を確認してください。";
                    }
                    else
                    {
                        int particles = beads * ParticlesPerBeadAtResolution;
                        particleCountNotice = clamped
                            ? $"入力値を 1〜{BeadCapacity:N0} 粒に丸め、{beads:N0} 粒（{particles:N0} 粒子）で開始しました。"
                            : $"{beads:N0} 粒（{particles:N0} 粒子）で開始しました。";
                    }
                }
                else particleCountNotice = "粒の数は整数で入力してください。";
            }
            GUILayout.EndHorizontal();
            if (particleCountNotice != null) DrawLabel(particleCountNotice, wrappedLabelStyle);
            if (fluid.HasPouredInitialState)
            {
                DrawLabel("十分／少量／自由粒数を選ぶと押印試験に戻ります。");
            }
#endif
            GUILayout.Space(4f);
        }

        private static bool TryReadParticleCount(string input, int capacity, out int count, out bool clamped)
        {
            count = 0;
            clamped = false;
            input = input.Trim();
            if (input.Length == 0) return false;
            int start = input[0] == '-' || input[0] == '+' ? 1 : 0;
            if (start == input.Length) return false;
            for (int i = start; i < input.Length; i++)
            {
                int digit = input[i] - '0';
                if (digit < 0 || digit > 9) return false;
                if (count > capacity / 10 || count == capacity / 10 && digit > capacity % 10)
                {
                    count = capacity;
                    clamped = true;
                }
                else if (!clamped) count = count * 10 + digit;
            }
            if (input[0] == '-' || count == 0)
            {
                count = 1;
                clamped = true;
            }
            return true;
        }

        private void DrawStampSettings()
        {
            DrawLabel(stampElapsedText.Get(RoundDisplayTime(simulatedTime), static v => $"経過 {v:F1}秒"));
            GUILayout.Space(4f);
            DrawLabel("Q／E と A／D は長押しで調整し、離すと角度と位置を保ちます。", wrappedLabelStyle);
            GUILayout.BeginHorizontal();
            DrawLabel(stampTiltText.Get(stampTiltDegrees, static v => $"傾き {v:F2}°"), useValueWidth: true);
            bool decrease = GUILayout.RepeatButton("Q 傾き－");
            bool increase = GUILayout.RepeatButton("E 傾き＋");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawLabel(stampOffsetText.Get(stampOffset, static v => $"押す位置 {v:F2}mm（仮）"), useValueWidth: true);
            bool left = GUILayout.RepeatButton("A 左へ");
            bool right = GUILayout.RepeatButton("D 右へ");
            GUILayout.EndHorizontal();
            // ボタンを離したイベントでは動かさない。
            if (Event.current.type == EventType.Repaint)
            {
                HandleStampTilt(decrease, increase);
                HandleStampOffset(left, right);
            }
            GUILayout.BeginHorizontal();
            DrawLabel(pressSpeedText.Get(EffectivePressSpeed, static v => $"押す速さ {v:F0}mm/s"), useValueWidth: true);
            if (!IsPressParametersFixed && DrawButton("S 速さ"))
            {
                CyclePressSpeed();
            }
            GUILayout.EndHorizontal();
            bool productPattern = fluid.StampMode == WaxStampMode.Product;
            GUILayout.BeginHorizontal();
            if (!fluid.UsesPatternStamp)
            {
                DrawLabel(grooveWidthText.Get(fluid.GrooveWidth, static v => $"直溝 幅{v:F1}×深さ{WaxFluidSimulation.GrooveDepth:F1}mm"), useValueWidth: true);
                if (DrawButton("G 溝幅")) CycleGrooveWidth();
            }
            else
            {
                float depth = fluid.ActiveStampHead?.MaximumDepth ?? WaxStampTestPattern.Depth;
                string displayName = fluid.StampMode == WaxStampMode.Product ? fluid.ActiveStampHead.DisplayName : null;
                DrawLabel(stampPatternDepthText.Get(((int)fluid.StampMode, displayName, depth),
                    static v => $"{FormatStampPatternName((WaxStampMode)v.mode, v.displayName)} | 深さ {v.depth:F2}mm"), useValueWidth: true);
            }
            if (DrawButton("柄を切替")) TogglePatternStamp();
            GUILayout.EndHorizontal();
            if (productPattern)
                DrawLabel(fluid.PatternFormingOutcome switch
                {
                    WaxPatternFormingOutcome.Formed => "成形：済み",
                    WaxPatternFormingOutcome.InsufficientWax => "成形：蝋量不足",
                    WaxPatternFormingOutcome.PressNotCompleted => "成形：押し切り未到達",
                    WaxPatternFormingOutcome.Invalidated => "成形：失効",
                    WaxPatternFormingOutcome.NotApplicable => "成形：対象外",
                    _ => "成形：未押印"
                });
            GUILayout.BeginHorizontal();
            DrawLabel(gapSettingText.Get(EffectiveMinimumGap, static v => $"最小隙間設定 {v:F1}mm（仮）"), useValueWidth: true);
            if (!IsPressParametersFixed && DrawButton("B 隙間"))
            {
                CycleGap();
            }
            GUILayout.EndHorizontal();
            DrawLabel(gapText.Get((stampHeight, CurrentHeadPlaneMinimumGap),
                static v => $"隙間 中央 {v.center:F2}／平面端 {v.edge:F2}mm"));
        }

        private void DrawViewControls()
        {
            GUILayout.BeginHorizontal();
            DrawLabel(surfaceMode ? SurfaceMethodLabel : "粒子表示", useValueWidth: true);
            if (DrawButton(surfaceMode ? "F 粒子表示" : "F 表面表示"))
            {
                ToggleDisplayMode();
            }
            GUILayout.EndHorizontal();
            DrawSurfaceMethodButton();
            if (DrawButton("X 近接確認（筋・押し跡・気泡）"))
            {
                ToggleCloseView();
            }
            DrawLabel(ParticleSpacingText);
            if (densityRenderer != null && DrawButton(densityRenderer.FormingOverlayEnabled
                    ? "成形オーバーレイ（実験用）：オン" : "成形オーバーレイ（実験用）：オフ"))
            {
                densityRenderer.FormingOverlayEnabled = !densityRenderer.FormingOverlayEnabled;
            }
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (DrawButton(topView ? "V 斜め視点" : "V 真上視点"))
            {
                ToggleCamera();
            }
            if (!meltingMode && DrawButton(showHead ? "H ヘッドを隠す" : "H ヘッドを表示"))
            {
                ToggleHead();
            }
            GUILayout.EndHorizontal();
            if (DrawButton(showWorkbenchLabels ? "仮モデルラベル：表示" : "仮モデルラベル：非表示"))
            {
                showWorkbenchLabels = !showWorkbenchLabels;
            }
            if (productState != null && DrawButton(productState.ShowCustomerPreferenceDebug
                    ? "客の好み表示（デバッグ）：オン" : "客の好み表示（デバッグ）：オフ"))
            {
                productState.ShowCustomerPreferenceDebug = !productState.ShowCustomerPreferenceDebug;
                productSave?.Save(productState);
            }
            GUILayout.Space(8f);
            DrawRaymarchDebugDisplayControls();
        }

        private void DrawWorkbenchLabels(float leftBound, float rightBound)
        {
            if (rightBound - leftBound < 120f) return;

            Color furnaceTint = fluid.Furnace == WaxFurnace.Candle
                ? new Color(0.55f, 0.30f, 0.12f, 0.90f)
                : new Color(0.24f, 0.28f, 0.34f, 0.90f);
            Color marbleTint = new Color(0.42f, 0.44f, 0.43f, 0.90f);
            Color siliconeTint = new Color(0.14f, 0.38f, 0.38f, 0.90f);
            bool siliconeActive = fluid.BaseKind == WaxBaseKind.SiliconeMat;

            DrawWorkbenchLabel(workbenchStage.FurnaceLabelPosition, workbenchStage.FurnaceLabelText,
                furnaceTint, leftBound, rightBound);
            DrawWorkbenchLabel(workbenchStage.TrayLabelPosition, "ワックス皿",
                new Color(0.46f, 0.42f, 0.34f, 0.90f), leftBound, rightBound);
            DrawWorkbenchLabel(workbenchStage.ResetStationLabelPosition, "リセット台",
                new Color(0.44f, 0.24f, 0.22f, 0.90f), leftBound, rightBound);
            DrawWorkbenchLabel(workbenchStage.HeadStandLabelPosition, "ヘッド置き場",
                new Color(0.44f, 0.32f, 0.16f, 0.90f), leftBound, rightBound);
            DrawWorkbenchLabel(workbenchStage.FinishedTrayLabelPosition, "完成品トレイ",
                new Color(0.36f, 0.38f, 0.32f, 0.90f), leftBound, rightBound);
            DrawWorkbenchLabel(workbenchStage.MouldLabelPosition, "型", marbleTint, leftBound, rightBound);
            DrawWorkbenchLabel(workbenchStage.ActiveSurfaceLabelPosition, workbenchStage.ActiveSurfaceLabelText,
                siliconeActive ? siliconeTint : marbleTint, leftBound, rightBound);
            DrawWorkbenchLabel(workbenchStage.SecondarySurfaceLabelPosition, workbenchStage.SecondarySurfaceLabelText,
                siliconeActive ? marbleTint : siliconeTint, leftBound, rightBound);

            if (meltingMode && meltingStage != null)
            {
                string spoonText = FluorineSpoonSelected ? "スプーン（フッ素加工）" : "スプーン（普通）";
                DrawWorkbenchLabel(meltingStage.SpoonLabelWorldPosition, spoonText,
                    new Color(0.36f, 0.30f, 0.24f, 0.90f), leftBound, rightBound);
            }
            else if (!meltingMode && showHead && workbenchStage.TryGetStampHandleLabelPosition(out Vector3 handlePos))
            {
                DrawWorkbenchLabel(handlePos, "スタンプハンドル",
                    new Color(0.45f, 0.22f, 0.16f, 0.90f), leftBound, rightBound, xOffsetPixels: 72f);
            }

            if (WaxEnvironmentLayout.ShouldShowZones(playMode.Current))
            {
                for (int i = 0; i < WaxPlayerZones.All.Length; i++)
                {
                    WaxPlayerZone zone = WaxPlayerZones.All[i];
                    Color zoneTint = zone.Screen switch
                    {
                        WaxScreenId.Shop => new Color(0.50f, 0.36f, 0.14f, 0.90f),
                        WaxScreenId.Display => new Color(0.32f, 0.28f, 0.48f, 0.90f),
                        _ => new Color(0.20f, 0.40f, 0.26f, 0.90f),
                    };
                    DrawWorkbenchLabel(workbenchStage.ZoneLabelPosition(zone), zone.Name, zoneTint, leftBound, rightBound);
                }
            }
            if (!IsFirstPersonMode)
            {
                DrawWorkbenchLabel(workbenchStage.PlayerLabelPosition, "プレイヤー",
                    new Color(0.20f, 0.44f, 0.72f, 0.90f), leftBound, rightBound);
            }
        }

        private void DrawFirstPersonHud(float leftBound, float rightBound)
        {
            // 画面中央の照準（暗色アウトライン＋白色の小さな十字）。
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;
            const float arm = 7f;
            const float gap = 2f;
            const float thickness = 2f;
            Color previousColor = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.65f);
            GUI.DrawTexture(new Rect(centerX - arm - 1f, centerY - thickness * 0.5f - 1f, arm - gap + 2f, thickness + 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(centerX + gap - 1f, centerY - thickness * 0.5f - 1f, arm - gap + 2f, thickness + 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(centerX - thickness * 0.5f - 1f, centerY - arm - 1f, thickness + 2f, arm - gap + 2f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(centerX - thickness * 0.5f - 1f, centerY + gap - 1f, thickness + 2f, arm - gap + 2f), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.92f);
            GUI.DrawTexture(new Rect(centerX - arm, centerY - thickness * 0.5f, arm - gap, thickness), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(centerX + gap, centerY - thickness * 0.5f, arm - gap, thickness), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(centerX - thickness * 0.5f, centerY - arm, thickness, arm - gap), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(centerX - thickness * 0.5f, centerY + gap, thickness, arm - gap), Texture2D.whiteTexture);
            GUI.color = previousColor;

            if (rightBound - leftBound < 120f) return;

            string guide = ShouldKeepAtelierRealPlayCursorVisible
                ? (playMode.IsSeatedFirstPerson
                    ? (stepCamera.IsTransitioning
                        ? "実プレイ（座り視点・カメラ移動中）"
                        : "実プレイ（座り視点・視点固定）｜E操作・左右パネル操作可")
                    : "実プレイ（歩行）｜WASD移動・ドラッグで視点回転・E操作・左右パネル操作可")
                : (playMode.IsSeatedFirstPerson
                    ? (stepCamera.IsTransitioning
                        ? "実プレイ（座り視点・カメラ移動中）"
                        : firstPersonCursorLocked
                            ? "実プレイ（座り視点・視点固定）｜E操作・Escカーソル解除"
                            : "実プレイ（座り視点・カーソル解除中）｜中央クリックで視点ロック・左右パネル操作可")
                    : (firstPersonCursorLocked
                        ? "実プレイ（歩行）｜WASD移動・マウス視点・E操作・Escカーソル解除"
                        : "実プレイ（歩行・カーソル解除中）｜中央クリックで視点ロック・左右パネル操作可"));
            workbenchLabelContent.text = guide;
            Vector2 guideSize = workbenchLabelStyle.CalcSize(workbenchLabelContent);
            float guideX = (leftBound + rightBound - guideSize.x) * 0.5f;
            Color previousBackground = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.10f, 0.14f, 0.20f, 0.86f);
            GUI.Box(new Rect(guideX, 16f, guideSize.x, guideSize.y), workbenchLabelContent, workbenchLabelStyle);

            if (firstPersonTargetPrompt.HasTarget)
            {
                workbenchLabelContent.text = firstPersonTargetPrompt.FormatSingleLine();
                Vector2 size = workbenchLabelStyle.CalcSize(workbenchLabelContent);
                float x = (leftBound + rightBound - size.x) * 0.5f;
                float y = Mathf.Max(8f, Screen.height - size.y - 24f);
                GUI.backgroundColor = firstPersonTargetPrompt.ExecutableAction != WaxInteractAction.None
                    ? new Color(0.16f, 0.34f, 0.46f, 0.94f)
                    : new Color(0.18f, 0.20f, 0.24f, 0.90f);
                GUI.Box(new Rect(x, y, size.x, size.y), workbenchLabelContent, workbenchLabelStyle);
                GUI.backgroundColor = previousBackground;
                return;
            }

            GUI.backgroundColor = previousBackground;
            if (WaxEnvironmentLayout.ShouldShowZones(playMode.Current))
                DrawPlayerZonePrompt(leftBound, rightBound);
        }

        private void DrawPlayerZonePrompt(float leftBound, float rightBound)
        {
            if (rightBound - leftBound < 120f) return;
            if (!WaxPlayerZones.TryGetZoneAt(playerPosition, out WaxPlayerZone activeZone)) return;
            string prompt = activeZone.Screen switch
            {
                WaxScreenId.Shop => "店ゾーン（E で入る）",
                WaxScreenId.Display => "展示ゾーン（E で入る）",
                WaxScreenId.Blending => "調合ゾーン（E で入る）",
                _ => null,
            };
            if (prompt == null) return;

            workbenchLabelContent.text = prompt;
            Vector2 size = workbenchLabelStyle.CalcSize(workbenchLabelContent);
            float x = (leftBound + rightBound - size.x) * 0.5f;
            float y = Mathf.Max(8f, Screen.height - size.y - 24f);
            Color previousBackground = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.16f, 0.24f, 0.36f, 0.94f);
            GUI.Box(new Rect(x, y, size.x, size.y), workbenchLabelContent, workbenchLabelStyle);
            GUI.backgroundColor = previousBackground;
        }

        private void DrawScreenOverlay()
        {
            EnsureInventoryResources();
            const float width = 420f;
            const float height = 180f;
            float scale = Mathf.Min(1f, Mathf.Min(Screen.width / (width + 32f), Screen.height / (height + 32f)));
            Matrix4x4 previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f)) * previousMatrix;

            float screenW = Screen.width / scale;
            float screenH = Screen.height / scale;
            DrawSolidRect(new Rect(0f, 0f, screenW, screenH), new Color(0f, 0f, 0f, 0.55f));

            float x = (screenW - width) * 0.5f;
            float y = (screenH - height) * 0.5f;
            Rect windowRect = new(x, y, width, height);
            if (activeGuiPanelCount < activeGuiPanelRects.Length)
            {
                activeGuiPanelRects[activeGuiPanelCount++] = new Rect(x * scale, y * scale, width * scale, height * scale);
            }

            string title = productState.CurrentScreen switch
            {
                WaxScreenId.Shop => "店（Shop）",
                WaxScreenId.Display => "展示（Display）",
                WaxScreenId.Blending => "調合（Blending）",
                _ => "工房（Workshop）",
            };

            GUI.Box(windowRect, GUIContent.none);
            GUILayout.BeginArea(new Rect(x + 20f, y + 18f, width - 40f, height - 36f));
            GUILayout.Label(title, inventoryDetailTitleStyle);
            GUILayout.Space(8f);
            GUILayout.Label("E で戻る／移動キー（WASD・矢印）で戻る", wrappedLabelStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("工房へ戻る (E)", InventoryActionButtonHeightOptions))
                WaxScreenFlow.TryGoTo(productState, WaxScreenId.Workshop);
            GUILayout.EndArea();
            GUI.matrix = previousMatrix;
        }

        private void DrawWorkbenchLabel(Vector3 worldPos, string text, Color backgroundTint,
            float leftBound, float rightBound, float xOffsetPixels = 0f)
        {
            Vector3 screen = demoCamera.WorldToScreenPoint(worldPos);
            if (screen.z <= 0f) return;
            float guiY = Screen.height - screen.y;
            if (screen.x < 0f || screen.x > Screen.width || guiY < 0f || guiY > Screen.height) return;

            workbenchLabelContent.text = text;
            Vector2 size = workbenchLabelStyle.CalcSize(workbenchLabelContent);
            float maxX = Mathf.Max(leftBound, rightBound - size.x);
            float x = Mathf.Clamp(screen.x - size.x * 0.5f + xOffsetPixels, leftBound, maxX);
            float y = Mathf.Clamp(guiY - size.y * 0.5f, 8f, Mathf.Max(8f, Screen.height - size.y - 8f));

            Color previousBackground = GUI.backgroundColor;
            GUI.backgroundColor = backgroundTint;
            GUI.Box(new Rect(x, y, size.x, size.y), workbenchLabelContent, workbenchLabelStyle);
            GUI.backgroundColor = previousBackground;
        }

        private void DrawRaymarchDebugDisplayControls()
        {
            DrawLabel("分解表示（デバッグ・レイマーチ）", statusStyle);
            if (densityRenderer == null || !surfaceMode || !useDensityRaymarch || SurfaceDisplayError != null)
            {
                DrawLabel("表面表示（レイマーチ）選択時に同フレーム切替が使えます。", wrappedLabelStyle);
                return;
            }

            var currentMode = densityRenderer.DebugDisplayMode;
            var nextMode = (WaxRaymarchDebugDisplayMode)GUILayout.SelectionGrid(
                (int)currentMode, RaymarchDebugModeLabels, 3);
            bool lightOverride = densityRenderer.DebugLightOverride;
            float azimuth = densityRenderer.DebugLightAzimuthDegrees;
            float elevation = densityRenderer.DebugLightElevationDegrees;

            if (DrawButton(lightOverride ? "光方向の上書き（デバッグ）：オン" : "光方向の上書き（デバッグ）：オフ（既定光）"))
                lightOverride = !lightOverride;

            if (lightOverride)
            {
                azimuth = DrawTuningSlider(debugLightAzimuthText.Get(azimuth,
                    static v => $"光の方位角 {v:F0}°"), azimuth, 0f, 360f);
                elevation = DrawTuningSlider(debugLightElevationText.Get(elevation,
                    static v => $"光の仰角 {v:F0}°"), elevation, 5f, 85f);
                if (DrawButton("光方向を既定に戻す"))
                {
                    azimuth = WaxDensityFieldRenderer.DefaultDebugLightAzimuthDegrees;
                    elevation = WaxDensityFieldRenderer.DefaultDebugLightElevationDegrees;
                }
            }

            if ((nextMode != WaxRaymarchDebugDisplayMode.Normal || lightOverride)
                && DrawButton("分解表示を通常に戻す"))
            {
                nextMode = WaxRaymarchDebugDisplayMode.Normal;
                lightOverride = false;
            }

            if (nextMode == currentMode && lightOverride == densityRenderer.DebugLightOverride
                && azimuth == densityRenderer.DebugLightAzimuthDegrees
                && elevation == densityRenderer.DebugLightElevationDegrees) return;

            densityRenderer.DebugDisplayMode = nextMode;
            densityRenderer.DebugLightOverride = lightOverride;
            densityRenderer.DebugLightAzimuthDegrees = azimuth;
            densityRenderer.DebugLightElevationDegrees = elevation;
        }

        private void DrawPlaybackControls()
        {
            GUILayout.BeginHorizontal();
            if (DrawButton("R リセット"))
            {
                ResetTrial();
            }
            if (DrawButton(paused ? "P 再開" : "P 一時停止"))
            {
                TogglePause();
            }
            GUILayout.EndHorizontal();
        }

        private void DrawDebugTemperatureControls()
        {
            debugWaxTemperature = Mathf.Max(debugWaxTemperature, fluid.SolidificationTemperature);
            debugWaxTemperature = Mathf.Round(DrawTuningSlider(debugWaxTemperatureText.Get(debugWaxTemperature,
                static v => $"蝋の温度（デバッグ） {v:F0}℃"), debugWaxTemperature,
                fluid.SolidificationTemperature, WaxThermalModel.MaximumTemperatureLimit));
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && fluid.Count > 0;
            if (DrawButton("全粒子に一度だけ適用（スプーン内・注いだ蝋）"))
            {
                fluid.SetAllParticleTemperaturesForDebug(debugWaxTemperature);
                InvalidateSurfaceDetails();
                ResetMeasurements();
            }
            GUI.enabled = enabled;
        }

        private void DrawFrameMeasurementButton()
        {
            if (!DrawButton("M 計測結果を出す")) return;
            DumpMeasurement("manual");
            ResetMeasurements();
        }

        private string SurfaceMethodLabel => useDensityRaymarch ? "表面表示（レイマーチ）" : "表面表示（スプラッティング）";

        private void DrawSurfaceMethodButton()
        {
            if (DrawButton(useDensityRaymarch ? "表面表示（スプラッティング）へ" : "表面表示（レイマーチ）へ"))
                ToggleSurfaceMethod();
        }
    }
}
