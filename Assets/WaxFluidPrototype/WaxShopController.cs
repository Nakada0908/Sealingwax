using System;
using System.Collections.Generic;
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

        private static readonly GUILayoutOption[] StockButtonOptions = { GUILayout.Width(110f) };
        private static readonly GUILayoutOption[] CartRemoveButtonOptions = { GUILayout.Width(48f) };
        private static string[] colourStockLabels;
        private static string[] ColourStockLabels => colourStockLabels ??= BuildColourStockLabels();

        internal const float DefaultWalkSpeedMmPerSecond = 2400f;
        internal const float DefaultDashSpeedMmPerSecond = 4800f;

        [SerializeField, Tooltip("歩行速度（mm/秒）")]
        private float walkSpeedMmPerSecond = DefaultWalkSpeedMmPerSecond;

        [SerializeField, Tooltip("Shiftダッシュ時の移動速度（mm/秒）")]
        private float dashSpeedMmPerSecond = DefaultDashSpeedMmPerSecond;

        private Transform view;
        private float yaw;
        private float pitch;
        private readonly WaxShopCart cart = new();
        private readonly List<DisplayedToolRow> displayedTools = new();
        private readonly List<DisplayedOfferRow> displayedOffers = new();
        private readonly Dictionary<int, string> displayedToolCartLabels = new();
        private readonly Dictionary<int, string> displayedOfferCartLabels = new();
        private readonly List<CartToolRow> cartToolRows = new();
        private readonly List<CartColourRow> cartColourRows = new();
        private readonly List<CartOfferRow> cartOfferRows = new();
        private readonly List<ForgeHeadRow> forgeHeadRows = new();
        private WaxProductSave save;
        private WaxProductState state;
        private WaxProductTransactions transactions;
        private bool cartOpen;
        private bool forgeOpen;
        private WaxHeadDefinition selectedHead;
        private Vector2 stockScroll;
        private Vector2 cartScroll;
        private Vector2 forgeScroll;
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

        private void Start()
        {
            view = transform.Find(CameraName);
            pitch = view.localEulerAngles.x;
            save = new WaxProductSave();
            state = save.Load();
            transactions = new WaxProductTransactions(state, save);
            Populate(state);
        }

        private void Update()
        {
            UpdateLook();
            UpdateMovement();
        }

        private void UpdateLook()
        {
            var mouse = Mouse.current;
            if (mouse == null || cartOpen || forgeOpen) return;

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
            if (!IsNearCounter(next, ForgeCounterIndex)) forgeOpen = false;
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

        internal void Populate(WaxProductState state)
        {
            displayedTools.Clear();
            displayedOffers.Clear();
            displayedToolCartLabels.Clear();
            displayedOfferCartLabels.Clear();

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
                    displayedToolCartLabels[tool.Number] = cartLabel;
                    PlaceTool(shelf, tool.Number, ToolSlot(slot++));
                }
            }

            var waxShelfTransforms = new Transform[WaxShelves.Length];
            var waxShelfMaterials = new Material[WaxShelves.Length];
            for (int i = 0; i < WaxShelves.Length; i++)
            {
                var shelf = transform.Find(WaxShelves[i]);
                waxShelfTransforms[i] = shelf;
                waxShelfMaterials[i] = shelf.GetComponentInChildren<Renderer>().sharedMaterial;
            }
            var properties = new MaterialPropertyBlock();
            var labelFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var colours = WaxShopCatalog.Colours;
            for (int i = 0; i < colours.Count; i++)
            {
                int shelfIndex = i % WaxShelves.Length;
                int slot = i / WaxShelves.Length;
                var box = ShelfSlot(false, FirstWaxRow + slot / WaxColumns, slot % WaxColumns);
                PlaceWax(waxShelfTransforms[shelfIndex], waxShelfMaterials[shelfIndex], properties,
                    colours[i], box.BottomCenter, labelFont);
            }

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
                displayedOfferCartLabels[offer.SlotIndex] = cartLabel;
                PlaceWax(table, tableMaterial, properties, sku, TableSlot(offer.SlotIndex), null);
            }
        }

        private void OnGUI()
        {
            if (state == null) return;
            bool nearCheckout = IsNearCounter(view.localPosition, CheckoutCounterIndex);
            bool nearForge = IsNearCounter(view.localPosition, ForgeCounterIndex);
            bool showCart = cartOpen;
            bool showForge = forgeOpen && nearForge;
            float width = Mathf.Min(760f, Screen.width - 24f);
            GUILayout.BeginArea(new Rect(12f, 12f, width, Screen.height - 24f));
            DrawHeader(nearForge, showCart, showForge);
            if (showCart) DrawCart(nearCheckout);
            else if (showForge) DrawForge();
            GUILayout.EndArea();
        }

        private void DrawHeader(bool nearForge, bool showCart, bool showForge)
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
            }
            GUI.enabled = nearForge;
            if (GUILayout.Button(showForge ? "鍛冶を閉じる" : "鍛冶屋"))
            {
                forgeOpen = !showForge;
                cartOpen = false;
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
            var colours = WaxShopCatalog.Colours;
            for (int i = 0; i < colours.Count; i++)
            {
                var sku = colours[i];
                if (DrawStockRow(ColourStockLabels[i], state.UnlockedColourIds.Contains(sku.ColourId) ? null : "未解放"))
                    cart.AddColour(sku.ColourId);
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
            if (GUILayout.Button("会計する")) cart.TryCheckout(state, transactions);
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
            2 => category == WaxModelCategory.Handle || category == WaxModelCategory.Mat,
            _ => false,
        };

        private static void PlaceTool(Transform shelf, int number, WaxLayoutMarkerBox slot)
        {
            var model = Instantiate(WaxModelCatalog.LoadModel(number), shelf, false);
            model.name = number.ToString("D3");
            var item = model.transform;
            item.localScale *= WaxFurnaceModelCatalog.ModelScale;
            var bounds = WaxLayoutMarkers.MeasureLocalBounds(item, shelf);
            var fit = WaxLayoutBoxFit.Compute(bounds, slot);
            item.localScale *= fit.Scale;
            item.localPosition = item.localPosition * fit.Scale + fit.Position;
        }

        private static void PlaceWax(Transform parent, Material material, MaterialPropertyBlock properties,
            WaxShopCatalog.Sku sku, Vector3 bottom, Font labelFont)
        {
            var wax = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            wax.name = sku.ColourId;
            wax.GetComponent<Collider>().enabled = false;
            wax.transform.SetParent(parent, false);
            wax.transform.localPosition = bottom + Vector3.up * (WaxHeight / 2);
            wax.transform.localScale = new(WaxDiameter, WaxHeight / 2, WaxDiameter);
            var renderer = wax.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            properties.Clear();
            properties.SetVector("_BaseColor", WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb);
            renderer.SetPropertyBlock(properties);

            if (labelFont == null) return;
            var text = new GameObject("色名").AddComponent<TextMesh>();
            text.transform.SetParent(wax.transform, false);
            text.transform.position = parent.TransformPoint(bottom + new Vector3(-WaxShelfDepth / 2, WaxHeight / 2, 0f));
            text.transform.localScale = new(1f / WaxDiameter, 2f / WaxHeight, 1f / WaxDiameter);
            text.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            text.font = labelFont;
            text.GetComponent<Renderer>().sharedMaterial = labelFont.material;
            text.anchor = TextAnchor.MiddleCenter;
            text.characterSize = 10f;
            text.fontSize = 32;
            text.text = sku.ColourId;
        }
    }
}
