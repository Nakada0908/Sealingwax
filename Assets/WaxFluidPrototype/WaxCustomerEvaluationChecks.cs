#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxCustomerEvaluationChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            CheckEvaluation();
            onJudgmentLine?.Invoke("PASS 236b 合致数・購入確率・価格と色・柄・ラメの個別判定");

            var red = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 1000);
            var blue = WaxColorTotals.FromUnits(WaxParticleColor.Palette[WaxShopCatalog.Find("blue").PaletteIndex].Units, 1000);
            Require(!WaxCustomerEvaluation.EstimateIsMarble(red) &&
                WaxCustomerEvaluation.EstimateIsMarble(red + blue) &&
                !WaxCustomerEvaluation.EstimateIsMarble(red * 9 + blue) &&
                WaxCustomerEvaluation.EstimateIsMarble(red * 4 + blue) &&
                !WaxCustomerEvaluation.EstimateIsMarble(WaxColorTotals.Zero),
                "236b マーブル判定が一致しません。");
            onJudgmentLine?.Invoke("PASS 236b 純赤・赤青50対50・90対10・80対20・全0のマーブル判定");

            var piece = new WaxFinishedPiece { ColourTotals = red, HeadId = "rose" };
            var plain = WaxCustomerEvaluation.TraitsFromPiece(piece, true);
            Require(plain.DominantColourId == "red" && plain.HeadId == piece.HeadId &&
                !plain.HasGlitter && !plain.IsMarble && plain.IsBubbleFree,
                "236b 純赤の完成品の特徴が一致しません。");

            piece.ColourTotals = red * 4 + blue;
            piece.GlitterKind = WaxGlitterKind.Gold;
            piece.GlitterUnits = 1;
            var glitter = WaxCustomerEvaluation.TraitsFromPiece(piece, false);
            Require(glitter.HasGlitter && glitter.IsMarble && !glitter.IsBubbleFree,
                "236b ラメ入りの完成品の特徴が一致しません。");
            onJudgmentLine?.Invoke("PASS 236b 完成品の代表色・柄・ラメ・マーブルと気泡なしフラグ");
            yield break;
        }

        private static void CheckEvaluation()
        {
            var traits = new WaxPieceTraits
            {
                DominantColourId = "red",
                HeadId = "rose",
                HasGlitter = true,
                IsMarble = true,
                IsBubbleFree = true,
            };
            var preference = new WaxCustomerPreference
            {
                ColourId = "red",
                HeadId = "rose",
                WantsGlitter = true,
                WantsMarble = true,
                WantsBubbleFree = true,
            };
            var all = WaxCustomerEvaluation.Evaluate(traits, preference);
            Require(all.Matches == 5 && all.PurchaseProbabilityPercent == 95 && all.PriceYen == 800,
                "236b 全合致の評価が一致しません。");

            preference.ColourId = "blue";
            Require(WaxCustomerEvaluation.Evaluate(traits, preference).Matches == 4,
                "236b 色の不一致で合致数が1減りません。");
            preference.HeadId = "star";
            var three = WaxCustomerEvaluation.Evaluate(traits, preference);
            Require(three.Matches == 3 && three.PurchaseProbabilityPercent == 89 && three.PriceYen == 600,
                "236b 色と柄が不一致の評価が一致しません。");
            preference.WantsGlitter = false;
            Require(WaxCustomerEvaluation.Evaluate(traits, preference).Matches == 2,
                "236b ラメの不一致で合致数が1減りません。");

            preference.WantsMarble = false;
            preference.WantsBubbleFree = false;
            var none = WaxCustomerEvaluation.Evaluate(traits, preference);
            Require(none.Matches == 0 && none.PurchaseProbabilityPercent == 80 && none.PriceYen == 300,
                "236b 合致なしの評価が一致しません。");

            Require(WaxCustomerEvaluation.Evaluate(new WaxPieceTraits(), new WaxCustomerPreference()).Matches == 3,
                "236b 色と柄が両方とも null の場合は不一致です。");
        }
    }
}
#endif
