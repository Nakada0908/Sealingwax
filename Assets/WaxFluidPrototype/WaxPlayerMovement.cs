using UnityEngine;

namespace Sealingwax.Prototype
{
    internal static class WaxPlayerMovement
    {
        internal const float MoveSpeedMmPerSecond = 30f; // 暫定
        internal static readonly Rect RoomBounds = new(-70f, -10f, 110f, 80f); // X: -70..+40mm, Z: -10..+70mm 暫定
        internal static readonly Vector2 DefaultPosition = new(-20f, -6f);

        internal static Vector2 ClampToRoom(Vector2 position)
            => new(
                Mathf.Clamp(position.x, RoomBounds.xMin, RoomBounds.xMax),
                Mathf.Clamp(position.y, RoomBounds.yMin, RoomBounds.yMax));

        internal static Vector2 Step(Vector2 current, float inputX, float inputZ, float deltaSeconds)
        {
            if (!(deltaSeconds > 0f)) return current;
            Vector2 input = new(inputX, inputZ);
            float magnitude = input.magnitude;
            if (!(magnitude > 0f)) return current;
            Vector2 next = current + (input / magnitude) * (MoveSpeedMmPerSecond * deltaSeconds);
            return ClampToRoom(next);
        }
    }

    internal readonly struct WaxPlayerZone
    {
        internal readonly string Name;
        internal readonly Rect Bounds;
        internal readonly WaxScreenId Screen;

        internal WaxPlayerZone(string name, Rect bounds, WaxScreenId screen)
        {
            Name = name;
            Bounds = bounds;
            Screen = screen;
        }

        internal bool Contains(Vector2 position)
            => position.x >= Bounds.xMin && position.x <= Bounds.xMax
                && position.y >= Bounds.yMin && position.y <= Bounds.yMax;
    }

    internal static class WaxPlayerZones
    {
        internal static readonly WaxPlayerZone Shop = new("店", new Rect(18f, 36f, 22f, 24f), WaxScreenId.Shop);
        internal static readonly WaxPlayerZone Display = new("展示", new Rect(-24f, 44f, 32f, 26f), WaxScreenId.Display);
        internal static readonly WaxPlayerZone Blending = new("調合", new Rect(-70f, 40f, 30f, 30f), WaxScreenId.Blending);

        internal static readonly WaxPlayerZone[] All = { Shop, Display, Blending };

        internal static bool TryGetZoneAt(Vector2 position, out WaxPlayerZone matched)
        {
            for (int i = 0; i < All.Length; i++)
            {
                if (All[i].Contains(position))
                {
                    matched = All[i];
                    return true;
                }
            }
            matched = default;
            return false;
        }

        internal static WaxScreenId ScreenAt(Vector2 position)
            => TryGetZoneAt(position, out WaxPlayerZone zone) ? zone.Screen : WaxScreenId.Workshop;

        internal static string ScreenLabel(WaxScreenId screen) => screen switch
        {
            WaxScreenId.Shop => "店",
            WaxScreenId.Display => "展示",
            WaxScreenId.Blending => "調合",
            _ => "工房",
        };
    }
}
