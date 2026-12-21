using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxSpoonFilmPlacement
    {
        // Share the existing sheet's thickness limits and emboss heating sequence.
        private readonly WaxThinSheetPlacement heating;
        private readonly Vector4 marbleA;
        private readonly Vector4 marbleB;
        private readonly Vector4 marbleC;

        internal WaxSpoonFilm Film { get; }
        internal float SplitX => heating.SplitX;
        internal float CenterZ { get; }
        internal WaxSheetSize Size { get; set; }
        internal WaxSheetPlacementMode PlacementMode { get => heating.PlacementMode; set => heating.PlacementMode = value; }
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
                bool thin = Film.Grade == WaxSpoonFilmGrade.Thin;
                float halfSign = PlacementMode == WaxSheetPlacementMode.LeftHalf ? -1f : 0f;
                var contour = new Vector4(SplitX, CenterZ, WaxSheetSizes.RadiusMm(Size),
                    WaxSheetSizes.NormalizeSeed(Film.MarbleSeed));
                var style = new Vector4(
                    thin ? WaxPoolFilmPlacement.ThinCoverage : WaxPoolFilmPlacement.NormalCoverage,
                    thin ? 1f : 0f, halfSign, 0f);
                return new WaxThinSheetShaderData(ShaderShape, ShaderColor, contour, style,
                    marbleA, marbleB, marbleC);
            }
        }

        internal static Color MeanLinearColor(WaxSpoonFilm film)
        {
            Color mean = Color.black;
            foreach (WaxSpoonFilmColor part in film.Colors)
                mean += WaxParticleColor.ToColor(part.Units) * part.Fraction;
            return mean;
        }

        internal static void BuildMarbleColors(WaxSpoonFilm film, out Vector4 a, out Vector4 b, out Vector4 c)
        {
            a = b = c = Vector4.zero;
            if (film == null || film.Colors == null || film.Colors.Length < 2) return;

            var sorted = new WaxSpoonFilmColor[film.Colors.Length];
            Array.Copy(film.Colors, sorted, sorted.Length);
            Array.Sort(sorted, static (left, right) => right.Fraction.CompareTo(left.Fraction));

            int count = Mathf.Min(3, sorted.Length);
            float total = 0f;
            for (int i = 0; i < count; i++)
                total += sorted[i].Fraction;
            if (total <= 0f) return;

            for (int i = 0; i < count; i++)
            {
                Color col = WaxParticleColor.ToColor(sorted[i].Units);
                var packed = new Vector4(col.r, col.g, col.b, sorted[i].Fraction / total);
                if (i == 0) a = packed;
                else if (i == 1) b = packed;
                else c = packed;
            }
        }

        internal WaxSpoonFilmPlacement(WaxSpoonFilm film, float splitX, float thickness, float heatingSeconds,
            float centerZ = 0f, WaxSheetSize size = WaxSheetSize.Medium,
            WaxSheetPlacementMode placementMode = WaxSheetPlacementMode.RightHalf)
        {
            Film = film;
            CenterZ = centerZ;
            Size = size;
            heating = new WaxThinSheetPlacement(WaxParticleColor.RedIndex, splitX, thickness, heatingSeconds,
                centerZ, size, film.MarbleSeed, placementMode);
            Color mean = MeanLinearColor(film);
            ShaderColor = new Vector4(mean.r, mean.g, mean.b, 1f);
            BuildMarbleColors(film, out marbleA, out marbleB, out marbleC);
        }

        internal bool TryStartHeating(WaxFluidSimulation fluid) => heating.TryStartHeating(fluid);
        internal void CompleteHeatingInstantlyForDebug(WaxFluidSimulation fluid) => heating.CompleteHeatingInstantlyForDebug(fluid);
        internal void AdvanceHeating(WaxFluidSimulation fluid) => heating.AdvanceHeating(fluid);
    }

    internal sealed class WaxPoolFilmPlacement
    {
        internal const float NormalThickness = WaxThinSheetPlacement.DefaultThickness;
        internal const float ThinThickness = WaxThinSheetPlacement.MinThickness;
        internal const float NormalCoverage = 0.90f;
        internal const float ThinCoverage = 0.42f;

        private readonly Color linearColor;
        private readonly Vector4 marbleA;
        private readonly Vector4 marbleB;
        private readonly Vector4 marbleC;

        internal WaxSpoonFilm Film { get; }
        internal Vector2 CenterXZ { get; }
        internal WaxSheetSize Size { get; set; }
        internal WaxSpoonFilmGrade Grade => Film.Grade;
        internal bool Consumed { get; private set; }
        internal float Thickness => Consumed ? 0f : Grade == WaxSpoonFilmGrade.Normal ? NormalThickness : ThinThickness;
        internal float Coverage => Grade == WaxSpoonFilmGrade.Normal ? NormalCoverage : ThinCoverage;
        internal Vector4 ShaderShape => new(CenterXZ.x, Thickness, 1f, Consumed ? 1f : 0f);
        internal Vector4 ShaderColor => new(linearColor.r, linearColor.g, linearColor.b, Coverage);
        internal WaxThinSheetShaderData ShaderData
        {
            get
            {
                var contour = new Vector4(CenterXZ.x, CenterXZ.y, WaxSheetSizes.RadiusMm(Size),
                    WaxSheetSizes.NormalizeSeed(Film.MarbleSeed));
                var style = new Vector4(1f, Grade == WaxSpoonFilmGrade.Thin ? 1f : 0f, 0f, 0f);
                return new WaxThinSheetShaderData(ShaderShape, ShaderColor, contour, style,
                    marbleA, marbleB, marbleC);
            }
        }

        internal WaxPoolFilmPlacement(WaxSpoonFilm film, Vector2 centerXZ = default,
            WaxSheetSize size = WaxSheetSize.Medium)
        {
            Film = film ?? throw new ArgumentNullException(nameof(film));
            CenterXZ = centerXZ;
            Size = size;
            linearColor = WaxSpoonFilmPlacement.MeanLinearColor(film);
            WaxSpoonFilmPlacement.BuildMarbleColors(film, out marbleA, out marbleB, out marbleC);
        }

        internal void MarkConsumed()
        {
            Consumed = true;
        }
    }
}
