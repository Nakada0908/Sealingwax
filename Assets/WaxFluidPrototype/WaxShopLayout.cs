using UnityEngine;

namespace Sealingwax.Prototype
{
    // v10 の内法。床の中心を原点とし、奥を +Z とする。単位は mm。
    internal static class WaxShopLayout
    {
        internal const float RoomWidth = 6400f;
        internal const float RoomDepth = 7200f;
        internal const float RoomHeight = WaxEnvironmentLayout.RoomHeightMm;
        internal const float WallThickness = WaxEnvironmentLayout.RoomShellThicknessMm;
        internal const float WallInset = 150f;
        internal const float ShelfBackInset = 1450f;
        // 実モデル527（StreamingAssets/ShopProps/shop_counter_527.glb）：1800×900×600mm、底面中央原点、+Z正面。
        internal const string CounterModelRelativePath = "ShopProps/shop_counter_527.glb";
        internal const string CounterModelFileName = "shop_counter_527.glb";
        internal const string CounterModelRootName = "ShopCounter527";
        internal const string CounterFallbackName = "仮カウンター";
        internal const string CounterTopNodeName = "Countertop_single_level";
        internal const float CounterModelWidthMm = 1800f;
        internal const float CounterModelHeightMm = 900f;
        internal const float CounterModelDepthMm = 600f;
        internal const int CheckoutCounterUnitCount = 2;
        internal const int ForgeCounterUnitCount = 1;
        internal const float ForgeCounterWidth = CounterModelWidthMm;
        internal const float CheckoutCounterWidth = 2900f;
        internal const float CounterDepth = CounterModelDepthMm;
        internal const float CounterHeight = CounterModelHeightMm;
        internal const float CounterReachMm = 1500f;
        internal const float BoardThickness = 30f;
        // GLB の正面彫り（+Z）を入口側（-Z）へ向ける。
        internal static readonly Quaternion CounterModelLocalRotation = Quaternion.Euler(0f, 180f, 0f);

        // 実モデル526（StreamingAssets/ShopProps/display_stand_526.glb）：1200×1500×450mm、底面中央原点、+Z正面。
        internal const string DisplayStandModelRelativePath = "ShopProps/display_stand_526.glb";
        internal const string DisplayStandModelFileName = "display_stand_526.glb";
        internal const string DisplayStandModelRootName = "DisplayStand526";
        internal static readonly string[] DisplayStandTreadNodeNames =
        {
            "DisplayTread_1",
            "DisplayTread_2",
            "DisplayTread_3",
        };
        internal const float DisplayStandModelWidthMm = 1200f;
        internal const float DisplayStandModelHeightMm = 1500f;
        internal const float DisplayStandModelDepthMm = 450f;
        internal const float DisplayStandUnobstructedWidthMm = 1098f;
        // dimensions.json / build.py 実測の非遮蔽棚面（段0=下、段1=中、段2=上）。単位は mm。
        internal static readonly float[] DisplayStandTierHeightsMm = { 758f, 986f, 1212f };
        internal static readonly float[] DisplayStandTierCenterFrontMm = { 164f, 43.5f, -83.5f };
        internal static readonly float[] DisplayStandTierUnobstructedDepthMm = { 106f, 117f, 119f };
        // フォールバック用の段ボックス（正面側と段裏を重ねて外形を近似しつつ上面を 758/986/1212mm に一致させる）。
        internal static readonly float[] DisplayStandFallbackBoxCenterFrontMm = { 167f, 46f, -121f };
        internal static readonly float[] DisplayStandFallbackBoxDepthMm = { 116f, 126f, 208f };
        internal const float SlotDepthPadding = 6f;
        // 左壁棚は GLB 正面（+Z）を店内（+X）、右壁棚は店内（-X）へ向ける。
        internal static readonly Quaternion ToolStandModelLocalRotation = Quaternion.Euler(0f, 90f, 0f);
        internal static readonly Quaternion WaxShelfModelLocalRotation = Quaternion.Euler(0f, -90f, 0f);

        // 道具ひな壇（左壁・5台）。段0が手前（低）、段2が壁側（高）。
        internal const int ToolTierCount = 3;
        internal const int ToolSlotsPerTier = 3;
        internal const int ToolsPerShelf = ToolTierCount * ToolSlotsPerTier;
        internal const float ToolStandLength = 1000f;
        internal const float ToolStandDepth = DisplayStandModelDepthMm;
        internal const float ToolTierDepth = ToolStandDepth / ToolTierCount;
        internal const float ToolStandBaseHeight = 758f;
        internal const float ToolTierRise = 228f;
        internal const float ToolStandHeight = 1212f;
        internal const float ToolSlotHeight = 220f;
        internal const float ToolStandWidthScale = ToolStandLength / DisplayStandModelWidthMm;
        internal const float ToolUsableLength = DisplayStandUnobstructedWidthMm * ToolStandWidthScale;
        internal const float ToolSlotPitch = ToolUsableLength / ToolSlotsPerTier;

