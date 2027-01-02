using UnityEngine;

namespace Sealingwax.Prototype
{
    // Trial transitions, tool settings and replay actions shared by keyboard and GUI.
    public sealed partial class WaxFluidDemo
    {
        private int? freeParticleCount;
        private WaxKind preparedWaxKind;
        private string beadReturnMessage;
        private WaxProductState productState;
        private WaxProductSave productSave;
        private WaxProductTransactions productTransactions;
        private long finishTransactionId;
        private string appliedEquippedFurnaceId;

        private void LoadProductState(WaxProductSave save)
        {
            productSave = save;
            fluid?.RemoveMouldParticles(clearCavity: true);
            productState = save.Load();
            selectedMouldId = WaxShopCatalog.ShapeId;
            productTransactions = new WaxProductTransactions(productState, save);
            blendingSession.ResetUiState();
            blendingGramInputs.Clear();
            SyncBlendingHexInputFromTarget();
            cameraConfiguredForBlending = false;
            gameClockRemainderSeconds = 0d;
            appliedEquippedFurnaceId = null;
            SyncMouldCavityFromState();
            SyncFinishedPieceWorkspace();
            if (workbenchStage != null)
            {
                ApplyEquippedStampVisuals();
                ApplyEquippedMatVisual();
            }
        }

        private WaxWorkFlowSnapshot CaptureWorkFlowSnapshot(bool pieceFinished = false)
        {
            int spoonBeadCount = meltingMode && !ShouldHoldLoadBeadsStep ? beadMelting.LoadedBeadCount : 0;
            bool allSpoonWaxMelted = meltingMode
                && beadMelting.HasBatch
                && beadMelting.RemainingPortions == 0
                && fluid.SpoonParticleCount > 0
                && fluid.SpoonLiquidCount >= fluid.SpoonParticleCount;
            bool hasPouredPool = meltingMode
                ? (productState?.CastSession == null && fluid.NormalPouredCount > 0)
                : fluid.Count > 0;
            bool pressExecuted = !meltingMode && fullPressAt >= 0f;
            bool canReleaseHead = !meltingMode && fluid.CanReleaseHead;
            return new WaxWorkFlowSnapshot(
                spoonBeadCount: spoonBeadCount,
                allSpoonWaxMelted: allSpoonWaxMelted,
                hasPouredPool: hasPouredPool,
                pressExecuted: pressExecuted,
                canReleaseHead: canReleaseHead,
                pieceFinished: pieceFinished);
        }

        private WaxStepCameraConfig CurrentStepCameraConfig() => new(
            stepCameraTransitionSeconds,
            loadBeadsCameraStop,
            meltCameraStop,
            pourCameraStop,
            pressCameraStop,
            coolCameraStop,
            releaseCameraStop,
            blendingCameraStop);

        private WaxStepCameraStop ComputeStepCameraStop(WaxStepCameraStopId stopId)
            => ComputeStepCameraStop(stopId, useHeatingCloseup: stopId == WaxStepCameraStopId.Melt && IsHeatingCloseupCameraActive);

        internal WaxStepCameraStop ComputeStepCameraStop(WaxStepCameraStopId stopId, bool useHeatingCloseup)
        {
            if (stopId == WaxStepCameraStopId.Melt && useHeatingCloseup)
                return WaxStepCameras.ComputeMeltHeatingCloseupStop(
                    CurrentSpoonBowlCenterLocal(), meltHeatingCameraStop);
            return WaxStepCameras.ComputeStop(activeLayout, stopId, CurrentStepCameraConfig());
        }

        private Vector3 CurrentSpoonBowlCenterLocal()
        {
            if (fluid != null)
                return fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(0f, WaxFluidSimulation.SpoonBaseHeight, 0f));
            return WaxStepCameras.DefaultHeatingSpoonBowlCenter(activeLayout);
        }

        private void SnapSeatedCameraToStop(WaxStepCameraStopId stopId)
        {
            WaxStepCameraStop stop = ComputeStepCameraStop(stopId);
            stepCamera.SnapTo(stop);
            firstPersonYaw = stop.BaseYawDegrees;
            firstPersonPitch = stop.BasePitchDegrees;
        }

        private void BeginSeatedStepCameraTransition(WaxStepCameraStopId stopId)
        {
            if (!stepCameraInitialized || !stepCamera.Enabled) return;
            WaxStepCameraStop target = ComputeStepCameraStop(stopId);
            var startPose = new WaxStepCameraPose(
                stepCamera.CurrentPose.Position, firstPersonYaw, firstPersonPitch);
            stepCamera.BeginTransition(startPose, target, stepCameraTransitionSeconds);
            if (!stepCamera.IsTransitioning)
            {
                firstPersonYaw = target.BaseYawDegrees;
                firstPersonPitch = target.BasePitchDegrees;
            }
        }

        private void MoveCameraToHomeStop()
        {
            if (!playMode.IsSeatedFirstPerson || IsBlendingScreenOpen) return;
            BeginSeatedStepCameraTransition(WaxStepCameraStopId.Home);
        }

        private void EnterSeatedBlendingCamera()
        {
            if (!stepCameraInitialized) return;
            stopBeforeBlending = stepCamera.TargetStop;
            lastObservedHeatingCloseupCamera = IsHeatingCloseupCameraActive;
            BeginSeatedStepCameraTransition(WaxStepCameraStopId.Blending);
        }

        private void ExitSeatedBlendingCamera()
        {
            if (!stepCameraInitialized) return;
            lastObservedHeatingCloseupCamera = IsHeatingCloseupCameraActive;
            BeginSeatedStepCameraTransition(stopBeforeBlending);
        }

        private void AdvanceSeatedStepCamera(float deltaSeconds)
        {
            if (stepCamera.Advance(deltaSeconds))
            {
                firstPersonYaw = stepCamera.CurrentPose.YawDegrees;
                firstPersonPitch = stepCamera.CurrentPose.PitchDegrees;
            }
        }

        private void SyncSeatedStepCameraState()
        {
            if (!stepCameraInitialized) return;
            WaxWorkStep nextStep = workFlow.CurrentStep;
            bool heatingCloseup = IsHeatingCloseupCameraActive;
            bool stepChanged = nextStep != lastObservedWorkStep;
            bool closeupChanged = heatingCloseup != lastObservedHeatingCloseupCamera;
            if (!stepChanged && !closeupChanged) return;

            lastObservedWorkStep = nextStep;
            lastObservedHeatingCloseupCamera = heatingCloseup;
            if (playMode.IsSeatedFirstPerson && !IsBlendingScreenOpen)
            {
                BeginSeatedStepCameraTransition(WaxStepCameras.StopForStep(nextStep));
            }
        }

        private void UpdateWorkFlow(bool pieceFinished = false)
        {
            if (fluid == null || beadMelting == null) return;
            workFlow.Observe(
                CaptureWorkFlowSnapshot(pieceFinished), holdMeltStep: IsAtelierRealPlayUiTarget);
            SyncSeatedStepCameraState();
            SyncAutoHeating();
            SyncPlayCanvasUi();
        }

        private bool CanFinishPiece => fluid.FormedStamp != null && HasReleasedImprint
            && stampHeight >= RaisedStampHeight;

        internal static bool ShouldAutoStandAfterFinishPiece(
            WaxPlayMode mode,
            WaxFirstPersonCameraMode cameraMode,
            string sceneName)
            => WaxPlayCanvasUi.IsRealPlayUiTarget(mode, sceneName)
                && cameraMode == WaxFirstPersonCameraMode.Seated;

