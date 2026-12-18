using UnityEngine;

namespace Sealingwax.Prototype
{
    // Lighting inputs shared by both composites. A default value clears every property on cut copies.
    internal readonly struct WaxSurfaceDetails
    {
        private readonly Vector4 imprint;
        private readonly float wrinkle;
        private readonly Vector4 pit;

        internal WaxSurfaceDetails(float strength, float offset, float height, float tiltRadians, float grooveWidth)
        {
            imprint = new Vector4(offset, height, Mathf.Tan(tiltRadians), grooveWidth * 0.5f);
            wrinkle = strength;
            pit = default;
        }

        private WaxSurfaceDetails(WaxSurfaceDetails source, Vector4 positionRadius)
        {
            imprint = source.imprint;
            wrinkle = source.wrinkle;
            pit = positionRadius;
        }

        internal Vector4 Pit => pit;

        internal WaxSurfaceDetails WithPit(Vector4 positionRadius) => new(this, positionRadius);

        internal WaxSurfaceDetails WithoutPit() => new(this, Vector4.zero);

        internal static float WrinkleStrength(float temperature, float solidification)
        {
            float threshold = Mathf.Max(55f, solidification);
            if (temperature >= threshold) return 0f;
            return Mathf.SmoothStep(0f, 1f, (threshold - temperature) / 5f);
        }

        private static readonly int ImprintId = Shader.PropertyToID("_WaxImprint");
        private static readonly int EscapePitId = Shader.PropertyToID("_WaxEscapePit");
        private static readonly int DetailStrengthId = Shader.PropertyToID("_WaxDetailStrength");

        internal void ApplyTo(MaterialPropertyBlock properties)
        {
            properties.SetVector(ImprintId, imprint);
            properties.SetVector(EscapePitId, pit);
            properties.SetVector(DetailStrengthId, new Vector4(wrinkle,
                imprint.w > 0f ? WaxFluidSimulation.StampRadius : 0f, pit.w > 0f ? 1f : 0f, 0f));
        }
    }
}
