using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Sealingwax.Prototype
{
    // 工程パネルの長押しボタン（スプーンの傾き操作など）の状態を保持する補助コンポーネント。
    internal sealed class WaxUiHoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        private Button button;
        private bool isHeld;

        internal bool IsHeld
        {
            get
            {
                if (isHeld && (button == null || !button.interactable || !isActiveAndEnabled))
                    isHeld = false;
                return isHeld;
            }
        }

        internal void Bind(Button targetButton)
        {
            button = targetButton;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;
            if (button == null || !button.interactable || !isActiveAndEnabled) return;
            isHeld = true;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;
            isHeld = false;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            isHeld = false;
        }

        private void OnDisable()
        {
            isHeld = false;
        }
    }

    internal readonly struct WaxPlayUiBlendingLotItem
    {
        internal readonly long LotId;
        internal readonly string Label;
        internal readonly bool Selected;

        internal WaxPlayUiBlendingLotItem(long lotId, string label, bool selected)
        {
            LotId = lotId;
            Label = label;
            Selected = selected;
        }
    }

    internal sealed class WaxPlayUiActions
    {
        internal Action LoadOneBead;
        internal Action LoadBulkBeads;
        internal Action ToggleHeating;
        internal Action MoveSpoonToFurnace;
        internal Action MoveSpoonToWork;
        internal Action ToggleStirring;
        internal Action LevelSpoon;
        internal Action TogglePressFrame;
        internal Action RemovePressFrame;
        internal Action SwitchToStampForPress;
        internal Action StartPress;
        internal Action KeepPressedCooling;
        internal Action RaiseHead;
        internal Action FinishPiece;
        internal Action ToggleBlending;
        internal Action GoToShop;
        internal Action ResetTrial;
        internal Action<long> ToggleBlendingLot;
        internal Action ClearBlendingSelection;
        internal Action ExecuteManualBlend;
        internal Action ExitBlending;
    }

    internal sealed class WaxPlayUiSnapshot
    {
        internal WaxAtelierGuideState ActiveState;
        internal WaxWorkStep WorkStep;
        internal bool IsBlendingActive;
        internal long MoneyYen;
        internal long DayIndex;
        internal bool FramePlaced;
        internal bool CanGoToShop;
        internal bool IsMeltingMode;
        internal int LoadedBeadCount;
        internal int MaxBeadCount;
        internal bool HasLoadableTrayLot;
        internal int FirstLotBulkCount;
        internal bool IsHeating;
        internal bool CanToggleHeating;
        internal bool IsSpoonMoving;
        internal bool IsSpoonOverFurnace;
        internal bool IsSpoonAtWork;
        internal bool IsStirring;
        internal bool CanTiltSpoon;
        internal float SpoonTiltDegrees;
        internal int NormalPouredCount;
        internal bool CanToggleFrame;
        internal bool CanSwitchToStamp;
        internal bool CanStartPress;
        internal bool IsPressed;
        internal bool CanKeepPressedCooling;
        internal bool CanRaiseHead;
        internal bool CanFinishPiece;
        internal bool CanReset;
        internal float SolidFraction;
        internal float PouredTemperature;
        internal int BlendingSelectedLotCount;
        internal decimal BlendingSelectedGrams;
        internal bool CanExecuteManualBlend;
        internal string BlendingStatusMessage;
        internal IReadOnlyList<WaxPlayUiBlendingLotItem> BlendingLots;
    }

    // 項目366：アトリエ実プレイ用 Canvas UI の土台（実行時生成・工程連動パネル・常時表示最小HUD）。
    // 進行ロジックは持たず、既存の WaxWorkFlow / WaxOperationGuide / WaxFluidDemo 操作の呼び出し口だけを担う。
    internal sealed class WaxPlayCanvasUi : IDisposable
    {
        internal const string TrialSceneName = "WaxFluidTrial";
        internal const string CanvasObjectName = "AtelierPlayCanvas";
        internal const string EventSystemObjectName = "PlayUiEventSystem";
        internal const int MaxBlendingLotRows = 6;
        private const int DefaultFontSize = 16;

        private static readonly string[] PreferredJapaneseFonts =
        {
            "Yu Gothic UI",
            "Meiryo UI",
            "Meiryo",
            "Yu Gothic",
            "MS UI Gothic",
            "Hiragino Sans",
            "Noto Sans CJK JP"
        };

        private static readonly string[] StepPanelObjectNames =
        {
            "StepPanel_LoadBeads",
            "StepPanel_Melt",
            "StepPanel_Pour",
            "StepPanel_Press",
            "StepPanel_Cool",
            "StepPanel_Release",
            "StepPanel_Blending"
        };

        private static readonly string[] StepPanelHeadings =
        {
            "① 入れる",
            "② 溶かす",
            "③ 注ぐ",
            "④ 押す",
            "⑤ 冷やす",
            "⑥ 外す",
            "調合"
        };

        private static readonly Color PanelBackgroundColor = new(0.11f, 0.11f, 0.13f, 0.88f);
        private static readonly Color PanelBorderColor = new(0.76f, 0.62f, 0.36f, 0.65f);
        private static readonly Color HudBackgroundColor = new(0.08f, 0.08f, 0.10f, 0.84f);
        private static readonly Color ButtonNormalColor = new(0.24f, 0.27f, 0.32f, 0.96f);
        private static readonly Color ButtonHighlightColor = new(0.34f, 0.39f, 0.46f, 0.98f);
        private static readonly Color ButtonPressedColor = new(0.18f, 0.21f, 0.25f, 0.98f);
        private static readonly Color ButtonDisabledColor = new(0.16f, 0.16f, 0.18f, 0.62f);
        private static readonly Color PrimaryButtonNormalColor = new(0.68f, 0.44f, 0.14f, 0.98f);
        private static readonly Color PrimaryButtonHighlightColor = new(0.80f, 0.54f, 0.20f, 1.00f);
        private static readonly Color PrimaryButtonPressedColor = new(0.52f, 0.33f, 0.10f, 1.00f);
        private static readonly Color MainTextColor = new(0.96f, 0.95f, 0.92f, 1.00f);
        private static readonly Color MutedTextColor = new(0.80f, 0.78f, 0.73f, 1.00f);
        private static readonly Color AccentTextColor = new(0.95f, 0.78f, 0.42f, 1.00f);

        private readonly WaxPlayUiActions actions;
        private readonly GameObject[] stepPanels = new GameObject[WaxOperationGuide.AtelierStateCount];
        private readonly Text[] stepStatusTexts = new Text[WaxOperationGuide.AtelierStateCount];

        private readonly GameObject canvasRoot;
        private readonly Canvas rootCanvas;
        private readonly RectTransform topHudRect;
        private readonly RectTransform stepPanelAreaRect;
        private readonly EventSystem activeEventSystem;
        private readonly bool ownsEventSystem;
        private Font uiFont;
        private bool ownsFont;
        private string fontMethodDescription;

        // 常時表示HUD
        private readonly Text stepNameText;
        private readonly Text moneyText;
        private readonly Text dayText;
        private readonly Text nextActionText;
        private readonly Button blendingNavButton;
        private readonly Text blendingNavButtonLabel;
        private readonly Button shopNavButton;
        private readonly Button resetNavButton;

        // ① 入れる
        private readonly Button loadOneBeadButton;
        private readonly Button loadBulkBeadsButton;
        private readonly Text loadBulkBeadsLabel;

        // ② 溶かす
        private readonly Button meltHeatingButton;
        private readonly Text meltHeatingLabel;
        private readonly Button meltLoadOneButton;
        private readonly Button meltMoveToFurnaceButton;
        private readonly Button meltStirButton;
        private readonly Text meltStirLabel;

        // ③ 注ぐ
        private readonly Button pourMoveToWorkButton;
        private readonly Button pourTiltIncreaseButton;
        private readonly WaxUiHoldButton pourTiltIncreaseHold;
        private readonly Button pourTiltDecreaseButton;
        private readonly WaxUiHoldButton pourTiltDecreaseHold;
        private readonly Button pourLevelButton;
        private readonly Button pourFrameButton;
        private readonly Text pourFrameLabel;

        // ④ 押す
        private readonly GameObject pressContinuePourGroup;
        private readonly Button pressTiltIncreaseButton;
        private readonly WaxUiHoldButton pressTiltIncreaseHold;
        private readonly Button pressLevelButton;
        private readonly Button pressSwitchToStampButton;
        private readonly Button pressStartButton;
        private readonly Button pressFrameButton;
        private readonly Text pressFrameLabel;

        // ⑤ 冷やす
        private readonly Button coolKeepPressedButton;
        private readonly Button coolRaiseEarlyButton;

        // ⑥ 外す
        private readonly Button releaseRaiseHeadButton;
        private readonly Button releaseRemoveFrameButton;
        private readonly Button releaseFinishPieceButton;

        // 調合
        private readonly GameObject[] blendingLotRows = new GameObject[MaxBlendingLotRows];
        private readonly Button[] blendingLotButtons = new Button[MaxBlendingLotRows];
        private readonly Text[] blendingLotLabels = new Text[MaxBlendingLotRows];
        private readonly long[] blendingLotIds = new long[MaxBlendingLotRows];
        private readonly Button blendingClearButton;
        private readonly Button blendingExecuteButton;
        private readonly Button blendingExitButton;

        private bool disposed;
        private WaxAtelierGuideState activePanelState = WaxAtelierGuideState.LoadBeads;

        internal Canvas RootCanvas => rootCanvas;
        internal EventSystem ActiveEventSystem => activeEventSystem;
        internal Font ResolvedFont => uiFont;
        internal string FontMethodDescription => fontMethodDescription;
        internal bool IsVisible => canvasRoot != null && canvasRoot.activeSelf;
        internal WaxAtelierGuideState ActivePanelState => activePanelState;
        internal string CurrentStepNameText => stepNameText != null ? stepNameText.text : string.Empty;
        internal string CurrentMoneyText => moneyText != null ? moneyText.text : string.Empty;
        internal string CurrentDayText => dayText != null ? dayText.text : string.Empty;
        internal string CurrentNextActionText => nextActionText != null ? nextActionText.text : string.Empty;

        internal bool IsTiltIncreaseHeld =>
            IsVisible && (
                (activePanelState == WaxAtelierGuideState.Pour && pourTiltIncreaseHold != null && pourTiltIncreaseHold.IsHeld)
                || (activePanelState == WaxAtelierGuideState.Press && pressTiltIncreaseHold != null && pressTiltIncreaseHold.IsHeld));

        internal bool IsTiltDecreaseHeld =>
            IsVisible && activePanelState == WaxAtelierGuideState.Pour
            && pourTiltDecreaseHold != null && pourTiltDecreaseHold.IsHeld;

        internal static bool IsTrialSceneName(string sceneName)
            => string.Equals(sceneName, TrialSceneName, StringComparison.OrdinalIgnoreCase);

        internal static bool IsRealPlayUiTarget(WaxPlayMode playMode, string sceneName)
            => playMode == WaxPlayMode.FirstPersonPlay && !IsTrialSceneName(sceneName);

        internal static bool ShouldDrawProductionImGui(
            WaxPlayMode playMode,
            string sceneName,
            bool productionImGuiToggledOn,
            bool hasStartupError)
            => hasStartupError || !IsRealPlayUiTarget(playMode, sceneName) || productionImGuiToggledOn;

        internal static bool ShouldShowPlayCanvas(
            WaxPlayMode playMode,
            string sceneName,
            bool productionImGuiToggledOn,
            bool hasStartupError)
            => !hasStartupError && IsRealPlayUiTarget(playMode, sceneName) && !productionImGuiToggledOn;

        internal static WaxAtelierGuideState ResolveActivePanelState(WaxWorkStep step, bool isBlendingActive)
            => WaxOperationGuide.ResolveAtelierState(step, isBlendingActive);

        internal WaxPlayCanvasUi(Transform parent, WaxPlayUiActions actions)
        {
            this.actions = actions ?? new WaxPlayUiActions();
            ResolveUiFont();
            (activeEventSystem, ownsEventSystem) = EnsureEventSystem(parent);

            canvasRoot = new GameObject(CanvasObjectName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasRoot.transform.SetParent(parent, worldPositionStays: false);

            rootCanvas = canvasRoot.GetComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 10;

            var scaler = canvasRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            // 上部常時表示 HUD バー
            topHudRect = CreateTopHudBar(
                canvasRoot.transform,
                out stepNameText,
                out moneyText,
                out dayText,
                out nextActionText,
                out blendingNavButton,
                out blendingNavButtonLabel,
                out shopNavButton,
                out resetNavButton);

            // 左下 工程パネル領域
            stepPanelAreaRect = CreateStepPanelArea(canvasRoot.transform);

            // ① 入れる
            RectTransform loadBody = CreateStepPanel(WaxAtelierGuideState.LoadBeads, out stepStatusTexts[(int)WaxAtelierGuideState.LoadBeads]);
            loadOneBeadButton = CreateButton(loadBody, WaxOperationGuide.LoadSingleBeadButtonLabel, true, () => this.actions.LoadOneBead?.Invoke(), out _);
            loadBulkBeadsButton = CreateButton(loadBody, "まとめて入れる", false, () => this.actions.LoadBulkBeads?.Invoke(), out loadBulkBeadsLabel);

            // ② 溶かす
            RectTransform meltBody = CreateStepPanel(WaxAtelierGuideState.Melt, out stepStatusTexts[(int)WaxAtelierGuideState.Melt]);
            meltHeatingButton = CreateButton(meltBody, WaxOperationGuide.StartHeatingButtonLabel, true, () => this.actions.ToggleHeating?.Invoke(), out meltHeatingLabel);
            meltLoadOneButton = CreateButton(meltBody, WaxOperationGuide.LoadSingleBeadButtonLabel, false, () => this.actions.LoadOneBead?.Invoke(), out _);
            meltMoveToFurnaceButton = CreateButton(meltBody, "炉へ移動", false, () => this.actions.MoveSpoonToFurnace?.Invoke(), out _);
            meltStirButton = CreateButton(meltBody, "混ぜる", false, () => this.actions.ToggleStirring?.Invoke(), out meltStirLabel);

            // ③ 注ぐ
            RectTransform pourBody = CreateStepPanel(WaxAtelierGuideState.Pour, out stepStatusTexts[(int)WaxAtelierGuideState.Pour]);
            pourMoveToWorkButton = CreateButton(pourBody, WaxOperationGuide.MoveToWorkButtonLabel, true, () => this.actions.MoveSpoonToWork?.Invoke(), out _);
            pourTiltIncreaseButton = CreateHoldButton(pourBody, WaxOperationGuide.TiltIncreaseButtonLabel, true, out pourTiltIncreaseHold);
            pourTiltDecreaseButton = CreateHoldButton(pourBody, "Q 傾き－（長押し）", false, out pourTiltDecreaseHold);
            pourLevelButton = CreateButton(pourBody, "Z 水平に戻す", false, () => this.actions.LevelSpoon?.Invoke(), out _);
            pourFrameButton = CreateButton(pourBody, WaxOperationGuide.PlaceFrameButtonLabel, false, () => this.actions.TogglePressFrame?.Invoke(), out pourFrameLabel);

            // ④ 押す
            RectTransform pressBody = CreateStepPanel(WaxAtelierGuideState.Press, out stepStatusTexts[(int)WaxAtelierGuideState.Press]);
            pressContinuePourGroup = CreateVerticalGroup(pressBody, "ContinuePourGroup", spacing: 8f);
            pressTiltIncreaseButton = CreateHoldButton(pressContinuePourGroup.transform, WaxOperationGuide.TiltIncreaseButtonLabel, false, out pressTiltIncreaseHold);
            pressLevelButton = CreateButton(pressContinuePourGroup.transform, "Z 水平に戻す", false, () => this.actions.LevelSpoon?.Invoke(), out _);
            pressSwitchToStampButton = CreateButton(pressContinuePourGroup.transform, WaxOperationGuide.PressTrialButtonLabel, true, () => this.actions.SwitchToStampForPress?.Invoke(), out _);
            pressStartButton = CreateButton(pressBody, WaxOperationGuide.HeadPressButtonLabel, true, () => this.actions.StartPress?.Invoke(), out _);
            pressFrameButton = CreateButton(pressBody, WaxOperationGuide.PlaceFrameButtonLabel, false, () => this.actions.TogglePressFrame?.Invoke(), out pressFrameLabel);

            // ⑤ 冷やす
            RectTransform coolBody = CreateStepPanel(WaxAtelierGuideState.Cool, out stepStatusTexts[(int)WaxAtelierGuideState.Cool]);
            coolKeepPressedButton = CreateButton(coolBody, WaxOperationGuide.CoolKeepPressedButtonLabel, true, () => this.actions.KeepPressedCooling?.Invoke(), out _);
            coolRaiseEarlyButton = CreateButton(coolBody, WaxOperationGuide.HeadRaiseButtonLabel, false, () => this.actions.RaiseHead?.Invoke(), out _);

            // ⑥ 外す
            RectTransform releaseBody = CreateStepPanel(WaxAtelierGuideState.Release, out stepStatusTexts[(int)WaxAtelierGuideState.Release]);
            releaseRaiseHeadButton = CreateButton(releaseBody, WaxOperationGuide.HeadRaiseButtonLabel, true, () => this.actions.RaiseHead?.Invoke(), out _);
            releaseRemoveFrameButton = CreateButton(releaseBody, WaxOperationGuide.RemoveFrameButtonLabel, false, () => this.actions.RemovePressFrame?.Invoke(), out _);
            releaseFinishPieceButton = CreateButton(releaseBody, WaxOperationGuide.FinishPieceButtonLabel, true, () => this.actions.FinishPiece?.Invoke(), out _);

            // 調合
            RectTransform blendingBody = CreateStepPanel(WaxAtelierGuideState.Blending, out stepStatusTexts[(int)WaxAtelierGuideState.Blending]);
            for (int i = 0; i < MaxBlendingLotRows; i++)
            {
                int slotIndex = i;
                Button lotButton = CreateButton(
                    blendingBody,
                    string.Empty,
                    false,
                    () => this.actions.ToggleBlendingLot?.Invoke(blendingLotIds[slotIndex]),
                    out Text lotLabel,
                    height: 36f,
                    fontSize: 15);
                lotLabel.alignment = TextAnchor.MiddleLeft;
                blendingLotRows[i] = lotButton.gameObject;
                blendingLotButtons[i] = lotButton;
                blendingLotLabels[i] = lotLabel;
                blendingLotRows[i].SetActive(false);
            }
            blendingClearButton = CreateButton(blendingBody, "選択クリア", false, () => this.actions.ClearBlendingSelection?.Invoke(), out _);
            blendingExecuteButton = CreateButton(blendingBody, WaxOperationGuide.ExecuteBlendButtonLabel, true, () => this.actions.ExecuteManualBlend?.Invoke(), out _);
            blendingExitButton = CreateButton(blendingBody, "作業場へ戻る", false, () => this.actions.ExitBlending?.Invoke(), out _);

            SetActiveStepPanel(WaxAtelierGuideState.LoadBeads);
        }

        internal GameObject GetStepPanel(WaxAtelierGuideState state)
        {
            int index = (int)state;
            return index >= 0 && index < stepPanels.Length ? stepPanels[index] : null;
        }

        internal int ActiveStepPanelCount()
        {
            int count = 0;
            for (int i = 0; i < stepPanels.Length; i++)
            {
                if (stepPanels[i] != null && stepPanels[i].activeSelf) count++;
            }
            return count;
        }

        internal void SetVisible(bool visible)
        {
            if (canvasRoot != null && canvasRoot.activeSelf != visible)
                canvasRoot.SetActive(visible);
        }

        internal bool IsScreenPointOverUi(Vector2 screenPosition)
        {
            if (!IsVisible) return false;
            if (topHudRect != null && RectTransformUtility.RectangleContainsScreenPoint(topHudRect, screenPosition, null))
                return true;
            if (stepPanelAreaRect != null && RectTransformUtility.RectangleContainsScreenPoint(stepPanelAreaRect, screenPosition, null))
                return true;
            return false;
        }

        internal void SetActiveStepPanel(WaxAtelierGuideState state)
        {
            activePanelState = state;
            int activeIndex = (int)state;
            for (int i = 0; i < stepPanels.Length; i++)
            {
                GameObject panel = stepPanels[i];
                if (panel == null) continue;
                bool shouldBeActive = i == activeIndex;
                if (panel.activeSelf != shouldBeActive)
                    panel.SetActive(shouldBeActive);
            }
        }

        internal void Sync(WaxPlayUiSnapshot snapshot)
        {
            if (disposed || snapshot == null) return;

            WaxAtelierGuideState state = snapshot.ActiveState;
            SetActiveStepPanel(state);

            WaxAtelierGuideEntry guideEntry = WaxOperationGuide.GetAtelierGuide(state);
            SetTextIfChanged(stepNameText, $"工程：{guideEntry.StateLabel}");
            SetTextIfChanged(moneyText, $"所持金：{snapshot.MoneyYen:N0}円");
            SetTextIfChanged(dayText, $"{snapshot.DayIndex}日目");

            string nextLine = snapshot.IsBlendingActive
                ? WaxOperationGuide.FormatAtelierNextAction(WaxAtelierGuideState.Blending)
                : WaxOperationGuide.FormatAtelierNextAction(snapshot.WorkStep, snapshot.FramePlaced);
            SetTextIfChanged(nextActionText, nextLine);

            SetTextIfChanged(blendingNavButtonLabel, snapshot.IsBlendingActive ? "作業場へ戻る" : "調合");
            blendingNavButton.interactable = true;
            shopNavButton.gameObject.SetActive(snapshot.CanGoToShop);
            resetNavButton.interactable = snapshot.CanReset;

            // ① 入れる
            bool canLoadOne = snapshot.HasLoadableTrayLot && snapshot.LoadedBeadCount < snapshot.MaxBeadCount;
            bool canLoadBulk = canLoadOne && snapshot.FirstLotBulkCount > 0;
            SetTextIfChanged(
                stepStatusTexts[(int)WaxAtelierGuideState.LoadBeads],
                snapshot.HasLoadableTrayLot
                    ? $"スプーン：{snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒"
                    : "投入できるワックス在庫がありません。");
            loadOneBeadButton.interactable = canLoadOne;
            loadBulkBeadsButton.interactable = canLoadBulk;
            SetTextIfChanged(
                loadBulkBeadsLabel,
                snapshot.FirstLotBulkCount > 0
                    ? $"まとめて入れる（{snapshot.FirstLotBulkCount}粒）"
                    : "まとめて入れる");

            // ② 溶かす
            SetTextIfChanged(
                stepStatusTexts[(int)WaxAtelierGuideState.Melt],
                snapshot.IsSpoonMoving
                    ? "スプーン移動中…"
                    : snapshot.IsHeating
                        ? $"加熱中（スプーン {snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒）"
                        : snapshot.IsSpoonOverFurnace
                            ? $"炉の上（スプーン {snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒）"
                            : "炉へ移して加熱してください。");
            meltHeatingButton.interactable = snapshot.CanToggleHeating;
            SetTextIfChanged(meltHeatingLabel, snapshot.IsHeating ? "加熱を止める" : WaxOperationGuide.StartHeatingButtonLabel);
            meltLoadOneButton.interactable = canLoadOne;
            meltMoveToFurnaceButton.interactable = snapshot.IsMeltingMode && !snapshot.IsSpoonMoving
                && !snapshot.IsSpoonOverFurnace && snapshot.SpoonTiltDegrees <= 0f;
            meltStirButton.interactable = snapshot.IsMeltingMode && !snapshot.IsSpoonMoving;
            SetTextIfChanged(meltStirLabel, snapshot.IsStirring ? "混ぜるのを止める" : "混ぜる");

            // ③ 注ぐ
            SetTextIfChanged(
                stepStatusTexts[(int)WaxAtelierGuideState.Pour],
                snapshot.IsSpoonMoving
                    ? "スプーン移動中…"
                    : $"傾き：{snapshot.SpoonTiltDegrees:F0}°　注ぎ：{snapshot.NormalPouredCount}粒子");
            pourMoveToWorkButton.interactable = snapshot.IsMeltingMode && !snapshot.IsSpoonMoving && !snapshot.IsSpoonAtWork && snapshot.SpoonTiltDegrees <= 0f;
            pourTiltIncreaseButton.interactable = snapshot.CanTiltSpoon;
            pourTiltDecreaseButton.interactable = snapshot.CanTiltSpoon && snapshot.SpoonTiltDegrees > 0f;
            pourLevelButton.interactable = snapshot.CanTiltSpoon && snapshot.SpoonTiltDegrees > 0f;
            pourFrameButton.interactable = snapshot.CanToggleFrame;
            SetTextIfChanged(pourFrameLabel, snapshot.FramePlaced ? WaxOperationGuide.RemoveFrameButtonLabel : WaxOperationGuide.PlaceFrameButtonLabel);

            // ④ 押す
            SetTextIfChanged(
                stepStatusTexts[(int)WaxAtelierGuideState.Press],
                snapshot.IsMeltingMode
                    ? $"注ぎ済み {snapshot.NormalPouredCount}粒子（続けて注ぐこともできます）"
                    : "準備ができたらヘッドを押して下ろします。");
            pressContinuePourGroup.SetActive(snapshot.IsMeltingMode);
            pressTiltIncreaseButton.interactable = snapshot.IsMeltingMode && snapshot.CanTiltSpoon;
            pressLevelButton.interactable = snapshot.IsMeltingMode && snapshot.CanTiltSpoon && snapshot.SpoonTiltDegrees > 0f;
            pressSwitchToStampButton.interactable = snapshot.CanSwitchToStamp;
            pressStartButton.interactable = snapshot.CanStartPress;
            pressFrameButton.interactable = snapshot.CanToggleFrame;
            SetTextIfChanged(pressFrameLabel, snapshot.FramePlaced ? WaxOperationGuide.RemoveFrameButtonLabel : WaxOperationGuide.PlaceFrameButtonLabel);

            // ⑤ 冷やす
            SetTextIfChanged(
                stepStatusTexts[(int)WaxAtelierGuideState.Cool],
                $"固化：{snapshot.SolidFraction:P0}　温度：{snapshot.PouredTemperature:F1}℃");
            coolKeepPressedButton.interactable = snapshot.CanKeepPressedCooling;
            coolRaiseEarlyButton.interactable = snapshot.CanRaiseHead;

            // ⑥ 外す
            SetTextIfChanged(
                stepStatusTexts[(int)WaxAtelierGuideState.Release],
                snapshot.IsPressed
                    ? $"固化：{snapshot.SolidFraction:P0}（ヘッドを上げられます）"
                    : snapshot.CanFinishPiece
                        ? "完成品を確定できます。"
                        : "ヘッドを上げて仕上げてください。");
            releaseRaiseHeadButton.interactable = snapshot.CanRaiseHead;
            releaseRemoveFrameButton.gameObject.SetActive(snapshot.FramePlaced);
            releaseRemoveFrameButton.interactable = snapshot.FramePlaced && snapshot.CanToggleFrame;
            releaseFinishPieceButton.interactable = snapshot.CanFinishPiece;

            // 調合
            string blendStatus = $"選択中：{snapshot.BlendingSelectedLotCount}ロット / 合計 {snapshot.BlendingSelectedGrams:0.###}g";
            if (!string.IsNullOrEmpty(snapshot.BlendingStatusMessage))
                blendStatus = $"{blendStatus}\n{snapshot.BlendingStatusMessage}";
            SetTextIfChanged(stepStatusTexts[(int)WaxAtelierGuideState.Blending], blendStatus);

            int lotCount = snapshot.BlendingLots != null ? Mathf.Min(snapshot.BlendingLots.Count, MaxBlendingLotRows) : 0;
            for (int i = 0; i < MaxBlendingLotRows; i++)
            {
                if (i < lotCount)
                {
                    WaxPlayUiBlendingLotItem item = snapshot.BlendingLots[i];
                    blendingLotIds[i] = item.LotId;
                    string prefix = item.Selected ? "[✓] " : "[ ] ";
                    SetTextIfChanged(blendingLotLabels[i], prefix + item.Label);
                    blendingLotButtons[i].interactable = true;
                    blendingLotRows[i].SetActive(true);
                }
                else
                {
                    blendingLotIds[i] = 0;
                    blendingLotRows[i].SetActive(false);
                }
            }
            blendingClearButton.interactable = snapshot.BlendingSelectedLotCount > 0;
            blendingExecuteButton.interactable = snapshot.CanExecuteManualBlend;
            blendingExitButton.interactable = true;
        }

        private void ResolveUiFont()
        {
            var matched = new List<string>(PreferredJapaneseFonts.Length + 1);
            try
            {
                string[] installed = Font.GetOSInstalledFontNames();
                if (installed != null && installed.Length > 0)
                {
                    for (int p = 0; p < PreferredJapaneseFonts.Length; p++)
                    {
                        string preferred = PreferredJapaneseFonts[p];
                        for (int i = 0; i < installed.Length; i++)
                        {
                            if (string.Equals(installed[i], preferred, StringComparison.OrdinalIgnoreCase))
                            {
                                matched.Add(installed[i]);
                                break;
                            }
                        }
                    }

                    if (matched.Count > 0)
                    {
                        for (int i = 0; i < installed.Length; i++)
                        {
                            if (string.Equals(installed[i], "Arial", StringComparison.OrdinalIgnoreCase))
                            {
                                matched.Add(installed[i]);
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                matched.Clear();
            }

            if (matched.Count > 0)
            {
                try
                {
                    Font dynamicFont = Font.CreateDynamicFontFromOSFont(matched.ToArray(), DefaultFontSize);
                    if (dynamicFont != null)
                    {
                        uiFont = dynamicFont;
                        ownsFont = true;
                        fontMethodDescription = $"OS動的フォントフォールバック（{string.Join(", ", matched)}）";
                        return;
                    }
                }
                catch (Exception)
                {
                    // 取得失敗時は Unity 組み込みフォントへフォールバックする。
                }
            }

            uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            ownsFont = false;
            fontMethodDescription = "Resources.GetBuiltinResource<Font>(\"LegacyRuntime.ttf\")（OS日本語フォント未検出時フォールバック）";
        }

        private static (EventSystem eventSystem, bool owns) EnsureEventSystem(Transform parent)
        {
            SceneEventSystemSearch(parent, out EventSystem existing);
            if (existing != null)
            {
                EnsureInputModule(existing.gameObject);
                return (existing, false);
            }

            var esObject = new GameObject(EventSystemObjectName, typeof(EventSystem), typeof(InputSystemUIInputModule));
            esObject.transform.SetParent(parent, worldPositionStays: false);
            var eventSystem = esObject.GetComponent<EventSystem>();
            var module = esObject.GetComponent<InputSystemUIInputModule>();
            module.AssignDefaultActions();
            return (eventSystem, true);
        }

        private static void SceneEventSystemSearch(Transform parent, out EventSystem found)
        {
            found = null;
            if (parent != null && parent.gameObject.scene.IsValid())
            {
                GameObject[] roots = parent.gameObject.scene.GetRootGameObjects();
                for (int i = 0; i < roots.Length; i++)
                {
                    EventSystem candidate = roots[i].GetComponentInChildren<EventSystem>(includeInactive: true);
                    if (candidate != null)
                    {
                        found = candidate;
                        return;
                    }
                }
            }
            if (Application.isPlaying && EventSystem.current != null)
                found = EventSystem.current;
        }

        private static void EnsureInputModule(GameObject eventSystemObject)
        {
            if (eventSystemObject.GetComponent<BaseInputModule>() != null) return;
            var module = eventSystemObject.AddComponent<InputSystemUIInputModule>();
            module.AssignDefaultActions();
        }

        private RectTransform CreateTopHudBar(
            Transform parent,
            out Text stepText,
            out Text moneyOut,
            out Text dayOut,
            out Text nextOut,
            out Button blendingBtn,
            out Text blendingLabel,
            out Button shopBtn,
            out Button resetBtn)
        {
            var barObj = new GameObject("TopHudBar", typeof(RectTransform), typeof(Image), typeof(Outline));
            barObj.transform.SetParent(parent, worldPositionStays: false);

            var rect = barObj.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(0f, 110f);

            var bg = barObj.GetComponent<Image>();
            bg.color = HudBackgroundColor;
            var outline = barObj.GetComponent<Outline>();
            outline.effectColor = PanelBorderColor;
            outline.effectDistance = new Vector2(0f, -1f);

            var layout = barObj.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(24, 24, 10, 10);
            layout.spacing = 6f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            // 1行目：工程名・所持金・日数＋最小ユーティリティボタン
            var rowObj = new GameObject("TopHudStatusRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            rowObj.transform.SetParent(barObj.transform, worldPositionStays: false);
            var rowElem = rowObj.GetComponent<LayoutElement>();
            rowElem.preferredHeight = 40f;
            var rowLayout = rowObj.GetComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 24f;
            rowLayout.childAlignment = TextAnchor.MiddleLeft;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = false;
            rowLayout.childForceExpandHeight = false;

            stepText = CreateText(rowObj.transform, "StepName", "工程：入れる", 22, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleLeft);
            SetLayoutMinWidth(stepText.gameObject, 150f);
            moneyOut = CreateText(rowObj.transform, "Money", "所持金：0円", 20, FontStyle.Normal, MainTextColor, TextAnchor.MiddleLeft);
            SetLayoutMinWidth(moneyOut.gameObject, 180f);
            dayOut = CreateText(rowObj.transform, "Day", "1日目", 20, FontStyle.Normal, MainTextColor, TextAnchor.MiddleLeft);
            SetLayoutMinWidth(dayOut.gameObject, 90f);

            var spacer = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
            spacer.transform.SetParent(rowObj.transform, worldPositionStays: false);
            spacer.GetComponent<LayoutElement>().flexibleWidth = 1f;

            blendingBtn = CreateCompactButton(rowObj.transform, "調合", 136f, () => actions.ToggleBlending?.Invoke(), out blendingLabel);
            shopBtn = CreateCompactButton(rowObj.transform, "ショップ", 120f, () => actions.GoToShop?.Invoke(), out _);
            resetBtn = CreateCompactButton(rowObj.transform, "リセット", 110f, () => actions.ResetTrial?.Invoke(), out _);

            Text hint = CreateText(rowObj.transform, "KeyHint", "Esc：カーソル解除｜F12：製作用UI", 15, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleRight);
            SetLayoutMinWidth(hint.gameObject, 280f);

            // 2行目：次にやることの案内文（項目342準拠）
            nextOut = CreateText(barObj.transform, "NextAction", string.Empty, 17, FontStyle.Normal, MainTextColor, TextAnchor.MiddleLeft);
            nextOut.horizontalOverflow = HorizontalWrapMode.Wrap;
            nextOut.verticalOverflow = VerticalWrapMode.Overflow;
            var nextElem = nextOut.gameObject.AddComponent<LayoutElement>();
            nextElem.preferredHeight = 44f;

            return rect;
        }

        private static RectTransform CreateStepPanelArea(Transform parent)
        {
            var areaObj = new GameObject("StepPanelArea", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            areaObj.transform.SetParent(parent, worldPositionStays: false);

            var rect = areaObj.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 0f);
            rect.pivot = new Vector2(0f, 0f);
            rect.anchoredPosition = new Vector2(24f, 24f);
            rect.sizeDelta = new Vector2(380f, 0f);

            var layout = areaObj.GetComponent<VerticalLayoutGroup>();
            layout.childAlignment = TextAnchor.LowerLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var fitter = areaObj.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            return rect;
        }

        private RectTransform CreateStepPanel(WaxAtelierGuideState state, out Text statusText)
        {
            int index = (int)state;
            var panelObj = new GameObject(
                StepPanelObjectNames[index],
                typeof(RectTransform),
                typeof(Image),
                typeof(Outline),
                typeof(VerticalLayoutGroup));
            panelObj.transform.SetParent(stepPanelAreaRect, worldPositionStays: false);

            var bg = panelObj.GetComponent<Image>();
            bg.color = PanelBackgroundColor;
            var outline = panelObj.GetComponent<Outline>();
            outline.effectColor = PanelBorderColor;
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            var layout = panelObj.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(18, 18, 16, 16);
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            Text heading = CreateText(panelObj.transform, "Heading", StepPanelHeadings[index], 24, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleLeft);
            heading.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;

            statusText = CreateText(panelObj.transform, "Status", string.Empty, 16, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleLeft);
            statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            statusText.verticalOverflow = VerticalWrapMode.Overflow;

            var bodyObj = CreateVerticalGroup(panelObj.transform, "Actions", spacing: 8f);

            stepPanels[index] = panelObj;
            panelObj.SetActive(false);
            return bodyObj.GetComponent<RectTransform>();
        }

        private static GameObject CreateVerticalGroup(Transform parent, string name, float spacing)
        {
            var groupObj = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup));
            groupObj.transform.SetParent(parent, worldPositionStays: false);
            var layout = groupObj.GetComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return groupObj;
        }

        private Button CreateCompactButton(Transform parent, string label, float width, Action onClick, out Text text)
        {
            Button button = CreateButton(parent, label, false, onClick, out text, height: 34f, fontSize: 16);
            var elem = button.GetComponent<LayoutElement>();
            elem.minWidth = width;
            elem.preferredWidth = width;
            return button;
        }

        private Button CreateHoldButton(Transform parent, string label, bool primary, out WaxUiHoldButton hold)
        {
            Button button = CreateButton(parent, label, primary, null, out _);
            hold = button.gameObject.AddComponent<WaxUiHoldButton>();
            hold.Bind(button);
            return button;
        }

        private Button CreateButton(
            Transform parent,
            string label,
            bool primary,
            Action onClick,
            out Text labelText,
            float height = 42f,
            int fontSize = 17)
        {
            var btnObj = new GameObject($"Btn_{label}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            btnObj.transform.SetParent(parent, worldPositionStays: false);

            var elem = btnObj.GetComponent<LayoutElement>();
            elem.preferredHeight = height;
            elem.minHeight = height;

            var image = btnObj.GetComponent<Image>();
            image.color = Color.white;

            var button = btnObj.GetComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = primary ? PrimaryButtonNormalColor : ButtonNormalColor;
            colors.highlightedColor = primary ? PrimaryButtonHighlightColor : ButtonHighlightColor;
            colors.pressedColor = primary ? PrimaryButtonPressedColor : ButtonPressedColor;
            colors.selectedColor = colors.highlightedColor;
            colors.disabledColor = ButtonDisabledColor;
            colors.fadeDuration = 0.06f;
            button.colors = colors;

            if (onClick != null)
                button.onClick.AddListener(() => onClick());

            labelText = CreateText(btnObj.transform, "Label", label, fontSize, primary ? FontStyle.Bold : FontStyle.Normal, MainTextColor, TextAnchor.MiddleCenter);
            var textRect = labelText.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(10f, 2f);
            textRect.offsetMax = new Vector2(-10f, -2f);
            labelText.raycastTarget = false;

            return button;
        }

        private Text CreateText(
            Transform parent,
            string name,
            string content,
            int fontSize,
            FontStyle style,
            Color color,
            TextAnchor alignment)
        {
            var textObj = new GameObject(name, typeof(RectTransform), typeof(Text));
            textObj.transform.SetParent(parent, worldPositionStays: false);

            var text = textObj.GetComponent<Text>();
            text.font = uiFont;
            text.fontSize = fontSize;
            text.fontStyle = style;
            text.color = color;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.supportRichText = false;
            text.text = content;
            return text;
        }

        private static void SetLayoutMinWidth(GameObject obj, float width)
        {
            var elem = obj.GetComponent<LayoutElement>() ?? obj.AddComponent<LayoutElement>();
            elem.minWidth = width;
            elem.preferredWidth = width;
        }

        private static void SetTextIfChanged(Text label, string value)
        {
            if (label == null) return;
            value ??= string.Empty;
            if (label.text != value) label.text = value;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;

            if (canvasRoot != null)
                CoreUtils.Destroy(canvasRoot);
            if (ownsEventSystem && activeEventSystem != null)
                CoreUtils.Destroy(activeEventSystem.gameObject);
            if (ownsFont && uiFont != null)
                CoreUtils.Destroy(uiFont);
            uiFont = null;
        }
    }
}
