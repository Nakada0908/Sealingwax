using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxSpoonFilmPlacement
    {
        // Share the existing sheet's thickness limits and emboss heating sequence.
        private readonly WaxThinSheetPlacement heating;

        internal WaxSpoonFilm Film { get; }
        internal float SplitX => heating.SplitX;
        internal float Thickness => heating.Thickness;
        internal float HeatingSeconds => heating.HeatingSeconds;
        internal float ElapsedSeconds => heating.ElapsedSeconds;
        internal bool IsHeating => heating.IsHeating;
        internal bool ReadyToPress => heating.ReadyToPress;
        internal Vector4 ShaderShape => heating.ShaderShape;
        internal Vector4 ShaderColor { get; }

        internal static Color MeanLinearColor(WaxSpoonFilm film)
        {
            Color mean = Color.black;
            foreach (WaxSpoonFilmColor part in film.Colors)
                mean += WaxParticleColor.ToColor(part.Units) * part.Fraction;
            return mean;
        }

        internal WaxSpoonFilmPlacement(WaxSpoonFilm film, float splitX, float thickness, float heatingSeconds)
        {
            Film = film;
            heating = new WaxThinSheetPlacement(WaxParticleColor.RedIndex, splitX, thickness, heatingSeconds);
            Color mean = MeanLinearColor(film);
            ShaderColor = new Vector4(mean.r, mean.g, mean.b, 1f);
        }

        internal bool TryStartHeating(WaxFluidSimulation fluid) => heating.TryStartHeating(fluid);
        internal void AdvanceHeating(WaxFluidSimulation fluid) => heating.AdvanceHeating(fluid);
    }

    internal sealed class WaxPoolFilmPlacement
    {
        internal const float NormalThickness = WaxThinSheetPlacement.DefaultThickness;
        internal const float ThinThickness = WaxThinSheetPlacement.MinThickness;
        internal const float NormalCoverage = 0.90f;
        internal const float ThinCoverage = 0.42f;

        private readonly Color linearColor;

        internal WaxSpoonFilm Film { get; }
        internal WaxSpoonFilmGrade Grade => Film.Grade;
        internal bool Consumed { get; private set; }
        internal float Thickness => Consumed ? 0f : Grade == WaxSpoonFilmGrade.Normal ? NormalThickness : ThinThickness;
        internal float Coverage => Grade == WaxSpoonFilmGrade.Normal ? NormalCoverage : ThinCoverage;
        internal Vector4 ShaderShape => new(0f, Thickness, 1f, Consumed ? 1f : 0f);
        internal Vector4 ShaderColor => new(linearColor.r, linearColor.g, linearColor.b, Coverage);

        internal WaxPoolFilmPlacement(WaxSpoonFilm film)
        {
            Film = film ?? throw new ArgumentNullException(nameof(film));
            linearColor = WaxSpoonFilmPlacement.MeanLinearColor(film);
        }

        internal void MarkConsumed()
        {
            Consumed = true;
        }
    }
}
