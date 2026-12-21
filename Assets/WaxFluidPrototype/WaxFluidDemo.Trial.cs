using UnityEngine;

namespace Sealingwax.Prototype
{
    // Trial transitions, tool settings and replay actions shared by keyboard and GUI.
    public sealed partial class WaxFluidDemo
    {
        private int? freeParticleCount;

        private bool CanPlaceSheetBase => !meltingMode && fluid.HasPouredInitialState
            && !fluid.IsTrappedAirTrial && !DoublePressActive && cutResult == null && fluid.Count > 0
            && pressBeganAt < 0f && stampHeight >= RaisedStampHeight && fluid.ReheatSide == 0
            && densityRenderer.Error == null && !densityRenderer.HasPlacedSheet;

        private bool CanPlaceThinSheet => thinSheetKitUnlocked && CanPlaceSheetBase
            && thinSheetStock.CountOf(thinSheetColorIndex) > 0;

        private bool CanPlaceSpoonFilmSheet => CanPlaceSheetBase && spoonFilmStock.Count > 0;

        private bool HasUnpressedPouredPool => !meltingMode && fluid.HasPouredInitialState
            && !fluid.IsSolidificationTrial && !fluid.IsTrappedAirTrial && !DoublePressActive
            && cutResult == null && fluid.Count > 0 && pressBeganAt < 0f
            && stampHeight >= RaisedStampHeight && fluid.ReheatSide == 0 && densityRenderer.Error == null;

        private bool CanPlacePoolFilm => HasUnpressedPouredPool
            && !densityRenderer.HasPlacedSheet && spoonFilmStock.Count > 0;

        private bool CanReturnPoolFilm => densityRenderer.PoolFilmSheet != null
            && !densityRenderer.PoolFilmSheet.Consumed && !pressed && pressBeganAt < 0f;

        private void SetSheetSize(WaxSheetSize size)
        {
            sheetSize = size;
            bool changed = false;
            if (densityRenderer.PoolFilmSheet is WaxPoolFilmPlacement pool && !pool.Consumed && pool.Size != size)
            {
                pool.Size = size;
                changed = true;
            }
            if (pressBeganAt < 0f)
            {
                if (densityRenderer.SpoonFilmSheet is WaxSpoonFilmPlacement filmSheet && filmSheet.Size != size)
                {
                    filmSheet.Size = size;
                    changed = true;
                }
                if (densityRenderer.ThinSheet is WaxThinSheetPlacement thin && thin.Size != size)
                {
                    thin.Size = size;
                    changed = true;
                }
            }
            if (changed) ResetMeasurements();
        }

        private void SetSheetPlacementMode(WaxSheetPlacementMode mode)
        {
            sheetPlacementMode = mode;
            bool changed = false;
            if (pressBeganAt < 0f && !pressed && !releasing)
            {
                if (densityRenderer.SpoonFilmSheet is WaxSpoonFilmPlacement filmSheet
                    && !filmSheet.IsHeating && !filmSheet.ReadyToPress && filmSheet.PlacementMode != mode)
                {
                    filmSheet.PlacementMode = mode;
                    changed = true;
                }
                if (densityRenderer.ThinSheet is WaxThinSheetPlacement thin
                    && !thin.IsHeating && !thin.ReadyToPress && thin.PlacementMode != mode)
                {
                    thin.PlacementMode = mode;
                    changed = true;
                }
            }
            if (changed) ResetMeasurements();
        }

        private void PlaceThinSheet()
        {
            Vector2 centerXZ = fluid.ReadPouredCenterXZ();
            if (!thinSheetStock.TryTake(thinSheetColorIndex)) return;
            densityRenderer.ThinSheet = new WaxThinSheetPlacement(thinSheetColorIndex, centerXZ.x,
                thinSheetThickness, embossHeatingSeconds, centerXZ.y, sheetSize, unchecked(++thinSheetSeed),
                sheetPlacementMode);
            ShowSurfaceCoatings();
        }

        private void PlaceSpoonFilmSheet()
        {
            if (!CanPlaceSpoonFilmSheet) return;
            Vector2 centerXZ = fluid.ReadPouredCenterXZ();
            if (!spoonFilmStock.TryTake(out WaxSpoonFilm film)) return;
            float thickness = film.Grade == WaxSpoonFilmGrade.Normal
                ? thinSheetThickness
                : Mathf.Min(thinSheetThickness, WaxPoolFilmPlacement.ThinThickness);
            densityRenderer.SpoonFilmSheet = new WaxSpoonFilmPlacement(film, centerXZ.x, thickness,
                embossHeatingSeconds, centerXZ.y, sheetSize, sheetPlacementMode);
            ShowSurfaceCoatings();
        }

