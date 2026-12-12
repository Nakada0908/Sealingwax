using UnityEngine;

namespace Sealingwax.Prototype
{
    // Display state only. Number uses the stable 1-based bubble slot, never a particle host.
    internal struct WaxEscapePit
    {
        internal int Seed { get; private set; }
        internal bool Enabled { get; private set; }
        internal int Number { get; private set; }
        internal Vector4 PositionRadius { get; private set; }

        internal static WaxEscapePit Prepare(int seed, float chance) => new()
        {
            Seed = seed,
            Enabled = new System.Random(seed).NextDouble() < Mathf.Clamp01(chance)
        };

        // During replay, wait for the same slot to escape again. The saved pour may predate its escape.
        internal WaxEscapePit ForReplay() => new() { Seed = Seed, Enabled = Enabled, Number = Number };

        internal bool Observe(WaxBubble[] samples)
        {
            if (!Enabled || PositionRadius.w > 0f) return false;
            int first = Number > 0 ? Number - 1 : 0;
            int end = Number > 0 ? Number : samples.Length;
            for (int i = first; i < end; i++)
            {
                WaxBubble bubble = samples[i];
                if (bubble.Phase != 3 || !bubble.Poured) continue;
                Number = i + 1;
                PositionRadius = bubble.PositionRadius;
                return true;
            }
            return false;
        }

        internal void Invalidate()
        {
            Enabled = false;
            PositionRadius = Vector4.zero;
        }

        internal void CheckHeadContact(float height, float slope, float offset)
        {
            if (PositionRadius.w <= 0f) return;
            float x = PositionRadius.x - offset;
            float limit = WaxFluidSimulation.StampRadius + PositionRadius.w;
            if (x * x + PositionRadius.z * PositionRadius.z <= limit * limit
                && PositionRadius.y + PositionRadius.w >= height + slope * x)
                Invalidate();
        }

        internal Vector4 VisiblePit(WaxFluidSimulation fluid)
        {
            if (PositionRadius.w <= 0f || !fluid.SpoonActive) return PositionRadius;
            // Avoid projecting a tray mark onto wax carried across it by the spoon.
            Vector3 local = fluid.SpoonToWorld.inverse.MultiplyPoint3x4(PositionRadius);
            float r2 = local.x * local.x + local.z * local.z;
            float limit = WaxFluidSimulation.SpoonRadius + PositionRadius.w;
            float floor = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonCurvature * r2;
            return r2 < limit * limit && local.y + PositionRadius.w + WaxFluidSimulation.Spacing >= floor
                ? Vector4.zero : PositionRadius;
        }
    }
}
