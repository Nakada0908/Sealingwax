#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxBalanceChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            var defaults = ScriptableObject.CreateInstance<WaxBalanceConfig>();
            try
            {
                CheckDefaults(defaults);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(defaults);
            }
            onJudgmentLine?.Invoke("PASS 251 金額・経済バランス設定の全初期値");

            Require(WaxBuyback.PriceYen == 150 && WaxFreeRefill.MoneyThresholdYen == 300,
                "251 買取価格または無料補充のしきい値が一致しません。");
            onJudgmentLine?.Invoke("PASS 251 買取価格150円・無料補充のしきい値300円");

            var traits = new WaxPieceTraits { DominantColourId = "red", HeadId = "rose" };
            var none = WaxCustomerEvaluation.Evaluate(traits, new WaxCustomerPreference
            {
                WantsGlitter = true,
                WantsMarble = true,
                WantsBubbleFree = true,
            });
            Require(none.Matches == 0 && none.PurchaseProbabilityPercent == 80 && none.PriceYen == 300,
                "251 0合致の評価が一致しません。");

            var all = WaxCustomerEvaluation.Evaluate(traits, new WaxCustomerPreference
            {
                ColourId = traits.DominantColourId,
                HeadId = traits.HeadId,
            });
            Require(all.Matches == 5 && all.PurchaseProbabilityPercent == 95 && all.PriceYen == 800,
                "251 5合致の評価が一致しません。");
            onJudgmentLine?.Invoke("PASS 251 0合致で80%・300円、5合致で95%・800円");
            yield break;
        }

        private static void CheckDefaults(WaxBalanceConfig config)
        {
            Require(config.ColourPriceRed == 450 &&
                config.ColourPriceGold == 600 &&
                config.ColourPriceWhite == 450 &&
                config.ColourPriceBlue == 500 &&
                config.ColourPriceGreen == 500 &&
                config.ColourPriceBlack == 500 &&
                config.ColourPricePink == 500 &&
                config.ColourPricePurple == 500 &&
                config.ColourPriceOrange == 500 &&
                config.ColourPriceBrown == 450 &&
                config.ColourPriceYellow == 450 &&
                config.ColourPriceLightBlue == 500 &&
                config.ColourPriceYellowGreen == 500 &&
                config.ColourPriceMint == 500 &&
                config.ColourPriceGray == 450 &&
                config.ColourPriceCream == 450 &&
                config.ColourPriceNavy == 500,
                "251 色の袋価格の初期値が一致しません。");
            Require(config.CustomColourPricePerPieceYen == 100,
                "251 特注色の単価の初期値が一致しません。");
            Require(config.MouldPriceHeartYen == 600 &&
                config.MouldPriceStarYen == 600 &&
                config.MouldPriceSphereYen == 600 &&
                config.MouldPriceSunflowerYen == 800 &&
                config.MouldPriceDuckYen == 800 &&
                config.MouldPricePawYen == 600,
                "251 モールド価格の初期値が一致しません。");
            Require(config.HeadPriceSmallYen == 800 &&
                config.HeadPriceLargeYen == 1200 &&
                config.PatternHeadPriceYen == 1500,
                "251 ヘッド価格の初期値が一致しません。");
            Require(config.FurnacePriceQuietKilnYen == 3000 &&
                config.FurnacePriceAstralYen == 8000,
                "251 炉価格の初期値が一致しません。");
            Require(config.GlitterPacketPriceYen == 50 &&
                config.GlitterPacketGrams == 0.1,
                "251 ラメの価格と量の初期値が一致しません。");
            Require(config.BuybackPriceYen == 150 &&
                config.FreeRefillMoneyThresholdYen == 300 &&
                config.FreeRefillWorkPieces == 5 &&
                config.StartingMoneyYen == 500,
                "251 買取・無料補充・初期所持金の初期値が一致しません。");
            Require(config.EvaluationBaseProbabilityPercent == 80 &&
                config.EvaluationProbabilityPerMatch == 3 &&
                config.EvaluationBasePriceYen == 300 &&
                config.EvaluationPricePerMatchYen == 100,
                "251 客の評価の初期値が一致しません。");
            Require(config.ReuseRetentionRatio == 0.8 &&
                config.ReuseStockCapGrams == 100,
                "251 再利用の初期値が一致しません。");
            Require(config.RandomShopMinFactor == 0.8 &&
                config.RandomShopMaxFactor == 1.3,
                "251 ランダム枠の価格係数の初期値が一致しません。");
        }
    }
}
#endif
