using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal sealed class WaxShopController : MonoBehaviour
    {
        private Transform view;
        private float yaw;
        private float pitch;
        private readonly WaxShopCart cart = new();
        private readonly List<WaxModelEntry> displayedTools = new();
        private readonly List<WaxRandomShopOffer> displayedOffers = new();
        private WaxProductSave save;
        private WaxProductState state;
        private WaxProductTransactions transactions;
        private bool cartOpen;
        private bool forgeOpen;
        private WaxHeadDefinition selectedHead;
        private Vector2 stockScroll;
        private Vector2 cartScroll;
        private Vector2 forgeScroll;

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
            var mouse = Mouse.current;
            if (mouse != null && !cartOpen && !forgeOpen)
            {
                Vector2 delta = mouse.delta.ReadValue() * WaxFirstPersonInteractions.MouseSensitivityDegreesPerPixel;
                yaw += delta.x;
                pitch = Mathf.Clamp(pitch - delta.y, WaxFirstPersonInteractions.MinPitchDegrees,
                    WaxFirstPersonInteractions.MaxPitchDegrees);
                view.localRotation = Quaternion.Euler(pitch, yaw, 0f);
            }

            var keys = Keyboard.current;
            if (keys == null) return;
            Vector3 input = new(keys.dKey.ReadValue() - keys.aKey.ReadValue(), 0f,
                keys.wKey.ReadValue() - keys.sKey.ReadValue());
            Vector3 step = Quaternion.Euler(0f, yaw, 0f) * input.normalized
                * (WaxFirstPersonInteractions.FirstPersonMoveSpeedMmPerSecond * Time.deltaTime);
            Vector3 next = view.localPosition + step;
            float margin = WaxEnvironmentLayout.PlayerWallMarginMm;
            next.x = Mathf.Clamp(next.x, -RoomWidth / 2 + margin, RoomWidth / 2 - margin);
            next.z = Mathf.Clamp(next.z, -RoomDepth / 2 + margin, RoomDepth / 2 - margin);
            view.localPosition = next;
            if (!IsNearCounter(next, 1)) forgeOpen = false;
        }

        internal static IEnumerable<WaxModelEntry> ToolsForShelf(WaxProductState state, int index,
            IReadOnlyList<WaxModelEntry> pool)
        {
            const string modelPrefix = "pkg60-";
            var owned = WaxFurnaceCatalog.All.Where(f => WaxFurnaceCatalog.IsOwned(state, f.FurnaceId))
                .Select(f => f.ModelKey).Where(key => key.StartsWith(modelPrefix, System.StringComparison.Ordinal))
                .Select(key => key.Substring(modelPrefix.Length))
                .Concat(new[] { state.EquippedSpoonId, state.EquippedHandleId, state.EquippedMatId })
                .Concat(state.OwnedToolNumbers.Select(number => number.ToString("D3")));
            var candidates = pool.Where(entry => BelongsOnShelf(index, entry.Category))
                .Select(entry => entry.Number.ToString("D3")).ToArray();
            var selected = WaxDailyRandomLineup.GetOrCreate(state, "shop-tool-" + index, candidates, owned, ToolsPerShelf);
            return selected.Select(id => WaxModelCatalog.Find(int.Parse(id)));
        }

        internal void Populate(WaxProductState state)
        {
            var pool = WaxModelCatalog.DisplayPool;
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                var shelf = transform.Find(ToolShelves[i]);
                int slot = 0;
                foreach (var tool in ToolsForShelf(state, i, pool))
                {
                    displayedTools.Add(tool);
                    PlaceTool(shelf, tool.Number, ToolSlot(slot++));
                }
            }

            var colours = WaxShopCatalog.Colours;
            for (int i = 0; i < colours.Count; i++)
            {
                var shelf = transform.Find(WaxShelves[i % WaxShelves.Length]);
                int slot = i / WaxShelves.Length;
                var box = ShelfSlot(false, FirstWaxRow + slot / WaxColumns, slot % WaxColumns);
                PlaceWax(shelf, colours[i], box.BottomCenter, true);
            }

            var table = transform.Find(TableName);
            foreach (var offer in WaxRandomShop.OffersFor(state))
            {
                if (offer.SlotIndex >= TableSlots) break;
                displayedOffers.Add(offer);
                PlaceWax(table, WaxShopCatalog.Find(offer.ColourId), TableSlot(offer.SlotIndex), false);
            }
        }

        private void OnGUI()
        {
            if (state == null) return;
            bool nearCheckout = IsNearCounter(view.localPosition, 0);
            bool nearForge = IsNearCounter(view.localPosition, 1);
            bool showCart = cartOpen;
            bool showForge = forgeOpen && nearForge;
            float width = Mathf.Min(760f, Screen.width - 24f);
            GUILayout.BeginArea(new Rect(12f, 12f, width, Screen.height - 24f));
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label($"所持金 {state.MoneyYen:N0}円");
            if (GUILayout.Button(showCart ? "カートを閉じる" : $"カート {cart.TotalYen:N0}円"))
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
            if (showCart) DrawCart(nearCheckout);
            else if (showForge) DrawForge();
            GUILayout.EndArea();
        }

        private void DrawCart(bool nearCheckout)
        {
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(Mathf.Min(400f, (Screen.width - 24f) * 0.55f)));
            GUILayout.Label("今日の陳列");
            stockScroll = GUILayout.BeginScrollView(stockScroll);
            foreach (var tool in displayedTools)
            {
                string label = $"{tool.Number:D3} {tool.Name}　{WaxBalanceConfig.ToolPriceYen(tool.Category):N0}円";
                bool owned = state.OwnedToolNumbers.Contains(tool.Number);
                if (DrawStockRow(label, owned ? "所持済み" : cart.Tools.ContainsKey(tool.Number) ? "追加済み" : null))
                    cart.AddTool(tool);
            }
            foreach (var sku in WaxShopCatalog.Colours)
            {
                string label = $"{WaxParticleColor.Palette[sku.PaletteIndex].Name}　{sku.YenPerPiece:N0}円／粒";
                if (DrawStockRow(label, state.UnlockedColourIds.Contains(sku.ColourId) ? null : "未解放"))
                    cart.AddColour(sku.ColourId);
            }
            foreach (var offer in displayedOffers)
            {
                string label = $"{OfferLabel(offer)}　{offer.PriceYen:N0}円";
                if (DrawStockRow(label, offer.Sold ? "売約済み" : cart.Offers.ContainsKey(offer.SlotIndex) ? "追加済み" : null))
                    cart.AddOffer(offer);
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("カート");
            cartScroll = GUILayout.BeginScrollView(cartScroll);
            foreach (var tool in cart.Tools.Values.ToArray())
                if (DrawCartRow($"{tool.Number:D3} {tool.Name} × 1")) cart.RemoveTool(tool.Number);
            foreach (var pair in cart.Colours.ToArray())
            {
                var sku = WaxShopCatalog.Find(pair.Key);
                if (DrawCartRow($"{WaxParticleColor.Palette[sku.PaletteIndex].Name} × {pair.Value}粒"))
                    cart.RemoveColour(pair.Key);
            }
            foreach (var offer in cart.Offers.Values.ToArray())
                if (DrawCartRow(OfferLabel(offer))) cart.RemoveOffer(offer.SlotIndex);
            GUILayout.EndScrollView();
            long total = cart.TotalYen;
            GUILayout.Label($"合計 {total:N0}円");
            if (!nearCheckout) GUILayout.Label("会計カウンターに近づいてください");
            else if (total > state.MoneyYen) GUILayout.Label("所持金が不足しています");
            GUI.enabled = nearCheckout && !cart.IsEmpty && total <= state.MoneyYen;
            if (GUILayout.Button("会計する")) cart.TryCheckout(state, transactions);
            GUI.enabled = true;
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        private static string OfferLabel(WaxRandomShopOffer offer)
        {
            var sku = WaxShopCatalog.Find(offer.ColourId);
            return $"平台 {WaxParticleColor.Palette[sku.PaletteIndex].Name} {offer.Kind} {offer.ShapeId} × {offer.Pieces}粒";
        }

        private static bool DrawStockRow(string label, string unavailable)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label);
            GUI.enabled = unavailable == null;
            bool clicked = GUILayout.Button(unavailable ?? "カートに入れる", GUILayout.Width(110f));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            return clicked;
        }

        private static bool DrawCartRow(string label)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label);
            bool clicked = GUILayout.Button("削除", GUILayout.Width(48f));
            GUILayout.EndHorizontal();
            return clicked;
        }

        private void DrawForge()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("鍛冶屋　未所持の柄ヘッド");
            forgeScroll = GUILayout.BeginScrollView(forgeScroll);
            foreach (var head in WaxHeadCatalog.All)
            {
                if (!head.HasPattern || WaxHeadListOrder.IsOwned(head, state)) continue;
                string marker = head == selectedHead ? "● " : "";
                if (GUILayout.Button($"{marker}{head.DisplayName}　{WaxBalanceConfig.ForgeHeadPriceYen:N0}円"))
                    selectedHead = head;
            }
            GUILayout.EndScrollView();
            if (state.MoneyYen < WaxBalanceConfig.ForgeHeadPriceYen) GUILayout.Label("所持金が不足しています");
            GUI.enabled = selectedHead != null && state.MoneyYen >= WaxBalanceConfig.ForgeHeadPriceYen;
            if (GUILayout.Button("依頼して即日納品") && WaxHeadPurchase.TryForge(state, transactions, selectedHead.HeadId))
                selectedHead = null;
            GUI.enabled = true;
            GUILayout.EndVertical();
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

        private static void PlaceWax(Transform parent, WaxShopCatalog.Sku sku, Vector3 bottom, bool label)
        {
            var material = parent.GetComponentInChildren<Renderer>().sharedMaterial;
            var wax = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            wax.name = sku.ColourId;
            wax.GetComponent<Collider>().enabled = false;
            wax.transform.SetParent(parent, false);
            wax.transform.localPosition = bottom + Vector3.up * (WaxHeight / 2);
            wax.transform.localScale = new(WaxDiameter, WaxHeight / 2, WaxDiameter);
            var renderer = wax.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            var properties = new MaterialPropertyBlock();
            properties.SetVector("_BaseColor", WaxParticleColor.Palette[sku.PaletteIndex].LinearRgb);
            renderer.SetPropertyBlock(properties);

            if (!label) return;
            var text = new GameObject("色名").AddComponent<TextMesh>();
            text.transform.SetParent(wax.transform, false);
            text.transform.position = parent.TransformPoint(bottom + new Vector3(-WaxShelfDepth / 2, WaxHeight / 2, 0f));
            text.transform.localScale = new(1f / WaxDiameter, 2f / WaxHeight, 1f / WaxDiameter);
            text.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.GetComponent<Renderer>().sharedMaterial = text.font.material;
            text.anchor = TextAnchor.MiddleCenter;
            text.characterSize = 10f;
            text.fontSize = 32;
            text.text = sku.ColourId;
        }
    }
}
