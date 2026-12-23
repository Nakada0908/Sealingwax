using UnityEngine;
using UnityEngine.InputSystem;

namespace Sealingwax.Prototype
{
    // Keyboard and pointer bindings for the demo.
    public sealed partial class WaxFluidDemo
    {
        private float MaxManualStirRadius => WaxFluidSimulation.SpoonRadius - fluid.ActiveStirrerMaxRadius;

        internal static Vector2 ClampStirDisplacement(Vector2 displacement, float deltaTime, float maxSpeedMmPerSecond)
        {
            if (!(deltaTime > 0f) || !(maxSpeedMmPerSecond > 0f))
            {
                return Vector2.zero;
            }
            return Vector2.ClampMagnitude(displacement, maxSpeedMmPerSecond * deltaTime);
        }
        private void HandleKeyboard()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.tabKey.wasPressedThisFrame)
            {
                ToggleInventory();
                return;
            }
            if (inventoryOpen)
            {
                return;
            }

            if (!meltingMode && keyboard.spaceKey.wasPressedThisFrame)
            {
                TogglePress();
            }
            if (keyboard.rKey.wasPressedThisFrame)
            {
                ResetTrial();
            }
            if (keyboard.pKey.wasPressedThisFrame)
            {
                TogglePause();
            }
            if (keyboard.vKey.wasPressedThisFrame)
            {
                ToggleCamera();
            }
            if (keyboard.xKey.wasPressedThisFrame)
            {
                ToggleCloseView();
            }
            if (!meltingMode && keyboard.hKey.wasPressedThisFrame)
            {
                ToggleHead();
            }
            if (keyboard.fKey.wasPressedThisFrame)
            {
                ToggleDisplayMode();
            }
            if (keyboard.mKey.wasPressedThisFrame)
            {
                DumpMeasurement("manual");
                ResetMeasurements();
            }
            // 近接確認では画面にある確認用ボタンと同じ操作だけを受け付ける。
            if (closeView)
            {
                return;
            }
#if UNITY_EDITOR
            if (!meltingMode && keyboard.digit1Key.wasPressedThisFrame)
            {
                SelectAmount(false);
            }
            if (!meltingMode && keyboard.digit2Key.wasPressedThisFrame)
            {
                SelectAmount(true);
            }
#endif
            if (!meltingMode)
            {
                HandleStampTilt(keyboard.qKey.isPressed, keyboard.eKey.isPressed);
                HandleStampOffset(keyboard.aKey.isPressed, keyboard.dKey.isPressed);
            }
            if (!meltingMode && keyboard.sKey.wasPressedThisFrame)
            {
                CyclePressSpeed();
            }
            if (!meltingMode && keyboard.gKey.wasPressedThisFrame)
            {
                CycleGrooveWidth();
            }
            if (!meltingMode && keyboard.bKey.wasPressedThisFrame)
            {
                CycleGap();
            }
            if (meltingMode)
            {
                if (spoonStationMotion.IsMoving) return;
                if (keyboard.cKey.wasPressedThisFrame)
                {
                    ToggleStirring();
                }
                HandleSpoonTilt(keyboard.qKey.isPressed, keyboard.eKey.isPressed, keyboard.zKey.wasPressedThisFrame);
                HandleSpoonMove(
                    keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed,
                    keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed,
                    keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed,
                    keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed);
            }
        }

        // キーとボタンの重複を軸ごとに防ぎ、傾きと位置は同時に調整できるようにする。
        private void HandleStampTilt(bool decrease, bool increase)
        {
            if (decrease == increase || lastStampTiltFrame == Time.frameCount) return;
            lastStampTiltFrame = Time.frameCount;
            if (increase ? stampTiltDegrees >= MaxStampTiltDegrees : stampTiltDegrees <= -MaxStampTiltDegrees) return;
            float angle = StampTiltDegreesPerSecond * Time.unscaledDeltaTime;
            AdjustStampTilt(increase ? angle : -angle);
        }

        private void HandleStampOffset(bool left, bool right)
        {
            if (left == right || lastStampOffsetFrame == Time.frameCount) return;
            lastStampOffsetFrame = Time.frameCount;
            float distance = StampOffsetPerSecond * Time.unscaledDeltaTime;
            AdjustStampOffset(right ? distance : -distance);
        }

        private void HandleSpoonTilt(bool decrease, bool increase, bool level)
        {
            // キーとボタンを併用しても1フレーム分だけ傾ける。水平に戻す操作を優先する。
            if (!level && (decrease == increase || lastSpoonTiltFrame == Time.frameCount)) return;
            lastSpoonTiltFrame = Time.frameCount;
            if (level)
            {
                AdjustSpoon(-spoonTiltDegrees, 0f);
                return;
            }

            if (increase ? spoonTiltDegrees >= MaxSpoonTiltDegrees : spoonTiltDegrees <= 0f) return;
            float angle = SpoonTiltDegreesPerSecond * Time.unscaledDeltaTime;
            AdjustSpoon(increase ? angle : -angle, 0f);
        }

        private void HandleSpoonMove(bool left, bool right, bool forward, bool back)
        {
            float moveX = (right ? 1f : 0f) - (left ? 1f : 0f);
            float moveZ = (forward ? 1f : 0f) - (back ? 1f : 0f);
            if ((moveX == 0f && moveZ == 0f) || lastSpoonMoveFrame == Time.frameCount) return;
            lastSpoonMoveFrame = Time.frameCount;
            float distance = SpoonMovePerSecond * Time.unscaledDeltaTime;
            AdjustSpoon(0f, moveX * distance, moveZ * distance);
        }

        private void HandlePointer()
        {
            if (inventoryOpen)
            {
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
                selectingDropPosition = false;
                freehandPenDragging = false;
                freehandSurfacePicker.Invalidate();
                return;
            }
            if (!meltingMode)
            {
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
                selectingDropPosition = false;
                HandleFreehandPenPointer();
                return;
            }
            freehandPenDragging = false;
            freehandSurfacePicker.Invalidate();
            if (spoonStationMotion.IsMoving)
            {
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
                selectingDropPosition = false;
                return;
            }
            if (closeView)
            {
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
                selectingDropPosition = false;
                return;
            }
            if (beadMelting.HasBatch)
            {
                selectingDropPosition = false;
            }

            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.isPressed)
            {
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
                return;
            }

            Ray ray = demoCamera.ScreenPointToRay(mouse.position.ReadValue());
            bool hasHit = meltingStage.TryProjectToStirrerPlane(ray, out Vector2 hit);
            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (selectingDropPosition)
                {
                    if (hasHit && hit.magnitude <= WaxFluidSimulation.SpoonRadius)
                    {
                        dropPointXZ = WaxMeltingStage.ClampDropPoint(hit);
                        selectingDropPosition = false;
                        UpdateTrialPresentation();
                    }
                    manualStirring = false;
                    manualStirVelocity = Vector3.zero;
                    return;
                }
                if (hasHit && hit.magnitude <= WaxFluidSimulation.SpoonRadius)
                {
                    manualStirring = true;
                    manualStirTarget = Vector2.ClampMagnitude(hit, MaxManualStirRadius);
                    manualStirVelocity = Vector3.zero;
                }
                else
                {
                    manualStirring = false;
                    manualStirVelocity = Vector3.zero;
                }
                return;
            }

            if (!manualStirring)
            {
                return;
            }

            if (!hasHit)
            {
                manualStirVelocity = Vector3.zero;
                return;
            }

            Vector2 desiredTarget = Vector2.ClampMagnitude(hit, MaxManualStirRadius);
            float deltaTime = Time.unscaledDeltaTime;
            Vector2 displacement = ClampStirDisplacement(
                desiredTarget - manualStirTarget, deltaTime, MaxManualStirSpeedMmPerSecond);
            manualStirTarget += displacement;
            manualStirVelocity = deltaTime > 0f
                ? new Vector3(displacement.x / deltaTime, 0f, displacement.y / deltaTime)
                : Vector3.zero;
        }
    }
}
