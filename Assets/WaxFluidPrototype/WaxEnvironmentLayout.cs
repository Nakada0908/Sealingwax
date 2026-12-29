using UnityEngine;

namespace Sealingwax.Prototype
{
    // 項目300：実寸の机・プレーンな部屋・道具配置・一人称（床立ち基準）の単一定義箇所。単位はすべて mm。
    internal static class WaxEnvironmentLayout
    {
        // 実寸の作業机（150cm × 70cm × 75cm）
        internal const float DeskWidthMm = 1500f;
        internal const float DeskDepthMm = 700f;
        internal const float DeskHeightMm = 750f;
        internal const float DeskTopThicknessMm = 30f;
        internal const float DeskLegThicknessMm = 50f;
        internal const float DeskLegInsetMm = 40f;

        // 天板上面はシミュレーションが参照する DeskTopY (-2mm) に合わせ、作業面を y=0mm に保つ。
        internal const float DeskTopY = WaxWorkbenchStage.DeskTopY;
        internal const float WorkSurfaceY = 0f;
        internal const float WorkSurfaceThicknessMm = WorkSurfaceY - DeskTopY;

        // 作業マット (0, 0) が天板手前縁から 200mm の自然な位置に載るよう中心を奥寄り +150mm に置く。
        internal static readonly Vector2 DeskCenterXZ = new(0f, 150f);
        internal static float DeskFrontEdgeZ => DeskCenterXZ.y - DeskDepthMm * 0.5f;
        internal static float DeskBackEdgeZ => DeskCenterXZ.y + DeskDepthMm * 0.5f;
        internal static Rect DeskFootprintXZ => new(
            DeskCenterXZ.x - DeskWidthMm * 0.5f,
            DeskCenterXZ.y - DeskDepthMm * 0.5f,
            DeskWidthMm,
            DeskDepthMm);

        // プレーンな部屋（内法：床・4面壁・天井）。机の周囲全方向に歩行余白を確保する。
        internal const float FloorY = DeskTopY - DeskHeightMm;
        internal const float RoomWidthMm = 3600f;
        internal const float RoomDepthMm = 3400f;
        internal const float RoomHeightMm = 2500f;
        internal const float RoomShellThicknessMm = 100f;
        internal const float CeilingY = FloorY + RoomHeightMm;
        internal static readonly Vector2 RoomCenterXZ = new(0f, -150f);
        internal static Rect RoomFloorBoundsXZ => new(
            RoomCenterXZ.x - RoomWidthMm * 0.5f,
            RoomCenterXZ.y - RoomDepthMm * 0.5f,
            RoomWidthMm,
            RoomDepthMm);

        // 一人称の床立ち前提・出現位置・歩行範囲（床から1600mm＝天板から850mm上）
        internal const float EyeHeightFromFloorMm = 1600f;
        internal const float EyeHeightAboveDeskMm = EyeHeightFromFloorMm - DeskHeightMm;
        internal const float SpawnDistanceFromDeskFrontMm = 700f;
        internal static Vector2 FirstPersonSpawnXZ => new(
            DeskCenterXZ.x,
            DeskFrontEdgeZ - SpawnDistanceFromDeskFrontMm);
        internal static readonly Vector3 FirstPersonInitialLookTarget = new(0f, WorkSurfaceY, 0f);

        internal const float PlayerWallMarginMm = 250f;
        internal const float PlayerDeskMarginMm = 200f;
        internal static Rect FloorWalkableBoundsXZ => new(
            RoomFloorBoundsXZ.xMin + PlayerWallMarginMm,
            RoomFloorBoundsXZ.yMin + PlayerWallMarginMm,
            RoomFloorBoundsXZ.width - PlayerWallMarginMm * 2f,
            RoomFloorBoundsXZ.height - PlayerWallMarginMm * 2f);
        internal static Rect DeskObstacleBoundsXZ => new(
            DeskFootprintXZ.xMin - PlayerDeskMarginMm,
            DeskFootprintXZ.yMin - PlayerDeskMarginMm,
            DeskFootprintXZ.width + PlayerDeskMarginMm * 2f,
            DeskFootprintXZ.height + PlayerDeskMarginMm * 2f);

        // 見た目専用の道具配置（左＝溶かす場所・ワックス皿・リセット台、中央＝作業マット、右＝ヘッド置き場・完成品トレイ）。
        // 炉 (-46, DeskTopY, 28) と型 (0, 0, -25.5) はシミュレーション依存のため動かさない。
        internal static readonly Vector3 TrayPosition = new(-85f, DeskTopY, 6f);
        internal static readonly Vector3 ResetStationPosition = new(-85f, DeskTopY, -28f);
        internal static readonly Vector3 HeadStandPosition = new(120f, DeskTopY, 22f);
        internal static readonly Vector3 FinishedTrayPosition = new(120f, DeskTopY, -34f);

        // ゾーン表示（床色面とラベル）は実プレイモードでは非表示、検証・試験モードでは表示する。
        internal static bool ShouldShowZones(WaxPlayMode mode) => mode != WaxPlayMode.FirstPersonPlay;
    }
}
