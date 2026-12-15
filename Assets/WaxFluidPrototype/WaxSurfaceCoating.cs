using UnityEngine;

namespace Sealingwax.Prototype
{
    // Each coating supplies a shape and a tint. The default value clears both shader vectors.
    internal readonly struct WaxCoatingVectors
    {
        private readonly Vector4 shape;
        private readonly Vector4 tint;

        internal WaxCoatingVectors(Vector4 shape, Vector4 tint)
        {
            this.shape = shape;
            this.tint = tint;
        }

        internal void ApplyTo(MaterialPropertyBlock properties, string shapeProperty, string tintProperty)
        {
            properties.SetVector(shapeProperty, shape);
            properties.SetVector(tintProperty, tint);
        }
    }

    internal enum WaxPowderColor { Ivory, Gold, Blue }

    internal readonly struct WaxPowderCoating
    {
        internal const float MinRadius = 2f;
        internal const float MaxRadius = 20f;
        internal const float DefaultRadius = 8f;
        private const float EdgeWidth = 0.65f; // mm, feathered inside the selected radius.

        internal readonly WaxPowderColor Color;
        internal readonly Vector2 Center;
        internal readonly float Radius;

        internal WaxPowderCoating(WaxPowderColor color, Vector2 center, float radius)
        {
            Color = color;
            Center = center;
            Radius = Mathf.Clamp(radius, MinRadius, MaxRadius);
        }

        internal WaxCoatingVectors ShaderVectors
        {
            get
            {
                float inner = Radius - EdgeWidth;
                var brush = new Vector4(Center.x, Center.y, inner * inner, Radius * Radius);
                return new WaxCoatingVectors(brush, Tint);
            }
        }

        private Vector4 Tint => Color switch
        {
            WaxPowderColor.Gold => new Vector4(0.87f, 0.58f, 0.20f, 0f),
            WaxPowderColor.Blue => new Vector4(0.21f, 0.52f, 0.84f, 0f),
            _ => new Vector4(0.87f, 0.81f, 0.68f, 0f)
        };
    }

    internal enum WaxPenColor { Gold, Ivory, Blue }
    internal enum WaxPenPattern { StraightGroove, StampHeightfield }
    internal enum WaxPenTarget { Pattern, Rim, Both, None }

    internal readonly struct WaxPenCoating
    {
        internal const float MinHeightTolerance = 0.10f; // mm below the raised top
        internal const float MaxHeightTolerance = 0.50f;
        internal const float DefaultHeightTolerance = 0.40f;

        internal readonly WaxPenColor Color;
        internal readonly WaxPenPattern Pattern;
        internal readonly WaxPenTarget Target;
        internal readonly float Offset;
        internal readonly float Tilt;
        internal readonly float Width;
        internal readonly float MinimumHeight;
        internal readonly Texture2D Heightfield;

        private WaxPenCoating(WaxPenColor color, WaxPenPattern pattern, WaxPenTarget target,
            float offset, float tilt, float width, float minimumHeight, Texture2D heightfield)
        {
            Color = color;
            Pattern = pattern;
            Target = target;
            Offset = offset;
            Tilt = tilt;
            Width = width;
            MinimumHeight = minimumHeight;
            Heightfield = heightfield;
        }

        internal static WaxPenCoating ReadImprint(WaxFluidSimulation fluid, WaxPenColor color, WaxPenPattern pattern,
            float offset, float tilt, float stampHeight, float heightTolerance, WaxPenTarget target = WaxPenTarget.Pattern,
            Texture2D heightfield = null, float maximumRecessDepth = WaxFluidSimulation.GrooveDepth)
        {
            var profile = WaxImprintProfile.Read(fluid, offset, tilt);
            // The default density crossing is near the outer particle centers. If the ridge
            // is too incomplete to measure, keep the pen at the designed top of the imprint.
            bool usesHeightfield = pattern == WaxPenPattern.StampHeightfield;
            float recessDepth = usesHeightfield ? maximumRecessDepth : WaxFluidSimulation.GrooveDepth;
            float top = profile.RaisedTop ?? (stampHeight + recessDepth - fluid.CollisionRadius);
            float minimumHeight = top - Mathf.Clamp(heightTolerance, MinHeightTolerance, MaxHeightTolerance);
            return new WaxPenCoating(color, pattern, target, offset, tilt, fluid.GrooveWidth, minimumHeight,
                usesHeightfield ? heightfield : null);
        }

        internal WaxCoatingVectors ShaderVectors
        {
            get
            {
                bool hasPattern = Pattern == WaxPenPattern.StraightGroove
                    || (Pattern == WaxPenPattern.StampHeightfield && Heightfield != null);
                bool tracePattern = hasPattern
                    && (Target == WaxPenTarget.Pattern || Target == WaxPenTarget.Both);
                bool traceRim = Target == WaxPenTarget.Rim || Target == WaxPenTarget.Both;
                if (!tracePattern && !traceRim) return default;

                // Zero width disables the pattern. A negative squared radius enables the rim.
                const float radiusSquared = WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;
                var trace = new Vector4(Offset, Mathf.Tan(Tilt), MinimumHeight, tracePattern ? Width * 0.5f : 0f);
                return new WaxCoatingVectors(trace, Tint(traceRim ? -radiusSquared : radiusSquared));
            }
        }

        private Vector4 Tint(float signedRadiusSquared) => Color switch
        {
            WaxPenColor.Ivory => new Vector4(0.94f, 0.89f, 0.76f, signedRadiusSquared),
            WaxPenColor.Blue => new Vector4(0.14f, 0.46f, 0.92f, signedRadiusSquared),
            _ => new Vector4(0.98f, 0.68f, 0.24f, signedRadiusSquared)
        };
    }
}