        // ワックスひな壇（右壁下段側・旧予備跡地・1台・526実寸2基連結・3段×6スロット）。全SKUの袋モデル（496）を事前配置する（最大18枠）。
        internal const string WaxShelfName = "ワックス棚";
        internal const string WaxShelfExtraColourId = "red";
        internal const int WaxShelfUnitCount = 2;
        internal const int WaxSlotsPerUnitTier = 3;
        internal const int WaxTierCount = 3;
        internal const int WaxSlotsPerTier = WaxShelfUnitCount * WaxSlotsPerUnitTier;
        internal const int WaxShelfSlots = WaxTierCount * WaxSlotsPerTier;
        internal const float WaxShelfLength = WaxShelfUnitCount * DisplayStandModelWidthMm;
        internal const float WaxShelfDepth = DisplayStandModelDepthMm;
        internal const float WaxTierDepth = ToolTierDepth;
        internal const float WaxShelfBaseHeight = ToolStandBaseHeight;
        internal const float WaxTierRise = ToolTierRise;
        internal const float WaxShelfHeight = ToolStandHeight;
        internal const float WaxSlotHeight = ToolSlotHeight;
        internal const float WaxUnitSlotPitch = DisplayStandUnobstructedWidthMm / WaxSlotsPerUnitTier;
        internal const float WaxSlotPitch = WaxShelfLength / WaxSlotsPerTier;

        // 実モデル496（StreamingAssets/ShopProps/wax_bag.glb）の構成定数。
        internal const string WaxBagPropRelativePath = "ShopProps/wax_bag.glb";
        internal const string WaxBagModelRootName = "WaxBag496";
        internal const string WaxBagPouchFilmName = "PouchFilm";
        internal const string WaxBagWeldedSeamsName = "WeldedSeams";
        internal const string WaxBagZipDoubleTrackName = "ZipDoubleTrack";
        internal const string WaxBagPaperLabelName = "PaperLabel";
        internal const string WaxBagWaxBeadsName = "WaxBeads";
        internal const string WaxBagFillMaterialName = "WaxFill";
        internal const string WaxBagClearPouchFilmMaterialName = "ClearPouchFilm";
        internal const string WaxBagFrostedHeatSeamsMaterialName = "FrostedHeatSeams";
        internal const string WaxBagDoubleTrackZipMaterialName = "DoubleTrackZip";
        internal const string WaxBagIvoryPaperLabelMaterialName = "IvoryPaperLabel";
        internal const int WaxBagExpectedMeshCount = 5;
        internal const int WaxBagExpectedTotalTriangles = 23224;
        /// <summary>袋の底面と棚／天板上面の重なりによるチラつき（Zファイティング）防止の浮かせ量（m）。</summary>
        internal const float WaxBagGroundClearance = 0.0001f;
        internal static readonly Vector3 WaxBagModelSizeMm = new(75f, 100f, 35f);
        // GLB の正面ラベル（+Z）を袋ローカル正面（-Z）へ向ける。
        internal static readonly Quaternion WaxBagModelLocalRotation = Quaternion.Euler(0f, 180f, 0f);
        internal static readonly string[] WaxBagPartNames =
        {
            WaxBagPouchFilmName,
            WaxBagWeldedSeamsName,
            WaxBagZipDoubleTrackName,
            WaxBagPaperLabelName,
            WaxBagWaxBeadsName,
        };
        internal static readonly string[] WaxBagNonFillPartNames =
        {
            WaxBagPouchFilmName,
            WaxBagWeldedSeamsName,
            WaxBagZipDoubleTrackName,
            WaxBagPaperLabelName,
        };
        internal static readonly (string PartName, string MaterialName)[] WaxBagSharedParts =
        {
            (WaxBagPouchFilmName, WaxBagClearPouchFilmMaterialName),
            (WaxBagWeldedSeamsName, WaxBagFrostedHeatSeamsMaterialName),
            (WaxBagZipDoubleTrackName, WaxBagDoubleTrackZipMaterialName),
            (WaxBagPaperLabelName, WaxBagIvoryPaperLabelMaterialName),
        };

