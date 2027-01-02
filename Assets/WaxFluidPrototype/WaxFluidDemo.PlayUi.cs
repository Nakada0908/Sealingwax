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
        private bool showProductionImGuiInRealPlay;
        private readonly List<WaxLot> playUiBlendingLots = new();
        private readonly List<WaxPlayUiBlendingLotItem> playUiBlendingItems = new();
        private readonly WaxPlayUiSnapshot playUiSnapshot = new();

        internal bool IsTrialScene => WaxPlayCanvasUi.IsTrialSceneName(gameObject.scene.name);

        internal bool IsAtelierRealPlayUiTarget =>
            WaxPlayCanvasUi.IsRealPlayUiTarget(playMode.Current, gameObject.scene.name);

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

        internal void ToggleProductionImGui()
        {
            if (!IsAtelierRealPlayUiTarget) return;
            showProductionImGuiInRealPlay = !showProductionImGuiInRealPlay;
            if (showProductionImGuiInRealPlay)
                SetFirstPersonCursorLock(false);
            SyncPlayCanvasUi();
        }

        private void InitializePlayCanvasUi()
        {
            showProductionImGuiInRealPlay = false;
            playCanvasUi?.Dispose();
            playCanvasUi = new WaxPlayCanvasUi(transform, BuildPlayUiActions());
            SyncPlayCanvasUi();
        }

        private WaxPlayUiActions BuildPlayUiActions() => new()
        {
            LoadOneBead = () => PlayUiLoadFromTray(bulk: false),
            LoadBulkBeads = () => PlayUiLoadFromTray(bulk: true),
            ToggleHeating = PlayUiToggleHeating,
            MoveSpoonToFurnace = PlayUiMoveSpoonToFurnace,
            MoveSpoonToWork = PlayUiMoveSpoonToWork,
            ToggleStirring = PlayUiToggleStirring,
            LevelSpoon = PlayUiLevelSpoon,
            TogglePressFrame = PlayUiTogglePressFrame,
            RemovePressFrame = PlayUiRemovePressFrame,
            SwitchToStampForPress = PlayUiSwitchToStampForPress,
            StartPress = PlayUiStartPress,
            KeepPressedCooling = PlayUiKeepPressedCooling,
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

        internal void SyncPlayCanvasUi()
        {
            if (playCanvasUi == null || fluid == null || productState == null) return;

            bool visible = ShouldShowPlayCanvas;
            playCanvasUi.SetVisible(visible);

            bool isBlending = IsBlendingScreenOpen;
            WaxWorkStep step = workFlow.CurrentStep;
            WaxAtelierGuideState activeState = WaxPlayCanvasUi.ResolveActivePanelState(step, isBlending);
            bool hasLoadableTrayLot = CanLoadBeadFromPlayUi(out int firstLotBulkCount);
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
            bool canToggleHeating = meltingMode && !spoonStationMotion.IsMoving
                && beadMelting.HasBatch && (beadMelting.Heating || SpoonOverFurnace);
            bool canTiltSpoon = meltingMode && !spoonStationMotion.IsMoving
                && spoonStationMotion.Station != WaxSpoonStation.Furnace;

            playUiSnapshot.ActiveState = activeState;
            playUiSnapshot.WorkStep = step;
            playUiSnapshot.IsBlendingActive = isBlending;
            playUiSnapshot.MoneyYen = productState.MoneyYen;
            playUiSnapshot.DayIndex = WaxGameClock.DayIndex(productState);
            playUiSnapshot.FramePlaced = framePlaced;
            playUiSnapshot.CanGoToShop = gameObject.scene.name == "Atelier";
            playUiSnapshot.IsMeltingMode = meltingMode;
            playUiSnapshot.LoadedBeadCount = beadMelting.LoadedBeadCount;
            playUiSnapshot.MaxBeadCount = WaxBeadMelting.MaximumBeads;
            playUiSnapshot.HasLoadableTrayLot = hasLoadableTrayLot;
            playUiSnapshot.FirstLotBulkCount = firstLotBulkCount;
            playUiSnapshot.IsHeating = beadMelting.Heating;
            playUiSnapshot.CanToggleHeating = canToggleHeating;
            playUiSnapshot.IsSpoonMoving = spoonStationMotion.IsMoving;
            playUiSnapshot.IsSpoonOverFurnace = spoonStationMotion.Station == WaxSpoonStation.Furnace;
            playUiSnapshot.IsSpoonAtWork = spoonStationMotion.Station == WaxSpoonStation.Work;
            playUiSnapshot.IsStirring = stirring;
            playUiSnapshot.CanTiltSpoon = canTiltSpoon;
            playUiSnapshot.SpoonTiltDegrees = spoonTiltDegrees;
            playUiSnapshot.NormalPouredCount = fluid.NormalPouredCount;
            playUiSnapshot.CanToggleFrame = canToggleFrame;
            playUiSnapshot.CanSwitchToStamp = canSwitchToStamp;
            playUiSnapshot.CanStartPress = canStartPress;
            playUiSnapshot.IsPressed = !meltingMode && pressed;
            playUiSnapshot.CanKeepPressedCooling = !meltingMode && pressed && fullPressAt >= 0f;
            playUiSnapshot.CanRaiseHead = canRaiseHead;
            playUiSnapshot.CanFinishPiece = CanFinishPiece && !SheetReturnBlocked;
            playUiSnapshot.CanReset = !SheetReturnBlocked;
            playUiSnapshot.SolidFraction = fluid.SolidFraction;
            playUiSnapshot.PouredTemperature = fluid.PouredTemperature;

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

        private bool CanLoadBeadFromPlayUi(out int firstLotBulkCount)
        {
            firstLotBulkCount = 0;
            if (fluid == null || productState == null || beadMelting == null) return false;

            if (meltingMode)
            {
                if (!TryFindFirstLoadableTrayLot(out long lotId)) return false;
                WaxLot lot = productState.FindLot(lotId);
                if (lot != null)
                {
                    int bulk = WaxWorkshopAdapter.TrayLoadCount(lot, beadMelting, bulk: true);
                    int capacity = fluid.Capacity - fluid.Count - beadMelting.RemainingPortions;
                    firstLotBulkCount = Mathf.Min(bulk, capacity / Mathf.Max(1, fluid.PortionsPerBead));
                }
                return true;
            }

            if (SheetReturnBlocked || productState.CastSession != null) return false;
            int maxByCapacity = fluid.Capacity / Mathf.Max(1, fluid.PortionsPerBead);
            if (maxByCapacity <= 0) return false;
            for (int i = 0; i < productState.Lots.Count; i++)
            {
                WaxLot lot = productState.Lots[i];
                decimal available = WaxWorkshopAdapter.AvailableBeads(lot);
                if (available < 1m) continue;
                int whole = (int)decimal.Truncate(available);
                firstLotBulkCount = Mathf.Min(whole, Mathf.Min(WaxBeadMelting.MaximumBeads, maxByCapacity));
                return true;
            }
            return false;
        }

        private void PlayUiLoadFromTray(bool bulk)
        {
            if (!meltingMode)
            {
                if (SheetReturnBlocked || !CancelMouldCastIfActive()) return;
                SelectTrialMode(true);
            }
            if (!TryFindFirstLoadableTrayLot(out long lotId)) return;
            LoadFromTray(lotId, bulk);
            UpdateWorkFlow();
            SyncPlayCanvasUi();
        }

        private void PlayUiToggleHeating()
        {
            if (!meltingMode || spoonStationMotion.IsMoving || !beadMelting.HasBatch) return;
            if (!beadMelting.Heating && !SpoonOverFurnace) return;
            if (beadMelting.Heating)
                StopSpoonHeating();
            else
            {
                beadMelting.Heating = true;
                ClearSpoonFilm();
                if (!firstPourAt.HasValue) spoonHeatingStoppedAt = null;
            }
            ResetMeasurements();
            SyncPlayCanvasUi();
        }

        private void PlayUiMoveSpoonToFurnace()
        {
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
            ToggleStirring();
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

        private void PlayUiKeepPressedCooling()
        {
            if (meltingMode || !pressed || fullPressAt < 0f) return;
            paused = false;
            accumulator = 0f;
            showHead = true;
            ResetMeasurements();
            SyncPlayCanvasUi();
        }

        private void PlayUiRaiseHead()
        {
            if (meltingMode || !pressed) return;
            TogglePress();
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
