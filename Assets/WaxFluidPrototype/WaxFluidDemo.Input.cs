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
                if (keyboard.qKey.wasPressedThisFrame)
                {
                    AdjustSpoon(-SpoonTiltStepDegrees, 0f);
                }
                if (keyboard.eKey.wasPressedThisFrame)
                {
                    AdjustSpoon(SpoonTiltStepDegrees, 0f);
                }
                if (keyboard.zKey.wasPressedThisFrame)
                {
                    AdjustSpoon(-spoonTiltDegrees, 0f);
                }
                if (keyboard.aKey.wasPressedThisFrame)
                {
                    AdjustSpoon(0f, -PourOffsetStep);
                }
                if (keyboard.dKey.wasPressedThisFrame)
                {
                    AdjustSpoon(0f, PourOffsetStep);
                }
            }
            if (keyboard.mKey.wasPressedThisFrame)
            {
                DumpMeasurement("manual");
                ResetMeasurements();
            }
        }
    }
}
