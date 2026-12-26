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
        internal sealed class Sku
        {
            internal readonly string ColourId;
            internal readonly int PaletteIndex;
            internal readonly long YenPerPiece;

            internal Sku(string colourId, int paletteIndex, long yenPerPiece)
            {
                ColourId = colourId;
                PaletteIndex = paletteIndex;
                YenPerPiece = yenPerPiece;
            }
        }

        // 基礎色の暫定価格（円／粒）。パレットの順に並べる。
        internal static readonly IReadOnlyList<Sku> Colours = Array.AsReadOnly(new Sku[]
        {
            new("red", WaxParticleColor.RedIndex, 20),
            new("gold", WaxParticleColor.GoldIndex, 40),
            new("white", 2, 20),
            new("blue", 3, 30),
            new("green", 4, 30),
            new("black", WaxParticleColor.BlackIndex, 30),
            new("pink", 6, 30),
            new("purple", 7, 30),
            new("orange", 8, 30),
            new("brown", 9, 20),
        });

        // モールドの暫定価格（円）。
        internal static readonly IReadOnlyList<WaxMouldDefinition> AllMoulds = Array.AsReadOnly(new WaxMouldDefinition[]
        {
            new() { MouldId = "octagon", PriceYen = 0, IsDefaultOwned = true },
            new() { MouldId = "heart", PriceYen = 600 },
            new() { MouldId = "star", PriceYen = 600 },
            new() { MouldId = "sunflower", PriceYen = 800 },
            new() { MouldId = "duck", PriceYen = 800 },
        });

        internal const WaxKind Kind = WaxKind.Tenacious;
        internal const string ShapeId = "octagon";
        internal const WaxGlitterKind GlitterKind = WaxGlitterKind.None;
        internal const long GlitterUnits = 0;
        internal const bool IsReuse = false;

        internal static Sku Find(string colourId)
        {
            foreach (var sku in Colours)
                if (sku.ColourId == colourId) return sku;
            return null;
        }

        internal static WaxMouldDefinition FindMould(string mouldId)
        {
            foreach (var mould in AllMoulds)
                if (mould.MouldId == mouldId) return mould;
            return null;
        }
    }
}
