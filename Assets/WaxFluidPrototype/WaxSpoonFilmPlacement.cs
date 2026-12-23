using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxSpoonFilmPlacement
    {
        // Share the existing sheet's thickness limits and emboss heating sequence.
        private readonly WaxThinSheetPlacement heating;
        private readonly Vector4[] marbleColors;

        internal WaxSpoonFilm Film { get; }
        internal float SplitX => heating.SplitX;
        internal float CenterZ { get; }
        internal WaxSheetSize Size => Film.Size;
        internal float Thickness => heating.Thickness;
        internal float HeatingSeconds => heating.HeatingSeconds;
        internal float ElapsedSeconds => heating.ElapsedSeconds;
        internal bool IsHeating => heating.IsHeating;
        internal bool ReadyToPress => heating.ReadyToPress;
        internal Vector4 ShaderShape => heating.ShaderShape;
        internal Vector4 ShaderColor { get; }
        internal WaxThinSheetShaderData ShaderData
        {
            get
            {
                var contour = new Vector4(SplitX, CenterZ, WaxSheetSizes.RadiusMm(Size),
                    WaxSheetSizes.NormalizeSeed(Film.MarbleSeed));
                var style = new Vector4(WaxPoolFilmPlacement.NormalCoverage, 0f, 0f, 0f);
                return new WaxThinSheetShaderData(ShaderShape, ShaderColor, contour, style, marbleColors);
            }
        }

        internal static Color MeanLinearColor(WaxSpoonFilm film)
        {
            Color mean = Color.black;
            foreach (WaxSpoonFilmColor part in film.Colors)
                mean += WaxParticleColor.ToColor(part.Units) * part.Fraction;
            return mean;
        }

        internal static Vector4[] BuildMarbleColors(WaxSpoonFilm film)
        {
            var sorted = new WaxSpoonFilmColor[film.Colors.Length];
            Array.Copy(film.Colors, sorted, sorted.Length);
            Array.Sort(sorted, static (left, right) => right.Fraction.CompareTo(left.Fraction));

            // Keep the old float normalization and boundary arithmetic for up to three colors.
            // For longer histograms use double accumulation so even one-particle bands survive.
            float total = 0f;
            double preciseTotal = 0.0;
            foreach (WaxSpoonFilmColor part in sorted)
            {
                total += part.Fraction;
                preciseTotal += part.Fraction;
            }
            var packed = new Vector4[sorted.Length];
            float boundary = 0f;
            double preciseBoundary = 0.0;
            for (int i = 0; i < sorted.Length; i++)
            {
                WaxSpoonFilmColor part = sorted[i];
                if (sorted.Length <= 3) boundary += part.Fraction / total;
                else
                {
                    preciseBoundary += part.Fraction;
                    boundary = (float)(preciseBoundary / preciseTotal);
                }
                Color col = WaxParticleColor.ToColor(part.Units);
                packed[i] = new Vector4(col.r, col.g, col.b, boundary);
            }
            return packed;
        }

        internal WaxSpoonFilmPlacement(WaxSpoonFilm film, float splitX, float thickness, float heatingSeconds,
            float centerZ = 0f)
        {
            Film = film ?? throw new ArgumentNullException(nameof(film));
            CenterZ = centerZ;
            heating = new WaxThinSheetPlacement(WaxParticleColor.RedIndex, splitX, thickness, heatingSeconds,
                centerZ, film.Size, film.MarbleSeed);
            Color mean = MeanLinearColor(film);
            ShaderColor = new Vector4(mean.r, mean.g, mean.b, 1f);
            marbleColors = BuildMarbleColors(film);
        }

        internal bool TryStartHeating(WaxFluidSimulation fluid) => heating.TryStartHeating(fluid);
        internal void CompleteHeatingInstantlyForDebug(WaxFluidSimulation fluid) => heating.CompleteHeatingInstantlyForDebug(fluid);
        internal void AdvanceHeating(WaxFluidSimulation fluid) => heating.AdvanceHeating(fluid);
    }

    internal sealed class WaxPoolFilmPlacement
    {
        internal const float NormalThickness = WaxThinSheetPlacement.DefaultThickness;
        internal const float NormalCoverage = 0.90f;

        private readonly Color linearColor;
        private readonly Vector4[] marbleColors;

        internal WaxSpoonFilm Film { get; }
        internal Vector2 CenterXZ { get; }
        internal WaxSheetSize Size => Film.Size;
        internal bool Consumed { get; private set; }
        internal float Thickness => Consumed ? 0f : NormalThickness;
        internal float Coverage => NormalCoverage;
        internal Vector4 ShaderShape => new(CenterXZ.x, Thickness, 1f, Consumed ? 1f : 0f);
        internal Vector4 ShaderColor => new(linearColor.r, linearColor.g, linearColor.b, Coverage);
        internal WaxThinSheetShaderData ShaderData
        {
            get
            {
                var contour = new Vector4(CenterXZ.x, CenterXZ.y, WaxSheetSizes.RadiusMm(Size),
                    WaxSheetSizes.NormalizeSeed(Film.MarbleSeed));
                var style = new Vector4(1f, 0f, 0f, 0f);
                return new WaxThinSheetShaderData(ShaderShape, ShaderColor, contour, style, marbleColors);
            }
        }

        internal WaxPoolFilmPlacement(WaxSpoonFilm film, Vector2 centerXZ = default)
        {
            Film = film ?? throw new ArgumentNullException(nameof(film));
            CenterXZ = centerXZ;
            linearColor = WaxSpoonFilmPlacement.MeanLinearColor(film);
            marbleColors = WaxSpoonFilmPlacement.BuildMarbleColors(film);
        }

        internal void MarkConsumed()
        {
            Consumed = true;
        }
    }
}
