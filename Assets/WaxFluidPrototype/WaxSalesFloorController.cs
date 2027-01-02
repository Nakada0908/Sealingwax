using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using static Sealingwax.Prototype.WaxRoomLayout;

namespace Sealingwax.Prototype
{
    // 項目380：売り場（自分の店）のシーン制御。
    // 完成品を陳列台へ並べて眺められる場所として成立させ、右壁扉＋Fキーで工房へ移動する。
    internal sealed class WaxSalesFloorController : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private const float DefaultWalkSpeedMmPerSecond = 2000f;
        private const float DefaultDashSpeedMmPerSecond = 3800f;
        private const float FallbackPieceThicknessMm = 3f;
        private const float FallbackPieceDefaultDiameterMm = 25f;

        private WaxProductSave save;
        private WaxProductState state;
        private WaxProductTransactions transactions;
        private Transform view;
        private Camera viewCamera;
        private Vector2 playerPositionXZ = SalesFloorInitialSpawnXZ;
        private float yaw = 180f;
        private float pitch = 12f;
        private bool draggingLook;

        private GameObject fallbackRoomRoot;
        private Transform roomModelHost;
        private Transform displayTableRoot;
        private Transform displayedPiecesRoot;

        private readonly List<WaxFinishedPiecePresenter> piecePresenters = new();
        private readonly List<WaxFreehandPenLayer> piecePenLayers = new();
        private readonly List<GameObject> fallbackPieceObjects = new();
        private readonly List<Material> ownedMaterials = new();
        private readonly List<long> displayedPieceIds = new();
        private CancellationTokenSource lifecycleCts;

        private GUIStyle headerStyle;
        private GUIStyle promptStyle;

        internal int DisplayedPieceCount => displayedPieceIds.Count;
        internal IReadOnlyList<long> DisplayedPieceIds => displayedPieceIds;
        internal bool HasLoadedRoomModel => WaxRoomKitModels.HasValidVisualRoot(roomModelHost, SalesFloorModelRootName);
        internal bool ShowsFallbackRoom => fallbackRoomRoot != null && fallbackRoomRoot.activeSelf;
        internal Vector2 PlayerPositionXZ => playerPositionXZ;
        internal bool IsNearDoorToWorkshop => IsNearSalesFloorDoor(playerPositionXZ);
        internal string CurrentDoorPromptText => IsNearDoorToWorkshop
            ? $"{SalesFloorDoorLabel}　|　F：{WorkshopDisplayName}へ入る"
            : string.Empty;
        internal WaxProductState State => state;
        internal Transform RoomModelHost => roomModelHost;
        internal GameObject FallbackRoomRoot => fallbackRoomRoot;

        private void Start()
        {
            lifecycleCts = new CancellationTokenSource();
            EnsureCursorVisible();
            EnsureSceneStructure();
            InitializeRuntime(new WaxProductSave(), loadRoomAsync: true);
        }

        internal void InitializeForTest(WaxProductSave testSave)
        {
            EnsureSceneStructure();
            InitializeRuntime(testSave ?? new WaxProductSave(), loadRoomAsync: false);
        }

        private void InitializeRuntime(WaxProductSave targetSave, bool loadRoomAsync)
        {
            save = targetSave;
            state = save.Load();
            transactions = new WaxProductTransactions(state, save);
            state.TryInitializeNewGame(transactions);

            bool fromWorkshop = WaxRoomTransitions.ConsumeEnterSalesFloorFromWorkshop();
            playerPositionXZ = ClampSalesFloorPosition(
                fromWorkshop ? SalesFloorFromWorkshopSpawnXZ : SalesFloorInitialSpawnXZ);

            Vector3 eye = new(playerPositionXZ.x, WaxFirstPersonInteractions.EyeHeightFromFloorMm, playerPositionXZ.y);
            Vector3 lookTarget = new(DisplayTableCenterXZ.x, DisplayTableHeightMm + 40f, DisplayTableCenterXZ.y);
            (yaw, pitch) = WaxFirstPersonInteractions.LookAtAngles(eye, lookTarget);
            ApplyCameraPose();

            RefreshDisplayedPieces();

            if (loadRoomAsync)
            {
                lifecycleCts ??= new CancellationTokenSource();
                _ = ApplyRoomModelAsync(lifecycleCts.Token);
            }
        }

