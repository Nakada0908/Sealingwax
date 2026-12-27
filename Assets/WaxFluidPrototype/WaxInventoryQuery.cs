using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxInventorySort { Hue, Amount, Recent }

    internal static class WaxInventoryQuery
    {
        internal static List<WaxLot> Sort(IReadOnlyList<WaxLot> lots, WaxInventorySort mode)
        {
            var ordered = mode switch
            {
                WaxInventorySort.Amount => lots.OrderByDescending(lot => lot.AmountGrams),
                WaxInventorySort.Recent => lots.OrderByDescending(lot => lot.LastUsedSeq),
                _ => lots.OrderBy(lot =>
                {
                    float hue = HueOf(lot.MeanColor);
                    return hue < 0f ? 1f : hue;
                })
            };
            return ordered.ThenBy(lot => lot.LotId).ToList();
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
            => lots.OrderBy(lot =>
            {
                Color delta = lot.MeanColor - target;
                return delta.r * delta.r + delta.g * delta.g + delta.b * delta.b;
            }).ThenBy(lot => lot.LotId).Take(maxResults).ToList();
    }
}
