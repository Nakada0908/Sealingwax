using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // Visual-only placeholder workbench props (desk, marble, silicone mat, furnace/candle, stamp handle).
    // All colliders are disabled and nothing here participates in fluid simulation or support checks.
    internal sealed class WaxWorkbenchStage : IDisposable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

        internal const float DeskTopY = -2f;
        private const float PlayerAvatarHalfHeight = 6f;
        internal static readonly Vector3 FurnaceSidePosition = new(-46f, DeskTopY, 28f);
        internal static readonly Vector3 TrayPosition = WaxEnvironmentLayout.TrayPosition;
        internal static readonly Vector3 ResetStationPosition = WaxEnvironmentLayout.ResetStationPosition;
        internal static readonly Vector3 HeadStandPosition = WaxEnvironmentLayout.HeadStandPosition;
        internal static readonly Vector3 FinishedTrayPosition = WaxEnvironmentLayout.FinishedTrayPosition;
        internal static readonly Vector3 MouldCenter = new(0f, 0f, -25.5f);
        internal static readonly Vector2 MouldSize = new(58f, 9f);
        internal static readonly Vector3 MouldSpoonOffset = new(MouldCenter.x - WaxFluidSimulation.PourRimTargetX, 0f, MouldCenter.z);
        internal static readonly Vector3 FurnaceSpoonOffset = new(-46f, 9f, 28f);

        internal static Vector3 FurnaceSpoonOffsetForSupportHeight(float supportHeightMm)
            => FurnaceSpoonOffsetForSupportHeight(FurnaceSidePosition, supportHeightMm);

        internal static Vector3 FurnaceSpoonOffsetForSupportHeight(Vector3 furnaceBasePosition, float supportHeightMm)
        {
            float restBowlBottomY = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonRestHeight;
            float supportWorldY = furnaceBasePosition.y + supportHeightMm;
            return new Vector3(furnaceBasePosition.x, supportWorldY - restBowlBottomY, furnaceBasePosition.z);
        }

        internal static Vector3 MouldSpoonOffsetForPosition(Vector3 mouldPosition)
            => new(mouldPosition.x - WaxFluidSimulation.PourRimTargetX, mouldPosition.y, mouldPosition.z);

        private static readonly Bounds DefaultWorkSurfaceBounds = new(new Vector3(0f, -1f, 0f), new Vector3(72f, 2f, 70f));
        private static readonly Bounds DefaultMouldBounds = new(new Vector3(0f, 0.1f, 0f), new Vector3(MouldSize.x, 0.2f, MouldSize.y));
        private static readonly Bounds DefaultTrayBounds = new(new Vector3(0f, 0.6f, 0f), new Vector3(16f, 1.2f, 16f));
        private static readonly Bounds DefaultResetBounds = new(new Vector3(0f, 0.7f, 0f), new Vector3(14f, 1.4f, 10f));
        private static readonly Bounds DefaultHeadStandBounds = new(new Vector3(0f, 4.5f, 0f), new Vector3(76f, 9f, 36f));
        internal const float FinishedTrayFloorThickness = 2f;
        private static readonly Bounds DefaultFinishedTrayBounds = new(new Vector3(0f, 2.5f, 0f), new Vector3(84f, 5f, 50f));
        private static readonly Bounds DefaultPlaceholderFurnaceBounds = new(new Vector3(0f, 5.55f, 0f), new Vector3(25f, 11.1f, 25f));

        private readonly GameObject root;
        private readonly WaxLayoutSnapshot activeLayout;
        private readonly (Renderer renderer, bool wasEnabled)[] hiddenMarkerRenderers;
        private readonly List<Material> ownedMaterials = new();

        private readonly Transform workSurfaceRoot;
        private readonly Transform marbleSlab;
        private readonly Transform siliconeMat;
        private readonly Transform mouldRoot;
        private readonly Transform trayRoot;
        private readonly Transform resetStationRoot;
        private readonly Transform headStandRoot;
        private readonly Transform finishedTrayRoot;
        private readonly GameObject plainRoomRoot;
        private readonly Transform roomModelHost;
        private readonly Transform floorTransform;
        private readonly Transform deskTopTransform;
        private readonly Transform deskLegTransform;
        private readonly GameObject zonePadsRoot;
        private readonly Transform matModelRoot;
        private GameObject loadedMatModel;
        private string appliedMatId;
        private bool matModelApplied;
        private readonly Transform furnaceRoot;
        private float furnaceFitScale = 1f;
        private readonly Transform playerAvatar;
        private Vector2? displayedPlayerPosition;
        private readonly Transform placeholderFurnaceRoot;
        private readonly Transform furnaceModelWrapper;
        private readonly Transform candleModelWrapper;
        private readonly GameObject candleFurnaceGroup;
        private readonly GameObject electricFurnaceGroup;
        private readonly Transform candleFlameRoot;
        private string appliedFurnaceModelKey;
        private bool furnaceModelApplied;
        private GameObject loadedFurnaceModel;
        private WaxSpoonSurface furnaceSurface;
        private WaxSpoonSurface seatedBowl;
        private float seatLiftMm;
        private GameObject loadedCandleModel;

        private readonly Material flameOuterMaterial;
        private readonly Material flameInnerMaterial;
        private readonly Material electricPlateMaterial;
        private readonly Material electricIndicatorMaterial;
        private readonly Material stampWoodMaterial;
        private readonly Material mouldCavityRimMaterial;
        private GameObject pressFrame;
        private GameObject mouldCavityRim;
        private string displayedMouldCavityId;

        internal string DisplayedMouldCavityId => displayedMouldCavityId;
        internal WaxMouldPlateDisplay MouldPlate { get; }
        internal Mesh MouldCavityRimMesh => mouldCavityRim != null ? mouldCavityRim.GetComponent<MeshFilter>()?.sharedMesh : null;

        private Transform stampHandleRoot;
        private MeshRenderer stampHeadRenderer;
        private Transform stampVisualRoot;
        private GameObject standardHandleGroup;
        private GameObject loadedStampHeadModel;
        private GameObject loadedStampHandleModel;
        private string appliedStampHeadKey;
        private bool stampHeadModelApplied;
        private string appliedStampHandleId;
        private bool stampHandleModelApplied;

        private WaxBaseKind? displayedBaseKind;
        private (WaxFurnace furnace, bool heating)? displayedFurnaceState;

        internal bool HasLoadedMatModel => loadedMatModel != null;
        internal bool ShowsStandardWorkSurfaces => marbleSlab.gameObject.activeSelf && siliconeMat.gameObject.activeSelf;
        internal bool HasLoadedStampHeadModel => loadedStampHeadModel != null;
        internal bool ShowsPlaceholderStampHead => stampHeadRenderer != null && stampHeadRenderer.enabled;
        internal Vector3 LoadedStampHeadLocalScale => loadedStampHeadModel != null ? loadedStampHeadModel.transform.localScale : Vector3.zero;
        internal float StampHandleMountLocalY => stampHandleRoot != null ? stampHandleRoot.localPosition.y : 0f;
        internal bool HasLoadedFurnaceModel => loadedFurnaceModel != null;
        internal WaxSpoonSurface FurnaceSurface => furnaceSurface;
        internal bool ShowsPlaceholderFurnace => placeholderFurnaceRoot.gameObject.activeSelf;
        internal Vector3 FurnaceModelWrapperLocalScale => furnaceModelWrapper.localScale;
        internal Vector3 CandleModelWrapperLocalScale => candleModelWrapper.localScale;
        internal Vector3 FurnaceModelWrapperLocalPosition => furnaceModelWrapper.localPosition;
        internal Vector3 CandleModelWrapperLocalPosition => candleModelWrapper.localPosition;
        internal Vector3 LoadedFurnaceLossyScale => loadedFurnaceModel != null ? loadedFurnaceModel.transform.lossyScale : Vector3.zero;
        internal Vector3 LoadedCandleLossyScale => loadedCandleModel != null ? loadedCandleModel.transform.lossyScale : Vector3.zero;
        internal bool ZonesVisible => zonePadsRoot != null && zonePadsRoot.activeSelf;
        internal bool PlayerAvatarVisible => playerAvatar != null && playerAvatar.gameObject.activeSelf;
        internal Vector3 DeskScaleMm => deskTopTransform.localScale;
        internal float DeskTopWorldY => root.transform.TransformPoint(
            deskTopTransform.localPosition + Vector3.up * (deskTopTransform.localScale.y * 0.5f)).y;
        internal GameObject PlainRoomFallbackRoot => plainRoomRoot;
        internal Transform RoomModelHost => roomModelHost;
        internal bool HasLoadedRoomKit => WaxRoomKitModels.HasValidVisualRoot(roomModelHost, WaxRoomLayout.WorkshopRoomModelRootName);
        internal bool ShowsPlainRoomFallback => plainRoomRoot != null && plainRoomRoot.activeSelf;
        internal Task<bool> ApplyRoomKitAsync(
            CancellationToken cancellationToken = default,
            Func<string, Task<GltfImport>> loader = null)
            => WaxRoomKitModels.ApplyWorkshopRoomAsync(roomModelHost, plainRoomRoot, cancellationToken, loader);
        internal float FloorWorldY => root.transform.TransformPoint(
            floorTransform.localPosition + Vector3.up * (floorTransform.localScale.y * 0.5f)).y;
        internal float DeskLegBottomWorldY => root.transform.TransformPoint(
            deskLegTransform.localPosition - Vector3.up * (deskLegTransform.localScale.y * 0.5f)).y;
        internal float DeskLegTopWorldY => root.transform.TransformPoint(
            deskLegTransform.localPosition + Vector3.up * (deskLegTransform.localScale.y * 0.5f)).y;
        internal WaxLayoutSnapshot ActiveLayout => activeLayout;
        internal float FurnaceFitScale => furnaceFitScale;
        internal Vector3 ActiveFurnacePosition => activeLayout.FurnacePosition;
        internal Vector3 ActiveMouldCenter => activeLayout.MouldPosition;
        internal Vector3 ActiveWorkMatCenter => activeLayout.WorkMatCenter;
        internal Vector3 MouldRootLocalPosition => mouldRoot.localPosition;
        internal Vector3 MouldRootLocalScale => mouldRoot.localScale;
        internal Vector3 TrayRootLocalPosition => trayRoot.localPosition;
        internal Vector3 TrayRootLocalScale => trayRoot.localScale;
        internal Vector3 ResetStationRootLocalPosition => resetStationRoot.localPosition;
        internal Vector3 ResetStationRootLocalScale => resetStationRoot.localScale;
        internal Vector3 HeadStandRootLocalPosition => headStandRoot.localPosition;
        internal Vector3 HeadStandRootLocalScale => headStandRoot.localScale;
        internal Vector3 FinishedTrayRootLocalPosition => finishedTrayRoot.localPosition;
        internal Vector3 FinishedTrayRootLocalScale => finishedTrayRoot.localScale;
        internal Vector3 FinishedTrayPieceWorldPosition => root.transform.TransformPoint(FinishedTrayPiecePlacementPosition(activeLayout));

        internal static Vector3 FinishedTrayPiecePlacementPosition(WaxLayoutSnapshot layout)
        {
            WaxLayoutSnapshot resolved = layout ?? WaxLayoutSnapshot.Default;
            if (resolved.FinishedTray.HasMarker && resolved.FinishedTray.Box.IsValid)
            {
                WaxLayoutMarkerBox box = resolved.FinishedTray.Box;
                WaxLayoutBoxFit fit = WaxLayoutBoxFit.Compute(DefaultFinishedTrayBounds, box, WaxLayoutStation.FinishedTray);
                return new Vector3(box.Center.x, box.BottomY + FinishedTrayFloorThickness * fit.Scale, box.Center.z);
            }
            return resolved.FinishedTrayPosition + Vector3.up * FinishedTrayFloorThickness;
        }
        internal Vector3 WorkSurfaceRootLocalPosition => workSurfaceRoot.localPosition;
        internal Vector3 WorkSurfaceRootLocalScale => workSurfaceRoot.localScale;
        internal Vector3 MatModelRootLocalPosition => matModelRoot.localPosition;
        internal Vector3 MatModelRootLocalScale => matModelRoot.localScale;
        internal Vector3 FurnaceLocalScale => furnaceRoot.localScale;
        internal float ActiveWorkSurfaceTopWorldY
        {
            get
            {
                Transform active = displayedBaseKind == WaxBaseKind.SiliconeMat ? siliconeMat : marbleSlab;
                return active.TransformPoint(Vector3.up * 0.5f).y;
            }
        }

        internal WaxWorkbenchStage(Transform parent, Shader litShader)
            : this(
                parent,
                litShader,
                Application.isPlaying ? WaxLayoutMarkers.ResolveFromScene(parent) : WaxLayoutSnapshot.Default,
                hideMarkerRenderers: Application.isPlaying)
        {
        }

        internal WaxWorkbenchStage(
            Transform parent,
            Shader litShader,
            WaxLayoutSnapshot layout,
            bool hideMarkerRenderers = false)
        {
            activeLayout = layout ?? WaxLayoutSnapshot.Default;
            if (hideMarkerRenderers)
            {
                var toHide = new HashSet<Renderer>();
                for (int i = 0; i < activeLayout.MarkerRenderers.Length; i++)
                {
                    Renderer r = activeLayout.MarkerRenderers[i];
                    if (r != null) toHide.Add(r);
                }
                Renderer[] referenceRenderers = WaxLayoutMarkers.CollectEditorReferenceRenderers(parent);
                for (int i = 0; i < referenceRenderers.Length; i++)
                {
                    Renderer r = referenceRenderers[i];
                    if (r != null) toHide.Add(r);
                }

                if (toHide.Count > 0)
                {
                    hiddenMarkerRenderers = new (Renderer, bool)[toHide.Count];
                    int idx = 0;
                    foreach (Renderer r in toHide)
                    {
                        hiddenMarkerRenderers[idx++] = (r, r.enabled);
                        r.enabled = false;
                    }
                }
                else
                {
                    hiddenMarkerRenderers = Array.Empty<(Renderer, bool)>();
                }
            }
            else
            {
                hiddenMarkerRenderers = Array.Empty<(Renderer, bool)>();
            }

            root = new GameObject("作業台の仮モデル");
            root.transform.SetParent(parent, false);

            Material deskMaterial = CreateLitMaterial(litShader, new Color(0.26f, 0.17f, 0.11f), 0.22f, 0.0f);
            Material marbleMaterial = CreateLitMaterial(litShader, new Color(0.76f, 0.77f, 0.75f), 0.55f, 0.03f);
            Material siliconeMaterial = CreateLitMaterial(litShader, new Color(0.20f, 0.44f, 0.44f), 0.15f, 0.0f);
            Material furnaceWoodMaterial = CreateLitMaterial(litShader, new Color(0.44f, 0.28f, 0.16f), 0.30f, 0.0f);
            Material furnaceBrassMaterial = CreateLitMaterial(litShader, new Color(0.78f, 0.56f, 0.24f), 0.55f, 0.55f);
            Material candleCupMaterial = CreateLitMaterial(litShader, new Color(0.72f, 0.75f, 0.78f), 0.65f, 0.75f);
            Material candleWaxMaterial = CreateLitMaterial(litShader, new Color(0.93f, 0.89f, 0.78f), 0.25f, 0.0f);
            Material wickMaterial = CreateLitMaterial(litShader, new Color(0.12f, 0.11f, 0.10f), 0.10f, 0.0f);
            flameOuterMaterial = CreateLitMaterial(litShader, new Color(1.00f, 0.52f, 0.12f), 0.20f, 0.0f, enableEmission: true);
            flameInnerMaterial = CreateLitMaterial(litShader, new Color(1.00f, 0.92f, 0.55f), 0.20f, 0.0f, enableEmission: true);

            Material electricBodyMaterial = CreateLitMaterial(litShader, new Color(0.18f, 0.20f, 0.23f), 0.35f, 0.25f);
            electricPlateMaterial = CreateLitMaterial(litShader, new Color(0.24f, 0.23f, 0.23f), 0.35f, 0.35f, enableEmission: true);
            electricIndicatorMaterial = CreateLitMaterial(litShader, new Color(0.32f, 0.34f, 0.36f), 0.40f, 0.10f, enableEmission: true);
            stampWoodMaterial = CreateLitMaterial(litShader, new Color(0.38f, 0.17f, 0.11f), 0.45f, 0.0f);
            mouldCavityRimMaterial = CreateLitMaterial(litShader, new Color(0.45f, 0.42f, 0.39f), 0.35f, 0.45f);

            // Plain room shell (floor, 4 walls, ceiling) providing real-world scale reference and GLB fallback.
            (plainRoomRoot, floorTransform) = BuildPlainRoom(root.transform, litShader);
            roomModelHost = new GameObject("工房部屋ルート").transform;
            roomModelHost.SetParent(root.transform, false);

            // Real-size workbench desk (1050 x 580 x 750 mm); top face aligns exactly with DeskTopY (-2 mm).
            (deskTopTransform, deskLegTransform) = BuildRealSizeDesk(root.transform, deskMaterial, furnaceWoodMaterial);

            // Work surfaces: active surface top is maintained at exact y = 0 mm when no marker overrides WorkMat.
            workSurfaceRoot = new GameObject("作業面ルート").transform;
            workSurfaceRoot.SetParent(root.transform, false);
            ApplyStationFit(workSurfaceRoot, WaxLayoutStation.WorkMat, activeLayout.WorkMat, DefaultWorkSurfaceBounds, Vector3.zero);
            siliconeMat = CreateProp("シリコンマット", PrimitiveType.Cube, siliconeMaterial, workSurfaceRoot).transform;
            marbleSlab = CreateProp("大理石", PrimitiveType.Cube, marbleMaterial, workSurfaceRoot).transform;

            matModelRoot = new GameObject("マットモデル").transform;
            matModelRoot.SetParent(root.transform, false);
            matModelRoot.localPosition = Vector3.zero;
            matModelRoot.localRotation = Quaternion.identity;
            matModelRoot.localScale = Vector3.one;

            mouldRoot = new GameObject("型ルート").transform;
            mouldRoot.SetParent(root.transform, false);
            ApplyStationFit(mouldRoot, WaxLayoutStation.MouldPlate, activeLayout.MouldPlate, DefaultMouldBounds, MouldCenter);
            MouldPlate = new WaxMouldPlateDisplay(root.transform, ActiveMouldCenter);
            GameObject mould = CreateProp("型", PrimitiveType.Cube, electricPlateMaterial, mouldRoot);
            mould.transform.localPosition = Vector3.up * 0.1f;
            mould.transform.localScale = new Vector3(MouldSize.x, 0.2f, MouldSize.y);

            Material trayPropMaterial = CreateLitMaterial(litShader, new Color(0.66f, 0.62f, 0.54f), 0.42f, 0.20f);
            trayRoot = new GameObject("ワックス皿ルート").transform;
            trayRoot.SetParent(root.transform, false);
            ApplyStationFit(trayRoot, WaxLayoutStation.WaxTray, activeLayout.WaxTray, DefaultTrayBounds, TrayPosition);
            GameObject trayProp = CreateProp("ワックス皿", PrimitiveType.Cylinder, trayPropMaterial, trayRoot);
            trayProp.transform.localPosition = Vector3.up * 0.6f;
            trayProp.transform.localScale = new Vector3(16f, 0.6f, 16f);

            Material resetPropMaterial = CreateLitMaterial(litShader, new Color(0.42f, 0.24f, 0.22f), 0.28f, 0.10f);
            resetStationRoot = new GameObject("リセット台ルート").transform;
            resetStationRoot.SetParent(root.transform, false);
            ApplyStationFit(resetStationRoot, WaxLayoutStation.ResetStation, activeLayout.ResetStation, DefaultResetBounds, ResetStationPosition);
            GameObject resetProp = CreateProp("リセット台", PrimitiveType.Cube, resetPropMaterial, resetStationRoot);
            resetProp.transform.localPosition = Vector3.up * 0.7f;
            resetProp.transform.localScale = new Vector3(14f, 1.4f, 10f);

            headStandRoot = BuildHeadStand(root.transform, furnaceWoodMaterial, furnaceBrassMaterial);
            ApplyStationFit(headStandRoot, WaxLayoutStation.HeadStand, activeLayout.HeadStand, DefaultHeadStandBounds, HeadStandPosition);
            finishedTrayRoot = BuildFinishedTray(root.transform, trayPropMaterial);
            ApplyStationFit(finishedTrayRoot, WaxLayoutStation.FinishedTray, activeLayout.FinishedTray, DefaultFinishedTrayBounds, FinishedTrayPosition);

            // Furnace & candle assembly.
            furnaceRoot = new GameObject("炉").transform;
            furnaceRoot.SetParent(root.transform, false);
            furnaceRoot.localPosition = activeLayout.Furnace.HasMarker
                ? activeLayout.Furnace.Box.BottomCenter
                : FurnaceSidePosition;
            furnaceRoot.localScale = Vector3.one;

            placeholderFurnaceRoot = new GameObject("仮炉").transform;
            placeholderFurnaceRoot.SetParent(furnaceRoot, false);
            placeholderFurnaceRoot.localScale = new Vector3(1f, 1.85f, 1f);

            candleFurnaceGroup = BuildCandleFurnace(
                placeholderFurnaceRoot, furnaceWoodMaterial, furnaceBrassMaterial,
                candleCupMaterial, candleWaxMaterial, wickMaterial,
                out candleFlameRoot);
            electricFurnaceGroup = BuildElectricFurnace(
                placeholderFurnaceRoot, electricBodyMaterial, electricPlateMaterial, electricIndicatorMaterial);

            furnaceModelWrapper = new GameObject("炉モデルラッパー").transform;
            furnaceModelWrapper.SetParent(furnaceRoot, false);
            furnaceModelWrapper.localPosition = Vector3.zero;
            furnaceModelWrapper.localScale = Vector3.one * WaxFurnaceModelCatalog.EffectiveModelScale;

            candleModelWrapper = new GameObject("キャンドルラッパー").transform;
            candleModelWrapper.SetParent(furnaceRoot, false);
            candleModelWrapper.localPosition = Vector3.zero;
            candleModelWrapper.localScale = Vector3.one * WaxFurnaceModelCatalog.EffectiveModelScale;

            UpdateFurnacePlaceholderFit();

            // Zone floor pads (visual-only) and placeholder player avatar.
            zonePadsRoot = new GameObject("ゾーン表示（仮）");
            zonePadsRoot.transform.SetParent(root.transform, false);
            Material shopZoneMaterial = CreateLitMaterial(litShader, new Color(0.58f, 0.42f, 0.18f), 0.20f, 0.0f);
            Material displayZoneMaterial = CreateLitMaterial(litShader, new Color(0.38f, 0.34f, 0.56f), 0.20f, 0.0f);
            Material blendingZoneMaterial = CreateLitMaterial(litShader, new Color(0.26f, 0.48f, 0.32f), 0.20f, 0.0f);
            for (int i = 0; i < WaxPlayerZones.All.Length; i++)
            {
                WaxPlayerZone zone = WaxPlayerZones.All[i];
                Material zoneMaterial = zone.Screen switch
                {
                    WaxScreenId.Shop => shopZoneMaterial,
                    WaxScreenId.Display => displayZoneMaterial,
                    _ => blendingZoneMaterial,
                };
                GameObject pad = CreateProp($"{zone.Name}ゾーン（仮）", PrimitiveType.Cube, zoneMaterial, zonePadsRoot.transform);
                pad.transform.localPosition = new Vector3(zone.Bounds.center.x, DeskTopY + 0.1f, zone.Bounds.center.y);
                pad.transform.localScale = new Vector3(zone.Bounds.width, 0.2f, zone.Bounds.height);
            }

            Material playerMaterial = CreateLitMaterial(litShader, new Color(0.28f, 0.56f, 0.86f), 0.35f, 0.05f);
            playerAvatar = CreateProp("プレイヤー（仮）", PrimitiveType.Capsule, playerMaterial, root.transform).transform;
            playerAvatar.localScale = new Vector3(7f, PlayerAvatarHalfHeight, 7f);
            UpdatePlayerAvatar(WaxPlayerMovement.DefaultPosition);

            Update(WaxBaseKind.Marble, WaxFurnace.Candle, heating: false);
        }

        internal void AttachStampHandle(Transform stampTransform, Material brassMaterial)
        {
            if (stampTransform == null || stampHandleRoot != null) return;

            stampHeadRenderer = stampTransform.GetComponent<MeshRenderer>();
            Vector3 parentScale = stampTransform.localScale;
            // PrimitiveType.Cylinder has height 2 in local space, so local y = -1 sits at the exact press-face center (0 mm).
            var visualRootObject = new GameObject("スタンプ見た目ルート");
            stampVisualRoot = visualRootObject.transform;
            stampVisualRoot.SetParent(stampTransform, false);
            stampVisualRoot.localPosition = new Vector3(0f, -1f, 0f);
            stampVisualRoot.localRotation = Quaternion.identity;
            stampVisualRoot.localScale = new Vector3(
                1f / Mathf.Max(1e-4f, parentScale.x),
                1f / Mathf.Max(1e-4f, parentScale.y),
                1f / Mathf.Max(1e-4f, parentScale.z));

            var handleObject = new GameObject("スタンプのハンドル");
            stampHandleRoot = handleObject.transform;
            stampHandleRoot.SetParent(stampVisualRoot, false);
            stampHandleRoot.localPosition = new Vector3(0f, WaxFluidSimulation.StampThickness, 0f);
            stampHandleRoot.localRotation = Quaternion.identity;
            stampHandleRoot.localScale = Vector3.one;

            standardHandleGroup = new GameObject("標準ハンドル");
            standardHandleGroup.transform.SetParent(stampHandleRoot, false);
            standardHandleGroup.transform.localPosition = Vector3.zero;
            standardHandleGroup.transform.localRotation = Quaternion.identity;
            standardHandleGroup.transform.localScale = Vector3.one;

            // Dimensions are in mm above the top face of the brass stamp head.
            GameObject flange = CreateProp("ハンドル座金", PrimitiveType.Cylinder, brassMaterial, standardHandleGroup.transform);
            flange.transform.localPosition = new Vector3(0f, 0.5f, 0f);
            flange.transform.localScale = new Vector3(10.2f, 0.5f, 10.2f);

            GameObject ferrule = CreateProp("ハンドル口金", PrimitiveType.Cylinder, brassMaterial, standardHandleGroup.transform);
            ferrule.transform.localPosition = new Vector3(0f, 1.8f, 0f);
            ferrule.transform.localScale = new Vector3(8.4f, 1.8f, 8.4f);

            GameObject neck = CreateProp("ハンドル首", PrimitiveType.Cylinder, stampWoodMaterial, standardHandleGroup.transform);
            neck.transform.localPosition = new Vector3(0f, 7.1f, 0f);
            neck.transform.localScale = new Vector3(6.6f, 3.5f, 6.6f);

            GameObject grip = CreateProp("ハンドル握り", PrimitiveType.Cylinder, stampWoodMaterial, standardHandleGroup.transform);
            grip.transform.localPosition = new Vector3(0f, 17.6f, 0f);
            grip.transform.localScale = new Vector3(11.8f, 7.0f, 11.8f);

            GameObject pommel = CreateProp("ハンドル頭部", PrimitiveType.Sphere, stampWoodMaterial, standardHandleGroup.transform);
            pommel.transform.localPosition = new Vector3(0f, 26.2f, 0f);
            pommel.transform.localScale = new Vector3(13.0f, 10.6f, 13.0f);
        }

        internal void ApplyStampHeadVisual(WaxHeadHeldVisual visual)
            => ApplyStampHeadModel(visual.Model, visual.ScaleFactor);

        internal void ApplyStampHeadModel(WaxHeadModelDefinition model, float scaleFactor = 1f)
        {
            if (stampVisualRoot == null || stampHandleRoot == null) return;
            float effectiveScale = scaleFactor > 0f && float.IsFinite(scaleFactor) ? scaleFactor : 1f;
            string headKey = model == null ? null : $"{model.HeadId}|{model.ResourcePath}|{effectiveScale:R}";
            if (stampHeadModelApplied && appliedStampHeadKey == headKey) return;

            if (loadedStampHeadModel != null)
            {
                loadedStampHeadModel.SetActive(false);
                CoreUtils.Destroy(loadedStampHeadModel);
                loadedStampHeadModel = null;
            }

            appliedStampHeadKey = headKey;
            stampHeadModelApplied = true;
            if (model != null)
            {
                loadedStampHeadModel = TryInstantiateStampModel(
                    model.ResourcePath, stampVisualRoot, model.OffsetMm, model.Rotation, model.HeadId, effectiveScale);
            }

            bool usingModelHead = loadedStampHeadModel != null;
            if (stampHeadRenderer != null) stampHeadRenderer.enabled = !usingModelHead;
            stampHandleRoot.localPosition = new Vector3(
                0f, usingModelHead ? model.HandleMountHeightMm * effectiveScale : WaxFluidSimulation.StampThickness, 0f);
        }

        internal void ApplyStampHandleModel(WaxHandleModelDefinition model)
        {
            if (stampHandleRoot == null || standardHandleGroup == null) return;
            model ??= WaxHandleModelCatalog.Default;
            if (stampHandleModelApplied && appliedStampHandleId == model.Id) return;

            if (loadedStampHandleModel != null)
            {
                loadedStampHandleModel.SetActive(false);
                CoreUtils.Destroy(loadedStampHandleModel);
                loadedStampHandleModel = null;
            }

            appliedStampHandleId = model.Id;
            stampHandleModelApplied = true;
            if (model != WaxHandleModelCatalog.Default)
            {
                loadedStampHandleModel = TryInstantiateStampModel(
                    model.ResourcePath, stampHandleRoot, model.OffsetMm, model.Rotation, model.Id);
            }

            standardHandleGroup.SetActive(loadedStampHandleModel == null);
        }

        internal void ApplyMatModel(WaxMatModelDefinition model)
        {
            model ??= WaxMatModelCatalog.Default;
            if (matModelApplied && appliedMatId == model.Id) return;

            if (loadedMatModel != null)
            {
                loadedMatModel.SetActive(false);
                CoreUtils.Destroy(loadedMatModel);
                loadedMatModel = null;
            }

            appliedMatId = model.Id;
            matModelApplied = true;
            matModelRoot.localPosition = Vector3.zero;
            matModelRoot.localRotation = Quaternion.identity;
            matModelRoot.localScale = Vector3.one;
            if (model != WaxMatModelCatalog.Default)
            {
                loadedMatModel = TryInstantiateMatModel(model, matModelRoot);
                if (loadedMatModel != null && activeLayout.WorkMat.HasMarker)
                {
                    Bounds rawBounds = WaxLayoutMarkers.MeasureLocalBounds(loadedMatModel.transform, matModelRoot);
                    WaxLayoutBoxFit fit = WaxLayoutBoxFit.Compute(rawBounds, activeLayout.WorkMat.Box, WaxLayoutStation.WorkMat);
                    matModelRoot.localPosition = fit.Position;
                    matModelRoot.localScale = Vector3.one * fit.Scale;
                }
            }

            bool showStandardSurfaces = loadedMatModel == null;
            marbleSlab.gameObject.SetActive(showStandardSurfaces);
            siliconeMat.gameObject.SetActive(showStandardSurfaces);
        }

        private static GameObject TryInstantiatePropModel(
            string resourcePath,
            Transform parent,
            Vector3 localPosition,
            Quaternion rotation,
            Vector3 localScale,
            string objectName,
            string logPrefix,
            string fallbackDescription)
        {
            if (string.IsNullOrEmpty(resourcePath))
            {
                Debug.LogWarning($"{logPrefix} Resources パスが空のため{fallbackDescription}を表示します: {objectName}");
                return null;
            }

            GameObject instance = null;
            try
            {
                GameObject prefab = Resources.Load<GameObject>(resourcePath);
                if (prefab == null || prefab.GetComponentInChildren<MeshRenderer>() == null ||
                    prefab.GetComponentInChildren<MeshFilter>()?.sharedMesh == null)
                {
                    Debug.LogWarning($"{logPrefix} {resourcePath} を読み込めないため{fallbackDescription}を表示します。");
                    return null;
                }

                instance = UnityEngine.Object.Instantiate(prefab, parent, false);
                instance.name = objectName;
                instance.transform.SetLocalPositionAndRotation(localPosition, rotation);
                instance.transform.localScale = localScale;
                foreach (Collider collider in instance.GetComponentsInChildren<Collider>(includeInactive: true))
                    collider.enabled = false;
                return instance;
            }
            catch (Exception error)
            {
                if (instance != null)
                {
                    instance.SetActive(false);
                    CoreUtils.Destroy(instance);
                }
                Debug.LogWarning($"{logPrefix} {resourcePath} の読み込みに失敗したため{fallbackDescription}を表示します。{error.GetType().Name}: {error.Message}");
                return null;
            }
        }

        private static GameObject TryInstantiateMatModel(WaxMatModelDefinition model, Transform parent)
            => TryInstantiatePropModel(
                model.ResourcePath,
                parent,
                model.OffsetMm,
                model.Rotation,
                Vector3.one * 1000f,
                model.Id,
                "[マットモデル]",
                "標準の作業台");

        private static GameObject TryInstantiateStampModel(string resourcePath, Transform parent,
            Vector3 offsetMm, Quaternion rotation, string label, float scaleFactor = 1f)
            => TryInstantiatePropModel(
                resourcePath,
                parent,
                offsetMm * scaleFactor,
                rotation,
                Vector3.one * (WaxHeadModelCatalog.ModelScale * scaleFactor),
                label,
                "[押印モデル]",
                "標準形状");

        internal void Update(WaxBaseKind baseKind, WaxFurnace furnace, bool heating)
        {
            if (displayedBaseKind != baseKind)
            {
                displayedBaseKind = baseKind;
                if (baseKind == WaxBaseKind.Marble)
                {
                    // Active marble top = y 0.0 mm; silicone mat sits directly beneath as desk underlay.
                    marbleSlab.localPosition = new Vector3(0f, -0.5f, 0f);
                    marbleSlab.localScale = new Vector3(62f, 1.0f, 62f);
                    siliconeMat.localPosition = new Vector3(0f, -1.5f, 0f);
                    siliconeMat.localScale = new Vector3(72f, 1.0f, 70f);
                }
                else
                {
                    // Active silicone mat top = y 0.0 mm; marble slab rests behind the mat outside the wax domain.
                    siliconeMat.localPosition = new Vector3(0f, -1.0f, 0f);
                    siliconeMat.localScale = new Vector3(72f, 2.0f, 70f);
                    marbleSlab.localPosition = new Vector3(-14f, -1.5f, 60f);
                    marbleSlab.localScale = new Vector3(44f, 1.0f, 44f);
                }
            }

            var furnaceState = (furnace, heating);
            if (displayedFurnaceState != furnaceState)
            {
                displayedFurnaceState = furnaceState;
                bool isCandle = furnace == WaxFurnace.Candle;
                candleFurnaceGroup.SetActive(isCandle);
                electricFurnaceGroup.SetActive(!isCandle);

                if (isCandle)
                {
                    candleFlameRoot.localScale = heating
                        ? Vector3.one
                        : new Vector3(0.58f, 0.55f, 0.58f);
                    flameOuterMaterial.SetColor(EmissionColorId, heating
                        ? new Color(1.8f, 0.72f, 0.08f)
                        : new Color(0.75f, 0.30f, 0.04f));
                    flameInnerMaterial.SetColor(EmissionColorId, heating
                        ? new Color(2.2f, 1.85f, 0.75f)
                        : new Color(0.95f, 0.80f, 0.30f));
                }
                else
                {
                    electricPlateMaterial.SetColor(BaseColorId, heating
                        ? new Color(0.92f, 0.30f, 0.10f)
                        : new Color(0.24f, 0.23f, 0.23f));
                    electricPlateMaterial.SetColor(EmissionColorId, heating
                        ? new Color(1.5f, 0.40f, 0.08f)
                        : Color.black);
                    electricIndicatorMaterial.SetColor(BaseColorId, heating
                        ? new Color(1.0f, 0.36f, 0.12f)
                        : new Color(0.32f, 0.34f, 0.36f));
                    electricIndicatorMaterial.SetColor(EmissionColorId, heating
                        ? new Color(1.4f, 0.35f, 0.05f)
                        : Color.black);
                }
            }
        }

        internal void UpdatePlayerAvatar(Vector2 positionXZ)
        {
            if (displayedPlayerPosition == positionXZ) return;
            displayedPlayerPosition = positionXZ;
            playerAvatar.localPosition = new Vector3(positionXZ.x, DeskTopY + PlayerAvatarHalfHeight, positionXZ.y);
        }

        internal void SetPlayerAvatarVisible(bool visible)
        {
            if (playerAvatar != null && playerAvatar.gameObject.activeSelf != visible)
                playerAvatar.gameObject.SetActive(visible);
        }

        internal void SetZonesVisible(bool visible)
        {
            if (zonePadsRoot != null && zonePadsRoot.activeSelf != visible)
                zonePadsRoot.SetActive(visible);
        }

        internal Vector3 PlayerLabelPosition => root.transform.TransformPoint(
            new Vector3(playerAvatar.localPosition.x, DeskTopY + PlayerAvatarHalfHeight * 2f + 2f, playerAvatar.localPosition.z));

        internal Vector3 ZoneLabelPosition(WaxPlayerZone zone) => root.transform.TransformPoint(
            new Vector3(zone.Bounds.center.x, DeskTopY + 1.5f, zone.Bounds.center.y));

        internal Vector3 FurnaceLabelPosition => activeLayout.Furnace.HasMarker
            ? root.transform.TransformPoint(new Vector3(activeLayout.Furnace.Box.Center.x, activeLayout.Furnace.Box.BottomY + 10.5f * furnaceFitScale, activeLayout.Furnace.Box.Center.z))
            : root.transform.TransformPoint(new Vector3(-42f, 8.5f, 24f));
        internal Vector3 TrayLabelPosition => activeLayout.WaxTray.HasMarker
            ? root.transform.TransformPoint(activeLayout.WaxTray.Box.BottomCenter + Vector3.up * 2.5f)
            : root.transform.TransformPoint(TrayPosition + Vector3.up * 2.5f);
        internal Vector3 ResetStationLabelPosition => activeLayout.ResetStation.HasMarker
            ? root.transform.TransformPoint(activeLayout.ResetStation.Box.BottomCenter + Vector3.up * 2.5f)
            : root.transform.TransformPoint(ResetStationPosition + Vector3.up * 2.5f);
        internal Vector3 HeadStandLabelPosition => activeLayout.HeadStand.HasMarker
            ? root.transform.TransformPoint(activeLayout.HeadStand.Box.BottomCenter + Vector3.up * (activeLayout.HeadStand.Box.Size.y + 1f))
            : root.transform.TransformPoint(HeadStandPosition + Vector3.up * 10f);
        internal Vector3 FinishedTrayLabelPosition => activeLayout.FinishedTray.HasMarker
            ? root.transform.TransformPoint(activeLayout.FinishedTray.Box.BottomCenter + Vector3.up * (activeLayout.FinishedTray.Box.Size.y + 1f))
            : root.transform.TransformPoint(FinishedTrayPosition + Vector3.up * 6f);
        internal Vector3 MouldLabelPosition => root.transform.TransformPoint(ActiveMouldCenter + Vector3.up * 1.5f);

        private Bounds MakeWorldBounds(Vector3 localCenter, Vector3 localSize)
            => new(root.transform.TransformPoint(localCenter), Vector3.Scale(localSize, root.transform.lossyScale));

        internal Bounds TrayWorldBounds => activeLayout.WaxTray.HasMarker
            ? MakeWorldBounds(activeLayout.WaxTray.Box.Center + Vector3.up * 1.5f, Vector3.Max(activeLayout.WaxTray.Box.Size, new Vector3(22f, 6f, 22f)))
            : MakeWorldBounds(TrayPosition + Vector3.up * 1.5f, new Vector3(22f, 6f, 22f));
        internal Bounds ResetStationWorldBounds => activeLayout.ResetStation.HasMarker
            ? MakeWorldBounds(activeLayout.ResetStation.Box.Center + Vector3.up * 1.5f, Vector3.Max(activeLayout.ResetStation.Box.Size, new Vector3(20f, 6f, 16f)))
            : MakeWorldBounds(ResetStationPosition + Vector3.up * 1.5f, new Vector3(20f, 6f, 16f));
        internal Bounds ActiveWorkMatWorldBounds => activeLayout.WorkMat.HasMarker
            ? MakeWorldBounds(activeLayout.WorkMat.Box.Center, Vector3.Max(activeLayout.WorkMat.Box.Size, new Vector3(62f, 2.5f, 62f)))
            : (displayedBaseKind == WaxBaseKind.SiliconeMat
                ? MakeWorldBounds(new Vector3(0f, -0.5f, 0f), new Vector3(72f, 2.5f, 70f))
                : MakeWorldBounds(new Vector3(0f, -0.5f, 0f), new Vector3(62f, 2f, 62f)));
        internal Bounds FurnaceWorldBounds => activeLayout.Furnace.HasMarker
            ? MakeWorldBounds(activeLayout.Furnace.Box.Center, activeLayout.Furnace.Box.Size)
            : MakeWorldBounds(FurnaceSidePosition + Vector3.up * 9f, new Vector3(26f, 20f, 26f));

        internal Vector3 FurnaceLocalPosition => furnaceRoot.localPosition;

        internal string FurnaceLabelText
        {
            get
            {
                if (displayedFurnaceState is not { } state) return "ろうそく炉・キャンドル（100℃）";
                if (state.furnace == WaxFurnace.Candle)
                    return state.heating ? "ろうそく炉・キャンドル（加熱中 100℃）" : "ろうそく炉・キャンドル（100℃）";
                return state.heating ? "電気炉（加熱中）" : "電気炉";
            }
        }

        internal Vector3 ActiveSurfaceLabelPosition => root.transform.TransformPoint(
            new Vector3(ActiveWorkMatCenter.x + 26f, 0.5f, ActiveWorkMatCenter.z - 14f));

        internal string ActiveSurfaceLabelText => displayedBaseKind == WaxBaseKind.SiliconeMat
            ? "シリコンマット（作業面）"
            : "大理石（作業面）";

        internal Vector3 SecondarySurfaceLabelPosition => displayedBaseKind == WaxBaseKind.SiliconeMat
            ? root.transform.TransformPoint(new Vector3(ActiveWorkMatCenter.x - 14f, -0.5f, ActiveWorkMatCenter.z + 44f))
            : root.transform.TransformPoint(new Vector3(ActiveWorkMatCenter.x + 16f, -0.8f, ActiveWorkMatCenter.z - 32.5f));

        internal string SecondarySurfaceLabelText => displayedBaseKind == WaxBaseKind.SiliconeMat
            ? "大理石（待機）"
            : "シリコンマット（下敷き）";

        internal bool TryGetStampHandleLabelPosition(out Vector3 worldPosition)
        {
            if (stampHandleRoot == null)
            {
                worldPosition = default;
                return false;
            }
            worldPosition = stampHandleRoot.TransformPoint(new Vector3(0f, 6f, 0f));
            return true;
        }

        internal float SpoonSeatLift(WaxFurnaceModelDefinition model, WaxSpoonSurface bowl)
        {
            if (loadedFurnaceModel == null) return 0f;
            if (furnaceSurface == null)
            {
                furnaceSurface = WaxSpoonSurface.Measure(root.transform, loadedFurnaceModel, furnaceRoot.localPosition);
                if (loadedCandleModel != null)
                    furnaceSurface.Add(root.transform, loadedCandleModel, furnaceRoot.localPosition);
            }
            if (seatedBowl != bowl)
            {
                // 支持高は内底の基準。表示倍率・箱フィット適用後の炉と外底が重なる分だけ持ち上げる。
                float originY = WaxFurnaceModelCatalog.EffectiveSupportHeightMm(model) * furnaceFitScale
                    - WaxFluidSimulation.SpoonBaseHeight;
                float overlap = bowl.MaximumOverlap(furnaceSurface, originY);
                seatLiftMm = overlap > 0f ? overlap + 0.05f : 0f;
                seatedBowl = bowl;
            }
            return seatLiftMm;
        }

        internal void ApplyFurnaceModel(WaxFurnaceModelDefinition model)
        {
            model ??= WaxFurnaceModelCatalog.Default;
            if (furnaceModelApplied && appliedFurnaceModelKey == model.ModelKey) return;
            furnaceSurface = null;
            seatedBowl = null;

            if (loadedFurnaceModel != null)
            {
                CoreUtils.Destroy(loadedFurnaceModel);
                loadedFurnaceModel = null;
            }
            if (loadedCandleModel != null)
            {
                CoreUtils.Destroy(loadedCandleModel);
                loadedCandleModel = null;
            }

            appliedFurnaceModelKey = model.ModelKey;
            furnaceModelApplied = true;

            furnaceModelWrapper.localPosition = model.ModelOffsetMm * WaxFurnaceModelCatalog.DisplayScale;
            furnaceModelWrapper.localRotation = Quaternion.Euler(0f, model.ModelYawDegrees, 0f);
            furnaceModelWrapper.localScale = Vector3.one * WaxFurnaceModelCatalog.EffectiveModelScale;
            loadedFurnaceModel = TryInstantiateFurnaceAsset(model.ResourcePath, furnaceModelWrapper, model.ModelKey);
            placeholderFurnaceRoot.gameObject.SetActive(loadedFurnaceModel == null);
            if (loadedFurnaceModel != null)
            {
                if (activeLayout.Furnace.HasMarker)
                {
                    Bounds rawBoundsMm = MeasureFurnaceRawBoundsMm(loadedFurnaceModel.transform, model);
                    WaxLayoutBoxFit fit = WaxLayoutBoxFit.Compute(rawBoundsMm, activeLayout.Furnace.Box, WaxLayoutStation.Furnace);
                    furnaceFitScale = fit.Scale;
                    furnaceRoot.localPosition = activeLayout.Furnace.Box.BottomCenter;
                    furnaceRoot.localScale = Vector3.one * furnaceFitScale;
                    furnaceModelWrapper.localPosition = model.ModelOffsetMm * WaxFurnaceModelCatalog.DisplayScale
                        + Vector3.up * (-rawBoundsMm.min.y * WaxFurnaceModelCatalog.DisplayScale);
                }
                else
                {
                    furnaceFitScale = 1f;
                    furnaceRoot.localPosition = FurnaceSidePosition;
                    furnaceRoot.localScale = Vector3.one;
                }
            }
            else
            {
                UpdateFurnacePlaceholderFit();
            }
            if (loadedFurnaceModel != null && model.HasCandle)
            {
                candleModelWrapper.localPosition = model.CandleOffsetMm * WaxFurnaceModelCatalog.DisplayScale;
                candleModelWrapper.localScale = Vector3.one * WaxFurnaceModelCatalog.EffectiveModelScale;
                loadedCandleModel = TryInstantiateFurnaceAsset(
                    WaxFurnaceModelCatalog.CandleResourcePath, candleModelWrapper, "tea-light");
            }
            else
            {
                candleModelWrapper.localPosition = Vector3.zero;
            }
        }

        private void UpdateFurnacePlaceholderFit()
        {
            if (activeLayout.Furnace.HasMarker)
            {
                WaxLayoutBoxFit fit = WaxLayoutBoxFit.Compute(DefaultPlaceholderFurnaceBounds, activeLayout.Furnace.Box, WaxLayoutStation.Furnace);
                furnaceFitScale = fit.Scale;
                furnaceRoot.localPosition = activeLayout.Furnace.Box.BottomCenter;
                furnaceRoot.localScale = Vector3.one * furnaceFitScale;
            }
            else
            {
                furnaceFitScale = 1f;
                furnaceRoot.localPosition = FurnaceSidePosition;
                furnaceRoot.localScale = Vector3.one;
            }
        }

        private static Bounds MeasureFurnaceRawBoundsMm(Transform instance, WaxFurnaceModelDefinition model)
        {
            // Measure in unscaled ModelScale (=1000) space with ModelYawDegrees applied, so DisplayScale (=0.75) applies inside the box fit.
            Bounds localBounds = WaxLayoutMarkers.MeasureLocalBounds(instance, instance, includeInactive: true);
            Quaternion yaw = Quaternion.Euler(0f, model.ModelYawDegrees, 0f);
            Vector3 min = localBounds.min;
            Vector3 max = localBounds.max;
            bool has = false;
            Bounds rawMm = default;
            for (int ix = 0; ix <= 1; ix++)
            {
                float x = ix == 0 ? min.x : max.x;
                for (int iy = 0; iy <= 1; iy++)
                {
                    float y = iy == 0 ? min.y : max.y;
                    for (int iz = 0; iz <= 1; iz++)
                    {
                        float z = iz == 0 ? min.z : max.z;
                        Vector3 p = yaw * (new Vector3(x, y, z) * WaxFurnaceModelCatalog.ModelScale);
                        if (!has)
                        {
                            rawMm = new Bounds(p, Vector3.zero);
                            has = true;
                        }
                        else
                        {
                            rawMm.Encapsulate(p);
                        }
                    }
                }
            }
            return has ? rawMm : new Bounds(Vector3.zero, Vector3.zero);
        }

        private static void ApplyStationFit(
            Transform stationRoot,
            WaxLayoutStation station,
            WaxLayoutStationPlacement placement,
            Bounds defaultBounds,
            Vector3 fallbackPosition)
        {
            if (placement.HasMarker)
            {
                WaxLayoutBoxFit fit = WaxLayoutBoxFit.Compute(defaultBounds, placement.Box, station);
                stationRoot.localPosition = fit.Position;
                stationRoot.localScale = Vector3.one * fit.Scale;
            }
            else
            {
                stationRoot.localPosition = fallbackPosition;
                stationRoot.localScale = Vector3.one;
            }
        }

        private static GameObject TryInstantiateFurnaceAsset(string resourcePath, Transform parent, string label)
        {
            if (string.IsNullOrEmpty(resourcePath))
            {
                Debug.LogWarning($"[炉モデル] Resources パスが空のため読み込みをスキップしました: {label}");
                return null;
            }

            try
            {
                GameObject prefab = Resources.Load<GameObject>(resourcePath);
                if (prefab == null)
                {
                    Debug.LogWarning($"[炉モデル] Resources からモデルを読み込めませんでした（glTFast 未解決の可能性）: {resourcePath}");
                    return null;
                }

                GameObject instance = UnityEngine.Object.Instantiate(prefab, parent, false);
                instance.name = label;
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                instance.transform.localScale = Vector3.one;
                foreach (Collider collider in instance.GetComponentsInChildren<Collider>(includeInactive: true))
                    collider.enabled = false;
                return instance;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[炉モデル] モデルの読み込みに失敗したため表示なしで続行します ({resourcePath}): {error.GetType().Name}: {error.Message}");
                return null;
            }
        }

        internal void UpdateMouldCavity(string shapeId)
        {
            if (displayedMouldCavityId == shapeId && (mouldCavityRim != null) == !string.IsNullOrEmpty(shapeId))
                return;

            if (mouldCavityRim != null)
            {
                var filter = mouldCavityRim.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null) CoreUtils.Destroy(filter.sharedMesh);
                CoreUtils.Destroy(mouldCavityRim);
                mouldCavityRim = null;
            }
            displayedMouldCavityId = shapeId;
            if (string.IsNullOrEmpty(shapeId)) return;

            var cavity = WaxMouldCavity.Create(shapeId);
            Vector2[] inner;
            if (cavity.IsCircle)
            {
                const int segments = 48;
                inner = new Vector2[segments];
                for (int i = 0; i < segments; i++)
                {
                    float angle = 2f * Mathf.PI * i / segments;
                    inner[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * WaxMouldCavity.RadiusMm;
                }
            }
            else
            {
                inner = cavity.Vertices;
            }

            mouldCavityRim = new GameObject($"型の空洞枠（{shapeId}）", typeof(MeshFilter), typeof(MeshRenderer));
            mouldCavityRim.transform.SetParent(root.transform, false);
            mouldCavityRim.transform.localPosition = ActiveMouldCenter;
            mouldCavityRim.transform.localScale = mouldRoot.localScale;
            mouldCavityRim.GetComponent<MeshFilter>().sharedMesh = BuildHollowWallMesh(
                inner, 0.5f, 0.2f, WaxMouldCavity.WallHeightMm);
            mouldCavityRim.GetComponent<MeshRenderer>().sharedMaterial = mouldCavityRimMaterial;
        }

        internal void UpdatePressFrame(FrameDescriptor? frame)
        {
            if (!frame.HasValue)
            {
                if (pressFrame != null) pressFrame.SetActive(false);
                return;
            }
            if (pressFrame == null) pressFrame = CreatePressFrame();
            Vector2 center = frame.Value.CenterXZ;
            pressFrame.transform.localPosition = new Vector3(center.x, WaxEnvironmentLayout.WorkSurfaceY, center.y);
            pressFrame.SetActive(true);
        }

        private GameObject CreatePressFrame()
        {
            var ring = new GameObject("押印フレーム", typeof(MeshFilter), typeof(MeshRenderer));
            ring.transform.SetParent(root.transform, false);
            var inner = new Vector2[96];
            for (int i = 0; i < inner.Length; i++)
            {
                float angle = 2f * Mathf.PI * i / inner.Length;
                inner[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * FrameDescriptor.InnerRadiusMm;
            }
            var mesh = BuildHollowWallMesh(inner, FrameDescriptor.WallThicknessMm, 0f, FrameDescriptor.HeightMm);
            mesh.name = "press_frame";
            ring.GetComponent<MeshFilter>().sharedMesh = mesh;
            ring.GetComponent<MeshRenderer>().sharedMaterial = mouldCavityRimMaterial;
            return ring;
        }

        private static Mesh BuildHollowWallMesh(Vector2[] inner, float thickness, float bottomY, float topY)
        {
            int n = inner.Length;
            var outer = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 prev = inner[(i - 1 + n) % n];
                Vector2 curr = inner[i];
                Vector2 next = inner[(i + 1) % n];
                Vector2 e0 = (curr - prev).normalized;
                Vector2 e1 = (next - curr).normalized;
                // CCW 輪郭の外向き法線は (e.y, -e.x)。
                Vector2 n0 = new(e0.y, -e0.x);
                Vector2 n1 = new(e1.y, -e1.x);
                Vector2 miter = n0 + n1;
                float len = miter.magnitude;
                if (len > 1e-4f)
                {
                    miter /= len;
                    float scale = 1f / Mathf.Max(0.5f, Vector2.Dot(miter, n0));
                    outer[i] = curr + miter * (thickness * Mathf.Min(scale, 2f));
                }
                else
                {
                    outer[i] = curr + n0 * thickness;
                }
            }

            var vertices = new Vector3[n * 16];
            var triangles = new int[n * 24];
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                int v = i * 16;
                int t = i * 24;
                Vector3 ib0 = new(inner[i].x, bottomY, inner[i].y);
                Vector3 it0 = new(inner[i].x, topY, inner[i].y);
                Vector3 it1 = new(inner[j].x, topY, inner[j].y);
                Vector3 ib1 = new(inner[j].x, bottomY, inner[j].y);
                Vector3 ob0 = new(outer[i].x, bottomY, outer[i].y);
                Vector3 ot0 = new(outer[i].x, topY, outer[i].y);
                Vector3 ot1 = new(outer[j].x, topY, outer[j].y);
                Vector3 ob1 = new(outer[j].x, bottomY, outer[j].y);

                // 外面
                vertices[v + 0] = ob0; vertices[v + 1] = ot0; vertices[v + 2] = ot1; vertices[v + 3] = ob1;
                // 内面（空洞側を向く）
                vertices[v + 4] = ib1; vertices[v + 5] = it1; vertices[v + 6] = it0; vertices[v + 7] = ib0;
                // 上面
                vertices[v + 8] = it0; vertices[v + 9] = it1; vertices[v + 10] = ot1; vertices[v + 11] = ot0;
                // 底面
                vertices[v + 12] = ob0; vertices[v + 13] = ob1; vertices[v + 14] = ib1; vertices[v + 15] = ib0;

                for (int f = 0; f < 4; f++)
                {
                    int fv = v + f * 4;
                    int ft = t + f * 6;
                    triangles[ft + 0] = fv + 0; triangles[ft + 1] = fv + 1; triangles[ft + 2] = fv + 2;
                    triangles[ft + 3] = fv + 0; triangles[ft + 4] = fv + 2; triangles[ft + 5] = fv + 3;
                }
            }
            var mesh = new Mesh { name = "mould_cavity_rim", vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            return mesh;
        }

        public void Dispose()
        {
            MouldPlate.Dispose();
            if (pressFrame != null) CoreUtils.Destroy(pressFrame.GetComponent<MeshFilter>().sharedMesh);
            if (mouldCavityRim != null)
            {
                var filter = mouldCavityRim.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null) CoreUtils.Destroy(filter.sharedMesh);
                CoreUtils.Destroy(mouldCavityRim);
                mouldCavityRim = null;
            }
            if (loadedMatModel != null)
            {
                CoreUtils.Destroy(loadedMatModel);
                loadedMatModel = null;
            }
            if (loadedFurnaceModel != null)
            {
                CoreUtils.Destroy(loadedFurnaceModel);
                loadedFurnaceModel = null;
            }
            if (loadedCandleModel != null)
            {
                CoreUtils.Destroy(loadedCandleModel);
                loadedCandleModel = null;
            }
            if (loadedStampHeadModel != null)
            {
                CoreUtils.Destroy(loadedStampHeadModel);
                loadedStampHeadModel = null;
            }
            if (loadedStampHandleModel != null)
            {
                CoreUtils.Destroy(loadedStampHandleModel);
                loadedStampHandleModel = null;
            }
            if (stampVisualRoot != null)
            {
                CoreUtils.Destroy(stampVisualRoot.gameObject);
                stampVisualRoot = null;
                stampHandleRoot = null;
                standardHandleGroup = null;
                stampHeadRenderer = null;
            }
            else if (stampHandleRoot != null)
            {
                CoreUtils.Destroy(stampHandleRoot.gameObject);
                stampHandleRoot = null;
            }
            CoreUtils.Destroy(root);
            for (int i = 0; i < hiddenMarkerRenderers.Length; i++)
            {
                var entry = hiddenMarkerRenderers[i];
                if (entry.renderer != null) entry.renderer.enabled = entry.wasEnabled;
            }
            foreach (Material material in ownedMaterials)
            {
                CoreUtils.Destroy(material);
            }
            ownedMaterials.Clear();
        }

        private (GameObject roomRoot, Transform floor) BuildPlainRoom(Transform parent, Shader litShader)
        {
            var roomRoot = new GameObject(WaxRoomLayout.WorkshopPlainRoomFallbackName);
            roomRoot.transform.SetParent(parent, false);

            Material floorMaterial = CreateLitMaterial(litShader, new Color(0.36f, 0.31f, 0.26f), 0.14f, 0.0f);
            Material wallMaterial = CreateLitMaterial(litShader, new Color(0.76f, 0.74f, 0.70f), 0.08f, 0.0f);
            Material ceilingMaterial = CreateLitMaterial(litShader, new Color(0.84f, 0.83f, 0.80f), 0.06f, 0.0f);

            float cx = WaxEnvironmentLayout.RoomCenterXZ.x;
            float cz = WaxEnvironmentLayout.RoomCenterXZ.y;
            float w = WaxEnvironmentLayout.RoomWidthMm;
            float d = WaxEnvironmentLayout.RoomDepthMm;
            float h = WaxEnvironmentLayout.RoomHeightMm;
            float t = WaxEnvironmentLayout.RoomShellThicknessMm;
            float floorY = WaxEnvironmentLayout.FloorY;
            float ceilingY = WaxEnvironmentLayout.CeilingY;
            float midY = floorY + h * 0.5f;

            GameObject floor = CreateRoomShell("床", floorMaterial, roomRoot.transform,
                new Vector3(cx, floorY - t * 0.5f, cz), new Vector3(w + t * 2f, t, d + t * 2f));
            CreateRoomShell("壁（奥）", wallMaterial, roomRoot.transform,
                new Vector3(cx, midY, cz + (d + t) * 0.5f), new Vector3(w + t * 2f, h, t));
            CreateRoomShell("壁（手前）", wallMaterial, roomRoot.transform,
                new Vector3(cx, midY, cz - (d + t) * 0.5f), new Vector3(w + t * 2f, h, t));
            CreateRoomShell("壁（左）", wallMaterial, roomRoot.transform,
                new Vector3(cx - (w + t) * 0.5f, midY, cz), new Vector3(t, h, d));
            CreateRoomShell("壁（右）", wallMaterial, roomRoot.transform,
                new Vector3(cx + (w + t) * 0.5f, midY, cz), new Vector3(t, h, d));
            CreateRoomShell("天井", ceilingMaterial, roomRoot.transform,
                new Vector3(cx, ceilingY + t * 0.5f, cz), new Vector3(w + t * 2f, t, d + t * 2f));

            return (roomRoot, floor.transform);
        }

        private static GameObject CreateRoomShell(
            string name, Material material, Transform parent, Vector3 localPosition, Vector3 localScale)
        {
            GameObject shell = CreateProp(name, PrimitiveType.Cube, material, parent);
            shell.transform.localPosition = localPosition;
            shell.transform.localScale = localScale;
            var renderer = shell.GetComponent<MeshRenderer>();
            if (renderer != null) renderer.shadowCastingMode = ShadowCastingMode.Off;
            return shell;
        }

        private static (Transform deskTop, Transform firstLeg) BuildRealSizeDesk(
            Transform parent, Material topMaterial, Material legMaterial)
        {
            var deskRoot = new GameObject("作業机（実寸）");
            deskRoot.transform.SetParent(parent, false);

            float cx = WaxEnvironmentLayout.DeskCenterXZ.x;
            float cz = WaxEnvironmentLayout.DeskCenterXZ.y;
            float w = WaxEnvironmentLayout.DeskWidthMm;
            float d = WaxEnvironmentLayout.DeskDepthMm;
            float h = WaxEnvironmentLayout.DeskHeightMm;
            float topThickness = WaxEnvironmentLayout.DeskTopThicknessMm;
            float legThickness = WaxEnvironmentLayout.DeskLegThicknessMm;
            float legInset = WaxEnvironmentLayout.DeskLegInsetMm;
            float legHeight = h - topThickness;
            float legCenterY = WaxEnvironmentLayout.FloorY + legHeight * 0.5f;

            GameObject top = CreateProp("作業台（天板）", PrimitiveType.Cube, topMaterial, deskRoot.transform);
            top.transform.localPosition = new Vector3(cx, DeskTopY - topThickness * 0.5f, cz);
            top.transform.localScale = new Vector3(w, topThickness, d);

            float legOffsetX = w * 0.5f - legInset - legThickness * 0.5f;
            float legOffsetZ = d * 0.5f - legInset - legThickness * 0.5f;
            Vector2[] legOffsets =
            {
                new(-legOffsetX, -legOffsetZ),
                new(legOffsetX, -legOffsetZ),
                new(-legOffsetX, legOffsetZ),
                new(legOffsetX, legOffsetZ),
            };
            Transform firstLeg = null;
            for (int i = 0; i < legOffsets.Length; i++)
            {
                GameObject leg = CreateProp($"作業台の脚 {i + 1}", PrimitiveType.Cube, legMaterial, deskRoot.transform);
                leg.transform.localPosition = new Vector3(cx + legOffsets[i].x, legCenterY, cz + legOffsets[i].y);
                leg.transform.localScale = new Vector3(legThickness, legHeight, legThickness);
                if (firstLeg == null) firstLeg = leg.transform;
            }
            return (top.transform, firstLeg);
        }

        private static Transform BuildHeadStand(Transform parent, Material woodMaterial, Material brassMaterial)
        {
            var standRoot = new GameObject("ヘッド置き場");
            standRoot.transform.SetParent(parent, false);
            standRoot.transform.localPosition = HeadStandPosition;

            GameObject baseBoard = CreateProp("ヘッド置き台座", PrimitiveType.Cube, woodMaterial, standRoot.transform);
            baseBoard.transform.localPosition = new Vector3(0f, 3f, 0f);
            baseBoard.transform.localScale = new Vector3(76f, 6f, 36f);

            const float spacingX = 24f;
            for (int i = -1; i <= 1; i++)
            {
                GameObject headSample = CreateProp($"ヘッド見本 {i + 2}", PrimitiveType.Cylinder, brassMaterial, standRoot.transform);
                headSample.transform.localPosition = new Vector3(i * spacingX, 7.5f, 0f);
                headSample.transform.localScale = new Vector3(22f, 1.5f, 22f);
            }
            return standRoot.transform;
        }

        private static Transform BuildFinishedTray(Transform parent, Material trayMaterial)
        {
            var trayRoot = new GameObject("完成品トレイ");
            trayRoot.transform.SetParent(parent, false);
            trayRoot.transform.localPosition = FinishedTrayPosition;

            const float width = 84f;
            const float depth = 50f;
            const float floorThickness = FinishedTrayFloorThickness;
            const float rimThickness = 3f;
            const float rimHeight = 5f;

            GameObject bottom = CreateProp("完成品トレイ底板", PrimitiveType.Cube, trayMaterial, trayRoot.transform);
            bottom.transform.localPosition = new Vector3(0f, floorThickness * 0.5f, 0f);
            bottom.transform.localScale = new Vector3(width, floorThickness, depth);

            GameObject north = CreateProp("完成品トレイ縁（奥）", PrimitiveType.Cube, trayMaterial, trayRoot.transform);
            north.transform.localPosition = new Vector3(0f, rimHeight * 0.5f, (depth - rimThickness) * 0.5f);
            north.transform.localScale = new Vector3(width, rimHeight, rimThickness);

            GameObject south = CreateProp("完成品トレイ縁（手前）", PrimitiveType.Cube, trayMaterial, trayRoot.transform);
            south.transform.localPosition = new Vector3(0f, rimHeight * 0.5f, -(depth - rimThickness) * 0.5f);
            south.transform.localScale = new Vector3(width, rimHeight, rimThickness);

            GameObject west = CreateProp("完成品トレイ縁（左）", PrimitiveType.Cube, trayMaterial, trayRoot.transform);
            west.transform.localPosition = new Vector3(-(width - rimThickness) * 0.5f, rimHeight * 0.5f, 0f);
            west.transform.localScale = new Vector3(rimThickness, rimHeight, depth - rimThickness * 2f);

            GameObject east = CreateProp("完成品トレイ縁（右）", PrimitiveType.Cube, trayMaterial, trayRoot.transform);
            east.transform.localPosition = new Vector3((width - rimThickness) * 0.5f, rimHeight * 0.5f, 0f);
            east.transform.localScale = new Vector3(rimThickness, rimHeight, depth - rimThickness * 2f);
            return trayRoot.transform;
        }

        private GameObject BuildCandleFurnace(
            Transform parent,
            Material woodMaterial,
            Material brassMaterial,
            Material cupMaterial,
            Material waxMaterial,
            Material wickMaterial,
            out Transform flameRoot)
        {
            var group = new GameObject("ろうそく炉とキャンドル");
            group.transform.SetParent(parent, false);

            // The scaled furnace remains below the spoon's 12 mm underside at its station.
            GameObject baseDisc = CreateProp("炉の土台", PrimitiveType.Cylinder, woodMaterial, group.transform);
            baseDisc.transform.localPosition = new Vector3(0f, 0.5f, 0f);
            baseDisc.transform.localScale = new Vector3(25f, 0.5f, 25f);

            const float pillarOffset = 8.4f;
            Vector2[] pillarXZ =
            {
                new(pillarOffset, pillarOffset),
                new(-pillarOffset, pillarOffset),
                new(pillarOffset, -pillarOffset),
                new(-pillarOffset, -pillarOffset)
            };
            for (int i = 0; i < pillarXZ.Length; i++)
            {
                GameObject pillar = CreateProp($"炉の支柱 {i + 1}", PrimitiveType.Cube, woodMaterial, group.transform);
                pillar.transform.localPosition = new Vector3(pillarXZ[i].x, 2.9f, pillarXZ[i].y);
                pillar.transform.localScale = new Vector3(2.2f, 4.2f, 2.2f);
            }

            // Open four-bar brass collar leaves the center open above the candle flame.
            const float rimOffset = 9.2f;
            const float rimSpan = 20.6f;
            GameObject rimNorth = CreateProp("炉の受け枠（奥）", PrimitiveType.Cube, brassMaterial, group.transform);
            rimNorth.transform.localPosition = new Vector3(0f, 5.2f, rimOffset);
            rimNorth.transform.localScale = new Vector3(rimSpan, 0.8f, 2.0f);

            GameObject rimSouth = CreateProp("炉の受け枠（手前）", PrimitiveType.Cube, brassMaterial, group.transform);
            rimSouth.transform.localPosition = new Vector3(0f, 5.2f, -rimOffset);
            rimSouth.transform.localScale = new Vector3(rimSpan, 0.8f, 2.0f);

            GameObject rimEast = CreateProp("炉の受け枠（右）", PrimitiveType.Cube, brassMaterial, group.transform);
            rimEast.transform.localPosition = new Vector3(rimOffset, 5.2f, 0f);
            rimEast.transform.localScale = new Vector3(2.0f, 0.8f, rimSpan - 4.0f);

            GameObject rimWest = CreateProp("炉の受け枠（左）", PrimitiveType.Cube, brassMaterial, group.transform);
            rimWest.transform.localPosition = new Vector3(-rimOffset, 5.2f, 0f);
            rimWest.transform.localScale = new Vector3(2.0f, 0.8f, rimSpan - 4.0f);

            // Tealight candle inside the furnace.
            GameObject cup = CreateProp("キャンドルカップ", PrimitiveType.Cylinder, cupMaterial, group.transform);
            cup.transform.localPosition = new Vector3(0f, 2.1f, 0f);
            cup.transform.localScale = new Vector3(13.0f, 1.1f, 13.0f);

            GameObject candleWax = CreateProp("キャンドル本体", PrimitiveType.Cylinder, waxMaterial, group.transform);
            candleWax.transform.localPosition = new Vector3(0f, 2.25f, 0f);
            candleWax.transform.localScale = new Vector3(11.6f, 1.05f, 11.6f);

            GameObject wick = CreateProp("キャンドルの芯", PrimitiveType.Cylinder, wickMaterial, group.transform);
            wick.transform.localPosition = new Vector3(0f, 3.55f, 0f);
            wick.transform.localScale = new Vector3(0.6f, 0.35f, 0.6f);

            flameRoot = new GameObject("キャンドルの炎").transform;
            flameRoot.SetParent(group.transform, false);
            flameRoot.localPosition = new Vector3(0f, 3.85f, 0f);

            GameObject flameOuter = CreateProp("炎（外側）", PrimitiveType.Sphere, flameOuterMaterial, flameRoot);
            flameOuter.transform.localPosition = new Vector3(0f, 1.05f, 0f);
            flameOuter.transform.localScale = new Vector3(1.8f, 2.2f, 1.8f);

            GameObject flameInner = CreateProp("炎（芯側）", PrimitiveType.Sphere, flameInnerMaterial, flameRoot);
            flameInner.transform.localPosition = new Vector3(0f, 0.72f, 0f);
            flameInner.transform.localScale = new Vector3(1.0f, 1.3f, 1.0f);

            return group;
        }

        private GameObject BuildElectricFurnace(
            Transform parent,
            Material bodyMaterial,
            Material plateMaterial,
            Material indicatorMaterial)
        {
            var group = new GameObject("電気炉");
            group.transform.SetParent(parent, false);

            GameObject body = CreateProp("電気炉本体", PrimitiveType.Cylinder, bodyMaterial, group.transform);
            body.transform.localPosition = new Vector3(0f, 2.2f, 0f);
            body.transform.localScale = new Vector3(25.0f, 2.2f, 25.0f);

            GameObject plate = CreateProp("加熱プレート", PrimitiveType.Cylinder, plateMaterial, group.transform);
            plate.transform.localPosition = new Vector3(0f, 4.75f, 0f);
            plate.transform.localScale = new Vector3(17.5f, 0.35f, 17.5f);

            GameObject indicator = CreateProp("通電ランプ", PrimitiveType.Cube, indicatorMaterial, group.transform);
            indicator.transform.localPosition = new Vector3(8.5f, 2.2f, -9.8f);
            indicator.transform.localScale = new Vector3(2.2f, 1.0f, 1.2f);

            return group;
        }

        private Material CreateLitMaterial(Shader litShader, Color color, float smoothness, float metallic,
            bool enableEmission = false)
        {
            var material = new Material(litShader);
            material.SetColor(BaseColorId, color);
            material.SetFloat(SmoothnessId, smoothness);
            material.SetFloat(MetallicId, metallic);
            if (enableEmission)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor(EmissionColorId, Color.black);
            }
            ownedMaterials.Add(material);
            return material;
        }

        private static GameObject CreateProp(string name, PrimitiveType primitive, Material material, Transform parent)
        {
            GameObject prop = GameObject.CreatePrimitive(primitive);
            prop.name = name;
            prop.transform.SetParent(parent, false);
            prop.GetComponent<Collider>().enabled = false;
            prop.GetComponent<MeshRenderer>().sharedMaterial = material;
            return prop;
        }
    }

    internal enum WaxSpoonStation { Work, Furnace, Mould }

    // Only the pose offset moves; the solver's existing MoveSpoon kernel carries contained particles.
    internal sealed class WaxSpoonStationMotion
    {
        internal const float Duration = 0.8f;
        private const float Lift = 16f;
        private float elapsed;
        private Vector3 origin;
        private Vector3 destination;
        private Vector3 workSpoonOffset = Vector3.zero;
        private Vector3 mouldSpoonOffset = WaxWorkbenchStage.MouldSpoonOffset;
        private Vector3 furnaceBasePosition = WaxWorkbenchStage.FurnaceSidePosition;
        private float furnaceFitScale = 1f;
        private WaxFurnaceModelDefinition lastFurnaceModel;
        private float seatLiftMm;
        private Vector3 furnaceSpoonOffset = WaxWorkbenchStage.FurnaceSpoonOffset;

        internal WaxSpoonStation Station { get; private set; } = WaxSpoonStation.Work;
        internal bool IsMoving { get; private set; }
        internal Vector3 Offset { get; private set; }
        internal Vector3 WorkOffset => workSpoonOffset;
        internal Vector3 MouldOffset => mouldSpoonOffset;
        internal Vector3 FurnaceOffset => furnaceSpoonOffset;
        internal bool CanHeat => !IsMoving && Station == WaxSpoonStation.Furnace;

        internal bool ApplyLayout(WaxLayoutSnapshot layout, float nextFurnaceFitScale = 1f)
        {
            WaxLayoutSnapshot resolved = layout ?? WaxLayoutSnapshot.Default;
            Vector3 nextWorkOffset = resolved.WorkMat.HasMarker
                ? new Vector3(resolved.WorkMatCenter.x, 0f, resolved.WorkMatCenter.z)
                : Vector3.zero;
            Vector3 nextMouldOffset = resolved.MouldPlate.HasMarker
                ? WaxWorkbenchStage.MouldSpoonOffsetForPosition(resolved.MouldPosition)
                : WaxWorkbenchStage.MouldSpoonOffset;
            Vector3 nextFurnaceBase = resolved.FurnacePosition;
            float validScale = nextFurnaceFitScale > 0f && float.IsFinite(nextFurnaceFitScale) ? nextFurnaceFitScale : 1f;
            Vector3 nextFurnaceOffset = lastFurnaceModel != null
                ? WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(
                    nextFurnaceBase,
                    WaxFurnaceModelCatalog.EffectiveSupportHeightMm(lastFurnaceModel) * validScale + seatLiftMm)
                : (resolved.Furnace.HasMarker
                    ? WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(
                        nextFurnaceBase,
                        WaxFurnaceModelCatalog.EffectiveSupportHeightMm(WaxFurnaceModelCatalog.Default) * validScale)
                    : WaxWorkbenchStage.FurnaceSpoonOffset);

            bool changed = workSpoonOffset != nextWorkOffset
                || mouldSpoonOffset != nextMouldOffset
                || furnaceBasePosition != nextFurnaceBase
                || !Mathf.Approximately(furnaceFitScale, validScale)
                || furnaceSpoonOffset != nextFurnaceOffset;
            workSpoonOffset = nextWorkOffset;
            mouldSpoonOffset = nextMouldOffset;
            furnaceBasePosition = nextFurnaceBase;
            furnaceFitScale = validScale;
            furnaceSpoonOffset = nextFurnaceOffset;
            if (!changed) return false;

            Vector3 currentTarget = Station switch
            {
                WaxSpoonStation.Furnace => furnaceSpoonOffset,
                WaxSpoonStation.Mould => mouldSpoonOffset,
                _ => workSpoonOffset
            };
            if (IsMoving)
            {
                destination = currentTarget;
                return false;
            }
            Offset = currentTarget;
            return true;
        }

        internal bool SetFurnaceSupportHeight(WaxFurnaceModelDefinition model, float liftMm = 0f)
        {
            lastFurnaceModel = model;
            seatLiftMm = liftMm;
            Vector3 nextOffset = WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(
                furnaceBasePosition,
                WaxFurnaceModelCatalog.EffectiveSupportHeightMm(model) * furnaceFitScale + seatLiftMm);
            if (furnaceSpoonOffset == nextOffset) return false;
            furnaceSpoonOffset = nextOffset;
            if (Station != WaxSpoonStation.Furnace) return false;
            if (IsMoving)
            {
                destination = furnaceSpoonOffset;
                return false;
            }
            Offset = furnaceSpoonOffset;
            return true;
        }

        internal bool Start(WaxSpoonStation target, Vector3 localOffset = default, bool immediate = false)
        {
            if (IsMoving || Station == target) return false;
            origin = Offset + localOffset;
            destination = target switch
            {
                WaxSpoonStation.Furnace => furnaceSpoonOffset,
                WaxSpoonStation.Mould => mouldSpoonOffset,
                _ => workSpoonOffset
            };
            Station = target;
            Offset = immediate ? destination : origin;
            elapsed = immediate ? Duration : 0f;
            IsMoving = !immediate;
            return true;
        }

        internal void Advance(float seconds)
        {
            if (!IsMoving) return;
            float advance = Mathf.Max(0f, seconds);
            float remaining = Duration - elapsed;
            // Sequential frame additions can undershoot the final time by a few ULPs.
            // Snap only on a positive step that consumes the remaining time to float precision.
            elapsed = advance > 0f && advance >= remaining - Duration * 1e-6f
                ? Duration : elapsed + advance;
            float t = elapsed / Duration;
            float horizontal = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.25f) * 2f));
            float rise = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t * 4f));
            float fall = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - t) * 4f));
            Offset = Vector3.Lerp(origin, destination, horizontal) + Vector3.up * (Lift * Mathf.Min(rise, fall));
            if (elapsed >= Duration)
            {
                Offset = destination;
                IsMoving = false;
            }
        }

        internal void Reset()
        {
            Station = WaxSpoonStation.Work;
            IsMoving = false;
            elapsed = 0f;
            Offset = workSpoonOffset;
        }
    }
}
