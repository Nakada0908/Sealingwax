using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sealingwax.Prototype
{
    // 項目366：実プレイ用 Canvas UI と製作用 IMGUI の F12 切替を WaxFluidDemo へ接続する partial。
    // 進行ロジックは持たず、既存の WaxWorkFlow / WaxFluidDemo 操作メソッドを呼び出すだけの窓口とする。
    public sealed partial class WaxFluidDemo
    {
        private WaxPlayCanvasUi playCanvasUi;
        private WaxBeadThumbnailRenderer beadThumbnailRenderer;
        private WaxSpoonLoadingOverlay spoonLoadingOverlay;
        private bool showProductionImGuiInRealPlay;
        private bool spoonLoadingConfirmed;
        internal enum WaxSpoonDragPlaceMode { None, FromLotCard, RepositionBead }
        private WaxSpoonDragPlaceMode spoonDragMode;
        private long spoonDragLotId;
        private int spoonDragBeadIndex = -1;
        private readonly List<WaxLot> playUiBlendingLots = new();
        private readonly List<WaxPlayUiBlendingLotItem> playUiBlendingItems = new();
        private readonly List<WaxBlendingMaterialItem> playUiBlendingSelectedMaterials = new();
        private readonly List<WaxPlayUiBlendingShapeItem> playUiBlendingShapes = new();
        private readonly List<WaxPlayUiLoadLotItem> playUiLoadLots = new();
        private readonly List<Color> playUiLoadedBeadColors = new();
        private readonly WaxPlayUiSnapshot playUiSnapshot = new();

        internal WaxSpoonLoadingOverlay SpoonLoadingOverlay => spoonLoadingOverlay;
        internal WaxBeadThumbnailRenderer BeadThumbnailRenderer => beadThumbnailRenderer;

        internal bool IsTrialScene => WaxPlayCanvasUi.IsTrialSceneName(gameObject.scene.name);

        internal bool IsAtelierRealPlayUiTarget =>
            WaxPlayCanvasUi.IsRealPlayUiTarget(playMode.Current, gameObject.scene.name);

        // 項目371：実プレイでは加熱ボタンを廃止し、溶かす工程かつスプーンが炉の上にある間だけ自動で加熱を ON にする。
        internal bool IsRealPlayAutoHeatingTarget => IsAtelierRealPlayUiTarget;

        // 項目393：本番（実プレイ）では押し深さ（既定 1.1mm）・押す速さ（既定 22mm/s）を固定し、
        // 試作モード（PressTrial / MeltingTrial または WaxFluidTrial シーン）では現行どおり変更可能にする。
        internal static bool ShouldFixPressParameters(WaxPlayMode mode, string sceneName)
            => WaxPlayCanvasUi.IsRealPlayUiTarget(mode, sceneName);

        internal bool IsPressParametersFixed =>
            ShouldFixPressParameters(playMode.Current, gameObject.scene.name);

        internal float EffectivePressSpeed =>
            IsPressParametersFixed ? PressSpeeds[DefaultPressSpeedIndex] : PressSpeeds[pressSpeedIndex];

        internal float EffectiveMinimumGap =>
            IsPressParametersFixed ? LoweredStampHeights[DefaultGapIndex] : LoweredStampHeights[gapIndex];

        // 項目395：実プレイで押す工程完了後（冷やす工程の間）だけ、冷却速度に専用倍率を掛ける。
        // 試作モード（PressTrial / MeltingTrial または WaxFluidTrial シーン）では倍率 1.0 を維持する。
        internal static bool ShouldAcceleratePostPressCooling(
            WaxPlayMode mode,
            string sceneName,
            bool meltingMode,
            bool pressed,
            bool releasing,
            bool pressCompleted,
            bool blockedBySolid,
            bool canReleaseHead,
            bool doublePressActive)
            => WaxPlayCanvasUi.IsRealPlayUiTarget(mode, sceneName)
                && !meltingMode
                && pressed
                && !releasing
                && pressCompleted
                && !blockedBySolid
                && !canReleaseHead
                && !doublePressActive;

        internal bool IsPostPressCoolingAccelerated =>
            fluid != null
            && ShouldAcceleratePostPressCooling(
                playMode.Current,
                gameObject.scene.name,
                meltingMode,
                pressed,
                releasing,
                fullPressAt >= 0f,
                blockedBySolid,
                fluid.CanReleaseHead,
                DoublePressActive);

        internal float ResolvePostPressCoolingScaleForStep()
            => IsPostPressCoolingAccelerated
                ? WaxBalance.Current.ResolvePostPressCoolingSpeedMultiplier()
                : 1f;

        internal static bool ShouldAutoHeat(
            bool isRealPlayAutoHeatingTarget,
            bool isBlendingScreenOpen,
            WaxWorkStep workStep,
            bool spoonOverFurnace)
            => isRealPlayAutoHeatingTarget
                && !isBlendingScreenOpen
                && workStep == WaxWorkStep.Melt
                && spoonOverFurnace;

        internal bool ShouldAutoHeatSpoon =>
            beadMelting != null
            && ShouldAutoHeat(
                IsRealPlayAutoHeatingTarget,
                IsBlendingScreenOpen,
                workFlow.CurrentStep,
                SpoonOverFurnace);

        internal void SyncAutoHeating()
        {
            if (beadMelting == null || !IsRealPlayAutoHeatingTarget) return;
            if (ShouldAutoHeatSpoon)
                StartSpoonHeating();
            else
                StopSpoonHeating();
        }

        internal bool ShouldDrawProductionImGui =>
            WaxPlayCanvasUi.ShouldDrawProductionImGui(
                playMode.Current,
                gameObject.scene.name,
                showProductionImGuiInRealPlay,
                startupError != null);

        internal bool ShouldShowPlayCanvas =>
            WaxPlayCanvasUi.ShouldShowPlayCanvas(
                playMode.Current,
                gameObject.scene.name,
                showProductionImGuiInRealPlay,
                startupError != null);

        // 項目367：実プレイの「入れる」工程では 1 粒ずつ複数回投入できるようにし、
        // ［溶かすへ進む］を押すまで（または加熱・注ぎ・調合・F12切替を行うまで）LoadBeads に留める。
        internal bool ShouldHoldLoadBeadsStep =>
            ShouldShowPlayCanvas
            && !spoonLoadingConfirmed
            && workFlow.CurrentStep == WaxWorkStep.LoadBeads
            && meltingMode
            && !IsBlendingScreenOpen
            && beadMelting != null && !beadMelting.Heating
            && (productState == null || productState.CastSession == null)
            && fluid != null && fluid.NormalPouredCount == 0;

        // 項目383：実プレイの溶かす工程でスプーンが炉上にある間（項目371の自動加熱条件と同一）は近接カメラ視点を使う。
        internal static bool ShouldUseHeatingCloseupCamera(
            bool isRealPlayAutoHeatingTarget,
            bool isBlendingScreenOpen,
            WaxWorkStep workStep,
            bool spoonOverFurnace)
            => ShouldAutoHeat(isRealPlayAutoHeatingTarget, isBlendingScreenOpen, workStep, spoonOverFurnace);

        internal bool IsHeatingCloseupCameraActive =>
            beadMelting != null
            && ShouldUseHeatingCloseupCamera(
                IsRealPlayAutoHeatingTarget,
                IsBlendingScreenOpen,
                workFlow.CurrentStep,
                SpoonOverFurnace);

        internal static bool ShouldAllowMeltHeatingDragStir(
            bool shouldShowPlayCanvas,
            bool isSeatedFirstPerson,
            bool isHeatingCloseupCameraActive,
            bool isEncyclopediaPreviewActive,
            bool inventoryOpen,
            bool isScreenOverlayOpen)
            => shouldShowPlayCanvas
                && isSeatedFirstPerson
                && isHeatingCloseupCameraActive
                && !isEncyclopediaPreviewActive
                && !inventoryOpen
                && !isScreenOverlayOpen;

        internal bool IsMeltDragStirTarget =>
            ShouldAllowMeltHeatingDragStir(
                ShouldShowPlayCanvas,
                playMode.IsSeatedFirstPerson,
                IsHeatingCloseupCameraActive,
                IsEncyclopediaPreviewActive,
                inventoryOpen,
                IsScreenOverlayOpen);

        private bool IsMeltSpatulaTarget =>
            ShouldShowPlayCanvas && playMode.IsSeatedFirstPerson && meltingMode
            && workFlow.CurrentStep == WaxWorkStep.Melt && !IsBlendingScreenOpen
            && !IsEncyclopediaPreviewActive && !inventoryOpen && !IsScreenOverlayOpen;

        private void SyncMeltSpatula()
        {
            bool visible = IsMeltSpatulaTarget;
            if (!visible || spoonStationMotion.IsMoving) ResetMeltSpatula();
            if (IsAtelierRealPlayUiTarget)
            {
                stirring = false;
                if (manualStirring && (!spatulaInserted || !IsMeltDragStirTarget))
                {
                    manualStirring = false;
                    manualStirVelocity = Vector3.zero;
                }
            }
            meltingStage?.SyncPlaySpatula(demoCamera, visible, spatulaInserted, manualStirTarget);
        }

        internal bool ShouldShowSpoonLoadingOverlay =>
            ShouldShowPlayCanvas
            && playMode.IsSeatedFirstPerson
            && !IsBlendingScreenOpen
            && !IsEncyclopediaPreviewActive
            && !inventoryOpen
            && !IsScreenOverlayOpen
            && workFlow.CurrentStep == WaxWorkStep.LoadBeads;

        // 項目384：実プレイの投入拡大表示中（未加熱・スプーン停止・他オーバーレイなし）のみドラッグ配置・置き直しを許可する。
        internal static bool ShouldAllowSpoonLoadingDragPlace(
            bool shouldShowPlayCanvas,
            bool isOverlayVisible,
            bool meltingMode,
            bool isHeating,
            bool isSpoonMoving,
            bool isBlendingScreenOpen,
            bool isEncyclopediaPreviewActive,
            bool inventoryOpen,
            bool isScreenOverlayOpen,
            WaxWorkStep workStep)
            => shouldShowPlayCanvas
                && isOverlayVisible
                && meltingMode
                && !isHeating
                && !isSpoonMoving
                && !isBlendingScreenOpen
                && !isEncyclopediaPreviewActive
                && !inventoryOpen
                && !isScreenOverlayOpen
                && workStep == WaxWorkStep.LoadBeads;

        internal bool IsSpoonLoadingDragPlaceTarget =>
            ShouldAllowSpoonLoadingDragPlace(
                ShouldShowPlayCanvas,
                spoonLoadingOverlay != null && spoonLoadingOverlay.IsVisible,
                meltingMode,
                beadMelting != null && beadMelting.Heating,
                spoonStationMotion.IsMoving,
                IsBlendingScreenOpen,
                IsEncyclopediaPreviewActive,
                inventoryOpen,
                IsScreenOverlayOpen,
                workFlow.CurrentStep);

        internal WaxSpoonDragPlaceMode CurrentSpoonDragMode => spoonDragMode;
        internal int CurrentSpoonDragBeadIndex => spoonDragBeadIndex;

        internal void ToggleProductionImGui()
        {
            if (!IsAtelierRealPlayUiTarget) return;
            showProductionImGuiInRealPlay = !showProductionImGuiInRealPlay;
            if (!showProductionImGuiInRealPlay && focusFinishedTray) SetFinishedTrayFocus(false);
            if (showProductionImGuiInRealPlay)
            {
                CancelActivePointerTools();
                SetFirstPersonCursorLock(false);
            }
            UpdateWorkFlow();
            SyncPlayCanvasUi();
        }

        private void InitializePlayCanvasUi()
        {
            showProductionImGuiInRealPlay = false;
            spoonLoadingConfirmed = false;
            spoonLoadingOverlay?.Dispose();
            spoonLoadingOverlay = new WaxSpoonLoadingOverlay(transform, litShader);
            beadThumbnailRenderer?.Dispose();
            beadThumbnailRenderer = new WaxBeadThumbnailRenderer(transform, litShader, meltingStage?.BeadModels);
            playCanvasUi?.Dispose();
            playCanvasUi = new WaxPlayCanvasUi(transform, BuildPlayUiActions(), beadThumbnailRenderer);
            SyncPlayCanvasUi();
        }

        private WaxPlayUiActions BuildPlayUiActions() => new()
        {
            LoadOneBead = PlayUiLoadFirstAvailableOneBead,
            LoadOneBeadFromLot = lotId => PlayUiLoadLotOneBead(lotId),
            BeginLoadLotDrag = (lotId, pos) => BeginSpoonLoadingLotDrag(lotId, pos),
            UpdateLoadLotDrag = (lotId, pos) => UpdateSpoonLoadingLotDrag(lotId, pos),
            EndLoadLotDrag = (lotId, pos) => EndSpoonLoadingLotDrag(lotId, pos),
            CancelLoadLotDrag = CancelSpoonLoadingDrag,
            FreeRefill = PlayUiFreeRefill,
            ProceedToMelt = () => PlayUiProceedToMelt(),
            ProceedToPour = PlayUiProceedToPour,
            MoveSpoonToFurnace = PlayUiMoveSpoonToFurnace,
            MoveSpoonToWork = PlayUiMoveSpoonToWork,
            LevelSpoon = PlayUiLevelSpoon,
            TogglePressFrame = PlayUiTogglePressFrame,
            RemovePressFrame = PlayUiRemovePressFrame,
            SwitchToStampForPress = PlayUiSwitchToStampForPress,
            StartPress = PlayUiStartPress,
            // 項目393：既存チェック368（WaxStepPanelChecks.cs）非変更維持のため結線は残すが、実プレイ UI からはボタンを削除し呼ばない。
            CyclePressSpeed = CyclePressSpeed,
            CycleGap = CycleGap,
            RaiseHead = PlayUiRaiseHead,
            FinishPiece = PlayUiFinishPiece,
            ToggleBlending = PlayUiToggleBlending,
            ToggleSitStand = PlayUiToggleSitStand,
            GoToShop = PlayUiGoToShop,
            ResetTrial = PlayUiResetTrial,
            ToggleBlendingLot = PlayUiToggleBlendingLot,
            AdjustBlendingLotGrams = PlayUiAdjustBlendingLotGrams,
            SelectFullBlendingLot = PlayUiSelectFullBlendingLot,
            UndoLastBlendingSelection = PlayUiUndoLastBlendingSelection,
            ClearBlendingSelection = PlayUiClearBlendingSelection,
            SelectBlendingShape = PlayUiSelectBlendingShape,
            ExecuteManualBlend = () => TryExecuteManualBlendFromUi(),
            ExitBlending = () => TryExitBlendingScreen(),
        };

        internal void SyncSpoonLoadingOverlay()
        {
            if (spoonLoadingOverlay == null) return;
            if (IsEncyclopediaPreviewActive) SyncMeltSpatula();
            if (!ShouldShowSpoonLoadingOverlay || demoCamera == null || meltingStage == null || beadMelting == null)
            {
                if (spoonDragMode != WaxSpoonDragPlaceMode.None)
                    CancelSpoonLoadingDrag();
                spoonLoadingOverlay.Hide();
                return;
            }
            if (meltingMode)
                meltingStage.Update(true, beadMelting, dropPointXZ, selectingDropPosition, ShouldShowWorldStirrer);
            spoonLoadingOverlay.ShowAndSync(
                demoCamera,
                WaxSpoonModelCatalog.EquippedModel(productState),
                meltingStage,
                beadMelting);
            if (!IsSpoonLoadingDragPlaceTarget && spoonDragMode != WaxSpoonDragPlaceMode.None)
                CancelSpoonLoadingDrag();
        }

        internal void SyncPlayCanvasUi()
        {
            if (playCanvasUi == null || fluid == null || productState == null) return;
            SyncAutoHeating();
            SyncSeatedStepCameraState();
            SyncMeltSpatula();

            bool visible = ShouldShowPlayCanvas;
            playCanvasUi.SetVisible(visible);

            bool isBlending = IsBlendingScreenOpen;
            WaxWorkStep step = workFlow.CurrentStep;
            WaxAtelierGuideState activeState = WaxPlayCanvasUi.ResolveActivePanelState(step, isBlending);
            bool hasLoadableTrayLot = CanLoadBeadFromPlayUi();
            int remainingPortions = beadMelting.RemainingPortions;
            int remainingParticleCapacity = fluid.Capacity - fluid.Count - remainingPortions;
            bool hasParticleCapacity = remainingParticleCapacity >= Mathf.Max(1, fluid.PortionsPerBead);
            bool isSpoonAtLimit = beadMelting.LoadedBeadCount >= WaxBeadMelting.MaximumBeads || !hasParticleCapacity;
            bool canLoadMoreBeads = (!meltingMode
                ? (!SheetReturnBlocked && productState.CastSession == null)
                : fluid.SpoonActive)
                && !isSpoonAtLimit;
            bool framePlaced = fluid.PressFrame.HasValue;
            bool canToggleFrame = meltingMode || (!pressed && !releasing && stampHeight >= RaisedStampHeight);
            bool canSwitchToStamp = meltingMode && !SheetReturnBlocked
                && productState.CastSession == null && fluid.NormalPouredCount > 0;
            bool canStartPress = meltingMode
                ? canSwitchToStamp
                : (!pressed && !releasing && fluid.Count > 0
                    && densityRenderer != null && densityRenderer.PlacedSheetReadyToPress
                    && (!DoublePressActive || (fluid.MountedPartCount > 0 && fluid.BackgroundCount > 0)));
            bool canRaiseHead = !meltingMode && pressed
                && (!DoublePressActive || blockedBySolid || fullPressAt >= 0f);
            bool canTiltSpoon = meltingMode && !spoonStationMotion.IsMoving
                && spoonStationMotion.Station != WaxSpoonStation.Furnace;

            playUiLoadLots.Clear();
            for (int i = 0; i < productState.Lots.Count; i++)
            {
                WaxLot lot = productState.Lots[i];
                decimal available = WaxWorkshopAdapter.AvailableBeads(lot);
                if (available < 1m) continue;
                int wholeBeads = (int)decimal.Truncate(available);
                playUiLoadLots.Add(new WaxPlayUiLoadLotItem(
                    lot.LotId,
                    lot.MeanColor,
                    MouldName(lot.ShapeId),
                    FormatPlayUiLotKind(lot.KindRatios),
                    wholeBeads,
                    lot.AmountGrams,
                    lot.ShapeId));
            }

            playUiLoadedBeadColors.Clear();
            int loadedCount = beadMelting.LoadedBeadCount;
            for (int i = 0; i < loadedCount; i++)
                playUiLoadedBeadColors.Add(WaxParticleColor.ToColor(beadMelting.ColorUnitsForBead(i)));

            playUiSnapshot.ActiveState = activeState;
            playUiSnapshot.WorkStep = step;
            playUiSnapshot.IsBlendingActive = isBlending;
            playUiSnapshot.MoneyYen = productState.MoneyYen;
            playUiSnapshot.DayIndex = WaxGameClock.DayIndex(productState);
            playUiSnapshot.FramePlaced = framePlaced;
            playUiSnapshot.CanGoToShop = gameObject.scene.name == "Atelier";
            playUiSnapshot.IsStandingWalk = playMode.IsFreeWalkFirstPerson;
            playUiSnapshot.CanSitOrStand = IsAtelierRealPlayUiTarget && !isBlending;
            playUiSnapshot.WalkPromptText = playMode.IsFreeWalkFirstPerson ? ResolveWorkshopWalkPrompt() : string.Empty;
            playUiSnapshot.IsMeltingMode = meltingMode;
            playUiSnapshot.LoadedBeadCount = loadedCount;
            playUiSnapshot.MaxBeadCount = WaxBeadMelting.MaximumBeads;
            playUiSnapshot.HasLoadableTrayLot = hasLoadableTrayLot;
            playUiSnapshot.CanLoadMoreBeads = canLoadMoreBeads;
            playUiSnapshot.IsSpoonAtLimit = isSpoonAtLimit;
            bool showRefills = visible && activeState == WaxAtelierGuideState.LoadBeads;
            playUiSnapshot.CanRefillRed = showRefills && CanOfferFreeRefill("red");
            playUiSnapshot.CanRefillGold = showRefills && CanOfferFreeRefill("gold");
            playUiSnapshot.LoadableLots = playUiLoadLots;
            playUiSnapshot.LoadedBeadColors = playUiLoadedBeadColors;
            playUiSnapshot.IsHeating = beadMelting.Heating;
            playUiSnapshot.SpoonTemperature = beadMelting.SpoonTemperature;
            int spoonPortions = fluid.SpoonParticleCount + remainingPortions;
            playUiSnapshot.MeltFraction = spoonPortions > 0 ? Mathf.Clamp01(fluid.SpoonLiquidCount / (float)spoonPortions) : 0f;
            playUiSnapshot.AllSpoonWaxMelted = (step == WaxWorkStep.Melt || step == WaxWorkStep.Pour)
                && CaptureWorkFlowSnapshot().AllSpoonWaxMelted;
            playUiSnapshot.IsSpoonMoving = spoonStationMotion.IsMoving;
            playUiSnapshot.IsSpoonOverFurnace = spoonStationMotion.Station == WaxSpoonStation.Furnace;
            playUiSnapshot.IsSpoonAtWork = spoonStationMotion.Station == WaxSpoonStation.Work;
            playUiSnapshot.IsSpatulaInserted = spatulaInserted;
            playUiSnapshot.IsHeatingCloseupActive = IsMeltDragStirTarget;
            playUiSnapshot.CanTiltSpoon = canTiltSpoon;
            playUiSnapshot.SpoonTiltDegrees = spoonTiltDegrees;
            playUiSnapshot.IsAtMaxTilt = spoonTiltDegrees >= MaxSpoonTiltDegrees;
            playUiSnapshot.NormalPouredCount = fluid.NormalPouredCount;
            playUiSnapshot.CanToggleFrame = canToggleFrame;
            playUiSnapshot.CanSwitchToStamp = canSwitchToStamp;
            playUiSnapshot.CanStartPress = canStartPress;
            playUiSnapshot.HeadName = WaxHeadCatalog.EquippedDefinition(productState).DisplayName;
            playUiSnapshot.PressSpeed = EffectivePressSpeed;
            playUiSnapshot.MinimumGap = EffectiveMinimumGap;
            playUiSnapshot.CanCycleGap = !IsPressParametersFixed && !meltingMode && canStartPress && !SheetReturnBlocked;
            playUiSnapshot.SheetReturnBlocked = SheetReturnBlocked;
            playUiSnapshot.HasCastSession = productState.CastSession != null;
            playUiSnapshot.IsReleasing = releasing;
            playUiSnapshot.IsPressed = !meltingMode && pressed;
            playUiSnapshot.HasReleasedImprint = HasReleasedImprint;
            playUiSnapshot.CanReleaseHead = fluid.CanReleaseHead;
            playUiSnapshot.CanRaiseHead = canRaiseHead;
            playUiSnapshot.CanFinishPiece = CanFinishPiece && !SheetReturnBlocked;
            playUiSnapshot.CanPaintFinishedPiece = CanPaintFinishedPieceOnTray;
            playUiSnapshot.CanReset = !SheetReturnBlocked;
            playUiSnapshot.ReleaseSolidification = ReleaseSolidification;
            playUiSnapshot.ReleaseTemperatureCeiling = ReleaseThreshold < 1f ? WaxFluidSimulation.HeadReleaseTemperatureCeiling : (float?)null;
            playUiSnapshot.PouredTemperature = fluid.ThermalPouredCount > 0 ? fluid.PouredTemperature : (float?)null;

            playUiBlendingItems.Clear();
            playUiBlendingSelectedMaterials.Clear();
            playUiBlendingShapes.Clear();
            if (isBlending)
            {
                blendingSession.PruneSelection(productState);
                blendingSession.EnsureValidShape(productState);
                WaxInventoryQuery.SortInto(productState.Lots, blendingLotSort, playUiBlendingLots);
                for (int i = 0; i < playUiBlendingLots.Count; i++)
                {
                    WaxLot lot = playUiBlendingLots[i];
                    bool selected = blendingSession.TryGetSelectedGrams(lot.LotId, out decimal selectedGrams);
                    Color meanColor = lot.MeanColor;
                    string colorName = WaxBlendingPresentation.DescribeColorName(meanColor);
                    string shapeLabel = MouldName(lot.ShapeId);
                    string kindLabel = WaxBlendingPresentation.FormatKindRatios(lot.KindRatios);
                    string label = selected
                        ? $"#{lot.LotId} {colorName} {shapeLabel} {selectedGrams:0.###}/{lot.AmountGrams:0.###}g"
                        : $"#{lot.LotId} {colorName} {shapeLabel} {lot.AmountGrams:0.###}g";
                    playUiBlendingItems.Add(new WaxPlayUiBlendingLotItem(
                        lot.LotId,
                        label,
                        selected,
                        meanColor,
                        colorName,
                        shapeLabel,
                        kindLabel,
                        selected ? selectedGrams : 0m,
                        lot.AmountGrams));
                }
                blendingSession.CopySelectedMaterials(productState, playUiBlendingSelectedMaterials);
                for (int i = 0; i < WaxShopCatalog.AllMoulds.Count; i++)
                {
                    WaxMouldDefinition mould = WaxShopCatalog.AllMoulds[i];
                    if (!mould.IsDefaultOwned && !productState.OwnedMouldIds.Contains(mould.MouldId)) continue;
                    playUiBlendingShapes.Add(new WaxPlayUiBlendingShapeItem(
                        mould.MouldId,
                        MouldName(mould.MouldId),
                        blendingSession.SelectedShapeId == mould.MouldId));
                }
                playUiSnapshot.BlendingHasAvailableLots = blendingSession.HasAvailableLots(productState);
                playUiSnapshot.BlendingNextActionLine = blendingSession.FormatNextAction(productState);
                playUiSnapshot.BlendingSelectedLotCount = blendingSession.SelectedLotCount;
                playUiSnapshot.BlendingSelectedGrams = blendingSession.SelectedTotalGrams;
                playUiSnapshot.CanUndoBlendingSelection = blendingSession.CanUndoLastSelection;
                playUiSnapshot.CanExecuteManualBlend = blendingSession.CanExecuteManualBlend(productState);
                playUiSnapshot.BlendingStatusMessage = blendingSession.StatusMessage;
                playUiSnapshot.BlendingPreview = blendingSession.TryBuildManualBlendPreview(productState, out WaxBlendingResultPreview preview)
                    ? preview
                    : null;
            }
            else
            {
                playUiSnapshot.BlendingHasAvailableLots = false;
                playUiSnapshot.BlendingNextActionLine = string.Empty;
                playUiSnapshot.BlendingSelectedLotCount = 0;
                playUiSnapshot.BlendingSelectedGrams = 0m;
                playUiSnapshot.CanUndoBlendingSelection = false;
                playUiSnapshot.CanExecuteManualBlend = false;
                playUiSnapshot.BlendingStatusMessage = string.Empty;
                playUiSnapshot.BlendingPreview = null;
            }
            playUiSnapshot.BlendingLots = playUiBlendingItems;
            playUiSnapshot.BlendingSelectedMaterials = playUiBlendingSelectedMaterials;
            playUiSnapshot.BlendingShapes = playUiBlendingShapes;

            playCanvasUi.Sync(playUiSnapshot);
            SyncSpoonLoadingOverlay();
        }

        private string FormatPlayUiLotKind(IReadOnlyDictionary<WaxKind, decimal> ratios)
        {
            string kind = WaxKindLabel(fluid.Kind);
            if (ratios != null)
            {
                int positiveCount = 0;
                WaxKind dominantKind = default;
                decimal dominantRatio = 0m;
                foreach (var pair in ratios)
                {
                    if (pair.Value <= 0m) continue;
                    positiveCount++;
                    if (positiveCount == 1
                        || pair.Value > dominantRatio
                        || (pair.Value == dominantRatio && pair.Key < dominantKind))
                    {
                        dominantKind = pair.Key;
                        dominantRatio = pair.Value;
                    }
                }
                if (positiveCount > 0) kind = WaxKindLabel(dominantKind);
                if (positiveCount > 1) kind = $"混合（{kind}）";
            }
            return kind;
        }

        private void ProcessPlayCanvasHoldInputs()
        {
            if (playCanvasUi == null || !playCanvasUi.IsVisible) return;
            if (inventoryOpen || encyclopediaOpen || IsBlendingScreenOpen) return;
            if (!meltingMode || spoonStationMotion.IsMoving) return;
            bool increase = playCanvasUi.IsTiltIncreaseHeld;
            bool decrease = playCanvasUi.IsTiltDecreaseHeld;
            if (increase || decrease)
                HandleSpoonTilt(decrease, increase, level: false);
        }

        private bool CanOfferFreeRefill(string colourId)
        {
            if (productState.MoneyYen >= WaxFreeRefill.MoneyThresholdYen ||
                !productState.UnlockedColourIds.Contains(colourId)) return false;

            // 補充処理と同じく、分割時のRGBの丸めを許容して単色ロットの重量を合算する。
            var units = WaxParticleColor.Palette[WaxShopCatalog.Find(colourId).PaletteIndex].Units;
            decimal stockGrams = 0m;
            foreach (var lot in productState.Lots)
            {
                var totals = lot.ColourTotals;
                if (totals.IsZero) continue;
                decimal count = lot.AmountGrams / WaxBeadMelting.GramsPerParticle;
                if (System.Math.Abs(totals.R - units.x * count) < 1m &&
                    System.Math.Abs(totals.G - units.y * count) < 1m &&
                    System.Math.Abs(totals.B - units.z * count) < 1m)
                    stockGrams += lot.AmountGrams;
            }

            decimal missing = WaxBeadMelting.GramsPerBead * WaxFreeRefill.WorkPieces - stockGrams;
            return decimal.Round(missing / WaxBeadMelting.GramsPerParticle, 0) > 0m;
        }

        private void PlayUiFreeRefill(string colourId)
        {
            if (!ShouldShowPlayCanvas || IsBlendingScreenOpen || workFlow.CurrentStep != WaxWorkStep.LoadBeads)
                return;
            CommitWorkshopTransaction(id => WaxFreeRefill.TryRefill(productState, productTransactions, id, colourId));
            SyncPlayCanvasUi();
        }

        private bool CanLoadBeadFromPlayUi()
        {
            if (fluid == null || productState == null || beadMelting == null) return false;
            if (!meltingMode && (SheetReturnBlocked || productState.CastSession != null)) return false;

            for (int i = 0; i < productState.Lots.Count; i++)
            {
                if (WaxWorkshopAdapter.AvailableBeads(productState.Lots[i]) >= 1m)
                    return true;
            }
            return false;
        }

        private bool CanLoadOneBeadFromLot(long lotId)
        {
            if (fluid == null || productState == null || beadMelting == null || lotId == 0) return false;
            if (!meltingMode || !fluid.SpoonActive) return false;
            if (beadMelting.LoadedBeadCount >= WaxBeadMelting.MaximumBeads) return false;
            int capacity = fluid.Capacity - fluid.Count - beadMelting.RemainingPortions;
            if (capacity < Mathf.Max(1, fluid.PortionsPerBead)) return false;
            WaxLot lot = productState.FindLot(lotId);
            return lot != null && WaxWorkshopAdapter.TrayLoadCount(lot, beadMelting, bulk: false) > 0;
        }

        private void PlayUiLoadFirstAvailableOneBead()
        {
            if (!meltingMode)
            {
                if (SheetReturnBlocked || !CancelMouldCastIfActive()) return;
                SelectTrialMode(true);
            }
            if (!TryFindFirstLoadableTrayLot(out long lotId)) return;
            PlayUiLoadLotOneBead(lotId);
        }

        // 項目367：お着替え風パネルから1回押し＝ちょうど1粒だけ装填する（既存のトレイ装填経路を再利用）。
        internal bool PlayUiLoadLotOneBead(long lotId)
        {
            if (!meltingMode)
            {
                if (SheetReturnBlocked || !CancelMouldCastIfActive()) return false;
                SelectTrialMode(true);
            }
            if (!CanLoadOneBeadFromLot(lotId)) return false;
            int beforeCount = beadMelting.LoadedBeadCount;
            LoadFromTray(lotId, bulk: false);
            bool loaded = beadMelting.LoadedBeadCount == beforeCount + 1;
            UpdateWorkFlow();
            SyncPlayCanvasUi();
            return loaded;
        }

        // 項目384：実プレイの投入工程で指定したスプーンローカル XZ へちょうど1粒装填する（既存の LoadFromTray 経路）。
        internal bool TryPlayUiLoadLotOneBeadAt(long lotId, Vector2 spoonLocalXZ)
        {
            if (!IsSpoonLoadingDragPlaceTarget) return false;
            if (!WaxMeltingStage.IsWithinSpoonBowl(spoonLocalXZ)) return false;
            if (!CanLoadOneBeadFromLot(lotId)) return false;
            Vector2 clamped = WaxMeltingStage.ClampDropPoint(spoonLocalXZ);
            int beforeCount = beadMelting.LoadedBeadCount;
            LoadFromTray(lotId, bulk: false, placementXZ: clamped);
            bool loaded = beadMelting.LoadedBeadCount == beforeCount + 1;
            UpdateWorkFlow();
            SyncPlayCanvasUi();
            return loaded;
        }

        // 項目384：溶かす前に配置済みの粒をスプーン内の別位置へ置き直す（在庫は一切増減しない）。
        internal bool TryPlayUiRepositionBead(int beadIndex, Vector2 spoonLocalXZ)
        {
            if (!IsSpoonLoadingDragPlaceTarget || beadMelting == null || meltingStage == null) return false;
            if (beadIndex < 0 || beadIndex >= beadMelting.LoadedBeadCount) return false;
            if (beadMelting.RemainingParticles(beadIndex) < beadMelting.PortionsPerBead) return false;
            if (!WaxMeltingStage.IsWithinSpoonBowl(spoonLocalXZ)) return false;
            Vector2 clamped = WaxMeltingStage.ClampDropPoint(spoonLocalXZ);
            if (!beadMelting.TrySetBeadEmissionOrigin(beadIndex, clamped)) return false;
            if (!meltingStage.PlaceBeadAt(beadMelting, beadIndex, clamped)) return false;
            UpdateTrialPresentation();
            SyncPlayCanvasUi();
            return true;
        }

        internal bool BeginSpoonLoadingLotDrag(long lotId, Vector2 screenPosition)
        {
            EnsureAtelierRealPlayCursorVisible();
            if (!IsSpoonLoadingDragPlaceTarget || !CanLoadOneBeadFromLot(lotId))
            {
                CancelSpoonLoadingDrag();
                return false;
            }
            spoonDragMode = WaxSpoonDragPlaceMode.FromLotCard;
            spoonDragLotId = lotId;
            spoonDragBeadIndex = -1;
            UpdateSpoonLoadingLotDragPreview(lotId, screenPosition);
            return true;
        }

        internal void UpdateSpoonLoadingLotDrag(long lotId, Vector2 screenPosition)
        {
            EnsureAtelierRealPlayCursorVisible();
            if (spoonDragMode != WaxSpoonDragPlaceMode.FromLotCard || spoonDragLotId != lotId) return;
            if (!IsSpoonLoadingDragPlaceTarget || !CanLoadOneBeadFromLot(lotId))
            {
                CancelSpoonLoadingDrag();
                return;
            }
            UpdateSpoonLoadingLotDragPreview(lotId, screenPosition);
        }

        internal bool EndSpoonLoadingLotDrag(long lotId, Vector2 screenPosition)
        {
            EnsureAtelierRealPlayCursorVisible();
            bool wasActive = spoonDragMode == WaxSpoonDragPlaceMode.FromLotCard && spoonDragLotId == lotId;
            CancelSpoonLoadingDrag();
            if (!wasActive || !IsSpoonLoadingDragPlaceTarget || spoonLoadingOverlay == null) return false;
            if (playCanvasUi != null && playCanvasUi.IsScreenPointOverUi(screenPosition)) return false;
            if (!spoonLoadingOverlay.TryProjectScreenToSpoonXZ(screenPosition, out Vector2 spoonLocalXZ)) return false;
            if (!WaxMeltingStage.IsWithinSpoonBowl(spoonLocalXZ)) return false;
            return TryPlayUiLoadLotOneBeadAt(lotId, spoonLocalXZ);
        }

        internal void CancelSpoonLoadingDrag()
        {
            spoonDragMode = WaxSpoonDragPlaceMode.None;
            spoonDragLotId = 0;
            spoonDragBeadIndex = -1;
            spoonLoadingOverlay?.SetDragPreview(false, Vector2.zero, null, Color.white);
            playCanvasUi?.SetLoadDragGhost(false, Vector2.zero, Color.white, validDropTarget: false);
        }

        internal void ApplySpoonLoadingBeadDragScreenInput(
            Vector2 screenPosition,
            bool leftPressedThisFrame,
            bool leftHeld,
            bool leftReleasedThisFrame,
            bool pointerOverUi)
        {
            EnsureAtelierRealPlayCursorVisible();
            // ロットカードからのドラッグ中は Unity EventSystem 側が処理する。
            if (spoonDragMode == WaxSpoonDragPlaceMode.FromLotCard) return;

            if (!IsSpoonLoadingDragPlaceTarget || spoonLoadingOverlay == null)
            {
                if (spoonDragMode == WaxSpoonDragPlaceMode.RepositionBead)
                    CancelSpoonLoadingDrag();
                return;
            }

            if (leftReleasedThisFrame)
            {
                if (spoonDragMode == WaxSpoonDragPlaceMode.RepositionBead)
                {
                    int beadIndex = spoonDragBeadIndex;
                    CancelSpoonLoadingDrag();
                    if (!pointerOverUi
                        && spoonLoadingOverlay.TryProjectScreenToSpoonXZ(screenPosition, out Vector2 dropXZ)
                        && WaxMeltingStage.IsWithinSpoonBowl(dropXZ))
                    {
                        TryPlayUiRepositionBead(beadIndex, dropXZ);
                    }
                }
                return;
            }

            if (leftPressedThisFrame)
            {
                if (pointerOverUi || !leftHeld)
                {
                    if (spoonDragMode == WaxSpoonDragPlaceMode.RepositionBead)
                        CancelSpoonLoadingDrag();
                    return;
                }
                if (spoonLoadingOverlay.TryPickDisplayedBead(screenPosition, out int pickedIndex)
                    && beadMelting != null
                    && pickedIndex < beadMelting.LoadedBeadCount
                    && beadMelting.RemainingParticles(pickedIndex) >= beadMelting.PortionsPerBead)
                {
                    spoonDragMode = WaxSpoonDragPlaceMode.RepositionBead;
                    spoonDragLotId = 0;
                    spoonDragBeadIndex = pickedIndex;
                    UpdateSpoonLoadingRepositionPreview(pickedIndex, screenPosition, pointerOverUi: false);
                }
                return;
            }

            if (spoonDragMode == WaxSpoonDragPlaceMode.RepositionBead)
            {
                if (!leftHeld)
                {
                    CancelSpoonLoadingDrag();
                    return;
                }
                UpdateSpoonLoadingRepositionPreview(spoonDragBeadIndex, screenPosition, pointerOverUi);
            }
        }

        private void UpdateSpoonLoadingLotDragPreview(long lotId, Vector2 screenPosition)
        {
            WaxLot lot = productState?.FindLot(lotId);
            if (lot == null || spoonLoadingOverlay == null || meltingStage == null) return;
            Color swatch = lot.MeanColor;
            bool overUi = playCanvasUi != null && playCanvasUi.IsScreenPointOverUi(screenPosition);
            Vector2 hitXZ = default;
            bool validDrop = !overUi
                && spoonLoadingOverlay.TryProjectScreenToSpoonXZ(screenPosition, out hitXZ)
                && WaxMeltingStage.IsWithinSpoonBowl(hitXZ);
            if (validDrop)
            {
                float smoothness;
                Mesh mesh = meltingStage.ResolveBeadMeshForShape(lot.ShapeId, out smoothness);
                spoonLoadingOverlay.SetDragPreview(true, hitXZ, mesh, swatch, smoothness, lot.ShapeId);
            }
            else
            {
                spoonLoadingOverlay.SetDragPreview(false, Vector2.zero, null, swatch);
            }
            playCanvasUi?.SetLoadDragGhost(true, screenPosition, swatch, validDrop);
        }

        private void UpdateSpoonLoadingRepositionPreview(int beadIndex, Vector2 screenPosition, bool pointerOverUi)
        {
            if (beadMelting == null || spoonLoadingOverlay == null || meltingStage == null
                || beadIndex < 0 || beadIndex >= beadMelting.LoadedBeadCount)
            {
                CancelSpoonLoadingDrag();
                return;
            }
            Color swatch = WaxParticleColor.ToColor(beadMelting.ColorUnitsForBead(beadIndex));
            Vector2 hitXZ = default;
            bool validDrop = !pointerOverUi
                && spoonLoadingOverlay.TryProjectScreenToSpoonXZ(screenPosition, out hitXZ)
                && WaxMeltingStage.IsWithinSpoonBowl(hitXZ);
            if (validDrop)
            {
                float smoothness;
                string shapeId = beadMelting.ShapeIdForBead(beadIndex);
                Mesh mesh = meltingStage.ResolveBeadMeshForShape(shapeId, out smoothness);
                spoonLoadingOverlay.SetDragPreview(true, hitXZ, mesh, swatch, smoothness, shapeId);
            }
            else
            {
                spoonLoadingOverlay.SetDragPreview(false, Vector2.zero, null, swatch);
            }
            playCanvasUi?.SetLoadDragGhost(true, screenPosition, swatch, validDrop);
        }

        internal bool PlayUiProceedToMelt()
        {
            if (beadMelting == null || beadMelting.LoadedBeadCount <= 0) return false;
            CancelSpoonLoadingDrag();
            spoonLoadingConfirmed = true;
            UpdateWorkFlow();
            SyncPlayCanvasUi();
            return workFlow.CurrentStep != WaxWorkStep.LoadBeads;
        }

        private void PlayUiProceedToPour()
        {
            if (!ShouldShowPlayCanvas || IsBlendingScreenOpen || !meltingMode) return;
            if (workFlow.ProceedToPour()) UpdateWorkFlow();
        }

        // 項目390：装備変更直後も、374の座り高さを確定してから直接炉上に置く。
        private void PlayUiMoveSpoonToFurnace()
        {
            if (IsAtelierRealPlayUiTarget && productState != null)
                ApplyEquippedFurnace();
            MoveSpoonTo(WaxSpoonStation.Furnace, immediate: IsAtelierRealPlayUiTarget);
            SyncPlayCanvasUi();
        }

        private void PlayUiMoveSpoonToWork()
        {
            MoveSpoonTo(WaxSpoonStation.Work);
            SyncPlayCanvasUi();
        }

        private void PlayUiLevelSpoon()
        {
            if (!meltingMode || spoonStationMotion.IsMoving) return;
            HandleSpoonTilt(decrease: false, increase: false, level: true);
            SyncPlayCanvasUi();
        }

        private void PlayUiTogglePressFrame()
        {
            bool canToggle = meltingMode || (!pressed && !releasing && stampHeight >= RaisedStampHeight);
            if (!canToggle) return;
            fluid.SetPressFrame(!fluid.PressFrame.HasValue);
            workbenchStage?.UpdatePressFrame(fluid.PressFrame);
            SyncPlayCanvasUi();
        }

        private void PlayUiRemovePressFrame()
        {
            if (!fluid.PressFrame.HasValue) return;
            bool canToggle = meltingMode || (!pressed && !releasing && stampHeight >= RaisedStampHeight);
            if (!canToggle) return;
            fluid.SetPressFrame(false);
            workbenchStage?.UpdatePressFrame(fluid.PressFrame);
            SyncPlayCanvasUi();
        }

        private void PlayUiSwitchToStampForPress()
        {
            if (!meltingMode || SheetReturnBlocked || productState?.CastSession != null || fluid.NormalPouredCount <= 0)
                return;
            SelectTrialMode(false);
            UpdateWorkFlow();
            SyncPlayCanvasUi();
        }

        private void PlayUiStartPress()
        {
            TryExecuteFirstPersonAction(WaxInteractAction.StartPress);
            UpdateWorkFlow();
            SyncPlayCanvasUi();
        }

        private void PlayUiRaiseHead()
        {
            TryExecuteFirstPersonAction(WaxInteractAction.ReleaseHead);
            SyncPlayCanvasUi();
        }

        private void PlayUiFinishPiece()
        {
            TryFinishPiece();
            SyncPlayCanvasUi();
        }

        private void PlayUiToggleBlending()
        {
            if (IsBlendingScreenOpen) TryExitBlendingScreen();
            else TryEnterBlendingScreen();
        }

        private void PlayUiToggleSitStand()
        {
            if (!IsAtelierRealPlayUiTarget) return;
            if (playMode.IsFreeWalkFirstPerson) TrySitAtWorkshopDesk();
            else if (playMode.IsSeatedFirstPerson) TryStandUpFromWorkshopDesk();
        }

        private string ResolveWorkshopWalkPrompt()
        {
            if (WaxRoomLayout.IsNearWorkshopDoor(firstPersonPosition))
                return $"{WaxRoomLayout.WorkshopDoorLabel}　|　F：{WaxRoomLayout.SalesFloorDisplayName}へ移動";
            if (WaxRoomLayout.IsNearWorkshopDesk(firstPersonPosition))
                return "作業机　|　E / F：机に座って作業する";
            return string.Empty;
        }

        private void PlayUiGoToShop()
        {
            if (gameObject.scene.name != "Atelier") return;
            productSave.Save(productState);
            SetFirstPersonCursorLock(false);
            SceneManager.LoadScene("Shop");
        }

        private void PlayUiResetTrial()
        {
            ResetTrial();
        }

        private void PlayUiToggleBlendingLot(long lotId)
        {
            if (!IsBlendingScreenOpen || lotId == 0) return;
            blendingSession.ToggleLot(productState, lotId);
            if (blendingSession.TryGetSelectedGrams(lotId, out decimal grams))
                blendingGramInputs[lotId] = grams.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            else
                blendingGramInputs.Remove(lotId);
            SyncPlayCanvasUi();
        }

        private void PlayUiAdjustBlendingLotGrams(long lotId, decimal deltaGrams)
        {
            if (!IsBlendingScreenOpen || lotId == 0) return;
            blendingSession.TryAdjustLotGrams(productState, lotId, deltaGrams);
            if (blendingSession.TryGetSelectedGrams(lotId, out decimal grams))
                blendingGramInputs[lotId] = grams.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            else
                blendingGramInputs.Remove(lotId);
            SyncPlayCanvasUi();
        }

        private void PlayUiSelectFullBlendingLot(long lotId)
        {
            if (!IsBlendingScreenOpen || lotId == 0) return;
            blendingSession.TrySelectFullLot(productState, lotId);
            if (blendingSession.TryGetSelectedGrams(lotId, out decimal grams))
                blendingGramInputs[lotId] = grams.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            SyncPlayCanvasUi();
        }

        private void PlayUiUndoLastBlendingSelection()
        {
            if (!IsBlendingScreenOpen) return;
            if (blendingSession.TryUndoLastSelection(out long removedLotId))
            {
                blendingGramInputs.Remove(removedLotId);
                blendingSession.StatusMessage = $"直前の材料（#{removedLotId}）を取り消しました。";
            }
            SyncPlayCanvasUi();
        }

        private void PlayUiSelectBlendingShape(string shapeId)
        {
            if (!IsBlendingScreenOpen) return;
            blendingSession.TrySetShape(productState, shapeId);
            SyncPlayCanvasUi();
        }

        private void PlayUiClearBlendingSelection()
        {
            if (!IsBlendingScreenOpen) return;
            blendingSession.ClearSelection();
            blendingGramInputs.Clear();
            blendingSession.StatusMessage = "選択を全部戻しました。";
            SyncPlayCanvasUi();
        }
    }
}
