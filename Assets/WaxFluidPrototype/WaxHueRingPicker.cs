using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // 単一定義の HSV⇔RGB 変換（Linear RGB 空間をそのまま扱う）。
    internal static class WaxColorHsv
    {
        private const float Epsilon = 1e-6f;

        internal static float NormalizeHue(float hue)
        {
            if (float.IsNaN(hue) || float.IsInfinity(hue)) return 0f;
            float wrapped = hue % 1f;
            if (wrapped < 0f) wrapped += 1f;
            return wrapped >= 1f ? 0f : wrapped;
        }

        internal static void RgbToHsv(Color linearRgb, out float hue, out float saturation, out float value)
        {
            float r = Mathf.Clamp01(linearRgb.r);
            float g = Mathf.Clamp01(linearRgb.g);
            float b = Mathf.Clamp01(linearRgb.b);

            float max = Mathf.Max(r, Mathf.Max(g, b));
            float min = Mathf.Min(r, Mathf.Min(g, b));
            float delta = max - min;

            value = max;
            saturation = max > Epsilon ? delta / max : 0f;

            if (delta <= Epsilon)
            {
                hue = 0f;
                return;
            }

            float sector;
            if (max == r)
                sector = ((g - b) / delta) % 6f;
            else if (max == g)
                sector = (b - r) / delta + 2f;
            else
                sector = (r - g) / delta + 4f;

            hue = NormalizeHue(sector / 6f);
        }

        internal static Color HsvToRgb(float hue, float saturation, float value)
        {
            float s = Mathf.Clamp01(saturation);
            float v = Mathf.Clamp01(value);
            if (s <= 0f) return new Color(v, v, v, 1f);

            float scaled = NormalizeHue(hue) * 6f;
            int sector = Mathf.FloorToInt(scaled) % 6;
            float f = scaled - Mathf.Floor(scaled);
            float p = v * (1f - s);
            float q = v * (1f - s * f);
            float t = v * (1f - s * (1f - f));

            return sector switch
            {
                0 => new Color(v, t, p, 1f),
                1 => new Color(q, v, p, 1f),
                2 => new Color(p, v, t, 1f),
                3 => new Color(p, q, v, 1f),
                4 => new Color(t, p, v, 1f),
                _ => new Color(v, p, q, 1f),
            };
        }

        internal static string FormatHex(Color linearColor)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(linearColor.r * 255f), 0, 255);
            int g = Mathf.Clamp(Mathf.RoundToInt(linearColor.g * 255f), 0, 255);
            int b = Mathf.Clamp(Mathf.RoundToInt(linearColor.b * 255f), 0, 255);
            return $"#{r:X2}{g:X2}{b:X2}";
        }
    }

    // IMGUI 非依存の色相環ピッカー状態と座標・ドラッグ判定。
    internal sealed class WaxHueRingPickerState
    {
        internal const float OuterRadiusFraction = 0.94f;
        internal const float InnerRadiusFraction = 0.62f;
        internal const float RingMidRadiusFraction = (OuterRadiusFraction + InnerRadiusFraction) * 0.5f;
        internal const float PreviewDiskRadiusFraction = 0.50f;
        internal const float HitOuterRadiusFraction = 1.00f;
        internal const float HitInnerRadiusFraction = 0.54f;

        private bool initialized;

        internal float Hue { get; private set; }
        internal float Saturation { get; private set; }
        internal float Value { get; private set; }
        internal Color CurrentColor { get; private set; }
        internal bool IsDraggingRing { get; private set; }

        internal WaxHueRingPickerState() : this(WaxParticleColor.Red) { }

        internal WaxHueRingPickerState(Color initialLinearRgb)
        {
            SyncFromRgb(initialLinearRgb);
        }

        internal void SyncFromRgb(Color linearRgb)
        {
            var clamped = new Color(
                Mathf.Clamp01(linearRgb.r),
                Mathf.Clamp01(linearRgb.g),
                Mathf.Clamp01(linearRgb.b),
                1f);

            if (initialized
                && Mathf.Abs(CurrentColor.r - clamped.r) <= 1e-5f
                && Mathf.Abs(CurrentColor.g - clamped.g) <= 1e-5f
                && Mathf.Abs(CurrentColor.b - clamped.b) <= 1e-5f)
            {
                return;
            }

            WaxColorHsv.RgbToHsv(clamped, out float h, out float s, out float v);
            if (!initialized || s > 1e-4f) Hue = h;
            Saturation = s;
            Value = v;
            CurrentColor = clamped;
            initialized = true;
        }

        internal bool SetHsv(float hue, float saturation, float value)
        {
            if (float.IsNaN(hue) || float.IsInfinity(hue)
                || float.IsNaN(saturation) || float.IsInfinity(saturation)
                || float.IsNaN(value) || float.IsInfinity(value))
            {
                return false;
            }

            float nextH = WaxColorHsv.NormalizeHue(hue);
            float nextS = Mathf.Clamp01(saturation);
            float nextV = Mathf.Clamp01(value);

            if (initialized
                && Mathf.Approximately(Hue, nextH)
                && Mathf.Approximately(Saturation, nextS)
                && Mathf.Approximately(Value, nextV))
            {
                return false;
            }

            Hue = nextH;
            Saturation = nextS;
            Value = nextV;
            CurrentColor = WaxColorHsv.HsvToRgb(Hue, Saturation, Value);
            initialized = true;
            return true;
        }

        internal bool SetHue(float hue) => SetHsv(hue, Saturation, Value);
        internal bool SetSaturation(float saturation) => SetHsv(Hue, saturation, Value);
        internal bool SetValue(float value) => SetHsv(Hue, Saturation, value);

        internal static float HueFromOffset(float nx, float nyUp)
            => WaxColorHsv.NormalizeHue(Mathf.Atan2(nyUp, nx) / (2f * Mathf.PI));

        internal static bool TryHueAtPoint(Rect ringRect, Vector2 guiPoint, bool requireOnRing, out float hue)
        {
            hue = 0f;
            if (ringRect.width <= 0f || ringRect.height <= 0f) return false;

            float half = Mathf.Min(ringRect.width, ringRect.height) * 0.5f;
            if (half <= 0f) return false;

            float cx = ringRect.x + ringRect.width * 0.5f;
            float cy = ringRect.y + ringRect.height * 0.5f;
            float nx = (guiPoint.x - cx) / half;
            // IMGUI の Y 座標は下向きのため、数学座標（上向き正）へ反転する。
            float nyUp = (cy - guiPoint.y) / half;
            float dist = Mathf.Sqrt(nx * nx + nyUp * nyUp);

            if (requireOnRing && (dist < HitInnerRadiusFraction || dist > HitOuterRadiusFraction))
                return false;
            if (dist <= 1e-6f) return false;

            hue = HueFromOffset(nx, nyUp);
            return true;
        }

        internal static Vector2 IndicatorCenter(Rect ringRect, float hue)
        {
            float half = Mathf.Min(ringRect.width, ringRect.height) * 0.5f;
            float cx = ringRect.x + ringRect.width * 0.5f;
            float cy = ringRect.y + ringRect.height * 0.5f;
            float angle = WaxColorHsv.NormalizeHue(hue) * 2f * Mathf.PI;
            float r = half * RingMidRadiusFraction;
            // IMGUI の Y 座標は下向きのため Sin を反転する。
            return new Vector2(cx + Mathf.Cos(angle) * r, cy - Mathf.Sin(angle) * r);
        }

        internal bool BeginRingDrag(Rect ringRect, Vector2 guiPoint, out bool colorChanged)
        {
            colorChanged = false;
            if (!TryHueAtPoint(ringRect, guiPoint, requireOnRing: true, out float hue))
                return false;

            IsDraggingRing = true;
            colorChanged = SetHue(hue);
            return true;
        }

        internal bool UpdateRingDrag(Rect ringRect, Vector2 guiPoint)
        {
            if (!IsDraggingRing || !TryHueAtPoint(ringRect, guiPoint, requireOnRing: false, out float hue))
                return false;

            return SetHue(hue);
        }

        internal void EndRingDrag()
        {
            IsDraggingRing = false;
        }
    }

    // 再利用可能な IMGUI 色相環ピッカー（色相リング＋彩度・明度スライダー＋現在色プレビュー）。
    internal sealed class WaxHueRingPicker
    {
        private const int RingTextureSize = 128;
        private const int DiskTextureSize = 32;
        private static readonly GUILayoutOption[] SliderLabelOptions = { GUILayout.Width(68f) };

        private Texture2D ringTexture;
        private Texture2D diskTexture;

        internal bool Draw(WaxHueRingPickerState state, float ringSize = 108f, GUIStyle labelStyle = null)
        {
            if (state == null) return false;
            GUIStyle resolvedStyle = labelStyle ?? GUI.skin.label;
            int controlId = GUIUtility.GetControlID(FocusType.Passive);

            GUILayout.BeginHorizontal();
            Rect ringRect = GUILayoutUtility.GetRect(
                ringSize, ringSize, GUILayout.Width(ringSize), GUILayout.Height(ringSize));
            bool changed = HandleRingInput(state, ringRect, controlId);

            if (Event.current.type == EventType.Repaint)
                DrawRingVisuals(state, ringRect);

            GUILayout.Space(8f);
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.Label($"色相 {Mathf.RoundToInt(state.Hue * 360f)}°  {WaxColorHsv.FormatHex(state.CurrentColor)}",
                resolvedStyle);

            GUILayout.BeginHorizontal();
            GUILayout.Label($"彩度 {state.Saturation:F2}", resolvedStyle, SliderLabelOptions);
            float nextS = GUILayout.HorizontalSlider(state.Saturation, 0f, 1f);
            GUILayout.EndHorizontal();
            if (nextS != state.Saturation)
                changed |= state.SetSaturation(nextS);

            GUILayout.BeginHorizontal();
            GUILayout.Label($"明度 {state.Value:F2}", resolvedStyle, SliderLabelOptions);
            float nextV = GUILayout.HorizontalSlider(state.Value, 0f, 1f);
            GUILayout.EndHorizontal();
            if (nextV != state.Value)
                changed |= state.SetValue(nextV);

            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            return changed;
        }

        internal void Release()
        {
            if (ringTexture != null)
            {
                CoreUtils.Destroy(ringTexture);
                ringTexture = null;
            }
            if (diskTexture != null)
            {
                CoreUtils.Destroy(diskTexture);
                diskTexture = null;
            }
        }

        private static bool HandleRingInput(WaxHueRingPickerState state, Rect ringRect, int controlId)
        {
            Event e = Event.current;
            if (!GUI.enabled)
            {
                if (state.IsDraggingRing) state.EndRingDrag();
                if (GUIUtility.hotControl == controlId) GUIUtility.hotControl = 0;
                return false;
            }

            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0:
                    if (state.BeginRingDrag(ringRect, e.mousePosition, out bool downChanged))
                    {
                        GUIUtility.hotControl = controlId;
                        GUIUtility.keyboardControl = 0;
                        e.Use();
                        return downChanged;
                    }
                    return false;

                case EventType.MouseDrag when GUIUtility.hotControl == controlId && state.IsDraggingRing:
                    bool dragChanged = state.UpdateRingDrag(ringRect, e.mousePosition);
                    e.Use();
                    return dragChanged;

                case EventType.MouseUp when GUIUtility.hotControl == controlId:
                    bool upChanged = state.UpdateRingDrag(ringRect, e.mousePosition);
                    state.EndRingDrag();
                    GUIUtility.hotControl = 0;
                    e.Use();
                    return upChanged;

                default:
                    if (state.IsDraggingRing && GUIUtility.hotControl != controlId
                        && e.type != EventType.Layout && e.type != EventType.Repaint)
                    {
                        state.EndRingDrag();
                    }
                    return false;
            }
        }

        private void DrawRingVisuals(WaxHueRingPickerState state, Rect ringRect)
        {
            EnsureTextures();

            Color previousColor = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(ringRect, ringTexture, ScaleMode.ScaleToFit, alphaBlend: true);

            float size = Mathf.Min(ringRect.width, ringRect.height);
            float cx = ringRect.x + ringRect.width * 0.5f;
            float cy = ringRect.y + ringRect.height * 0.5f;
            float previewDiameter = size * WaxHueRingPickerState.PreviewDiskRadiusFraction;
            float borderDiameter = previewDiameter + 4f;

            GUI.color = new Color(0.85f, 0.85f, 0.88f, 0.95f);
            GUI.DrawTexture(
                new Rect(cx - borderDiameter * 0.5f, cy - borderDiameter * 0.5f, borderDiameter, borderDiameter),
                diskTexture, ScaleMode.ScaleToFit, alphaBlend: true);

            Color previewSrgb = state.CurrentColor.gamma;
            previewSrgb.a = 1f;
            GUI.color = previewSrgb;
            GUI.DrawTexture(
                new Rect(cx - previewDiameter * 0.5f, cy - previewDiameter * 0.5f, previewDiameter, previewDiameter),
                diskTexture, ScaleMode.ScaleToFit, alphaBlend: true);

            Vector2 knob = WaxHueRingPickerState.IndicatorCenter(ringRect, state.Hue);
            DrawKnob(knob, 14f, new Color(0.08f, 0.08f, 0.10f, 0.95f));
            DrawKnob(knob, 11f, Color.white);
            Color pureHueSrgb = WaxColorHsv.HsvToRgb(state.Hue, 1f, 1f).gamma;
            pureHueSrgb.a = 1f;
            DrawKnob(knob, 7f, pureHueSrgb);

            GUI.color = previousColor;
        }

        private void DrawKnob(Vector2 center, float diameter, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(
                new Rect(center.x - diameter * 0.5f, center.y - diameter * 0.5f, diameter, diameter),
                diskTexture, ScaleMode.ScaleToFit, alphaBlend: true);
        }

        private void EnsureTextures()
        {
            if (ringTexture == null) ringTexture = CreateRingTexture();
            if (diskTexture == null) diskTexture = CreateDiskTexture();
        }

        private static Texture2D CreateRingTexture()
        {
            var texture = new Texture2D(
                RingTextureSize, RingTextureSize, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };

            float aa = 2f / RingTextureSize;
            float inner = WaxHueRingPickerState.InnerRadiusFraction;
            float outer = WaxHueRingPickerState.OuterRadiusFraction;
            var pixels = new Color[RingTextureSize * RingTextureSize];

            for (int y = 0; y < RingTextureSize; y++)
            for (int x = 0; x < RingTextureSize; x++)
            {
                float nx = ((x + 0.5f) / RingTextureSize) * 2f - 1f;
                // Texture2D は y=0 が下のため、そのまま上向き正。
                float nyUp = ((y + 0.5f) / RingTextureSize) * 2f - 1f;
                float dist = Mathf.Sqrt(nx * nx + nyUp * nyUp);

                float outerAlpha = Mathf.Clamp01((outer + aa - dist) / (2f * aa));
                float innerAlpha = Mathf.Clamp01((dist - (inner - aa)) / (2f * aa));
                float alpha = outerAlpha * innerAlpha;

                int idx = y * RingTextureSize + x;
                if (alpha <= 0f)
                {
                    pixels[idx] = Color.clear;
                    continue;
                }

                float hue = WaxHueRingPickerState.HueFromOffset(nx, nyUp);
                Color srgb = WaxColorHsv.HsvToRgb(hue, 1f, 1f).gamma;
                srgb.a = alpha;
                pixels[idx] = srgb;
            }

            texture.SetPixels(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return texture;
        }

        private static Texture2D CreateDiskTexture()
        {
            var texture = new Texture2D(
                DiskTextureSize, DiskTextureSize, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };

            float aa = 2f / DiskTextureSize;
            const float radius = 0.92f;
            var pixels = new Color[DiskTextureSize * DiskTextureSize];

            for (int y = 0; y < DiskTextureSize; y++)
            for (int x = 0; x < DiskTextureSize; x++)
            {
                float nx = ((x + 0.5f) / DiskTextureSize) * 2f - 1f;
                float ny = ((y + 0.5f) / DiskTextureSize) * 2f - 1f;
                float dist = Mathf.Sqrt(nx * nx + ny * ny);
                float alpha = Mathf.Clamp01((radius + aa - dist) / (2f * aa));
                pixels[y * DiskTextureSize + x] = new Color(1f, 1f, 1f, alpha);
            }

            texture.SetPixels(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return texture;
        }
    }
}