        internal const int TableRows = 3;
        internal const int TableColumns = 3;
        internal const int TableSlots = TableRows * TableColumns;
        internal const float TableWidth = 1500f;
        internal const float TableDepth = 1500f;
        internal const float TableHeight = 800f;
        internal const float TableZ = -1100f;
        internal const float SlotPadding = 15f;
        internal const float WaxDiameter = 220f;
        internal const float WaxHeight = 140f;
        internal const float TableBagSlotWidth = 300f;
        internal const float TableBagSlotDepth = 300f;
        internal const float TableBagSlotHeight = 260f;
        // 袋ローカル正面 -Z（WaxBagModelLocalRotation で回転済み）を入口側プレイヤー向きに揃える。
        internal static readonly Quaternion TableBagRotation = Quaternion.identity;
        internal const float SpawnZ = -RoomDepth / 2f + 800f;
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
        // 買い取り・ワックス注文は右カウンターの近接ゾーンを共用する。
        internal const int BuybackCounterIndex = CheckoutCounterIndex;
        internal const int WaxOrderCounterIndex = CheckoutCounterIndex;
        internal const int MouldShelfIndex = 4;
        internal static readonly string[] ToolShelves = { "炉", "スプーン・ヘラ", "ハンドル", "マット", "型" };
        internal static readonly string[] Counters = { "会計", "鍛冶" };
        internal static readonly Vector3 TableSize = new(TableWidth, TableHeight, TableDepth);
        internal static readonly Vector3 ToolStandSize = new(ToolStandDepth, ToolStandHeight, ToolStandLength);
        internal static readonly Vector3 WaxShelfSize = new(WaxShelfDepth, WaxShelfHeight, WaxShelfLength);
        // 旧予備壇の位置（右壁下段側）へ移動。
        internal static readonly Vector3 WaxShelfOrigin = new(
            RoomWidth / 2f - WallInset - WaxShelfDepth / 2f,
            0f,
            -RoomDepth / 4f);
        // 袋ローカル正面 -Z を棚ローカル -X（店内中央向き）に向ける。
        internal static readonly Quaternion WaxShelfBagRotation = Quaternion.Euler(0f, 90f, 0f);

        internal static int CounterUnitCount(int index)
            => index == CheckoutCounterIndex ? CheckoutCounterUnitCount : ForgeCounterUnitCount;

        internal static float CounterUnitWidth(int index)
            => CounterSize(index).x / CounterUnitCount(index);

        internal static Vector3 CounterSize(int index)
            => new(index == CheckoutCounterIndex ? CheckoutCounterWidth : ForgeCounterWidth, CounterHeight, CounterDepth);

        internal static Vector3 CounterOrigin(int index)
        {
            float x = RoomWidth / 2f - WallInset - CounterSize(index).x / 2f;
            return new(index == CheckoutCounterIndex ? x : -x, 0f, RoomDepth / 2f - WallInset - CounterDepth / 2f);
        }

        internal static Vector3 CounterCenter(int index)
        {
            Vector3 origin = CounterOrigin(index);
            return new(origin.x, CounterHeight / 2f, origin.z);
        }

        internal static bool IsNearCounter(Vector3 position, int index)
        {
            Vector3 offset = position - CounterCenter(index);
            offset.y = 0f;
            return offset.sqrMagnitude <= CounterReachMm * CounterReachMm;
        }

        internal static bool IsFurnitureVisualName(string name)
            => name == DisplayStandModelRootName
                || name == CounterModelRootName
                || name == CounterFallbackName;

        internal static float ToolTierHeight(int tier)
            => DisplayStandTierHeightsMm[Mathf.Clamp(tier, 0, ToolTierCount - 1)];

        private static float ResolveTierHeight(int tier, float[] measuredTierHeights)
        {
            int clamped = Mathf.Clamp(tier, 0, ToolTierCount - 1);
            if (measuredTierHeights != null
                && clamped < measuredTierHeights.Length
                && float.IsFinite(measuredTierHeights[clamped])
                && measuredTierHeights[clamped] > 0f)
            {
                return measuredTierHeights[clamped];
            }
            return DisplayStandTierHeightsMm[clamped];
        }

        internal static float ToolTierCenterX(int tier)
            => DisplayStandTierCenterFrontMm[Mathf.Clamp(tier, 0, ToolTierCount - 1)];

        internal static float ToolTierUnobstructedDepth(int tier)
            => DisplayStandTierUnobstructedDepthMm[Mathf.Clamp(tier, 0, ToolTierCount - 1)];

        internal static Vector3 ToolTierBoxCenter(int tier)
        {
            int clamped = Mathf.Clamp(tier, 0, ToolTierCount - 1);
            return new(DisplayStandFallbackBoxCenterFrontMm[clamped], ToolTierHeight(clamped) / 2f, 0f);
        }

        internal static Vector3 ToolTierBoxSize(int tier)
        {
            int clamped = Mathf.Clamp(tier, 0, ToolTierCount - 1);
            return new(DisplayStandFallbackBoxDepthMm[clamped], ToolTierHeight(clamped), ToolStandLength);
        }

        internal static Vector3 ToolStandOrigin(int index)
        {
            float x = -(RoomWidth / 2 - WallInset - ToolStandDepth / 2);
            float z = RoomDepth / 2 - ShelfBackInset - ToolStandLength / 2 - index * (ToolStandLength + WallInset);
            return new(x, 0f, z);
        }