        private bool TryFinishPiece()
        {
            if (!CanFinishPiece || SheetReturnBlocked) return false;

            WaxFinishedPiece finishedPiece = null;
            bool committed = productTransactions.TryCommit(finishTransactionId, () =>
            {
                finishedPiece = CaptureFinishedPiece();
                productState.FinishedPieces.Add(finishedPiece);
                productState.NextTransactionId++;
                return true;
            });
            if (!committed) return false;

            EnsureFinishedPieceWorkspace().BindPiece(finishedPiece, FinishedTrayPieceWorldPosition);
            UpdateWorkFlow(pieceFinished: true);
            // 通常の押印リセットは注いだ蝋を再現するため、空のスプーンへ戻る経路を使う。
            meltingMode = true;
            ResetTrial(keepBaseHeat: true, preserveSpoonFilm: true);
            if (ShouldAutoStandAfterFinishPiece(playMode.Current, playMode.FirstPersonCameraMode, gameObject.scene.name))
            {
                SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk);
                SyncPlayCanvasUi();
            }
            return true;
        }

        private WaxFinishedPiece CaptureFinishedPiece()
        {
            var head = WaxHeadCatalog.EquippedDefinition(productState);
            WaxSpoonFilm pressedFilm = densityRenderer.PoolFilmSheet is { Consumed: true } poolFilm ? poolFilm.Film
                : densityRenderer.SpoonFilmSheet is { ReadyToPress: true } underlayFilm ? underlayFilm.Film : null;
            var piece = new WaxFinishedPiece
            {
                PieceId = productState.NextPieceId++,
                CreatedSeq = finishTransactionId,
                HeadId = head.HeadId,
                SizeMm = head.DiameterMm,
                ColourTotals = fluid.ReadColorTotals(),
                ParticleCount = (long)fluid.Count + (pressedFilm?.ResidueParticleCount ?? 0),
                PortionsPerBead = fluid.PortionsPerBead,
                MarbleSeed = densityRenderer.PoolFilmSheet?.Film.MarbleSeed
                    ?? densityRenderer.SpoonFilmSheet?.Film.MarbleSeed
                    ?? densityRenderer.ThinSheet?.Seed ?? 0,
                Location = WaxPieceLocation.Hand
            };
            var formed = fluid.FormedStamp;
            var origin = new Vector2(formed.Plane.x, formed.CenterZ);
            var surface = new WaxFreehandSurfacePicker();
            surface.Build(fluid, origin, formed.Plane.y, VisualRadius, formed.Heightfield, Mathf.Atan(formed.Plane.z));
            piece.CaptureAppearance(formed, surface);
            var kindCounts = fluid.ReadKindCounts();
            if (pressedFilm != null)
            {
                foreach (var pair in pressedFilm.KindCounts)
                {
                    kindCounts.TryGetValue(pair.Key, out int current);
                    kindCounts[pair.Key] = current + pair.Value;
                }
            }
            piece.RecordKinds(kindCounts);
            Vector3Int filmGlitter = pressedFilm?.GlitterUnits ?? Vector3Int.zero;
            if (fluid.HasGlitter || filmGlitter != Vector3Int.zero)
            {
                Vector3Int[] units;
                if (fluid.HasGlitter)
                {
                    units = new Vector3Int[fluid.Count];
                    fluid.GlitterUnits.GetData(units, 0, 0, units.Length);
                }
                else
                {
                    units = System.Array.Empty<Vector3Int>();
                }
                piece.RecordGlitter(units, filmGlitter);
            }
            return piece;
        }

        private bool HasUnpressedPouredPoolState => !meltingMode && fluid.HasPouredInitialState
            && !fluid.IsTrappedAirTrial && !DoublePressActive
            && cutResult == null && fluid.Count > 0 && pressBeganAt < 0f
            && stampHeight >= RaisedStampHeight && fluid.ReheatSide == 0 && densityRenderer.Error == null;

        private bool HasUnpressedPouredPool => HasUnpressedPouredPoolState && fluid.HasGroundedPouredPool;

        private bool CanPlaceSheetBase => !densityRenderer.HasPlacedSheet && HasUnpressedPouredPoolState;

        private bool CanPlaceThinSheetInState => thinSheetKitUnlocked
            && thinSheetStock.CountOf(thinSheetColorIndex) > 0 && CanPlaceSheetBase;

        private bool CanPlaceSpoonFilmSheetInState => spoonFilmStock.Count > 0 && CanPlaceSheetBase;

        private bool CanPlacePoolFilmInState => !fluid.IsSolidificationTrial && CanPlaceSpoonFilmSheetInState;

        private bool CanPlaceThinSheet => CanPlaceThinSheetInState && fluid.HasGroundedPouredPool;

        private bool CanPlaceSpoonFilmSheet => CanPlaceSpoonFilmSheetInState && fluid.HasGroundedPouredPool;

        private bool CanPlacePoolFilm => CanPlacePoolFilmInState && fluid.HasGroundedPouredPool;

        private bool CanReturnPoolFilm => densityRenderer.PoolFilmSheet != null
            && !densityRenderer.PoolFilmSheet.Consumed && !pressed && pressBeganAt < 0f;

        private bool HasReturnableUnderlay => densityRenderer.ThinSheet is { IsHeating: false, ReadyToPress: false }
            || densityRenderer.SpoonFilmSheet is { IsHeating: false, ReadyToPress: false };

        private bool CanReturnUnderlay => HasReturnableUnderlay && !pressed && pressBeganAt < 0f;

        private bool SheetReturnBlocked =>
            (densityRenderer.PoolFilmSheet is { Consumed: false }
                || (densityRenderer.SpoonFilmSheet != null && HasReturnableUnderlay))
                && spoonFilmStock.Count >= WaxSpoonFilmStock.Capacity
            || densityRenderer.ThinSheet != null && HasReturnableUnderlay
                && thinSheetStock.Count >= WaxThinSheetStock.Capacity;

        private WaxSpoonFilm ActiveTargetSpoonFilm
        {
            get
            {
                SyncSelectedInventoryFilm();
                return selectedInventoryFilm;
            }
        }

        private void SyncSelectedInventoryFilm()
        {
            if (!spoonFilmStock.Contains(selectedInventoryFilm))
                selectedInventoryFilm = spoonFilmStock.Count > 0 ? spoonFilmStock.Sheets[0] : null;
        }

        private void ToggleInventory()
        {
            inventoryOpen = !inventoryOpen;
            if (!inventoryOpen)
            {
                furnaceListOpen = false;
                lotSearch.CancelPicker();
            }
            if (inventoryOpen)
            {
                SetFirstPersonCursorLock(false);
                SyncSelectedInventoryFilm();
                if (selectedInventoryFilm == null && !selectedInventoryWaxKind.HasValue)
                    selectedInventoryWaxKind = fluid.Kind;
                CancelActivePointerTools();
            }
            SyncSpoonLoadingOverlay();
        }

        private void PlaceThinSheet()
        {
            if (!CanPlaceThinSheetInState || fluid.GroundedPouredCenterXZ is not Vector2 centerXZ) return;
            if (!thinSheetStock.TryTake(thinSheetColorIndex)) return;
            selectedInventoryThinSheetPalette = null;
            selectedInventoryThinSheetSlot = null;
            densityRenderer.ThinSheet = new WaxThinSheetPlacement(thinSheetColorIndex, centerXZ.x,
                thinSheetThickness, embossHeatingSeconds, centerXZ.y, sheetSize, unchecked(++thinSheetSeed));
            ShowSurfaceCoatings();
        }

        private void PlaceSpoonFilmSheet()
        {
            if (!CanPlaceSpoonFilmSheetInState || fluid.GroundedPouredCenterXZ is not Vector2 centerXZ) return;
            WaxSpoonFilm film = ActiveTargetSpoonFilm;
            if (film == null) return;
            if (!spoonFilmStock.TryTake(film)) return;
            SyncSelectedInventoryFilm();
            densityRenderer.SpoonFilmSheet = new WaxSpoonFilmPlacement(film, centerXZ.x, thinSheetThickness,
                embossHeatingSeconds, centerXZ.y);
            ShowSurfaceCoatings();
        }

        private bool CanAddDebugSpoonFilmSheet => spoonFilmStock.Count < WaxSpoonFilmStock.Capacity;

        private void AddDebugSpoonFilmSheet(WaxSheetSize size)
        {
            if (!CanAddDebugSpoonFilmSheet) return;
            WaxSpoonFilm debugFilm = WaxSpoonFilm.CreateForDebug(
                thinSheetColorIndex, unchecked(++spoonFilmSeed), System.DateTime.UtcNow, size);
            if (spoonFilmStock.TryAdd(debugFilm) && selectedInventoryFilm == null)
                selectedInventoryFilm = debugFilm;
        }

        private bool CanInstantEmbossHeatForDebug => densityRenderer.HasUnderlaySheet
            && pressBeganAt < 0f && !pressed && !releasing;

        private void InstantEmbossHeatForDebug()
        {
            if (!CanInstantEmbossHeatForDebug) return;
            if (densityRenderer.ThinSheet is WaxThinSheetPlacement thin)
                thin.CompleteHeatingInstantlyForDebug(fluid);
            else if (densityRenderer.SpoonFilmSheet is WaxSpoonFilmPlacement filmSheet)
                filmSheet.CompleteHeatingInstantlyForDebug(fluid);
            else return;
            InvalidateSurfaceDetails();
            ShowSurfaceCoatings();
        }

        private void PlacePoolFilm()
        {
            if (!CanPlacePoolFilmInState || fluid.GroundedPouredCenterXZ is not Vector2 centerXZ) return;
            WaxSpoonFilm film = ActiveTargetSpoonFilm;
            if (film == null) return;
            if (!spoonFilmStock.TryTake(film)) return;
            SyncSelectedInventoryFilm();
            densityRenderer.PoolFilmSheet = new WaxPoolFilmPlacement(film, centerXZ);
            ShowSurfaceCoatings();
        }

        private void ReturnPoolFilm()
        {
            if (!CanReturnPoolFilm || !ClearPoolFilm(selectReturned: true)) return;
            UpdateTrialPresentation();
            ResetMeasurements();
        }

        private bool ClearPoolFilm(bool selectReturned = false)
        {
            WaxPoolFilmPlacement placed = densityRenderer.PoolFilmSheet;
            if (placed == null) return true;
            if (!placed.Consumed && !TryReturnSpoonFilm(placed.Film, selectReturned)) return false;
            densityRenderer.PoolFilmSheet = null;
            return true;
        }

        private bool TryReturnSpoonFilm(WaxSpoonFilm film, bool selectReturned)
        {
            if (!spoonFilmStock.TryReturn(film)) return false;
            if (selectReturned || selectedInventoryFilm == null) selectedInventoryFilm = film;
            return true;
        }

        private void ReturnUnderlay()
        {
            if (!CanReturnUnderlay || !ClearUnderlay(selectReturned: true)) return;
            UpdateTrialPresentation();
            ResetMeasurements();
        }

        private bool ClearUnderlay(bool selectReturned = false)
        {
            if (HasReturnableUnderlay)
            {
                if (densityRenderer.ThinSheet is WaxThinSheetPlacement thin)
                {
                    if (!thinSheetStock.TryReturn(thin.PaletteIndex)) return false;
                }
                else if (densityRenderer.SpoonFilmSheet is WaxSpoonFilmPlacement film)
                {
                    if (!TryReturnSpoonFilm(film.Film, selectReturned)) return false;
                }
            }
            densityRenderer.ThinSheet = null;
            densityRenderer.SpoonFilmSheet = null;
            return true;
        }

        private bool CanFinishSpoonBatch => meltingMode && fluid.SpoonActive && beadMelting.HasBatch
            && productState?.CastSession == null
            && lastSpoonResidueDestination == SpoonResidueDestination.None;

        private bool CanCompleteSpoonFilm => CanFinishSpoonBatch && fluid.NormalPouredCount > 0;

        private bool CanCollectSpoonPeel => CanFinishSpoonBatch
            && beadMelting.SolidGrams == 0m && !beadMelting.Heating && !fluid.IsPresetWax;

        private void CollectSpoonPeel()
        {
            if (!CanCollectSpoonPeel) return;
            fluid.ReadPouredCount();
            // TryCaptureSpoonPeel validates every residue particle and the mixed-stock
            // capacity before capturing the poured pool. No film is created on this path.
            if (!thinSheetStock.TryCollectSpoonPeel(fluid, out int portions))
            {
                spoonPeelMessage = "スプーンに残った蝋がすべて固まり、混合ストックに収まると削り取れます。";
                return;
            }
            RecordFirstPour();
            FinishSpoonBatch(SpoonResidueDestination.MixedStock, portions, null);
            spoonPeelMessage = $"削り取った蝋 {portions * fluid.ParticleGrams:F3}g を混合ストックに入れました。";
        }

        private void CompleteSpoonFilm()
        {
            if (!CanFinishSpoonBatch || SheetReturnBlocked) return;

            // Only a normal pour generates a film. Tray outflow and outside-tray
            // releases both reduce the remaining wax in the spoon.
            fluid.ReadPouredCount();
            RecordFirstPour();
            bool captured = fluid.CapturePouredWax(out int residueCount, out var residueColors,
                out var residueKinds, out var residueGlitter);
            WaxSpoonFilm created = captured && !fluid.IsPresetWax && fluid.NormalPouredCount > 0
                ? WaxSpoonFilm.TryCreate(beadMelting, residueColors, unchecked(++spoonFilmSeed), System.DateTime.UtcNow,
                    residueKinds, residueGlitter)
                : null;
            bool added = created != null && spoonFilmStock.TryAdd(created);
            if (added)
            {
                spoonFilm = created;
                if (selectedInventoryFilm == null) selectedInventoryFilm = created;
            }
            FinishSpoonBatch(added ? SpoonResidueDestination.Sheet : SpoonResidueDestination.Discarded,
                residueCount, created?.Size, forceStampMode: true);
        }

        private void FinishSpoonBatch(SpoonResidueDestination destination, int residueCount,
            WaxSheetSize? size, bool forceStampMode = false)
        {
            int normal = fluid.NormalPouredCount;
            int spilled = fluid.SpilledCount;
            // Commit the destination before updating presentation or resetting the
            // solver. The guard prevents a retry from spending this residue again.
            lastSpoonResidueDestination = destination;
            lastSpoonFilmResidueCount = residueCount;
            lastSpoonFilmSize = size;
            lastSpoonNormalPouredCount = normal;
            Debug.Log($"[191a 残量消費] 通常注ぎ={normal} こぼれ={spilled} 残量={residueCount}粒子 / 消費先={destination} / シート在庫={spoonFilmStock.Count}/{WaxSpoonFilmStock.Capacity} 混合={thinSheetStock.MixedGrams:F3}g", this);
            // Capturing/resetting removes the residue from the solver and closes the bead batch.
            meltingMode = !forceStampMode && !fluid.HasPouredInitialState;
            ResetTrial(preserveSpoonFilm: destination == SpoonResidueDestination.Sheet);
            if (destination == SpoonResidueDestination.Sheet) ApplySpoonFilmVisibility();
        }

        private void ClearSpoonResidueRecord()
        {
            lastSpoonResidueDestination = SpoonResidueDestination.None;
            lastSpoonFilmResidueCount = null;
            lastSpoonFilmSize = null;
            lastSpoonNormalPouredCount = 0;
        }

        private void ApplySpoonFilmVisibility()
        {
            meltingStage.SetFilm(showSpoonFilm ? spoonFilm : null);
        }

        private void ClearSpoonFilm()
        {
            spoonFilm = null;
            meltingStage.SetFilm(null);
        }

        private bool FluorineSpoonSelected => fluorineSpoonUnlocked && useFluorineSpoon;

        private bool CanMeltUnsoldSeal => !fluid.IsPresetWax && !meltingMode && !pressed && !releasing && fullPressAt >= 0f
            && stampHeight >= RaisedStampHeight && fluid.ReheatSide == 0 && fluid.CanReleaseHead
            && !DoublePressActive && cutResult == null && fluid.Count == fluid.BatchParticleCount;

        private void MeltUnsoldSeal()
        {
            fluid.ReadThermalSummary();
            if (!CanMeltUnsoldSeal) return;
            decimal returned = thinSheetStock.MeltUnsoldSeal(fluid.ReadColorTotals(), FluorineSpoonSelected);
            lastSealMeltReturnGrams = returned;
            if (returned == 0m) return;

            // Consume the finished seal and leave the spoon empty for the next preparation.
            meltingMode = true;
            ResetTrial(keepBaseHeat: true);
        }

        private void TogglePress()
        {
            if (!pressed && !densityRenderer.PlacedSheetReadyToPress) return;
            // Item 130 (user decision 2026-12-19): lifting is never gated on
            // solidification. Lifting early smears the seal, which is valid play.
            bool keepEmbossTiming = !pressed && densityRenderer.HasUnderlaySheet && pressBeganAt < 0f;
            if (DoublePressActive)
            {
                if (pressed)
                {
                    // An obstructed second press can be withdrawn with the part still mounted.
                    if (!blockedBySolid && (fullPressAt < 0f || !fluid.TryDetachMountedPart())) return;
                }
                else if (releasing || fluid.MountedPartCount == 0 || fluid.BackgroundCount == 0) return;
            }
            if (pressed)
            {
                LogRimObservation("離型直前", 2);
                if (fluid.RimEmbossHeaterActive) fluid.SetRimEmbossHeater(false);
                // 操作時に1回だけ同期し、約0.2秒前の表示値ではなく離型開始直前の状態を記録する。
                fluid.ReadThermalSummary(!DoublePressActive);
                lastReleaseSolidification = (fluid.SolidFraction, fluid.HeadContactSolidFraction, ReleaseThreshold);
                string wait = fullPressAt >= 0f ? $"押し切り後 {simulatedTime - fullPressAt:F3}秒" : "押し途中";
                lastReleaseRecord = $"{wait}／押し始めから {simulatedTime - pressBeganAt:F3}秒\n"
                    + $"{ReleaseSolidification}／全体平均 {fluid.Temperature:F1}℃／注いだ蝋の平均 {fluid.PouredTemperature:F1}℃／{ReleaseReadiness}\n"
                    + $"{HeadReleaseSettings}";
                Debug.Log($"[05-3 離型開始の記録]\n{lastReleaseRecord}", this);
                if (fullPressAt >= 0f && !blockedBySolid)
                {
                    cutImprintOffset = stampOffset;
                    cutImprintHeight = stampHeight;
                    cutImprintTilt = stampTiltDegrees;
                    cutImprintHeightfield = fluid.ActiveStampHeightfield;
                    if (fluid.ClosedGrooveEnds) MeasureTrappedAirNow();
                }
                pressed = false;
                releasing = true;
                QueueRimObservation("離型直後", 4);
                captureAtFullPress = false;
            }
            else
            {
                densityRenderer.ClearSurfaceCoatings();
                freehandPenDragging = false;
                densityRenderer.PoolFilmSheet?.MarkConsumed();
                fluid.ReadPressStart(stampTiltDegrees * Mathf.Deg2Rad, stampOffset);
                patternFormingSummaryPending = fluid.StampMode == WaxStampMode.Product;
                patternFormingHeights = patternFormingSummaryPending
                    ? (MinimumStampHeight(stampTiltDegrees * Mathf.Deg2Rad), stampHeight) : null;
                if (!fluid.IsTrappedAirTrial || pressBeganAt >= 0f)
                    cutMissingCells = System.Array.Empty<Vector3>();
                imprintMeasurement = null;
                if (pressBeganAt >= 0f) escapePit.Invalidate();
                pressInitialTemperature = fluid.Temperature;
                pressWrinkleStrength = !fluid.UsesPatternStamp && !DoublePressActive && fluid.Count > 0 && fluid.ReheatSide == 0
                    ? WaxSurfaceDetails.WrinkleStrength(pressInitialTemperature, fluid.SolidificationTemperature) : 0f;
                pressBeganAt = simulatedTime;
                fullPressAt = -1f;
                pressStartOffset = stampOffset;
                pressed = true;
                releasing = false;
                rimCurrentPressId = ++rimPressId;
                rimObservationMask = 0;
                rimPendingPoint = null;
                rimLiftAt = -1f;
                captureAtFullPress = !DoublePressActive;
            }
            blockedBySolid = false;
            headStopBreakdownLogged = false;
            paused = false;
            accumulator = 0f;
            showHead = true;
            if (!keepEmbossTiming) ResetMeasurements();
        }

        private void TogglePause()
        {
            if (DoublePressActive && !pressed && !releasing) return;
            paused = !paused;
            ResetMeasurements();
        }

        private void ToggleHead()
        {
            showHead = !showHead;
            ResetMeasurements();
        }

        private WaxStampHead snowflakeHead;
        private WaxStampHead generatedSnowflakeHead;
        private WaxStampHead patternHead;
        private WaxStampHead generatedPatternHead;
        private string loadedPatternHeadId;

        private void ApplyProductStampHead()
        {
            var equipped = WaxHeadCatalog.EquippedDefinition(productState);
            if (!string.IsNullOrEmpty(equipped.PatternResource) || equipped.Outline != null)
            {
                if (patternHead == null || loadedPatternHeadId != equipped.HeadId)
                {
                    var nextHead = WaxHeadPatternLoader.LoadHead(equipped, out var nextGenerated);
                    if (nextHead != null)
                    {
                        fluid.SetStampMode(WaxStampMode.Product, nextHead);
                        WaxStampHead.DestroyGenerated(generatedPatternHead);
                        patternHead = nextHead;
                        generatedPatternHead = nextGenerated;
                        loadedPatternHeadId = equipped.HeadId;
                        ApplyEquippedStampHeadVisual();
                        return;
                    }
                }
                else
                {
                    fluid.SetStampMode(WaxStampMode.Product, patternHead);
                    ApplyEquippedStampHeadVisual();
                    return;
                }
            }

            snowflakeHead ??= WaxStampHead.LoadSnowflake(out generatedSnowflakeHead);
            fluid.SetStampMode(WaxStampMode.Product, snowflakeHead);
            if (generatedPatternHead != null)
            {
                WaxStampHead.DestroyGenerated(generatedPatternHead);
                generatedPatternHead = patternHead = null;
                loadedPatternHeadId = null;
            }
            ApplyEquippedStampHeadVisual();
        }

        private void ApplyEquippedStampHeadVisual()
        {
            var headVisual = fluid != null && fluid.StampMode == WaxStampMode.Product
                ? WaxHeadModelCatalog.EquippedHeldVisual(productState)
                : default;
            workbenchStage?.ApplyStampHeadVisual(headVisual);
        }

        private void ApplyEquippedStampVisuals()
        {
            ApplyEquippedStampHeadVisual();
            workbenchStage?.ApplyStampHandleModel(WaxHandleModelCatalog.EquippedModel(productState));
        }

        private void ApplyEquippedMatVisual()
            => workbenchStage?.ApplyMatModel(WaxMatModelCatalog.EquippedModel(productState));

        private void ApplyEquippedFurnace()
        {
            var definition = WaxFurnaceCatalog.EquippedDefinition(productState);
            var model = WaxFurnaceModelCatalog.ForFurnace(definition);
            workbenchStage?.ApplyFurnaceModel(model);
            float fitScale = workbenchStage?.FurnaceFitScale ?? 1f;
            if (appliedEquippedFurnaceId != definition.FurnaceId)
            {
                appliedEquippedFurnaceId = definition.FurnaceId;
                furnace = model.FurnaceKind;
                if (fluid != null) ApplyFurnaceSelection();
            }
            bool layoutChanged = spoonStationMotion.ApplyLayout(activeLayout, fitScale);
            fluid?.ApplyLayout(activeLayout, fitScale);
            workbenchStage?.UpdatePressFrame(fluid?.PressFrame);
            float liftMm = IsAtelierRealPlayUiTarget && meltingStage != null && workbenchStage != null
                ? workbenchStage.SpoonSeatLift(model, meltingStage.BowlSurface)
                : 0f;
            if ((spoonStationMotion.SetFurnaceSupportHeight(model, liftMm) || layoutChanged) && fluid != null)
            {
                fluid.SetSpoonPose(spoonTiltDegrees, pourOffset + pourScanOffset.x, spoonOffsetZ + pourScanOffset.y,
                    spoonStationMotion.Offset);
                if (stepCameraInitialized && playMode.IsSeatedFirstPerson && !IsBlendingScreenOpen && IsHeatingCloseupCameraActive)
                    BeginSeatedStepCameraTransition(WaxStepCameraStopId.Melt);
            }
        }

        private static string FormatStampPatternName(WaxStampMode mode, string displayName) => mode switch
        {
            WaxStampMode.SnowflakeTest => "雪の結晶テスト",
            WaxStampMode.Product => $"{displayName}（製品）",
            _ => "直溝"
        };

        private string StampPatternName => FormatStampPatternName(
            fluid.StampMode, fluid.StampMode == WaxStampMode.Product ? fluid.ActiveStampHead.DisplayName : null);

        private void TogglePatternStamp()
        {
            WaxStampMode next = fluid.StampMode switch
            {
                WaxStampMode.Groove => WaxStampMode.SnowflakeTest,
                WaxStampMode.SnowflakeTest => WaxStampMode.Product,
                _ => WaxStampMode.Groove
            };
            SelectStampMode(next);
        }

        private void SelectStampMode(WaxStampMode mode)
        {
            if (SheetReturnBlocked) return;
            if (mode == fluid.StampMode) return;

            if (mode == WaxStampMode.Product)
            {
                ApplyProductStampHead();
            }
            else
            {
                fluid.SetStampMode(mode);
                ApplyEquippedStampHeadVisual();
            }
            UpdateGrooveGuide();
            ResetTrial(usePresetAmount: fluid.IsTrappedAirTrial);
        }

        private void CycleGrooveWidth()
        {
            if (SheetReturnBlocked) return;
            if (fluid.UsesPatternStamp) return;
            grooveWidthIndex = (grooveWidthIndex + 1) % GrooveWidths.Length;
            fluid.SetGrooveWidth(GrooveWidths[grooveWidthIndex]);
            UpdateGrooveGuide();
            ResetTrial();
        }

        private void CycleGap()
        {
            if (IsPressParametersFixed || SheetReturnBlocked) return;
            gapIndex = (gapIndex + 1) % LoweredStampHeights.Length;
            ResetTrial();
        }

        private string SurfaceDisplayError => useDensityRaymarch ? densityRenderer.Error : surfaceRenderer.Error;

        private void ToggleDisplayMode()
        {
            if (SurfaceDisplayError != null)
            {
                Debug.LogWarning(SurfaceDisplayError, this);
                return;
            }
            surfaceMode = !surfaceMode;
            ResetMeasurements();
        }

        private void ToggleSurfaceMethod()
        {
            string error = useDensityRaymarch ? surfaceRenderer.Error : densityRenderer.Error;
            if (error != null)
            {
                Debug.LogWarning(error, this);
                return;
            }
            useDensityRaymarch = !useDensityRaymarch;
            surfaceMode = true;
            ResetMeasurements();
        }

        private void AdjustStampTilt(float changeDegrees)
        {
            if (DoublePressActive) return;
            float adjusted = Mathf.Clamp(stampTiltDegrees + changeDegrees, -MaxStampTiltDegrees, MaxStampTiltDegrees);
            if (adjusted != stampTiltDegrees) fluid.InvalidateFormedStamp("傾き変更");
            stampTiltDegrees = adjusted;
            ResetMeasurements();
        }

        private void CyclePressSpeed()
        {
            if (IsPressParametersFixed) return;
            pressSpeedIndex = (pressSpeedIndex + 1) % PressSpeeds.Length;
            ResetMeasurements();
        }

        private void AdjustStampOffset(float change)
        {
            if (DoublePressActive) return;
            float minimum = -MaxStampOffset;
            float maximum = MaxStampOffset;
            if (pressed)
            {
                float threshold = fluid.HeadReleaseSolidFraction;
                float remaining = threshold > 0f ? 1f - fluid.SolidFraction / threshold : 0f;
                float limit = ProvisionalPressOffsetLimit * Mathf.Max(0f, remaining);
                minimum = Mathf.Max(minimum, pressStartOffset - limit);
                maximum = Mathf.Min(maximum, pressStartOffset + limit);
                // If the range shrinks past the head, hold it where the wax set.
                if (stampOffset < minimum || stampOffset > maximum) return;
            }
            float adjusted = Mathf.Clamp(stampOffset + change, minimum, maximum);
            if (adjusted == stampOffset) return;
            fluid.InvalidateFormedStamp("位置変更");
            stampOffset = adjusted;
            if (closeView) PositionCamera();
            ResetMeasurements();
        }

