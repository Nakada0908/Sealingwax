using UnityEngine;

namespace Sealingwax.Prototype
{
    // v9 の内法。床の中心を原点とし、奥を +Z とする。単位は mm。
    internal static class WaxShopLayout
    {
        internal const float RoomWidth = 5600f;
        internal const float RoomDepth = 6600f;
        internal const float RoomHeight = WaxEnvironmentLayout.RoomHeightMm;
        internal const float WallThickness = WaxEnvironmentLayout.RoomShellThicknessMm;
        internal const float WallInset = 150f;
        internal const float ShelfBackInset = 1450f;
        internal const float CounterWidth = 2200f;
        internal const float CounterDepth = 900f;
        internal const float CounterHeight = 1000f;
        internal const float CounterReachMm = 1500f;
        internal const float ShelfHeight = 2000f;
        internal const float BoardThickness = 30f;
        internal const float ToolShelfDepth = 550f;
        internal const float ToolShelfLength = 1550f;
        internal const float WaxShelfDepth = 400f;
        internal const float WaxShelfLength = 2400f;
        internal const int ShelfRows = 4;
        internal const int ToolColumns = 5;
        internal const int WaxColumns = 4;
        internal const int ToolsPerRow = 2;
        internal const int ToolColumnSpacing = 2;
        internal const int FirstToolColumn = 1;
        internal const int ToolsPerShelf = ShelfRows * ToolsPerRow;
        internal const int TableRows = 3;
        internal const int TableColumns = 2;
        internal const int TableSlots = TableRows * TableColumns;
        internal const float TableWidth = 1000f;
        internal const float TableDepth = 1500f;
        internal const float TableHeight = 800f;
        internal const float TableZ = -200f;
        internal const float SlotPadding = 15f;
        internal const float WaxDiameter = 220f;
        internal const float WaxHeight = 140f;
        internal const int FirstWaxRow = 1;
        internal const float SpawnZ = -2500f;
        internal const float InitialPitch = 15f;
        internal const string TableName = "平台";
        internal const string CameraName = "Shop Camera";

        internal const int CheckoutCounterIndex = 0;
        internal const int ForgeCounterIndex = 1;
        internal static readonly string[] ToolShelves = { "炉", "スプーン・ヘラ", "ハンドル・マット" };
        internal static readonly string[] WaxShelves = { "ワックス棚1", "ワックス棚2" };
        internal static readonly string[] Counters = { "会計", "鍛冶" };
        internal static readonly Vector3 CounterSize = new(CounterWidth, CounterHeight, CounterDepth);
        internal static readonly Vector3 TableSize = new(TableWidth, TableHeight, TableDepth);
        internal static readonly Vector3 ToolShelfSize = new(ToolShelfDepth, ShelfHeight, ToolShelfLength);
        internal static readonly Vector3 WaxShelfSize = new(WaxShelfDepth, ShelfHeight, WaxShelfLength);
        internal const float ShelfRowRise = (ShelfHeight - BoardThickness) / ShelfRows;

        internal static Vector3 ShelfSize(bool tools) => tools ? ToolShelfSize : WaxShelfSize;
        internal static int ShelfColumns(bool tools) => tools ? ToolColumns : WaxColumns;
        internal static float ShelfColumnPitch(bool tools) => (ShelfSize(tools).z - BoardThickness) / ShelfColumns(tools);

        internal static Vector3 CounterCenter(int index)
        {
            float x = RoomWidth / 2 - WallInset - CounterWidth / 2;
            return new(index == CheckoutCounterIndex ? -x : x, CounterHeight / 2, RoomDepth / 2 - WallInset - CounterDepth / 2);
        }

        internal static bool IsNearCounter(Vector3 position, int index)
        {
            Vector3 offset = position - CounterCenter(index);
            offset.y = 0f;
            return offset.sqrMagnitude <= CounterReachMm * CounterReachMm;
        }

        internal static Vector3 ShelfOrigin(bool tools, int index)
        {
            Vector3 size = ShelfSize(tools);
            float x = RoomWidth / 2 - WallInset - size.x / 2;
            float z = RoomDepth / 2 - ShelfBackInset - size.z / 2 - index * (size.z + WallInset);
            return new(tools ? -x : x, 0f, z);
        }

        internal static WaxLayoutMarkerBox ShelfSlot(bool tools, int row, int column)
        {
            Vector3 size = ShelfSize(tools);
            int columns = ShelfColumns(tools);
            float pitch = ShelfColumnPitch(tools);
            float rise = ShelfRowRise;
            float x = tools ? BoardThickness / 2 : -BoardThickness / 2;
            Vector3 center = new(x, row * rise + BoardThickness + (rise - BoardThickness) / 2,
                (column + 0.5f - columns / 2f) * pitch);
            Vector3 space = new(size.x - BoardThickness, rise - BoardThickness, pitch - BoardThickness);
            return new WaxLayoutMarkerBox(center, space - new Vector3(2 * SlotPadding, 0f, 2 * SlotPadding));
        }

        internal static WaxLayoutMarkerBox ToolSlot(int index)
            => ShelfSlot(true, index / ToolsPerRow, FirstToolColumn + ToolColumnSpacing * (index % ToolsPerRow));

        internal static Vector3 TableSlot(int index)
            => new((index % TableColumns - (TableColumns - 1) / 2f) * TableWidth / TableColumns, TableHeight,
                ((TableRows - 1) / 2f - index / TableColumns) * TableDepth / TableRows);
    }
}
