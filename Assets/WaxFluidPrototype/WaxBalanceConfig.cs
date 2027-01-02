using UnityEngine;

namespace Sealingwax.Prototype
{
    [CreateAssetMenu(menuName = "Sealingwax/Balance Config", fileName = "WaxBalanceConfig")]
    internal sealed class WaxBalanceConfig : ScriptableObject
    {
        // ショップの道具と鍛冶依頼の暫定価格（円）。
        internal const long ShopFurnacePriceYen = 1_500;
        internal const long ShopSpoonPriceYen = 300;
        internal const long ShopHandlePriceYen = 500;
        internal const long ShopMatPriceYen = 400;
        internal const long ShopSpatulaPriceYen = 200;
        internal const long ShopMouldPriceYen = 600;
        internal const long ShopOtherPriceYen = 500;
        internal const long ForgeHeadPriceYen = 900;

        internal static long ToolPriceYen(WaxModelCategory category) => category switch
        {
            WaxModelCategory.Furnace => ShopFurnacePriceYen,
            WaxModelCategory.Spoon => ShopSpoonPriceYen,
            WaxModelCategory.Handle => ShopHandlePriceYen,
            WaxModelCategory.Mat => ShopMatPriceYen,
            WaxModelCategory.Spatula => ShopSpatulaPriceYen,
            WaxModelCategory.Mould => ShopMouldPriceYen,
            WaxModelCategory.Other => ShopOtherPriceYen,
            _ => throw new System.ArgumentOutOfRangeException(nameof(category)),
        };

        public long ColourPriceRed = 450;
        public long ColourPriceGold = 600;
        public long ColourPriceWhite = 450;
        public long ColourPriceBlue = 500;
        public long ColourPriceGreen = 500;
        public long ColourPriceBlack = 500;
        public long ColourPricePink = 500;
        public long ColourPricePurple = 500;
        public long ColourPriceOrange = 500;
        public long ColourPriceBrown = 450;
        public long ColourPriceYellow = 450;
        public long ColourPriceLightBlue = 500;
        public long ColourPriceYellowGreen = 500;
        public long ColourPriceMint = 500;
        public long ColourPriceGray = 450;
        public long ColourPriceCream = 450;
        public long ColourPriceNavy = 500;

        public long CustomColourPricePerPieceYen = 100;

        public long MouldPriceHeartYen = 600;
        public long MouldPriceStarYen = 600;
        public long MouldPriceSphereYen = 600;
        public long MouldPriceSunflowerYen = 800;
        public long MouldPriceDuckYen = 800;
        public long MouldPricePawYen = 600;

        public long HeadPriceSmallYen = 800;
        public long HeadPriceLargeYen = 1200;
        public long PatternHeadPriceYen = 1500;

        public long FurnacePriceQuietKilnYen = 3000;
        public long FurnacePriceAstralYen = 8000;

        public long GlitterPacketPriceYen = 50;
        public double GlitterPacketGrams = 0.1;

        public long BuybackPriceYen = 150;
        public long FreeRefillMoneyThresholdYen = 300;
        public int FreeRefillWorkPieces = 5;
        public long StartingMoneyYen = 500;

        public int EvaluationBaseProbabilityPercent = 80;
        public int EvaluationProbabilityPerMatch = 3;
        public long EvaluationBasePriceYen = 300;
        public long EvaluationPricePerMatchYen = 100;

        public double ReuseRetentionRatio = 0.8;
        public double ReuseStockCapGrams = 100;

        public int RandomShopWaxSlotCount = 6;
        public double RandomShopMinFactor = 0.8;
        public double RandomShopMaxFactor = 1.3;
    }

    internal static class WaxBalance
    {
        // Resources.Load は MonoBehaviour のコンストラクタや静的初期化子からは呼べないため、
        // 設定の読み込みは静的コンストラクタでは行わず、初回アクセス時に遅延させる。
        private static WaxBalanceConfig current;

        internal static WaxBalanceConfig Current
        {
            get
            {
                if (current == null)
                {
                    var config = Resources.Load<WaxBalanceConfig>("WaxBalanceConfig");
                    current = config != null ? config : ScriptableObject.CreateInstance<WaxBalanceConfig>();
                }
                return current;
            }
        }
    }
}
