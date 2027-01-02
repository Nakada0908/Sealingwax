using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal sealed class WaxShopController : MonoBehaviour
    {
        private readonly struct DisplayedToolRow
        {
            internal readonly WaxModelEntry Tool;
            internal readonly string StockLabel;
            internal readonly string CartLabel;

            internal DisplayedToolRow(WaxModelEntry tool, string stockLabel, string cartLabel)
            {
                Tool = tool;
                StockLabel = stockLabel;
                CartLabel = cartLabel;
            }
        }

        private readonly struct DisplayedColourRow
        {
            internal readonly WaxShopCatalog.Sku Sku;
            internal readonly string StockLabel;
            internal readonly Transform DisplayObject;

            internal DisplayedColourRow(WaxShopCatalog.Sku sku, string stockLabel, Transform displayObject)
            {
                Sku = sku;
                StockLabel = stockLabel;
                DisplayObject = displayObject;
            }
        }

        private readonly struct DisplayedOfferRow
        {
            internal readonly WaxRandomShopOffer Offer;
            internal readonly string StockLabel;
            internal readonly string CartLabel;

            internal DisplayedOfferRow(WaxRandomShopOffer offer, string stockLabel, string cartLabel)
            {
                Offer = offer;
                StockLabel = stockLabel;
                CartLabel = cartLabel;
            }
        }

        private readonly struct CartToolRow
        {
            internal readonly int Number;
            internal readonly string Label;

            internal CartToolRow(int number, string label)
            {
                Number = number;
                Label = label;
            }
        }

        private readonly struct CartColourRow
        {
            internal readonly string ColourId;
            internal readonly string Label;

            internal CartColourRow(string colourId, string label)
            {
                ColourId = colourId;
                Label = label;
            }
        }

        private readonly struct CartOfferRow
        {
            internal readonly int SlotIndex;
            internal readonly string Label;

            internal CartOfferRow(int slotIndex, string label)
            {
                SlotIndex = slotIndex;
                Label = label;
            }
        }

        private readonly struct ForgeHeadRow
        {
            internal readonly WaxHeadDefinition Head;
            internal readonly string Label;
            internal readonly string SelectedLabel;

            internal ForgeHeadRow(WaxHeadDefinition head, string label, string selectedLabel)
            {
                Head = head;
                Label = label;
                SelectedLabel = selectedLabel;
            }
        }

        private readonly struct BuybackPieceRow
        {
            internal readonly long PieceId;
            internal readonly string Label;
            internal readonly string SelectedLabel;

            internal BuybackPieceRow(long pieceId, string label, string selectedLabel)
            {
                PieceId = pieceId;
                Label = label;
                SelectedLabel = selectedLabel;
            }
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly GUILayoutOption[] InspectionAddButtonOptions = { GUILayout.Width(160f), GUILayout.Height(32f) };
        private static readonly GUILayoutOption[] InspectionExitButtonOptions = { GUILayout.Width(140f), GUILayout.Height(32f) };
        private static readonly string WaxOrderHeaderLabel =
            $"ワックス注文（即日納品・八角形 1粒{WaxBeadMelting.GramsPerBead:0.0}g）";
        private static readonly (string normal, string selected)[] WaxOrderKindLabels = BuildWaxOrderKindLabels();
        private static (string normal, string selected, string locked)[] waxOrderColourLabels;
        private static (string normal, string selected, string locked)[] WaxOrderColourLabels =>
            waxOrderColourLabels ??= BuildWaxOrderColourLabels();

        private const int OrderColourGridColumns = 5;
        private const int MinOrderPieces = 1;
        private const int MaxOrderPieces = 100;
        private const int DefaultOrderPieces = 5;
        private static readonly GUILayoutOption[] OrderStepButtonOptions = { GUILayout.Width(48f) };

        private static readonly GUILayoutOption[] StockButtonOptions = { GUILayout.Width(110f) };
        private static readonly GUILayoutOption[] CartRemoveButtonOptions = { GUILayout.Width(48f) };
        private static string[] colourStockLabels;
        private static string[] ColourStockLabels => colourStockLabels ??= BuildColourStockLabels();

        internal const float DefaultWalkSpeedMmPerSecond = 2400f;
        internal const float DefaultDashSpeedMmPerSecond = 4800f;
        internal const float DefaultInspectRayMaxDistanceMm = 3000f;
        internal const float DefaultInspectTransitionSeconds = 0.8f;
        internal const float DefaultInspectModelSizeMm = 320f;
        internal const float DefaultFurnaceDisplayYawOffsetDegrees = 30f;
        internal const float DefaultSpoonDisplayYawOffsetDegrees = 0f;
        internal const float DefaultSpatulaDisplayYawOffsetDegrees = 0f;
        internal const float DefaultHandleDisplayYawOffsetDegrees = 0f;
        internal const float DefaultMatDisplayYawOffsetDegrees = 0f;
        internal static readonly Quaternion SpoonDisplayBaseRotation = Quaternion.Euler(0f, 90f, 0f);

        [SerializeField, Tooltip("歩行速度（mm/秒）")]
        private float walkSpeedMmPerSecond = DefaultWalkSpeedMmPerSecond;

        [SerializeField, Tooltip("Shiftダッシュ時の移動速度（mm/秒）")]
        private float dashSpeedMmPerSecond = DefaultDashSpeedMmPerSecond;

        [SerializeField, Tooltip("商品を指し示すレイの最大距離（mm）")]
        private float inspectRayMaxDistanceMm = DefaultInspectRayMaxDistanceMm;

        [SerializeField, Tooltip("検査ビューへのカメラ移動時間（秒）")]
        private float inspectTransitionSeconds = DefaultInspectTransitionSeconds;

        [SerializeField, Tooltip("検査ステージ上の商品モデル表示サイズ（mm）")]
        private float inspectModelSizeMm = DefaultInspectModelSizeMm;

        [SerializeField, Tooltip("炉の陳列ヨー角オフセット（度）")]
        private float furnaceDisplayYawOffsetDegrees = DefaultFurnaceDisplayYawOffsetDegrees;

        [SerializeField, Tooltip("スプーンの陳列ヨー角オフセット（度）")]
        private float spoonDisplayYawOffsetDegrees = DefaultSpoonDisplayYawOffsetDegrees;

        [SerializeField, Tooltip("ヘラの陳列ヨー角オフセット（度）")]
        private float spatulaDisplayYawOffsetDegrees = DefaultSpatulaDisplayYawOffsetDegrees;

        [SerializeField, Tooltip("ハンドルの陳列ヨー角オフセット（度）")]
        private float handleDisplayYawOffsetDegrees = DefaultHandleDisplayYawOffsetDegrees;

        [SerializeField, Tooltip("マットの陳列ヨー角オフセット（度）")]
        private float matDisplayYawOffsetDegrees = DefaultMatDisplayYawOffsetDegrees;

        private Transform view;
        private Camera viewCamera;
        private Transform inspectionStageRoot;
        private Transform inspectionPreviewPivot;
        private float yaw;
        private float pitch;
        private readonly WaxShopCart cart = new();
        private readonly WaxShopInspectionController inspection = new();
        private WaxShopInspectTarget hoveredTarget;
        private Transform lastHoveredHitTransform;
        private int lastHoveredHitGeneration = -1;
        private readonly List<DisplayedToolRow> displayedTools = new();
        private readonly List<WaxModelEntry> displayedToolEntries = new();
        private readonly List<DisplayedColourRow> displayedColours = new();
        private readonly List<WaxShopCatalog.Sku> displayedColourSkus = new();
        private readonly List<string> displayedColourIds = new();
        private readonly List<DisplayedOfferRow> displayedOffers = new();
        private readonly List<WaxRandomShopOffer> displayedOfferEntries = new();
        internal IReadOnlyList<string> DisplayedColourIds => displayedColourIds;
        internal WaxShopInspectionPhase InspectionPhase => inspection.Phase;
        internal bool IsInspecting => inspection.IsInspecting;
        internal WaxShopInspectTarget ActiveInspectTarget => inspection.Target;
        internal Transform InspectionPreviewPivot => inspectionPreviewPivot;
        internal WaxShopCart Cart => cart;
        internal bool CartOpen { get => cartOpen; set => cartOpen = value; }
        internal bool ForgeOpen { get => forgeOpen; set => forgeOpen = value; }
        internal bool BuybackOpen => buybackOpen;
        internal bool WaxOrderOpen => waxOrderOpen;
        private bool AnyPanelOpen => cartOpen || forgeOpen || buybackOpen || waxOrderOpen;
        private readonly Dictionary<int, string> displayedToolCartLabels = new();
        private readonly Dictionary<int, string> displayedOfferCartLabels = new();
        private readonly List<CartToolRow> cartToolRows = new();
        private readonly List<CartColourRow> cartColourRows = new();
        private readonly List<CartOfferRow> cartOfferRows = new();
        private readonly List<ForgeHeadRow> forgeHeadRows = new();
        private readonly List<BuybackPieceRow> buybackPieceRows = new();
        private WaxProductSave save;
        private WaxProductState state;
        private WaxProductTransactions transactions;
        private bool cartOpen;
        private bool forgeOpen;
        private bool buybackOpen;
        private bool waxOrderOpen;
        private bool draggingInspectionModel;
        private Rect lastHeaderRect;
        private Rect lastInspectionPanelRect;
        private Texture2D reticleTexture;
        private GUIStyle centeredLabelStyle;
        private GUIStyle hintBoxStyle;
        private readonly GUIContent reticleHintContent = new();
        private string cachedReticleName;
        private string cachedReticlePriceLabel;
        private string cachedInspectionTitleName;
        private string cachedInspectionTitlePriceLabel;
        private string cachedInspectionTitle;
        private long cachedBuybackPriceYen = -1;
        private string cachedBuybackHeaderLabel;
        private string cachedBuybackSellButtonLabel;
        private int cachedOrderPieces = -1;
        private string cachedOrderPiecesLabel;
        private long cachedOrderTotalYen = -1;
        private string cachedOrderTotalLabel;
        private readonly GUIContent counterHintContent = new();
        private GUIContent persistentHintContent;
        private WaxHeadDefinition selectedHead;
        private long selectedBuybackPieceId = -1;
        private bool buybackDirty = true;
        private int cachedBuybackPieceCount = -1;
        private string buybackStatusMessage;
        private string selectedOrderColourId;
        private WaxKind selectedOrderKind = WaxKind.Tenacious;
        private int orderPieces = DefaultOrderPieces;
        private string waxOrderStatusMessage;
        private Vector2 stockScroll;
        private Vector2 cartScroll;
        private Vector2 forgeScroll;
        private Vector2 buybackScroll;
        private Vector2 waxOrderScroll;
        private float cachedStockColumnWidth = -1f;
        private GUILayoutOption[] stockColumnOptions;
        private long cachedMoneyYen;
        private string cachedMoneyLabel;
        private long cachedHeaderCartTotalYen;
        private string cachedHeaderCartLabel;
        private int cachedCartVersion = -1;
        private long cachedCartTotalYen;
        private string cachedCartTotalLabel;
        private bool cachedCartIsEmpty = true;
        private bool forgeHeadsDirty = true;
        private int cachedOwnedHeadCount = -1;
        private CancellationTokenSource lifecycleCts;
        private int populateGeneration;
        private int inspectionRequestId;

        private static string[] BuildColourStockLabels()
        {
            var colours = WaxShopCatalog.Colours;
            var labels = new string[colours.Count];
            for (int i = 0; i < colours.Count; i++)
            {
                var sku = colours[i];
                labels[i] = $"{WaxParticleColor.Palette[sku.PaletteIndex].Name}　{sku.YenPerPiece:N0}円／粒";
            }
            return labels;
        }

        private static (string normal, string selected, string locked)[] BuildWaxOrderColourLabels()
        {
            var colours = WaxShopCatalog.Colours;
            var labels = new (string normal, string selected, string locked)[colours.Count];
            for (int i = 0; i < colours.Count; i++)
            {
                var sku = colours[i];
                string name = WaxParticleColor.Palette[sku.PaletteIndex].Name;
                labels[i] = (
                    $"{name} {sku.YenPerPiece:N0}円",
                    $"● {name} {sku.YenPerPiece:N0}円",
                    $"{name}（未解放）");
            }
            return labels;
        }

        private static (string normal, string selected)[] BuildWaxOrderKindLabels()
        {
            var kinds = WaxShopPurchase.OrderableKinds;
            var labels = new (string normal, string selected)[kinds.Length];
            for (int i = 0; i < kinds.Length; i++)
            {
                string label = WaxOrderKindLabel(kinds[i]);
                labels[i] = (label, "● " + label);
            }
            return labels;
        }

        private void Start()
        {
            lifecycleCts = new CancellationTokenSource();
            EnsureViewReference();
            yaw = view != null ? view.localEulerAngles.y : 0f;
            pitch = view != null ? Mathf.DeltaAngle(0f, view.localEulerAngles.x) : 0f;
            save = new WaxProductSave();
            state = save.Load();
            transactions = new WaxProductTransactions(state, save);
            _ = PopulateAsync(state, lifecycleCts.Token);
        }

        private void OnDestroy()
        {
            populateGeneration++;
            inspectionRequestId++;
            lastHoveredHitTransform = null;
            lastHoveredHitGeneration = -1;
            lifecycleCts?.Cancel();
            lifecycleCts?.Dispose();
            lifecycleCts = null;
            DestroyInspectionPreview();
            if (reticleTexture != null)
            {
                WaxShopInspection.DestroyObject(reticleTexture);
                reticleTexture = null;
            }
        }

        private void EnsureViewReference()
        {
            if (view == null) view = transform.Find(CameraName);
            if (viewCamera == null && view != null) viewCamera = view.GetComponent<Camera>();
            if (inspectionStageRoot == null) inspectionStageRoot = transform.Find(InspectionStageName);
        }

        private void Update()
        {
            if (inspection.IsActive)
            {
                StepInspection(Time.deltaTime);
                var keys = Keyboard.current;
                if (inspection.IsInspecting)
                {
                    if (keys != null && keys.escapeKey.wasPressedThisFrame)
                    {
                        ExitInspection();
                        return;
                    }
                    UpdateInspectionDrag();
                }
                else if (inspection.Phase == WaxShopInspectionPhase.Entering
                    && keys != null && keys.escapeKey.wasPressedThisFrame)
                {
                    ExitInspection();
                }
                return;
            }

            UpdateLook();
            UpdateMovement();
            UpdateTargeting();
        }

        private void UpdateInspectionDrag()
        {
            var mouse = Mouse.current;
            if (mouse == null)
            {
                draggingInspectionModel = false;
                return;
            }

            if (mouse.leftButton.wasPressedThisFrame)
                draggingInspectionModel = !IsPointerOverRect(lastInspectionPanelRect);
            if (draggingInspectionModel && mouse.leftButton.isPressed)
                DragInspectModel(mouse.delta.ReadValue());
            if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed)
                draggingInspectionModel = false;
        }

        private void UpdateTargeting()
        {
            EnsureViewReference();
            if (view == null || AnyPanelOpen)
            {
                hoveredTarget = default;
                lastHoveredHitTransform = null;
                lastHoveredHitGeneration = -1;
                return;
            }

            Ray ray = viewCamera != null
                ? viewCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f))
                : new Ray(view.position, view.forward);
            if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Max(0f, inspectRayMaxDistanceMm)))
            {
                Transform hitTransform = hit.transform;
                if (hitTransform != lastHoveredHitTransform || lastHoveredHitGeneration != populateGeneration)
                {
                    lastHoveredHitTransform = hitTransform;
                    lastHoveredHitGeneration = populateGeneration;
                    TryResolveHit(hitTransform, out hoveredTarget);
                }
            }
            else
            {
                hoveredTarget = default;
                lastHoveredHitTransform = null;
                lastHoveredHitGeneration = -1;
            }

            var mouse = Mouse.current;
            if (hoveredTarget.IsValid && mouse != null && mouse.leftButton.wasPressedThisFrame
                && !IsPointerOverRect(lastHeaderRect))
            {
                CancellationToken token = lifecycleCts != null ? lifecycleCts.Token : default;
                _ = EnterInspectionAsync(hoveredTarget, token);
            }
        }

        private static bool IsPointerOverRect(Rect guiRect)
        {
            var mouse = Mouse.current;
            if (mouse == null || guiRect.width <= 0f || guiRect.height <= 0f) return false;
            Vector2 screenPos = mouse.position.ReadValue();
            Vector2 guiPos = new(screenPos.x, Screen.height - screenPos.y);
            return guiRect.Contains(guiPos);
        }

        internal WaxShopCameraPose GetCameraPose()
        {
            EnsureViewReference();
            return new WaxShopCameraPose(view != null ? view.localPosition : Vector3.zero, yaw, pitch);
        }

        internal void SetCameraPoseForTest(Vector3 localPosition, float yawDegrees, float pitchDegrees)
        {
            EnsureViewReference();
            yaw = yawDegrees;
            pitch = pitchDegrees;
            if (view != null)
            {
                view.localPosition = localPosition;
                view.localRotation = Quaternion.Euler(pitch, yaw, 0f);
            }
            SyncCounterPanelsToPosition();
        }

        internal bool IsNearBuybackCounter()
        {
            EnsureViewReference();
            return view != null && IsNearCounter(view.localPosition, BuybackCounterIndex);
        }

        internal bool IsNearWaxOrderCounter()
        {
            EnsureViewReference();
            return view != null && IsNearCounter(view.localPosition, WaxOrderCounterIndex);
        }

        internal bool TryOpenBuybackPanel()
        {
            if (inspection.IsActive || !IsNearBuybackCounter())
            {
                buybackOpen = false;
                return false;
            }
            cartOpen = false;
            forgeOpen = false;
            waxOrderOpen = false;
            buybackOpen = true;
            buybackDirty = true;
            buybackStatusMessage = null;
            return true;
        }

        internal void CloseBuybackPanel()
        {
            buybackOpen = false;
            buybackStatusMessage = null;
        }

        internal bool TryOpenWaxOrderPanel()
        {
            if (inspection.IsActive || !IsNearWaxOrderCounter())
            {
                waxOrderOpen = false;
                return false;
            }
            cartOpen = false;
            forgeOpen = false;
            buybackOpen = false;
            waxOrderOpen = true;
            waxOrderStatusMessage = null;
            EnsureWaxOrderSelection();
            return true;
        }

        internal void CloseWaxOrderPanel()
        {
            waxOrderOpen = false;
            waxOrderStatusMessage = null;
        }

        internal void SyncCounterPanelsToPosition()
        {
            EnsureViewReference();
            if (view == null) return;
            Vector3 position = view.localPosition;
            if (!IsNearCounter(position, ForgeCounterIndex)) forgeOpen = false;
            if (!IsNearCounter(position, BuybackCounterIndex)) buybackOpen = false;
            if (!IsNearCounter(position, WaxOrderCounterIndex)) waxOrderOpen = false;
        }

        internal bool TryResolveHit(Transform hitTransform, out WaxShopInspectTarget target)
            => WaxShopInspection.TryResolveTarget(
                hitTransform,
                transform,
                displayedToolEntries,
                displayedColourSkus,
                displayedOfferEntries,
                out target);

        internal async Task EnterInspectionAsync(
            WaxShopInspectTarget target,
            CancellationToken cancellationToken = default)
        {
            if (!target.IsValid) return;
            EnsureViewReference();
            cartOpen = false;
            forgeOpen = false;
            buybackOpen = false;
            waxOrderOpen = false;
            hoveredTarget = default;
            lastHoveredHitTransform = null;
            lastHoveredHitGeneration = -1;
            draggingInspectionModel = false;

            DestroyInspectionPreview();
            int requestId = ++inspectionRequestId;
            var waxShelf = transform.Find(WaxShelfName);

            Vector3 stageOrigin = inspectionStageRoot != null
                ? inspectionStageRoot.localPosition
                : InspectionStageOrigin;
            WaxShopCameraPose currentPose = GetCameraPose();
            WaxShopCameraPose stagePose = WaxShopInspection.ComputeStageCameraPose(stageOrigin, inspectModelSizeMm);
            inspection.BeginEnter(target, currentPose, stagePose, inspectTransitionSeconds);
            ApplyCameraPose(inspection.CurrentPose);

            using CancellationTokenSource linkedCts = lifecycleCts != null
                ? CancellationTokenSource.CreateLinkedTokenSource(lifecycleCts.Token, cancellationToken)
                : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            CancellationToken token = linkedCts.Token;

            Transform pivot = await WaxShopInspection.SpawnPreviewCloneAsync(
                inspectionStageRoot,
                waxShelf,
                target,
                inspectModelSizeMm,
                token);
            if (this == null || requestId != inspectionRequestId || !inspection.IsActive
                || inspection.Phase == WaxShopInspectionPhase.Exiting)
            {
                if (pivot != null) WaxShopInspection.DestroyObject(pivot.gameObject);
                return;
            }

            inspectionPreviewPivot = pivot;
            if (inspectionPreviewPivot != null)
                inspectionPreviewPivot.localRotation = inspection.ModelRotation;
        }

        internal void DragInspectModel(Vector2 mouseDelta)
        {
            inspection.ApplyDrag(mouseDelta);
            if (inspectionPreviewPivot != null)
                inspectionPreviewPivot.localRotation = inspection.ModelRotation;
        }

        internal bool ConfirmInspectionAddToCart(WaxProductState overrideState = null)
        {
            var targetState = overrideState ?? state;
            bool added = WaxShopInspection.TryAddToCart(inspection.Target, targetState, cart);
            ExitInspection();
            return added;
        }

        internal void ExitInspection()
        {
            inspectionRequestId++;
            draggingInspectionModel = false;
            if (!inspection.IsActive) return;

            inspection.BeginExit(inspectTransitionSeconds);
            ApplyCameraPose(inspection.CurrentPose);
            if (!inspection.IsActive)
            {
                RestoreSavedCameraAngles();
                DestroyInspectionPreview();
            }
        }

        internal void StepInspection(float deltaSeconds)
        {
            bool completedExit = inspection.Advance(deltaSeconds);
            ApplyCameraPose(inspection.CurrentPose);
            if (completedExit)
            {
                RestoreSavedCameraAngles();
                DestroyInspectionPreview();
            }
        }

        private void ApplyCameraPose(WaxShopCameraPose pose)
        {
            EnsureViewReference();
            if (view == null) return;
            view.localPosition = pose.Position;
            view.localRotation = pose.Rotation;
        }

        private void RestoreSavedCameraAngles()
        {
            yaw = inspection.SavedPose.YawDegrees;
            pitch = inspection.SavedPose.PitchDegrees;
            ApplyCameraPose(inspection.SavedPose);
        }

        private void DestroyInspectionPreview()
        {
            inspectionRequestId++;
            if (inspectionPreviewPivot != null)
            {
                WaxShopInspection.DestroyObject(inspectionPreviewPivot.gameObject);
                inspectionPreviewPivot = null;
            }
            EnsureViewReference();
            if (inspectionStageRoot != null)
            {
                for (int i = inspectionStageRoot.childCount - 1; i >= 0; i--)
                {
                    var child = inspectionStageRoot.GetChild(i);
                    if (child.name == InspectionPivotName)
                        WaxShopInspection.DestroyObject(child.gameObject);
                }
            }
        }

        private void UpdateLook()
        {
            var mouse = Mouse.current;
            if (mouse == null || AnyPanelOpen) return;

            Vector2 delta = mouse.delta.ReadValue() * WaxFirstPersonInteractions.MouseSensitivityDegreesPerPixel;
            yaw += delta.x;
            pitch = Mathf.Clamp(pitch - delta.y, WaxFirstPersonInteractions.MinPitchDegrees,
                WaxFirstPersonInteractions.MaxPitchDegrees);
            view.localRotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        private void UpdateMovement()
        {
            var keys = Keyboard.current;
            if (keys == null) return;

            bool dashing = keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed;
            float speed = dashing ? dashSpeedMmPerSecond : walkSpeedMmPerSecond;
            Vector3 input = new(keys.dKey.ReadValue() - keys.aKey.ReadValue(), 0f,
                keys.wKey.ReadValue() - keys.sKey.ReadValue());
            Vector3 step = Quaternion.Euler(0f, yaw, 0f) * input.normalized
                * (speed * Time.deltaTime);
            Vector3 next = view.localPosition + step;
            float margin = WaxEnvironmentLayout.PlayerWallMarginMm;
            next.x = Mathf.Clamp(next.x, -RoomWidth / 2 + margin, RoomWidth / 2 - margin);
            next.z = Mathf.Clamp(next.z, -RoomDepth / 2 + margin, RoomDepth / 2 - margin);
            view.localPosition = next;
            SyncCounterPanelsToPosition();
        }

        internal static IEnumerable<WaxModelEntry> ToolsForShelf(WaxProductState state, int index,
            IReadOnlyList<WaxModelEntry> pool)
            => ToolsForShelf(state, index, pool, CollectOwnedToolIds(state));

        private static List<string> CollectOwnedToolIds(WaxProductState state)
        {
            const string modelPrefix = "pkg60-";
            var owned = new List<string>();
            var furnaces = WaxFurnaceCatalog.All;
            for (int i = 0; i < furnaces.Count; i++)
            {
                var furnace = furnaces[i];
                if (!WaxFurnaceCatalog.IsOwned(state, furnace.FurnaceId)) continue;
                string key = furnace.ModelKey;
                if (key.StartsWith(modelPrefix, StringComparison.Ordinal))
                    owned.Add(key.Substring(modelPrefix.Length));
            }
            owned.Add(state.EquippedSpoonId);
            owned.Add(state.EquippedHandleId);
            owned.Add(state.EquippedMatId);
            foreach (int number in state.OwnedToolNumbers)
                owned.Add(number.ToString("D3"));
            return owned;
        }

        private static IEnumerable<WaxModelEntry> ToolsForShelf(WaxProductState state, int index,
            IReadOnlyList<WaxModelEntry> pool, List<string> owned)
        {
            var candidates = new List<string>();
            for (int i = 0; i < pool.Count; i++)
            {
                var entry = pool[i];
                if (BelongsOnShelf(index, entry.Category)) candidates.Add(entry.Number.ToString("D3"));
            }
            var selected = WaxDailyRandomLineup.GetOrCreate(state, "shop-tool-" + index, candidates, owned, ToolsPerShelf);
            var result = new WaxModelEntry[selected.Count];
            for (int i = 0; i < selected.Count; i++)
                result[i] = WaxModelCatalog.Find(int.Parse(selected[i]));
            return result;
        }

        internal async Task PopulateAsync(WaxProductState state, CancellationToken cancellationToken = default)
        {
            int generation = ++populateGeneration;
            hoveredTarget = default;
            lastHoveredHitTransform = null;
            lastHoveredHitGeneration = -1;
            displayedTools.Clear();
            displayedToolEntries.Clear();
            displayedColours.Clear();
            displayedColourSkus.Clear();
            displayedColourIds.Clear();
            displayedOffers.Clear();
            displayedOfferEntries.Clear();
            displayedToolCartLabels.Clear();
            displayedOfferCartLabels.Clear();

            var pendingTools = new List<(Transform shelf, WaxModelEntry tool, WaxLayoutMarkerBox slot)>();
            var pool = WaxModelCatalog.DisplayPool;
            var owned = CollectOwnedToolIds(state);
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                var shelf = transform.Find(ToolShelves[i]);
                int slot = 0;
                foreach (var tool in ToolsForShelf(state, i, pool, owned))
                {
                    string stockLabel = $"{tool.Number:D3} {tool.Name}　{WaxBalanceConfig.ToolPriceYen(tool.Category):N0}円";
                    string cartLabel = $"{tool.Number:D3} {tool.Name} × 1";
                    displayedTools.Add(new DisplayedToolRow(tool, stockLabel, cartLabel));
                    displayedToolEntries.Add(tool);
                    displayedToolCartLabels[tool.Number] = cartLabel;
                    pendingTools.Add((shelf, tool, ToolSlot(slot++)));
                }
            }

            var waxShelf = transform.Find(WaxShelfName);
            var colours = WaxShopCatalog.Colours;
            for (int i = 0; i < colours.Count; i++)
            {
                var sku = colours[i];
                var display = waxShelf != null ? waxShelf.Find(sku.ColourId) : null;
                if (display == null) continue;
                EnsureWaxBagCollider(display.gameObject);
                displayedColours.Add(new DisplayedColourRow(sku, ColourStockLabels[i], display));
                displayedColourSkus.Add(sku);
                displayedColourIds.Add(sku.ColourId);
            }

            var properties = new MaterialPropertyBlock();
            var table = transform.Find(TableName);
            var tableMaterial = table.GetComponentInChildren<Renderer>().sharedMaterial;
            var offers = WaxRandomShop.OffersFor(state);
            for (int i = 0; i < offers.Count; i++)
            {
                var offer = offers[i];
                if (offer.SlotIndex >= TableSlots) break;
                var sku = WaxShopCatalog.Find(offer.ColourId);
                string cartLabel = FormatOfferLabel(sku, offer);
                string stockLabel = $"{cartLabel}　{offer.PriceYen:N0}円";
                displayedOffers.Add(new DisplayedOfferRow(offer, stockLabel, cartLabel));
                displayedOfferEntries.Add(offer);
                displayedOfferCartLabels[offer.SlotIndex] = cartLabel;
                PlaceWax(table, tableMaterial, properties, sku, TableSlot(offer.SlotIndex));
            }

            // 全陳列モデルの読み込みを先行起動してキャッシュを温め、配置はひな壇順・スロット順を厳守する。
            var preloadTasks = new Task[pendingTools.Count];
            for (int i = 0; i < pendingTools.Count; i++)
                preloadTasks[i] = WaxModelCatalog.LoadModelAsync(pendingTools[i].tool.Number, cancellationToken);

            for (int i = 0; i < pendingTools.Count; i++)
            {
                if (this == null || generation != populateGeneration || cancellationToken.IsCancellationRequested)
                    return;
                var entry = pendingTools[i];
                await PlaceToolAsync(entry.shelf, entry.tool, entry.slot, cancellationToken);
            }

            if (!cancellationToken.IsCancellationRequested && preloadTasks.Length > 0)
                await Task.WhenAll(preloadTasks);
        }

        private void OnGUI()
        {
            if (state == null) return;
            if (inspection.IsActive)
            {
                if (inspection.IsInspecting) DrawInspectionPanel();
                return;
            }

            bool nearCheckout = IsNearCounter(view.localPosition, CheckoutCounterIndex);
            bool nearBuyback = IsNearCounter(view.localPosition, BuybackCounterIndex);
            bool nearWaxOrder = IsNearCounter(view.localPosition, WaxOrderCounterIndex);
            bool nearForge = IsNearCounter(view.localPosition, ForgeCounterIndex);
            if (!nearBuyback) buybackOpen = false;
            if (!nearWaxOrder) waxOrderOpen = false;
            if (!nearForge) forgeOpen = false;
            bool showCart = cartOpen;
            bool showBuyback = buybackOpen && nearBuyback;
            bool showWaxOrder = waxOrderOpen && nearWaxOrder;
            bool showForge = forgeOpen && nearForge;
            float width = Mathf.Min(760f, Screen.width - 24f);
            GUILayout.BeginArea(new Rect(12f, 12f, width, Screen.height - 24f));
            DrawHeader(nearBuyback, nearWaxOrder, nearForge, showCart, showBuyback, showWaxOrder, showForge);
            if (Event.current.type == EventType.Repaint)
            {
                Rect headerLocal = GUILayoutUtility.GetLastRect();
                lastHeaderRect = new Rect(12f + headerLocal.x, 12f + headerLocal.y, headerLocal.width, headerLocal.height);
            }
            if (showCart) DrawCart(nearCheckout);
            else if (showBuyback) DrawBuyback();
            else if (showWaxOrder) DrawWaxOrder();
            else if (showForge) DrawForge();
            GUILayout.EndArea();

            if (!showCart && !showBuyback && !showWaxOrder && !showForge)
            {
                DrawReticleAndHint();
                DrawShopBottomHints(nearCheckout, nearForge);
            }
        }

        private void DrawReticleAndHint()
        {
            EnsureReticleTexture();
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;
            const float reticleSize = 24f;
            GUI.DrawTexture(
                new Rect(centerX - reticleSize * 0.5f, centerY - reticleSize * 0.5f, reticleSize, reticleSize),
                reticleTexture);

            if (!hoveredTarget.IsValid) return;
            EnsureHintStyles();
            if (cachedReticleName != hoveredTarget.DisplayName
                || cachedReticlePriceLabel != hoveredTarget.PriceLabel)
            {
                cachedReticleName = hoveredTarget.DisplayName;
                cachedReticlePriceLabel = hoveredTarget.PriceLabel;
                reticleHintContent.text = WaxOperationGuide.FormatShopReticleHint(
                    cachedReticleName, cachedReticlePriceLabel);
            }
            Vector2 size = hintBoxStyle.CalcSize(reticleHintContent);
            float x = centerX - size.x * 0.5f;
            float y = centerY + reticleSize * 0.5f + 8f;
            GUI.Box(new Rect(x, y, size.x, size.y), reticleHintContent, hintBoxStyle);
        }

        private void DrawShopBottomHints(bool nearCheckout, bool nearForge)
        {
            EnsureHintStyles();
            persistentHintContent ??= new GUIContent(WaxOperationGuide.ShopPersistentHint);
            Vector2 persistentSize = hintBoxStyle.CalcSize(persistentHintContent);
            float persistentX = (Screen.width - persistentSize.x) * 0.5f;
            float persistentY = Screen.height - persistentSize.y - 12f;
            GUI.Box(new Rect(persistentX, persistentY, persistentSize.x, persistentSize.y),
                persistentHintContent, hintBoxStyle);

            string counterHint = WaxOperationGuide.ResolveShopCounterHint(nearCheckout, nearForge);
            if (string.IsNullOrEmpty(counterHint)) return;

            counterHintContent.text = counterHint;
            Vector2 counterSize = hintBoxStyle.CalcSize(counterHintContent);
            float counterX = (Screen.width - counterSize.x) * 0.5f;
            float counterY = persistentY - counterSize.y - 6f;
            Color previousBackground = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.22f, 0.42f, 0.58f, 0.95f);
            GUI.Box(new Rect(counterX, counterY, counterSize.x, counterSize.y),
                counterHintContent, hintBoxStyle);
            GUI.backgroundColor = previousBackground;
        }

        private void DrawInspectionPanel()
        {
            EnsureHintStyles();
            var target = inspection.Target;
            if (!target.IsValid) return;

            float panelWidth = Mathf.Min(640f, Screen.width - 24f);
            float panelHeight = 132f;
            float x = (Screen.width - panelWidth) * 0.5f;
            float y = Screen.height - panelHeight - 20f;
            lastInspectionPanelRect = new Rect(x, y, panelWidth, panelHeight);

            GUILayout.BeginArea(lastInspectionPanelRect, GUI.skin.box);
            GUILayout.Space(4f);
            if (cachedInspectionTitle == null
                || cachedInspectionTitleName != target.DisplayName
                || cachedInspectionTitlePriceLabel != target.PriceLabel)
            {
                cachedInspectionTitleName = target.DisplayName;
                cachedInspectionTitlePriceLabel = target.PriceLabel;
                cachedInspectionTitle = $"{cachedInspectionTitleName}　{cachedInspectionTitlePriceLabel}";
            }
            GUILayout.Label(cachedInspectionTitle, centeredLabelStyle);
            GUILayout.Label(target.Description, centeredLabelStyle);
            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            string unavailable = WaxShopInspection.GetCartUnavailableReason(target, state, cart);
            GUI.enabled = unavailable == null;
            if (GUILayout.Button(unavailable ?? "カートに入れる", InspectionAddButtonOptions))
                ConfirmInspectionAddToCart();
            GUI.enabled = true;
            GUILayout.Space(16f);
            if (GUILayout.Button("戻す（Esc）", InspectionExitButtonOptions))
                ExitInspection();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label("ドラッグで回転（上下±60°）", centeredLabelStyle);
            GUILayout.EndArea();
        }

        private void EnsureHintStyles()
        {
            if (centeredLabelStyle == null)
            {
                centeredLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true,
                };
            }
            if (hintBoxStyle == null)
            {
                hintBoxStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(10, 10, 4, 4),
                };
            }
        }

        private void EnsureReticleTexture()
        {
            if (reticleTexture != null) return;
            const int size = 32;
            reticleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };

            float center = (size - 1) * 0.5f;
            var pixels = new Color32[size * size];
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float dx = px - center;
                    float dy = py - center;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c = Color.clear;

                    // 中央ドット（暗い縁取り＋白）
                    if (r <= 1.8f) c = new Color(1f, 1f, 1f, 0.95f);
                    else if (r <= 3.0f) c = new Color(0f, 0f, 0f, 0.65f);
                    // 外側の円リング（暗い縁取り＋白）
                    else if (Mathf.Abs(r - 10.5f) <= 0.9f) c = new Color(1f, 1f, 1f, 0.88f);
                    else if (Mathf.Abs(r - 10.5f) <= 2.0f) c = new Color(0f, 0f, 0f, 0.52f);

                    pixels[py * size + px] = c;
                }
            }
            reticleTexture.SetPixels32(pixels);
            reticleTexture.Apply(false, true);
        }

        private void DrawHeader(bool nearBuyback, bool nearWaxOrder, bool nearForge,
            bool showCart, bool showBuyback, bool showWaxOrder, bool showForge)
        {
            GUILayout.BeginHorizontal(GUI.skin.box);
            if (cachedMoneyLabel == null || cachedMoneyYen != state.MoneyYen)
            {
                cachedMoneyYen = state.MoneyYen;
                cachedMoneyLabel = $"所持金 {cachedMoneyYen:N0}円";
            }
            GUILayout.Label(cachedMoneyLabel);

            long cartTotal = cart.TotalYen;
            if (cachedHeaderCartLabel == null || cachedHeaderCartTotalYen != cartTotal)
            {
                cachedHeaderCartTotalYen = cartTotal;
                cachedHeaderCartLabel = $"カート {cachedHeaderCartTotalYen:N0}円";
            }
            if (GUILayout.Button(showCart ? "カートを閉じる" : cachedHeaderCartLabel))
            {
                cartOpen = !showCart;
                forgeOpen = false;
                buybackOpen = false;
                waxOrderOpen = false;
            }
            GUI.enabled = nearBuyback;
            if (GUILayout.Button(showBuyback ? "買い取りを閉じる" : WaxOperationGuide.ShopBuybackButtonLabel))
            {
                if (showBuyback) CloseBuybackPanel();
                else TryOpenBuybackPanel();
            }
            GUI.enabled = nearWaxOrder;
            if (GUILayout.Button(showWaxOrder ? "注文を閉じる" : WaxOperationGuide.ShopWaxOrderButtonLabel))
            {
                if (showWaxOrder) CloseWaxOrderPanel();
                else TryOpenWaxOrderPanel();
            }
            GUI.enabled = nearForge;
            if (GUILayout.Button(showForge ? "鍛冶を閉じる" : WaxOperationGuide.ShopForgeButtonLabel))
            {
                forgeOpen = !showForge;
                cartOpen = false;
                buybackOpen = false;
                waxOrderOpen = false;
            }
            GUI.enabled = true;
            if (GUILayout.Button("アトリエに戻る"))
            {
                save.Save(state);
                SceneManager.LoadScene("Atelier");
            }
            GUILayout.EndHorizontal();
        }

        private void DrawCart(bool nearCheckout)
        {
            RefreshCartCacheIfNeeded();
            GUILayout.BeginHorizontal();
            DrawStockColumn();
            DrawCartColumn(nearCheckout);
            GUILayout.EndHorizontal();
        }

        private GUILayoutOption[] GetStockColumnOptions()
        {
            float width = Mathf.Min(400f, (Screen.width - 24f) * 0.55f);
            if (stockColumnOptions == null || !Mathf.Approximately(cachedStockColumnWidth, width))
            {
                cachedStockColumnWidth = width;
                stockColumnOptions = new[] { GUILayout.Width(width) };
            }
            return stockColumnOptions;
        }

        private void DrawStockColumn()
        {
            GUILayout.BeginVertical(GUI.skin.box, GetStockColumnOptions());
            GUILayout.Label("今日の陳列");
            stockScroll = GUILayout.BeginScrollView(stockScroll);
            for (int i = 0; i < displayedTools.Count; i++)
            {
                var row = displayedTools[i];
                bool owned = state.OwnedToolNumbers.Contains(row.Tool.Number);
                if (DrawStockRow(row.StockLabel, owned ? "所持済み" : cart.Tools.ContainsKey(row.Tool.Number) ? "追加済み" : null))
                    cart.AddTool(row.Tool);
            }
            for (int i = 0; i < displayedColours.Count; i++)
            {
                var row = displayedColours[i];
                if (DrawStockRow(row.StockLabel, state.UnlockedColourIds.Contains(row.Sku.ColourId) ? null : "未解放"))
                    cart.AddColour(row.Sku.ColourId);
            }
            for (int i = 0; i < displayedOffers.Count; i++)
            {
                var row = displayedOffers[i];
                if (DrawStockRow(row.StockLabel, row.Offer.Sold ? "売約済み" : cart.Offers.ContainsKey(row.Offer.SlotIndex) ? "追加済み" : null))
                    cart.AddOffer(row.Offer);
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawCartColumn(bool nearCheckout)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("カート");
            cartScroll = GUILayout.BeginScrollView(cartScroll);
            for (int i = 0; i < cartToolRows.Count; i++)
            {
                var row = cartToolRows[i];
                if (DrawCartRow(row.Label)) cart.RemoveTool(row.Number);
            }
            for (int i = 0; i < cartColourRows.Count; i++)
            {
                var row = cartColourRows[i];
                if (DrawCartRow(row.Label)) cart.RemoveColour(row.ColourId);
            }
            for (int i = 0; i < cartOfferRows.Count; i++)
            {
                var row = cartOfferRows[i];
                if (DrawCartRow(row.Label)) cart.RemoveOffer(row.SlotIndex);
            }
            GUILayout.EndScrollView();
            GUILayout.Label(cachedCartTotalLabel);
            if (!nearCheckout) GUILayout.Label("会計カウンターに近づいてください");
            else if (cachedCartTotalYen > state.MoneyYen) GUILayout.Label("所持金が不足しています");
            GUI.enabled = nearCheckout && !cachedCartIsEmpty && cachedCartTotalYen <= state.MoneyYen;
            if (GUILayout.Button(WaxOperationGuide.ShopCheckoutButtonLabel)) cart.TryCheckout(state, transactions);
            GUI.enabled = true;
            GUILayout.EndVertical();
        }

        private void RefreshCartCacheIfNeeded()
        {
            if (cachedCartVersion == cart.Version) return;
            cachedCartVersion = cart.Version;

            cartToolRows.Clear();
            foreach (var tool in cart.Tools.Values)
            {
                if (!displayedToolCartLabels.TryGetValue(tool.Number, out string label))
                    label = $"{tool.Number:D3} {tool.Name} × 1";
                cartToolRows.Add(new CartToolRow(tool.Number, label));
            }

            cartColourRows.Clear();
            foreach (var pair in cart.Colours)
            {
                var sku = WaxShopCatalog.Find(pair.Key);
                string label = $"{WaxParticleColor.Palette[sku.PaletteIndex].Name} × {pair.Value}粒";
                cartColourRows.Add(new CartColourRow(pair.Key, label));
            }

            cartOfferRows.Clear();
            foreach (var offer in cart.Offers.Values)
            {
                if (!displayedOfferCartLabels.TryGetValue(offer.SlotIndex, out string label))
                    label = FormatOfferLabel(WaxShopCatalog.Find(offer.ColourId), offer);
                cartOfferRows.Add(new CartOfferRow(offer.SlotIndex, label));
            }

            cachedCartTotalYen = cart.TotalYen;
            cachedCartTotalLabel = $"合計 {cachedCartTotalYen:N0}円";
            cachedCartIsEmpty = cart.IsEmpty;
        }

        private static string FormatOfferLabel(WaxShopCatalog.Sku sku, WaxRandomShopOffer offer)
            => $"平台 {WaxParticleColor.Palette[sku.PaletteIndex].Name} {offer.Kind} {offer.ShapeId} × {offer.Pieces}粒";

        private static bool DrawStockRow(string label, string unavailable)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label);
            GUI.enabled = unavailable == null;
            bool clicked = GUILayout.Button(unavailable ?? "カートに入れる", StockButtonOptions);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            return clicked;
        }

        private static bool DrawCartRow(string label)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label);
            bool clicked = GUILayout.Button("削除", CartRemoveButtonOptions);
            GUILayout.EndHorizontal();
            return clicked;
        }

        private void DrawBuyback()
        {
            RefreshBuybackCacheIfNeeded();
            long priceYen = WaxBuyback.PriceYen;
            if (cachedBuybackHeaderLabel == null || cachedBuybackPriceYen != priceYen)
            {
                cachedBuybackPriceYen = priceYen;
                cachedBuybackHeaderLabel = $"買い取り　手元の完成品（1個 {priceYen:N0}円固定）";
                cachedBuybackSellButtonLabel = $"選択した完成品を売る（{priceYen:N0}円）";
            }
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(cachedBuybackHeaderLabel);
            if (buybackPieceRows.Count == 0)
            {
                GUILayout.Label("買い取りできる手元の完成品がありません");
            }
            else
            {
                buybackScroll = GUILayout.BeginScrollView(buybackScroll);
                for (int i = 0; i < buybackPieceRows.Count; i++)
                {
                    var row = buybackPieceRows[i];
                    if (GUILayout.Button(row.PieceId == selectedBuybackPieceId ? row.SelectedLabel : row.Label))
                        selectedBuybackPieceId = row.PieceId;
                }
                GUILayout.EndScrollView();
            }

            if (!string.IsNullOrEmpty(buybackStatusMessage))
                GUILayout.Label(buybackStatusMessage);

            var selectedPiece = selectedBuybackPieceId >= 0 ? state.FindPiece(selectedBuybackPieceId) : null;
            bool canSell = selectedPiece != null && selectedPiece.Location == WaxPieceLocation.Hand;
            GUI.enabled = canSell;
            if (GUILayout.Button(cachedBuybackSellButtonLabel))
            {
                long soldId = selectedBuybackPieceId;
                if (WaxBuyback.TrySellPiece(state, transactions, soldId))
                {
                    selectedBuybackPieceId = -1;
                    buybackDirty = true;
                    buybackStatusMessage = $"完成品 #{soldId} を {priceYen:N0}円 で買い取りました";
                }
                else
                {
                    buybackDirty = true;
                    buybackStatusMessage = "買い取りに失敗しました";
                }
            }
            GUI.enabled = true;
            GUILayout.EndVertical();
        }

        private void RefreshBuybackCacheIfNeeded()
        {
            if (!buybackDirty && cachedBuybackPieceCount == state.FinishedPieces.Count) return;
            buybackDirty = false;
            cachedBuybackPieceCount = state.FinishedPieces.Count;
            buybackPieceRows.Clear();

            long priceYen = WaxBuyback.PriceYen;
            bool selectionStillHand = false;
            for (int i = 0; i < state.FinishedPieces.Count; i++)
            {
                var piece = state.FinishedPieces[i];
                if (piece == null || piece.Location != WaxPieceLocation.Hand) continue;
                if (piece.PieceId == selectedBuybackPieceId) selectionStillHand = true;

                var head = string.IsNullOrEmpty(piece.HeadId) ? null : WaxHeadCatalog.Find(piece.HeadId);
                string headName = head != null
                    ? head.DisplayName
                    : string.IsNullOrEmpty(piece.HeadId) ? "無地" : piece.HeadId;
                string colourSuffix = string.Empty;
                if (!piece.ColourTotals.IsZero)
                {
                    string dominantId = WaxRequestCatalog.DominantColourId(piece.ColourTotals);
                    var sku = WaxShopCatalog.Find(dominantId);
                    if (sku != null)
                        colourSuffix = $"（{WaxParticleColor.Palette[sku.PaletteIndex].Name}）";
                }
                string label = $"#{piece.PieceId} {headName}{colourSuffix}　{priceYen:N0}円";
                buybackPieceRows.Add(new BuybackPieceRow(piece.PieceId, label, "● " + label));
            }
            if (!selectionStillHand) selectedBuybackPieceId = -1;
        }

        private void EnsureWaxOrderSelection()
        {
            if (state == null) return;
            if (!string.IsNullOrEmpty(selectedOrderColourId)
                && WaxShopCatalog.Find(selectedOrderColourId) != null
                && state.UnlockedColourIds.Contains(selectedOrderColourId))
            {
                return;
            }
            var colours = WaxShopCatalog.Colours;
            for (int i = 0; i < colours.Count; i++)
            {
                if (state.UnlockedColourIds.Contains(colours[i].ColourId))
                {
                    selectedOrderColourId = colours[i].ColourId;
                    return;
                }
            }
            if (colours.Count > 0 && (string.IsNullOrEmpty(selectedOrderColourId)
                || WaxShopCatalog.Find(selectedOrderColourId) == null))
            {
                selectedOrderColourId = colours[0].ColourId;
            }
        }

        private static string WaxOrderKindLabel(WaxKind kind) => kind switch
        {
            WaxKind.Runny => "サラサラ",
            WaxKind.Tenacious => "粘り強い",
            WaxKind.Sunflower => "ヒマワリ",
            WaxKind.GlueGun => "透明グルー",
            _ => kind.ToString(),
        };

        private void DrawWaxOrder()
        {
            EnsureWaxOrderSelection();
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(WaxOrderHeaderLabel);
            waxOrderScroll = GUILayout.BeginScrollView(waxOrderScroll);

            GUILayout.Label("色");
            var colours = WaxShopCatalog.Colours;
            var colourLabels = WaxOrderColourLabels;
            for (int i = 0; i < colours.Count; i += OrderColourGridColumns)
            {
                GUILayout.BeginHorizontal();
                int end = Mathf.Min(i + OrderColourGridColumns, colours.Count);
                for (int j = i; j < end; j++)
                {
                    var sku = colours[j];
                    bool unlocked = state.UnlockedColourIds.Contains(sku.ColourId);
                    bool selected = sku.ColourId == selectedOrderColourId;
                    var labels = colourLabels[j];
                    string label = unlocked ? (selected ? labels.selected : labels.normal) : labels.locked;
                    GUI.enabled = unlocked;
                    if (GUILayout.Button(label))
                    {
                        selectedOrderColourId = sku.ColourId;
                        waxOrderStatusMessage = null;
                    }
                    GUI.enabled = true;
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(6f);
            GUILayout.Label("種類");
            GUILayout.BeginHorizontal();
            for (int i = 0; i < WaxShopPurchase.OrderableKinds.Length; i++)
            {
                var kind = WaxShopPurchase.OrderableKinds[i];
                var labels = WaxOrderKindLabels[i];
                if (GUILayout.Button(kind == selectedOrderKind ? labels.selected : labels.normal))
                {
                    selectedOrderKind = kind;
                    waxOrderStatusMessage = null;
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label("個数（粒）");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("-10", OrderStepButtonOptions)) orderPieces = Mathf.Clamp(orderPieces - 10, MinOrderPieces, MaxOrderPieces);
            if (GUILayout.Button("-5", OrderStepButtonOptions)) orderPieces = Mathf.Clamp(orderPieces - 5, MinOrderPieces, MaxOrderPieces);
            if (GUILayout.Button("-1", OrderStepButtonOptions)) orderPieces = Mathf.Clamp(orderPieces - 1, MinOrderPieces, MaxOrderPieces);
            if (cachedOrderPiecesLabel == null || cachedOrderPieces != orderPieces)
            {
                cachedOrderPieces = orderPieces;
                cachedOrderPiecesLabel = $"{cachedOrderPieces}粒（{cachedOrderPieces * WaxBeadMelting.GramsPerBead:0.0}g）";
            }
            GUILayout.Label(cachedOrderPiecesLabel);
            if (GUILayout.Button("+1", OrderStepButtonOptions)) orderPieces = Mathf.Clamp(orderPieces + 1, MinOrderPieces, MaxOrderPieces);
            if (GUILayout.Button("+5", OrderStepButtonOptions)) orderPieces = Mathf.Clamp(orderPieces + 5, MinOrderPieces, MaxOrderPieces);
            if (GUILayout.Button("+10", OrderStepButtonOptions)) orderPieces = Mathf.Clamp(orderPieces + 10, MinOrderPieces, MaxOrderPieces);
            GUILayout.EndHorizontal();

            GUILayout.EndScrollView();

            bool colourUnlocked = !string.IsNullOrEmpty(selectedOrderColourId)
                && state.UnlockedColourIds.Contains(selectedOrderColourId);
            long? maybePrice = colourUnlocked
                ? WaxShopPurchase.PriceFor(selectedOrderColourId, selectedOrderKind, orderPieces)
                : null;
            bool affordable = maybePrice is long orderPrice && orderPrice <= state.MoneyYen;
            if (!colourUnlocked)
                GUILayout.Label("解放済みの色を選んでください");
            else if (maybePrice is not long totalYen)
                GUILayout.Label("この組み合わせは注文できません");
            else
            {
                if (cachedOrderTotalLabel == null || cachedOrderTotalYen != totalYen)
                {
                    cachedOrderTotalYen = totalYen;
                    cachedOrderTotalLabel = $"合計 {cachedOrderTotalYen:N0}円";
                }
                GUILayout.Label(cachedOrderTotalLabel);
                if (!affordable) GUILayout.Label("所持金が不足しています");
            }

            if (!string.IsNullOrEmpty(waxOrderStatusMessage))
                GUILayout.Label(waxOrderStatusMessage);

            GUI.enabled = colourUnlocked && maybePrice.HasValue && affordable;
            if (GUILayout.Button("注文して即日納品"))
            {
                string orderedColourId = selectedOrderColourId;
                WaxKind orderedKind = selectedOrderKind;
                int orderedPieces = orderPieces;
                if (WaxShopPurchase.TryOrderWax(state, transactions, orderedColourId, orderedKind, orderedPieces))
                {
                    var sku = WaxShopCatalog.Find(orderedColourId);
                    string colourName = sku != null ? WaxParticleColor.Palette[sku.PaletteIndex].Name : orderedColourId;
                    waxOrderStatusMessage = $"{colourName} {WaxOrderKindLabel(orderedKind)} × {orderedPieces}粒（{orderedPieces * WaxBeadMelting.GramsPerBead:0.0}g）を納品しました";
                }
                else
                {
                    waxOrderStatusMessage = "注文に失敗しました";
                }
            }
            GUI.enabled = true;
            GUILayout.EndVertical();
        }

        private void DrawForge()
        {
            RefreshForgeCacheIfNeeded();
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("鍛冶屋　未所持の柄ヘッド");
            forgeScroll = GUILayout.BeginScrollView(forgeScroll);
            for (int i = 0; i < forgeHeadRows.Count; i++)
            {
                var row = forgeHeadRows[i];
                if (GUILayout.Button(row.Head == selectedHead ? row.SelectedLabel : row.Label))
                    selectedHead = row.Head;
            }
            GUILayout.EndScrollView();
            if (state.MoneyYen < WaxBalanceConfig.ForgeHeadPriceYen) GUILayout.Label("所持金が不足しています");
            GUI.enabled = selectedHead != null && state.MoneyYen >= WaxBalanceConfig.ForgeHeadPriceYen;
            if (GUILayout.Button("依頼して即日納品") && WaxHeadPurchase.TryForge(state, transactions, selectedHead.HeadId))
            {
                selectedHead = null;
                forgeHeadsDirty = true;
            }
            GUI.enabled = true;
            GUILayout.EndVertical();
        }

        private void RefreshForgeCacheIfNeeded()
        {
            if (!forgeHeadsDirty && cachedOwnedHeadCount == state.OwnedHeadIds.Count) return;
            forgeHeadsDirty = false;
            cachedOwnedHeadCount = state.OwnedHeadIds.Count;
            forgeHeadRows.Clear();
            var heads = WaxHeadCatalog.All;
            for (int i = 0; i < heads.Count; i++)
            {
                var head = heads[i];
                if (!head.HasPattern || WaxHeadListOrder.IsOwned(head, state)) continue;
                string label = $"{head.DisplayName}　{WaxBalanceConfig.ForgeHeadPriceYen:N0}円";
                forgeHeadRows.Add(new ForgeHeadRow(head, label, "● " + label));
            }
        }

        internal static bool BelongsOnShelf(int index, WaxModelCategory category) => index switch
        {
            0 => category == WaxModelCategory.Furnace,
            1 => category == WaxModelCategory.Spoon || category == WaxModelCategory.Spatula,
            2 => category == WaxModelCategory.Handle,
            3 => category == WaxModelCategory.Mat,
            MouldShelfIndex => category == WaxModelCategory.Mould,
            _ => false,
        };

        internal static Quaternion BaseDisplayRotation(WaxModelCategory category) => category switch
        {
            WaxModelCategory.Spoon => SpoonDisplayBaseRotation,
            WaxModelCategory.Spatula => SpoonDisplayBaseRotation,
            _ => Quaternion.identity,
        };

        internal float DisplayYawOffsetDegrees(WaxModelCategory category) => category switch
        {
            WaxModelCategory.Furnace => furnaceDisplayYawOffsetDegrees,
            WaxModelCategory.Spoon => spoonDisplayYawOffsetDegrees,
            WaxModelCategory.Spatula => spatulaDisplayYawOffsetDegrees,
            WaxModelCategory.Handle => handleDisplayYawOffsetDegrees,
            WaxModelCategory.Mat => matDisplayYawOffsetDegrees,
            _ => 0f,
        };

        internal Quaternion ToolDisplayRotation(WaxModelCategory category)
            => Quaternion.Euler(0f, DisplayYawOffsetDegrees(category), 0f) * BaseDisplayRotation(category);

        internal async Task<Transform> PlaceToolAsync(
            Transform shelf,
            WaxModelEntry tool,
            WaxLayoutMarkerBox slot,
            CancellationToken cancellationToken = default)
        {
            var model = await WaxModelCatalog.InstantiateModelAsync(tool.Number, shelf, cancellationToken);
            if (cancellationToken.IsCancellationRequested || shelf == null)
            {
                if (model != null) WaxShopInspection.DestroyObject(model);
                return null;
            }
            if (model == null)
            {
                model = CreateToolPlaceholder(tool, shelf, slot);
                EnsureToolColliders(model);
                return model.transform;
            }

            model.name = tool.Number.ToString("D3");
            var item = model.transform;
            Quaternion displayRotation = ToolDisplayRotation(tool.Category);
            item.localRotation = displayRotation * item.localRotation;
            item.localPosition = displayRotation * item.localPosition;
            item.localScale *= WaxFurnaceModelCatalog.ModelScale;
            var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, shelf);
            var fit = WaxLayoutBoxFit.Compute(bounds, slot);
            item.localScale *= fit.Scale;
            item.localPosition = item.localPosition * fit.Scale + fit.Position;
            EnsureToolColliders(model);
            return item;
        }

        private static GameObject CreateToolPlaceholder(WaxModelEntry tool, Transform shelf, WaxLayoutMarkerBox slot)
        {
            var placeholder = GameObject.CreatePrimitive(PrimitiveType.Cube);
            placeholder.name = tool.Number.ToString("D3");
            var item = placeholder.transform;
            item.SetParent(shelf, false);
            float side = Mathf.Max(10f, Mathf.Min(slot.Size.x, Mathf.Min(slot.Size.y, slot.Size.z)) * 0.5f);
            item.localScale = Vector3.one * side;
            item.localPosition = new Vector3(slot.Center.x, slot.BottomY + side * 0.5f, slot.Center.z);
            return placeholder;
        }

        private static void EnsureToolColliders(GameObject model)
        {
            var existing = model.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < existing.Length; i++)
                existing[i].enabled = true;
            if (existing.Length > 0) return;

            var filters = model.GetComponentsInChildren<MeshFilter>(false);
            bool added = false;
            for (int i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                if (filter == null || filter.sharedMesh == null) continue;
                var box = filter.gameObject.AddComponent<BoxCollider>();
                var meshBounds = filter.sharedMesh.bounds;
                box.center = meshBounds.center;
                box.size = meshBounds.size;
                added = true;
            }
            if (!added) model.AddComponent<BoxCollider>();
        }

        private static void EnsureWaxBagCollider(GameObject bag)
        {
            var existing = bag.GetComponentsInChildren<Collider>(true);
            if (existing.Length > 0)
            {
                for (int i = 0; i < existing.Length; i++)
                    existing[i].enabled = true;
                return;
            }
            var box = bag.AddComponent<BoxCollider>();
            var bounds = WaxLayoutMarkers.MeasureLocalBounds(bag.transform, bag.transform);
            if (bounds.size.sqrMagnitude > 1e-6f)
            {
                box.center = bounds.center;
                box.size = bounds.size;
            }
        }

        private static void PlaceWax(Transform parent, Material material, MaterialPropertyBlock properties,
            WaxShopCatalog.Sku sku, Vector3 bottom)
        {
            var wax = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            wax.name = sku.ColourId;
            wax.transform.SetParent(parent, false);
            wax.transform.localPosition = bottom + Vector3.up * (WaxHeight / 2);
            wax.transform.localScale = new(WaxDiameter, WaxHeight / 2, WaxDiameter);
            var renderer = wax.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            properties.Clear();
            properties.SetVector(BaseColorId, WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb);
            renderer.SetPropertyBlock(properties);
        }
    }
}