        internal static WaxLayoutMarkerBox ToolSlot(int index) => ToolSlot(index, null);

        internal static WaxLayoutMarkerBox ToolSlot(int index, float[] measuredTierHeights)
        {
            int tier = index / ToolSlotsPerTier;
            int column = index % ToolSlotsPerTier;
            float topY = ResolveTierHeight(tier, measuredTierHeights);
            float z = (column + 0.5f - ToolSlotsPerTier / 2f) * ToolSlotPitch;
            float depth = Mathf.Max(10f, ToolTierUnobstructedDepth(tier) - 2 * SlotDepthPadding);
            Vector3 center = new(ToolTierCenterX(tier), topY + ToolSlotHeight / 2f, z);
            Vector3 size = new(depth, ToolSlotHeight, ToolSlotPitch - 2 * SlotPadding);
            return new WaxLayoutMarkerBox(center, size);
        }

        internal static float WaxShelfUnitOffsetZ(int unitIndex)
            => ((WaxShelfUnitCount - 1) / 2f - unitIndex) * DisplayStandModelWidthMm;

        internal static float WaxTierHeight(int tier)
            => DisplayStandTierHeightsMm[Mathf.Clamp(tier, 0, WaxTierCount - 1)];

        internal static float WaxTierCenterX(int tier)
            => -DisplayStandTierCenterFrontMm[Mathf.Clamp(tier, 0, WaxTierCount - 1)];

        internal static Vector3 WaxTierBoxCenter(int tier)
        {
            int clamped = Mathf.Clamp(tier, 0, WaxTierCount - 1);
            return new(-DisplayStandFallbackBoxCenterFrontMm[clamped], WaxTierHeight(clamped) / 2f, 0f);
        }

        internal static Vector3 WaxTierBoxSize(int tier)
        {
            int clamped = Mathf.Clamp(tier, 0, WaxTierCount - 1);
            return new(DisplayStandFallbackBoxDepthMm[clamped], WaxTierHeight(clamped), WaxShelfLength);
        }

        internal static bool IsToolTierName(string name)
        {
            for (int tier = 0; tier < ToolTierCount; tier++)
            {
                if (name == $"段{tier}") return true;
            }
            return false;
        }

        internal static int ShelfIndexByName(string shelfName)
        {
            for (int i = 0; i < ToolShelves.Length; i++)
            {
                if (ToolShelves[i] == shelfName) return i;
            }
            return -1;
        }

        internal static bool IsWaxTierName(string name)
        {
            for (int tier = 0; tier < WaxTierCount; tier++)
            {
                if (name == $"段{tier}") return true;
            }
            return false;
        }

        internal static string WaxShelfSlotColourId(int slotIndex)
        {
            var colours = WaxShopCatalog.Colours;
            if (slotIndex >= 0 && slotIndex < colours.Count)
                return colours[slotIndex].ColourId;
            return WaxShelfExtraColourId;
        }

        internal static WaxLayoutMarkerBox WaxShelfSlot(int index) => WaxShelfSlot(index, null);

        internal static WaxLayoutMarkerBox WaxShelfSlot(int index, float[] measuredTierHeights)
        {
            int tier = index / WaxSlotsPerTier;
            int column = index % WaxSlotsPerTier;
            int unitIndex = column / WaxSlotsPerUnitTier;
            int localColumn = column % WaxSlotsPerUnitTier;
            float topY = ResolveTierHeight(tier, measuredTierHeights);
            float unitOffsetZ = WaxShelfUnitOffsetZ(unitIndex);
            float localZ = ((WaxSlotsPerUnitTier - 1) / 2f - localColumn) * WaxUnitSlotPitch;
            float depth = Mathf.Max(10f, ToolTierUnobstructedDepth(tier) - 2 * SlotDepthPadding);
            Vector3 center = new(WaxTierCenterX(tier), topY + WaxSlotHeight / 2f, unitOffsetZ + localZ);
            Vector3 size = new(depth, WaxSlotHeight, WaxUnitSlotPitch - 2 * SlotPadding);
            return new WaxLayoutMarkerBox(center, size);
        }

        internal static Vector3 TableSlot(int index)
            => new((index % TableColumns - (TableColumns - 1) / 2f) * TableWidth / TableColumns, TableHeight,
                ((TableRows - 1) / 2f - index / TableColumns) * TableDepth / TableRows);

        internal static WaxLayoutMarkerBox TableOfferSlotBox(int index)
        {
            Vector3 bottom = TableSlot(index);
            Vector3 center = bottom + Vector3.up * (TableBagSlotHeight / 2f);
            Vector3 size = new(TableBagSlotWidth, TableBagSlotHeight, TableBagSlotDepth);
            return new WaxLayoutMarkerBox(center, size);
        }
    }
}
