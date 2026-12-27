using System.Numerics;

namespace Sealingwax.Prototype
{
    internal sealed class WaxCustomerPreference
    {
        internal string ColourId;
        internal string HeadId;
        internal bool WantsGlitter;
        internal bool WantsMarble;
        internal bool WantsBubbleFree;
    }

    internal sealed class WaxPieceTraits
    {
        internal string DominantColourId;
        internal string HeadId;
        internal bool HasGlitter;
        internal bool IsMarble;
        internal bool IsBubbleFree;
    }

    internal sealed class WaxEvaluationResult
    {
        internal int Matches;
        internal int PurchaseProbabilityPercent;
        internal long PriceYen;
    }

    internal static class WaxCustomerEvaluation
    {
        internal static int BaseProbabilityPercent => WaxBalance.Current.EvaluationBaseProbabilityPercent;
        internal static int ProbabilityPerMatch => WaxBalance.Current.EvaluationProbabilityPerMatch;
        internal static long BasePriceYen => WaxBalance.Current.EvaluationBasePriceYen;
        internal static long PricePerMatchYen => WaxBalance.Current.EvaluationPricePerMatchYen;

        internal static string FormatPreference(WaxCustomerPreference preference)
        {
            if (preference == null) return "";
            string colour = FormatColourLabel(preference.ColourId);
            string head = FormatHeadLabel(preference.HeadId);
            string glitter = preference.WantsGlitter ? "あり" : "なし";
            string marble = preference.WantsMarble ? "あり" : "なし";
            string bubble = preference.WantsBubbleFree ? "なし" : "あり";
            return $"色:{colour} / 柄:{head} / ラメ:{glitter} / マーブル:{marble} / 気泡:{bubble}";
        }

        internal static string FormatPreferenceForDebug(WaxCustomerPreference preference, bool showDebug)
            => showDebug ? FormatPreference(preference) : "";

        internal static string FormatPreferenceForDebug(WaxProductState state, WaxCustomerPreference preference)
            => state != null && state.ShowCustomerPreferenceDebug ? FormatPreference(preference) : "";

        private static string FormatColourLabel(string colourId)
        {
            if (string.IsNullOrEmpty(colourId)) return "指定なし";
            var sku = WaxShopCatalog.Find(colourId);
            return sku != null ? $"{WaxParticleColor.Palette[sku.PaletteIndex].Name}({colourId})" : colourId;
        }

        private static string FormatHeadLabel(string headId)
        {
            if (string.IsNullOrEmpty(headId)) return "指定なし";
            var head = WaxHeadCatalog.Find(headId);
            return head != null ? $"{head.DisplayName}({headId})" : headId;
        }

        internal static WaxEvaluationResult Evaluate(WaxPieceTraits traits, WaxCustomerPreference preference)
        {
            int matches = 0;
            if (traits.DominantColourId != null && traits.DominantColourId == preference.ColourId) matches++;
            if (traits.HeadId != null && traits.HeadId == preference.HeadId) matches++;
            if (traits.HasGlitter == preference.WantsGlitter) matches++;
            if (traits.IsMarble == preference.WantsMarble) matches++;
            if (traits.IsBubbleFree == preference.WantsBubbleFree) matches++;

            return new WaxEvaluationResult
            {
                Matches = matches,
                PurchaseProbabilityPercent = BaseProbabilityPercent + matches * ProbabilityPerMatch,
                PriceYen = BasePriceYen + matches * PricePerMatchYen,
            };
        }

        internal static WaxPieceTraits TraitsFromPiece(WaxFinishedPiece piece, bool isBubbleFree)
        {
            return new WaxPieceTraits
            {
                DominantColourId = WaxRequestCatalog.DominantColourId(piece.ColourTotals),
                HeadId = piece.HeadId,
                HasGlitter = piece.GlitterKind != WaxGlitterKind.None && piece.GlitterUnits > 0,
                IsMarble = EstimateIsMarble(piece.ColourTotals),
                IsBubbleFree = isBubbleFree,
            };
        }

        internal static bool EstimateIsMarble(WaxColorTotals totals)
        {
            if (totals.IsZero) return false;

            var palette = WaxParticleColor.Palette;
            BigInteger totalSquared = Dot(totals, totals);
            BigInteger bestResidual = totalSquared;
            BigInteger bestDenominator = 1;
            bool enoughOfBoth = false;

            for (int i = 0; i < palette.Length; i++)
            {
                var a = WaxColorTotals.FromUnits(palette[i].Units);
                BigInteger aa = Dot(a, a);
                BigInteger at = Dot(a, totals);
                for (int j = i + 1; j < palette.Length; j++)
                {
                    var b = WaxColorTotals.FromUnits(palette[j].Units);
                    BigInteger bb = Dot(b, b);
                    BigInteger ab = Dot(a, b);
                    BigInteger bt = Dot(b, totals);

                    // 最小二乗の係数を共通分母の分数で保持し、20%の境界を正確に判定する。
                    BigInteger denominator = aa * bb - ab * ab;
                    BigInteger first = at * bb - bt * ab;
                    BigInteger second = bt * aa - at * ab;
                    if (first < 0)
                    {
                        first = 0;
                        second = BigInteger.Max(0, bt);
                        denominator = bb;
                    }
                    else if (second < 0)
                    {
                        first = BigInteger.Max(0, at);
                        second = 0;
                        denominator = aa;
                    }

                    // 残差の二乗は totals の二乗ノルムから射影の二乗ノルムを引いた値。
                    BigInteger residual = totalSquared * denominator - first * at - second * bt;
                    if (residual * bestDenominator >= bestResidual * denominator) continue;
                    bestResidual = residual;
                    bestDenominator = denominator;
                    enoughOfBoth = 5 * BigInteger.Min(first, second) >= first + second;
                }
            }

            // 相対残差が 5% 以下かを二乗して比較する。
            return enoughOfBoth && 400 * bestResidual <= totalSquared * bestDenominator;
        }

        private static BigInteger Dot(WaxColorTotals a, WaxColorTotals b)
        {
            return (BigInteger)a.R * b.R + (BigInteger)a.G * b.G + (BigInteger)a.B * b.B;
        }
    }
}
