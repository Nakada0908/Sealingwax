using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal enum WaxShopInspectKind
    {
        None = 0,
        Tool = 1,
        Colour = 2,
        Offer = 3,
    }

    internal enum WaxShopInspectionPhase
    {
        Idle = 0,
        Inspecting = 1,
    }

    internal readonly struct WaxShopCameraPose
    {
        internal readonly Vector3 Position;
        internal readonly float YawDegrees;
        internal readonly float PitchDegrees;

        internal Quaternion Rotation => Quaternion.Euler(PitchDegrees, YawDegrees, 0f);

        internal WaxShopCameraPose(Vector3 position, float yawDegrees, float pitchDegrees)
        {
            Position = position;
            YawDegrees = yawDegrees;
            PitchDegrees = pitchDegrees;
        }
    }

    internal readonly struct WaxShopInspectTarget
    {
        internal readonly WaxShopInspectKind Kind;
        internal readonly WaxModelEntry Tool;
        internal readonly WaxShopCatalog.Sku ColourSku;
        internal readonly WaxRandomShopOffer Offer;
        internal readonly Transform DisplayTransform;
        internal readonly string DisplayName;
        internal readonly long PriceYen;
        internal readonly string PriceLabel;
        internal readonly string Description;

        internal bool IsValid => Kind != WaxShopInspectKind.None;

        private WaxShopInspectTarget(
            WaxShopInspectKind kind,
            WaxModelEntry tool,
            WaxShopCatalog.Sku colourSku,
            WaxRandomShopOffer offer,
            Transform displayTransform,
            string displayName,
            long priceYen,
            string priceLabel,
            string description)
        {
            Kind = kind;
            Tool = tool;
            ColourSku = colourSku;
            Offer = offer;
            DisplayTransform = displayTransform;
            DisplayName = displayName;
            PriceYen = priceYen;
            PriceLabel = priceLabel;
            Description = description;
        }

        internal static WaxShopInspectTarget ForTool(WaxModelEntry tool, Transform displayTransform)
        {
            if (tool == null) return default;
            long priceYen = WaxBalanceConfig.ToolPriceYen(tool.Category);
            string categoryLabel = WaxModelCatalog.CategoryLabel(tool.Category);
            string description = tool.SizeMm is Vector3 size
                ? $"{categoryLabel}／{tool.Series}シリーズ（{size.x:0.#}×{size.y:0.#}×{size.z:0.#}mm）"
                : $"{categoryLabel}／{tool.Series}シリーズ";
            return new WaxShopInspectTarget(
                WaxShopInspectKind.Tool,
                tool,
                null,
                null,
                displayTransform,
                $"{tool.Number:D3} {tool.Name}",
                priceYen,
                $"{priceYen:N0}円",
                description);
        }

        internal static WaxShopInspectTarget ForColour(WaxShopCatalog.Sku sku, Transform displayTransform)
        {
            if (sku == null) return default;
            string name = WaxParticleColor.Palette[sku.PaletteIndex].Name;
            string description = $"基礎色ワックス（{WaxShopInspection.FormatWaxKind(WaxShopCatalog.Kind)}・{WaxShopInspection.FormatShapeId(WaxShopCatalog.ShapeId)}・1袋{WaxShopCatalog.BagGrams:0}g／約{WaxShopCatalog.BagBeadEquivalent}粒）";
            return new WaxShopInspectTarget(
                WaxShopInspectKind.Colour,
                null,
                sku,
                null,
                displayTransform,
                name,
                sku.YenPerBag,
                $"{sku.YenPerBag:N0}円／袋",
                description);
        }

        internal static WaxShopInspectTarget ForOffer(
            WaxRandomShopOffer offer,
            WaxShopCatalog.Sku sku,
            Transform displayTransform)
        {
            if (offer == null || sku == null) return default;
            int bags = offer.Bags > 0 ? offer.Bags : 1;
            string name = WaxParticleColor.Palette[sku.PaletteIndex].Name;
            string shapeLabel = WaxShopInspection.FormatShapeId(offer.ShapeId);
            string description = $"日替わりオファー（{WaxShopInspection.FormatWaxKind(offer.Kind)}・{shapeLabel}・{bags}袋{WaxShopCatalog.BagGrams * bags:0}g／約{WaxShopCatalog.BagBeadEquivalent * bags}粒）";
            return new WaxShopInspectTarget(
                WaxShopInspectKind.Offer,
                null,
                sku,
                offer,
                displayTransform,
                $"平台 {name}（{shapeLabel}・{bags}袋）",
                offer.PriceYen,
                $"{offer.PriceYen:N0}円",
                description);
        }
    }

    // 項目339/360：ショップ検査ビューの純粋ロジック（対象解決・カート追加可否・複製生成）。
    internal static class WaxShopInspection
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        internal const float DragSensitivityDegreesPerPixel = 0.35f;

        internal static string FormatWaxKind(WaxKind kind) => kind switch
        {
            WaxKind.Runny => "さらさら",
            WaxKind.Tenacious => "ねっとり",
            WaxKind.GlitterTenacious => "ラメ入り",
            WaxKind.Sunflower => "ひまわり",
            WaxKind.GlueGun => "グルーガン",
            _ => kind.ToString(),
        };

        internal static string FormatShapeId(string shapeId) => shapeId switch
        {
            "octagon" => "八角形",
            "heart" => "ハート",
            "star" => "星",
            "sphere" => "丸",
            "sunflower" => "ひまわり",
            "duck" => "アヒル",
            "paw" => "肉球",
            _ => string.IsNullOrEmpty(shapeId) ? "-" : shapeId,
        };

        internal static bool IsToolShelfName(string name)
        {
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                if (ToolShelves[i] == name) return true;
            }
            return false;
        }

        private static bool TryResolveContainerAndItem(
            string containerName,
            string itemName,
            int siblingIndexAtItem,
            IReadOnlyList<WaxModelEntry> displayedTools,
            IReadOnlyList<WaxShopCatalog.Sku> displayedColours,
            IReadOnlyList<WaxRandomShopOffer> displayedOffers,
            Transform resolvedDisplayTransform,
            out WaxShopInspectTarget target)
        {
            target = default;
            if (string.IsNullOrEmpty(containerName) || string.IsNullOrEmpty(itemName)) return false;

            if (IsToolShelfName(containerName))
            {
                if (IsToolTierName(itemName) || IsFurnitureVisualName(itemName)) return false;
                if (!int.TryParse(itemName, out int number) || displayedTools == null) return false;
                for (int i = 0; i < displayedTools.Count; i++)
                {
                    var tool = displayedTools[i];
                    if (tool != null && tool.Number == number)
                    {
                        target = WaxShopInspectTarget.ForTool(tool, resolvedDisplayTransform);
                        return target.IsValid;
                    }
                }
                return false;
            }

            if (containerName == WaxShelfName)
            {
                if (IsWaxTierName(itemName) || IsFurnitureVisualName(itemName) || displayedColours == null) return false;
                for (int i = 0; i < displayedColours.Count; i++)
                {
                    var sku = displayedColours[i];
                    if (sku != null && sku.ColourId == itemName)
                    {
                        target = WaxShopInspectTarget.ForColour(sku, resolvedDisplayTransform);
                        return target.IsValid;
                    }
                }
                return false;
            }

            if (containerName == TableName)
            {
                if (itemName == "台" || displayedOffers == null) return false;
                int expectedSlotIndex = siblingIndexAtItem - 1;
                WaxRandomShopOffer matched = null;
                for (int i = 0; i < displayedOffers.Count; i++)
                {
                    var offer = displayedOffers[i];
                    if (offer == null) continue;
                    if (offer.SlotIndex == expectedSlotIndex && offer.ColourId == itemName)
                    {
                        matched = offer;
                        break;
                    }
                }
                if (matched == null)
                {
                    for (int i = 0; i < displayedOffers.Count; i++)
                    {
                        var offer = displayedOffers[i];
                        if (offer != null && offer.ColourId == itemName)
                        {
                            matched = offer;
                            break;
                        }
                    }
                }
                if (matched == null) return false;
                var sku = WaxShopCatalog.Find(matched.ColourId);
                target = WaxShopInspectTarget.ForOffer(matched, sku, resolvedDisplayTransform);
                return target.IsValid;
            }

            return false;
        }

        // chainFromHitToContainer は [hitName, ..., itemName, containerName]（shopRoot を除いた祖先列）。
        internal static bool TryResolveNameChain(
            IReadOnlyList<string> chainFromHitToContainer,
            int siblingIndexAtItem,
            IReadOnlyList<WaxModelEntry> displayedTools,
            IReadOnlyList<WaxShopCatalog.Sku> displayedColours,
            IReadOnlyList<WaxRandomShopOffer> displayedOffers,
            Transform resolvedDisplayTransform,
            out WaxShopInspectTarget target)
        {
            target = default;
            if (chainFromHitToContainer == null || chainFromHitToContainer.Count < 2) return false;

            return TryResolveContainerAndItem(
                chainFromHitToContainer[chainFromHitToContainer.Count - 1],
                chainFromHitToContainer[chainFromHitToContainer.Count - 2],
                siblingIndexAtItem,
                displayedTools,
                displayedColours,
                displayedOffers,
                resolvedDisplayTransform,
                out target);
        }

        internal static bool TryResolveTarget(
            Transform hitTransform,
            Transform shopRoot,
            IReadOnlyList<WaxModelEntry> displayedTools,
            IReadOnlyList<WaxShopCatalog.Sku> displayedColours,
            IReadOnlyList<WaxRandomShopOffer> displayedOffers,
            out WaxShopInspectTarget target)
        {
            target = default;
            if (hitTransform == null) return false;

            Transform top = null;
            Transform second = null;
            int depth = 0;
            bool reachedRoot = shopRoot == null;
            Transform current = hitTransform;
            while (current != null)
            {
                if (shopRoot != null && current == shopRoot)
                {
                    reachedRoot = true;
                    break;
                }
                second = top;
                top = current;
                depth++;
                current = current.parent;
            }

            if (!reachedRoot || depth < 2 || top == null || second == null) return false;
            return TryResolveContainerAndItem(
                top.name,
                second.name,
                second.GetSiblingIndex(),
                displayedTools,
                displayedColours,
                displayedOffers,
                second,
                out target);
        }

        internal static string GetCartUnavailableReason(
            WaxShopInspectTarget target,
            WaxProductState state,
            WaxShopCart cart)
        {
            if (!target.IsValid || state == null || cart == null) return "購入不可";
            return target.Kind switch
            {
                WaxShopInspectKind.Tool => WaxShopCatalog.IsDefaultOwnedToolNumber(target.Tool.Number)
                    || state.OwnedToolNumbers.Contains(target.Tool.Number)
                    ? "所持済み"
                    : cart.Tools.ContainsKey(target.Tool.Number) ? "追加済み" : null,
                WaxShopInspectKind.Colour => state.UnlockedColourIds.Contains(target.ColourSku.ColourId)
                    ? null
                    : "未解放",
                WaxShopInspectKind.Offer => target.Offer.Sold
                    ? "売約済み"
                    : cart.Offers.ContainsKey(target.Offer.SlotIndex) ? "追加済み" : null,
                _ => "購入不可",
            };
        }

        internal static bool TryAddToCart(
            WaxShopInspectTarget target,
            WaxProductState state,
            WaxShopCart cart)
        {
            if (GetCartUnavailableReason(target, state, cart) != null) return false;
            switch (target.Kind)
            {
                case WaxShopInspectKind.Tool:
                    cart.AddTool(target.Tool);
                    return true;
                case WaxShopInspectKind.Colour:
                    cart.AddColour(target.ColourSku.ColourId);
                    return true;
                case WaxShopInspectKind.Offer:
                    cart.AddOffer(target.Offer);
                    return true;
                default:
                    return false;
            }
        }

        internal static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        internal static async Task<Transform> SpawnPreviewCloneAsync(
            Transform overlayRigRoot,
            Transform waxShelf,
            WaxShopInspectTarget target,
            float modelSizeMm,
            CancellationToken cancellationToken = default)
        {
            if (overlayRigRoot == null || !target.IsValid || cancellationToken.IsCancellationRequested) return null;

            float clampedSize = Mathf.Max(10f, modelSizeMm);
            var pivot = new GameObject(WaxPreviewOverlay.PivotName).transform;
            pivot.SetParent(overlayRigRoot, false);
            pivot.localPosition = Vector3.zero;
            pivot.localRotation = Quaternion.identity;

            if (target.Kind == WaxShopInspectKind.Tool)
            {
                var clone = await WaxModelCatalog.InstantiateModelAsync(target.Tool.Number, pivot, cancellationToken);
                if (cancellationToken.IsCancellationRequested || overlayRigRoot == null || pivot == null)
                {
                    if (clone != null) DestroyObject(clone);
                    if (pivot != null) DestroyObject(pivot.gameObject);
                    return null;
                }

                if (clone != null)
                {
                    clone.name = target.Tool.Number.ToString("D3");
                    if (target.Tool.Category == WaxModelCategory.Handle)
                        WaxShopHandleDisplay.HideAttachedHeadForDisplay(clone);
                    StripColliders(clone);
                    var item = clone.transform;
                    item.localScale *= WaxFurnaceModelCatalog.ModelScale;
                    var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, pivot);
                    float maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                    float scale = maxExtent > 1e-5f ? clampedSize / maxExtent : 1f;
                    item.localScale *= scale;
                    item.localPosition = item.localPosition * scale - bounds.center * scale;
                }
                else
                {
                    CreateFallbackPlaceholder(pivot, target.Tool.Number.ToString("D3"), clampedSize * 0.5f);
                }
                WaxPreviewOverlay.SetLayerRecursively(pivot, WaxPreviewOverlay.PreviewLayer);
                return pivot;
            }

            if (target.ColourSku != null)
            {
                var shelfBag = waxShelf != null ? waxShelf.Find(target.ColourSku.ColourId) : null;
                if (target.Kind == WaxShopInspectKind.Colour && shelfBag != null)
                {
                    var clone = UnityEngine.Object.Instantiate(shelfBag.gameObject, pivot, false);
                    clone.name = target.ColourSku.ColourId;
                    StripColliders(clone);
                    var item = clone.transform;
                    item.localPosition = Vector3.zero;
                    item.localRotation = Quaternion.identity;
                    item.localScale = Vector3.one;
                    var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, pivot);
                    float maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                    float scale = maxExtent > 1e-5f ? clampedSize / maxExtent : 1f;
                    item.localScale *= scale;
                    item.localPosition = item.localPosition * scale - bounds.center * scale;
                    WaxPreviewOverlay.SetLayerRecursively(pivot, WaxPreviewOverlay.PreviewLayer);
                    return pivot;
                }

                if (target.Kind == WaxShopInspectKind.Offer)
                {
                    if (target.DisplayTransform != null
                        && target.DisplayTransform.GetComponentInChildren<Renderer>(true) != null)
                    {
                        var clone = UnityEngine.Object.Instantiate(target.DisplayTransform.gameObject, pivot, false);
                        clone.name = target.ColourSku.ColourId;
                        StripColliders(clone);
                        FitPreviewItem(clone.transform, pivot, clampedSize);
                        WaxPreviewOverlay.SetLayerRecursively(pivot, WaxPreviewOverlay.PreviewLayer);
                        return pivot;
                    }

                    if (target.Offer != null)
                    {
                        var bagModel = await WaxShopBagModels.InstantiateBagModelAsync(
                            target.Offer.ShapeId, pivot, cancellationToken);
                        if (cancellationToken.IsCancellationRequested || overlayRigRoot == null || pivot == null)
                        {
                            if (bagModel != null) DestroyObject(bagModel);
                            if (pivot != null) DestroyObject(pivot.gameObject);
                            return null;
                        }
                        if (bagModel != null)
                        {
                            var item = bagModel.transform;
                            item.localPosition = Vector3.zero;
                            item.localRotation = WaxBagModelLocalRotation;
                            item.localScale = Vector3.one * WaxFurnaceModelCatalog.ModelScale;
                            WaxShopBagModels.ApplyBagMaterials(bagModel, target.ColourSku, waxShelf);
                            StripColliders(bagModel);
                            FitPreviewItem(item, pivot, clampedSize, resetLocalTransform: false);
                            WaxPreviewOverlay.SetLayerRecursively(pivot, WaxPreviewOverlay.PreviewLayer);
                            return pivot;
                        }
                    }
                }

                var cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                cylinder.name = target.ColourSku.ColourId;
                StripColliders(cylinder);
                cylinder.transform.SetParent(pivot, false);
                cylinder.transform.localPosition = Vector3.zero;
                cylinder.transform.localRotation = Quaternion.identity;
                cylinder.transform.localScale = new Vector3(
                    clampedSize,
                    clampedSize * (WaxHeight / WaxDiameter) * 0.5f,
                    clampedSize);

                var renderer = cylinder.GetComponent<Renderer>();
                var waxMaterial = FindWaxMaterialInBag(shelfBag, target.ColourSku.ColourId);
                if (waxMaterial != null)
                {
                    renderer.sharedMaterial = waxMaterial;
                }
                else
                {
                    var fallbackMaterial = target.DisplayTransform != null
                        ? target.DisplayTransform.GetComponent<Renderer>()?.sharedMaterial
                        : null;
                    if (fallbackMaterial != null) renderer.sharedMaterial = fallbackMaterial;
                    var properties = new MaterialPropertyBlock();
                    properties.SetVector(BaseColorId, WaxParticleColor.Palette[target.ColourSku.PaletteIndex].LinearRgb);
                    renderer.SetPropertyBlock(properties);
                }
            }

            WaxPreviewOverlay.SetLayerRecursively(pivot, WaxPreviewOverlay.PreviewLayer);
            return pivot;
        }

        private static GameObject CreateFallbackPlaceholder(Transform parent, string name, float sizeMm)
        {
            var placeholder = GameObject.CreatePrimitive(PrimitiveType.Cube);
            placeholder.name = name;
            StripColliders(placeholder);
            placeholder.transform.SetParent(parent, false);
            placeholder.transform.localPosition = Vector3.zero;
            placeholder.transform.localRotation = Quaternion.identity;
            placeholder.transform.localScale = Vector3.one * Mathf.Max(10f, sizeMm);
            return placeholder;
        }

        private static void FitPreviewItem(Transform item, Transform pivot, float clampedSize, bool resetLocalTransform = true)
        {
            if (resetLocalTransform)
            {
                item.localPosition = Vector3.zero;
                item.localRotation = Quaternion.identity;
                item.localScale = Vector3.one;
            }
            var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, pivot);
            float maxExtent = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            float scale = maxExtent > 1e-5f ? clampedSize / maxExtent : 1f;
            item.localScale *= scale;
            item.localPosition = item.localPosition * scale - bounds.center * scale;
        }

        internal static Material FindWaxMaterialInBag(Transform bag, string colourId)
        {
            if (bag == null || string.IsNullOrEmpty(colourId)) return null;
            string fillName = $"ShopWaxFill_{colourId}";
            string legacyName = $"ShopWax_{colourId}";
            var renderers = bag.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var mat = renderers[i].sharedMaterial;
                if (mat != null && mat.name == fillName) return mat;
            }
            for (int i = 0; i < renderers.Length; i++)
            {
                var mat = renderers[i].sharedMaterial;
                if (mat != null && mat.name == legacyName) return mat;
            }
            return null;
        }

        internal static void StripColliders(GameObject root)
        {
            if (root == null) return;
            var colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
                DestroyObject(colliders[i]);
        }
    }

    internal sealed class WaxShopInspectionController
    {
        private float modelYawDegrees;
        private float modelPitchDegrees;
        private Quaternion modelRotation = Quaternion.identity;

        internal WaxShopInspectionPhase Phase { get; private set; } = WaxShopInspectionPhase.Idle;
        internal bool IsActive => Phase == WaxShopInspectionPhase.Inspecting;
        internal bool IsInspecting => IsActive;
        internal bool BlocksMovementAndLook => IsActive;

        internal WaxShopInspectTarget Target { get; private set; }
        internal float ModelYawDegrees => modelYawDegrees;
        internal float ModelPitchDegrees => modelPitchDegrees;
        internal Quaternion ModelRotation => modelRotation;

        internal void Begin(WaxShopInspectTarget target)
        {
            if (!target.IsValid) return;

            Target = target;
            modelYawDegrees = 0f;
            modelPitchDegrees = 0f;
            modelRotation = Quaternion.identity;
            Phase = WaxShopInspectionPhase.Inspecting;
        }

        internal void End()
        {
            Phase = WaxShopInspectionPhase.Idle;
            Target = default;
            modelYawDegrees = 0f;
            modelPitchDegrees = 0f;
            modelRotation = Quaternion.identity;
        }

        internal void ApplyDrag(Vector2 mouseDelta)
        {
            if (!IsInspecting) return;
            WaxPreviewOverlay.AccumulateFreeDrag(
                mouseDelta,
                ref modelYawDegrees,
                ref modelPitchDegrees,
                ref modelRotation);
        }
    }
}
