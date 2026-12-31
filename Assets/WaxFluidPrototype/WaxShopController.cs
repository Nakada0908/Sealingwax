using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal sealed class WaxShopController : MonoBehaviour
    {
        private Transform view;
        private float yaw;
        private float pitch;

        private void Start()
        {
            view = transform.Find(CameraName);
            pitch = view.localEulerAngles.x;
            Populate(new WaxProductSave().Load());
        }

        private void Update()
        {
            var mouse = Mouse.current;
            if (mouse != null)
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
        }

        internal void Populate(WaxProductState state)
        {
            const string modelPrefix = "pkg60-";
            var owned = WaxFurnaceCatalog.All.Where(f => WaxFurnaceCatalog.IsOwned(state, f.FurnaceId))
                .Select(f => f.ModelKey).Where(key => key.StartsWith(modelPrefix, System.StringComparison.Ordinal))
                .Select(key => key.Substring(modelPrefix.Length))
                .Concat(new[] { state.EquippedSpoonId, state.EquippedHandleId, state.EquippedMatId });
            var pool = WaxModelCatalog.DisplayPool;
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                var shelf = transform.Find(ToolShelves[i]);
                var candidates = pool.Where(entry => BelongsOnShelf(i, entry.Category))
                    .Select(entry => entry.Number.ToString("D3")).ToArray();
                var selected = WaxDailyRandomLineup.GetOrCreate(state, "shop-tool-" + i, candidates, owned, ToolsPerShelf);
                for (int slot = 0; slot < selected.Count; slot++)
                    PlaceTool(shelf, int.Parse(selected[slot]), ToolSlot(slot));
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
                PlaceWax(table, WaxShopCatalog.Find(offer.ColourId), TableSlot(offer.SlotIndex), false);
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
