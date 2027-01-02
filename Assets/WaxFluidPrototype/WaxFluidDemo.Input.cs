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
        private bool IsScreenOverlayOpen => productState != null && productState.CurrentScreen != WaxScreenId.Workshop;

        // 項目372：座り視点の注ぐ工程（および傾け中のPress継続注ぎ）で E/Q/Z スプーン傾けを有効化する判定。
        internal static bool CanUseSeatedKeyboardSpoonTilt(
            bool isSeatedFirstPerson,
            bool meltingMode,
            WaxWorkStep workStep,
            bool isSpoonMoving,
            WaxSpoonStation spoonStation,
            float spoonTiltDegrees)
            => isSeatedFirstPerson
                && meltingMode
                && !isSpoonMoving
                && spoonStation != WaxSpoonStation.Furnace
                && (workStep == WaxWorkStep.Pour
                    || (workStep == WaxWorkStep.Press && spoonTiltDegrees > 0f));

        internal bool IsSeatedKeyboardSpoonTiltActive =>
            !closeView
            && !IsBlendingScreenOpen
            && !encyclopediaOpen
            && !inventoryOpen
            && !IsScreenOverlayOpen
            && CanUseSeatedKeyboardSpoonTilt(
                playMode.IsSeatedFirstPerson,
                meltingMode,
                workFlow.CurrentStep,
                spoonStationMotion.IsMoving,
                spoonStationMotion.Station,
                spoonTiltDegrees);

        internal bool TryHandleFirstPersonInteractKey()
        {
            if (!IsFirstPersonMode || IsSeatedKeyboardSpoonTiltActive) return false;
            UpdateFirstPersonTargetPrompt();
            if (firstPersonTargetPrompt.ExecutableAction != WaxInteractAction.None)
            {
                TryExecuteFirstPersonAction(firstPersonTargetPrompt.ExecutableAction);
            }
            return true;
        }

        internal void ApplySpoonTiltKeyboardInput(
            bool decreaseHeld,
            bool increaseHeld,
            bool levelPressed,
            WaxScreenId zoneScreen,
            bool interactPressed,
            float deltaTime,
            int frameCount)
        {
            if (!meltingMode || spoonStationMotion.IsMoving) return;
            if (IsFirstPersonMode)
            {
                if (!IsSeatedKeyboardSpoonTiltActive) return;
                HandleSpoonTilt(decreaseHeld, increaseHeld, levelPressed, deltaTime, frameCount);
                return;
            }

            bool trialTiltIncrease = zoneScreen == WaxScreenId.Workshop && !interactPressed && increaseHeld;
            HandleSpoonTilt(decreaseHeld, trialTiltIncrease, levelPressed, deltaTime, frameCount);
        }

        // 項目392：座り視点の注ぐ工程（項目372と同一条件）で WASD／矢印によるスプーン注ぎ位置（XZ）移動を有効化する判定。
        internal static bool CanUseSeatedKeyboardSpoonMove(
            bool isSeatedFirstPerson,
            bool meltingMode,
            WaxWorkStep workStep,
            bool isSpoonMoving,
            WaxSpoonStation spoonStation,
            float spoonTiltDegrees)
            => CanUseSeatedKeyboardSpoonTilt(
                isSeatedFirstPerson,
                meltingMode,
                workStep,
                isSpoonMoving,
                spoonStation,
                spoonTiltDegrees);

        internal bool IsSeatedKeyboardSpoonMoveActive => IsSeatedKeyboardSpoonTiltActive;

        internal void ApplySpoonMoveKeyboardInput(
            bool leftHeld,
            bool rightHeld,
            bool forwardHeld,
            bool backHeld,
            float deltaTime,
            int frameCount)
        {
            if (!meltingMode || spoonStationMotion.IsMoving) return;
            if (!IsSeatedKeyboardSpoonMoveActive) return;
            HandleSpoonMove(leftHeld, rightHeld, forwardHeld, backHeld, deltaTime, frameCount);
        }

        internal readonly struct WaxMeltDragStirResult
        {
            internal readonly bool ManualStirring;
            internal readonly Vector2 TargetXZ;
            internal readonly Vector3 Velocity;
            internal readonly bool ClearToggleStirring;

            internal WaxMeltDragStirResult(
                bool manualStirring,
                Vector2 targetXZ,
                Vector3 velocity,
                bool clearToggleStirring)
            {
                ManualStirring = manualStirring;
                TargetXZ = targetXZ;
                Velocity = velocity;
                ClearToggleStirring = clearToggleStirring;
            }
        }

        internal static bool CanUseMeltDragStir(
            bool isMeltDragStirTarget,
            bool meltingMode,
            bool isSpoonMoving)
            => isMeltDragStirTarget && meltingMode && !isSpoonMoving;

        internal static WaxMeltDragStirResult EvaluateMeltDragStir(
            bool canDragStir,
            bool currentlyManualStirring,
            Vector2 currentTargetXZ,
            bool leftPressedThisFrame,
            bool leftHeld,
            bool leftReleasedThisFrame,
            bool pointerOverUi,
            bool hasHit,
            Vector2 hitXZ,
            float startRadius,
            float maxStirRadius,
            float deltaTime,
            float maxSpeedMmPerSecond)
        {
            if (!canDragStir || !leftHeld || leftReleasedThisFrame)
                return new WaxMeltDragStirResult(false, currentTargetXZ, Vector3.zero, false);

            float clampedMaxRadius = Mathf.Max(0f, maxStirRadius);
            if (leftPressedThisFrame)
            {
                if (!pointerOverUi && hasHit && hitXZ.magnitude <= startRadius)
                {
                    Vector2 startTarget = Vector2.ClampMagnitude(hitXZ, clampedMaxRadius);
                    return new WaxMeltDragStirResult(true, startTarget, Vector3.zero, true);
                }
                return new WaxMeltDragStirResult(false, currentTargetXZ, Vector3.zero, false);
            }

            if (!currentlyManualStirring)
                return new WaxMeltDragStirResult(false, currentTargetXZ, Vector3.zero, false);

            if (!hasHit)
                return new WaxMeltDragStirResult(true, currentTargetXZ, Vector3.zero, false);

            Vector2 desiredTarget = Vector2.ClampMagnitude(hitXZ, clampedMaxRadius);
            Vector2 displacement = ClampStirDisplacement(
                desiredTarget - currentTargetXZ, deltaTime, maxSpeedMmPerSecond);
            Vector2 nextTarget = currentTargetXZ + displacement;
            Vector3 velocity = deltaTime > 0f
                ? new Vector3(displacement.x / deltaTime, 0f, displacement.y / deltaTime)
                : Vector3.zero;
            return new WaxMeltDragStirResult(true, nextTarget, velocity, false);
        }

        private bool spatulaInserted;
        private Vector2? spatulaPress;
        private const float SpatulaClickDistancePixels = 6f;

        private void ResetMeltSpatula()
        {
            if (!spatulaInserted && !spatulaPress.HasValue) return;
            spatulaInserted = false;
            spatulaPress = null;
            manualStirring = false;
            manualStirVelocity = Vector3.zero;
        }

        internal void ApplyMeltDragScreenInput(
            Vector2 screenPosition,
            bool leftPressedThisFrame,
            bool leftHeld,
            bool leftReleasedThisFrame,
            bool pointerOverUi,
            float deltaTime)
        {
            if (!IsMeltSpatulaTarget || spoonStationMotion.IsMoving)
            {
                ResetMeltSpatula();
                return;
            }

            if (leftPressedThisFrame)
            {
                spatulaPress = !pointerOverUi && meltingStage.HitsPlaySpatula(screenPosition) ? screenPosition : null;
                if (spatulaPress.HasValue && spatulaInserted)
                {
                    // 柄からでも刃先の位置を起点にする。クリック判定中は物理を動かさない。
                    ApplyMeltDragInput(true, true, false, false, true, manualStirTarget, deltaTime);
                }
            }
            if (spatulaPress.HasValue)
            {
                bool moved = Vector2.Distance(spatulaPress.Value, screenPosition) > SpatulaClickDistancePixels;
                if (leftReleasedThisFrame || !leftHeld)
                {
                    spatulaPress = null;
                    ApplyMeltDragInput(false, false, true, false, false, default, deltaTime);
                    if (leftReleasedThisFrame && !moved && !pointerOverUi && meltingStage.HitsPlaySpatula(screenPosition))
                    {
                        spatulaInserted = !spatulaInserted;
                        manualStirTarget = Vector2.zero;
                        SyncMeltSpatula();
                    }
                    return;
                }
                if (!moved) return;

                spatulaPress = null;
                if (!spatulaInserted) return;
                leftPressedThisFrame = false;
            }

            bool hasHit = false;
            Vector2 hitXZ = default;
            if (leftHeld && !leftReleasedThisFrame && demoCamera != null && meltingStage != null)
            {
                Ray ray = demoCamera.ScreenPointToRay(screenPosition);
                hasHit = meltingStage.TryProjectToStirrerPlane(ray, out hitXZ);
            }
            ApplyMeltDragInput(
                leftPressedThisFrame, leftHeld, leftReleasedThisFrame, pointerOverUi, hasHit, hitXZ, deltaTime);
        }

        internal void ApplyMeltDragInput(
            bool leftPressedThisFrame,
            bool leftHeld,
            bool leftReleasedThisFrame,
            bool pointerOverUi,
            bool hasHit,
            Vector2 hitXZ,
            float deltaTime)
        {
            bool canDrag = spatulaInserted && CanUseMeltDragStir(
                IsMeltDragStirTarget, meltingMode, spoonStationMotion.IsMoving);
            float maxRadius = fluid != null ? MaxManualStirRadius : WaxFluidSimulation.SpoonRadius;
            WaxMeltDragStirResult result = EvaluateMeltDragStir(
                canDrag,
                manualStirring,
                manualStirTarget,
                leftPressedThisFrame,
                leftHeld,
                leftReleasedThisFrame,
                pointerOverUi,
                hasHit,
                hitXZ,
                WaxFluidSimulation.SpoonRadius,
                maxRadius,
                deltaTime,
                MaxManualStirSpeedMmPerSecond);
            if (result.ClearToggleStirring && stirring)
            {
                stirring = false;
                ResetMeasurements();
            }
            manualStirring = result.ManualStirring;
            manualStirTarget = result.TargetXZ;
            manualStirVelocity = result.Velocity;
        }

        private void CancelActivePointerTools()
        {
            spatulaPress = null;
            manualStirring = false;
            manualStirVelocity = Vector3.zero;
            selectingDropPosition = false;
            CancelSpoonLoadingDrag();
            CommitActivePenStroke();
        }

        // 項目376：工房（アトリエ実プレイ）ではカーソルを常に表示し、ロックしない。
        internal static bool ShouldAlwaysShowCursor(WaxPlayMode playMode, string sceneName)
            => WaxPlayCanvasUi.IsRealPlayUiTarget(playMode, sceneName);

        internal bool ShouldKeepAtelierRealPlayCursorVisible =>
            ShouldAlwaysShowCursor(playMode.Current, gameObject.scene.name);

        internal static bool CanLockFirstPersonCursor(WaxPlayMode playMode, string sceneName, bool requestedLock)
            => requestedLock
                && playMode == WaxPlayMode.FirstPersonPlay
                && !ShouldAlwaysShowCursor(playMode, sceneName);

        internal static (bool visible, CursorLockMode lockState) ResolveCursorState(
            WaxPlayMode playMode,
            string sceneName,
            bool requestedLock)
        {
            bool locked = CanLockFirstPersonCursor(playMode, sceneName, requestedLock);
            return (!locked, locked ? CursorLockMode.Locked : CursorLockMode.None);
        }

        internal static bool ShouldLockCursorOnFirstPersonClick(
            WaxPlayMode playMode,
            string sceneName,
            WaxFirstPersonCameraMode cameraMode,
            bool pointerOverUi,
            bool overlayOpen,
            bool leftButtonPressedThisFrame)
        {
            if (!leftButtonPressedThisFrame || pointerOverUi || overlayOpen) return false;
            return CanLockFirstPersonCursor(playMode, sceneName, requestedLock: true);
        }

        internal static bool ShouldUseFreeWalkDragLook(
            WaxPlayMode playMode,
            string sceneName,
            WaxFirstPersonCameraMode cameraMode)
            => ShouldAlwaysShowCursor(playMode, sceneName)
                && cameraMode == WaxFirstPersonCameraMode.FreeWalk;

        internal static bool UpdateFreeWalkDragState(
            bool currentlyDragging,
            bool canDragLook,
            bool pointerOverUi,
            bool leftPressedThisFrame,
            bool leftHeld,
            bool leftReleasedThisFrame)
        {
            if (!canDragLook || !leftHeld || leftReleasedThisFrame) return false;
            if (leftPressedThisFrame) return !pointerOverUi;
            return currentlyDragging;
        }

        internal void EnsureAtelierRealPlayCursorVisible()
        {
            if (!ShouldKeepAtelierRealPlayCursorVisible) return;
            firstPersonCursorLocked = false;
            if (Cursor.lockState != CursorLockMode.None)
                Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible)
                Cursor.visible = true;
        }

        private void OnApplicationFocus(bool hasFocus) => HandleApplicationFocus(hasFocus);

        internal void HandleApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                draggingFreeWalkLook = false;
                if (IsMeltDragStirTarget || manualStirring || spoonDragMode != WaxSpoonDragPlaceMode.None)
                    CancelActivePointerTools();
            }
            if (playMode != null) EnsureAtelierRealPlayCursorVisible();
        }

        private void SetFirstPersonCursorLock(bool locked)
        {
            var (visible, lockState) = ResolveCursorState(playMode.Current, gameObject.scene.name, locked);
            firstPersonCursorLocked = lockState == CursorLockMode.Locked;
            Cursor.lockState = lockState;
            Cursor.visible = visible;
            if (!locked || !ShouldUseFreeWalkDragLook(
                playMode.Current, gameObject.scene.name, playMode.FirstPersonCameraMode))
            {
                draggingFreeWalkLook = false;
            }
        }

        private void HandleKeyboard()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (IsAtelierRealPlayUiTarget && keyboard.f12Key.wasPressedThisFrame)
            {
                ToggleProductionImGui();
                return;
            }

            if (IsBlendingScreenOpen)
            {
                if (keyboard.escapeKey.wasPressedThisFrame) TryExitBlendingScreen();
                return;
            }
            if (encyclopediaOpen) return;
            if (!IsScreenOverlayOpen && keyboard.tabKey.wasPressedThisFrame)
            {
                ToggleInventory();
                return;
            }
            if (inventoryOpen)
            {
                return;
            }
            if (IsViewingFinishedTrayInRealPlay) return;
            if (IsFirstPersonMode && keyboard.escapeKey.wasPressedThisFrame
                && (firstPersonCursorLocked || Cursor.lockState == CursorLockMode.Locked))
            {
                SetFirstPersonCursorLock(false);
                return;
            }

            bool interactPressed = false;
            WaxScreenId zoneScreen = WaxScreenId.Workshop;
            if (!closeView && productState != null)
            {
                float moveX = ((keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) ? 1f : 0f)
                    - ((keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) ? 1f : 0f);
                float moveZ = ((keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) ? 1f : 0f)
                    - ((keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) ? 1f : 0f);
                bool hasMoveInput = moveX != 0f || moveZ != 0f;
                interactPressed = keyboard.eKey.wasPressedThisFrame;

                if (IsScreenOverlayOpen)
                {
                    if (interactPressed)
                    {
                        WaxScreenFlow.TryGoTo(productState, WaxScreenId.Workshop);
                    }
                    else if (hasMoveInput && !playMode.IsSeatedFirstPerson)
                    {
                        if (playMode.IsFreeWalkFirstPerson)
                        {
                            firstPersonPosition = WaxFirstPersonInteractions.StepFirstPersonFloor(
                                firstPersonPosition, firstPersonYaw, moveX, moveZ, Time.unscaledDeltaTime);
                        }
                        else
                        {
                            playerPosition = WaxPlayerMovement.Step(playerPosition, moveX, moveZ, Time.unscaledDeltaTime);
                        }
                        WaxScreenFlow.TryGoTo(productState, WaxScreenId.Workshop);
                    }
                    return;
                }

                if (hasMoveInput)
                {
                    if (IsFirstPersonMode)
                    {
                        if (playMode.IsFreeWalkFirstPerson)
                        {
                            firstPersonPosition = WaxFirstPersonInteractions.StepFirstPersonFloor(
                                firstPersonPosition, firstPersonYaw, moveX, moveZ, Time.unscaledDeltaTime);
                        }
                    }
                    else
                    {
                        playerPosition = WaxPlayerMovement.Step(playerPosition, moveX, moveZ, Time.unscaledDeltaTime);
                    }
                }
                zoneScreen = WaxEnvironmentLayout.ShouldShowZones(playMode.Current)
                    ? WaxPlayerZones.ScreenAt(playerPosition)
                    : WaxScreenId.Workshop;
                if (interactPressed)
                {
                    if (IsFirstPersonMode)
                    {
                        if (playMode.IsFreeWalkFirstPerson && IsAtelierRealPlayUiTarget
                            && WaxRoomLayout.IsNearWorkshopDesk(firstPersonPosition)
                            && TrySitAtWorkshopDesk())
                            return;
                        if (TryHandleFirstPersonInteractKey())
                            return;
                    }
                    else
                    {
                        bool enteredScreen = zoneScreen == WaxScreenId.Blending
                            ? TryEnterBlendingScreen()
                            : WaxScreenFlow.TryGoTo(productState, zoneScreen);
                        if (enteredScreen)
                        {
                            CancelActivePointerTools();
                            SetFirstPersonCursorLock(false);
                            return;
                        }
                    }
                }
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
            if (!IsFirstPersonMode && keyboard.vKey.wasPressedThisFrame)
            {
                ToggleCamera();
            }
            if (!IsFirstPersonMode && keyboard.xKey.wasPressedThisFrame)
            {
                ToggleCloseView();
            }
            if (!meltingMode && keyboard.hKey.wasPressedThisFrame)
            {
                ToggleHead();
            }
            if (keyboard.fKey.wasPressedThisFrame)
            {
                if (IsFirstPersonMode && playMode.IsFreeWalkFirstPerson && IsAtelierRealPlayUiTarget)
                {
                    if (TryHandleWorkshopDoorKey())
                        return;
                    if (WaxRoomLayout.IsNearWorkshopDesk(firstPersonPosition) && TrySitAtWorkshopDesk())
                        return;
                }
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
            bool tiltIncrease = !IsFirstPersonMode && zoneScreen == WaxScreenId.Workshop && !interactPressed && keyboard.eKey.isPressed;
            if (!meltingMode)
            {
                HandleStampTilt(keyboard.qKey.isPressed, tiltIncrease);
            }
            if (!meltingMode && keyboard.gKey.wasPressedThisFrame)
            {
                CycleGrooveWidth();
            }
            if (!meltingMode && !IsPressParametersFixed && keyboard.bKey.wasPressedThisFrame)
            {
                CycleGap();
            }
            if (meltingMode)
            {
                if (spoonStationMotion.IsMoving) return;
                if (!IsAtelierRealPlayUiTarget && keyboard.cKey.wasPressedThisFrame)
                {
                    ToggleStirring();
                }
                ApplySpoonTiltKeyboardInput(
                    keyboard.qKey.isPressed,
                    keyboard.eKey.isPressed,
                    keyboard.zKey.wasPressedThisFrame,
                    zoneScreen,
                    interactPressed,
                    Time.unscaledDeltaTime,
                    Time.frameCount);
                ApplySpoonMoveKeyboardInput(
                    keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed,
                    keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed,
                    keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed,
                    keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed,
                    Time.unscaledDeltaTime,
                    Time.frameCount);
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
            => HandleSpoonTilt(decrease, increase, level, Time.unscaledDeltaTime, Time.frameCount);

        internal void HandleSpoonTilt(bool decrease, bool increase, bool level, float deltaTime, int frameCount)
        {
            // キーとボタンを併用しても1フレーム分だけ傾ける。水平に戻す操作を優先する。
            if (!level && (decrease == increase || lastSpoonTiltFrame == frameCount)) return;
            lastSpoonTiltFrame = frameCount;
            if (level)
            {
                AdjustSpoon(-spoonTiltDegrees, 0f);
                return;
            }

            if (increase ? spoonTiltDegrees >= MaxSpoonTiltDegrees : spoonTiltDegrees <= 0f) return;
            float angle = SpoonTiltDegreesPerSecond * deltaTime;
            AdjustSpoon(increase ? angle : -angle, 0f);
        }

        private void HandleSpoonMove(bool left, bool right, bool forward, bool back)
            => HandleSpoonMove(left, right, forward, back, Time.unscaledDeltaTime, Time.frameCount);

        internal void HandleSpoonMove(bool left, bool right, bool forward, bool back, float deltaTime, int frameCount)
        {
            float moveX = (right ? 1f : 0f) - (left ? 1f : 0f);
            float moveZ = (forward ? 1f : 0f) - (back ? 1f : 0f);
            if (!(deltaTime > 0f) || (moveX == 0f && moveZ == 0f) || lastSpoonMoveFrame == frameCount) return;
            lastSpoonMoveFrame = frameCount;
            float distance = SpoonMovePerSecond * deltaTime;
            AdjustSpoon(0f, moveX * distance, moveZ * distance);
        }

        internal void ApplyFirstPersonLookDelta(Vector2 delta)
        {
            if (!IsFirstPersonMode || delta == Vector2.zero) return;
            if (playMode.IsSeatedFirstPerson)
            {
                if (stepCamera.IsInputBlocked) return;
                float baseYaw = stepCameraInitialized
                    ? stepCamera.ActiveBaseYawDegrees
                    : WaxFirstPersonInteractions.SeatedDefaultLookAngles(activeLayout).yaw;
                (firstPersonYaw, firstPersonPitch) = WaxFirstPersonInteractions.ApplySeatedPlayerLookInput(
                    firstPersonYaw, firstPersonPitch, delta.x, delta.y, baseYaw);
                return;
            }

            firstPersonYaw = Mathf.Repeat(
                firstPersonYaw + delta.x * WaxFirstPersonInteractions.MouseSensitivityDegreesPerPixel,
                360f);
            firstPersonPitch = Mathf.Clamp(
                firstPersonPitch - delta.y * WaxFirstPersonInteractions.MouseSensitivityDegreesPerPixel,
                WaxFirstPersonInteractions.MinPitchDegrees,
                WaxFirstPersonInteractions.MaxPitchDegrees);
        }

        internal void HandleFirstPersonPointer(
            bool overlayOpen,
            bool leftPressedThisFrame,
            bool leftHeld,
            bool leftReleasedThisFrame,
            bool pointerOverUi,
            Vector2 mouseDelta)
        {
            if (!IsFirstPersonMode) return;
            if (ShouldKeepAtelierRealPlayCursorVisible)
            {
                EnsureAtelierRealPlayCursorVisible();
                bool canDragLook = !overlayOpen && ShouldUseFreeWalkDragLook(
                    playMode.Current, gameObject.scene.name, playMode.FirstPersonCameraMode);
                draggingFreeWalkLook = UpdateFreeWalkDragState(
                    draggingFreeWalkLook,
                    canDragLook,
                    pointerOverUi,
                    leftPressedThisFrame,
                    leftHeld,
                    leftReleasedThisFrame);
                if (draggingFreeWalkLook && mouseDelta != Vector2.zero)
                {
                    ApplyFirstPersonLookDelta(mouseDelta);
                }
                CancelActivePointerTools();
                return;
            }

            firstPersonCursorLocked = Cursor.lockState == CursorLockMode.Locked;
            if (overlayOpen)
            {
                SetFirstPersonCursorLock(false);
                CancelActivePointerTools();
                return;
            }

            if (firstPersonCursorLocked)
            {
                if (mouseDelta != Vector2.zero)
                {
                    ApplyFirstPersonLookDelta(mouseDelta);
                }
            }
            else if (ShouldLockCursorOnFirstPersonClick(
                playMode.Current,
                gameObject.scene.name,
                playMode.FirstPersonCameraMode,
                pointerOverUi,
                overlayOpen,
                leftPressedThisFrame))
            {
                SetFirstPersonCursorLock(true);
            }
            CancelActivePointerTools();
        }

        private void HandlePointer()
        {
            if (IsViewingFinishedTrayInRealPlay)
            {
                if (inventoryOpen || encyclopediaOpen || IsScreenOverlayOpen) CancelActivePointerTools();
                else HandleFreehandPenPointer();
                return;
            }
            if (IsFirstPersonMode)
            {
                bool overlayOpen = inventoryOpen || encyclopediaOpen || IsScreenOverlayOpen || IsBlendingScreenOpen;
                Mouse fpMouse = Mouse.current;
                if (fpMouse == null)
                {
                    if (ShouldKeepAtelierRealPlayCursorVisible)
                    {
                        EnsureAtelierRealPlayCursorVisible();
                        draggingFreeWalkLook = false;
                        CancelActivePointerTools();
                    }
                    else if (overlayOpen)
                    {
                        SetFirstPersonCursorLock(false);
                        CancelActivePointerTools();
                    }
                    return;
                }
                bool leftPressed = fpMouse.leftButton.wasPressedThisFrame;
                bool leftHeld = fpMouse.leftButton.isPressed;
                bool leftReleased = fpMouse.leftButton.wasReleasedThisFrame;
                Vector2 mousePosition = fpMouse.position.ReadValue();
                bool pointerOverUi = (leftPressed || (leftReleased && spatulaPress.HasValue))
                    && IsPointerOverGuiPanel(mousePosition);
                if (IsMeltSpatulaTarget)
                {
                    EnsureAtelierRealPlayCursorVisible();
                    draggingFreeWalkLook = false;
                    ApplyMeltDragScreenInput(
                        mousePosition, leftPressed, leftHeld, leftReleased, pointerOverUi, Time.unscaledDeltaTime);
                    return;
                }
                if (IsSpoonLoadingDragPlaceTarget)
                {
                    EnsureAtelierRealPlayCursorVisible();
                    draggingFreeWalkLook = false;
                    bool overUiNow = IsPointerOverGuiPanel(mousePosition);
                    ApplySpoonLoadingBeadDragScreenInput(
                        mousePosition, leftPressed, leftHeld, leftReleased, overUiNow);
                    return;
                }
                HandleFirstPersonPointer(
                    overlayOpen,
                    leftPressed,
                    leftHeld,
                    leftReleased,
                    pointerOverUi,
                    fpMouse.delta.ReadValue());
                return;
            }
            if (inventoryOpen || encyclopediaOpen || IsScreenOverlayOpen)
            {
                CancelActivePointerTools();
                return;
            }
            if (HandleFreehandPenPointer())
            {
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
                selectingDropPosition = false;
                return;
            }
            if (!meltingMode)
            {
                manualStirring = false;
                manualStirVelocity = Vector3.zero;
                selectingDropPosition = false;
                return;
            }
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