        internal void EnsureSceneStructure()
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            view = transform.Find(SalesFloorCameraName);
            if (view == null)
            {
                var camObj = new GameObject(SalesFloorCameraName);
                camObj.tag = "MainCamera";
                camObj.transform.SetParent(transform, false);
                view = camObj.transform;
                viewCamera = camObj.AddComponent<Camera>();
            }
            else
            {
                viewCamera = view.GetComponent<Camera>();
                if (viewCamera == null) viewCamera = view.gameObject.AddComponent<Camera>();
            }
            viewCamera.orthographic = false;
            viewCamera.nearClipPlane = WaxFirstPersonInteractions.FirstPersonNearClipMm;
            viewCamera.farClipPlane = WaxFirstPersonInteractions.FirstPersonFarClipMm;
            viewCamera.fieldOfView = WaxFirstPersonInteractions.FirstPersonFovDegrees;

            if (transform.Find("店内照明") == null)
            {
                var lightObj = new GameObject("店内照明");
                lightObj.transform.SetParent(transform, false);
                lightObj.transform.localRotation = Quaternion.Euler(52f, -30f, 0f);
                var light = lightObj.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
            }

            Transform existingFallback = transform.Find(SalesFloorFallbackRoomName);
            if (existingFallback != null)
            {
                fallbackRoomRoot = existingFallback.gameObject;
            }
            else if (lit != null)
            {
                fallbackRoomRoot = BuildFallbackRoom(transform, lit);
            }

            Transform existingModelHost = transform.Find("売り場部屋ルート");
            if (existingModelHost != null)
            {
                roomModelHost = existingModelHost;
            }
            else
            {
                roomModelHost = new GameObject("売り場部屋ルート").transform;
                roomModelHost.SetParent(transform, false);
            }

            Transform existingTable = transform.Find(SalesFloorDisplayTableName);
            if (existingTable != null)
            {
                displayTableRoot = existingTable;
            }
            else if (lit != null)
            {
                displayTableRoot = BuildDisplayTable(transform, lit);
            }

