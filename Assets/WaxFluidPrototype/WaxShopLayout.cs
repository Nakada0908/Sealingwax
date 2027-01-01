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
        internal const float BoardThickness = 30f;

        // 道具ひな壇（左壁・4台）。段0が手前（低）、段2が壁側（高）。
        internal const int ToolTierCount = 3;
        internal const int ToolSlotsPerTier = 3;
        internal const int ToolsPerShelf = ToolTierCount * ToolSlotsPerTier;
        internal const float ToolStandLength = 1125f;
        internal const float ToolTierDepth = 250f;
        internal const float ToolStandDepth = ToolTierCount * ToolTierDepth;
        internal const float ToolStandBaseHeight = 650f;
        internal const float ToolTierRise = 300f;
        internal const float ToolStandHeight = ToolStandBaseHeight + (ToolTierCount - 1) * ToolTierRise;
        internal const float ToolSlotHeight = 260f;
        internal const float ToolSlotPitch = ToolStandLength / ToolSlotsPerTier;

        // ワックス壁（右壁・1面）。背板に全 SKU を格子状に事前配置する。
        internal const string WaxWallName = "ワックス壁";
        internal const string WaxWallBackboardName = "背板";
        internal const float WaxWallLength = 4950f;
        internal const float WaxWallHeight = 1800f;
        internal const float WaxWallBottomY = 400f;
        internal const float WaxWallBoardThickness = BoardThickness;
        internal const float WaxWallMarginZ = 475f;
        internal const float WaxWallMarginY = 300f;
        internal const int WaxWallColumns = 5;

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
        internal const float SpawnZ = -2500f;
        internal const float InitialPitch = 15f;
        internal const string TableName = "平台";
        internal const string CameraName = "Shop Camera";

        // 検査ステージ（床下・通常視界外）。暗い背板＋台座＋スポットライトで検査対象を照らす。
        internal const string InspectionStageName = "検査ステージ";
        internal const string InspectionBackboardName = "背板";
        internal const string InspectionPedestalName = "台座";
        internal const string InspectionSpotlightName = "スポットライト";
        internal const string InspectionPivotName = "検査モデル";
        internal const float InspectionStageOriginY = -3000f;
        internal static readonly Vector3 InspectionStageOrigin = new(0f, InspectionStageOriginY, 0f);
        internal static readonly Vector3 InspectionBackboardCenter = new(0f, 400f, 420f);
        internal static readonly Vector3 InspectionBackboardSize = new(3600f, 2000f, 40f);
        internal const float InspectionPedestalDiameter = 460f;
        internal const float InspectionPedestalHeight = 160f;
        internal static readonly Vector3 InspectionPedestalCenter = new(0f, InspectionPedestalHeight / 2f, 0f);
        internal static readonly Vector3 InspectionPedestalScale = new(InspectionPedestalDiameter, InspectionPedestalHeight / 2f, InspectionPedestalDiameter);
        internal static readonly Vector3 InspectionSpotlightLocalPosition = new(0f, 950f, -550f);
        internal static readonly Quaternion InspectionSpotlightLocalRotation = Quaternion.Euler(45f, 0f, 0f);
        internal const float InspectionSpotlightRangeMm = 2500f;
        internal const float InspectionSpotlightAngle = 60f;
        internal const float InspectionSpotlightInnerAngle = 35f;
        internal const float InspectionSpotlightIntensity = 300000f;
        internal static readonly Color InspectionSpotlightColor = new(1f, 0.97f, 0.92f, 1f);
        internal static readonly Color InspectionBackdropColor = new(0.04f, 0.045f, 0.055f, 1f);
        internal const float InspectionBackdropSmoothness = 0.15f;

        internal const int CheckoutCounterIndex = 0;
        internal const int ForgeCounterIndex = 1;
        internal static readonly string[] ToolShelves = { "炉", "スプーン・ヘラ", "ハンドル", "マット" };
        internal static readonly string[] Counters = { "会計", "鍛冶" };
        internal static readonly Vector3 CounterSize = new(CounterWidth, CounterHeight, CounterDepth);
        internal static readonly Vector3 TableSize = new(TableWidth, TableHeight, TableDepth);
        internal static readonly Vector3 ToolStandSize = new(ToolStandDepth, ToolStandHeight, ToolStandLength);
        internal static readonly Quaternion WaxWallPacketRotation = Quaternion.Euler(0f, 0f, 90f);
        internal static readonly Vector3 WaxWallBackboardCenter = new(0f, WaxWallBottomY + WaxWallHeight / 2f, 0f);
        internal static readonly Vector3 WaxWallBackboardSize = new(WaxWallBoardThickness, WaxWallHeight, WaxWallLength);
        internal static readonly Vector3 WaxWallOrigin = new(
            RoomWidth / 2 - WaxWallBoardThickness / 2f,
            0f,
            RoomDepth / 2 - ShelfBackInset - WaxWallLength / 2f);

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

        internal static float ToolTierHeight(int tier) => ToolStandBaseHeight + tier * ToolTierRise;

        internal static float ToolTierCenterX(int tier) => ((ToolTierCount - 1) / 2f - tier) * ToolTierDepth;

        internal static Vector3 ToolTierBoxCenter(int tier) => new(ToolTierCenterX(tier), ToolTierHeight(tier) / 2f, 0f);

        internal static Vector3 ToolTierBoxSize(int tier) => new(ToolTierDepth, ToolTierHeight(tier), ToolStandLength);

        internal static Vector3 ToolStandOrigin(int index)
        {
            float x = -(RoomWidth / 2 - WallInset - ToolStandDepth / 2);
            float z = RoomDepth / 2 - ShelfBackInset - ToolStandLength / 2 - index * (ToolStandLength + WallInset);
            return new(x, 0f, z);
        }

        internal static WaxLayoutMarkerBox ToolSlot(int index)
        {
            int tier = index / ToolSlotsPerTier;
            int column = index % ToolSlotsPerTier;
            float topY = ToolTierHeight(tier);
            float z = (column + 0.5f - ToolSlotsPerTier / 2f) * ToolSlotPitch;
            Vector3 center = new(ToolTierCenterX(tier), topY + ToolSlotHeight / 2f, z);
            Vector3 size = new(ToolTierDepth - 2 * SlotPadding, ToolSlotHeight, ToolSlotPitch - 2 * SlotPadding);
            return new WaxLayoutMarkerBox(center, size);
        }

        internal static int WaxWallRows(int skuCount)
            => skuCount <= 0 ? 0 : (skuCount + WaxWallColumns - 1) / WaxWallColumns;

        internal static Vector3 WaxWallSlot(int index, int skuCount)
        {
            int rows = Mathf.Max(1, WaxWallRows(skuCount));
            int row = index / WaxWallColumns;
            int col = index % WaxWallColumns;
            float colPitch = (WaxWallLength - 2 * WaxWallMarginZ) / WaxWallColumns;
            float rowPitch = (WaxWallHeight - 2 * WaxWallMarginY) / rows;
            float x = -(WaxWallBoardThickness + WaxHeight) / 2f;
            float y = WaxWallBottomY + WaxWallHeight / 2f + ((rows - 1) / 2f - row) * rowPitch;
            float z = ((WaxWallColumns - 1) / 2f - col) * colPitch;
            return new(x, y, z);
        }

        internal static Vector3 TableSlot(int index)
            => new((index % TableColumns - (TableColumns - 1) / 2f) * TableWidth / TableColumns, TableHeight,
                ((TableRows - 1) / 2f - index / TableColumns) * TableDepth / TableRows);
    }
}
