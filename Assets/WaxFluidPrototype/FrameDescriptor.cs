using UnityEngine;

namespace Sealingwax.Prototype
{
    // P1 は円形専用。別形状を追加する場合は壁の投影・成形帯判定・表示を一緒に拡張する。
    internal readonly struct FrameDescriptor
    {
        internal const float InnerRadiusMm = 15.5f;
        internal const float WallThicknessMm = 2f;
        internal const float HeightMm = 4f;
        internal const float OuterRadiusMm = InnerRadiusMm + WallThicknessMm;

        internal readonly Vector2 CenterXZ;

        internal FrameDescriptor(Vector2 centerXZ) => CenterXZ = centerXZ;

        internal Vector4 Wall => new(CenterXZ.x, CenterXZ.y, InnerRadiusMm, OuterRadiusMm);
    }
}