            Transform existingPieces = transform.Find("陳列完成品ルート");
            if (existingPieces != null)
            {
                displayedPiecesRoot = existingPieces;
            }
            else
            {
                displayedPiecesRoot = new GameObject("陳列完成品ルート").transform;
                displayedPiecesRoot.SetParent(transform, false);
            }
        }

        internal Task<bool> ApplyRoomModelAsync(
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
            => WaxRoomKitModels.ApplySalesFloorRoomAsync(roomModelHost, fallbackRoomRoot, cancellationToken, loader);

        internal void RefreshDisplayedPieces()
        {
            ClearDisplayedPieces();
            if (state == null || state.FinishedPieces == null || displayedPiecesRoot == null) return;

            // 展示中（Displayed）を優先し、次に手元（Hand）の完成品を作成順で最大 24 点まで陳列する。
            var ordered = new List<WaxFinishedPiece>(state.FinishedPieces.Count);
            for (int i = 0; i < state.FinishedPieces.Count; i++)
            {
                var piece = state.FinishedPieces[i];
                if (piece != null && piece.Location == WaxPieceLocation.Displayed)
                    ordered.Add(piece);
            }
            for (int i = 0; i < state.FinishedPieces.Count; i++)
            {
                var piece = state.FinishedPieces[i];
                if (piece != null && piece.Location != WaxPieceLocation.Displayed)
                    ordered.Add(piece);
            }
            ordered.Sort((a, b) =>
            {
                bool aDisp = a.Location == WaxPieceLocation.Displayed;
                bool bDisp = b.Location == WaxPieceLocation.Displayed;
                if (aDisp != bDisp) return aDisp ? -1 : 1;
                int seq = a.CreatedSeq.CompareTo(b.CreatedSeq);
                return seq != 0 ? seq : a.PieceId.CompareTo(b.PieceId);
            });

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            int count = Mathf.Min(ordered.Count, MaxDisplaySlots);
            for (int i = 0; i < count; i++)
            {
                WaxFinishedPiece piece = ordered[i];
                Vector3 localPos = DisplaySlotPiecePosition(i);
                Vector3 worldPos = transform.TransformPoint(localPos);

                if (piece.HeightMapBase64 != null)
                {
                    var presenter = new WaxFinishedPiecePresenter(displayedPiecesRoot);
                    presenter.SetWorldPosition(worldPos);
                    presenter.RebuildMesh(piece, null);
                    if (piece.HasPaintStrokes && piece.PaintData != null)
                    {
                        var penLayer = new WaxFreehandPenLayer();
                        piece.PaintData.RestorePenLayer(penLayer);
                        presenter.SyncPaintTexture(penLayer);
                        piecePenLayers.Add(penLayer);
                    }
                    else
                    {
                        presenter.SyncPaintTexture(null);
                    }
                    presenter.SetVisible(true);
                    piecePresenters.Add(presenter);
                }
                else
                {
                    GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    disc.name = $"完成品_{piece.PieceId}";
                    disc.transform.SetParent(displayedPiecesRoot, false);
                    float diameter = piece.SizeMm > 0f ? piece.SizeMm : FallbackPieceDefaultDiameterMm;
                    disc.transform.localPosition = localPos + Vector3.up * (FallbackPieceThicknessMm * 0.5f);
                    disc.transform.localScale = new Vector3(diameter, FallbackPieceThicknessMm * 0.5f, diameter);
                    var collider = disc.GetComponent<Collider>();
                    if (collider != null) collider.enabled = false;
                    if (lit != null)
                    {
                        Color waxColor = new(0.65f, 0.15f, 0.15f, 1f);
                        if (!piece.ColourTotals.IsZero)
                        {
                            long particles = piece.ParticleCount > 0 ? piece.ParticleCount : WaxBeadMelting.DefaultBatchParticles;
                            waxColor = piece.ColourTotals.MeanColor(particles);
                            waxColor.a = 1f;
                        }
                        var mat = CreateLitMaterial(lit, waxColor, 0.45f, 0.05f);
                        var renderer = disc.GetComponent<MeshRenderer>();
                        if (renderer != null) renderer.sharedMaterial = mat;
                    }
                    fallbackPieceObjects.Add(disc);
                }

                displayedPieceIds.Add(piece.PieceId);
            }
        }

        internal void SetPlayerPositionForTest(Vector2 xz)
        {
            playerPositionXZ = ClampSalesFloorPosition(xz);
            ApplyCameraPose();
        }

        internal bool TryHandleDoorKey(Action<string> sceneLoader = null)
        {
            if (!IsNearDoorToWorkshop) return false;
            WaxRoomTransitions.MarkEnterWorkshopStanding();
            return WaxRoomTransitions.TrySaveAndLoadScene(save, state, WorkshopSceneName, sceneLoader);
        }

        private void Update()
        {
            EnsureCursorVisible();
            UpdateLook();
            UpdateMovement();

            Keyboard keys = Keyboard.current;
            if (keys != null && keys.fKey.wasPressedThisFrame)
                TryHandleDoorKey();
        }

        private void UpdateLook()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                draggingLook = false;
                return;
            }
            if (mouse.leftButton.wasPressedThisFrame) draggingLook = true;
            if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed) draggingLook = false;
            if (!draggingLook) return;

            Vector2 delta = mouse.delta.ReadValue();
            if (delta == Vector2.zero) return;
            yaw = Mathf.Repeat(yaw + delta.x * WaxFirstPersonInteractions.MouseSensitivityDegreesPerPixel, 360f);
            pitch = Mathf.Clamp(
                pitch - delta.y * WaxFirstPersonInteractions.MouseSensitivityDegreesPerPixel,
                WaxFirstPersonInteractions.MinPitchDegrees,
                WaxFirstPersonInteractions.MaxPitchDegrees);
            ApplyCameraPose();
        }

        private void UpdateMovement()
        {
            Keyboard keys = Keyboard.current;
            if (keys == null) return;

            float moveX = ((keys.dKey.isPressed || keys.rightArrowKey.isPressed) ? 1f : 0f)
                - ((keys.aKey.isPressed || keys.leftArrowKey.isPressed) ? 1f : 0f);
            float moveZ = ((keys.wKey.isPressed || keys.upArrowKey.isPressed) ? 1f : 0f)
                - ((keys.sKey.isPressed || keys.downArrowKey.isPressed) ? 1f : 0f);
            if (moveX == 0f && moveZ == 0f) return;

            bool dashing = keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed;
            float speed = dashing ? DefaultDashSpeedMmPerSecond : DefaultWalkSpeedMmPerSecond;
            Vector2 input = new Vector2(moveX, moveZ).normalized;
            float yawRad = yaw * Mathf.Deg2Rad;
            Vector2 forward = new(Mathf.Sin(yawRad), Mathf.Cos(yawRad));
            Vector2 right = new(Mathf.Cos(yawRad), -Mathf.Sin(yawRad));
            Vector2 step = (right * input.x + forward * input.y) * (speed * Time.unscaledDeltaTime);
            playerPositionXZ = ClampSalesFloorPosition(playerPositionXZ + step);
            ApplyCameraPose();
        }

        private void ApplyCameraPose()
        {
            if (view == null) return;
            view.localPosition = new Vector3(
                playerPositionXZ.x,
                WaxFirstPersonInteractions.EyeHeightFromFloorMm,
                playerPositionXZ.y);
            view.localRotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        private void OnGUI()
        {
            if (headerStyle == null)
            {
                headerStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 15,
                    padding = new RectOffset(14, 14, 8, 8),
                };
            }
            if (promptStyle == null)
            {
                promptStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 18,
                    fontStyle = FontStyle.Bold,
                    padding = new RectOffset(16, 16, 8, 8),
                };
            }

            long money = state != null ? state.MoneyYen : 0;
            long day = state != null ? WaxGameClock.DayIndex(state) : 1;
            string headerText =
                $"{SalesFloorDisplayName}（自分の店）　|　所持金 {money:N0}円　|　{day}日目　|　陳列中の完成品 {displayedPieceIds.Count}点\n"
                + $"WASD：移動｜左ドラッグ：見回し｜右側の扉に近づいて F：{WorkshopDisplayName}へ入る";
            GUI.Box(new Rect(16f, 16f, Mathf.Min(760f, Screen.width - 32f), 58f), headerText, headerStyle);

            if (IsNearDoorToWorkshop)
            {
                float width = 380f;
                float height = 46f;
                Rect rect = new((Screen.width - width) * 0.5f, Screen.height - height - 32f, width, height);
                GUI.Box(rect, CurrentDoorPromptText, promptStyle);
            }
        }

        private GameObject BuildFallbackRoom(Transform parent, Shader lit)
        {
            var roomRoot = new GameObject(SalesFloorFallbackRoomName);
            roomRoot.transform.SetParent(parent, false);

            Material floorMat = CreateLitMaterial(lit, new Color(0.32f, 0.24f, 0.18f), 0.18f, 0f);
            Material wallMat = CreateLitMaterial(lit, new Color(0.82f, 0.77f, 0.68f), 0.08f, 0f);
            Material ceilingMat = CreateLitMaterial(lit, new Color(0.86f, 0.82f, 0.75f), 0.06f, 0f);
            Material doorMat = CreateLitMaterial(lit, new Color(0.28f, 0.18f, 0.12f), 0.22f, 0.05f);

            float w = SalesFloorWidthMm;
            float d = SalesFloorDepthMm;
            float h = SalesFloorHeightMm;
            float t = SalesFloorWallThicknessMm;

            CreateBox(roomRoot.transform, "床", floorMat, new Vector3(0f, -t * 0.5f, 0f), new Vector3(w + t * 2f, t, d + t * 2f));
            CreateBox(roomRoot.transform, "壁（奥）", wallMat, new Vector3(0f, h * 0.5f, (d + t) * 0.5f), new Vector3(w + t * 2f, h, t));
            CreateBox(roomRoot.transform, "壁（手前）", wallMat, new Vector3(0f, h * 0.5f, -(d + t) * 0.5f), new Vector3(w + t * 2f, h, t));
            CreateBox(roomRoot.transform, "壁（左）", wallMat, new Vector3(-(w + t) * 0.5f, h * 0.5f, 0f), new Vector3(t, h, d));
            CreateBox(roomRoot.transform, "壁（右）", wallMat, new Vector3((w + t) * 0.5f, h * 0.5f, 0f), new Vector3(t, h, d));
            CreateBox(roomRoot.transform, "天井", ceilingMat, new Vector3(0f, h + t * 0.5f, 0f), new Vector3(w + t * 2f, t, d + t * 2f));
            CreateBox(roomRoot.transform, "仮ドア", doorMat, new Vector3(SalesFloorDoorPositionXZ.x, 1094f, SalesFloorDoorPositionXZ.y), new Vector3(80f, 2188f, 972f));
            return roomRoot;
        }

        private Transform BuildDisplayTable(Transform parent, Shader lit)
        {
            var tableRoot = new GameObject(SalesFloorDisplayTableName).transform;
            tableRoot.SetParent(parent, false);
            tableRoot.localPosition = Vector3.zero;

            Material woodMat = CreateLitMaterial(lit, new Color(0.29f, 0.19f, 0.12f), 0.25f, 0f);
            Material padMat = CreateLitMaterial(lit, new Color(0.18f, 0.14f, 0.22f), 0.10f, 0f);

            const float topThickness = 40f;
            const float legThickness = 60f;
            const float legInset = 80f;
            float cx = DisplayTableCenterXZ.x;
            float cz = DisplayTableCenterXZ.y;
            float w = DisplayTableWidthMm;
            float d = DisplayTableDepthMm;
            float h = DisplayTableHeightMm;

            CreateBox(tableRoot, "天板", woodMat,
                new Vector3(cx, h - topThickness * 0.5f, cz),
                new Vector3(w, topThickness, d));

            float legHeight = h - topThickness;
            float ox = w * 0.5f - legInset - legThickness * 0.5f;
            float oz = d * 0.5f - legInset - legThickness * 0.5f;
            Vector2[] legs = { new(-ox, -oz), new(ox, -oz), new(-ox, oz), new(ox, oz) };
            for (int i = 0; i < legs.Length; i++)
            {
                CreateBox(tableRoot, $"脚_{i + 1}", woodMat,
                    new Vector3(cx + legs[i].x, legHeight * 0.5f, cz + legs[i].y),
                    new Vector3(legThickness, legHeight, legThickness));
            }

            for (int i = 0; i < MaxDisplaySlots; i++)
            {
                CreateBox(tableRoot, $"陳列枠_{i + 1}", padMat,
                    DisplaySlotPadCenter(i),
                    new Vector3(DisplayPadSizeMm, DisplayPadThicknessMm, DisplayPadSizeMm));
            }

            return tableRoot;
        }

        private static GameObject CreateBox(Transform parent, string name, Material mat, Vector3 localPos, Vector3 localScale)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var collider = go.GetComponent<Collider>();
            if (collider != null) collider.enabled = false;
            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = mat;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            return go;
        }

        private Material CreateLitMaterial(Shader litShader, Color color, float smoothness, float metallic)
        {
            var material = new Material(litShader);
            if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, color);
            if (material.HasProperty(SmoothnessId)) material.SetFloat(SmoothnessId, smoothness);
            if (material.HasProperty(MetallicId)) material.SetFloat(MetallicId, metallic);
            ownedMaterials.Add(material);
            return material;
        }

        private static void EnsureCursorVisible()
        {
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;
        }

        private void ClearDisplayedPieces()
        {
            for (int i = 0; i < piecePresenters.Count; i++)
                piecePresenters[i]?.Dispose();
            piecePresenters.Clear();

            for (int i = 0; i < piecePenLayers.Count; i++)
                piecePenLayers[i]?.Dispose();
            piecePenLayers.Clear();

            for (int i = 0; i < fallbackPieceObjects.Count; i++)
            {
                if (fallbackPieceObjects[i] != null)
                    CoreUtils.Destroy(fallbackPieceObjects[i]);
            }
            fallbackPieceObjects.Clear();
            displayedPieceIds.Clear();
        }

        private void OnDestroy()
        {
            lifecycleCts?.Cancel();
            lifecycleCts?.Dispose();
            lifecycleCts = null;
            ClearDisplayedPieces();
            for (int i = 0; i < ownedMaterials.Count; i++)
            {
                if (ownedMaterials[i] != null)
                    CoreUtils.Destroy(ownedMaterials[i]);
            }
            ownedMaterials.Clear();
        }
    }
}
