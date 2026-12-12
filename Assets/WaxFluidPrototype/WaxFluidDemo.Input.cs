using UnityEngine;
using UnityEngine.InputSystem;

namespace Sealingwax.Prototype
{
    // Keyboard bindings for the same actions used by the GUI.
    public sealed partial class WaxFluidDemo
    {
        private void HandleKeyboard()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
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
            if (!meltingMode && keyboard.digit1Key.wasPressedThisFrame)
            {
                SelectAmount(false);
            }
            if (!meltingMode && keyboard.digit2Key.wasPressedThisFrame)
            {
                SelectAmount(true);
            }
            if (!meltingMode && keyboard.qKey.wasPressedThisFrame)
            {
                AdjustStampTilt(-StampTiltStepDegrees);
            }
            if (!meltingMode && keyboard.eKey.wasPressedThisFrame)
            {
                AdjustStampTilt(StampTiltStepDegrees);
            }
            if (!meltingMode && keyboard.aKey.wasPressedThisFrame)
            {
                AdjustStampOffset(-StampOffsetStep);
            }
            if (!meltingMode && keyboard.dKey.wasPressedThisFrame)
            {
                AdjustStampOffset(StampOffsetStep);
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
                if (keyboard.cKey.wasPressedThisFrame)
                {
                    ToggleStirring();
                }
                if (keyboard.sKey.wasPressedThisFrame)
                {
                    CycleStirringSpeed();
                }
                HandleSpoonTilt(keyboard.qKey.isPressed, keyboard.eKey.isPressed, keyboard.zKey.wasPressedThisFrame);
                if (keyboard.aKey.wasPressedThisFrame)
                {
                    AdjustSpoon(0f, -PourOffsetStep);
                }
                if (keyboard.dKey.wasPressedThisFrame)
                {
                    AdjustSpoon(0f, PourOffsetStep);
                }
            }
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
    }
}