        private bool CanAddDebugSpoonFilmSheet => spoonFilmStock.Count < WaxSpoonFilmStock.Capacity;

        private void AddDebugSpoonFilmSheet()
        {
            if (!CanAddDebugSpoonFilmSheet) return;
            WaxSpoonFilm debugFilm = WaxSpoonFilm.CreateForDebug(
                thinSheetColorIndex, unchecked(++spoonFilmSeed), System.DateTime.UtcNow);
            spoonFilmStock.TryCollect(debugFilm, fluorineSpoon: true);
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
            if (!CanPlacePoolFilm) return;
            Vector2 centerXZ = fluid.ReadPouredCenterXZ();
            if (!spoonFilmStock.TryTake(out WaxSpoonFilm film)) return;
            densityRenderer.PoolFilmSheet = new WaxPoolFilmPlacement(film, centerXZ, sheetSize);
            ShowSurfaceCoatings();
        }

        private void ReturnPoolFilm()
        {
            if (!CanReturnPoolFilm) return;
            WaxSpoonFilm film = densityRenderer.PoolFilmSheet.Film;
            densityRenderer.PoolFilmSheet = null;
            spoonFilmStock.TryReturn(film);
            UpdateTrialPresentation();
            ResetMeasurements();
        }

        private void ClearPoolFilm(bool returnIfUnconsumed = true)
        {
            WaxPoolFilmPlacement placed = densityRenderer.PoolFilmSheet;
            if (placed == null) return;
            if (returnIfUnconsumed && !placed.Consumed)
                spoonFilmStock.TryReturn(placed.Film);
            densityRenderer.PoolFilmSheet = null;
        }

        private void CollectSpoonPeel()
        {
            if (!thinSheetStock.TryCollectSpoonPeel(fluid, out int portions))
            {
                spoonPeelMessage = "スプーンに残った蝋がすべて固まり、混合ストックに収まると削り取れます。";
                return;
            }
            meltingMode = !fluid.HasPouredInitialState;
            ResetTrial();
            spoonPeelMessage = $"削り取った蝋 {portions * fluid.ParticleGrams:F3}g を混合ストックに入れました。";
        }

        private void CompleteSpoonFilm()
        {
            if (spoonFilm != null || spoonFilmCreatedForBatch) return;
            spoonFilm = WaxSpoonFilm.TryCreate(beadMelting, fluid.Kind, fluid.NormalPouredCount,
                spoonHeatingStoppedAt, firstPourAt, spoonTemperatureAtFirstPour,
                unchecked(++spoonFilmSeed), System.DateTime.UtcNow, FluorineSpoonSelected);
            if (spoonFilm != null)
            {
                spoonFilmCreatedForBatch = true;
                ApplySpoonFilmVisibility();
            }
        }

        private void ApplySpoonFilmVisibility()
        {
            meltingStage.SetFilm(showSpoonFilm ? spoonFilm : null);
        }

        private void CollectSpoonFilm()
        {
            if (!spoonFilmStock.TryCollect(spoonFilm, FluorineSpoonSelected)) return;
            ClearSpoonFilm();
        }

        private void ClearSpoonFilm()
        {
            spoonFilm = null;
            meltingStage.SetFilm(null);
        }

        private bool FluorineSpoonSelected => fluorineSpoonUnlocked && useFluorineSpoon;

