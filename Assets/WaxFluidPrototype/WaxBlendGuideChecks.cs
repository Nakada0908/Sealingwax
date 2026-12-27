#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxBlendGuideChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("目標色からの調合逆算", 0f) == true) yield break;

            var state = new WaxProductState
            {
                UnlockedColourIds = { "red", "gold" },
                Lots = { Lot(1, WaxParticleColor.RedUnits, 5), Lot(2, WaxParticleColor.GoldUnits, 7) }
            };
            var red = WaxParticleColor.Red;
            var gold = WaxParticleColor.Gold;
            var blue = WaxParticleColor.Blue;
            var pure = Guide(state, red, 5, WaxGuideClass.MakeableWithStock);
            Require(pure.Steps.Count == 1 && pure.Steps[0].LotId == 1 && pure.ColourDifference <= WaxBlendGuide.Tolerance,
                "238b 赤単色の在庫ガイドが不一致です。");

            var half = Guide(state, (red + gold) * 0.5f, 4, WaxGuideClass.MakeableWithStock);
            Require(half.Steps.Count == 2 && half.Steps.All(step => step.Pieces == 2) &&
                half.ColourDifference <= WaxBlendGuide.Tolerance, "238b 赤と金の等量調合が不一致です。");
            onJudgmentLine?.Invoke("PASS 238b 赤単色と赤・金の等量調合");

            var outside = Guide(state, blue, 5, WaxGuideClass.OutOfRange);
            Require(outside.ColourDifference > WaxBlendGuide.Tolerance &&
                outside.Steps.All(step => step.ColourId == null), "238b 未解放の青の判定が不一致です。");
            state.UnlockedColourIds.Add("blue");
            var purchase = Guide(state, blue, 5, WaxGuideClass.NeedsPurchase);
            Require(purchase.Steps.Count == 1 && purchase.Steps[0].ColourId == "blue" &&
                purchase.ColourDifference <= WaxBlendGuide.Tolerance, "238b 青の購入ステップが不一致です。");

            var shortage = new WaxProductState
            {
                UnlockedColourIds = { "red" },
                Lots = { Lot(1, WaxParticleColor.RedUnits, 1) }
            };
            var split = Guide(shortage, red, 5, WaxGuideClass.NeedsPurchase);
            Require(split.Steps.Count == 2 && split.Steps.Any(step => step.LotId == 1 && step.Grams == 0.3m) &&
                split.Steps.Any(step => step.ColourId == "red" && step.Pieces == 4),
                "238b 赤の在庫1粒と購入4粒の内訳が不一致です。");
            onJudgmentLine?.Invoke("PASS 238b 青の解放前後の判定と赤の不足分の購入");

            // 248 と同じ目標色では、連続解に微小な黒の係数が生じる。
            var redBlueState = new WaxProductState
            {
                UnlockedColourIds = { "red", "blue", "black" },
                Lots = { Lot(1, WaxParticleColor.RedUnits, 5) }
            };
            var redBlue = Guide(redBlueState, (red + blue) * 0.5f, 4, WaxGuideClass.NeedsPurchase);
            Require(redBlue.ColourDifference <= WaxBlendGuide.Tolerance && redBlue.Steps.Count == 2 &&
                redBlue.Steps.Any(step => step.LotId == 1 && step.Pieces == 2) &&
                redBlue.Steps.Any(step => step.ColourId == "blue" && step.Pieces == 2),
                "238b 赤と青の等量調合で在庫の赤2粒と購入する青2粒が選ばれませんでした。");
            onJudgmentLine?.Invoke("PASS 238b 黒の解放時も赤2粒と購入する青2粒で等量調合");

            Color target = (red + gold * 7f) * 0.125f;
            var rounded = Guide(state, target, 5, WaxGuideClass.IntegerInexact);
            Require(rounded.ColourDifference > WaxBlendGuide.Tolerance &&
                rounded.Steps.Any(step => step.LotId == 1 && step.Pieces == 1) &&
                rounded.Steps.Any(step => step.LotId == 2 && step.Pieces == 4),
                "238b 赤1対金7の5粒への丸めが不一致です。");
            var exact = Guide(state, target, 8, WaxGuideClass.MakeableWithStock);
            Require(exact.ColourDifference <= WaxBlendGuide.Tolerance &&
                exact.Steps.Any(step => step.LotId == 1 && step.Pieces == 1) &&
                exact.Steps.Any(step => step.LotId == 2 && step.Pieces == 7),
                "238b 赤1対金7の8粒での調合が不一致です。");
            var repeat = Guide(state, target, 8, WaxGuideClass.MakeableWithStock);
            Require(exact.PredictedColour.Equals(repeat.PredictedColour) &&
                exact.ColourDifference.Equals(repeat.ColourDifference) &&
                exact.Steps.Select(StepValues).SequenceEqual(repeat.Steps.Select(StepValues)),
                "238b 同じ入力で結果が変わりました。");
            onJudgmentLine?.Invoke("PASS 238b 赤1対金7の5粒・8粒での判定と決定性");

            Reject(state, red, 0);
            Reject(state, new Color(-0.1f, 0f, 0f), 1);
            Reject(state, new Color(0f, 1.1f, 0f), 1);
            Reject(state, new Color(0f, 0f, float.NaN), 1);
            Reject(state, new Color(0f, 0f, 0f, float.PositiveInfinity), 1);
            onJudgmentLine?.Invoke("PASS 238b 不正な粒数と目標色の拒否");
            yield return null;
        }

        private static WaxLot Lot(long id, Vector3Int units, int pieces) =>
            new(id, WaxShopCatalog.ShapeId, pieces * WaxBeadMelting.GramsPerBead,
                WaxColorTotals.FromUnits(units, pieces * WaxBeadMelting.ParticlesPerBead),
                WaxKind.Tenacious, WaxGlitterKind.None, 0, false);

        private static WaxBlendGuideResult Guide(WaxProductState state, Color target, int pieces, WaxGuideClass expected)
        {
            Require(WaxBlendGuide.FindGuide(state, target, pieces, out var result) && result.Class == expected,
                $"238b 調合ガイドの分類が不一致です。期待値 {expected}");
            Require(result.Steps.Sum(step => step.Pieces) == pieces && result.Steps.All(step =>
                step.Pieces > 0 && step.Grams == step.Pieces * WaxBeadMelting.GramsPerBead &&
                (step.LotId == 0 ? state.UnlockedColourIds.Contains(step.ColourId) : step.ColourId == null)),
                "238b 材料ID、粒数またはグラム数が不一致です。");
            return result;
        }

        private static (long, string, int, decimal) StepValues(WaxGuideStep step) =>
            (step.LotId, step.ColourId, step.Pieces, step.Grams);

        private static void Reject(WaxProductState state, Color target, int pieces)
        {
            Require(!WaxBlendGuide.FindGuide(state, target, pieces, out var result) && result == null,
                "238b 不正な入力が拒否されませんでした。");
        }
    }
}
#endif
