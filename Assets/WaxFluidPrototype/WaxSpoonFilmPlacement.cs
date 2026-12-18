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

        internal WaxSpoonFilmPlacement(WaxSpoonFilm film, float splitX, float thickness, float heatingSeconds)
        {
            Film = film;
            heating = new WaxThinSheetPlacement(WaxParticleColor.RedIndex, splitX, thickness, heatingSeconds);
            Color mean = Color.black;
            foreach (WaxSpoonFilmColor part in film.Colors)
                mean += WaxParticleColor.ToColor(part.Units) * part.Fraction;
            ShaderColor = new Vector4(mean.r, mean.g, mean.b, 1f);
        }

        internal bool TryStartHeating(WaxFluidSimulation fluid) => heating.TryStartHeating(fluid);
        internal void AdvanceHeating(WaxFluidSimulation fluid) => heating.AdvanceHeating(fluid);
    }
}