        private bool CanMeltUnsoldSeal => !meltingMode && !pressed && !releasing && fullPressAt >= 0f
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
                    + $"{ReleaseSolidification}／平均 {fluid.Temperature:F1}℃／{ReleaseReadiness}\n"
                    + $"{HeadReleaseSettings}";
                Debug.Log($"[05-3 離型開始の記録]\n{lastReleaseRecord}", this);
                if (fullPressAt >= 0f && !blockedBySolid)
                {
                    cutImprintOffset = stampOffset;
                    cutImprintHeight = stampHeight;
                    cutImprintTilt = stampTiltDegrees;
                    cutImprintHeightfield = fluid.ActiveStampHeightfield;
                    cutImprintPatternDepth = fluid.ActiveStampHead != null
                        ? fluid.ActiveStampHead.MaximumDepth
                        : cutImprintHeightfield != null ? WaxStampHeightfield.MaximumDepth(cutImprintHeightfield) : 0f;
                    cutImprintPatternName = ActiveStampPatternName;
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

        private string ActiveStampPatternName => fluid.StampMode switch
        {
            WaxStampMode.Product => fluid.ActiveStampHead != null ? fluid.ActiveStampHead.DisplayName : null,
            WaxStampMode.SnowflakeTest => "雪の結晶テスト",
            _ => null
        };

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
            if (mode == fluid.StampMode) return;

            if (mode == WaxStampMode.Product)
            {
                snowflakeHead ??= WaxStampHead.LoadSnowflake(out generatedSnowflakeHead);
                fluid.SetStampMode(WaxStampMode.Product, snowflakeHead);
            }
            else
            {
                fluid.SetStampMode(mode);
            }
            UpdateGrooveGuide();
            ResetTrial(usePresetAmount: fluid.IsTrappedAirTrial);
        }

        private void CycleGrooveWidth()
        {
            if (fluid.UsesPatternStamp) return;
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

        private void SelectAmount(bool useLowAmount)
        {
            freeParticleCount = null;
            particleCountNotice = null;
            lowAmount = useLowAmount;
            ResetTrial(true);
        }

        // The user-facing amount unit is beads: one bead is ParticlesPerBead particles
        // at standard resolution, scaled to the active resolution via the batch size.
        private int ParticlesPerBeadAtResolution => fluid.BatchParticleCount / WaxBeadMelting.BeadsPerBatch;
        private int BeadCapacity => fluid.Capacity / ParticlesPerBeadAtResolution;

        private void SelectBeadCount(int beads)
        {
            freeParticleCount = beads * ParticlesPerBeadAtResolution;
            lowAmount = false;
            ResetTrial(usePresetAmount: true);
        }

        private void SelectTrialMode(bool useMelting)
        {
            if (meltingMode == useMelting)
            {
                return;
            }
            if (meltingMode)
            {
                fluid.ReadPouredCount();
                RecordFirstPour();
                CompleteSpoonFilm();
                fluid.CapturePouredWax();
            }
            meltingMode = useMelting;
            ResetTrial(keepBaseHeat: useMelting, preserveSpoonFilm: spoonFilm != null);
        }

        private void ToggleStirring()
        {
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
            fluid.SetSpoonPose(spoonTiltDegrees, pourOffset + pourScanOffset.x, spoonOffsetZ + pourScanOffset.y);
            UpdateTrialPresentation();
            ResetMeasurements();
        }

        private bool SpoonOverFurnace => meltingMode && spoonTiltDegrees == 0f
            && pourOffset == 0f && spoonOffsetZ == 0f;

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
            imprintMeasurement = null;
            fluid.SetReheating(side);
            InvalidateSurfaceDetails();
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

        private void ResetTrial(bool usePresetAmount = false, bool keepBaseHeat = false,
            bool preserveSpoonFilm = false)
        {
            rimTrialId++;
            rimCurrentPressId = 0;
            rimObservationMask = 0;
            rimPendingPoint = null;
            rimLiftAt = -1f;
            // Preserve stamp tilt, offset and press speed so the same initial state can be replayed.
            densityRenderer.ClearSurfaceCoatings();
            densityRenderer.ThinSheet = null;
            densityRenderer.SpoonFilmSheet = null;
            ClearPoolFilm();
            ClearCutResult();
            imprintMeasurement = null;
            spoonPeelMessage = null;
            cutMissingCells = System.Array.Empty<Vector3>();
            cutImprintOffset = null;
            cutImprintHeight = null;
            cutImprintHeightfield = null;
            cutImprintPatternDepth = 0f;
            cutImprintPatternName = null;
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
            spoonFilmCreatedForBatch = false;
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
            manualStirring = false;
            manualStirVelocity = Vector3.zero;
            selectingDropPosition = false;
            spoonTiltDegrees = 0f;
            pourOffset = 0f;
            spoonOffsetZ = 0f;
            pourScanElapsed = 0f;
            pourScanOffset = Vector2.zero;
            if (meltingMode)
            {
                fluid.ResetMelting(keepBaseHeat);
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
