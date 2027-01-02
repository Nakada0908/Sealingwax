using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxWallPanelKind
    {
        Plain,
        Window,
        Door,
    }

    // 項目380：工房（壁パーツキット528〜534）と売り場（499内装＋天井補完）の寸法・配置・遷移判定の単一定義。単位は mm。
    internal static class WaxRoomLayout
    {
        internal const string SalesFloorSceneName = "SalesFloor";
        internal const string SalesFloorScenePath = "Assets/_Sealingwax/Scenes/SalesFloor.unity";
        internal const string WorkshopSceneName = "Atelier";
        internal const string WorkshopScenePath = "Assets/_Sealingwax/Scenes/Atelier.unity";
        internal const string ShopSceneName = "Shop";

        internal const string SalesFloorDisplayName = "売り場";
        internal const string WorkshopDisplayName = "工房";
        internal const string ShopDisplayName = "ショップ";

        internal static string DisplayNameForScene(string sceneName) => sceneName switch
        {
            SalesFloorSceneName => SalesFloorDisplayName,
            WorkshopSceneName => WorkshopDisplayName,
            ShopSceneName => ShopDisplayName,
            _ => sceneName ?? string.Empty,
        };

        // 499 / 528〜534 壁パーツキットの共通規格（実測値）
        internal const float ModuleWidthMm = 900f;
        internal const float ModuleHeightMm = 2796f;
        internal const float ModuleThicknessMm = 110f;
        internal const float FloorPanelHeightMm = 40f;
        internal const float BeamHeightMm = 180f;
        internal const float BeamLengthMm = 1800f;
        internal const string DoorNodeName = "Door";

        // 工房（Atelier）：WaxEnvironmentLayout の基準（FloorY=-752, RoomCenterXZ=(0,-150)）を維持し 4×4 モジュールで囲む
        internal const string WorkshopRoomModelRootName = "工房内装キット";
        internal const string WorkshopPlainRoomFallbackName = "プレーンな部屋";
        internal const int WorkshopModulesX = 4;
        internal const int WorkshopModulesZ = 4;
        internal const float WorkshopHalfSpanX = WorkshopModulesX * ModuleWidthMm * 0.5f;
        internal const float WorkshopHalfSpanZ = WorkshopModulesZ * ModuleWidthMm * 0.5f;

        internal static readonly WaxWallPanelKind[] WorkshopNorthWallPanels =
        {
            WaxWallPanelKind.Plain,
            WaxWallPanelKind.Window,
            WaxWallPanelKind.Window,
            WaxWallPanelKind.Plain,
        };

        internal static readonly WaxWallPanelKind[] WorkshopSouthWallPanels =
        {
            WaxWallPanelKind.Plain,
            WaxWallPanelKind.Plain,
            WaxWallPanelKind.Plain,
            WaxWallPanelKind.Plain,
        };

        internal static readonly WaxWallPanelKind[] WorkshopWestWallPanels =
        {
            WaxWallPanelKind.Plain,
            WaxWallPanelKind.Door,
            WaxWallPanelKind.Plain,
            WaxWallPanelKind.Plain,
        };

        internal static readonly WaxWallPanelKind[] WorkshopEastWallPanels =
        {
            WaxWallPanelKind.Plain,
            WaxWallPanelKind.Window,
            WaxWallPanelKind.Plain,
            WaxWallPanelKind.Plain,
        };

        // 西壁（-X）の slot index 1 に 530 ドアユニットを配置する。
        internal const int WorkshopDoorSlotIndex = 1;
        internal static Vector2 WorkshopDoorPositionXZ => new(
            WaxEnvironmentLayout.RoomCenterXZ.x - WorkshopHalfSpanX,
            WaxEnvironmentLayout.RoomCenterXZ.y + (WorkshopDoorSlotIndex - (WorkshopModulesZ - 1) * 0.5f) * ModuleWidthMm);
        internal const float WorkshopDoorReachMm = 950f;
        internal const float WorkshopDeskSitReachMm = 850f;
        internal static Vector2 WorkshopDoorSpawnXZ => new(-1350f, -600f);

        internal static bool IsNearWorkshopDoor(Vector2 positionXZ)
        {
            Vector2 delta = positionXZ - WorkshopDoorPositionXZ;
            return delta.sqrMagnitude <= WorkshopDoorReachMm * WorkshopDoorReachMm;
        }

        internal static bool IsNearWorkshopDesk(Vector2 positionXZ)
        {
            Rect desk = WaxEnvironmentLayout.DeskFootprintXZ;
            float dx = Mathf.Max(desk.xMin - positionXZ.x, 0f, positionXZ.x - desk.xMax);
            float dz = Mathf.Max(desk.yMin - positionXZ.y, 0f, positionXZ.y - desk.yMax);
            return dx * dx + dz * dz <= WorkshopDeskSitReachMm * WorkshopDeskSitReachMm;
        }

        // 売り場（SalesFloor）：499 内装実測（床4500×3600・床上面Y=0・壁高2700・右側アーチ扉 X≈+2200, Z=0）
        internal const float SalesFloorWidthMm = 4500f;
        internal const float SalesFloorDepthMm = 3600f;
        internal const float SalesFloorHeightMm = 2700f;
        internal const float SalesFloorWallThicknessMm = 100f;
        internal const int SalesFloorCeilingModulesX = 5;
        internal const int SalesFloorCeilingModulesZ = 4;

        internal const string SalesFloorModelRootName = "売り場内装499";
        internal const string SalesFloorFallbackRoomName = "仮の売り場部屋";
        internal const string SalesFloorDisplayTableName = "完成品陳列台";
        internal const string SalesFloorCameraName = "SalesFloor Camera";
        internal const string SalesFloorDoorLabel = "工房への扉";
        internal const string WorkshopDoorLabel = "売り場への扉";

        internal static readonly Vector2 SalesFloorDoorPositionXZ = new(2200f, 0f);
        internal const float SalesFloorDoorReachMm = 1100f;
        internal static readonly Vector2 SalesFloorInitialSpawnXZ = new(-200f, 550f);
        internal static readonly Vector2 SalesFloorFromWorkshopSpawnXZ = new(1550f, 0f);
        internal static readonly Rect SalesFloorWalkableBoundsXZ = new(-2000f, -1550f, 4000f, 3100f);

        // 完成品陳列台（仮家具：2400×700×820mm、3段/列×8＝最大24枠）
        internal static readonly Vector2 DisplayTableCenterXZ = new(-200f, -1050f);
        internal const float DisplayTableWidthMm = 2400f;
        internal const float DisplayTableDepthMm = 700f;
        internal const float DisplayTableHeightMm = 820f;
        internal static readonly Rect DisplayTableFootprintXZ = new(-1400f, -1400f, 2400f, 700f);
        internal static readonly Rect DisplayTableObstacleBoundsXZ = new(-1600f, -1600f, 2800f, 1100f);

        internal const int DisplayRows = 3;
        internal const int DisplayColumns = 8;
        internal const int MaxDisplaySlots = DisplayRows * DisplayColumns;
        internal const float DisplayPadThicknessMm = 4f;
        internal const float DisplayPadSizeMm = 80f;
        internal const float DisplaySlotPitchXMm = 260f;
        internal const float DisplaySlotPitchZMm = 190f;

        internal static Vector3 DisplaySlotPadCenter(int index)
        {
            int clamped = Mathf.Clamp(index, 0, MaxDisplaySlots - 1);
            int row = clamped / DisplayColumns;
            int col = clamped % DisplayColumns;
            float x = DisplayTableCenterXZ.x + (col - (DisplayColumns - 1) * 0.5f) * DisplaySlotPitchXMm;
            float z = DisplayTableCenterXZ.y + (row - (DisplayRows - 1) * 0.5f) * DisplaySlotPitchZMm;
            return new Vector3(x, DisplayTableHeightMm + DisplayPadThicknessMm * 0.5f, z);
        }

        internal static Vector3 DisplaySlotPiecePosition(int index)
        {
            Vector3 pad = DisplaySlotPadCenter(index);
            return new Vector3(pad.x, DisplayTableHeightMm + DisplayPadThicknessMm, pad.z);
        }

        internal static bool IsNearSalesFloorDoor(Vector2 positionXZ)
        {
            Vector2 delta = positionXZ - SalesFloorDoorPositionXZ;
            return delta.sqrMagnitude <= SalesFloorDoorReachMm * SalesFloorDoorReachMm;
        }

        internal static Vector2 ClampSalesFloorPosition(Vector2 positionXZ)
        {
            Rect walkable = SalesFloorWalkableBoundsXZ;
            Vector2 clamped = ClampToRect(positionXZ, walkable);
            clamped = PushOutOfRect(clamped, DisplayTableObstacleBoundsXZ, walkable);
            return ClampToRect(clamped, walkable);
        }

        private static Vector2 ClampToRect(Vector2 position, Rect rect)
            => new(
                Mathf.Clamp(position.x, rect.xMin, rect.xMax),
                Mathf.Clamp(position.y, rect.yMin, rect.yMax));

        private static bool IsStrictlyInside(Vector2 position, Rect rect)
            => position.x > rect.xMin && position.x < rect.xMax
                && position.y > rect.yMin && position.y < rect.yMax;

        private static bool IsInsideInclusive(Vector2 position, Rect rect)
            => position.x >= rect.xMin && position.x <= rect.xMax
                && position.y >= rect.yMin && position.y <= rect.yMax;

        private static Vector2 PushOutOfRect(Vector2 position, Rect obstacle, Rect walkable)
        {
            if (!IsStrictlyInside(position, obstacle)) return position;

            Vector2[] candidates =
            {
                new(obstacle.xMin, position.y),
                new(obstacle.xMax, position.y),
                new(position.x, obstacle.yMin),
                new(position.x, obstacle.yMax),
            };

            bool foundWalkable = false;
            float bestWalkableDist = float.PositiveInfinity;
            Vector2 bestWalkable = position;

            float bestAnyDist = float.PositiveInfinity;
            Vector2 bestAny = position;

            for (int i = 0; i < candidates.Length; i++)
            {
                Vector2 candidate = candidates[i];
                float dist = (candidate - position).sqrMagnitude;
                if (dist < bestAnyDist)
                {
                    bestAnyDist = dist;
                    bestAny = candidate;
                }
                if (IsInsideInclusive(candidate, walkable) && dist < bestWalkableDist)
                {
                    foundWalkable = true;
                    bestWalkableDist = dist;
                    bestWalkable = candidate;
                }
            }
            return foundWalkable ? bestWalkable : bestAny;
        }
    }
}
