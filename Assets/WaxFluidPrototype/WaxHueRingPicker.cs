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

    // IMGUI 非依存の色相環＋内側 SV 四角ピッカー状態と座標・ドラッグ判定。
    internal sealed class WaxHueRingPickerState
    {
        internal const float OuterRadiusFraction = 0.96f;
        internal const float InnerRadiusFraction = 0.76f;
        internal const float RingMidRadiusFraction = (OuterRadiusFraction + InnerRadiusFraction) * 0.5f;
        internal const float HitOuterRadiusFraction = 1.00f;
        internal const float HitInnerRadiusFraction = 0.72f;
        // 四隅の半径 = 0.48 * sqrt(2) ≒ 0.6788 < HitInnerRadiusFraction (0.72) < InnerRadiusFraction (0.76)
        internal const float SvSquareHalfExtentFraction = 0.48f;

        private bool initialized;

        internal float Hue { get; private set; }
        internal float Saturation { get; private set; }
        internal float Value { get; private set; }
        internal Color CurrentColor { get; private set; }
        internal bool IsDraggingRing { get; private set; }
        internal bool IsDraggingSquare { get; private set; }
        internal bool IsDragging => IsDraggingRing || IsDraggingSquare;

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
        internal bool SetSaturationValue(float saturation, float value) => SetHsv(Hue, saturation, value);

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

        internal static Rect SvSquareRect(Rect pickerRect)
        {
            if (pickerRect.width <= 0f || pickerRect.height <= 0f)
                return new Rect(pickerRect.x, pickerRect.y, 0f, 0f);

            float half = Mathf.Min(pickerRect.width, pickerRect.height) * 0.5f;
            if (half <= 0f)
                return new Rect(pickerRect.x, pickerRect.y, 0f, 0f);

            float halfExtent = half * SvSquareHalfExtentFraction;
            float side = halfExtent * 2f;
            float cx = pickerRect.x + pickerRect.width * 0.5f;
            float cy = pickerRect.y + pickerRect.height * 0.5f;
            return new Rect(cx - halfExtent, cy - halfExtent, side, side);
        }

        internal static bool TrySvAtPoint(Rect pickerRect, Vector2 guiPoint, bool requireInsideSquare,
            out float saturation, out float value)
        {
            saturation = 0f;
            value = 0f;
            Rect sq = SvSquareRect(pickerRect);
            if (sq.width <= 0f || sq.height <= 0f) return false;

            if (requireInsideSquare
                && (guiPoint.x < sq.xMin || guiPoint.x > sq.xMax
                    || guiPoint.y < sq.yMin || guiPoint.y > sq.yMax))
            {
                return false;
            }

            saturation = Mathf.Clamp01((guiPoint.x - sq.xMin) / sq.width);
            // IMGUI の Y 座標は下向きのため、上=1・下=0 へ反転する。
            value = Mathf.Clamp01(1f - (guiPoint.y - sq.yMin) / sq.height);
            return true;
        }

        internal static Vector2 SvIndicatorCenter(Rect pickerRect, float saturation, float value)
        {
            Rect sq = SvSquareRect(pickerRect);
            float s = Mathf.Clamp01(saturation);
            float v = Mathf.Clamp01(value);
            return new Vector2(sq.xMin + s * sq.width, sq.yMin + (1f - v) * sq.height);
        }

        internal bool BeginRingDrag(Rect ringRect, Vector2 guiPoint, out bool colorChanged)
        {
            colorChanged = false;
            if (!TryHueAtPoint(ringRect, guiPoint, requireOnRing: true, out float hue))
                return false;

            IsDraggingSquare = false;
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

        internal bool BeginSquareDrag(Rect pickerRect, Vector2 guiPoint, out bool colorChanged)
        {
            colorChanged = false;
            if (!TrySvAtPoint(pickerRect, guiPoint, requireInsideSquare: true, out float s, out float v))
                return false;

            IsDraggingRing = false;
            IsDraggingSquare = true;
            colorChanged = SetSaturationValue(s, v);
            return true;
        }

        internal bool UpdateSquareDrag(Rect pickerRect, Vector2 guiPoint)
        {
            if (!IsDraggingSquare || !TrySvAtPoint(pickerRect, guiPoint, requireInsideSquare: false, out float s, out float v))
                return false;

            return SetSaturationValue(s, v);
        }

        internal void EndSquareDrag()
        {
            IsDraggingSquare = false;
        }

        internal void EndDrag()
        {
            IsDraggingRing = false;
            IsDraggingSquare = false;
        }
    }

    // 再利用可能な IMGUI 色相環＋SV 四角ピッカー（色相リング＋内側 SV 平面＋彩度・明度スライダー＋現在色プレビュー）。
    internal sealed class WaxHueRingPicker
    {
        internal const float DefaultPickerSize = 132f;

        private const int RingTextureSize = 128;
        private const int SvTextureSize = 64;
        private const int DiskTextureSize = 32;
        private const float SvHueRebuildEpsilon = 0.0005f;
        private static readonly GUILayoutOption[] ExpandWidthOptions = { GUILayout.ExpandWidth(true) };
        private static readonly GUILayoutOption[] SliderLabelOptions = { GUILayout.Width(68f) };
        private static readonly GUILayoutOption[] PreviewSwatchOptions = { GUILayout.Width(28f), GUILayout.Height(18f) };

        private Texture2D ringTexture;
        private Texture2D svSquareTexture;
        private Texture2D diskTexture;
        private Texture2D whiteTexture;
        private Color32[] svSquarePixels;
        private float cachedSvTextureHue = float.NaN;
        private float cachedRingSize = -1f;
        private GUILayoutOption[] cachedRingLayoutOptions;
        private int cachedHueDegrees = -1;
        private int cachedColorR = -1;
        private int cachedColorG = -1;
        private int cachedColorB = -1;
        private string cachedHueHexLabel;
        private float cachedSaturation = float.NaN;
        private string cachedSaturationLabel;
        private float cachedValue = float.NaN;
        private string cachedValueLabel;

        internal bool Draw(WaxHueRingPickerState state, float ringSize = DefaultPickerSize, GUIStyle labelStyle = null)
        {
            if (state == null) return false;
            GUIStyle resolvedStyle = labelStyle ?? GUI.skin.label;
            int controlId = GUIUtility.GetControlID(FocusType.Passive);

            GUILayout.BeginHorizontal();
            Rect ringRect = GUILayoutUtility.GetRect(
                ringSize, ringSize, GetRingLayoutOptions(ringSize));
            bool changed = HandlePickerInput(state, ringRect, controlId);

            if (Event.current.type == EventType.Repaint)
                DrawPickerVisuals(state, ringRect);

            GUILayout.Space(8f);
            GUILayout.BeginVertical(ExpandWidthOptions);

            GUILayout.BeginHorizontal();
            Rect swatchRect = GUILayoutUtility.GetRect(28f, 18f, PreviewSwatchOptions);
            if (Event.current.type == EventType.Repaint)
            {
                EnsureTextures();
                Color previousColor = GUI.color;
                GUI.color = new Color(0.85f, 0.85f, 0.88f, 0.95f);
                GUI.DrawTexture(swatchRect, whiteTexture, ScaleMode.StretchToFill, alphaBlend: false);
                Color previewSrgb = state.CurrentColor.gamma;
                previewSrgb.a = 1f;
                GUI.color = previewSrgb;
                GUI.DrawTexture(
                    new Rect(swatchRect.x + 1f, swatchRect.y + 1f, swatchRect.width - 2f, swatchRect.height - 2f),
                    whiteTexture, ScaleMode.StretchToFill, alphaBlend: false);
                GUI.color = previousColor;
            }
            GUILayout.Space(6f);
            int hueDeg = Mathf.RoundToInt(state.Hue * 360f);
            int rByte = Mathf.Clamp(Mathf.RoundToInt(state.CurrentColor.r * 255f), 0, 255);
            int gByte = Mathf.Clamp(Mathf.RoundToInt(state.CurrentColor.g * 255f), 0, 255);
            int bByte = Mathf.Clamp(Mathf.RoundToInt(state.CurrentColor.b * 255f), 0, 255);
            if (cachedHueHexLabel == null || cachedHueDegrees != hueDeg
                || cachedColorR != rByte || cachedColorG != gByte || cachedColorB != bByte)
            {
                cachedHueDegrees = hueDeg;
                cachedColorR = rByte;
                cachedColorG = gByte;
                cachedColorB = bByte;
                cachedHueHexLabel = $"色相 {hueDeg}°  {WaxColorHsv.FormatHex(state.CurrentColor)}";
            }
            GUILayout.Label(cachedHueHexLabel, resolvedStyle);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (cachedSaturationLabel == null || cachedSaturation != state.Saturation)
            {
                cachedSaturation = state.Saturation;
                cachedSaturationLabel = $"彩度 {cachedSaturation:F2}";
            }
            GUILayout.Label(cachedSaturationLabel, resolvedStyle, SliderLabelOptions);
            float nextS = GUILayout.HorizontalSlider(state.Saturation, 0f, 1f);
            GUILayout.EndHorizontal();
            if (nextS != state.Saturation)
                changed |= state.SetSaturation(nextS);

            GUILayout.BeginHorizontal();
            if (cachedValueLabel == null || cachedValue != state.Value)
            {
                cachedValue = state.Value;
                cachedValueLabel = $"明度 {cachedValue:F2}";
            }
            GUILayout.Label(cachedValueLabel, resolvedStyle, SliderLabelOptions);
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
            if (svSquareTexture != null)
            {
                CoreUtils.Destroy(svSquareTexture);
                svSquareTexture = null;
            }
            if (diskTexture != null)
            {
                CoreUtils.Destroy(diskTexture);
                diskTexture = null;
            }
            if (whiteTexture != null)
            {
                CoreUtils.Destroy(whiteTexture);
                whiteTexture = null;
            }
            svSquarePixels = null;
            cachedSvTextureHue = float.NaN;
        }

        private GUILayoutOption[] GetRingLayoutOptions(float ringSize)
        {
            if (cachedRingLayoutOptions == null || !Mathf.Approximately(cachedRingSize, ringSize))
            {
                cachedRingSize = ringSize;
                cachedRingLayoutOptions = new[] { GUILayout.Width(ringSize), GUILayout.Height(ringSize) };
            }
            return cachedRingLayoutOptions;
        }

        private static bool HandlePickerInput(WaxHueRingPickerState state, Rect ringRect, int controlId)
        {
            Event e = Event.current;
            if (!GUI.enabled)
            {
                if (state.IsDragging) state.EndDrag();
                if (GUIUtility.hotControl == controlId) GUIUtility.hotControl = 0;
                return false;
            }

            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0:
                    if (state.BeginSquareDrag(ringRect, e.mousePosition, out bool squareDownChanged))
                    {
                        GUIUtility.hotControl = controlId;
                        GUIUtility.keyboardControl = 0;
                        e.Use();
                        return squareDownChanged;
                    }
                    if (state.BeginRingDrag(ringRect, e.mousePosition, out bool ringDownChanged))
                    {
                        GUIUtility.hotControl = controlId;
                        GUIUtility.keyboardControl = 0;
                        e.Use();
                        return ringDownChanged;
                    }
                    return false;

                case EventType.MouseDrag when GUIUtility.hotControl == controlId && state.IsDragging:
                    bool dragChanged = state.IsDraggingSquare
                        ? state.UpdateSquareDrag(ringRect, e.mousePosition)
                        : state.UpdateRingDrag(ringRect, e.mousePosition);
                    e.Use();
                    return dragChanged;

                case EventType.MouseUp when GUIUtility.hotControl == controlId:
                    bool upChanged = state.IsDraggingSquare
                        ? state.UpdateSquareDrag(ringRect, e.mousePosition)
                        : state.UpdateRingDrag(ringRect, e.mousePosition);
                    state.EndDrag();
                    GUIUtility.hotControl = 0;
                    e.Use();
                    return upChanged;

                default:
                    if (state.IsDragging && GUIUtility.hotControl != controlId
                        && e.type != EventType.Layout && e.type != EventType.Repaint)
                    {
                        state.EndDrag();
                    }
                    return false;
            }
        }

        private void DrawPickerVisuals(WaxHueRingPickerState state, Rect ringRect)
        {
            EnsureTextures();
            UpdateSvSquareTextureIfNeeded(state.Hue);

            Color previousColor = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(ringRect, ringTexture, ScaleMode.ScaleToFit, alphaBlend: true);

            Rect svRect = WaxHueRingPickerState.SvSquareRect(ringRect);
            GUI.color = new Color(0.08f, 0.08f, 0.10f, 0.95f);
            GUI.DrawTexture(
                new Rect(svRect.x - 2f, svRect.y - 2f, svRect.width + 4f, svRect.height + 4f),
                whiteTexture, ScaleMode.StretchToFill, alphaBlend: false);
            GUI.color = new Color(0.85f, 0.85f, 0.88f, 0.95f);
            GUI.DrawTexture(
                new Rect(svRect.x - 1f, svRect.y - 1f, svRect.width + 2f, svRect.height + 2f),
                whiteTexture, ScaleMode.StretchToFill, alphaBlend: false);
            GUI.color = Color.white;
            GUI.DrawTexture(svRect, svSquareTexture, ScaleMode.StretchToFill, alphaBlend: false);

            Vector2 hueKnob = WaxHueRingPickerState.IndicatorCenter(ringRect, state.Hue);
            DrawKnob(hueKnob, 12f, new Color(0.08f, 0.08f, 0.10f, 0.95f));
            DrawKnob(hueKnob, 9.5f, Color.white);
            Color pureHueSrgb = WaxColorHsv.HsvToRgb(state.Hue, 1f, 1f).gamma;
            pureHueSrgb.a = 1f;
            DrawKnob(hueKnob, 6f, pureHueSrgb);

            Vector2 svKnob = WaxHueRingPickerState.SvIndicatorCenter(ringRect, state.Saturation, state.Value);
            DrawKnob(svKnob, 12f, new Color(0.08f, 0.08f, 0.10f, 0.95f));
            DrawKnob(svKnob, 9.5f, Color.white);
            Color currentSrgb = state.CurrentColor.gamma;
            currentSrgb.a = 1f;
            DrawKnob(svKnob, 6f, currentSrgb);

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
            if (whiteTexture == null) whiteTexture = CreateWhiteTexture();
            if (svSquareTexture == null)
            {
                svSquareTexture = new Texture2D(
                    SvTextureSize, SvTextureSize, TextureFormat.RGBA32, mipChain: false, linear: false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                svSquarePixels = new Color32[SvTextureSize * SvTextureSize];
                cachedSvTextureHue = float.NaN;
            }
            else if (svSquarePixels == null || svSquarePixels.Length != SvTextureSize * SvTextureSize)
            {
                svSquarePixels = new Color32[SvTextureSize * SvTextureSize];
                cachedSvTextureHue = float.NaN;
            }
        }

        private void UpdateSvSquareTextureIfNeeded(float hue)
        {
            float normalizedHue = WaxColorHsv.NormalizeHue(hue);
            if (!float.IsNaN(cachedSvTextureHue))
            {
                float delta = Mathf.Abs(normalizedHue - cachedSvTextureHue);
                float circularDelta = delta > 0.5f ? 1f - delta : delta;
                if (circularDelta <= SvHueRebuildEpsilon) return;
            }

            const float invMax = 1f / (SvTextureSize - 1);
            for (int y = 0; y < SvTextureSize; y++)
            {
                // Texture2D は y=0 が下のため、下が明度0・上が明度1。
                float v = y * invMax;
                int rowOffset = y * SvTextureSize;
                for (int x = 0; x < SvTextureSize; x++)
                {
                    float s = x * invMax;
                    Color srgb = WaxColorHsv.HsvToRgb(normalizedHue, s, v).gamma;
                    srgb.a = 1f;
                    svSquarePixels[rowOffset + x] = srgb;
                }
            }

            svSquareTexture.SetPixels32(svSquarePixels);
            svSquareTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            cachedSvTextureHue = normalizedHue;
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

        private static Texture2D CreateWhiteTexture()
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.HideAndDontSave,
            };
            texture.SetPixel(0, 0, Color.white);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return texture;
        }
    }
}
