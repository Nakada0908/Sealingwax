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

        public int RandomShopWaxSlotCount = 9;
        public double RandomShopMinFactor = 0.8;
        public double RandomShopMaxFactor = 1.3;

        // 粒の表示サイズ調整（見た目のみ・物理の粒子数／質量／溶融挙動／型寸法は不変）。
        // 288 基準（幅 8.16mm・厚み 3.20mm）に対する倍率。
        // 八角形 GLB 506 の現行体積 167.6mm³ vs 溶融1粒 421.875mm³（比 0.397）から、
        // 幅 1.25（10.20mm）・厚み 1.60（5.12mm）→ 体積 2.50倍（419.0mm³、比 0.993）へ揃える。
        public float BeadVisualWidthMultiplier = 1.25f;
        public float BeadVisualThicknessMultiplier = 1.60f;
        public float BeadShapeVisualScaleOctagon = 1f;
        public float BeadShapeVisualScaleSphere = 1f;
        public float BeadShapeVisualScaleHeart = 1f;
        public float BeadShapeVisualScaleStar = 1f;
        public float BeadShapeVisualScaleSunflower = 1f;
        public float BeadShapeVisualScaleDuck = 1f;
        public float BeadShapeVisualScalePaw = 1f;

        internal float BeadShapeVisualScale(string shapeId) => WaxShopCatalog.NormalizeShapeId(shapeId) switch
        {
            "sphere" => BeadShapeVisualScaleSphere,
            "heart" => BeadShapeVisualScaleHeart,
            "star" => BeadShapeVisualScaleStar,
            "sunflower" => BeadShapeVisualScaleSunflower,
            "duck" => BeadShapeVisualScaleDuck,
            "paw" => BeadShapeVisualScalePaw,
            _ => BeadShapeVisualScaleOctagon,
        };

        internal Vector3 ResolveBeadVisualScale(Vector3 baseScale, string shapeId = null)
        {
            Vector3 scaled = WaxBeadShapeMeshes.ApplyVisualScale(baseScale);
            float shapeMul = Mathf.Max(0.1f, BeadShapeVisualScale(shapeId));
            float widthMul = Mathf.Max(0.1f, BeadVisualWidthMultiplier) * shapeMul;
            float thicknessMul = Mathf.Max(0.1f, BeadVisualThicknessMultiplier) * shapeMul;
            return new Vector3(scaled.x * widthMul, scaled.y * thicknessMul, scaled.z * widthMul);
        }

        internal float ResolveBeadStackThicknessScale(string shapeId = null)
        {
            float shapeMul = Mathf.Max(0.1f, BeadShapeVisualScale(shapeId));
            return WaxBeadShapeMeshes.VisualThicknessScale * Mathf.Max(0.1f, BeadVisualThicknessMultiplier) * shapeMul;
        }

        // 項目395: 実プレイで押す工程完了後（冷やす工程の間）の冷却速度に掛ける専用加速倍率（仮値 2.0）。
        internal const float DefaultPostPressCoolingSpeedMultiplier = 2f;
        public float PostPressCoolingSpeedMultiplier = DefaultPostPressCoolingSpeedMultiplier;

        internal float ResolvePostPressCoolingSpeedMultiplier()
            => float.IsFinite(PostPressCoolingSpeedMultiplier) && PostPressCoolingSpeedMultiplier > 0f
                ? Mathf.Max(1f, PostPressCoolingSpeedMultiplier)
                : DefaultPostPressCoolingSpeedMultiplier;
    }

    internal static class WaxBalance
    {
        // Resources.Load は MonoBehaviour のコンストラクタや静的初期化子からは呼べないため、
        // 設定の読み込みは静的コンストラクタでは行わず、初回アクセス時に遅延させる。
        private static WaxBalanceConfig current;
        private static WaxBalanceConfig overrideConfig;

        internal static WaxBalanceConfig Current
        {
            get
            {
                if (overrideConfig != null) return overrideConfig;
                if (current == null)
                {
                    var config = Resources.Load<WaxBalanceConfig>("WaxBalanceConfig");
                    current = config != null ? config : ScriptableObject.CreateInstance<WaxBalanceConfig>();
                }
                return current;
            }
        }

        internal static System.IDisposable OverrideForChecks(WaxBalanceConfig config)
            => new ConfigOverrideScope(config);

        private sealed class ConfigOverrideScope : System.IDisposable
        {
            private readonly WaxBalanceConfig previous;
            private bool disposed;

            internal ConfigOverrideScope(WaxBalanceConfig next)
            {
                previous = overrideConfig;
                overrideConfig = next;
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                overrideConfig = previous;
            }
        }
    }
}
