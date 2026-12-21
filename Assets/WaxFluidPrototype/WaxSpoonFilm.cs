using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxSpoonFilmGrade { Thin, Normal }

    internal readonly struct WaxSpoonFilmColor
    {
        internal readonly Vector3Int Units;
        internal readonly float Fraction;

        internal WaxSpoonFilmColor(Vector3Int units, float fraction)
        {
            Units = units;
            Fraction = fraction;
        }
    }

    // One completed pour makes one spoon-sized sheet, independently of the fluid particles.
    internal sealed class WaxSpoonFilm
    {
        // 仮置き: 実物での固まり方を見て調整する、凝固点からの等級判定の余裕 (℃)。ここだけを変更する。
        internal const float NormalGradeSolidificationMarginCelsius = 5f;

        internal readonly WaxSpoonFilmColor[] Colors;
        internal readonly int MarbleSeed;
        internal readonly WaxSpoonFilmGrade Grade;
        internal readonly DateTime CreatedAtUtc;
        internal readonly float SpoonTemperatureAtFirstPour;
        internal readonly float HeatingStopToFirstPourSeconds;
        internal readonly bool FluorineSpoon;

        private WaxSpoonFilm(WaxSpoonFilmColor[] colors, int marbleSeed, WaxSpoonFilmGrade grade,
            DateTime createdAtUtc, float temperature, float delay, bool fluorineSpoon)
        {
            Colors = colors;
            MarbleSeed = marbleSeed;
            Grade = grade;
            CreatedAtUtc = createdAtUtc;
            SpoonTemperatureAtFirstPour = temperature;
            HeatingStopToFirstPourSeconds = delay;
            FluorineSpoon = fluorineSpoon;
        }

        internal static WaxSpoonFilm TryCreate(WaxBeadMelting batch, WaxKind kind, int pouredCount,
            float? heatingStoppedAt, float? firstPourAt, float? spoonTemperatureAtFirstPour,
            int marbleSeed, DateTime createdAtUtc, bool fluorineSpoon)
        {
            if (!batch.HasBatch || batch.Heating || pouredCount <= 0 || !heatingStoppedAt.HasValue
                || !firstPourAt.HasValue || !spoonTemperatureAtFirstPour.HasValue
                || firstPourAt.Value < heatingStoppedAt.Value
                || float.IsNaN(spoonTemperatureAtFirstPour.Value)
                || float.IsInfinity(spoonTemperatureAtFirstPour.Value)) return null;

            var counts = new Dictionary<Vector3Int, int>();
            for (int bead = 0; bead < batch.ActiveBeadCount; bead++)
            {
                Vector3Int units = batch.ColorUnitsForBead(bead);
                counts.TryGetValue(units, out int count);
                counts[units] = count + 1;
            }
            var colors = new WaxSpoonFilmColor[counts.Count];
            int index = 0;
            foreach (var color in counts)
                colors[index++] = new WaxSpoonFilmColor(color.Key,
                    color.Value / (float)batch.ActiveBeadCount);

            float delay = firstPourAt.Value - heatingStoppedAt.Value;
            float normalGradeTemperature = WaxThermalModel.SolidificationTemperature(kind)
                + NormalGradeSolidificationMarginCelsius;
            // 初回注ぎ時の温度で、加熱停止後に凝固点近くまで冷えたかを判定する。
            WaxSpoonFilmGrade grade = spoonTemperatureAtFirstPour.Value < normalGradeTemperature
                ? WaxSpoonFilmGrade.Normal : WaxSpoonFilmGrade.Thin;
            return new WaxSpoonFilm(colors, marbleSeed, grade, createdAtUtc,
                spoonTemperatureAtFirstPour.Value, delay, fluorineSpoon);
        }

        internal static WaxSpoonFilm CreateForDebug(int paletteIndex, int marbleSeed, DateTime createdAtUtc,
            WaxSpoonFilmGrade grade = WaxSpoonFilmGrade.Normal)
        {
            int index = WaxParticleColor.ClampPaletteIndex(paletteIndex);
            var colors = new[] { new WaxSpoonFilmColor(WaxParticleColor.PaletteUnits(index), 1f) };
            return new WaxSpoonFilm(colors, marbleSeed, grade, createdAtUtc, 0f, 0f, fluorineSpoon: true);
        }
    }

    internal sealed class WaxSpoonFilmStock
    {
        internal const int Capacity = 10;
        private readonly List<WaxSpoonFilm> sheets = new();

        internal int Count => sheets.Count;
        internal IReadOnlyList<WaxSpoonFilm> Sheets => sheets;

        internal bool TryCollect(WaxSpoonFilm film, bool fluorineSpoon)
        {
            if (!fluorineSpoon || film == null || !film.FluorineSpoon || sheets.Count >= Capacity) return false;
            sheets.Add(film);
            return true;
        }

        internal bool TryTake(out WaxSpoonFilm film)
        {
            if (sheets.Count == 0)
            {
                film = null;
                return false;
            }
            film = sheets[0];
            sheets.RemoveAt(0);
            return true;
        }

        internal bool TryReturn(WaxSpoonFilm film)
        {
            if (film == null || sheets.Count >= Capacity) return false;
            sheets.Insert(0, film);
            return true;
        }
    }
}
