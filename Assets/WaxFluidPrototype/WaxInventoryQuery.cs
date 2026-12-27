using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxInventorySort { Hue, Amount, Recent }

    internal static class WaxInventoryQuery
    {
        private static readonly Comparison<WaxLot> HueComparison = CompareHue;
        private static readonly Comparison<WaxLot> AmountComparison = CompareAmount;
        private static readonly Comparison<WaxLot> RecentComparison = CompareRecent;

        internal static List<WaxLot> Sort(IReadOnlyList<WaxLot> lots, WaxInventorySort mode)
        {
            var result = new List<WaxLot>(lots.Count);
            SortInto(lots, mode, result);
            return result;
        }

        internal static void SortInto(IReadOnlyList<WaxLot> lots, WaxInventorySort mode, List<WaxLot> destination)
        {
            destination.Clear();
            if (destination.Capacity < lots.Count) destination.Capacity = lots.Count;
            for (int i = 0; i < lots.Count; i++)
                destination.Add(lots[i]);

            Comparison<WaxLot> comparison = mode switch
            {
                WaxInventorySort.Amount => AmountComparison,
                WaxInventorySort.Recent => RecentComparison,
                _ => HueComparison,
            };
            destination.Sort(comparison);
        }

        private static int CompareHue(WaxLot a, WaxLot b)
        {
            float hueA = HueOf(a.MeanColor);
            float hueB = HueOf(b.MeanColor);
            if (hueA < 0f) hueA = 1f;
            if (hueB < 0f) hueB = 1f;
            int compare = hueA.CompareTo(hueB);
            return compare != 0 ? compare : a.LotId.CompareTo(b.LotId);
        }

        private static int CompareAmount(WaxLot a, WaxLot b)
        {
            int compare = b.AmountGrams.CompareTo(a.AmountGrams);
            return compare != 0 ? compare : a.LotId.CompareTo(b.LotId);
        }

        private static int CompareRecent(WaxLot a, WaxLot b)
        {
            int compare = b.LastUsedSeq.CompareTo(a.LastUsedSeq);
            return compare != 0 ? compare : a.LotId.CompareTo(b.LotId);
        }

        internal static float HueOf(Color colour)
        {
            Color.RGBToHSV(colour, out float hue, out float saturation, out _);
            return saturation < 0.0001f ? -1f : hue;
        }

        internal static bool TryParseHex(string text, out Color colour)
        {
            colour = default;
            if (text == null) return false;
            if (text.Length == 7 && text[0] == '#') text = text.Substring(1);
            if (text.Length != 6 || text.IndexOf('\0') >= 0 || !int.TryParse(text, NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out int rgb)) return false;

            colour = new Color((rgb >> 16) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);
            return true;
        }

        internal static List<WaxLot> NearestByColour(IReadOnlyList<WaxLot> lots, Color target, int maxResults)
        {
            int capacity = maxResults > 0 ? Math.Min(lots.Count, maxResults) : 0;
            var result = new List<WaxLot>(capacity);
            NearestByColourInto(lots, target, maxResults, result);
            return result;
        }

        internal static void NearestByColourInto(IReadOnlyList<WaxLot> lots, Color target, int maxResults,
            List<WaxLot> destination)
        {
            destination.Clear();
            if (maxResults <= 0 || lots.Count == 0) return;

            if (destination.Capacity < lots.Count) destination.Capacity = lots.Count;
            for (int i = 0; i < lots.Count; i++)
                destination.Add(lots[i]);

            destination.Sort(new ColourDistanceComparer(target));
            if (destination.Count > maxResults)
                destination.RemoveRange(maxResults, destination.Count - maxResults);
        }

        private readonly struct ColourDistanceComparer : IComparer<WaxLot>
        {
            private readonly Color target;

            internal ColourDistanceComparer(Color target) => this.target = target;

            public int Compare(WaxLot a, WaxLot b)
            {
                Color deltaA = a.MeanColor - target;
                float distanceA = deltaA.r * deltaA.r + deltaA.g * deltaA.g + deltaA.b * deltaA.b;
                Color deltaB = b.MeanColor - target;
                float distanceB = deltaB.r * deltaB.r + deltaB.g * deltaB.g + deltaB.b * deltaB.b;
                int compare = distanceA.CompareTo(distanceB);
                return compare != 0 ? compare : a.LotId.CompareTo(b.LotId);
            }
        }
    }
}
