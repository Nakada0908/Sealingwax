using UnityEngine;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal const float DoublePressSpeed = 50f; // 仮: 背景が固まり始める前に押し切る。
        private float secondPressHeight;
        private float? cutImprintHeight;
        private float cutImprintTilt;
        private Texture2D cutImprintHeightfield;
        private bool DoublePressActive => fluid.DoublePressSource != null;

        private void DrawStampWorkControls()
        {
            if (!DoublePressActive)
            {
                DrawPoolFilmControls();
                DrawHeadReleaseControls();
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && CanFinishPiece;
                if (DrawButton("完成品として確定")) TryFinishPiece();
                GUI.enabled = enabled;
                if (!fluid.UsesPatternStamp) DrawCutPatternControls();
            }
            if (!fluid.UsesPatternStamp) DrawDoublePressControls();
        }

        private void DrawDoublePressControls()
        {
            DrawLabel("07-2 パーツを戻して二度押し（仮）");
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !DoublePressActive && cutResult != null
                && !pressed && !releasing && stampHeight >= RaisedStampHeight;
            if (DrawButton("パーツをヘッドにはめる")) MountCutPart();
            GUI.enabled = enabled;
            if (!DoublePressActive) return;

            if (fluid.MountedPartCount == 0)
            {
                DrawLabel(releasing ? "ヘッドを上げています。" : "離型しました。二色の境目を確認できます。");
                return;
            }
            GUI.enabled = enabled && fluid.BackgroundCount == 0;
            if (DrawButton("背景色の蝋を注ぐ")) fluid.TryPourBackground(stampOffset);
            GUI.enabled = enabled && fluid.BackgroundCount > 0 && !pressed && !releasing;
            if (DrawButton("二度押しする")) TogglePress();
            GUI.enabled = enabled && pressed
                && (blockedBySolid || (fullPressAt >= 0f && fluid.CanReleaseHead));
            if (DrawButton(blockedBySolid ? "パーツを付けたままヘッドを上げる" : "固まった封蝋からヘッドを上げる")) TogglePress();
            GUI.enabled = enabled;
        }

        private void MountCutPart()
        {
            if (SheetReturnBlocked) return;
            float center = cutImprintOffset ?? stampOffset;
            // 仮: 押し切った型の姿勢を再使用する。押し跡の記録がなければ水平なヘッドに合わせる。
            float tilt = cutImprintHeight.HasValue ? cutImprintTilt : 0f;
            float referenceHeight = cutImprintHeight ?? 0f;
            if (!cutImprintHeight.HasValue)
            {
                for (int i = 0; i < cutResult.Positions.Length; i++)
                {
                    if (!cutResult.InPart[i]) continue;
                    Vector4 p = cutResult.Positions[i];
                    float recess = Mathf.Abs(p.x - center) < fluid.GrooveWidth * 0.5f
                        ? WaxFluidSimulation.GrooveDepth : 0f;
                    referenceHeight = Mathf.Max(referenceHeight, p.y + fluid.CollisionRadius - recess);
                }
            }
            float target = referenceHeight + fluid.ParticleSpacing;
            if (!fluid.TryMountPart(cutResult, RaisedStampHeight, target)) return;

            densityRenderer.ClearSurfaceCoatings();
            freehandPenDragging = false;
            freehandSurfacePicker.Invalidate();
            ClearUnderlay();
            ClearPoolFilm();
            secondPressHeight = target;
            InvalidateSurfaceDetails();
            stampTiltDegrees = tilt;
            stampOffset = center;
            ClearCutResult();
            showHead = true;
            paused = true;
            accumulator = 0f;
            fullPressAt = -1f;
            PositionCamera();
            ResetMeasurements();
        }
    }
}
