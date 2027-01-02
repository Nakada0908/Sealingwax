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

    // 項目384：投入パネルのロットカードをドラッグしてスプーン上へ配置する補助コンポーネント。
    // クリック（1回押し＝定位置に1粒）は維持しつつ、ドラッグ開始時のみ直後の onClick を抑止する。
    internal sealed class WaxUiLoadLotDragHandler : MonoBehaviour,
        IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private Button button;
        private Func<long> getLotId;
        private Action<long, Vector2> onBegin;
        private Action<long, Vector2> onDrag;
        private Action<long, Vector2> onEnd;
        private Action onCancel;
        private bool isDragging;
        private bool suppressNextClick;
        private long draggedLotId;

        internal void Bind(
            Button targetButton,
            Func<long> getLotId,
            Action<long, Vector2> onBegin,
            Action<long, Vector2> onDrag,
            Action<long, Vector2> onEnd,
            Action onCancel)
        {
            button = targetButton;
            this.getLotId = getLotId;
            this.onBegin = onBegin;
            this.onDrag = onDrag;
            this.onEnd = onEnd;
            this.onCancel = onCancel;
        }

        internal bool ConsumeClickSuppression()
        {
            if (!suppressNextClick) return false;
            suppressNextClick = false;
            return true;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            suppressNextClick = false;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;
            if (button == null || !button.interactable || !isActiveAndEnabled) return;
            long lotId = getLotId != null ? getLotId() : 0;
            if (lotId == 0) return;

            isDragging = true;
            suppressNextClick = true;
            draggedLotId = lotId;
            onBegin?.Invoke(lotId, eventData.position);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!isDragging || eventData == null) return;
            onDrag?.Invoke(draggedLotId, eventData.position);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!isDragging) return;
            isDragging = false;
            long lotId = draggedLotId;
            draggedLotId = 0;
            onEnd?.Invoke(lotId, eventData != null ? eventData.position : Vector2.zero);
        }

        private void OnDisable()
        {
            if (!isDragging) return;
            isDragging = false;
            draggedLotId = 0;
            suppressNextClick = false;
            onCancel?.Invoke();
        }
    }

    internal readonly struct WaxPlayUiBlendingLotItem
    {
        internal readonly long LotId;
        internal readonly string Label;
        internal readonly bool Selected;
        internal readonly Color SwatchColor;
        internal readonly string ColorName;
        internal readonly string ShapeLabel;
        internal readonly string KindLabel;
        internal readonly decimal SelectedGrams;
        internal readonly decimal AvailableGrams;

        internal WaxPlayUiBlendingLotItem(
            long lotId,
            string label,
            bool selected,
            Color swatchColor,
            string colorName,
            string shapeLabel,
            string kindLabel,
            decimal selectedGrams,
            decimal availableGrams)
        {
            LotId = lotId;
            Label = label;
            Selected = selected;
            SwatchColor = swatchColor;
            ColorName = colorName ?? string.Empty;
            ShapeLabel = shapeLabel ?? string.Empty;
            KindLabel = kindLabel ?? string.Empty;
            SelectedGrams = selectedGrams;
            AvailableGrams = availableGrams;
        }
    }

    internal readonly struct WaxPlayUiBlendingShapeItem
    {
        internal readonly string ShapeId;
        internal readonly string Label;
        internal readonly bool Selected;

        internal WaxPlayUiBlendingShapeItem(string shapeId, string label, bool selected)
        {
            ShapeId = shapeId ?? WaxShopCatalog.ShapeId;
            Label = label ?? string.Empty;
            Selected = selected;
        }
    }

    internal readonly struct WaxPlayUiLoadLotItem
    {
        internal readonly long LotId;
        internal readonly Color SwatchColor;
        internal readonly string ShapeLabel;
        internal readonly string KindLabel;
        internal readonly int AvailableBeads;
        internal readonly decimal AmountGrams;
        internal readonly string ShapeId;

        internal WaxPlayUiLoadLotItem(
            long lotId,
            Color swatchColor,
            string shapeLabel,
            string kindLabel,
            int availableBeads,
            decimal amountGrams,
            string shapeId = WaxShopCatalog.ShapeId)
        {
            LotId = lotId;
            SwatchColor = swatchColor;
            ShapeLabel = shapeLabel ?? string.Empty;
            KindLabel = kindLabel ?? string.Empty;
            AvailableBeads = availableBeads;
            AmountGrams = amountGrams;
            ShapeId = WaxShopCatalog.NormalizeShapeId(shapeId);
        }
    }

    internal sealed class WaxPlayUiActions
    {
        internal Action LoadOneBead;
        internal Action<long> LoadOneBeadFromLot;
        internal Action<long, Vector2> BeginLoadLotDrag;
        internal Action<long, Vector2> UpdateLoadLotDrag;
        internal Action<long, Vector2> EndLoadLotDrag;
        internal Action CancelLoadLotDrag;
        internal Action<string> FreeRefill;
        internal Action ProceedToMelt;
        internal Action ProceedToPour;
        internal Action MoveSpoonToFurnace;
        internal Action MoveSpoonToWork;
        internal Action ToggleStirring;
        internal Action LevelSpoon;
        internal Action TogglePressFrame;
        internal Action RemovePressFrame;
        internal Action SwitchToStampForPress;
        internal Action StartPress;
        internal Action CyclePressSpeed;
        internal Action CycleGap;
        internal Action RaiseHead;
        internal Action FinishPiece;
        internal Action ToggleBlending;
        internal Action ToggleSitStand;
        internal Action GoToShop;
        internal Action ResetTrial;
        internal Action<long> ToggleBlendingLot;
        internal Action<long, decimal> AdjustBlendingLotGrams;
        internal Action<long> SelectFullBlendingLot;
        internal Action UndoLastBlendingSelection;
        internal Action ClearBlendingSelection;
        internal Action<string> SelectBlendingShape;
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
        internal bool IsStandingWalk;
        internal bool CanSitOrStand;
        internal string WalkPromptText;
        internal bool IsMeltingMode;
        internal int LoadedBeadCount;
        internal int MaxBeadCount;
        internal bool HasLoadableTrayLot;
        internal bool CanLoadMoreBeads;
        internal bool IsSpoonAtLimit;
        internal IReadOnlyList<WaxPlayUiLoadLotItem> LoadableLots;
        internal bool CanRefillRed;
        internal bool CanRefillGold;
        internal IReadOnlyList<Color> LoadedBeadColors;
        internal bool IsHeating;
        internal float SpoonTemperature;
        internal float MeltFraction;
        internal bool AllSpoonWaxMelted;
        internal bool IsSpoonMoving;
        internal bool IsSpoonOverFurnace;
        internal bool IsSpoonAtWork;
        internal bool IsStirring;
        internal bool IsHeatingCloseupActive;
        internal bool CanTiltSpoon;
        internal float SpoonTiltDegrees;
        internal bool IsAtMaxTilt;
        internal int NormalPouredCount;
        internal bool CanToggleFrame;
        internal bool CanSwitchToStamp;
        internal bool CanStartPress;
        internal string HeadName;
        internal float PressSpeed;
        internal float MinimumGap;
        internal bool CanCycleGap;
        internal bool SheetReturnBlocked;
        internal bool HasCastSession;
        internal bool IsReleasing;
        internal bool IsPressed;
        internal bool HasReleasedImprint;
        internal bool CanReleaseHead;
        internal bool CanRaiseHead;
        internal bool CanFinishPiece;
        internal bool CanPaintFinishedPiece;
        internal bool CanReset;
        internal string ReleaseSolidification;
        internal float? ReleaseTemperatureCeiling;
        internal float? PouredTemperature;
        internal bool BlendingHasAvailableLots;
        internal string BlendingNextActionLine;
        internal int BlendingSelectedLotCount;
        internal decimal BlendingSelectedGrams;
        internal bool CanUndoBlendingSelection;
        internal bool CanExecuteManualBlend;
        internal string BlendingStatusMessage;
        internal WaxBlendingResultPreview BlendingPreview;
        internal IReadOnlyList<WaxPlayUiBlendingLotItem> BlendingLots;
        internal IReadOnlyList<WaxBlendingMaterialItem> BlendingSelectedMaterials;
        internal IReadOnlyList<WaxPlayUiBlendingShapeItem> BlendingShapes;
    }

    // 項目366：アトリエ実プレイ用 Canvas UI の土台（実行時生成・工程連動パネル・常時表示最小HUD）。
    // 進行ロジックは持たず、既存の WaxWorkFlow / WaxOperationGuide / WaxFluidDemo 操作の呼び出し口だけを担う。
    internal sealed class WaxPlayCanvasUi : IDisposable
    {
        internal const string TrialSceneName = "WaxFluidTrial";
        internal const string CanvasObjectName = "AtelierPlayCanvas";
        internal const string EventSystemObjectName = "PlayUiEventSystem";
        internal const int MaxBlendingLotRows = 6;
        internal const string ProceedToMeltButtonLabel = "溶かすへ進む";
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

        private static readonly Color LimitNoticeBackgroundColor = new(0.36f, 0.22f, 0.08f, 0.94f);
        private static readonly Color LimitNoticeBorderColor = new(0.96f, 0.68f, 0.26f, 0.95f);
        private static readonly Color OutOfGamutTextColor = new(1.00f, 0.68f, 0.34f, 1.00f);
        private static readonly Color InGamutTextColor = new(0.72f, 0.90f, 0.72f, 1.00f);
        private static readonly Color BlendingCardBackgroundColor = new(0.15f, 0.16f, 0.20f, 0.92f);
        private static readonly Color LotCardNormalColor = new(0.19f, 0.21f, 0.26f, 0.96f);
        private static readonly Color LotCardHighlightColor = new(0.28f, 0.32f, 0.40f, 0.98f);
        private static readonly Color LotCardPressedColor = new(0.15f, 0.17f, 0.21f, 0.98f);
        private static readonly Color LotCardDisabledColor = new(0.14f, 0.14f, 0.16f, 0.65f);
        private static readonly Color SlotEmptyColor = new(0.15f, 0.16f, 0.19f, 0.90f);

        private sealed class LoadLotCardView
        {
            internal GameObject Root;
            internal Button Button;
            internal WaxUiLoadLotDragHandler DragHandler;
            internal RawImage ModelPreviewImage;
            internal Image SwatchImage;
            internal Text RemainingText;
            internal Text DetailText;
            internal Text ActionText;
            internal long LotId;
            internal string ShapeId;
            internal bool UsesModelPreview;
            internal Mesh SourceMesh;
            internal Color AppliedLinearColor;
            internal float AppliedSmoothness;
        }

        private readonly WaxPlayUiActions actions;
        private readonly WaxBeadThumbnailRenderer beadThumbnailRenderer;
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
        private readonly Text keyHintText;
        private readonly Button blendingNavButton;
        private readonly Text blendingNavButtonLabel;
        private readonly Button sitStandNavButton;
        private readonly Text sitStandNavButtonLabel;
        private readonly Button shopNavButton;
        private readonly Button resetNavButton;
        private readonly GameObject walkPromptRoot;
        private readonly Text walkPromptText;

        // ① 入れる（項目367：お着替え風の右側ドック選択パネル）
        private readonly RectTransform loadBeadsPanelRect;
        private readonly Image[] loadSpoonSlotImages = new Image[WaxBeadMelting.MaximumBeads];
        private readonly GameObject loadLimitNoticeObject;
        private readonly Text loadLimitNoticeText;
        private readonly GameObject loadRefillRow;
        private readonly Button loadRefillRedButton;
        private readonly Button loadRefillGoldButton;
        private readonly RectTransform loadLotGridContent;
        private readonly Text loadEmptyStockText;
        private readonly List<LoadLotCardView> loadLotCards = new();
        private readonly Button loadProceedToMeltButton;
        private readonly Text loadProceedToMeltLabel;
        private readonly GameObject loadDragGhostRoot;
        private readonly RectTransform loadDragGhostRect;
        private readonly Image loadDragGhostImage;
        private readonly Outline loadDragGhostOutline;
        private int visibleLoadLotCardCount;

        // ② 溶かす（項目371：実プレイでは加熱ボタンを廃止し、炉の上で自動加熱する）
        private readonly Button meltLoadOneButton;
        private readonly Button meltMoveToFurnaceButton;
        private readonly Button meltProceedToPourButton;
        private readonly Button meltStirButton;
        private readonly Text meltStirLabel;
        private readonly GameObject meltDragHintObject;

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
        private readonly Button pressSpeedButton;
        private readonly Button pressGapButton;
        private readonly Button pressFrameButton;
        private readonly Text pressFrameLabel;

        // ⑥ 外す
        private readonly Button releaseRaiseHeadButton;
        private readonly Button releaseRemoveFrameButton;
        private readonly Button releaseFinishPieceButton;

        private sealed class BlendingLotRowView
        {
            internal GameObject Root;
            internal Button ToggleButton;
            internal Text ToggleLabel;
            internal Image SwatchImage;
            internal Text TitleText;
            internal Text DetailText;
            internal GameObject ControlsRow;
            internal Button MinusButton;
            internal Text SelectedGramsText;
            internal Button PlusButton;
            internal Button FullButton;
            internal long LotId;
        }

        private sealed class BlendingSelectedRowView
        {
            internal GameObject Root;
            internal Image SwatchImage;
            internal Text Label;
        }

        private sealed class BlendingShapeButtonView
        {
            internal GameObject Root;
            internal Button Button;
            internal Text Label;
            internal string ShapeId;
        }

        // 調合（項目389：現在の状態・リアルタイム予測色・一行案内・確定と取り消し）
        private readonly RectTransform blendingPanelRect;
        private readonly Text blendingNextActionText;
        private readonly Text blendingStatusText;
        private readonly RectTransform blendingLotListContent;
        private readonly Text blendingEmptyLotsText;
        private readonly List<BlendingLotRowView> blendingLotRowViews = new();
        private readonly Text blendingStateHeaderText;
        private readonly RectTransform blendingSelectedListContent;
        private readonly Text blendingSelectedEmptyText;
        private readonly List<BlendingSelectedRowView> blendingSelectedRowViews = new();
        private readonly Image blendingPredictedSwatchImage;
        private readonly Text blendingPredictedColorNameText;
        private readonly Text blendingPredictedHexText;
        private readonly Text blendingPredictedGamutText;
        private readonly Text blendingPredictedDetailText;
        private readonly RectTransform blendingShapeButtonRow;
        private readonly List<BlendingShapeButtonView> blendingShapeButtonViews = new();
        private readonly Text blendingConfirmResultText;
        private readonly Button blendingUndoButton;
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
        internal int VisibleLoadLotCardCount => visibleLoadLotCardCount;
        internal bool IsLoadLimitNoticeVisible => loadLimitNoticeObject != null && loadLimitNoticeObject.activeSelf;
        internal string CurrentLoadLimitNoticeText => loadLimitNoticeText != null ? loadLimitNoticeText.text : string.Empty;
        internal string CurrentBlendingNextActionText => blendingNextActionText != null ? blendingNextActionText.text : string.Empty;
        internal string CurrentBlendingStateHeaderText => blendingStateHeaderText != null ? blendingStateHeaderText.text : string.Empty;
        internal string CurrentBlendingPredictedColorNameText => blendingPredictedColorNameText != null ? blendingPredictedColorNameText.text : string.Empty;
        internal string CurrentBlendingPredictedGamutText => blendingPredictedGamutText != null ? blendingPredictedGamutText.text : string.Empty;
        internal string CurrentBlendingConfirmResultText => blendingConfirmResultText != null ? blendingConfirmResultText.text : string.Empty;
        internal Button BlendingUndoButton => blendingUndoButton;
        internal Button BlendingClearButton => blendingClearButton;
        internal Button BlendingExecuteButton => blendingExecuteButton;
        internal Button LoadProceedToMeltButton => loadProceedToMeltButton;
        internal Button LoadRefillRedButton => loadRefillRedButton;
        internal Button LoadRefillGoldButton => loadRefillGoldButton;
        internal Button MeltMoveToFurnaceButton => meltMoveToFurnaceButton;
        internal Button MeltProceedToPourButton => meltProceedToPourButton;
        internal Button MeltStirButton => meltStirButton;
        internal string CurrentMeltStirButtonLabel => meltStirLabel != null ? meltStirLabel.text : string.Empty;
        internal string CurrentMeltStatusText => stepStatusTexts[(int)WaxAtelierGuideState.Melt] != null ? stepStatusTexts[(int)WaxAtelierGuideState.Melt].text : string.Empty;

        internal bool HasAnyEnlargedViewButtonInMeltPanel()
        {
            GameObject meltPanel = GetStepPanel(WaxAtelierGuideState.Melt);
            if (meltPanel == null) return false;
            Button[] buttons = meltPanel.GetComponentsInChildren<Button>(includeInactive: true);
            for (int i = 0; i < buttons.Length; i++)
            {
                Text[] texts = buttons[i].GetComponentsInChildren<Text>(includeInactive: true);
                for (int t = 0; t < texts.Length; t++)
                {
                    if (texts[t].text != null && texts[t].text.Contains("拡大表示"))
                        return true;
                }
            }
            return false;
        }

        internal bool HasAnyHeatingButtonInPlayCanvas()
        {
            if (canvasRoot == null) return false;
            Button[] buttons = canvasRoot.GetComponentsInChildren<Button>(includeInactive: true);
            for (int i = 0; i < buttons.Length; i++)
            {
                Text[] texts = buttons[i].GetComponentsInChildren<Text>(includeInactive: true);
                for (int t = 0; t < texts.Length; t++)
                {
                    string text = texts[t].text;
                    if (text != null && (text.Contains(WaxOperationGuide.StartHeatingButtonLabel) || text.Contains("加熱を止め")))
                        return true;
                }
            }
            return false;
        }

        internal bool TryGetLoadLotCard(
            int index,
            out long lotId,
            out Button button,
            out string remainingText,
            out string detailText)
        {
            if (index >= 0 && index < visibleLoadLotCardCount && index < loadLotCards.Count)
            {
                LoadLotCardView card = loadLotCards[index];
                lotId = card.LotId;
                button = card.Button;
                remainingText = card.RemainingText != null ? card.RemainingText.text : string.Empty;
                detailText = card.DetailText != null ? card.DetailText.text : string.Empty;
                return true;
            }
            lotId = 0;
            button = null;
            remainingText = string.Empty;
            detailText = string.Empty;
            return false;
        }

        internal bool TryGetLoadLotCardVisual(
            int index,
            out long lotId,
            out string shapeId,
            out bool usesModelPreview,
            out Texture2D previewTexture,
            out Mesh sourceMesh,
            out Color appliedLinearColor,
            out float appliedSmoothness,
            out bool swatchFallbackVisible,
            out Color swatchColor)
        {
            if (index >= 0 && index < visibleLoadLotCardCount && index < loadLotCards.Count)
            {
                LoadLotCardView card = loadLotCards[index];
                lotId = card.LotId;
                shapeId = card.ShapeId ?? WaxShopCatalog.ShapeId;
                usesModelPreview = card.UsesModelPreview
                    && card.ModelPreviewImage != null
                    && card.ModelPreviewImage.gameObject.activeSelf;
                previewTexture = card.ModelPreviewImage != null
                    ? card.ModelPreviewImage.texture as Texture2D
                    : null;
                sourceMesh = card.SourceMesh;
                appliedLinearColor = card.AppliedLinearColor;
                appliedSmoothness = card.AppliedSmoothness;
                swatchFallbackVisible = card.SwatchImage != null && card.SwatchImage.gameObject.activeSelf;
                swatchColor = card.SwatchImage != null ? card.SwatchImage.color : Color.clear;
                return true;
            }
            lotId = 0;
            shapeId = string.Empty;
            usesModelPreview = false;
            previewTexture = null;
            sourceMesh = null;
            appliedLinearColor = Color.clear;
            appliedSmoothness = 0f;
            swatchFallbackVisible = false;
            swatchColor = Color.clear;
            return false;
        }

        internal bool ClickLoadLotCard(long lotId)
        {
            for (int i = 0; i < visibleLoadLotCardCount && i < loadLotCards.Count; i++)
            {
                LoadLotCardView card = loadLotCards[i];
                if (card.LotId != lotId || card.Button == null || !card.Button.interactable || !card.Root.activeSelf)
                    continue;
                card.Button.onClick.Invoke();
                return true;
            }
            return false;
        }

        internal bool HasAnyBulkLoadButtonInLoadPanel()
        {
            if (loadBeadsPanelRect == null) return false;
            Button[] buttons = loadBeadsPanelRect.GetComponentsInChildren<Button>(includeInactive: true);
            for (int i = 0; i < buttons.Length; i++)
            {
                Text[] texts = buttons[i].GetComponentsInChildren<Text>(includeInactive: true);
                for (int t = 0; t < texts.Length; t++)
                {
                    if (texts[t].text != null && texts[t].text.Contains("まとめて"))
                        return true;
                }
            }
            return false;
        }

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

        internal WaxPlayCanvasUi(
            Transform parent,
            WaxPlayUiActions actions,
            WaxBeadThumbnailRenderer beadThumbnailRenderer = null)
        {
            this.actions = actions ?? new WaxPlayUiActions();
            this.beadThumbnailRenderer = beadThumbnailRenderer;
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
                out keyHintText,
                out blendingNavButton,
                out blendingNavButtonLabel,
                out sitStandNavButton,
                out sitStandNavButtonLabel,
                out shopNavButton,
                out resetNavButton);

            walkPromptRoot = CreateWalkPromptBox(canvasRoot.transform, out walkPromptText);

            // 左下 工程パネル領域（②溶かす以降・調合）
            stepPanelAreaRect = CreateStepPanelArea(canvasRoot.transform);

            // ① 入れる（項目367：右側ドックのお着替え風選択パネル）
            loadBeadsPanelRect = CreateLoadBeadsDressUpPanel(
                canvasRoot.transform,
                out stepStatusTexts[(int)WaxAtelierGuideState.LoadBeads],
                out loadLimitNoticeObject,
                out loadLimitNoticeText,
                out loadRefillRow,
                out loadRefillRedButton,
                out loadRefillGoldButton,
                out loadLotGridContent,
                out loadEmptyStockText,
                out loadProceedToMeltButton,
                out loadProceedToMeltLabel);

            // ② 溶かす（項目371：実プレイでは加熱ボタンを廃止し、炉の上で自動加熱する）
            RectTransform meltBody = CreateStepPanel(WaxAtelierGuideState.Melt, out stepStatusTexts[(int)WaxAtelierGuideState.Melt]);
            meltMoveToFurnaceButton = CreateButton(meltBody, WaxOperationGuide.MoveToFurnaceButtonLabel, false, () => this.actions.MoveSpoonToFurnace?.Invoke(), out _);
            meltStirButton = CreateButton(meltBody, "混ぜる", false, () => this.actions.ToggleStirring?.Invoke(), out meltStirLabel);
            Text meltDragHint = CreateText(meltBody, "MeltDragHint", "スプーン内をドラッグして混ぜられます",
                15, FontStyle.Normal, AccentTextColor, TextAnchor.MiddleLeft);
            meltDragHintObject = meltDragHint.gameObject;
            meltDragHintObject.SetActive(false);
            meltLoadOneButton = CreateButton(meltBody, WaxOperationGuide.LoadSingleBeadButtonLabel, false, () => this.actions.LoadOneBead?.Invoke(), out _);
            meltProceedToPourButton = CreateButton(meltBody, WaxOperationGuide.ProceedToPourButtonLabel, true,
                () => this.actions.ProceedToPour?.Invoke(), out _);

            // ③ 注ぐ
            RectTransform pourBody = CreateStepPanel(WaxAtelierGuideState.Pour, out stepStatusTexts[(int)WaxAtelierGuideState.Pour]);
            CreateText(pourBody, "KeyboardHint", "E 長押しで傾ける　Q 長押しで戻す\nZ で水平に戻す",
                16, FontStyle.Normal, MainTextColor, TextAnchor.MiddleLeft);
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
            pressSpeedButton = CreateButton(pressBody, "押す速さを切り替える", false, () => this.actions.CyclePressSpeed?.Invoke(), out _);
            pressGapButton = CreateButton(pressBody, "押し深さ（最小隙間）を切り替える", false, () => this.actions.CycleGap?.Invoke(), out _);
            pressFrameButton = CreateButton(pressBody, WaxOperationGuide.PlaceFrameButtonLabel, false, () => this.actions.TogglePressFrame?.Invoke(), out pressFrameLabel);

            // ⑤ 冷やす
            CreateStepPanel(WaxAtelierGuideState.Cool, out stepStatusTexts[(int)WaxAtelierGuideState.Cool]);

            // ⑥ 外す
            RectTransform releaseBody = CreateStepPanel(WaxAtelierGuideState.Release, out stepStatusTexts[(int)WaxAtelierGuideState.Release]);
            releaseRaiseHeadButton = CreateButton(releaseBody, WaxOperationGuide.HeadRaiseButtonLabel, true, () => this.actions.RaiseHead?.Invoke(), out _);
            releaseRemoveFrameButton = CreateButton(releaseBody, WaxOperationGuide.RemoveFrameButtonLabel, false, () => this.actions.RemovePressFrame?.Invoke(), out _);
            releaseFinishPieceButton = CreateButton(releaseBody, WaxOperationGuide.FinishPieceButtonLabel, true, () => this.actions.FinishPiece?.Invoke(), out _);

            // 調合（項目389：ワイド専用パネル）
            blendingPanelRect = CreateBlendingPanel(
                canvasRoot.transform,
                out blendingNextActionText,
                out blendingStatusText,
                out blendingLotListContent,
                out blendingEmptyLotsText,
                out blendingStateHeaderText,
                out blendingSelectedListContent,
                out blendingSelectedEmptyText,
                out blendingPredictedSwatchImage,
                out blendingPredictedColorNameText,
                out blendingPredictedHexText,
                out blendingPredictedGamutText,
                out blendingPredictedDetailText,
                out blendingShapeButtonRow,
                out blendingConfirmResultText,
                out blendingUndoButton,
                out blendingClearButton,
                out blendingExecuteButton,
                out blendingExitButton);

            // 項目384：ロットカードからのドラッグ中にカーソルへ追従する小型見本（レイキャスト無効）。
            loadDragGhostRoot = new GameObject("LoadDragGhost", typeof(RectTransform), typeof(Image), typeof(Outline));
            loadDragGhostRoot.transform.SetParent(canvasRoot.transform, worldPositionStays: false);
            loadDragGhostRect = loadDragGhostRoot.GetComponent<RectTransform>();
            loadDragGhostRect.sizeDelta = new Vector2(34f, 34f);
            loadDragGhostImage = loadDragGhostRoot.GetComponent<Image>();
            loadDragGhostImage.raycastTarget = false;
            loadDragGhostOutline = loadDragGhostRoot.GetComponent<Outline>();
            loadDragGhostOutline.effectDistance = new Vector2(2f, -2f);
            loadDragGhostRoot.SetActive(false);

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
            if (loadBeadsPanelRect != null && loadBeadsPanelRect.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(loadBeadsPanelRect, screenPosition, null))
                return true;
            if (blendingPanelRect != null && blendingPanelRect.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(blendingPanelRect, screenPosition, null))
                return true;
            if (activePanelState != WaxAtelierGuideState.LoadBeads
                && activePanelState != WaxAtelierGuideState.Blending
                && stepPanelAreaRect != null
                && RectTransformUtility.RectangleContainsScreenPoint(stepPanelAreaRect, screenPosition, null))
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
            if (snapshot.IsStandingWalk)
            {
                for (int i = 0; i < stepPanels.Length; i++)
                {
                    if (stepPanels[i] != null && stepPanels[i].activeSelf)
                        stepPanels[i].SetActive(false);
                }
            }

            WaxAtelierGuideEntry guideEntry = WaxOperationGuide.GetAtelierGuide(state);
            SetTextIfChanged(stepNameText, snapshot.IsStandingWalk
                ? $"{WaxRoomLayout.WorkshopDisplayName}（歩行）"
                : $"工程：{guideEntry.StateLabel}");
            SetTextIfChanged(moneyText, $"所持金：{snapshot.MoneyYen:N0}円");
            SetTextIfChanged(dayText, $"{snapshot.DayIndex}日目");

            string nextLine = snapshot.IsStandingWalk
                ? $"{WaxRoomLayout.WorkshopDisplayName}内を歩行中：机に近づいて E / F で座る｜左壁の扉に近づいて F で{WaxRoomLayout.SalesFloorDisplayName}へ移動"
                : snapshot.IsBlendingActive
                ? (!string.IsNullOrEmpty(snapshot.BlendingNextActionLine)
                    ? snapshot.BlendingNextActionLine
                    : WaxOperationGuide.FormatAtelierNextAction(WaxAtelierGuideState.Blending))
                : snapshot.WorkStep == WaxWorkStep.LoadBeads && snapshot.IsSpoonAtLimit
                    ? $"次の操作：上限（{snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒）に達しました（［{ProceedToMeltButtonLabel}］を押して溶かす工程へ進む）"
                    : snapshot.WorkStep == WaxWorkStep.LoadBeads && snapshot.LoadedBeadCount > 0
                        ? $"次の操作：さらに1粒ずつ入れるか、［{ProceedToMeltButtonLabel}］を押して溶かす工程へ進む（現在 {snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒）"
                        : WaxOperationGuide.FormatPlayNextAction(snapshot);
            SetTextIfChanged(nextActionText, nextLine);
            SetTextIfChanged(keyHintText, state == WaxAtelierGuideState.LoadBeads && snapshot.CanPaintFinishedPiece
                ? "F12：道具・装飾で色塗り" : "F12：製作用UI");

            SetTextIfChanged(blendingNavButtonLabel, snapshot.IsBlendingActive ? "作業場へ戻る" : "調合");
            blendingNavButton.interactable = true;
            if (sitStandNavButton != null)
            {
                sitStandNavButton.gameObject.SetActive(snapshot.CanSitOrStand);
                SetTextIfChanged(sitStandNavButtonLabel, snapshot.IsStandingWalk ? "机に座る" : "立ち上がる");
            }
            if (walkPromptRoot != null)
            {
                bool showWalkPrompt = snapshot.IsStandingWalk && !string.IsNullOrEmpty(snapshot.WalkPromptText);
                if (walkPromptRoot.activeSelf != showWalkPrompt)
                    walkPromptRoot.SetActive(showWalkPrompt);
                if (showWalkPrompt)
                    SetTextIfChanged(walkPromptText, snapshot.WalkPromptText);
            }
            shopNavButton.gameObject.SetActive(snapshot.CanGoToShop);
            resetNavButton.interactable = snapshot.CanReset;

            // ① 入れる（項目367：お着替え風選択パネル・1回押し＝1粒）
            bool canLoadOne = snapshot.HasLoadableTrayLot && snapshot.CanLoadMoreBeads && !snapshot.IsSpoonAtLimit;
            SyncLoadBeadsPanel(snapshot, canLoadOne);

            // ② 溶かす（項目371：自動加熱）
            if (state == WaxAtelierGuideState.Melt)
                SetTextIfChanged(stepStatusTexts[(int)state], MeltStatus(snapshot));
            meltLoadOneButton.interactable = canLoadOne;
            meltProceedToPourButton.interactable = snapshot.IsMeltingMode;
            meltMoveToFurnaceButton.interactable = snapshot.IsMeltingMode && !snapshot.IsSpoonMoving
                && !snapshot.IsSpoonOverFurnace && snapshot.SpoonTiltDegrees <= 0f;
            meltStirButton.interactable = snapshot.IsMeltingMode && !snapshot.IsSpoonMoving;
            SetTextIfChanged(meltStirLabel, snapshot.IsStirring ? "混ぜるのを止める" : "混ぜる");
            if (meltDragHintObject != null && meltDragHintObject.activeSelf != snapshot.IsHeatingCloseupActive)
                meltDragHintObject.SetActive(snapshot.IsHeatingCloseupActive);

            // ③ 注ぐ
            if (state == WaxAtelierGuideState.Pour)
                SetTextIfChanged(stepStatusTexts[(int)state], PourStatus(snapshot));
            pourMoveToWorkButton.interactable = snapshot.IsMeltingMode && !snapshot.IsSpoonMoving && !snapshot.IsSpoonAtWork && snapshot.SpoonTiltDegrees <= 0f;
            pourTiltIncreaseButton.interactable = snapshot.CanTiltSpoon && !snapshot.IsAtMaxTilt;
            pourTiltDecreaseButton.interactable = snapshot.CanTiltSpoon && snapshot.SpoonTiltDegrees > 0f;
            pourLevelButton.interactable = snapshot.CanTiltSpoon && snapshot.SpoonTiltDegrees > 0f;
            pourFrameButton.interactable = snapshot.CanToggleFrame;
            SetTextIfChanged(pourFrameLabel, snapshot.FramePlaced ? WaxOperationGuide.RemoveFrameButtonLabel : WaxOperationGuide.PlaceFrameButtonLabel);

            // ④ 押す
            if (state == WaxAtelierGuideState.Press)
                SetTextIfChanged(stepStatusTexts[(int)state], PressStatus(snapshot));
            pressContinuePourGroup.SetActive(snapshot.IsMeltingMode);
            pressTiltIncreaseButton.interactable = snapshot.IsMeltingMode && snapshot.CanTiltSpoon && !snapshot.IsAtMaxTilt;
            pressLevelButton.interactable = snapshot.IsMeltingMode && snapshot.CanTiltSpoon && snapshot.SpoonTiltDegrees > 0f;
            pressSwitchToStampButton.interactable = snapshot.CanSwitchToStamp;
            pressStartButton.interactable = snapshot.CanStartPress;
            pressSpeedButton.interactable = snapshot.CanStartPress;
            pressGapButton.gameObject.SetActive(!snapshot.IsMeltingMode);
            pressGapButton.interactable = snapshot.CanCycleGap;
            pressFrameButton.interactable = snapshot.CanToggleFrame;
            SetTextIfChanged(pressFrameLabel, snapshot.FramePlaced ? WaxOperationGuide.RemoveFrameButtonLabel : WaxOperationGuide.PlaceFrameButtonLabel);

            // ⑤ 冷やす
            if (state == WaxAtelierGuideState.Cool)
                SetTextIfChanged(stepStatusTexts[(int)state], CoolStatus(snapshot));

            // ⑥ 外す
            if (state == WaxAtelierGuideState.Release)
                SetTextIfChanged(stepStatusTexts[(int)state], ReleaseStatus(snapshot));
            releaseRaiseHeadButton.interactable = snapshot.CanReleaseHead && snapshot.CanRaiseHead;
            releaseRemoveFrameButton.gameObject.SetActive(snapshot.FramePlaced);
            releaseRemoveFrameButton.interactable = snapshot.FramePlaced && snapshot.CanToggleFrame;
            releaseFinishPieceButton.interactable = snapshot.CanFinishPiece;

            // 調合（項目389）
            SyncBlendingPanel(snapshot);
        }

        private static string MeltStatus(WaxPlayUiSnapshot snapshot)
        {
            string state;
            if (!snapshot.IsMeltingMode) state = "スプーンを使う工程で炉へ移動できます。";
            else if (snapshot.IsSpoonMoving) state = "スプーン移動中…";
            else if (snapshot.AllSpoonWaxMelted) state = "全て溶けました。引き続き混ぜられます。";
            else if (snapshot.IsHeating) state = "自動加熱中（炉の上）";
            else if (snapshot.IsSpoonOverFurnace) state = "炉の上で自動加熱を待っています。";
            else if (snapshot.SpoonTiltDegrees > 0f) state = "炉へ移動するにはスプーンを水平に戻してください。";
            else state = "炉へ移動すると自動で加熱が始まります。";

            string stock = snapshot.IsSpoonAtLimit ? "（上限）"
                : !snapshot.HasLoadableTrayLot ? "（追加できる在庫なし）"
                : !snapshot.CanLoadMoreBeads ? "（スプーンに追加できません）" : "";
            return $"{state}\nスプーン {snapshot.SpoonTemperature:F1}℃　溶融 {snapshot.MeltFraction:P1}"
                + $"\n投入 {snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒{stock}";
        }

        private static string PourStatus(WaxPlayUiSnapshot snapshot)
        {
            string state;
            if (!snapshot.IsMeltingMode) state = "押印に切り替えたため注げません。";
            else if (snapshot.IsSpoonMoving) state = "スプーン移動中…";
            else if (snapshot.IsSpoonOverFurnace) state = snapshot.AllSpoonWaxMelted
                ? "全て溶けました。作業場所へ移動して注ぎます。"
                : "作業場所へ移動すると傾けられます。";
            else if (!snapshot.CanTiltSpoon) state = "スプーンを傾けられる位置まで移動してください。";
            else if (snapshot.IsAtMaxTilt) state = "傾きは上限です。Q または Z で戻せます。";
            else if (snapshot.SpoonTiltDegrees <= 0f) state = "水平です。E を長押しして注ぎます。";
            else if (!snapshot.IsSpoonAtWork) state = "移動するには Z で水平に戻してください。";
            else state = "作業場所で注いでいます。";
            return $"傾き {snapshot.SpoonTiltDegrees:F1}°　注ぎ済み {snapshot.NormalPouredCount}粒子\n{state}";
        }

        private static string PressStatus(WaxPlayUiSnapshot snapshot)
        {
            string state;
            if (snapshot.IsPressed) state = "ヘッドを押しています。";
            else if (snapshot.IsReleasing) state = "ヘッドを上げています。";
            else if (snapshot.IsMeltingMode && snapshot.HasCastSession) state = "型への注ぎを終えてください。";
            else if (snapshot.IsMeltingMode && snapshot.SheetReturnBlocked) state = "シートを戻せるまで押印に切り替えられません。";
            else if (snapshot.IsMeltingMode && !snapshot.CanStartPress) state = "ワックスを作業場所に注いでください。";
            else if (snapshot.IsMeltingMode) state = $"注ぎ済み {snapshot.NormalPouredCount}粒子。続けて注ぐこともできます。";
            else if (!snapshot.CanStartPress) state = "押印するワックスとシートの準備を確認してください。";
            else if (!snapshot.CanCycleGap) state = "シートを戻せるまで押し深さを変更できません。";
            else state = "ヘッドを押せます。";

            string gap = snapshot.IsMeltingMode ? "押印試験で深さを変更" : $"最小隙間 {snapshot.MinimumGap:F1}mm";
            return $"装備中のヘッド {snapshot.HeadName}\n押す速さ {snapshot.PressSpeed:F0}mm/s　{gap}\n{state}";
        }

        private static string CoolStatus(WaxPlayUiSnapshot snapshot)
        {
            string temperature = snapshot.PouredTemperature.HasValue ? $"{snapshot.PouredTemperature:F1}℃" : "計測待ち";
            if (snapshot.ReleaseTemperatureCeiling.HasValue)
                temperature += $"（目安 {snapshot.ReleaseTemperatureCeiling:F0}℃以下）";
            string state = snapshot.CanReleaseHead ? "外せるようになりました。「外す」へ進みます。"
                : "ヘッドを下げたまま、外せるまで待ちます。";
            return $"プール平均温度 {temperature}\n{snapshot.ReleaseSolidification}\n{state}";
        }

        private static string ReleaseStatus(WaxPlayUiSnapshot snapshot)
        {
            if (snapshot.IsPressed)
            {
                if (!snapshot.CanReleaseHead) return $"まだ冷えていません。\n{snapshot.ReleaseSolidification}";
                return snapshot.CanRaiseHead ? "ヘッドを外せます。" : "押印が終わるまで待ってください。";
            }
            if (snapshot.IsReleasing) return "ヘッドを上げています。";
            if (snapshot.FramePlaced && snapshot.CanToggleFrame) return "ヘッドを外しました。フレームを外してください。";
            if (snapshot.CanFinishPiece) return "ヘッドを外しました。完成品を確定できます。";
            if (snapshot.SheetReturnBlocked) return "シートを戻せるまで完成品を確定できません。";
            return "完成品として確定できる刻印がありません。";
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
            out Text keyHintOut,
            out Button blendingBtn,
            out Text blendingLabel,
            out Button sitStandBtn,
            out Text sitStandLabel,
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
            sitStandBtn = CreateCompactButton(rowObj.transform, "立ち上がる", 120f, () => actions.ToggleSitStand?.Invoke(), out sitStandLabel);
            sitStandBtn.gameObject.SetActive(false);
            shopBtn = CreateCompactButton(rowObj.transform, "ショップ", 120f, () => actions.GoToShop?.Invoke(), out _);
            resetBtn = CreateCompactButton(rowObj.transform, "リセット", 110f, () => actions.ResetTrial?.Invoke(), out _);

            keyHintOut = CreateText(rowObj.transform, "KeyHint", "F12：製作用UI", 15, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleRight);
            SetLayoutMinWidth(keyHintOut.gameObject, 160f);

            // 2行目：次にやることの案内文（項目342準拠）
            nextOut = CreateText(barObj.transform, "NextAction", string.Empty, 17, FontStyle.Normal, MainTextColor, TextAnchor.MiddleLeft);
            nextOut.horizontalOverflow = HorizontalWrapMode.Wrap;
            nextOut.verticalOverflow = VerticalWrapMode.Overflow;
            var nextElem = nextOut.gameObject.AddComponent<LayoutElement>();
            nextElem.preferredHeight = 44f;

            return rect;
        }

        private GameObject CreateWalkPromptBox(Transform parent, out Text promptText)
        {
            var boxObj = new GameObject("WalkPromptBox", typeof(RectTransform), typeof(Image), typeof(Outline));
            boxObj.transform.SetParent(parent, worldPositionStays: false);
            var rect = boxObj.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, 36f);
            rect.sizeDelta = new Vector2(520f, 52f);

            var bg = boxObj.GetComponent<Image>();
            bg.color = HudBackgroundColor;
            var outline = boxObj.GetComponent<Outline>();
            outline.effectColor = PanelBorderColor;
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            promptText = CreateText(boxObj.transform, "WalkPromptText", string.Empty, 19, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleCenter);
            var textRect = promptText.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(14f, 6f);
            textRect.offsetMax = new Vector2(-14f, -6f);
            promptText.raycastTarget = false;
            boxObj.SetActive(false);
            return boxObj;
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

        private RectTransform CreateLoadBeadsDressUpPanel(
            Transform parent,
            out Text statusText,
            out GameObject limitNoticeObj,
            out Text limitNoticeTextOut,
            out GameObject refillRow,
            out Button refillRed,
            out Button refillGold,
            out RectTransform gridContentRect,
            out Text emptyStockTextOut,
            out Button proceedButton,
            out Text proceedLabel)
        {
            int index = (int)WaxAtelierGuideState.LoadBeads;
            var panelObj = new GameObject(
                StepPanelObjectNames[index],
                typeof(RectTransform),
                typeof(Image),
                typeof(Outline),
                typeof(VerticalLayoutGroup));
            panelObj.transform.SetParent(parent, worldPositionStays: false);

            var rect = panelObj.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.offsetMin = new Vector2(-520f, 24f);
            rect.offsetMax = new Vector2(-24f, -126f);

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

            Text heading = CreateText(
                panelObj.transform, "Heading", "① 入れる　ワックス選択", 24, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleLeft);
            heading.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;

            statusText = CreateText(
                panelObj.transform, "Status", string.Empty, 16, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleLeft);
            statusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

            // スプーン内スロット（最大8粒の色チップ）
            var slotRowObj = new GameObject("SpoonSlots", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            slotRowObj.transform.SetParent(panelObj.transform, worldPositionStays: false);
            slotRowObj.GetComponent<LayoutElement>().preferredHeight = 26f;
            var slotRowLayout = slotRowObj.GetComponent<HorizontalLayoutGroup>();
            slotRowLayout.spacing = 6f;
            slotRowLayout.childAlignment = TextAnchor.MiddleLeft;
            slotRowLayout.childControlWidth = false;
            slotRowLayout.childControlHeight = false;
            slotRowLayout.childForceExpandWidth = false;
            slotRowLayout.childForceExpandHeight = false;
            for (int i = 0; i < loadSpoonSlotImages.Length; i++)
            {
                var slotObj = new GameObject($"Slot_{i + 1}", typeof(RectTransform), typeof(Image), typeof(Outline));
                slotObj.transform.SetParent(slotRowObj.transform, worldPositionStays: false);
                var slotRect = slotObj.GetComponent<RectTransform>();
                slotRect.sizeDelta = new Vector2(24f, 24f);
                var slotImage = slotObj.GetComponent<Image>();
                slotImage.color = SlotEmptyColor;
                var slotOutline = slotObj.GetComponent<Outline>();
                slotOutline.effectColor = PanelBorderColor;
                slotOutline.effectDistance = new Vector2(1f, -1f);
                loadSpoonSlotImages[i] = slotImage;
            }

            // 上限通知バナー
            limitNoticeObj = new GameObject("LimitNotice", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            limitNoticeObj.transform.SetParent(panelObj.transform, worldPositionStays: false);
            limitNoticeObj.GetComponent<Image>().color = LimitNoticeBackgroundColor;
            var noticeOutline = limitNoticeObj.GetComponent<Outline>();
            noticeOutline.effectColor = LimitNoticeBorderColor;
            noticeOutline.effectDistance = new Vector2(1.5f, -1.5f);
            var noticeLayout = limitNoticeObj.GetComponent<VerticalLayoutGroup>();
            noticeLayout.padding = new RectOffset(12, 12, 8, 8);
            noticeLayout.childControlWidth = true;
            noticeLayout.childControlHeight = true;
            noticeLayout.childForceExpandWidth = true;
            noticeLayout.childForceExpandHeight = false;
            limitNoticeTextOut = CreateText(
                limitNoticeObj.transform, "LimitNoticeText", string.Empty, 15, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleLeft);
            limitNoticeObj.SetActive(false);

            refillRow = new GameObject("FreeRefill", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            refillRow.transform.SetParent(panelObj.transform, worldPositionStays: false);
            var refillLayout = refillRow.GetComponent<HorizontalLayoutGroup>();
            refillLayout.spacing = 10f;
            refillLayout.childControlWidth = true;
            refillLayout.childControlHeight = true;
            refillLayout.childForceExpandWidth = true;
            refillLayout.childForceExpandHeight = false;
            refillRed = CreateButton(refillRow.transform, "無料補充（赤）", false,
                () => actions.FreeRefill?.Invoke("red"), out _);
            refillGold = CreateButton(refillRow.transform, "無料補充（金）", false,
                () => actions.FreeRefill?.Invoke("gold"), out _);
            refillRow.SetActive(false);

            // スクロール可能な2列お着替え風グリッド
            var scrollObj = new GameObject("LotScrollView", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
            scrollObj.transform.SetParent(panelObj.transform, worldPositionStays: false);
            var scrollElem = scrollObj.GetComponent<LayoutElement>();
            scrollElem.flexibleHeight = 1f;
            scrollElem.minHeight = 200f;
            scrollObj.GetComponent<Image>().color = new Color(0.08f, 0.08f, 0.10f, 0.45f);

            var viewportObj = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
            viewportObj.transform.SetParent(scrollObj.transform, worldPositionStays: false);
            var viewportRect = viewportObj.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            viewportObj.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f);

            var contentObj = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            contentObj.transform.SetParent(viewportObj.transform, worldPositionStays: false);
            gridContentRect = contentObj.GetComponent<RectTransform>();
            gridContentRect.anchorMin = new Vector2(0f, 1f);
            gridContentRect.anchorMax = new Vector2(1f, 1f);
            gridContentRect.pivot = new Vector2(0.5f, 1f);
            gridContentRect.anchoredPosition = Vector2.zero;
            gridContentRect.sizeDelta = Vector2.zero;

            var gridLayout = contentObj.GetComponent<GridLayoutGroup>();
            gridLayout.padding = new RectOffset(10, 10, 10, 10);
            gridLayout.cellSize = new Vector2(212f, 114f);
            gridLayout.spacing = new Vector2(10f, 10f);
            gridLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            gridLayout.constraintCount = 2;
            gridLayout.childAlignment = TextAnchor.UpperLeft;

            var contentFitter = contentObj.GetComponent<ContentSizeFitter>();
            contentFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scrollRect = scrollObj.GetComponent<ScrollRect>();
            scrollRect.viewport = viewportRect;
            scrollRect.content = gridContentRect;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 28f;

            emptyStockTextOut = CreateText(
                scrollObj.transform, "EmptyStock", "投入できるワックス在庫がありません。", 16, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleCenter);
            var emptyRect = emptyStockTextOut.GetComponent<RectTransform>();
            emptyRect.anchorMin = Vector2.zero;
            emptyRect.anchorMax = Vector2.one;
            emptyRect.offsetMin = new Vector2(16f, 16f);
            emptyRect.offsetMax = new Vector2(-16f, -16f);
            emptyStockTextOut.gameObject.SetActive(false);

            // フッタ：「溶かすへ進む」
            proceedButton = CreateButton(
                panelObj.transform,
                ProceedToMeltButtonLabel,
                true,
                () => actions.ProceedToMelt?.Invoke(),
                out proceedLabel,
                height: 46f,
                fontSize: 18);

            stepPanels[index] = panelObj;
            panelObj.SetActive(false);
            return rect;
        }

        private LoadLotCardView CreateLoadLotCard()
        {
            var cardObj = new GameObject("LoadLotCard", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cardObj.transform.SetParent(loadLotGridContent, worldPositionStays: false);

            var bg = cardObj.GetComponent<Image>();
            bg.color = Color.white;
            var outline = cardObj.GetComponent<Outline>();
            outline.effectColor = PanelBorderColor;
            outline.effectDistance = new Vector2(1f, -1f);

            var button = cardObj.GetComponent<Button>();
            button.targetGraphic = bg;
            var colors = button.colors;
            colors.normalColor = LotCardNormalColor;
            colors.highlightedColor = LotCardHighlightColor;
            colors.pressedColor = LotCardPressedColor;
            colors.selectedColor = LotCardHighlightColor;
            colors.disabledColor = LotCardDisabledColor;
            colors.fadeDuration = 0.06f;
            button.colors = colors;

            var card = new LoadLotCardView
            {
                Root = cardObj,
                Button = button,
            };
            button.onClick.AddListener(() =>
            {
                if (card.DragHandler != null && card.DragHandler.ConsumeClickSuppression()) return;
                if (card.LotId != 0)
                    actions.LoadOneBeadFromLot?.Invoke(card.LotId);
            });

            var dragHandler = cardObj.AddComponent<WaxUiLoadLotDragHandler>();
            dragHandler.Bind(
                button,
                () => card.LotId,
                (lotId, pos) => actions.BeginLoadLotDrag?.Invoke(lotId, pos),
                (lotId, pos) => actions.UpdateLoadLotDrag?.Invoke(lotId, pos),
                (lotId, pos) => actions.EndLoadLotDrag?.Invoke(lotId, pos),
                () => actions.CancelLoadLotDrag?.Invoke());
            card.DragHandler = dragHandler;

            // 項目388：左上のプレビュー枠に粒3Dモデルのサムネイルを表示（失敗時は従来の色スウォッチへフォールバック）。
            var previewSlotObj = new GameObject("PreviewSlot", typeof(RectTransform), typeof(Image), typeof(Outline));
            previewSlotObj.transform.SetParent(cardObj.transform, worldPositionStays: false);
            var previewSlotRect = previewSlotObj.GetComponent<RectTransform>();
            previewSlotRect.anchorMin = new Vector2(0f, 1f);
            previewSlotRect.anchorMax = new Vector2(0f, 1f);
            previewSlotRect.pivot = new Vector2(0f, 1f);
            previewSlotRect.anchoredPosition = new Vector2(10f, -10f);
            previewSlotRect.sizeDelta = new Vector2(72f, 72f);
            var previewSlotBg = previewSlotObj.GetComponent<Image>();
            previewSlotBg.color = new Color(0.08f, 0.09f, 0.12f, 0.72f);
            previewSlotBg.raycastTarget = false;
            var previewSlotOutline = previewSlotObj.GetComponent<Outline>();
            previewSlotOutline.effectColor = new Color(1f, 1f, 1f, 0.22f);
            previewSlotOutline.effectDistance = new Vector2(1f, -1f);

            var modelPreviewObj = new GameObject("ModelPreview", typeof(RectTransform), typeof(RawImage));
            modelPreviewObj.transform.SetParent(previewSlotObj.transform, worldPositionStays: false);
            var modelPreviewRect = modelPreviewObj.GetComponent<RectTransform>();
            modelPreviewRect.anchorMin = Vector2.zero;
            modelPreviewRect.anchorMax = Vector2.one;
            modelPreviewRect.offsetMin = new Vector2(2f, 2f);
            modelPreviewRect.offsetMax = new Vector2(-2f, -2f);
            var modelPreviewImage = modelPreviewObj.GetComponent<RawImage>();
            modelPreviewImage.color = Color.white;
            modelPreviewImage.raycastTarget = false;
            modelPreviewObj.SetActive(false);
            card.ModelPreviewImage = modelPreviewImage;

            // フォールバック用色スウォッチ（GLB 読み込み中・失敗時・サムネイル生成器未指定時）
            var swatchObj = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(Outline));
            swatchObj.transform.SetParent(previewSlotObj.transform, worldPositionStays: false);
            var swatchRect = swatchObj.GetComponent<RectTransform>();
            swatchRect.anchorMin = new Vector2(0.5f, 0.5f);
            swatchRect.anchorMax = new Vector2(0.5f, 0.5f);
            swatchRect.pivot = new Vector2(0.5f, 0.5f);
            swatchRect.anchoredPosition = Vector2.zero;
            swatchRect.sizeDelta = new Vector2(44f, 44f);
            var swatchImage = swatchObj.GetComponent<Image>();
            swatchImage.raycastTarget = false;
            var swatchOutline = swatchObj.GetComponent<Outline>();
            swatchOutline.effectColor = new Color(1f, 1f, 1f, 0.35f);
            swatchOutline.effectDistance = new Vector2(1f, -1f);
            card.SwatchImage = swatchImage;

            Text remainingText = CreateText(cardObj.transform, "Remaining", string.Empty, 17, FontStyle.Bold, MainTextColor, TextAnchor.MiddleLeft);
            var remRect = remainingText.GetComponent<RectTransform>();
            remRect.anchorMin = new Vector2(0f, 1f);
            remRect.anchorMax = new Vector2(1f, 1f);
            remRect.pivot = new Vector2(0f, 1f);
            remRect.offsetMin = new Vector2(90f, -38f);
            remRect.offsetMax = new Vector2(-10f, -10f);
            remainingText.raycastTarget = false;
            card.RemainingText = remainingText;

            Text detailText = CreateText(cardObj.transform, "Detail", string.Empty, 13, FontStyle.Normal, MutedTextColor, TextAnchor.UpperLeft);
            var detailRect = detailText.GetComponent<RectTransform>();
            detailRect.anchorMin = new Vector2(0f, 0f);
            detailRect.anchorMax = new Vector2(1f, 1f);
            detailRect.offsetMin = new Vector2(90f, 30f);
            detailRect.offsetMax = new Vector2(-10f, -40f);
            detailText.raycastTarget = false;
            card.DetailText = detailText;

            Text actionText = CreateText(cardObj.transform, "Action", "＋1粒入れる", 14, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleRight);
            var actRect = actionText.GetComponent<RectTransform>();
            actRect.anchorMin = new Vector2(0f, 0f);
            actRect.anchorMax = new Vector2(1f, 0f);
            actRect.pivot = new Vector2(0.5f, 0f);
            actRect.offsetMin = new Vector2(12f, 6f);
            actRect.offsetMax = new Vector2(-12f, 28f);
            actionText.raycastTarget = false;
            card.ActionText = actionText;

            loadLotCards.Add(card);
            return card;
        }

        internal void SetLoadDragGhost(bool visible, Vector2 screenPosition, Color swatchColor, bool validDropTarget)
        {
            if (loadDragGhostRoot == null || loadDragGhostRect == null || loadDragGhostImage == null) return;
            if (!visible || !IsVisible)
            {
                if (loadDragGhostRoot.activeSelf) loadDragGhostRoot.SetActive(false);
                return;
            }
            var canvasRect = canvasRoot != null ? canvasRoot.GetComponent<RectTransform>() : null;
            if (canvasRect != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect, screenPosition, null, out Vector2 localPos))
            {
                loadDragGhostRect.anchoredPosition = localPos;
            }
            Color fill = swatchColor.gamma;
            fill.a = validDropTarget ? 0.92f : 0.45f;
            loadDragGhostImage.color = fill;
            if (loadDragGhostOutline != null)
                loadDragGhostOutline.effectColor = validDropTarget ? LimitNoticeBorderColor : new Color(0.85f, 0.25f, 0.22f, 0.9f);
            if (!loadDragGhostRoot.activeSelf) loadDragGhostRoot.SetActive(true);
            loadDragGhostRoot.transform.SetAsLastSibling();
        }

        private void SyncLoadBeadsPanel(WaxPlayUiSnapshot snapshot, bool canLoadOne)
        {
            string statusLine = snapshot.IsSpoonAtLimit
                ? $"スプーン：{snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒（上限・ドラッグで位置調整）"
                : snapshot.HasLoadableTrayLot
                    ? $"スプーン：{snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒（押し＝1粒／ドラッグ配置・調整）"
                    : $"スプーン：{snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒（在庫なし）";
            SetTextIfChanged(stepStatusTexts[(int)WaxAtelierGuideState.LoadBeads], statusLine);

            // スプーン内スロット色チップ
            int colorCount = snapshot.LoadedBeadColors != null ? snapshot.LoadedBeadColors.Count : 0;
            for (int i = 0; i < loadSpoonSlotImages.Length; i++)
            {
                Image slot = loadSpoonSlotImages[i];
                if (slot == null) continue;
                Color targetColor = i < colorCount ? snapshot.LoadedBeadColors[i].gamma : SlotEmptyColor;
                targetColor.a = i < colorCount ? 1f : SlotEmptyColor.a;
                if (slot.color != targetColor)
                    slot.color = targetColor;
            }

            // 上限通知バナー
            bool showLimit = snapshot.IsSpoonAtLimit;
            if (loadLimitNoticeObject.activeSelf != showLimit)
                loadLimitNoticeObject.SetActive(showLimit);
            if (showLimit)
            {
                SetTextIfChanged(
                    loadLimitNoticeText,
                    $"スプーン上限（{snapshot.LoadedBeadCount}/{snapshot.MaxBeadCount}粒）に達しました。これ以上追加できません。下の［{ProceedToMeltButtonLabel}］で次の工程へ進んでください。");
            }

            loadRefillRedButton.interactable = snapshot.CanRefillRed;
            loadRefillGoldButton.interactable = snapshot.CanRefillGold;
            loadRefillRedButton.gameObject.SetActive(snapshot.CanRefillRed);
            loadRefillGoldButton.gameObject.SetActive(snapshot.CanRefillGold);
            loadRefillRow.SetActive(snapshot.CanRefillRed || snapshot.CanRefillGold);

            // ロットカード一覧
            bool allowThumbnailRender = IsVisible
                && activePanelState == WaxAtelierGuideState.LoadBeads
                && !snapshot.IsStandingWalk
                && Event.current == null;
            int lotCount = snapshot.LoadableLots != null ? snapshot.LoadableLots.Count : 0;
            visibleLoadLotCardCount = lotCount;
            while (loadLotCards.Count < lotCount)
                CreateLoadLotCard();

            for (int i = 0; i < loadLotCards.Count; i++)
            {
                LoadLotCardView card = loadLotCards[i];
                if (i < lotCount)
                {
                    WaxPlayUiLoadLotItem item = snapshot.LoadableLots[i];
                    card.LotId = item.LotId;
                    card.ShapeId = item.ShapeId;
                    Color swatch = item.SwatchColor.gamma;
                    swatch.a = 1f;
                    if (card.SwatchImage.color != swatch)
                        card.SwatchImage.color = swatch;

                    bool hasModelPreview = beadThumbnailRenderer != null
                        && beadThumbnailRenderer.TryGetThumbnail(
                            item.ShapeId,
                            item.SwatchColor,
                            out WaxBeadThumbnailRenderer.ThumbnailResult thumbnail,
                            allowThumbnailRender);
                    if (hasModelPreview)
                    {
                        if (!ReferenceEquals(card.ModelPreviewImage.texture, thumbnail.Texture))
                            card.ModelPreviewImage.texture = thumbnail.Texture;
                        if (!card.ModelPreviewImage.gameObject.activeSelf)
                            card.ModelPreviewImage.gameObject.SetActive(true);
                        if (card.SwatchImage.gameObject.activeSelf)
                            card.SwatchImage.gameObject.SetActive(false);
                        card.UsesModelPreview = true;
                        card.SourceMesh = thumbnail.SourceMesh;
                        card.AppliedLinearColor = thumbnail.AppliedLinearColor;
                        card.AppliedSmoothness = thumbnail.AppliedSmoothness;
                    }
                    else
                    {
                        if (card.ModelPreviewImage.texture != null)
                            card.ModelPreviewImage.texture = null;
                        if (card.ModelPreviewImage.gameObject.activeSelf)
                            card.ModelPreviewImage.gameObject.SetActive(false);
                        if (!card.SwatchImage.gameObject.activeSelf)
                            card.SwatchImage.gameObject.SetActive(true);
                        card.UsesModelPreview = false;
                        card.SourceMesh = null;
                        card.AppliedLinearColor = Color.clear;
                        card.AppliedSmoothness = 0f;
                    }

                    SetTextIfChanged(card.RemainingText, $"残り {item.AvailableBeads}粒");
                    SetTextIfChanged(card.DetailText, $"{item.ShapeLabel} / {item.KindLabel}");
                    bool cardInteractable = canLoadOne && item.AvailableBeads >= 1;
                    card.Button.interactable = cardInteractable;
                    SetTextIfChanged(
                        card.ActionText,
                        snapshot.IsSpoonAtLimit ? "上限（追加不可）" : "＋1粒 / ドラッグ");
                    card.ActionText.color = cardInteractable ? AccentTextColor : MutedTextColor;
                    if (!card.Root.activeSelf)
                        card.Root.SetActive(true);
                }
                else
                {
                    card.LotId = 0;
                    card.ShapeId = null;
                    card.UsesModelPreview = false;
                    card.SourceMesh = null;
                    card.AppliedLinearColor = Color.clear;
                    card.AppliedSmoothness = 0f;
                    if (card.ModelPreviewImage.texture != null)
                        card.ModelPreviewImage.texture = null;
                    if (card.ModelPreviewImage.gameObject.activeSelf)
                        card.ModelPreviewImage.gameObject.SetActive(false);
                    if (!card.SwatchImage.gameObject.activeSelf)
                        card.SwatchImage.gameObject.SetActive(true);
                    if (card.Root.activeSelf)
                        card.Root.SetActive(false);
                }
            }

            if (loadEmptyStockText.gameObject.activeSelf != (lotCount == 0))
                loadEmptyStockText.gameObject.SetActive(lotCount == 0);

            bool canProceed = snapshot.LoadedBeadCount > 0;
            loadProceedToMeltButton.interactable = canProceed;
            SetTextIfChanged(
                loadProceedToMeltLabel,
                canProceed
                    ? $"{ProceedToMeltButtonLabel}（{snapshot.LoadedBeadCount}粒）"
                    : $"{ProceedToMeltButtonLabel}（1粒以上入れる）");
        }

        private RectTransform CreateBlendingPanel(
            Transform parent,
            out Text nextActionOut,
            out Text statusOut,
            out RectTransform lotListContentOut,
            out Text emptyLotsOut,
            out Text stateHeaderOut,
            out RectTransform selectedListContentOut,
            out Text selectedEmptyOut,
            out Image predictedSwatchOut,
            out Text predictedColorNameOut,
            out Text predictedHexOut,
            out Text predictedGamutOut,
            out Text predictedDetailOut,
            out RectTransform shapeRowOut,
            out Text confirmResultOut,
            out Button undoButtonOut,
            out Button clearButtonOut,
            out Button executeButtonOut,
            out Button exitButtonOut)
        {
            int index = (int)WaxAtelierGuideState.Blending;
            var panelObj = new GameObject(
                StepPanelObjectNames[index],
                typeof(RectTransform),
                typeof(Image),
                typeof(Outline),
                typeof(VerticalLayoutGroup));
            panelObj.transform.SetParent(parent, worldPositionStays: false);

            var rect = panelObj.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, -54f);
            rect.sizeDelta = new Vector2(960f, 700f);

            panelObj.GetComponent<Image>().color = PanelBackgroundColor;
            var outline = panelObj.GetComponent<Outline>();
            outline.effectColor = PanelBorderColor;
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            var layout = panelObj.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(20, 20, 16, 16);
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            // ヘッダー
            var headerRow = new GameObject("Header", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            headerRow.transform.SetParent(panelObj.transform, worldPositionStays: false);
            headerRow.GetComponent<LayoutElement>().preferredHeight = 36f;
            var headerLayout = headerRow.GetComponent<HorizontalLayoutGroup>();
            headerLayout.spacing = 12f;
            headerLayout.childAlignment = TextAnchor.MiddleLeft;
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = false;
            headerLayout.childForceExpandHeight = false;

            Text heading = CreateText(headerRow.transform, "Heading", "調合（材料を選んで色を混ぜる）",
                24, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleLeft);
            heading.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            exitButtonOut = CreateCompactButton(headerRow.transform, "作業場へ戻る", 156f,
                () => actions.ExitBlending?.Invoke(), out _);

            // 一行案内（項目389-3）
            var guideBox = CreateBlendingCard(panelObj.transform, "NextActionBox", spacing: 4f, padding: 10);
            nextActionOut = CreateText(guideBox.transform, "BlendingNextAction",
                WaxOperationGuide.FormatAtelierNextAction(WaxAtelierGuideState.Blending),
                16, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleLeft);
            stepStatusTexts[index] = nextActionOut;
            statusOut = CreateText(guideBox.transform, "BlendingStatus", string.Empty,
                14, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleLeft);
            statusOut.gameObject.SetActive(false);

            // 2カラム本体
            var columnsObj = new GameObject("Columns", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            columnsObj.transform.SetParent(panelObj.transform, worldPositionStays: false);
            columnsObj.GetComponent<LayoutElement>().flexibleHeight = 1f;
            var columnsLayout = columnsObj.GetComponent<HorizontalLayoutGroup>();
            columnsLayout.spacing = 14f;
            columnsLayout.childAlignment = TextAnchor.UpperLeft;
            columnsLayout.childControlWidth = true;
            columnsLayout.childControlHeight = true;
            columnsLayout.childForceExpandWidth = false;
            columnsLayout.childForceExpandHeight = true;

            // 左カラム：在庫ロット選択
            var leftCol = CreateVerticalGroup(columnsObj.transform, "LotsColumn", spacing: 8f);
            var leftElem = leftCol.AddComponent<LayoutElement>();
            leftElem.preferredWidth = 430f;
            leftElem.flexibleWidth = 0f;
            leftElem.flexibleHeight = 1f;

            Text lotsHeader = CreateText(leftCol.transform, "LotsHeader", "在庫ロットから材料を選択",
                17, FontStyle.Bold, MainTextColor, TextAnchor.MiddleLeft);
            lotsHeader.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;

            lotListContentOut = CreateVerticalScrollArea(leftCol.transform, "LotsScroll", 8f,
                "調合できる在庫ロットがありません。", out emptyLotsOut);

            // 右カラム：現在の状態／予測結果／確定・取り消し
            var rightCol = CreateVerticalGroup(columnsObj.transform, "SummaryColumn", spacing: 10f);
            var rightElem = rightCol.AddComponent<LayoutElement>();
            rightElem.flexibleWidth = 1f;
            rightElem.flexibleHeight = 1f;

            // 1. 現在の状態（項目389-1）
            var stateBox = CreateBlendingCard(rightCol.transform, "CurrentStateBox", spacing: 6f, padding: 12);
            var stateBoxElem = stateBox.AddComponent<LayoutElement>();
            stateBoxElem.flexibleHeight = 1f;
            stateHeaderOut = CreateText(stateBox.transform, "StateHeader",
                WaxBlendingPresentation.FormatSelectedStateHeader(0, 0m),
                17, FontStyle.Bold, MainTextColor, TextAnchor.MiddleLeft);
            stateHeaderOut.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;
            selectedListContentOut = CreateVerticalScrollArea(stateBox.transform, "SelectedScroll", 6f,
                "まだ材料が選ばれていません。", out selectedEmptyOut);

            // 2. 予測色（項目389-2）
            var previewBox = CreateBlendingCard(rightCol.transform, "PreviewBox", spacing: 8f, padding: 12);
            Text previewTitle = CreateText(previewBox.transform, "PreviewTitle", "仕上がり予測（リアルタイム）",
                17, FontStyle.Bold, MainTextColor, TextAnchor.MiddleLeft);
            previewTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

            var swatchRow = new GameObject("SwatchRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            swatchRow.transform.SetParent(previewBox.transform, worldPositionStays: false);
            swatchRow.GetComponent<LayoutElement>().preferredHeight = 76f;
            var swatchRowLayout = swatchRow.GetComponent<HorizontalLayoutGroup>();
            swatchRowLayout.spacing = 14f;
            swatchRowLayout.childAlignment = TextAnchor.MiddleLeft;
            swatchRowLayout.childControlWidth = true;
            swatchRowLayout.childControlHeight = true;
            swatchRowLayout.childForceExpandWidth = false;
            swatchRowLayout.childForceExpandHeight = false;

            var swatchObj = new GameObject("PredictedSwatch", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            swatchObj.transform.SetParent(swatchRow.transform, worldPositionStays: false);
            var swatchElem = swatchObj.GetComponent<LayoutElement>();
            swatchElem.preferredWidth = 72f;
            swatchElem.preferredHeight = 72f;
            swatchElem.minWidth = 72f;
            swatchElem.minHeight = 72f;
            predictedSwatchOut = swatchObj.GetComponent<Image>();
            predictedSwatchOut.color = SlotEmptyColor;
            predictedSwatchOut.raycastTarget = false;
            var swatchOutline = swatchObj.GetComponent<Outline>();
            swatchOutline.effectColor = PanelBorderColor;
            swatchOutline.effectDistance = new Vector2(1.5f, -1.5f);

            var previewTextCol = CreateVerticalGroup(swatchRow.transform, "PreviewTexts", spacing: 4f);
            previewTextCol.AddComponent<LayoutElement>().flexibleWidth = 1f;
            predictedColorNameOut = CreateText(previewTextCol.transform, "ColorName", "未選択",
                22, FontStyle.Bold, MainTextColor, TextAnchor.MiddleLeft);
            predictedHexOut = CreateText(previewTextCol.transform, "HexCode", "—",
                14, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleLeft);
            predictedGamutOut = CreateText(previewTextCol.transform, "GamutStatus", "材料を選ぶと色域判定が表示されます",
                14, FontStyle.Bold, MutedTextColor, TextAnchor.MiddleLeft);
            predictedDetailOut = CreateText(previewBox.transform, "PreviewDetail", string.Empty,
                14, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleLeft);

            // 仕上がり形状選択
            Text shapeTitle = CreateText(previewBox.transform, "ShapeTitle", "仕上がり形状",
                15, FontStyle.Bold, MainTextColor, TextAnchor.MiddleLeft);
            shapeTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;
            var shapeRowObj = new GameObject("ShapeRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            shapeRowObj.transform.SetParent(previewBox.transform, worldPositionStays: false);
            shapeRowObj.GetComponent<LayoutElement>().preferredHeight = 34f;
            var shapeLayout = shapeRowObj.GetComponent<HorizontalLayoutGroup>();
            shapeLayout.spacing = 6f;
            shapeLayout.childAlignment = TextAnchor.MiddleLeft;
            shapeLayout.childControlWidth = true;
            shapeLayout.childControlHeight = true;
            shapeLayout.childForceExpandWidth = true;
            shapeLayout.childForceExpandHeight = false;
            shapeRowOut = shapeRowObj.GetComponent<RectTransform>();

            // 3. 確定・取り消し（項目389-4）
            var confirmBox = CreateBlendingCard(rightCol.transform, "ConfirmBox", spacing: 8f, padding: 12);
            confirmResultOut = CreateText(confirmBox.transform, "ConfirmResult",
                WaxBlendingPresentation.FormatEmptyResultLine(),
                15, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleLeft);
            confirmResultOut.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
            executeButtonOut = CreateButton(confirmBox.transform, WaxOperationGuide.ExecuteBlendButtonLabel, true,
                () => actions.ExecuteManualBlend?.Invoke(), out _, height: 42f, fontSize: 17);

            var undoClearRow = new GameObject("UndoClearRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            undoClearRow.transform.SetParent(confirmBox.transform, worldPositionStays: false);
            undoClearRow.GetComponent<LayoutElement>().preferredHeight = 36f;
            var undoClearLayout = undoClearRow.GetComponent<HorizontalLayoutGroup>();
            undoClearLayout.spacing = 8f;
            undoClearLayout.childAlignment = TextAnchor.MiddleLeft;
            undoClearLayout.childControlWidth = true;
            undoClearLayout.childControlHeight = true;
            undoClearLayout.childForceExpandWidth = true;
            undoClearLayout.childForceExpandHeight = false;
            undoButtonOut = CreateButton(undoClearRow.transform, WaxOperationGuide.UndoLastBlendButtonLabel, false,
                () => actions.UndoLastBlendingSelection?.Invoke(), out _, height: 36f, fontSize: 15);
            clearButtonOut = CreateButton(undoClearRow.transform, WaxOperationGuide.ClearBlendButtonLabel, false,
                () => actions.ClearBlendingSelection?.Invoke(), out _, height: 36f, fontSize: 15);

            stepPanels[index] = panelObj;
            panelObj.SetActive(false);
            return rect;
        }

        private static GameObject CreateBlendingCard(Transform parent, string name, float spacing, int padding)
        {
            var boxObj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Outline), typeof(VerticalLayoutGroup));
            boxObj.transform.SetParent(parent, worldPositionStays: false);
            boxObj.GetComponent<Image>().color = BlendingCardBackgroundColor;
            var outline = boxObj.GetComponent<Outline>();
            outline.effectColor = new Color(PanelBorderColor.r, PanelBorderColor.g, PanelBorderColor.b, 0.45f);
            outline.effectDistance = new Vector2(1f, -1f);
            var layout = boxObj.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(padding, padding, padding, padding);
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return boxObj;
        }

        private RectTransform CreateVerticalScrollArea(
            Transform parent,
            string name,
            float spacing,
            string emptyMessage,
            out Text emptyTextOut)
        {
            var scrollObj = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
            scrollObj.transform.SetParent(parent, worldPositionStays: false);
            var scrollElem = scrollObj.GetComponent<LayoutElement>();
            scrollElem.flexibleHeight = 1f;
            scrollElem.minHeight = 96f;
            scrollObj.GetComponent<Image>().color = new Color(0.08f, 0.08f, 0.10f, 0.45f);

            var viewportObj = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
            viewportObj.transform.SetParent(scrollObj.transform, worldPositionStays: false);
            var viewportRect = viewportObj.GetComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            viewportObj.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f);

            var contentObj = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentObj.transform.SetParent(viewportObj.transform, worldPositionStays: false);
            var contentRect = contentObj.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = Vector2.zero;

            var contentLayout = contentObj.GetComponent<VerticalLayoutGroup>();
            contentLayout.padding = new RectOffset(8, 8, 8, 8);
            contentLayout.spacing = spacing;
            contentLayout.childAlignment = TextAnchor.UpperLeft;
            contentLayout.childControlWidth = true;
            contentLayout.childControlHeight = true;
            contentLayout.childForceExpandWidth = true;
            contentLayout.childForceExpandHeight = false;

            var fitter = contentObj.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scrollRect = scrollObj.GetComponent<ScrollRect>();
            scrollRect.viewport = viewportRect;
            scrollRect.content = contentRect;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 28f;

            emptyTextOut = CreateText(scrollObj.transform, "EmptyText", emptyMessage,
                15, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleCenter);
            var emptyRect = emptyTextOut.GetComponent<RectTransform>();
            emptyRect.anchorMin = Vector2.zero;
            emptyRect.anchorMax = Vector2.one;
            emptyRect.offsetMin = new Vector2(12f, 12f);
            emptyRect.offsetMax = new Vector2(-12f, -12f);
            emptyTextOut.gameObject.SetActive(false);

            return contentRect;
        }

        private BlendingLotRowView CreateBlendingLotRow()
        {
            var rowObj = new GameObject("BlendingLotRow", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(VerticalLayoutGroup));
            rowObj.transform.SetParent(blendingLotListContent, worldPositionStays: false);
            rowObj.GetComponent<Image>().color = LotCardNormalColor;
            var outline = rowObj.GetComponent<Outline>();
            outline.effectColor = new Color(PanelBorderColor.r, PanelBorderColor.g, PanelBorderColor.b, 0.35f);
            outline.effectDistance = new Vector2(1f, -1f);
            var rowLayout = rowObj.GetComponent<VerticalLayoutGroup>();
            rowLayout.padding = new RectOffset(8, 8, 6, 6);
            rowLayout.spacing = 6f;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = true;
            rowLayout.childForceExpandHeight = false;

            var view = new BlendingLotRowView { Root = rowObj };

            var topLine = new GameObject("TopLine", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            topLine.transform.SetParent(rowObj.transform, worldPositionStays: false);
            topLine.GetComponent<LayoutElement>().preferredHeight = 36f;
            var topLayout = topLine.GetComponent<HorizontalLayoutGroup>();
            topLayout.spacing = 8f;
            topLayout.childAlignment = TextAnchor.MiddleLeft;
            topLayout.childControlWidth = true;
            topLayout.childControlHeight = true;
            topLayout.childForceExpandWidth = false;
            topLayout.childForceExpandHeight = false;

            view.ToggleButton = CreateCompactButton(topLine.transform, "[ ]", 46f,
                () => { if (view.LotId != 0) actions.ToggleBlendingLot?.Invoke(view.LotId); },
                out view.ToggleLabel);

            var swatchObj = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            swatchObj.transform.SetParent(topLine.transform, worldPositionStays: false);
            var swatchElem = swatchObj.GetComponent<LayoutElement>();
            swatchElem.preferredWidth = 26f;
            swatchElem.preferredHeight = 26f;
            swatchElem.minWidth = 26f;
            swatchElem.minHeight = 26f;
            view.SwatchImage = swatchObj.GetComponent<Image>();
            view.SwatchImage.raycastTarget = false;
            var swatchOutline = swatchObj.GetComponent<Outline>();
            swatchOutline.effectColor = new Color(1f, 1f, 1f, 0.35f);
            swatchOutline.effectDistance = new Vector2(1f, -1f);

            var textCol = CreateVerticalGroup(topLine.transform, "Texts", spacing: 2f);
            textCol.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.TitleText = CreateText(textCol.transform, "Title", string.Empty,
                14, FontStyle.Bold, MainTextColor, TextAnchor.MiddleLeft);
            view.DetailText = CreateText(textCol.transform, "Detail", string.Empty,
                12, FontStyle.Normal, MutedTextColor, TextAnchor.MiddleLeft);

            var controlsRow = new GameObject("Controls", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            controlsRow.transform.SetParent(rowObj.transform, worldPositionStays: false);
            controlsRow.GetComponent<LayoutElement>().preferredHeight = 30f;
            var controlsLayout = controlsRow.GetComponent<HorizontalLayoutGroup>();
            controlsLayout.spacing = 6f;
            controlsLayout.childAlignment = TextAnchor.MiddleLeft;
            controlsLayout.childControlWidth = true;
            controlsLayout.childControlHeight = true;
            controlsLayout.childForceExpandWidth = false;
            controlsLayout.childForceExpandHeight = false;

            view.MinusButton = CreateCompactButton(controlsRow.transform, "-0.3g", 66f,
                () => { if (view.LotId != 0) actions.AdjustBlendingLotGrams?.Invoke(view.LotId, -WaxBeadMelting.GramsPerBead); }, out _);
            view.MinusButton.GetComponent<LayoutElement>().preferredHeight = 28f;
            view.SelectedGramsText = CreateText(controlsRow.transform, "SelectedGrams", string.Empty,
                13, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleCenter);
            view.SelectedGramsText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            view.PlusButton = CreateCompactButton(controlsRow.transform, "+0.3g", 66f,
                () => { if (view.LotId != 0) actions.AdjustBlendingLotGrams?.Invoke(view.LotId, WaxBeadMelting.GramsPerBead); }, out _);
            view.PlusButton.GetComponent<LayoutElement>().preferredHeight = 28f;
            view.FullButton = CreateCompactButton(controlsRow.transform, "全量", 58f,
                () => { if (view.LotId != 0) actions.SelectFullBlendingLot?.Invoke(view.LotId); }, out _);
            view.FullButton.GetComponent<LayoutElement>().preferredHeight = 28f;

            view.ControlsRow = controlsRow;
            blendingLotRowViews.Add(view);
            return view;
        }

        private BlendingSelectedRowView CreateBlendingSelectedRow()
        {
            var rowObj = new GameObject("SelectedMaterialRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            rowObj.transform.SetParent(blendingSelectedListContent, worldPositionStays: false);
            rowObj.GetComponent<LayoutElement>().preferredHeight = 26f;
            var rowLayout = rowObj.GetComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 8f;
            rowLayout.childAlignment = TextAnchor.MiddleLeft;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = false;
            rowLayout.childForceExpandHeight = false;

            var swatchObj = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            swatchObj.transform.SetParent(rowObj.transform, worldPositionStays: false);
            var elem = swatchObj.GetComponent<LayoutElement>();
            elem.preferredWidth = 18f;
            elem.preferredHeight = 18f;
            elem.minWidth = 18f;
            elem.minHeight = 18f;
            var swatchImage = swatchObj.GetComponent<Image>();
            swatchImage.raycastTarget = false;
            var outline = swatchObj.GetComponent<Outline>();
            outline.effectColor = new Color(1f, 1f, 1f, 0.35f);
            outline.effectDistance = new Vector2(1f, -1f);

            Text label = CreateText(rowObj.transform, "Label", string.Empty,
                14, FontStyle.Normal, MainTextColor, TextAnchor.MiddleLeft);
            label.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            var view = new BlendingSelectedRowView
            {
                Root = rowObj,
                SwatchImage = swatchImage,
                Label = label,
            };
            blendingSelectedRowViews.Add(view);
            return view;
        }

        private BlendingShapeButtonView CreateBlendingShapeButton()
        {
            var view = new BlendingShapeButtonView();
            Button button = CreateButton(blendingShapeButtonRow, string.Empty, false,
                () => { if (!string.IsNullOrEmpty(view.ShapeId)) actions.SelectBlendingShape?.Invoke(view.ShapeId); },
                out Text label, height: 32f, fontSize: 14);
            view.Root = button.gameObject;
            view.Button = button;
            view.Label = label;
            blendingShapeButtonViews.Add(view);
            return view;
        }

        private void SyncBlendingPanel(WaxPlayUiSnapshot snapshot)
        {
            string nextAction = !string.IsNullOrEmpty(snapshot.BlendingNextActionLine)
                ? snapshot.BlendingNextActionLine
                : WaxOperationGuide.FormatAtelierNextAction(WaxAtelierGuideState.Blending);
            SetTextIfChanged(blendingNextActionText, nextAction);

            bool hasStatus = !string.IsNullOrEmpty(snapshot.BlendingStatusMessage);
            if (blendingStatusText.gameObject.activeSelf != hasStatus)
                blendingStatusText.gameObject.SetActive(hasStatus);
            if (hasStatus)
                SetTextIfChanged(blendingStatusText, snapshot.BlendingStatusMessage);

            // 左カラム：在庫ロット一覧
            int lotCount = snapshot.BlendingLots != null ? snapshot.BlendingLots.Count : 0;
            while (blendingLotRowViews.Count < lotCount)
                CreateBlendingLotRow();
            for (int i = 0; i < blendingLotRowViews.Count; i++)
            {
                BlendingLotRowView view = blendingLotRowViews[i];
                if (i < lotCount)
                {
                    WaxPlayUiBlendingLotItem item = snapshot.BlendingLots[i];
                    view.LotId = item.LotId;
                    Color swatch = item.SwatchColor.gamma;
                    swatch.a = 1f;
                    if (view.SwatchImage.color != swatch) view.SwatchImage.color = swatch;
                    SetTextIfChanged(view.ToggleLabel, item.Selected ? "[✓]" : "[ ]");
                    SetTextIfChanged(view.TitleText, $"#{item.LotId} {item.ColorName}（{item.ShapeLabel}）");
                    SetTextIfChanged(view.DetailText, $"{item.KindLabel} / 残量 {item.AvailableGrams:0.###}g");
                    if (view.ControlsRow.activeSelf != item.Selected)
                        view.ControlsRow.SetActive(item.Selected);
                    if (item.Selected)
                        SetTextIfChanged(view.SelectedGramsText, $"使用 {item.SelectedGrams:0.###}g");
                    if (!view.Root.activeSelf) view.Root.SetActive(true);
                }
                else
                {
                    view.LotId = 0;
                    if (view.Root.activeSelf) view.Root.SetActive(false);
                }
            }
            if (blendingEmptyLotsText.gameObject.activeSelf != (lotCount == 0))
                blendingEmptyLotsText.gameObject.SetActive(lotCount == 0);

            // 右カラム1：現在の状態
            SetTextIfChanged(blendingStateHeaderText,
                WaxBlendingPresentation.FormatSelectedStateHeader(snapshot.BlendingSelectedLotCount, snapshot.BlendingSelectedGrams));
            int selectedCount = snapshot.BlendingSelectedMaterials != null ? snapshot.BlendingSelectedMaterials.Count : 0;
            while (blendingSelectedRowViews.Count < selectedCount)
                CreateBlendingSelectedRow();
            for (int i = 0; i < blendingSelectedRowViews.Count; i++)
            {
                BlendingSelectedRowView view = blendingSelectedRowViews[i];
                if (i < selectedCount)
                {
                    WaxBlendingMaterialItem item = snapshot.BlendingSelectedMaterials[i];
                    Color swatch = item.Color.gamma;
                    swatch.a = 1f;
                    if (view.SwatchImage.color != swatch) view.SwatchImage.color = swatch;
                    SetTextIfChanged(view.Label, item.FormatLine());
                    if (!view.Root.activeSelf) view.Root.SetActive(true);
                }
                else
                {
                    if (view.Root.activeSelf) view.Root.SetActive(false);
                }
            }
            if (blendingSelectedEmptyText.gameObject.activeSelf != (selectedCount == 0))
                blendingSelectedEmptyText.gameObject.SetActive(selectedCount == 0);

            // 右カラム2：予測色と形状
            WaxBlendingResultPreview preview = snapshot.BlendingPreview;
            if (preview != null)
            {
                Color predicted = preview.PredictedColor.gamma;
                predicted.a = 1f;
                if (blendingPredictedSwatchImage.color != predicted)
                    blendingPredictedSwatchImage.color = predicted;
                SetTextIfChanged(blendingPredictedColorNameText, preview.ColorName);
                SetTextIfChanged(blendingPredictedHexText, $"{preview.HexCode} / 合計 {preview.TotalGrams:0.###}g");
                SetTextIfChanged(blendingPredictedGamutText, preview.GamutLabel);
                blendingPredictedGamutText.color = preview.IsOutOfGamut ? OutOfGamutTextColor : InGamutTextColor;
                SetTextIfChanged(blendingPredictedDetailText, $"種類：{preview.KindLabel} / 形状：{preview.ShapeLabel}");
                SetTextIfChanged(blendingConfirmResultText, preview.ConfirmResultLine);
            }
            else
            {
                if (blendingPredictedSwatchImage.color != SlotEmptyColor)
                    blendingPredictedSwatchImage.color = SlotEmptyColor;
                SetTextIfChanged(blendingPredictedColorNameText, "未選択");
                SetTextIfChanged(blendingPredictedHexText, "—");
                SetTextIfChanged(blendingPredictedGamutText, "材料を選ぶと色域判定が表示されます");
                blendingPredictedGamutText.color = MutedTextColor;
                SetTextIfChanged(blendingPredictedDetailText, string.Empty);
                SetTextIfChanged(blendingConfirmResultText, WaxBlendingPresentation.FormatEmptyResultLine());
            }

            int shapeCount = snapshot.BlendingShapes != null ? snapshot.BlendingShapes.Count : 0;
            while (blendingShapeButtonViews.Count < shapeCount)
                CreateBlendingShapeButton();
            for (int i = 0; i < blendingShapeButtonViews.Count; i++)
            {
                BlendingShapeButtonView view = blendingShapeButtonViews[i];
                if (i < shapeCount)
                {
                    WaxPlayUiBlendingShapeItem shape = snapshot.BlendingShapes[i];
                    view.ShapeId = shape.ShapeId;
                    SetTextIfChanged(view.Label, shape.Selected ? $"【{shape.Label}】" : shape.Label);
                    if (!view.Root.activeSelf) view.Root.SetActive(true);
                }
                else
                {
                    view.ShapeId = null;
                    if (view.Root.activeSelf) view.Root.SetActive(false);
                }
            }

            // 右カラム3：確定・取り消し
            blendingUndoButton.interactable = snapshot.CanUndoBlendingSelection;
            blendingClearButton.interactable = snapshot.BlendingSelectedLotCount > 0;
            blendingExecuteButton.interactable = snapshot.CanExecuteManualBlend;
            blendingExitButton.interactable = true;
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
