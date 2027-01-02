using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Unity lifecycle and fixed-step loop. Keep all fields here to preserve serialized names and initializer order.
    public sealed partial class WaxFluidDemo : MonoBehaviour
    {
        internal const float RaisedStampHeight = 28f;
        internal const float VisualRadius = WaxFluidSimulation.Spacing * (0.66f / WaxFluidSimulation.PreviousSpacing); // 粒子表示の半径と表面深度の基準半径。衝突半径とは別。
        private const float StampThickness = WaxFluidSimulation.StampThickness;
        private const float MaxStampTiltDegrees = 10f; // 仮置き: 傾きの範囲は ±10°。
        private const float StampTiltDegreesPerSecond = 2.5f;
        private const int MaxStepsPerFrame = 8;
        // 仮: スプーンの傾き範囲 (度)・角速度 (度/秒)、注ぐ位置の移動範囲・刻み (mm)。
        private const float MaxSpoonTiltDegrees = 75f;
        private const float SpoonTiltDegreesPerSecond = 80f;
        private const float MaxPourOffset = 6f;
        private const float PourOffsetStep = 2f;
        // 暫定: スプーンの連続移動速度 (mm/s) と前後移動範囲 (mm、X の MaxPourOffset と同値)。
        private const float SpoonMovePerSecond = 12f;
        private const float MaxSpoonOffsetZ = 6f;
        // 仮: ヘッド中心を左右にずらす範囲 (mm)・速さ (mm/s)、近接確認の表示範囲。
        private const float MaxStampOffset = 6f;
        private const float ProvisionalPressOffsetLimit = 1f; // 暫定値 (mm)。押印中も開始位置の左右に小さく調整できるようにする。
        private const float StampOffsetPerSecond = 2.5f;
        private const float CloseViewSize = 20f;
        // 仮: 棒の角速度 (rad/s)。既定は先端が約 18 mm/s で動く。
        private const float MinimumStirringSpeed = 1.5f;
        internal const float DefaultStirringSpeed = 2.25f;
        private const float MaximumStirringSpeed = 6f;
        // 仮置き: 手動攪拌の上限速度 (mm/s)。実プレイの感触で後日調整する前提。
        internal const float MaxManualStirSpeedMmPerSecond = 240f;

        // 仮置き: 遅い・普通・速いの押す速さ (mm/s)。初期値は普通。
        internal const float DefaultPressSpeed = 22f;
        internal const int DefaultPressSpeedIndex = 1;
        private static readonly float[] PressSpeeds = { 5f, DefaultPressSpeed, 50f };
        // Wax squeezes in the final 2 mm. The slow approach allows up to ~0.4 s there (~8x the ~0.05 s baseline squeeze).
        // Default press time grows from 1.19 s to ~1.5 s (+0.3 s). PR #88 slowed the full descent to 5.24 s.
        // After 0.4 s of head contact, modeled wax temperatures drop from 90°C to ~72°C or from 80°C to ~65°C.
        // Both stay above the 60°C solidification point during the slow approach.
        private const float SlowApproachDistance = 2f;
        // 仮置き: 02-3 の精度・負荷試験用。製品の溝寸法や最小厚みの決定値ではない。
        private static readonly float[] GrooveWidths = { 3f, 1.5f, 1f };
        // 比較試験は先頭の隙間を使用し、通常の押印は 1.1 mm から始める（2026-12-21 ユーザー決定）。
        internal const int DefaultGapIndex = 3;
        private static readonly float[] LoweredStampHeights =
            { WaxFluidSimulation.ReferencePressGap, WaxFluidSimulation.RimPressGap, 1.5f, 1.1f };
        internal static float DefaultMinimumGap => LoweredStampHeights[DefaultGapIndex];

        // 仮: 06-1 の押し行程は既存の比較距離を維持する。
        internal const float AirTrialEndHeight = WaxFluidSimulation.ReferencePressGap;
        internal const float AirTrialStartHeight = AirTrialEndHeight + WaxFluidSimulation.PreviousSpacing;
        internal const float AirTrialPressSpeed = DefaultPressSpeed; // 既存の普通の速さ (mm/s)。
        private const float AirMeasurementInterval = 0.2f; // 仮: 計測専用の同期読み戻し間隔 (計算秒)。

        [SerializeField] private ComputeShader fluidShader = null;
        [SerializeField] private Shader particleShader = null;
        [SerializeField] private Shader litShader = null;

        [Header("粒子間隔（起動時に適用）")]
        [SerializeField] private WaxParticleResolution particleResolution = WaxParticleResolution.Fine;

        [Header("09-1 ラメ")]
        [SerializeField] private WaxGlitterBlend runnyGlitter;
        [SerializeField] private WaxGlitterBlend tenaciousGlitter;
        [SerializeField] private WaxGlitterBlend glitterTenaciousBlend = new(WaxGlitterKind.Gold, 1f);
        [SerializeField, Range(0f, WaxGlitter.MaximumAddedGrams)] private float addedGlitterGrams = WaxGlitter.DefaultAddedGrams;
        [SerializeField, Min(0f)] private float glitterDiffusion = WaxGlitter.DefaultDiffusion;
        [SerializeField, Min(0f)] private float glitterStirringExchange = WaxGlitter.DefaultStirringExchange;
        [Header("09-2 ラメの反射")]
        [SerializeField, Range(0f, 1f)] private float glitterBrightness = WaxGlitter.DefaultBrightness;
        [SerializeField, Range(0f, WaxGlitter.MaxTransmissionDepth)] private float glitterTransmissionDepth = WaxGlitter.DefaultTransmissionDepth;
        [SerializeField, Range(0f, 1f)] private float glitterAuroraShift = WaxGlitter.DefaultAuroraShift;
        // 09-3: 検証タブでのみ変更・適用する。
        [SerializeField, HideInInspector] private WaxPowderColor powderColor = WaxPowderColor.Ivory;
        [SerializeField, HideInInspector]
        private float powderRadius = WaxPowderCoating.DefaultRadius;
        [Header("ペン")]
        [SerializeField] private WaxPenColor penColor = WaxPenColor.Gold;
        [SerializeField, Range(WaxFreehandPenLayer.MinRadius, WaxFreehandPenLayer.MaxRadius)]
        private float freehandPenRadius = WaxFreehandPenLayer.DefaultRadius;
        [Header("09-5 ペラペラとエンボスヒーター")]
        [SerializeField] private bool thinSheetKitUnlocked = true;
        [SerializeField] private int thinSheetColorIndex = WaxParticleColor.GoldIndex;
        [SerializeField, Range(1, WaxThinSheetStock.MaxBeads)] private int thinSheetBeads = WaxThinSheetStock.DefaultBeads;
        [SerializeField, Range(WaxThinSheetPlacement.MinThickness, WaxThinSheetPlacement.MaxThickness)]
        private float thinSheetThickness = WaxThinSheetPlacement.DefaultThickness;
        [SerializeField, Range(WaxThinSheetPlacement.MinHeatingSeconds, WaxThinSheetPlacement.MaxHeatingSeconds)]
        private float embossHeatingSeconds = WaxThinSheetPlacement.DefaultHeatingSeconds;
        [SerializeField] private WaxSheetSize sheetSize = WaxSheetSize.Medium;
        [Header("10-1 炉")]
        [SerializeField] private bool electricFurnaceUnlocked = true;
        [SerializeField] private WaxFurnace furnace = WaxFurnace.Candle;
        [Header("10-2 スプーン")]
        [SerializeField] private bool fluorineSpoonUnlocked = true;
        [SerializeField] private bool useFluorineSpoon;
        [SerializeField] private bool spoonWallAdhesionEnabled = false;
        [SerializeField] private bool showSpoonFilm = false;
        [SerializeField] private bool containerWallEnabled = false;
        [SerializeField] private bool pourScanEnabled = WaxFluidSimulation.DefaultPourScanEnabled;
        [Header("11 表面の見た目")]
        [SerializeField, Range(0f, 1f)] private float escapePitChance = 0.08f;
        [SerializeField] private bool matteRim = true;
        [SerializeField] private bool logRimDiagnostics = true;
        [Header("337 ステップ連動カメラ")]
        [SerializeField, Min(0f), Tooltip("ステップ間カメラ移動のイージング所要時間（秒）")]
        private float stepCameraTransitionSeconds = WaxStepCameras.DefaultTransitionSeconds;
        [SerializeField, Tooltip("①入れる：ワックス皿＋炉を見るストップ（距離・高さ・見下ろし角）")]
        private WaxStepCameraStopParams loadBeadsCameraStop = WaxStepCameras.DefaultLoadBeadsStop;
        [SerializeField, Tooltip("②溶かす：炉の寄りストップ（距離・高さ・見下ろし角）")]
        private WaxStepCameraStopParams meltCameraStop = WaxStepCameras.DefaultMeltStop;
        [SerializeField, Tooltip("②溶かす（炉上で加熱中）：スプーンを斜め上から覗く近接ストップ（距離・高さ・見下ろし角）")]
        private WaxStepCameraStopParams meltHeatingCameraStop = WaxStepCameras.DefaultMeltHeatingCloseupStop;
        [SerializeField, Tooltip("③注ぐ：作業マット真上寄りストップ（距離・高さ・見下ろし角）")]
        private WaxStepCameraStopParams pourCameraStop = WaxStepCameras.DefaultPourStop;
        [SerializeField, Tooltip("④押す：ヘッドとマットの正面寄りストップ（距離・高さ・見下ろし角）")]
        private WaxStepCameraStopParams pressCameraStop = WaxStepCameras.DefaultPressStop;
        [SerializeField, Tooltip("⑤冷やす：押す位置より少し引いたストップ（距離・高さ・見下ろし角）")]
        private WaxStepCameraStopParams coolCameraStop = WaxStepCameras.DefaultCoolStop;
        [SerializeField, Tooltip("⑥外す：マットの寄り・少し低い角度のストップ（距離・高さ・見下ろし角）")]
        private WaxStepCameraStopParams releaseCameraStop = WaxStepCameras.DefaultReleaseStop;
        [SerializeField, Tooltip("調合モード：スプーン／調合エリアの寄りストップ（距離・高さ・見下ろし角）")]
        private WaxStepCameraStopParams blendingCameraStop = WaxStepCameras.DefaultBlendingStop;
        private int pitBatchSeed = Environment.TickCount;
        private WaxEscapePit escapePit;
        private WaxEscapePit pouredPit;

        private WaxFluidSimulation fluid;
        private WaxFluidSurfaceRenderer surfaceRenderer;
        private WaxDensityFieldRenderer densityRenderer;
        private WaxLayoutSnapshot activeLayout = WaxLayoutSnapshot.Default;
        private WaxWorkbenchStage workbenchStage;
        private System.Threading.CancellationTokenSource roomKitCts;
        private WaxMeltingStage meltingStage;
        private bool showWorkbenchLabels = true;
        private readonly WaxWorkFlow workFlow = new();
        private readonly WaxStepCameraController stepCamera = new();
        private WaxWorkStep lastObservedWorkStep;
        private bool lastObservedHeatingCloseupCamera;
        private bool stepCameraInitialized;
        private WaxStepCameraStopId stopBeforeBlending = WaxStepCameraStopId.Home;
        private WaxPlayModeState playMode = new();
        private bool IsFirstPersonMode => playMode.IsFirstPerson;
        private float firstPersonYaw;
        private float firstPersonPitch;
        private bool firstPersonCursorLocked;
        private bool draggingFreeWalkLook;
        private WaxTargetPrompt firstPersonTargetPrompt;
        private WaxBeadMelting beadMelting;
        private bool[] trayLooseParticles;
        private WaxThinSheetStock thinSheetStock;
        private readonly WaxSpoonFilmStock spoonFilmStock = new();
        private WaxKindStock waxKindStock = new();
        private WaxSpoonFilm spoonFilm;
        private enum SpoonResidueDestination { None, Sheet, MixedStock, Discarded }
        private SpoonResidueDestination lastSpoonResidueDestination;
        private int? lastSpoonFilmResidueCount;
        private WaxSheetSize? lastSpoonFilmSize;
        private int lastSpoonNormalPouredCount;
        private bool inventoryOpen;
        private WaxSpoonFilm selectedInventoryFilm;
        private int? selectedInventoryThinSheetPalette;
        private int? selectedInventoryThinSheetSlot;
        private WaxKind? selectedInventoryWaxKind;
        private int spoonFilmSeed = Environment.TickCount;
        private int thinSheetSeed = Environment.TickCount;
        private WaxGlitterKind addedGlitterKind;
        private Func<int, int, int, bool> emitMeltedParticles;
        private bool meltingMode;
        private bool stirring;
        private float stirringSpeed = DefaultStirringSpeed;
        private bool manualStirring;
        private Vector2 manualStirTarget;
        private Vector3 manualStirVelocity;
        private bool selectingDropPosition;
        private Vector2? dropPointXZ;
        private int dropJitterSequence;
        private WaxFinishedPieceWorkspace finishedPieceWorkspace;
        private bool freehandPenDragging;
        private Vector2 freehandPenLastLocalXZ;
        private bool focusFinishedTray;
        private readonly Rect[] activeGuiPanelRects = new Rect[3];
        private int activeGuiPanelCount;
        private float spoonTiltDegrees;
        private int lastSpoonTiltFrame = -1;
        private float pourOffset;
        private float spoonOffsetZ;
        private int lastSpoonMoveFrame = -1;
        private readonly WaxSpoonStationMotion spoonStationMotion = new();
        private float pourScanElapsed;
        private Vector2 pourScanOffset;
        private float? spoonHeatingStoppedAt;
        private float? firstPourAt;
        private float? spoonTemperatureAtFirstPour;
        private Vector2 playerPosition = WaxPlayerMovement.DefaultPosition;
        private Vector2 firstPersonPosition = WaxEnvironmentLayout.FirstPersonSpawnXZ;
        private double gameClockRemainderSeconds;
        private decimal? lastSealMeltReturnGrams;
        private readonly WaxFluidFrameWindow frameWindow = new();
        private Material waxMaterial;
        private Material trayMaterial;
        private Material stampMaterial;
        private Material bubbleMaterial;
        private MaterialPropertyBlock bubbleProperties;
        private string bubbleDisplayError;
        // 06-2 の透視表示は内部の泡も描くため、確認するときだけオンにする。
        private bool showBubbles;
        private bool frozenBubblesOnly;
        private int selectedBubble = -1;
        private GraphicsBuffer sphereVertices;
        private GraphicsBuffer sphereIndices;
        private MaterialPropertyBlock particleProperties;
        private Camera demoCamera;
        private GameObject stamp;
        private (float height, float tilt, float offset)? displayedStampPose;
        private Transform grooveGuide;
        private int indexCount;
        private float accumulator;
        private float stampHeight = RaisedStampHeight;
        private float stampTiltDegrees;
        private float stampOffset;
        private float pressStartOffset;
        private int lastStampTiltFrame = -1;
        private int lastStampOffsetFrame = -1;
        private int pressSpeedIndex = DefaultPressSpeedIndex;
        private readonly int releaseSpeedIndex = DefaultPressSpeedIndex; // ヘッドを上げる速さは 22 mm/s に固定。
        private int grooveWidthIndex;
        private int gapIndex = DefaultGapIndex;
        private float simulatedTime;
        private bool pressed;
        private bool blockedBySolid;
        private bool headStopBreakdownLogged;
        private bool releasing;
        private bool patternFormingSummaryPending;
        private (float target, float reached)? patternFormingHeights;
        private float pressBeganAt = -1f;
        private float fullPressAt = -1f;
        private float pressInitialTemperature;
        private float pressWrinkleStrength;
        private string lastReleaseRecord;
        private float nextAirMeasurementTime;
        private string lastOpenAirRecord;
        private string lastClosedAirRecord;
        private Vector2 controlsScroll;
        private Vector2 measurementsScroll;
        private Vector2 closeControlsScroll;
        private bool paused;
        private bool showHead = true;
        private bool topView;
        private bool closeView;
        private bool lowAmount;
        private bool surfaceMode = true;
        private bool useDensityRaymarch = true;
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
                InitializeRuntime(new WaxProductSave(), initializeNewGame: true);
            }
            catch (Exception error)
            {
                startupError = "流体試作デモを開始できませんでした。\n詳細はコンソールを確認してください。";
                Debug.LogException(error, this);
                ReleaseResources();
            }
        }

        private bool ShouldStartInMeltingMode()
        {
#if !UNITY_EDITOR
            return true;
#else
            return !IsTrialScene || productState?.CastSession != null;
#endif
        }

        private void InitializeRuntime(WaxProductSave save, bool initializeNewGame = false)
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsInstancing)
            {
                throw new InvalidOperationException("This prototype requires compute shaders and GPU instancing.");
            }
            if (fluidShader == null || particleShader == null || litShader == null || !particleShader.isSupported)
            {
                throw new InvalidOperationException("The prototype scene needs its shaders.");
            }

            activeLayout = WaxLayoutMarkers.ResolveFromScene(transform);
            stepCameraInitialized = false;
            stepCamera.SetEnabled(false);
            fluid = new WaxFluidSimulation(particleResolution);
            fluid.ApplyLayout(activeLayout);
            beadMelting = new WaxBeadMelting(fluid.PortionsPerBead);
            waxKindStock = new WaxKindStock(portionsPerBead: fluid.PortionsPerBead);
            thinSheetStock = new WaxThinSheetStock(fluid.PortionsPerBead);
            LoadProductState(save);
            if (initializeNewGame && !IsTrialScene)
                productState.TryInitializeNewGame(productTransactions);
            fluid.Initialize(fluidShader);
            spoonStationMotion.ApplyLayout(activeLayout);
            if (ShouldStartInMeltingMode()) meltingMode = true;
            if (meltingMode) fluid.ResetMelting();
            ApplyProductStampHead();
            fluid.SetFurnace(SelectedFurnace);
            fluid.SetFluorineSpoon(FluorineSpoonSelected);
            fluid.SetSpoonWallAdhesionEnabled(spoonWallAdhesionEnabled);
            fluid.SetContainerWallEnabled(containerWallEnabled);
            fluid.SetPourScanEnabled(pourScanEnabled);
            fluid.SetColorExchange(0f, fluid.ColorStirringExchange);
            fluid.SetGlitterExchange(glitterDiffusion, glitterStirringExchange);
            CreateStage();
            SyncMouldCavityFromState();
            ApplyEquippedFurnace();
            ApplyEquippedStampVisuals();
            ApplyEquippedMatVisual();
            meltingStage = new WaxMeltingStage(transform, litShader, fluid);
            meltingStage.ApplySpoonModel(WaxSpoonModelCatalog.EquippedModel(productState));
            emitMeltedParticles = (bead, first, count) =>
                meltingStage.Emit(bead, first, count, beadMelting.Temperature, beadMelting);
            CreateParticleGeometry();
            CreateBubbleDisplay();
            surfaceRenderer = new WaxFluidSurfaceRenderer(demoCamera, fluid);
            densityRenderer = new WaxDensityFieldRenderer(demoCamera, fluid)
            {
                GlitterBrightness = glitterBrightness,
                GlitterTransmissionDepth = glitterTransmissionDepth,
                GlitterAuroraShift = glitterAuroraShift
            };
            EnsureFinishedPieceWorkspace();
            SyncFinishedPieceWorkspace();
            workFlow.Reset();
            UpdateWorkFlow();
            InitializeStartupPlayMode();
            InitializePlayCanvasUi();
        }

        private void Update()
        {
            if (fluid == null)
            {
                return;
            }

            EnsureAtelierRealPlayCursorVisible();
            FlushRimObservation();

            // Record completed frame intervals before applying this frame's inputs.
            CheckMeasurementConditions();
            frameWindow.Record(Time.realtimeSinceStartupAsDouble);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            UpdateDebugCheats();
#endif
            if (productState != null && productState.ClockRunning)
            {
                WaxGameClock.TryAdvanceRealTime(productState, ref gameClockRemainderSeconds, Time.unscaledDeltaTime);
            }
            if (IsEncyclopediaPreviewActive)
            {
                UpdateEncyclopediaPreview();
                return;
            }
            if (IsBlendingScreenOpen)
            {
                HandleKeyboard();
                HandlePointer();
                UpdateTrialPresentation();
                SyncPlayCanvasUi();
                if (!surfaceMode)
                {
                    DrawParticles();
                }
                DrawBubbles();
                return;
            }
            ApplyFurnaceSelection(); // Reflect Inspector edits before the next step or measurement dump.
            ApplyEquippedFurnace();
            ApplySpoonSelection();
            ProcessPlayCanvasHoldInputs();
            HandleKeyboard();
            HandlePointer();
            bool advanced = false;
            if (!paused)
            {
                if (spoonStationMotion.IsMoving)
                {
                    spoonStationMotion.Advance(Time.unscaledDeltaTime);
                    fluid.SetSpoonPose(spoonTiltDegrees, pourOffset, spoonOffsetZ, spoonStationMotion.Offset);
                }
                if (cutResult != null) ClearCutResult();
                accumulator = Mathf.Min(accumulator + Time.unscaledDeltaTime, MaxStepsPerFrame * WaxFluidSimulation.StepSeconds);
                while (!paused && accumulator >= WaxFluidSimulation.StepSeconds)
                {
                    bool hadFormedStamp = fluid.FormedStamp != null;
                    Advance();
                    advanced = true;
                    accumulator -= WaxFluidSimulation.StepSeconds;
                    // Render the endpoint volume before any subsequent step changes the shoulder.
                    if (!hadFormedStamp && fluid.FormedStamp != null && densityRenderer.Error == null)
                    {
                        surfaceMode = useDensityRaymarch = true;
                        break;
                    }
                }
                if (paused)
                {
                    accumulator = 0f;
                }
            }

            var pose = displayedStampPose;
            if (!advanced && !meltingMode && (pressed || stampHeight < RaisedStampHeight)
                && (!pose.HasValue || pose.Value.tilt != stampTiltDegrees || pose.Value.offset != stampOffset))
                RefreshStampPose();

            if (meltingMode)
            {
                fluid.UpdatePouredCount();
                RecordFirstPour();
            }
            fluid.UpdateColorTotals();
            if (rimLiftAt >= 0f && simulatedTime - rimLiftAt >= 2f)
                QueueRimObservation("冷却後", 16);
            fluid.UpdateThermalSummary(pressed && !meltingMode);
            if (meltingMode) UpdateMouldCastSync();
            UpdateWorkFlow();
            fluid.UpdateGroundedPoolGate(HasUnpressedPouredPoolState && (spoonFilmStock.Count > 0
                || (thinSheetKitUnlocked && thinSheetStock.Count > 0)));
            fluid.UpdateBubbleSummary();
            ObserveEscapePit();
            UpdateTrappedAirMeasurements();
            if (displayedStampPose != (stampHeight, stampTiltDegrees, stampOffset))
            {
                displayedStampPose = (stampHeight, stampTiltDegrees, stampOffset);
                Quaternion stampRotation = Quaternion.Euler(0f, 0f, stampTiltDegrees);
                // Rotate around the centre of the underside to match the shader's plane.
                Vector3 position = new Vector3(activeLayout.WorkMatCenter.x + stampOffset, stampHeight, activeLayout.WorkMatCenter.z)
                    + stampRotation * (Vector3.up * (StampThickness * 0.5f));
                stamp.transform.SetLocalPositionAndRotation(position, stampRotation);
            }
            UpdateTrialPresentation();
            SyncPlayCanvasUi();
            if (!surfaceMode)
            {
                DrawParticles();
            }
            DrawBubbles();
        }

        private void OnDestroy()
        {
            SetFirstPersonCursorLock(false);
            Destroy(panelSkin);
            Destroy(panelBackground);
            Destroy(buttonBackground);
            Destroy(hoverBackground);
            Destroy(pressedBackground);
            ReleaseResources();
        }

        private void OnDisable()
        {
            SetFirstPersonCursorLock(false);
            if (surfaceRenderer != null)
            {
                surfaceRenderer.Enabled = false;
            }
            if (densityRenderer != null) densityRenderer.Enabled = false;
            ResetMeasurements();
        }

        private float MinimumStampHeight(float tiltRadians)
        {
            // Keep the low edge's gap at the configured press limit, including the collision radius.
            float stampRadius = fluid != null ? fluid.ActiveStampOutline.MaxRadius : WaxFluidSimulation.StampRadius;
            return DoublePressActive ? secondPressHeight : EffectiveMinimumGap
                + Mathf.Abs(Mathf.Tan(tiltRadians)) * (stampRadius + fluid.CollisionRadius);
        }

        private void RefreshStampPose()
        {
            // No time advances while paused. Only lift out of a newly intersecting surface.
            float tilt = stampTiltDegrees * Mathf.Deg2Rad;
            float minimum = MinimumStampHeight(tilt);
            float limit = fluid.PreviewStampHeight(minimum, tilt, stampOffset);
            blockedBySolid = pressed && limit > minimum && limit >= stampHeight;
            stampHeight = Mathf.Max(stampHeight, limit);
        }

        internal static float PressApproachSpeed(float height, float minimumHeight, float approachSpeed)
            => height > minimumHeight + SlowApproachDistance ? approachSpeed : PressSpeeds[0];

        private void UpdatePourScanInStep()
        {
            if (fluid.PourScanEnabled && spoonTiltDegrees > 0f)
            {
                pourScanElapsed += WaxFluidSimulation.StepSeconds;
                Vector2 scan = WaxFluidSimulation.ComputePourScanOffset(spoonTiltDegrees, pourScanElapsed, fluid.PourScanEnabled);
                if (scan != pourScanOffset)
                {
                    pourScanOffset = scan;
                    fluid.SetSpoonPose(spoonTiltDegrees, pourOffset + scan.x, spoonOffsetZ + scan.y,
                        spoonStationMotion.Offset);
                }
            }
            else if (pourScanElapsed != 0f || pourScanOffset != Vector2.zero)
            {
                pourScanElapsed = 0f;
                pourScanOffset = Vector2.zero;
                fluid.SetSpoonPose(spoonTiltDegrees, pourOffset, spoonOffsetZ, spoonStationMotion.Offset);
            }
        }

        private bool MaterializeUnmeltedBeads()
        {
            if (beadMelting.RemainingPortions > fluid.Capacity - fluid.Count) return false;
            return beadMelting.ReleaseRemaining((bead, first, count) =>
            {
                int start = fluid.Count;
                if (!meltingStage.EmitSolidBead(bead, first, count, beadMelting)) return false;
                if (beadMelting.DemoBeadCount > 0 && bead >= beadMelting.DemoBeadCount)
                {
                    trayLooseParticles ??= new bool[fluid.Capacity];
                    Array.Fill(trayLooseParticles, true, start, count);
                }
                return true;
            });
        }

        private void Advance()
        {
            // Furnace heat is available only after the spoon reaches its station.
            if (!SpoonOverFurnace) StopSpoonHeating();
            SyncAutoHeating();
            beadMelting.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, emitMeltedParticles);
            if (meltingMode) meltingStage.StepBeadDrop(beadMelting, WaxFluidSimulation.StepSeconds);
            if (meltingMode && spoonTiltDegrees > 0f && beadMelting.RemainingPortions > 0)
                MaterializeUnmeltedBeads();
            if (meltingMode && beadMelting.Heating && spoonFilm != null) ClearSpoonFilm();
            fluid.SetSpoonTemperature(beadMelting.SpoonTemperature);
            if (meltingMode)
            {
                UpdatePourScanInStep();
                if (manualStirring && !spatulaPress.HasValue && !spoonStationMotion.IsMoving)
                {
                    meltingStage.StepManualStirrer(manualStirTarget, manualStirVelocity);
                }
                else
                {
                    meltingStage.StepStirrer(stirring && !spoonStationMotion.IsMoving, stirringSpeed);
                }
                fluid.Step(false, RaisedStampHeight, 0f);
                simulatedTime += WaxFluidSimulation.StepSeconds;
                return;
            }
            float stampTiltRadians = stampTiltDegrees * Mathf.Deg2Rad;
            float minimumStampHeight = MinimumStampHeight(stampTiltRadians);
            float destination = pressed ? minimumStampHeight : RaisedStampHeight;
            float speed = !pressed ? PressSpeeds[releaseSpeedIndex]
                : DoublePressActive ? DoublePressSpeed
                : PressApproachSpeed(stampHeight, minimumStampHeight, EffectivePressSpeed);
            float candidate = Mathf.MoveTowards(stampHeight, destination, speed * WaxFluidSimulation.StepSeconds);
            // A tilt change while pressed must not push the underside through the floor.
            candidate = Mathf.Max(candidate, minimumStampHeight);
            stampHeight = fluid.Step(pressed || candidate < RaisedStampHeight, candidate, stampTiltRadians, stampOffset, releasing,
                ResolvePostPressCoolingScaleForStep());
            if (pressed && patternFormingHeights is { } heights)
                patternFormingHeights = (minimumStampHeight, Mathf.Min(heights.reached, stampHeight));
            bool stopped = pressed && stampHeight > candidate;
            bool logStop = stopped && !blockedBySolid && frameWindow.Count > 0;
            if (logStop)
                Debug.Log($"[23 固化蝋でのヘッド停止] 高さ {stampHeight:F4}mm／停止前 {frameWindow.Count}フレーム "
                    + $"p95 {frameWindow.Summarize().p95:F3}ms", this);
            blockedBySolid = stopped;
            if (logStop && !headStopBreakdownLogged)
            {
                headStopBreakdownLogged = true;
                WaxFluidSimulation.HeadStopBreakdown breakdown = fluid.CaptureHeadStopBreakdown(
                    candidate, stampHeight, minimumStampHeight, stampTiltRadians, stampOffset, blockedBySolid);
                Debug.Log(breakdown.FormatLine(), this);
            }
            densityRenderer.ThinSheet?.AdvanceHeating(fluid);
            densityRenderer.SpoonFilmSheet?.AdvanceHeating(fluid);
            simulatedTime += WaxFluidSimulation.StepSeconds;
            if (releasing && stampHeight >= RaisedStampHeight)
            {
                releasing = false;
                rimLiftAt = simulatedTime;
                QueueRimObservation("引き上げ完了後", 8);
                if (patternFormingSummaryPending) LogPatternFormingSummary();
                if (DoublePressActive)
                {
                    paused = true;
                    showHead = fluid.MountedPartCount > 0;
                }
            }
            if (!pressed || blockedBySolid || stampHeight > minimumStampHeight) return;
            if (fullPressAt < 0f)
            {
                fullPressAt = simulatedTime;
                if (!DoublePressActive && cutResult == null)
                {
                    bool hadStamp = fluid.FormedStamp != null;
                    fluid.EvaluateProductForming(minimumStampHeight);
                    if (!hadStamp && fluid.FormedStamp != null)
                        finishTransactionId = productState.NextTransactionId;
                }
                QueueRimObservation("押し切り直後", 1);
            }
            if (captureAtFullPress)
            {
                // Record the full-press endpoint before the next simulation step.
                DumpMeasurement("press-complete; preceding running frames");
                RecordTrappedAirTrial();
                captureAtFullPress = false;
                ResetMeasurements();
            }
        }

        private void LogPatternFormingSummary()
        {
            patternFormingSummaryPending = false;
            if (fluid.PatternFormingOutcome == WaxPatternFormingOutcome.None)
                fluid.RecordSkippedPatternForming(DoublePressActive || cutResult != null);

            var result = fluid.PatternFormingResult;
            var heights = patternFormingHeights.Value;
            string summary = fluid.PatternFormingOutcome switch
            {
                WaxPatternFormingOutcome.Formed => $"成形=済み {result}",
                WaxPatternFormingOutcome.InsufficientWax => $"成形=なし 理由=蝋量不足 {result}",
                WaxPatternFormingOutcome.PressNotCompleted => FormattableString.Invariant(
                    $"成形=未実行 理由=押し切り未到達 目標高さ={heights.target:F2}mm 到達高さ={heights.reached:F2}mm"),
                WaxPatternFormingOutcome.Invalidated => $"成形=失効 理由={fluid.FormingInvalidator}"
                    + (result.HasValue ? $" {result}" : ""),
                _ => "成形=対象外"
            };
            Debug.Log($"[製品柄の成形結果] {summary}", this);
        }
    }
}
