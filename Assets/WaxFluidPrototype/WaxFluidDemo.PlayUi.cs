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
        private WaxSpoonLoadingOverlay spoonLoadingOverlay;
        private bool showProductionImGuiInRealPlay;
        private bool spoonLoadingConfirmed;
        private bool meltEnlargedViewOpen;
        private readonly List<WaxLot> playUiBlendingLots = new();
        private readonly List<WaxPlayUiBlendingLotItem> playUiBlendingItems = new();
        private readonly List<WaxPlayUiLoadLotItem> playUiLoadLots = new();
        private readonly List<Color> playUiLoadedBeadColors = new();
        private readonly WaxPlayUiSnapshot playUiSnapshot = new();

        internal WaxSpoonLoadingOverlay SpoonLoadingOverlay => spoonLoadingOverlay;

        internal bool IsTrialScene => WaxPlayCanvasUi.IsTrialSceneName(gameObject.scene.name);

        internal bool IsAtelierRealPlayUiTarget =>
            WaxPlayCanvasUi.IsRealPlayUiTarget(playMode.Current, gameObject.scene.name);

        // 項目371：実プレイでは加熱ボタンを廃止し、溶かす工程かつスプーンが炉の上にある間だけ自動で加熱を ON にする。
        internal bool IsRealPlayAutoHeatingTarget => IsAtelierRealPlayUiTarget;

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

        internal static bool ShouldShowMeltEnlargedOverlay(
            bool shouldShowPlayCanvas,
            bool isBlendingScreenOpen,
            bool isEncyclopediaPreviewActive,
            bool inventoryOpen,
            bool isScreenOverlayOpen,
            bool meltingMode,
            WaxWorkStep workStep,
            bool meltEnlargedViewOpen)
            => shouldShowPlayCanvas
                && !isBlendingScreenOpen
                && !isEncyclopediaPreviewActive
                && !inventoryOpen
                && !isScreenOverlayOpen
                && meltingMode
                && workStep == WaxWorkStep.Melt
                && meltEnlargedViewOpen;

        internal bool IsMeltEnlargedViewActive =>
            ShouldShowMeltEnlargedOverlay(
                ShouldShowPlayCanvas,
                IsBlendingScreenOpen,
                IsEncyclopediaPreviewActive,
                inventoryOpen,
                IsScreenOverlayOpen,
                meltingMode,
                workFlow.CurrentStep,
                meltEnlargedViewOpen);

        internal bool ShouldShowSpoonLoadingOverlay =>
            (ShouldShowPlayCanvas
                && !IsBlendingScreenOpen
                && !IsEncyclopediaPreviewActive
                && !inventoryOpen
                && !IsScreenOverlayOpen
                && workFlow.CurrentStep == WaxWorkStep.LoadBeads)
            || IsMeltEnlargedViewActive;

        internal void ToggleProductionImGui()
        {
            if (!IsAtelierRealPlayUiTarget) return;
            showProductionImGuiInRealPlay = !showProductionImGuiInRealPlay;
            if (!showProductionImGuiInRealPlay && focusFinishedTray) SetFinishedTrayFocus(false);
            if (showProductionImGuiInRealPlay)
            {
                meltEnlargedViewOpen = false;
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
            meltEnlargedViewOpen = false;
            spoonLoadingOverlay?.Dispose();
            spoonLoadingOverlay = new WaxSpoonLoadingOverlay(transform, litShader);
            playCanvasUi?.Dispose();
            playCanvasUi = new WaxPlayCanvasUi(transform, BuildPlayUiActions());
            SyncPlayCanvasUi();
        }

        private WaxPlayUiActions BuildPlayUiActions() => new()
        {
            LoadOneBead = PlayUiLoadFirstAvailableOneBead,
            LoadOneBeadFromLot = lotId => PlayUiLoadLotOneBead(lotId),
            FreeRefill = PlayUiFreeRefill,
            ProceedToMelt = () => PlayUiProceedToMelt(),
            ProceedToPour = PlayUiProceedToPour,
            MoveSpoonToFurnace = PlayUiMoveSpoonToFurnace,
            MoveSpoonToWork = PlayUiMoveSpoonToWork,
            ToggleStirring = PlayUiToggleStirring,
            ToggleMeltEnlargedView = () => PlayUiToggleMeltEnlargedView(),
            LevelSpoon = PlayUiLevelSpoon,
            TogglePressFrame = PlayUiTogglePressFrame,
            RemovePressFrame = PlayUiRemovePressFrame,
            SwitchToStampForPress = PlayUiSwitchToStampForPress,
            StartPress = PlayUiStartPress,
            CyclePressSpeed = CyclePressSpeed,
            CycleGap = CycleGap,
            RaiseHead = PlayUiRaiseHead,
            FinishPiece = PlayUiFinishPiece,
            ToggleBlending = PlayUiToggleBlending,
            GoToShop = PlayUiGoToShop,
            ResetTrial = PlayUiResetTrial,
            ToggleBlendingLot = PlayUiToggleBlendingLot,
            ClearBlendingSelection = PlayUiClearBlendingSelection,
            ExecuteManualBlend = () => TryExecuteManualBlendFromUi(),
            ExitBlending = () => TryExitBlendingScreen(),
        };

        internal void SyncSpoonLoadingOverlay()
        {
            if (spoonLoadingOverlay == null) return;
            bool meltView = IsMeltEnlargedViewActive;
            if (!meltView && IsFirstPersonMode && manualStirring)
            {
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
            }
            if (!ShouldShowSpoonLoadingOverlay || demoCamera == null || meltingStage == null || beadMelting == null)
            {
                spoonLoadingOverlay.Hide();
                return;
            }
            if (meltingMode)
                meltingStage.Update(true, beadMelting, dropPointXZ, selectingDropPosition, ShouldShowWorldStirrer);
            spoonLoadingOverlay.ShowAndSync(
                demoCamera,
                WaxSpoonModelCatalog.EquippedModel(productState),
                meltingStage,
                beadMelting,
                showStirrer: meltView,
                stirrerShape: fluid != null ? fluid.StirrerShape : WaxStirrerShape.Rod,
                meltViewLayout: meltView);
        }

        internal void SyncPlayCanvasUi()
        {
            if (playCanvasUi == null || fluid == null || productState == null) return;
            SyncAutoHeating();
            if (meltEnlargedViewOpen && (!ShouldShowPlayCanvas || !meltingMode || workFlow.CurrentStep != WaxWorkStep.Melt))
            {
                meltEnlargedViewOpen = false;
                if (manualStirring)
                {
                    manualStirring = false;
                    manualStirVelocity = Vector3.zero;
                }
            }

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
                    lot.AmountGrams));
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
            playUiSnapshot.IsStirring = stirring;
            playUiSnapshot.IsMeltEnlargedViewOpen = IsMeltEnlargedViewActive;
            playUiSnapshot.CanTiltSpoon = canTiltSpoon;
            playUiSnapshot.SpoonTiltDegrees = spoonTiltDegrees;
            playUiSnapshot.IsAtMaxTilt = spoonTiltDegrees >= MaxSpoonTiltDegrees;
            playUiSnapshot.NormalPouredCount = fluid.NormalPouredCount;
            playUiSnapshot.CanToggleFrame = canToggleFrame;
            playUiSnapshot.CanSwitchToStamp = canSwitchToStamp;
            playUiSnapshot.CanStartPress = canStartPress;
            playUiSnapshot.HeadName = WaxHeadCatalog.EquippedDefinition(productState).DisplayName;
            playUiSnapshot.PressSpeed = PressSpeeds[pressSpeedIndex];
            playUiSnapshot.MinimumGap = LoweredStampHeights[gapIndex];
            playUiSnapshot.CanCycleGap = !meltingMode && canStartPress && !SheetReturnBlocked;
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
            if (isBlending)
            {
                blendingSession.PruneSelection(productState);
                WaxInventoryQuery.SortInto(productState.Lots, blendingLotSort, playUiBlendingLots);
                int count = Mathf.Min(playUiBlendingLots.Count, WaxPlayCanvasUi.MaxBlendingLotRows);
                for (int i = 0; i < count; i++)
                {
                    WaxLot lot = playUiBlendingLots[i];
                    bool selected = blendingSession.TryGetSelectedGrams(lot.LotId, out decimal selectedGrams);
                    string label = selected
                        ? $"#{lot.LotId} {MouldName(lot.ShapeId)} {selectedGrams:0.###}/{lot.AmountGrams:0.###}g"
                        : $"#{lot.LotId} {MouldName(lot.ShapeId)} {lot.AmountGrams:0.###}g";
                    playUiBlendingItems.Add(new WaxPlayUiBlendingLotItem(lot.LotId, label, selected));
                }
                playUiSnapshot.BlendingSelectedLotCount = blendingSession.SelectedLotCount;
                playUiSnapshot.BlendingSelectedGrams = blendingSession.SelectedTotalGrams;
                playUiSnapshot.CanExecuteManualBlend = blendingSession.CanExecuteManualBlend(productState);
                playUiSnapshot.BlendingStatusMessage = blendingSession.StatusMessage;
            }
            else
            {
                playUiSnapshot.BlendingSelectedLotCount = 0;
                playUiSnapshot.BlendingSelectedGrams = 0m;
                playUiSnapshot.CanExecuteManualBlend = false;
                playUiSnapshot.BlendingStatusMessage = string.Empty;
            }
            playUiSnapshot.BlendingLots = playUiBlendingItems;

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

        internal bool PlayUiProceedToMelt()
        {
            if (beadMelting == null || beadMelting.LoadedBeadCount <= 0) return false;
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

        // 項目377：実プレイの［炉へ移動］は 374 座り高さ補正込みの着座位置まで一動作で運ぶ。
        // スプーン／炉モデル変更直後でも Update 待ちなく正規の着座高さを目的地へ確定してから移動を開始する。
        private void PlayUiMoveSpoonToFurnace()
        {
            if (IsAtelierRealPlayUiTarget && productState != null)
                ApplyEquippedFurnace();
            MoveSpoonTo(WaxSpoonStation.Furnace);
            SyncPlayCanvasUi();
        }

        private void PlayUiMoveSpoonToWork()
        {
            MoveSpoonTo(WaxSpoonStation.Work);
            SyncPlayCanvasUi();
        }

        private void PlayUiToggleStirring()
        {
            if (!meltingMode) return;
            manualStirring = false;
            manualStirVelocity = Vector3.zero;
            ToggleStirring();
            SyncPlayCanvasUi();
        }

        internal bool PlayUiToggleMeltEnlargedView()
        {
            if (!ShouldShowPlayCanvas || !meltingMode || workFlow.CurrentStep != WaxWorkStep.Melt)
            {
                meltEnlargedViewOpen = false;
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
                SyncPlayCanvasUi();
                return false;
            }
            if (!meltEnlargedViewOpen && spoonStationMotion.IsMoving)
                return false;
            meltEnlargedViewOpen = !meltEnlargedViewOpen;
            if (!meltEnlargedViewOpen)
            {
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
            }
            SyncPlayCanvasUi();
            return meltEnlargedViewOpen;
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

        private void PlayUiClearBlendingSelection()
        {
            if (!IsBlendingScreenOpen) return;
            blendingSession.ClearSelection();
            blendingGramInputs.Clear();
            blendingSession.StatusMessage = "選択をクリアしました。";
            SyncPlayCanvasUi();
        }
    }
}
