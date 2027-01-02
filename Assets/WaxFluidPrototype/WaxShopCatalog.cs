using System;
using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    internal sealed class WaxMouldDefinition
    {
        internal string MouldId;
        internal long PriceYen;
        internal bool IsDefaultOwned;
    }

    internal static class WaxShopCatalog
    {
        internal const decimal BagGrams = 50m;
        internal const int BagBeadEquivalent = 166;

        internal sealed class Sku
        {
            internal readonly string ColourId;
            internal readonly int PaletteIndex;
            internal readonly long YenPerBag;
            internal long YenPerPiece => Math.Max(1L,
                (long)Math.Round(YenPerBag / (decimal)BagBeadEquivalent, MidpointRounding.AwayFromZero));

            internal Sku(string colourId, int paletteIndex, long yenPerBag)
            {
                ColourId = colourId;
                PaletteIndex = paletteIndex;
                YenPerBag = yenPerBag;
            }
        }

        // 価格は WaxBalance（Resources.Load を伴う）から読むため、静的初期化子では構築せず初回アクセス時に遅延させる。
        private static IReadOnlyList<Sku> colours;
        private static Dictionary<string, Sku> coloursById;
        private static IReadOnlyList<WaxMouldDefinition> allMoulds;
        private static Dictionary<string, WaxMouldDefinition> mouldsById;

        // 基礎色の暫定価格（円／袋・1袋50g）。パレットの順に並べる。
        internal static IReadOnlyList<Sku> Colours
        {
            get { EnsureColoursLoaded(); return colours; }
        }

        // モールドの暫定価格（円）。
        internal static IReadOnlyList<WaxMouldDefinition> AllMoulds
        {
            get { EnsureMouldsLoaded(); return allMoulds; }
        }

        private static void EnsureColoursLoaded()
        {
            if (colours != null) return;
            var list = Array.AsReadOnly(new Sku[]
            {
                new("red", WaxParticleColor.RedIndex, WaxBalance.Current.ColourPriceRed),
                new("gold", WaxParticleColor.GoldIndex, WaxBalance.Current.ColourPriceGold),
                new("white", 2, WaxBalance.Current.ColourPriceWhite),
                new("blue", 3, WaxBalance.Current.ColourPriceBlue),
                new("green", 4, WaxBalance.Current.ColourPriceGreen),
                new("black", WaxParticleColor.BlackIndex, WaxBalance.Current.ColourPriceBlack),
                new("pink", 6, WaxBalance.Current.ColourPricePink),
                new("purple", 7, WaxBalance.Current.ColourPricePurple),
                new("orange", 8, WaxBalance.Current.ColourPriceOrange),
                new("brown", 9, WaxBalance.Current.ColourPriceBrown),
                new("yellow", 10, WaxBalance.Current.ColourPriceYellow),
                new("lightblue", 11, WaxBalance.Current.ColourPriceLightBlue),
                new("yellowgreen", 12, WaxBalance.Current.ColourPriceYellowGreen),
                new("mint", 13, WaxBalance.Current.ColourPriceMint),
                new("gray", 14, WaxBalance.Current.ColourPriceGray),
                new("cream", 15, WaxBalance.Current.ColourPriceCream),
                new("navy", 16, WaxBalance.Current.ColourPriceNavy),
            });
            var index = new Dictionary<string, Sku>(list.Count, StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                if (!index.ContainsKey(list[i].ColourId)) index.Add(list[i].ColourId, list[i]);
            }
            coloursById = index;
            colours = list;
        }

        private static void EnsureMouldsLoaded()
        {
            if (allMoulds != null) return;
            var list = Array.AsReadOnly(new WaxMouldDefinition[]
            {
                new() { MouldId = ShapeId, PriceYen = 0, IsDefaultOwned = true },
                new() { MouldId = "heart", PriceYen = WaxBalance.Current.MouldPriceHeartYen },
                new() { MouldId = "star", PriceYen = WaxBalance.Current.MouldPriceStarYen },
                new() { MouldId = "sphere", PriceYen = WaxBalance.Current.MouldPriceSphereYen },
                new() { MouldId = "sunflower", PriceYen = WaxBalance.Current.MouldPriceSunflowerYen },
                new() { MouldId = "duck", PriceYen = WaxBalance.Current.MouldPriceDuckYen },
                new() { MouldId = "paw", PriceYen = WaxBalance.Current.MouldPricePawYen },
            });
            var index = new Dictionary<string, WaxMouldDefinition>(list.Count, StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                if (!index.ContainsKey(list[i].MouldId)) index.Add(list[i].MouldId, list[i]);
            }
            mouldsById = index;
            allMoulds = list;
        }

        internal const WaxKind Kind = WaxKind.Tenacious;
        internal const string ShapeId = "octagon";
        internal const int DefaultOctagonMouldModelNumber = 27;
        internal const WaxGlitterKind GlitterKind = WaxGlitterKind.None;
        internal const long GlitterUnits = 0;
        internal const bool IsReuse = false;

        internal static bool IsDefaultOwnedToolNumber(int number) => number == DefaultOctagonMouldModelNumber;

        // 静的初期化子から Resources.Load を呼ばないよう、AllMoulds を経由せず既知形状を判定する。
        internal static string NormalizeShapeId(string shapeId)
        {
            if (string.IsNullOrEmpty(shapeId)) return ShapeId;
            if (shapeId == ShapeId || shapeId == "sphere" || WaxBeadShapeMeshes.Outlines.ContainsKey(shapeId))
                return shapeId;
            return ShapeId;
        }

        internal static Sku Find(string colourId)
        {
            if (string.IsNullOrEmpty(colourId)) return null;
            EnsureColoursLoaded();
            return coloursById.TryGetValue(colourId, out var sku) ? sku : null;
        }

        internal static WaxMouldDefinition FindMould(string mouldId)
        {
            if (string.IsNullOrEmpty(mouldId)) return null;
            EnsureMouldsLoaded();
            return mouldsById.TryGetValue(mouldId, out var mould) ? mould : null;
        }
    }
}