#if UNITY_EDITOR
        private void SelectAmount(bool useLowAmount)
        {
            if (SheetReturnBlocked) return;
            freeParticleCount = null;
            particleCountNotice = null;
            lowAmount = useLowAmount;
            ResetTrial(true);
        }

#endif

        // The user-facing amount unit is beads: one bead is ParticlesPerBead particles
        // at standard resolution, scaled to the active resolution via the batch size.
        private int ParticlesPerBeadAtResolution => fluid.BatchParticleCount / WaxBeadMelting.BeadsPerBatch;
        private int BeadCapacity => fluid.Capacity / ParticlesPerBeadAtResolution;

#if UNITY_EDITOR
        private bool SelectBeadCount(int beads)
        {
            if (SheetReturnBlocked) return false;
            freeParticleCount = beads * ParticlesPerBeadAtResolution;
            lowAmount = false;
            return ResetTrial(usePresetAmount: true);
        }
#endif

        private void InitializeStartupPlayMode()
        {
            playMode = new WaxPlayModeState(WaxPlayMode.FirstPersonPlay);
            ApplyFirstPersonPlayEntry();
            if (!IsTrialScene && WaxRoomTransitions.ConsumeEnterWorkshopStanding())
            {
                EnterWorkshopStandingAtDoor();
            }
        }

        private void EnterWorkshopStandingAtDoor()
        {
            playMode.TrySetFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk);
            stepCamera.SetEnabled(false);
            firstPersonPosition = WaxFirstPersonInteractions.ClampFloorPosition(WaxRoomLayout.WorkshopDoorSpawnXZ);
            (firstPersonYaw, firstPersonPitch) = WaxFirstPersonInteractions.LookAtAngles(
                WaxFirstPersonInteractions.EyeWorldPosition(firstPersonPosition),
                activeLayout.WorkMat.HasMarker ? activeLayout.WorkMatCenter : WaxEnvironmentLayout.FirstPersonInitialLookTarget);
            PositionCamera();
            UpdateTrialPresentation();
            UpdateFirstPersonTargetPrompt();
        }

        internal bool TrySitAtWorkshopDesk()
        {
            if (!IsFirstPersonMode || !playMode.IsFreeWalkFirstPerson) return false;
            SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.Seated);
            return true;
        }

        internal bool TryStandUpFromWorkshopDesk()
        {
            if (!IsFirstPersonMode || !playMode.IsSeatedFirstPerson) return false;
            SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk);
            return true;
        }

        internal bool TryHandleWorkshopDoorKey(System.Action<string> sceneLoader = null)
        {
            if (!IsAtelierRealPlayUiTarget || !playMode.IsFreeWalkFirstPerson) return false;
            if (IsScreenOverlayOpen || inventoryOpen || encyclopediaOpen || IsBlendingScreenOpen || closeView)
                return false;
            if (!WaxRoomLayout.IsNearWorkshopDoor(firstPersonPosition)) return false;

            SetFirstPersonCursorLock(false);
            WaxRoomTransitions.MarkEnterSalesFloorFromWorkshop();
            return WaxRoomTransitions.TrySaveAndLoadScene(
                productSave, productState, WaxRoomLayout.SalesFloorSceneName, sceneLoader);
        }

        private void ApplyFirstPersonPlayEntry()
        {
            if (IsPressParametersFixed)
            {
                pressSpeedIndex = DefaultPressSpeedIndex;
                gapIndex = DefaultGapIndex;
            }
            meltingStage.UseBowlSeating = IsAtelierRealPlayUiTarget;
            // 起動時は炉の生成後に装備スプーンが決まるため、実プレイへの切替時に座り位置を確定する。
            if (IsAtelierRealPlayUiTarget) ApplyEquippedFurnace();
            closeView = false;
            CancelActivePointerTools();
            firstPersonPosition = WaxFirstPersonInteractions.ClampFloorPosition(WaxEnvironmentLayout.FirstPersonSpawnXZ);
            stepCamera.SetEnabled(true);
            SnapSeatedCameraToStop(WaxStepCameraStopId.Home);
            lastObservedWorkStep = workFlow.CurrentStep;
            lastObservedHeatingCloseupCamera = IsHeatingCloseupCameraActive;
            stopBeforeBlending = WaxStepCameraStopId.Home;
            stepCameraInitialized = true;
            workbenchStage?.SetPlayerAvatarVisible(false);
            workbenchStage?.SetZonesVisible(WaxEnvironmentLayout.ShouldShowZones(playMode.Current));
            SetFirstPersonCursorLock(!inventoryOpen && !IsScreenOverlayOpen);
            PositionCamera();
            UpdateTrialPresentation();
            UpdateFirstPersonTargetPrompt();
            ResetMeasurements();
        }

        private void SelectPlayMode(WaxPlayMode mode)
        {
            draggingFreeWalkLook = false;
            if (mode == WaxPlayMode.FirstPersonPlay)
            {
                if (!playMode.TryTransitionTo(WaxPlayMode.FirstPersonPlay)) return;
                if (!IsTrialScene && !meltingMode && fluid != null && fluid.IsPresetWax)
                {
                    meltingMode = true;
                    ResetTrial(keepBaseHeat: true, preserveSpoonFilm: spoonFilm != null);
                }
                ApplyFirstPersonPlayEntry();
                SyncAutoHeating();
                SyncPlayCanvasUi();
                return;
            }

            bool wasFirstPerson = IsFirstPersonMode;
            bool wantMelting = mode == WaxPlayMode.MeltingTrial;
            playMode.TryTransitionTo(mode);
            meltingStage.UseBowlSeating = IsAtelierRealPlayUiTarget;
            workbenchStage?.SetZonesVisible(WaxEnvironmentLayout.ShouldShowZones(playMode.Current));
            if (wasFirstPerson)
            {
                stepCamera.SetEnabled(false);
                SetFirstPersonCursorLock(false);
                firstPersonTargetPrompt = default;
                workbenchStage?.SetPlayerAvatarVisible(true);
            }
            if (meltingMode != wantMelting)
            {
                SelectTrialMode(wantMelting);
                playMode.TryTransitionTo(meltingMode ? WaxPlayMode.MeltingTrial : WaxPlayMode.PressTrial);
            }
            else if (wasFirstPerson)
            {
                PositionCamera();
                UpdateTrialPresentation();
                ResetMeasurements();
            }
            SyncPlayCanvasUi();
        }

        private void SelectFirstPersonCameraMode(WaxFirstPersonCameraMode cameraMode)
        {
            if (!IsFirstPersonMode || !playMode.TrySetFirstPersonCameraMode(cameraMode)) return;
            draggingFreeWalkLook = false;
            EnsureAtelierRealPlayCursorVisible();
            if (cameraMode == WaxFirstPersonCameraMode.Seated)
            {
                stepCamera.SetEnabled(true);
                WaxStepCameraStopId resumeStop = stepCamera.TargetStop;
                bool heatingCloseup = IsHeatingCloseupCameraActive;
                if (workFlow.CurrentStep != lastObservedWorkStep || heatingCloseup != lastObservedHeatingCloseupCamera)
                {
                    lastObservedWorkStep = workFlow.CurrentStep;
                    lastObservedHeatingCloseupCamera = heatingCloseup;
                    resumeStop = WaxStepCameras.StopForStep(workFlow.CurrentStep);
                }
                SnapSeatedCameraToStop(resumeStop);
            }
            else
            {
                stepCamera.SetEnabled(false);
                firstPersonPosition = WaxFirstPersonInteractions.ClampFloorPosition(WaxEnvironmentLayout.FirstPersonSpawnXZ);
                (firstPersonYaw, firstPersonPitch) = WaxFirstPersonInteractions.LookAtAngles(
                    WaxFirstPersonInteractions.EyeWorldPosition(firstPersonPosition),
                    activeLayout.WorkMat.HasMarker ? activeLayout.WorkMatCenter : WaxEnvironmentLayout.FirstPersonInitialLookTarget);
            }
            PositionCamera();
            UpdateTrialPresentation();
            UpdateFirstPersonTargetPrompt();
            ResetMeasurements();
            SyncPlayCanvasUi();
        }

        private bool TryFindFirstLoadableTrayLot(out long lotId)
        {
            lotId = 0;
            if (!meltingMode || fluid == null || !fluid.SpoonActive || productState == null || beadMelting == null)
                return false;
            if (beadMelting.LoadedBeadCount >= WaxBeadMelting.MaximumBeads) return false;
            int capacity = fluid.Capacity - fluid.Count - beadMelting.RemainingPortions;
            if (capacity < fluid.PortionsPerBead) return false;

            foreach (var lot in productState.Lots)
            {
                if (WaxWorkshopAdapter.TrayLoadCount(lot, beadMelting, bulk: false) <= 0) continue;
                lotId = lot.LotId;
                return true;
            }
            return false;
        }

        private WaxInteractContext CaptureFirstPersonInteractContext()
        {
            bool canLoadBead = TryFindFirstLoadableTrayLot(out _);
            bool hasPouredWax = meltingMode
                ? (productState?.CastSession == null && fluid.NormalPouredCount > 0 && !SheetReturnBlocked)
                : (fluid.Count > 0 && !releasing && densityRenderer.PlacedSheetReadyToPress
                    && (!DoublePressActive || (fluid.MountedPartCount > 0 && fluid.BackgroundCount > 0)));
            bool isHeadPressed = !meltingMode && pressed;
            bool canReleaseHead = !meltingMode && pressed && fluid.CanReleaseHead
                && (!DoublePressActive || blockedBySolid || fullPressAt >= 0f);
            bool canReset = !SheetReturnBlocked;
            return new WaxInteractContext(
                workFlow.CurrentStep, canLoadBead, hasPouredWax, isHeadPressed, canReleaseHead, canReset);
        }

        private bool TryExecuteFirstPersonAction(WaxInteractAction action)
        {
            switch (action)
            {
                case WaxInteractAction.LoadBead:
                    if (!TryFindFirstLoadableTrayLot(out long lotId)) return false;
                    LoadFromTray(lotId, bulk: false);
                    return true;

                case WaxInteractAction.StartPress:
                    if (meltingMode)
                    {
                        if (productState?.CastSession != null || fluid.NormalPouredCount <= 0 || SheetReturnBlocked)
                            return false;
                        SelectTrialMode(false);
                    }
                    if (meltingMode || pressed || releasing || fluid.Count <= 0 || !densityRenderer.PlacedSheetReadyToPress)
                        return false;
                    TogglePress();
                    return true;

                case WaxInteractAction.ReleaseHead:
                    if (meltingMode || !pressed || !fluid.CanReleaseHead) return false;
                    TogglePress();
                    return true;

                case WaxInteractAction.Reset:
                    if (SheetReturnBlocked) return false;
                    return ResetTrial();

                default:
                    return false;
            }
        }

        private void SelectTrialMode(bool useMelting)
        {
            if (meltingMode == useMelting || SheetReturnBlocked || !CancelMouldCastIfActive()) return;
            if (CanFinishSpoonBatch)
            {
                CompleteSpoonFilm();
                if (!IsFirstPersonMode)
                    playMode.TryTransitionTo(meltingMode ? WaxPlayMode.MeltingTrial : WaxPlayMode.PressTrial);
                return;
            }
            if (meltingMode)
            {
                fluid.ReadPouredCount();
                RecordFirstPour();
                fluid.CapturePouredWax();
            }
            meltingMode = useMelting;
            if (!IsFirstPersonMode)
                playMode.TryTransitionTo(meltingMode ? WaxPlayMode.MeltingTrial : WaxPlayMode.PressTrial);
            ResetTrial(keepBaseHeat: useMelting, preserveSpoonFilm: spoonFilm != null);
        }

        private void ToggleStirring()
        {
            if (IsAtelierRealPlayUiTarget || spoonStationMotion.IsMoving) return;
            stirring = !stirring;
            ResetMeasurements();
        }

        private void ToggleStirrerShape()
        {
            WaxStirrerShape next = fluid.StirrerShape == WaxStirrerShape.Spatula
                ? WaxStirrerShape.Rod
                : WaxStirrerShape.Spatula;
            fluid.SetStirrerShape(next);
            manualStirTarget = Vector2.ClampMagnitude(manualStirTarget, MaxManualStirRadius);
            UpdateTrialPresentation();
            ResetMeasurements();
        }

        private void CycleStirringSpeed()
        {
            if (stirringSpeed < DefaultStirringSpeed)
                SetStirringSpeed(DefaultStirringSpeed);
            else if (stirringSpeed < MaximumStirringSpeed)
                SetStirringSpeed(MaximumStirringSpeed);
            else
                SetStirringSpeed(MinimumStirringSpeed);
        }

        private void SetStirringSpeed(float speed)
        {
            if (stirringSpeed == speed) return;
            stirringSpeed = speed;
            ResetMeasurements();
        }

        private void AdjustSpoon(float tiltChange, float offsetChange, float offsetZChange = 0f)
        {
            if (spoonStationMotion.IsMoving || spoonStationMotion.Station == WaxSpoonStation.Furnace
                && (tiltChange != 0f || offsetChange != 0f || offsetZChange != 0f)) return;
            spoonTiltDegrees = Mathf.Clamp(spoonTiltDegrees + tiltChange, 0f, MaxSpoonTiltDegrees);
            pourOffset = Mathf.Clamp(pourOffset + offsetChange, -MaxPourOffset, MaxPourOffset);
            spoonOffsetZ = Mathf.Clamp(spoonOffsetZ + offsetZChange, -MaxSpoonOffsetZ, MaxSpoonOffsetZ);
            if (!SpoonOverFurnace) StopSpoonHeating();
            if (!fluid.PourScanEnabled || spoonTiltDegrees <= 0f)
            {
                pourScanElapsed = 0f;
                pourScanOffset = Vector2.zero;
            }
            else
            {
                pourScanOffset = WaxFluidSimulation.ComputePourScanOffset(spoonTiltDegrees, pourScanElapsed, fluid.PourScanEnabled);
            }
            fluid.SetSpoonPose(spoonTiltDegrees, pourOffset + pourScanOffset.x, spoonOffsetZ + pourScanOffset.y,
                spoonStationMotion.Offset);
            UpdateTrialPresentation();
            ResetMeasurements();
        }

        private bool SpoonOverFurnace => meltingMode && spoonStationMotion.CanHeat && spoonTiltDegrees == 0f;

        private void MoveSpoonTo(WaxSpoonStation station, bool immediate = false)
        {
            if (!meltingMode || spoonTiltDegrees != 0f || !spoonStationMotion.Start(station,
                new Vector3(pourOffset, 0f, spoonOffsetZ), immediate)) return;
            StopSpoonHeating();
            stirring = false;
            if (station != WaxSpoonStation.Furnace) ResetMeltSpatula();
            manualStirring = false;
            manualStirVelocity = Vector3.zero;
            selectingDropPosition = false;
            pourOffset = spoonOffsetZ = 0f;
            pourScanElapsed = 0f;
            pourScanOffset = Vector2.zero;
            fluid.SetSpoonPose(0f, 0f, 0f, spoonStationMotion.Offset);
            if (immediate) SyncAutoHeating();
            SyncSeatedStepCameraState();
            UpdateTrialPresentation();
            ResetMeasurements();
        }

        private void StartSpoonHeating()
        {
            if (beadMelting == null || beadMelting.Heating) return;
            beadMelting.Heating = true;
            ClearSpoonFilm();
            if (!firstPourAt.HasValue) spoonHeatingStoppedAt = null;
        }

        private void StopSpoonHeating()
        {
            if (!beadMelting.Heating) return;
            beadMelting.Heating = false;
            if (!firstPourAt.HasValue) spoonHeatingStoppedAt = simulatedTime;
        }

        private void RecordFirstPour()
        {
            if (firstPourAt.HasValue || fluid.NormalPouredCount <= 0) return;
            firstPourAt = simulatedTime;
            spoonTemperatureAtFirstPour = beadMelting.SpoonTemperature;
        }

        private void StartReheating(int side)
        {
            if (DoublePressActive) return;
            if (fluid.RimEmbossHeaterActive) fluid.SetRimEmbossHeater(false);
            densityRenderer.ClearSurfaceCoatings();
            freehandPenDragging = false;
            imprintMeasurement = null;
            fluid.SetReheating(side);
            InvalidateSurfaceDetails();
            paused = false;
            accumulator = 0f;
            ResetMeasurements();
        }

        private bool CanSelectWaxKind => !beadMelting.HasBatch;

        private void SelectWaxKind(WaxKind kind)
        {
            if (!CanSelectWaxKind) return;
            fluid.SetWaxKind(kind);
            ResetMeasurements();
        }

        private void SelectBaseKind(WaxBaseKind kind)
        {
            fluid.SetBaseKind(kind);
            ResetMeasurements();
        }

        private bool TryReturnUnmeltedBeads()
        {
            if (!beadMelting.TryReturnTrayBeads(beads => CommitWorkshopTransaction(id =>
                WaxWorkshopAdapter.TryReturnToTray(productState, productTransactions, id, beads)))) return false;
            if (!beadMelting.HasBatch || beadMelting.DemoBeadCount == 0) return true;
            int portions = 0;
            for (int bead = 0; bead < beadMelting.DemoBeadCount; bead++)
                portions += beadMelting.RemainingParticles(bead);
            // A tilt can materialize the remainder before it reaches the rim.
            // On cancellation return still-solid beads that have not left the spoon.
            if (fluid.LooseBeadStart < fluid.Count
                && (lastSpoonResidueDestination == SpoonResidueDestination.None
                    || lastSpoonResidueDestination == SpoonResidueDestination.Discarded
                    && lastSpoonNormalPouredCount == 0))
            {
                int start = fluid.LooseBeadStart;
                int count = fluid.Count - start;
                var positions = new Vector4[count];
                var thermal = new Vector4[count];
                fluid.Positions.GetData(positions, 0, start, count);
                fluid.ThermalState.GetData(thermal, 0, start, count);
                for (int i = 0; i < count; i++)
                    if (trayLooseParticles?[start + i] != true && positions[i].w < 0.5f && thermal[i].z > 0.5f) portions++;
            }
            trayLooseParticles = null;

            if (beadMelting.MixedColorUnits is Vector3Int mixed)
                thinSheetStock.ReturnMixedBatchRemainder(portions, mixed);
            else
                waxKindStock.ReturnPortions(preparedWaxKind, portions);
            if (portions > 0)
            {
                decimal grams = WaxBeadMelting.GramsPerBead * portions / beadMelting.PortionsPerBead;
                beadReturnMessage = $"未融解の蝋 {grams:F3}g（{portions}粒子分）を"
                    + (beadMelting.MixedColorUnits.HasValue ? "混合ストック" : "所持蝋") + "へ返却しました。";
                Debug.Log("[193-6] " + beadReturnMessage, this);
            }
            return true;
        }

        private bool ResetTrial(bool usePresetAmount = false, bool keepBaseHeat = false,
            bool preserveSpoonFilm = false)
        {
            if (SheetReturnBlocked || !ClearPoolFilm() || !ClearUnderlay()) return false;
            if (!CancelMouldCastIfActive()) return false;
#if !UNITY_EDITOR
            usePresetAmount = false;
#endif
            if (!TryReturnUnmeltedBeads()) return false;
            rimTrialId++;
            rimCurrentPressId = 0;
            rimObservationMask = 0;
            rimPendingPoint = null;
            rimLiftAt = -1f;
            // Preserve stamp tilt, offset and press speed so the same initial state can be replayed.
            densityRenderer.ClearSurfaceCoatings();
            freehandPenDragging = false;
            ClearCutResult();
            imprintMeasurement = null;
            spoonPeelMessage = null;
            cutMissingCells = System.Array.Empty<Vector3>();
            cutImprintOffset = null;
            cutImprintHeight = null;
            cutImprintHeightfield = null;
            pressWrinkleStrength = 0f;
            // CapturePouredWax (including a spoon peel) synchronously refreshed the bubble slots.
            if (meltingMode || usePresetAmount || !fluid.HasPouredInitialState
                || fluid.IsSolidificationTrial || fluid.IsTrappedAirTrial)
                pouredPit = default;
            else if (fluid.SpoonActive)
            {
                escapePit.Observe(fluid.BubbleSamples);
                pouredPit = escapePit.ForReplay();
            }
            escapePit = pouredPit;
            beadMelting.Reset();
            CancelSpoonLoadingDrag();
            spoonLoadingConfirmed = false;
            if (!preserveSpoonFilm) ClearSpoonFilm();
            // Keep the first-pour measurement with captured wax through the stamping phase.
            if (meltingMode || usePresetAmount || !fluid.HasPouredInitialState
                || fluid.IsSolidificationTrial || fluid.IsTrappedAirTrial)
            {
                spoonHeatingStoppedAt = null;
                firstPourAt = null;
                spoonTemperatureAtFirstPour = null;
            }
            stirring = false;
            stirringSpeed = DefaultStirringSpeed;
            ResetMeltSpatula();
            manualStirring = false;
            manualStirVelocity = Vector3.zero;
            selectingDropPosition = false;
            spoonTiltDegrees = 0f;
            pourOffset = 0f;
            spoonOffsetZ = 0f;
            spoonStationMotion.Reset();
            pourScanElapsed = 0f;
            pourScanOffset = Vector2.zero;
            if (meltingMode)
            {
                fluid.ResetMelting(keepBaseHeat);
                if (spoonStationMotion.Offset != Vector3.zero)
                    fluid.SetSpoonPose(0f, 0f, 0f, spoonStationMotion.Offset);
            }
            else
            {
                fluid.Reset(lowAmount, usePresetAmount, requestedParticleCount: freeParticleCount);
            }
            meltingStage.ResetTools();
            accumulator = 0f;
            simulatedTime = 0f;
            stampHeight = RaisedStampHeight;
            pressed = false;
            blockedBySolid = false;
            headStopBreakdownLogged = false;
            releasing = false;
            patternFormingSummaryPending = false;
            patternFormingHeights = null;
            pressBeganAt = -1f;
            fullPressAt = -1f;
            paused = false;
            showHead = true;
            captureAtFullPress = false;
            ObserveEscapePit();
            ResetTrappedAirMeasurements();
            PositionCamera();
            UpdateTrialPresentation();
            ResetMeasurements();
            workFlow.Reset();
            SyncSeatedStepCameraState();
            SyncAutoHeating();
            SyncPlayCanvasUi();
            return true;
        }

        private void ToggleCamera()
        {
            topView = !topView;
            PositionCamera();
            ResetMeasurements();
        }

        private void ToggleCloseView()
        {
            closeView = !closeView;
            PositionCamera();
            ResetMeasurements();
        }
    }
}
