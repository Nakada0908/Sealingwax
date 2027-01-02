#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    // 項目339/360：ショップ検査ビュー（対象解決・静止カメラ＆半透明黒オーバーレイ・無制限回転・複製破棄・カート追加・Inspector設定）。
    internal static class WaxShopInspectionChecks
    {
        private const float PoseTolerance = 1e-4f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("対象解決ロジック", 0f) == true) yield break;
            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                Require(controller != null, "339 WaxShopController が見つかりません。");

                CheckInspectorSettings(controller);
                onJudgmentLine?.Invoke("PASS 339 Inspector 調整項目（レイ最大距離3000・表示サイズ320）と Tooltip・初期値一致");

                var state = new WaxProductState { GameTimeSeconds = WaxGameClock.SecondsPerGameDay };
                Task populateTask = controller.PopulateAsync(state);
                while (!populateTask.IsCompleted) yield return null;
                populateTask.GetAwaiter().GetResult();
                CheckTargetResolution(room, controller, state);
                onJudgmentLine?.Invoke("PASS 339 レイ対象解決（道具モデル・型18番のみ陳列／27番除外・子孫・ワックス棚全色袋と子孫・平台オファー6件・非対象拒否）");
                yield return null;

                if (reportProgress?.Invoke("オーバーレイ表示と無制限回転・複製破棄", 0.4f) == true) yield break;
                foreach (var step in CheckInspectionOverlay(room, controller, state)) yield return step;
                onJudgmentLine?.Invoke("PASS 339 その場オーバーレイ（カメラ不変・半透明黒背景・Overlayカメラstack・無制限回転・複製破棄）");
                yield return null;

                if (reportProgress?.Invoke("検査からカート追加", 0.75f) == true) yield break;
                foreach (var step in CheckAddToCartEquivalence(room, controller, state)) yield return step;
                onJudgmentLine?.Invoke("PASS 339 検査からのカート追加が既存経路と同値（道具・色・オファー）・27番販売拒否・終了後複製破棄");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void CheckInspectorSettings(WaxShopController controller)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
            CheckFloatField(controller, "inspectRayMaxDistanceMm", WaxShopController.DefaultInspectRayMaxDistanceMm, 3000f, flags);
            CheckFloatField(controller, "inspectModelSizeMm", WaxShopController.DefaultInspectModelSizeMm, 320f, flags);
        }

        private static void CheckFloatField(
            WaxShopController controller,
            string fieldName,
            float expectedConst,
            float expectedDefault,
            BindingFlags flags)
        {
            Require(Mathf.Approximately(expectedConst, expectedDefault),
                $"339 {fieldName} の既定値定数({expectedConst})が仕様({expectedDefault})と一致しません。");
            var field = typeof(WaxShopController).GetField(fieldName, flags);
            Require(field != null
                && field.FieldType == typeof(float)
                && Attribute.IsDefined(field, typeof(SerializeField), false),
                $"339 WaxShopController.{fieldName} が SerializeField の float として宣言されていません。");
            var tooltip = field.GetCustomAttribute<TooltipAttribute>(false);
            Require(tooltip != null && !string.IsNullOrEmpty(tooltip.tooltip),
                $"339 WaxShopController.{fieldName} に Tooltip が付いていません。");
            float value = (float)field.GetValue(controller);
            Require(Mathf.Approximately(value, expectedDefault),
                $"339 WaxShopController.{fieldName} の初期値({value})が既定値({expectedDefault})と一致しません。");
        }

        private static void CheckTargetResolution(Transform room, WaxShopController controller, WaxProductState state)
        {
            // 道具モデル（ルート・子オブジェクト・さらにネストした孫オブジェクト）。
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                var shelf = room.Find(ToolShelves[i]);
                Require(shelf != null, $"339 ひな壇 {ToolShelves[i]} がありません。");
                var checkedTools = new HashSet<int>();
                foreach (Transform item in shelf)
                {
                    if (!int.TryParse(item.name, out int number)) continue;
                    var expectedEntry = WaxModelCatalog.Find(number);
                    Require(controller.TryResolveHit(item, out var rootTarget)
                        && rootTarget.IsValid
                        && rootTarget.Kind == WaxShopInspectKind.Tool
                        && rootTarget.Tool.Number == number
                        && rootTarget.PriceYen == WaxBalanceConfig.ToolPriceYen(expectedEntry.Category)
                        && !string.IsNullOrEmpty(rootTarget.Description),
                        $"339 道具ルート {number} の解決結果が不正です。");

                    var descendant = FindFirstDescendant(item);
                    if (descendant != null)
                    {
                        Require(controller.TryResolveHit(descendant, out var childTarget)
                            && childTarget.IsValid
                            && childTarget.Kind == WaxShopInspectKind.Tool
                            && childTarget.Tool.Number == number,
                            $"339 道具子オブジェクト {descendant.name}（{number}）の解決結果が不正です。");
                    }

                    // 深い孫オブジェクト経由でも純粋ロジックで同じ商品が引けることを確認。
                    var probeChild = new GameObject("孫プローブ").transform;
                    probeChild.SetParent(descendant ?? item, false);
                    try
                    {
                        Require(controller.TryResolveHit(probeChild, out var deepTarget)
                            && deepTarget.IsValid
                            && deepTarget.Kind == WaxShopInspectKind.Tool
                            && deepTarget.Tool.Number == number,
                            $"339 道具孫オブジェクト経由（{number}）の解決結果が不正です。");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(probeChild.gameObject);
                    }
                    Require(checkedTools.Add(number), $"339 {number}番が重複しています。");
                }
                if (i == MouldShelfIndex)
                    Require(checkedTools.SetEquals(new[] { 18 }) && shelf.Find("027") == null,
                        "339 型ひな壇の検査対象が18番のみ（初期所持27番除外）になっていません。");
                else
                    Require(checkedTools.Count == ToolsPerShelf, $"339 ひな壇 {ToolShelves[i]} の道具件数が不正です: {checkedTools.Count}");
            }

            // 初期所持の27番（八角形モールド）は販売・カート追加不可。
            var mould27 = WaxModelCatalog.Find(WaxShopCatalog.DefaultOctagonMouldModelNumber);
            Require(mould27 != null, "339 カタログの27番（八角形モールド）が見つかりません。");
            var mould27Target = WaxShopInspectTarget.ForTool(mould27, null);
            Require(WaxShopInspection.GetCartUnavailableReason(mould27Target, state, new WaxShopCart()) == "所持済み"
                && !WaxShopInspection.TryAddToCart(mould27Target, state, new WaxShopCart()),
                "339 初期所持の27番がカート追加不可（所持済み）になっていません。");

            // ワックス棚の全色袋（ルート・WaxBag496・PaperLabel・WaxBeads と WaxFill 色一致）。
            var waxShelf = room.Find(WaxShelfName);
            var colours = WaxShopCatalog.Colours;
            for (int i = 0; i < colours.Count; i++)
            {
                var sku = colours[i];
                var bag = waxShelf.Find(sku.ColourId);
                Require(bag != null
                    && controller.TryResolveHit(bag, out var colourTarget)
                    && colourTarget.IsValid
                    && colourTarget.Kind == WaxShopInspectKind.Colour
                    && colourTarget.ColourSku.ColourId == sku.ColourId
                    && colourTarget.PriceYen == sku.YenPerPiece
                    && !string.IsNullOrEmpty(colourTarget.Description),
                    $"339 ワックス棚 {sku.ColourId} の解決結果が不正です。");
                var modelRoot = bag.Find(WaxBagModelRootName);
                Require(modelRoot != null
                    && modelRoot.childCount == WaxBagExpectedMeshCount
                    && controller.TryResolveHit(modelRoot, out var modelTarget)
                    && modelTarget.IsValid
                    && modelTarget.Kind == WaxShopInspectKind.Colour
                    && modelTarget.ColourSku.ColourId == sku.ColourId,
                    $"339 ワックス棚 {sku.ColourId} の {WaxBagModelRootName} 経由の解決結果が不正です。");
                var label = modelRoot.Find(WaxBagPaperLabelName);
                Require(label != null
                    && controller.TryResolveHit(label, out var labelTarget)
                    && labelTarget.IsValid
                    && labelTarget.Kind == WaxShopInspectKind.Colour
                    && labelTarget.ColourSku.ColourId == sku.ColourId,
                    $"339 ワックス棚 {sku.ColourId} の {WaxBagPaperLabelName} 経由の解決結果が不正です。");
                var beads = modelRoot.Find(WaxBagWaxBeadsName);
                Require(beads != null
                    && controller.TryResolveHit(beads, out var beadTarget)
                    && beadTarget.IsValid
                    && beadTarget.Kind == WaxShopInspectKind.Colour
                    && beadTarget.ColourSku.ColourId == sku.ColourId,
                    $"339 ワックス棚 {sku.ColourId} の {WaxBagWaxBeadsName} 経由の解決結果が不正です。");
                var beadRenderer = beads.GetComponent<Renderer>();
                var expectedColor = WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb;
                Require(beadRenderer != null && beadRenderer.sharedMaterial != null
                    && beadRenderer.sharedMaterial.name == $"ShopWaxFill_{sku.ColourId}"
                    && beadRenderer.sharedMaterial.HasProperty("_BaseColor")
                    && Vector4.Distance(beadRenderer.sharedMaterial.GetColor("_BaseColor"), expectedColor) < 0.001f,
                    $"339 ワックス棚 {sku.ColourId} の {WaxBagWaxBeadsName} の WaxFill 色が SKU 色と一致しません。");
            }

            // 平台のランダムオファー全件。
            var table = room.Find(TableName);
            var offers = WaxRandomShop.OffersFor(state);
            Require(offers.Count == TableSlots, $"339 平台オファー件数が不正です: {offers.Count}");
            for (int i = 0; i < offers.Count; i++)
            {
                var offer = offers[i];
                var display = table.GetChild(i + 1);
                Require(controller.TryResolveHit(display, out var offerTarget)
                    && offerTarget.IsValid
                    && offerTarget.Kind == WaxShopInspectKind.Offer
                    && offerTarget.Offer.SlotIndex == offer.SlotIndex
                    && offerTarget.Offer.ColourId == offer.ColourId
                    && offerTarget.PriceYen == offer.PriceYen
                    && !string.IsNullOrEmpty(offerTarget.Description),
                    $"339 平台オファー slot={offer.SlotIndex} ({offer.ColourId}) の解決結果が不正です。");
            }

            // 非対象オブジェクト。
            Transform[] nonTargets =
            {
                null,
                room.Find("床"),
                room.Find("左壁"),
                room.Find(Counters[0]),
                room.Find(ToolShelves[0]).Find("段0"),
                room.Find(SpareStandName).Find("段0"),
                waxShelf.Find("段0"),
                waxShelf.Find("段1"),
                table.Find("台"),
                room.Find(InspectionStageName).Find(InspectionPedestalName),
            };
            for (int i = 0; i < nonTargets.Length; i++)
            {
                Require(!controller.TryResolveHit(nonTargets[i], out _),
                    $"339 非対象オブジェクト index={i} ({nonTargets[i]?.name ?? "null"}) が誤って解決されました。");
            }

            // 純粋ロジック TryResolveNameChain の直接検証。
            var sampleTool = WaxShopController.ToolsForShelf(state, 0, WaxModelCatalog.DisplayPool).First();
            Require(WaxShopInspection.TryResolveNameChain(
                    new[] { "mesh", "node", sampleTool.Number.ToString("D3"), ToolShelves[0] },
                    ToolTierCount,
                    new[] { sampleTool },
                    colours,
                    offers,
                    null,
                    out var chainToolTarget)
                && chainToolTarget.Kind == WaxShopInspectKind.Tool
                && chainToolTarget.Tool.Number == sampleTool.Number,
                "339 TryResolveNameChain の道具解決が不正です。");
            Require(!WaxShopInspection.TryResolveNameChain(
                    new[] { "段0", ToolShelves[0] },
                    0,
                    new[] { sampleTool },
                    colours,
                    offers,
                    null,
                    out _),
                "339 TryResolveNameChain が段0を誤って解決しました。");
            Require(WaxShopInspection.TryResolveNameChain(
                    new[] { colours[0].ColourId, WaxShelfName },
                    WaxTierCount,
                    new[] { sampleTool },
                    colours,
                    offers,
                    null,
                    out var chainColourTarget)
                && chainColourTarget.Kind == WaxShopInspectKind.Colour
                && chainColourTarget.ColourSku.ColourId == colours[0].ColourId,
                "339 TryResolveNameChain のワックス解決が不正です。");
            Require(!WaxShopInspection.TryResolveNameChain(
                    new[] { "段0", WaxShelfName },
                    0,
                    new[] { sampleTool },
                    colours,
                    offers,
                    null,
                    out _),
                "339 TryResolveNameChain がワックス棚の段0を誤って解決しました。");
            Require(WaxShopInspection.TryResolveNameChain(
                    new[] { WaxBagWaxBeadsName, WaxBagModelRootName, colours[0].ColourId, WaxShelfName },
                    WaxTierCount,
                    new[] { sampleTool },
                    colours,
                    offers,
                    null,
                    out var chainBeadTarget)
                && chainBeadTarget.Kind == WaxShopInspectKind.Colour
                && chainBeadTarget.ColourSku.ColourId == colours[0].ColourId,
                "339 TryResolveNameChain の496ワックス粒孫オブジェクト解決が不正です。");
            Require(WaxShopInspection.TryResolveNameChain(
                    new[] { offers[2].ColourId, TableName },
                    offers[2].SlotIndex + 1,
                    new[] { sampleTool },
                    colours,
                    offers,
                    null,
                    out var chainOfferTarget)
                && chainOfferTarget.Kind == WaxShopInspectKind.Offer
                && chainOfferTarget.Offer.SlotIndex == offers[2].SlotIndex,
                "339 TryResolveNameChain のオファー解決が不正です。");
        }

        private static Transform FindFirstDescendant(Transform root)
        {
            if (root == null || root.childCount == 0) return null;
            return root.GetChild(0);
        }

        private static IEnumerable<object> CheckInspectionOverlay(Transform room, WaxShopController controller, WaxProductState state)
        {
            var toolItem = FindFirstToolItem(room.Find(ToolShelves[0]));
            var colourItem = room.Find(WaxShelfName).Find(WaxShopCatalog.Colours[0].ColourId);
            var offerItem = room.Find(TableName).GetChild(1);

            Require(controller.TryResolveHit(toolItem, out var toolTarget), "339 検査遷移テスト用の道具が解決できません。");
            Require(controller.TryResolveHit(colourItem, out var colourTarget), "339 検査遷移テスト用の色が解決できません。");
            Require(controller.TryResolveHit(offerItem, out var offerTarget), "339 検査遷移テスト用のオファーが解決できません。");

            var camTransform = room.Find(CameraName);
            var mainCamera = camTransform.GetComponent<Camera>();
            int initialMask = mainCamera.cullingMask;
            float initialFov = mainCamera.fieldOfView;
            bool initialOrtho = mainCamera.orthographic;
            Vector3 initialPos = new(420f, 1600f, -1230f);
            const float initialYaw = 37.5f;
            const float initialPitch = -12.25f;
            controller.SetCameraPoseForTest(initialPos, initialYaw, initialPitch);
            controller.CartOpen = true;
            controller.ForgeOpen = true;

            // 入る（メインカメラは移動せず、その場オーバーレイが表示される）。
            Task enterToolTask = controller.EnterInspectionAsync(toolTarget);
            while (!enterToolTask.IsCompleted) yield return null;
            enterToolTask.GetAwaiter().GetResult();
            Require(!controller.CartOpen && !controller.ForgeOpen, "339 検査開始時にパネルが閉じられません。");
            Require(controller.InspectionPhase == WaxShopInspectionPhase.Inspecting && controller.IsInspecting,
                "339 検査開始直後が Inspecting 状態になっていません。");

            var overlay = controller.PreviewOverlay;
            var overlayCamera = controller.InspectionOverlayCamera;
            var backdrop = controller.InspectionBackdropRenderer;
            Require(overlay != null && overlay.IsVisible && overlayCamera != null && backdrop != null,
                "339 プレビューオーバーレイまたは半透明背景・オーバーレイカメラが有効化されていません。");

            // メインカメラの位置・向き・投影が一切変化しないこと。
            var duringPose = controller.GetCameraPose();
            Require(Vector3.Distance(duringPose.Position, initialPos) < PoseTolerance
                && Mathf.Abs(Mathf.DeltaAngle(duringPose.YawDegrees, initialYaw)) < PoseTolerance
                && Mathf.Abs(duringPose.PitchDegrees - initialPitch) < PoseTolerance
                && Vector3.Distance(camTransform.localPosition, initialPos) < PoseTolerance
                && Quaternion.Angle(camTransform.localRotation, Quaternion.Euler(initialPitch, initialYaw, 0f)) < PoseTolerance
                && mainCamera.orthographic == initialOrtho
                && Mathf.Abs(mainCamera.fieldOfView - initialFov) < PoseTolerance,
                $"339 検査開始後にメインカメラが移動・変化しています: pos={duringPose.Position}, yaw={duringPose.YawDegrees}, pitch={duringPose.PitchDegrees}");

            // URP Overlay カメラ・レイヤー分離・半透明黒背景の確認。
            var overlayData = overlayCamera.GetUniversalAdditionalCameraData();
            var mainData = mainCamera.GetUniversalAdditionalCameraData();
            int layerBit = 1 << WaxPreviewOverlay.PreviewLayer;
            Require(overlayCamera.enabled
                && overlayData != null && overlayData.renderType == CameraRenderType.Overlay
                && mainData != null && mainData.cameraStack.Contains(overlayCamera)
                && overlayCamera.cullingMask == layerBit
                && (mainCamera.cullingMask & layerBit) == 0,
                "339 オーバーレイカメラの URP 設定または cameraStack / cullingMask が不正です。");
            var backdropMat = backdrop.sharedMaterial;
            Color backdropColor = backdropMat != null && backdropMat.HasProperty("_BaseColor")
                ? backdropMat.GetColor("_BaseColor")
                : Color.clear;
            Require(backdrop.gameObject.activeInHierarchy
                && backdrop.gameObject.layer == WaxPreviewOverlay.PreviewLayer
                && backdropMat != null
                && backdropMat.renderQueue == (int)RenderQueue.Background
                && backdropColor.r <= 0.01f && backdropColor.g <= 0.01f && backdropColor.b <= 0.01f
                && backdropColor.a > 0f && backdropColor.a < 1f
                && Mathf.Abs(backdropColor.a - WaxPreviewOverlay.OverlayBackdropAlpha) < 0.01f,
                $"339 半透明黒オーバーレイ背景の設定が不正です: color={backdropColor}, queue={backdropMat?.renderQueue}");

            // プレビューモデル複製：専用レイヤー・コライダー0件・原点中心フィット。
            var pivot = controller.InspectionPreviewPivot;
            Require(pivot != null && overlay.RigRoot.Find(WaxPreviewOverlay.PivotName) == pivot,
                "339 検査モデル複製がオーバーレイリグに生成されていません。");
            RequireAllOnLayer(pivot, WaxPreviewOverlay.PreviewLayer, "339 道具プレビュー複製");
            Require(pivot.GetComponentsInChildren<Collider>(true).Length == 0,
                "339 道具プレビュー複製にコライダーが残っています。");
            var previewBounds = WaxLayoutMarkers.MeasureLocalBounds(pivot, overlay.RigRoot);
            float maxDim = Mathf.Max(previewBounds.size.x, previewBounds.size.y, previewBounds.size.z);
            Require(maxDim > 1f && maxDim <= WaxShopController.DefaultInspectModelSizeMm + 1f
                && previewBounds.center.magnitude < 1f,
                $"339 道具プレビュー複製のサイズまたは中心が不正です: bounds={previewBounds}");

            // 無制限ドラッグ回転（ピッチ±60°クランプ撤廃・ヨー360°超自由回転）。
            controller.DragInspectModel(new Vector2(0f, 1000f));
            float expectedUpPitch = 1000f * WaxShopInspection.DragSensitivityDegreesPerPixel;
            Require(Quaternion.Angle(pivot.localRotation, Quaternion.AngleAxis(expectedUpPitch, Vector3.right)) < 0.05f,
                $"339 ピッチ上方向の無制限回転が不正です: expected={expectedUpPitch}°");

            controller.DragInspectModel(new Vector2(0f, -2000f));
            float expectedDownPitch = -1000f * WaxShopInspection.DragSensitivityDegreesPerPixel;
            Require(Quaternion.Angle(pivot.localRotation, Quaternion.AngleAxis(expectedDownPitch, Vector3.right)) < 0.05f,
                $"339 ピッチ下方向の無制限回転が不正です: expected={expectedDownPitch}°");

            var rotController = new WaxShopInspectionController();
            rotController.Begin(toolTarget);
            rotController.ApplyDrag(new Vector2(-1500f, 1200f));
            Require(Mathf.Abs(rotController.ModelYawDegrees) > 360f
                && Mathf.Abs(rotController.ModelPitchDegrees) > 180f,
                $"339 純粋コントローラのヨー・ピッチが無制限回転しません: yaw={rotController.ModelYawDegrees}, pitch={rotController.ModelPitchDegrees}");

            // 戻す → 即座に Idle・オーバーレイ解除・複製破棄・カメラ不変。
            controller.ExitInspection();
            Require(controller.InspectionPhase == WaxShopInspectionPhase.Idle
                && !overlay.IsVisible
                && !overlayCamera.enabled
                && !mainData.cameraStack.Contains(overlayCamera)
                && mainCamera.cullingMask == initialMask,
                "339 退出後にオーバーレイ解除または cullingMask 復元が完了していません。");
            var afterPose = controller.GetCameraPose();
            Require(Vector3.Distance(afterPose.Position, initialPos) < PoseTolerance
                && Mathf.Abs(Mathf.DeltaAngle(afterPose.YawDegrees, initialYaw)) < PoseTolerance
                && Mathf.Abs(afterPose.PitchDegrees - initialPitch) < PoseTolerance
                && Quaternion.Angle(camTransform.localRotation, Quaternion.Euler(initialPitch, initialYaw, 0f)) < PoseTolerance,
                $"339 退出後にメインカメラの位置・向きが変化しています: pos={afterPose.Position}, yaw={afterPose.YawDegrees}, pitch={afterPose.PitchDegrees}");
            Require(controller.InspectionPreviewPivot == null
                && overlay.RigRoot.Find(WaxPreviewOverlay.PivotName) == null,
                "339 退出後にプレビュー複製が破棄されず残っています。");

            // ワックス色袋と平台オファーの複製生成・破棄も確認。
            foreach (var target in new[] { colourTarget, offerTarget })
            {
                Task enterTargetTask = controller.EnterInspectionAsync(target);
                while (!enterTargetTask.IsCompleted) yield return null;
                enterTargetTask.GetAwaiter().GetResult();
                var targetPivot = controller.InspectionPreviewPivot;
                Require(targetPivot != null && overlay.IsVisible && mainData.cameraStack.Contains(overlayCamera),
                    $"339 {target.Kind} のプレビュー複製またはオーバーレイが生成されていません。");
                RequireAllOnLayer(targetPivot, WaxPreviewOverlay.PreviewLayer, $"339 {target.Kind} プレビュー複製");
                if (target.Kind == WaxShopInspectKind.Colour)
                {
                    var colourBounds = WaxLayoutMarkers.MeasureLocalBounds(targetPivot, overlay.RigRoot);
                    float colourMaxDim = Mathf.Max(colourBounds.size.x, colourBounds.size.y, colourBounds.size.z);
                    Require(colourMaxDim > 1f && colourMaxDim <= WaxShopController.DefaultInspectModelSizeMm + 1f,
                        $"339 ワックス袋プレビュー複製のサイズが不正です: {colourBounds.size}");
                    var previewModel = targetPivot.Find(target.ColourSku.ColourId)?.Find(WaxBagModelRootName);
                    var previewBeads = previewModel != null ? previewModel.Find(WaxBagWaxBeadsName) : null;
                    var previewRenderer = previewBeads != null ? previewBeads.GetComponent<Renderer>() : null;
                    var expectedColour = WaxParticleColor.Palette[target.ColourSku.PaletteIndex].LinearRgb;
                    Require(previewModel != null
                        && previewModel.childCount == WaxBagExpectedMeshCount
                        && previewRenderer != null && previewRenderer.sharedMaterial != null
                        && previewRenderer.sharedMaterial.name == $"ShopWaxFill_{target.ColourSku.ColourId}"
                        && previewRenderer.sharedMaterial.HasProperty("_BaseColor")
                        && Vector4.Distance(previewRenderer.sharedMaterial.GetColor("_BaseColor"), expectedColour) < 0.001f,
                        $"339 ワックス袋プレビュー複製が496構成または WaxFill 色一致を満たしていません: {target.ColourSku.ColourId}");
                }
                controller.ExitInspection();
                Require(controller.InspectionPhase == WaxShopInspectionPhase.Idle
                    && controller.InspectionPreviewPivot == null
                    && overlay.RigRoot.Find(WaxPreviewOverlay.PivotName) == null
                    && !overlay.IsVisible
                    && !mainData.cameraStack.Contains(overlayCamera)
                    && mainCamera.cullingMask == initialMask,
                    $"339 {target.Kind} の検査終了後にプレビュー複製またはオーバーレイが残っています。");
            }
        }

        private static IEnumerable<object> CheckAddToCartEquivalence(Transform room, WaxShopController controller, WaxProductState state)
        {
            var toolItem = FindFirstToolItem(room.Find(ToolShelves[0]));
            var colourSku = WaxShopCatalog.Colours[0];
            var colourItem = room.Find(WaxShelfName).Find(colourSku.ColourId);
            var offerItem = room.Find(TableName).GetChild(1);

            Require(controller.TryResolveHit(toolItem, out var toolTarget), "339 カート比較用の道具が解決できません。");
            Require(controller.TryResolveHit(colourItem, out var colourTarget), "339 カート比較用の色が解決できません。");
            Require(controller.TryResolveHit(offerItem, out var offerTarget), "339 カート比較用のオファーが解決できません。");

            var inspectState = new WaxProductState
            {
                GameTimeSeconds = state.GameTimeSeconds,
                UnlockedColourIds = { colourSku.ColourId },
            };
            var baselineCart = new WaxShopCart();
            baselineCart.AddTool(toolTarget.Tool);
            baselineCart.AddColour(colourSku.ColourId);
            baselineCart.AddOffer(offerTarget.Offer);

            Vector3 initialPos = new(0f, WaxFirstPersonInteractions.EyeHeightFromFloorMm, SpawnZ);
            controller.SetCameraPoseForTest(initialPos, 0f, InitialPitch);

            // 道具追加。
            Task enterToolTask = controller.EnterInspectionAsync(toolTarget);
            while (!enterToolTask.IsCompleted) yield return null;
            enterToolTask.GetAwaiter().GetResult();
            Require(controller.ConfirmInspectionAddToCart(inspectState), "339 検査から道具をカートに追加できません。");
            Require(controller.InspectionPhase == WaxShopInspectionPhase.Idle
                && controller.InspectionPreviewPivot == null
                && Vector3.Distance(controller.GetCameraPose().Position, initialPos) < PoseTolerance,
                "339 道具カート追加後に検査終了・複製破棄が完了していません。");

            // 色追加。
            Task enterColourTask = controller.EnterInspectionAsync(colourTarget);
            while (!enterColourTask.IsCompleted) yield return null;
            enterColourTask.GetAwaiter().GetResult();
            Require(controller.ConfirmInspectionAddToCart(inspectState), "339 検査から色をカートに追加できません。");
            Require(controller.InspectionPhase == WaxShopInspectionPhase.Idle
                && controller.InspectionPreviewPivot == null
                && Vector3.Distance(controller.GetCameraPose().Position, initialPos) < PoseTolerance,
                "339 色カート追加後に検査終了・複製破棄が完了していません。");

            // オファー追加。
            Task enterOfferTask = controller.EnterInspectionAsync(offerTarget);
            while (!enterOfferTask.IsCompleted) yield return null;
            enterOfferTask.GetAwaiter().GetResult();
            Require(controller.ConfirmInspectionAddToCart(inspectState), "339 検査からオファーをカートに追加できません。");
            Require(controller.InspectionPhase == WaxShopInspectionPhase.Idle
                && controller.InspectionPreviewPivot == null
                && Vector3.Distance(controller.GetCameraPose().Position, initialPos) < PoseTolerance,
                "339 オファーカート追加後に検査終了・複製破棄が完了していません。");

            // 既存カート経路との完全一致。
            var inspectCart = controller.Cart;
            Require(inspectCart.Tools.Count == baselineCart.Tools.Count
                && inspectCart.Tools.ContainsKey(toolTarget.Tool.Number)
                && inspectCart.Colours.Count == baselineCart.Colours.Count
                && inspectCart.Colours[colourSku.ColourId] == baselineCart.Colours[colourSku.ColourId]
                && inspectCart.Offers.Count == baselineCart.Offers.Count
                && inspectCart.Offers.ContainsKey(offerTarget.Offer.SlotIndex)
                && inspectCart.TotalYen == baselineCart.TotalYen,
                $"339 検査からのカート追加結果が既存経路と一致しません: inspectTotal={inspectCart.TotalYen}, baselineTotal={baselineCart.TotalYen}");

            // 重複道具・初期所持27番・未解放色・売約済みオファーの拒否。
            Require(!WaxShopInspection.TryAddToCart(toolTarget, inspectState, inspectCart),
                "339 追加済みの道具が二重追加されました。");
            var mould27 = WaxModelCatalog.Find(WaxShopCatalog.DefaultOctagonMouldModelNumber);
            var mould27Cart = new WaxShopCart();
            mould27Cart.AddTool(mould27);
            Require(mould27Cart.IsEmpty
                && !WaxShopInspection.TryAddToCart(WaxShopInspectTarget.ForTool(mould27, null), inspectState, mould27Cart),
                "339 初期所持の27番がカートに追加されました。");
            var lockedState = new WaxProductState { GameTimeSeconds = state.GameTimeSeconds };
            Require(!WaxShopInspection.TryAddToCart(colourTarget, lockedState, new WaxShopCart()),
                "339 未解放色がカートに追加されました。");
            var soldOffer = new WaxRandomShopOffer
            {
                DayIndex = offerTarget.Offer.DayIndex,
                SlotIndex = offerTarget.Offer.SlotIndex,
                ColourId = offerTarget.Offer.ColourId,
                ShapeId = offerTarget.Offer.ShapeId,
                Kind = offerTarget.Offer.Kind,
                Pieces = offerTarget.Offer.Pieces,
                PriceYen = offerTarget.Offer.PriceYen,
                Sold = true,
            };
            var soldTarget = WaxShopInspectTarget.ForOffer(soldOffer, colourSku, offerItem);
            Require(!WaxShopInspection.TryAddToCart(soldTarget, inspectState, new WaxShopCart()),
                "339 売約済みオファーがカートに追加されました。");
        }

        private static void RequireAllOnLayer(Transform root, int expectedLayer, string label)
        {
            Require(root != null && root.gameObject.layer == expectedLayer,
                $"{label} の {root?.name ?? "null"} がレイヤー {expectedLayer} にありません。");
            for (int i = 0; i < root.childCount; i++)
                RequireAllOnLayer(root.GetChild(i), expectedLayer, label);
        }

        private static Transform FindFirstToolItem(Transform shelf)
        {
            foreach (Transform child in shelf)
            {
                if (int.TryParse(child.name, out _)) return child;
            }
            return null;
        }
    }
}
#endif
