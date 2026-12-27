#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxPlayerMovementChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("プレイヤー移動と画面導線", 0f) == true) yield break;

            // 1. Step: speed, diagonal normalization, zero/non-positive input, room bounds clamping
            const float tolerance = 1e-4f;
            const float dt = 0.5f;
            float expectedDistance = WaxPlayerMovement.MoveSpeedMmPerSecond * dt;
            Rect room = WaxPlayerMovement.RoomBounds;
            Require(WaxPlayerMovement.MoveSpeedMmPerSecond == 30f,
                "247b 移動速度定数が 30mm/s ではありません。");
            Require(Mathf.Abs(room.xMin - (-70f)) <= tolerance
                && Mathf.Abs(room.xMax - 40f) <= tolerance
                && Mathf.Abs(room.yMin - (-10f)) <= tolerance
                && Mathf.Abs(room.yMax - 70f) <= tolerance,
                "247b 部屋の範囲定数が想定（X -70〜+40, Z -10〜+70）と一致しません。");

            Vector2 origin = Vector2.zero;
            Vector2 moveX = WaxPlayerMovement.Step(origin, 1f, 0f, dt);
            Require(Mathf.Abs(moveX.x - expectedDistance) <= tolerance && Mathf.Abs(moveX.y) <= tolerance,
                "247b +X 入力で速度どおりに進みませんでした。");

            Vector2 moveZ = WaxPlayerMovement.Step(origin, 0f, 1f, dt);
            Require(Mathf.Abs(moveZ.x) <= tolerance && Mathf.Abs(moveZ.y - expectedDistance) <= tolerance,
                "247b +Z 入力で速度どおりに進みませんでした。");

            Vector2 moveDiag = WaxPlayerMovement.Step(origin, 1f, 1f, dt);
            Require(Mathf.Abs(moveDiag.magnitude - expectedDistance) <= tolerance
                && Mathf.Abs(moveDiag.x - moveDiag.y) <= tolerance,
                "247b 斜め入力が正規化されませんでした。");

            Vector2 stationary = WaxPlayerMovement.Step(moveDiag, 0f, 0f, dt);
            Require(stationary == moveDiag, "247b 入力ゼロで位置が変化しました。");
            Require(WaxPlayerMovement.Step(moveDiag, 1f, 0f, 0f) == moveDiag,
                "247b deltaSeconds=0 で位置が変化しました。");
            Require(WaxPlayerMovement.Step(moveDiag, 1f, 0f, -0.5f) == moveDiag,
                "247b 負の deltaSeconds で位置が変化しました。");

            Vector2 clampMinX = WaxPlayerMovement.Step(origin, -1f, 0f, 10f);
            Vector2 clampMaxX = WaxPlayerMovement.Step(origin, 1f, 0f, 10f);
            Vector2 clampMinZ = WaxPlayerMovement.Step(origin, 0f, -1f, 10f);
            Vector2 clampMaxZ = WaxPlayerMovement.Step(origin, 0f, 1f, 10f);
            Require(Mathf.Abs(clampMinX.x - room.xMin) <= tolerance
                && Mathf.Abs(clampMaxX.x - room.xMax) <= tolerance
                && Mathf.Abs(clampMinZ.y - room.yMin) <= tolerance
                && Mathf.Abs(clampMaxZ.y - room.yMax) <= tolerance,
                "247b 部屋の端でクランプされませんでした。");
            onJudgmentLine?.Invoke("PASS 247b Step の速度・斜め正規化・入力ゼロ・端クランプ");

            // 2. ScreenAt: 3 zones inside -> corresponding screen; outside -> Workshop
            Require(WaxPlayerZones.All.Length == 3, "247b ゾーン数が3ではありません。");
            for (int i = 0; i < WaxPlayerZones.All.Length; i++)
            {
                Rect bounds = WaxPlayerZones.All[i].Bounds;
                Require(bounds.xMin >= room.xMin && bounds.xMax <= room.xMax
                    && bounds.yMin >= room.yMin && bounds.yMax <= room.yMax,
                    "247b ゾーンが部屋の範囲外にはみ出しています。");
            }

            Require(WaxPlayerZones.TryGetZoneAt(WaxPlayerZones.Shop.Bounds.center, out WaxPlayerZone shopZone)
                && shopZone.Screen == WaxScreenId.Shop
                && WaxPlayerZones.ScreenAt(WaxPlayerZones.Shop.Bounds.center) == WaxScreenId.Shop,
                "247b 店ゾーン内側で Shop を返しませんでした。");
            Require(WaxPlayerZones.TryGetZoneAt(WaxPlayerZones.Display.Bounds.center, out WaxPlayerZone displayZone)
                && displayZone.Screen == WaxScreenId.Display
                && WaxPlayerZones.ScreenAt(WaxPlayerZones.Display.Bounds.center) == WaxScreenId.Display,
                "247b 展示ゾーン内側で Display を返しませんでした。");
            Require(WaxPlayerZones.TryGetZoneAt(WaxPlayerZones.Blending.Bounds.center, out WaxPlayerZone blendingZone)
                && blendingZone.Screen == WaxScreenId.Blending
                && WaxPlayerZones.ScreenAt(WaxPlayerZones.Blending.Bounds.center) == WaxScreenId.Blending,
                "247b 調合ゾーン内側で Blending を返しませんでした。");

            Vector2[] outsidePoints =
            {
                WaxPlayerMovement.DefaultPosition,
                Vector2.zero,
                new(WaxPlayerZones.Shop.Bounds.xMin - 1f, WaxPlayerZones.Shop.Bounds.center.y),
                new(WaxPlayerZones.Display.Bounds.center.x, WaxPlayerZones.Display.Bounds.yMin - 1f),
                new(WaxPlayerZones.Blending.Bounds.xMax + 1f, WaxPlayerZones.Blending.Bounds.center.y),
            };
            for (int i = 0; i < outsidePoints.Length; i++)
            {
                Require(!WaxPlayerZones.TryGetZoneAt(outsidePoints[i], out _)
                    && WaxPlayerZones.ScreenAt(outsidePoints[i]) == WaxScreenId.Workshop,
                    "247b ゾーン外側で Workshop を返しませんでした。");
            }
            onJudgmentLine?.Invoke("PASS 247b ScreenAt の3ゾーン判定と外側 Workshop");

            // 3. Screen flow: Shop -> Display -> Blending -> Workshop, same-screen returns false
            var state = new WaxProductState();
            Require(state.CurrentScreen == WaxScreenId.Workshop,
                "247b 初期画面が Workshop ではありません。");
            Require(WaxScreenFlow.TryGoTo(state, WaxScreenId.Shop) && state.CurrentScreen == WaxScreenId.Shop,
                "247b Workshop から Shop へ遷移できませんでした。");
            Require(!WaxScreenFlow.TryGoTo(state, WaxScreenId.Shop) && state.CurrentScreen == WaxScreenId.Shop,
                "247b Shop から同画面 Shop への遷移が false になりませんでした。");
            Require(WaxScreenFlow.TryGoTo(state, WaxScreenId.Display) && state.CurrentScreen == WaxScreenId.Display,
                "247b Shop から Display へ遷移できませんでした。");
            Require(!WaxScreenFlow.TryGoTo(state, WaxScreenId.Display) && state.CurrentScreen == WaxScreenId.Display,
                "247b Display から同画面 Display への遷移が false になりませんでした。");
            Require(WaxScreenFlow.TryGoTo(state, WaxScreenId.Blending) && state.CurrentScreen == WaxScreenId.Blending,
                "247b Display から Blending へ遷移できませんでした。");
            Require(!WaxScreenFlow.TryGoTo(state, WaxScreenId.Blending) && state.CurrentScreen == WaxScreenId.Blending,
                "247b Blending から同画面 Blending への遷移が false になりませんでした。");
            Require(WaxScreenFlow.TryGoTo(state, WaxScreenId.Workshop) && state.CurrentScreen == WaxScreenId.Workshop,
                "247b Blending から Workshop へ遷移できませんでした。");
            Require(!WaxScreenFlow.TryGoTo(state, WaxScreenId.Workshop) && state.CurrentScreen == WaxScreenId.Workshop,
                "247b Workshop から同画面 Workshop への遷移が false になりませんでした。");
            onJudgmentLine?.Invoke("PASS 247b WaxScreenFlow 導線（Shop→Display→Blending→Workshop）と同画面遷移拒否");
        }
    }
}
#endif
