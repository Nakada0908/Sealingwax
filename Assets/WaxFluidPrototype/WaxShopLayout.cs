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

        // ワックスひな壇（右壁・1台・2段×5スロット）。全10色 SKU の仮袋を事前配置する。
        internal const string WaxShelfName = "ワックス棚";
        internal const int WaxTierCount = 2;
        internal const int WaxSlotsPerTier = 5;
        internal const int WaxShelfSlots = WaxTierCount * WaxSlotsPerTier;
        internal const float WaxShelfLength = 2000f;
        internal const float WaxTierDepth = ToolTierDepth;
        internal const float WaxShelfDepth = WaxTierCount * WaxTierDepth;
        internal const float WaxShelfBaseHeight = ToolStandBaseHeight;
        internal const float WaxTierRise = ToolTierRise;
        internal const float WaxShelfHeight = WaxShelfBaseHeight + (WaxTierCount - 1) * WaxTierRise;
        internal const float WaxSlotHeight = ToolSlotHeight;
        internal const float WaxSlotPitch = WaxShelfLength / WaxSlotsPerTier;

        // 仮袋（プリミティブ構成）の部位名・色・粒配置。
        internal const string WaxBagBodyCenterName = "袋本体_中央";
        internal const string WaxBagBodyLeftName = "袋本体_左";
        internal const string WaxBagBodyRightName = "袋本体_右";
        internal const string WaxBagMouthBackName = "袋口_背面";
        internal const string WaxBagLabelName = "色ラベル";
        internal const string WaxBagBeadPrefix = "ワックス粒_";
        internal const string WaxBagOctagonSlabPrefix = "八角面_";
        internal static readonly Color WaxBagColor = new(0.62f, 0.57f, 0.50f, 1f);
        internal const float WaxBagSmoothness = 0.15f;
        internal const float WaxBagBeadDiameter = 34f;
        internal const float WaxBagBeadThickness = 14f;
        internal const int WaxBagOctagonSlabCount = 4;
        internal const float WaxBagOctagonSlabHeightStep = 0.004f;
        internal static readonly (Vector3 Position, Vector3 EulerDegrees)[] WaxBagBeadPlacements =
        {
            (new(-40f, 166f, -12f), new(-25f, 12f, 10f)),
            (new(0f, 174f, -14f), new(-32f, -8f, -6f)),
            (new(40f, 166f, -10f), new(-24f, -18f, -12f)),
            (new(-14f, 182f, 4f), new(-18f, 25f, 8f)),
            (new(-34f, 128f, -40f), new(-82f, 15f, 10f)),
            (new(4f, 114f, -40f), new(-86f, -12f, -8f)),
            (new(38f, 132f, -40f), new(-80f, -18f, 14f)),
        };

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
        internal static readonly Vector3 WaxShelfSize = new(WaxShelfDepth, WaxShelfHeight, WaxShelfLength);
        internal static readonly Vector3 WaxShelfOrigin = new(
            RoomWidth / 2 - WallInset - WaxShelfDepth / 2f,
            0f,
            TableZ);
        // 袋ローカル正面 -Z を棚ローカル -X（店内中央向き）に向ける。
        internal static readonly Quaternion WaxShelfBagRotation = Quaternion.Euler(0f, 90f, 0f);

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

        internal static float WaxTierHeight(int tier) => WaxShelfBaseHeight + tier * WaxTierRise;

        internal static float WaxTierCenterX(int tier) => (tier - (WaxTierCount - 1) / 2f) * WaxTierDepth;

        internal static Vector3 WaxTierBoxCenter(int tier) => new(WaxTierCenterX(tier), WaxTierHeight(tier) / 2f, 0f);

        internal static Vector3 WaxTierBoxSize(int tier) => new(WaxTierDepth, WaxTierHeight(tier), WaxShelfLength);

        internal static bool IsWaxTierName(string name)
        {
            for (int tier = 0; tier < WaxTierCount; tier++)
            {
                if (name == $"段{tier}") return true;
            }
            return false;
        }

        internal static WaxLayoutMarkerBox WaxShelfSlot(int index)
        {
            int tier = index / WaxSlotsPerTier;
            int column = index % WaxSlotsPerTier;
            float topY = WaxTierHeight(tier);
            float z = ((WaxSlotsPerTier - 1) / 2f - column) * WaxSlotPitch;
            Vector3 center = new(WaxTierCenterX(tier), topY + WaxSlotHeight / 2f, z);
            Vector3 size = new(WaxTierDepth - 2 * SlotPadding, WaxSlotHeight, WaxSlotPitch - 2 * SlotPadding);
            return new WaxLayoutMarkerBox(center, size);
        }

        internal static Vector3 TableSlot(int index)
            => new((index % TableColumns - (TableColumns - 1) / 2f) * TableWidth / TableColumns, TableHeight,
                ((TableRows - 1) / 2f - index / TableColumns) * TableDepth / TableRows);
    }
}
