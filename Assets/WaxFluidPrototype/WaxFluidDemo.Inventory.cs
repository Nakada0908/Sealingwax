using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Tab-toggled Minecraft-style grid inventory for sheets (1 slot per sheet, non-stackable)
    // and owned wax (stacked by WaxKind with counts).
    public sealed partial class WaxFluidDemo
    {
        private const int SheetIconResolution = 64;
        private const int WaxIconResolution = 48;
        private const float InventoryWidth = 660f;
        private const float InventoryHeight = 580f;
        private const float InventoryContentWidth = InventoryWidth - 64f;
        private static readonly GUILayoutOption[] InventoryCloseButtonOptions = { GUILayout.Width(110f), GUILayout.Height(24f) };
        private static readonly GUILayoutOption[] InventoryScrollOptions = { GUILayout.ExpandHeight(true) };
        private static readonly GUILayoutOption[] InventoryDetailPanelOptions =
            { GUILayout.Width(InventoryContentWidth), GUILayout.MinHeight(168f) };
        private static readonly GUILayoutOption[] InventoryPreviewOptions = { GUILayout.Width(88f), GUILayout.Height(88f) };
        private static readonly GUILayoutOption[] InventoryPlaceThinSheetButtonOptions = { GUILayout.Width(240f), GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] InventoryChipOptions = { GUILayout.Width(14f), GUILayout.Height(14f) };
        private static readonly GUILayoutOption[] InventoryChipLabelOptions = { GUILayout.ExpandWidth(false) };
        private static readonly GUILayoutOption[] InventoryActionButtonHeightOptions = { GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] InventoryUseWaxButtonOptions = { GUILayout.Width(180f), GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] LotHexInputOptions = { GUILayout.Width(84f) };
        private static readonly GUILayoutOption[] LotSearchButtonOptions = { GUILayout.Width(64f) };
        private static readonly GUILayoutOption[] LotHuePickerButtonOptions = { GUILayout.Width(72f) };
        private static readonly GUILayoutOption[] LotApplyPickerButtonOptions = { GUILayout.Width(104f) };
        private static readonly GUILayoutOption[] LotCancelPickerButtonOptions = { GUILayout.Width(84f) };
        private static readonly GUILayoutOption[] LotClearButtonOptions = { GUILayout.Width(52f) };
        private static readonly GUILayoutOption[] LotSortButtonOptions = { GUILayout.Width(64f) };
        private static readonly string InventoryEmptyGuideText =
            $"溶かす試験で注ぎ終えると、スプーン残量（暫定下限 Standard換算 {WaxSpoonFilm.MinResidueParticles} 粒子以上）に応じてシートが1枚生成されます。";
        private static readonly string InventoryEmptySizeBandsText =
            $"暫定サイズ帯（Standard換算粒子数）：小(16mm) {WaxSpoonFilm.MinResidueParticles}–{WaxSpoonFilm.MediumSizeMinParticles - 1} ／ 中(22mm) {WaxSpoonFilm.MediumSizeMinParticles}–{WaxSpoonFilm.LargeSizeMinParticles - 1} ／ 大(28mm) {WaxSpoonFilm.LargeSizeMinParticles}+";
        private readonly PanelText<int> inventorySheetHeaderText = new();
        private readonly PanelText<int> finishedPieceCountText = new();
        private readonly PanelText<int> inventoryThinSheetHeaderText = new();
        private readonly PanelText<decimal> inventoryWaxHeaderText = new();
        private readonly PanelText<decimal>[] inventoryWaxCountText = new PanelText<decimal>[WaxKindStock.AllKinds.Length];
        private readonly PanelText<(int palette, int size)> inventoryThinSheetDetailText = new();
        private readonly PanelText<(int size, int residue)> inventoryFilmDetailText = new();
        private readonly PanelText<(int kind, decimal beads)> inventoryWaxDetailTitleText = new();
        private readonly PanelText<int> inventoryWaxDetailThermalText = new();

        private readonly Dictionary<WaxSpoonFilm, Texture2D> filmIconCache = new();
        private readonly Dictionary<WaxSpoonFilm, (WaxSpoonFilmColor[] sorted, string[] labels)> filmColorDisplayCache = new();
        private readonly Dictionary<int, Texture2D> thinSheetIconCache = new();
        private readonly Dictionary<int, Texture2D> waxKindIconCache = new();
        private readonly Dictionary<uint, Texture2D> lotChipCache = new();
        private readonly WaxHueRingPicker hueRingPicker = new();
        private readonly WaxLotColourSearchState lotSearch = new();
        private readonly List<WaxLot> orderedLots = new();
        private readonly List<(WaxLot lot, long lotId, string shapeId, decimal grams, WaxColorTotals colour, long lastUsedSeq)> cachedLotSources = new();
        private WaxProductState cachedLotRowsState;
        private WaxInventorySort cachedLotRowsSort;
        private Color? cachedLotRowsSearchColour;
        private bool cachedLotRowsValid;
        private readonly List<(Texture2D chip, string label)> lotRows = new();
        private readonly List<WaxSpoonFilm> staleFilmIcons = new();
        private Texture2D inventoryWhiteTexture;
        private Rect inventoryDetailPanelRect;
        private Vector2 inventoryScroll;
        private GUIStyle inventorySlotLabelStyle;
        private GUIStyle inventoryBadgeStyle;
        private GUIStyle inventoryCountStyle;
        private GUIStyle inventoryDetailTitleStyle;
        private GUIStyle inventoryDetailPanelStyle;

        private void EnsureInventoryResources()
        {
            if (inventoryWhiteTexture == null)
            {
                inventoryWhiteTexture = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false, linear: false);
                inventoryWhiteTexture.SetPixel(0, 0, Color.white);
                inventoryWhiteTexture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                inventoryWhiteTexture.hideFlags = HideFlags.HideAndDontSave;
            }
            if (inventorySlotLabelStyle == null)
            {
                inventorySlotLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperCenter,
                    fontSize = 11,
                    clipping = TextClipping.Clip
                };
                inventorySlotLabelStyle.normal.textColor = Color.white;
            }
            if (inventoryBadgeStyle == null)
            {
                inventoryBadgeStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperLeft,
                    fontSize = 11,
                    fontStyle = FontStyle.Bold
                };
                inventoryBadgeStyle.normal.textColor = new Color(0.95f, 0.95f, 0.95f, 1f);
            }
            if (inventoryCountStyle == null)
            {
                inventoryCountStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.LowerRight,
                    fontSize = 14,
                    fontStyle = FontStyle.Bold
                };
                inventoryCountStyle.normal.textColor = Color.white;
            }
            if (inventoryDetailTitleStyle == null)
            {
                inventoryDetailTitleStyle = new GUIStyle(statusStyle)
                {
                    fontSize = 14
                };
                inventoryDetailPanelStyle = new GUIStyle
                {
                    padding = new RectOffset(12, 12, 10, 10)
                };
            }
        }

        private void ReleaseInventoryResources()
        {
            headPreviews.Clear();
            modelThumbnails.Clear();
            foreach (Texture2D icon in filmIconCache.Values)
            {
                if (icon != null) Destroy(icon);
            }
            filmIconCache.Clear();
            filmColorDisplayCache.Clear();

            foreach (Texture2D icon in thinSheetIconCache.Values)
            {
                if (icon != null) Destroy(icon);
            }
            thinSheetIconCache.Clear();

            foreach (Texture2D icon in waxKindIconCache.Values)
            {
                if (icon != null) Destroy(icon);
            }
            waxKindIconCache.Clear();

            foreach (Texture2D chip in lotChipCache.Values) Destroy(chip);
            lotChipCache.Clear();
            hueRingPicker.Release();
            lotRows.Clear();
            orderedLots.Clear();
            cachedLotSources.Clear();
            cachedLotRowsState = null;
            cachedLotRowsValid = false;

            if (inventoryWhiteTexture != null)
            {
                Destroy(inventoryWhiteTexture);
                inventoryWhiteTexture = null;
            }
        }

        private void PruneFilmIconCache()
        {
            if (filmIconCache.Count == 0 && filmColorDisplayCache.Count == 0) return;
            staleFilmIcons.Clear();
            WaxSpoonFilm activePool = densityRenderer?.PoolFilmSheet?.Film;
            WaxSpoonFilm activeUnderlay = densityRenderer?.SpoonFilmSheet?.Film;
            bool IsRetained(WaxSpoonFilm cached) => spoonFilmStock.Contains(cached)
                || ReferenceEquals(cached, spoonFilm)
                || ReferenceEquals(cached, activePool)
                || ReferenceEquals(cached, activeUnderlay);
            foreach (WaxSpoonFilm cached in filmIconCache.Keys)
            {
                if (IsRetained(cached)) continue;
                staleFilmIcons.Add(cached);
            }
            foreach (WaxSpoonFilm cached in filmColorDisplayCache.Keys)
            {
                if (filmIconCache.ContainsKey(cached) || IsRetained(cached)) continue;
                staleFilmIcons.Add(cached);
            }
            for (int i = 0; i < staleFilmIcons.Count; i++)
            {
                WaxSpoonFilm film = staleFilmIcons[i];
                if (filmIconCache.TryGetValue(film, out Texture2D tex) && tex != null)
                    Destroy(tex);
                filmIconCache.Remove(film);
                filmColorDisplayCache.Remove(film);
            }
            staleFilmIcons.Clear();
        }

        private (WaxSpoonFilmColor[] sorted, string[] labels) GetOrCreateFilmColorDisplay(WaxSpoonFilm film)
        {
            if (filmColorDisplayCache.TryGetValue(film, out var display)) return display;

            var sorted = new WaxSpoonFilmColor[film.Colors.Length];
            Array.Copy(film.Colors, sorted, sorted.Length);
            Array.Sort(sorted, static (a, b) => b.Fraction.CompareTo(a.Fraction));
            var labels = new string[sorted.Length];
            for (int i = 0; i < sorted.Length; i++)
            {
                WaxSpoonFilmColor part = sorted[i];
                labels[i] = $"{ResolveColorChipName(part.Units)} {part.Fraction:P0}";
            }
            display = (sorted, labels);
            filmColorDisplayCache.Add(film, display);
            return display;
        }

        private Texture2D GetOrCreateFilmIcon(WaxSpoonFilm film)
        {
            if (film == null) return null;
            if (filmIconCache.TryGetValue(film, out Texture2D existing) && existing != null)
                return existing;

            var texture = new Texture2D(SheetIconResolution, SheetIconResolution,
                TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            float[] samples = film.Colors.Length > 1 ? WaxSpoonFilm.BuildMarbleSamples(film.MarbleSeed) : null;
            Color[] rankColors = samples != null ? WaxSpoonFilm.BuildMarbleRankColors(film, samples.Length) : null;
            float diskRadius = film.Size switch
            {
                WaxSheetSize.Small => 0.62f,
                WaxSheetSize.Large => 0.90f,
                _ => 0.76f
            };
            float edgeWidth = 2.2f / SheetIconResolution;
            var pixels = new Color[SheetIconResolution * SheetIconResolution];

            for (int y = 0; y < SheetIconResolution; y++)
            for (int x = 0; x < SheetIconResolution; x++)
            {
                float nx = ((x + 0.5f) / SheetIconResolution) * 2f - 1f;
                float nz = ((y + 0.5f) / SheetIconResolution) * 2f - 1f;
                float dist = Mathf.Sqrt(nx * nx + nz * nz);
                int pixelIndex = y * SheetIconResolution + x;
                if (dist > diskRadius + edgeWidth)
                {
                    pixels[pixelIndex] = Color.clear;
                    continue;
                }

                float u = nx / diskRadius;
                float v = nz / diskRadius;
                Color linear = WaxSpoonFilm.SampleMarbleLinearColor(film, u, v, samples, rankColors);
                // Subtle top-left highlight and rim darkening so the wax disk reads clearly on the slot.
                float shade = 1f + Mathf.Clamp((-u * 0.10f + v * 0.12f), -0.12f, 0.14f);
                float rimT = Mathf.Clamp01((dist - (diskRadius - 0.09f)) / 0.09f);
                shade *= Mathf.Lerp(1f, 0.78f, rimT);
                Color litLinear = new(
                    Mathf.Clamp01(linear.r * shade),
                    Mathf.Clamp01(linear.g * shade),
                    Mathf.Clamp01(linear.b * shade),
                    1f);
                Color srgb = litLinear.gamma;
                srgb.a = Mathf.Clamp01((diskRadius + edgeWidth - dist) / (2f * edgeWidth));
                pixels[pixelIndex] = srgb;
            }

            texture.SetPixels(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            filmIconCache[film] = texture;
            return texture;
        }

        private Texture2D GetOrCreateWaxKindIcon(WaxKind kind)
        {
            int key = (int)kind;
            if (waxKindIconCache.TryGetValue(key, out Texture2D existing) && existing != null)
                return existing;

            var texture = new Texture2D(WaxIconResolution, WaxIconResolution,
                TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color baseLinear = kind switch
            {
                WaxKind.Runny => WaxParticleColor.Red,
                WaxKind.Tenacious => new Color(0.45f, 0.12f, 0.32f),
                WaxKind.GlitterTenacious => WaxParticleColor.Gold,
                WaxKind.Sunflower => new Color(0.88f, 0.68f, 0.08f),
                WaxKind.GlueGun => new Color(0.68f, 0.84f, 0.90f),
                _ => WaxParticleColor.Red
            };
            float baseAlpha = kind == WaxKind.GlueGun ? 0.65f : 1f;
            bool isStick = kind == WaxKind.GlueGun;
            bool hasGlitter = kind == WaxKind.GlitterTenacious;
            var pixels = new Color[WaxIconResolution * WaxIconResolution];

            for (int y = 0; y < WaxIconResolution; y++)
            for (int x = 0; x < WaxIconResolution; x++)
            {
                float nx = ((x + 0.5f) / WaxIconResolution) * 2f - 1f;
                float ny = ((y + 0.5f) / WaxIconResolution) * 2f - 1f;
                float sdf;
                if (isStick)
                {
                    // Diagonal cylindrical glue stick silhouette.
                    float rx = (nx + ny) * 0.7071f;
                    float ry = (-nx + ny) * 0.7071f;
                    sdf = Mathf.Max(Mathf.Abs(rx) - 0.62f, Mathf.Abs(ry) - 0.24f);
                }
                else
                {
                    // Hexagonal sealing-wax bead silhouette.
                    float ax = Mathf.Abs(nx);
                    float ay = Mathf.Abs(ny);
                    sdf = Mathf.Max(ay * 0.866025f + ax * 0.5f, ax) - 0.68f;
                }
                float aa = 2.5f / WaxIconResolution;
                int idx = y * WaxIconResolution + x;
                if (sdf > aa)
                {
                    pixels[idx] = Color.clear;
                    continue;
                }

                float shade = 1f + Mathf.Clamp(-nx * 0.14f + ny * 0.16f, -0.15f, 0.18f);
                Color col = new(
                    Mathf.Clamp01(baseLinear.r * shade),
                    Mathf.Clamp01(baseLinear.g * shade),
                    Mathf.Clamp01(baseLinear.b * shade),
                    1f);
                if (hasGlitter)
                {
                    int hash = (x * 73856093) ^ (y * 19349663);
                    if ((hash & 31) == 0)
                        col = Color.Lerp(col, Color.white, 0.85f);
                }
                Color srgb = col.gamma;
                srgb.a = baseAlpha * Mathf.Clamp01((aa - sdf) / (2f * aa));
                pixels[idx] = srgb;
            }

            texture.SetPixels(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            waxKindIconCache[key] = texture;
            return texture;
        }

        private Texture2D GetOrCreateThinSheetIcon(int paletteIndex)
        {
            int key = WaxParticleColor.ClampPaletteIndex(paletteIndex);
            if (thinSheetIconCache.TryGetValue(key, out Texture2D existing) && existing != null)
                return existing;

            var texture = new Texture2D(SheetIconResolution, SheetIconResolution,
                TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            Color baseColor = WaxParticleColor.PaletteColor(key);
            var pixels = new Color[SheetIconResolution * SheetIconResolution];
            for (int y = 0; y < SheetIconResolution; y++)
            for (int x = 0; x < SheetIconResolution; x++)
            {
                float nx = (x + 0.5f) * 2f / SheetIconResolution - 1f;
                float ny = (y + 0.5f) * 2f / SheetIconResolution - 1f;
                float distance = Mathf.Sqrt(nx * nx + ny * ny);
                Color color = baseColor.gamma;
                color.a = Mathf.Clamp01((0.79f - distance) * SheetIconResolution / 2f);
                pixels[y * SheetIconResolution + x] = color;
            }
            texture.SetPixels(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            thinSheetIconCache[key] = texture;
            return texture;
        }

        private static string WaxKindShortLabel(WaxKind kind) => kind switch
        {
            WaxKind.Runny => "サラサラ",
            WaxKind.Tenacious => "粘り強い",
            WaxKind.GlitterTenacious => "ラメ粘り",
            WaxKind.Sunflower => "ヒマワリ",
            WaxKind.GlueGun => "透明",
            _ => "蝋"
        };

        private static string ResolveColorChipName(Vector3Int units)
        {
            for (int i = 0; i < WaxParticleColor.PaletteCount; i++)
            {
                if (WaxParticleColor.PaletteUnits(i) == units)
                    return WaxParticleColor.PaletteName(i);
            }
            return "混合色";
        }

        private void DrawSolidRect(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, inventoryWhiteTexture);
            GUI.color = previous;
        }

        private void DrawSlotFrame(Rect rect, bool selected, bool activeBorder)
        {
            Color borderColor = selected
                ? new Color(1f, 0.82f, 0.25f, 1f)
                : activeBorder
                    ? new Color(0.45f, 0.78f, 1f, 0.95f)
                    : new Color(0.42f, 0.42f, 0.46f, 0.9f);
            Color fillColor = selected
                ? new Color(0.24f, 0.22f, 0.16f, 0.95f)
                : new Color(0.14f, 0.14f, 0.16f, 0.92f);
            float border = selected ? 3f : 1.5f;
            DrawSolidRect(rect, borderColor);
            DrawSolidRect(new Rect(rect.x + border, rect.y + border,
                rect.width - border * 2f, rect.height - border * 2f), fillColor);
        }

        private void DrawInventoryOverlay()
        {
            EnsureInventoryResources();
            PruneFilmIconCache();
            SyncSelectedInventoryFilm();
            if (selectedInventoryThinSheetPalette is int selectedPalette
                && thinSheetStock.CountOf(selectedPalette) == 0)
            {
                selectedInventoryThinSheetPalette = null;
                selectedInventoryThinSheetSlot = null;
            }

            const float width = InventoryWidth;
            const float height = InventoryHeight;
            float scale = Mathf.Min(1f, Mathf.Min(Screen.width / (width + 32f), Screen.height / (height + 32f)));
            Matrix4x4 previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f)) * previousMatrix;

            float screenW = Screen.width / scale;
            float screenH = Screen.height / scale;
            DrawSolidRect(new Rect(0f, 0f, screenW, screenH), new Color(0f, 0f, 0f, 0.55f));

            float x = (screenW - width) * 0.5f;
            float y = (screenH - height) * 0.5f;
            Rect windowRect = new(x, y, width, height);
            if (activeGuiPanelCount < activeGuiPanelRects.Length)
            {
                activeGuiPanelRects[activeGuiPanelCount++] = new Rect(x * scale, y * scale, width * scale, height * scale);
            }

            GUI.Box(windowRect, GUIContent.none);
            GUILayout.BeginArea(new Rect(x + 16f, y + 12f, width - 32f, height - 24f));

            if (furnaceListOpen) DrawFurnaceList();
            else if (listedHeads != null) DrawHeadList();
            else DrawInventoryContents();

            GUILayout.EndArea();
            GUI.matrix = previousMatrix;
        }

        private void DrawInventoryContents()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("インベントリ（Tab で開閉）", inventoryDetailTitleStyle);
            int held = CountHeldFinishedPieces();
            GUILayout.Label(finishedPieceCountText.Get(held, static count => $"完成品 {count}件"), statusStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("閉じる (Tab)", InventoryCloseButtonOptions))
                ToggleInventory();
            GUILayout.EndHorizontal();

            DrawLotControls();
            inventoryScroll = GUILayout.BeginScrollView(inventoryScroll, InventoryScrollOptions);
            const float contentWidth = InventoryContentWidth;
            DrawLotRows();
            GUILayout.Space(6f);
            GUILayout.Label(inventorySheetHeaderText.Get(spoonFilmStock.Count,
                static count => $"注ぎのシート（{count}/{WaxSpoonFilmStock.Capacity}枚・1枚＝1スロット）"), statusStyle);
            DrawSheetInventoryGrid(contentWidth);

            GUILayout.Space(8f);
            GUILayout.Label(inventoryThinSheetHeaderText.Get(thinSheetStock.Count,
                static count => $"旧ペラペラ（{count}/{WaxThinSheetStock.Capacity}枚・1枚＝1スロット）"), statusStyle);
            DrawThinSheetInventoryGrid(contentWidth);

            GUILayout.Space(8f);
            GUILayout.Label(inventoryWaxHeaderText.Get(thinSheetStock.MixedGrams, static mixed => mixed > 0m
                ? $"所持蝋（種類ごとにスタック・暫定初期所持数／混合ストック {mixed:F2}g）"
                : "所持蝋（種類ごとにスタック・暫定初期所持数）"), statusStyle);
            DrawWaxInventoryGrid(contentWidth);

            GUILayout.Space(8f);
            DrawInventoryDetailPanel(contentWidth);

            GUILayout.EndScrollView();
        }

        private int CountHeldFinishedPieces()
        {
            int count = 0;
            var pieces = productState.FinishedPieces;
            for (int i = 0; i < pieces.Count; i++)
                if (pieces[i].Location == WaxPieceLocation.Hand) count++;
            return count;
        }

        private void DrawLotControls()
        {
            GUILayout.BeginHorizontal();
            DrawLotSortButton("色相", "● 色相", WaxInventorySort.Hue);
            DrawLotSortButton("量", "● 量", WaxInventorySort.Amount);
            DrawLotSortButton("最近", "● 最近", WaxInventorySort.Recent);
            GUILayout.FlexibleSpace();
            GUILayout.Label("色コード", statusStyle, InventoryChipLabelOptions);
            lotSearch.HexInput = GUILayout.TextField(lotSearch.HexInput, LotHexInputOptions);
            if (GUILayout.Button("近い色", LotSearchButtonOptions))
            {
                if (lotSearch.TryApplyHex(lotSearch.HexInput))
                    inventoryScroll = Vector2.zero;
            }
            if (GUILayout.Button(lotSearch.PickerOpen ? "● 色相環" : "色相環", LotHuePickerButtonOptions))
            {
                if (lotSearch.PickerOpen) lotSearch.CancelPicker();
                else lotSearch.OpenPicker();
            }
            if (GUILayout.Button("解除", LotClearButtonOptions))
            {
                lotSearch.ClearSearch();
                inventoryScroll = Vector2.zero;
            }
            GUILayout.EndHorizontal();

            if (lotSearch.PickerOpen)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                hueRingPicker.Draw(lotSearch.PickerState, labelStyle: GUI.skin.label);
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("この色で検索", LotApplyPickerButtonOptions))
                {
                    lotSearch.ApplyPickerColour();
                    inventoryScroll = Vector2.zero;
                }
                if (GUILayout.Button("キャンセル", LotCancelPickerButtonOptions))
                {
                    lotSearch.CancelPicker();
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }
        }

        private void DrawLotSortButton(string label, string selectedLabel, WaxInventorySort mode)
        {
            bool selected = !lotSearch.SearchColour.HasValue && lotSearch.SortMode == mode;
            if (!GUILayout.Button(selected ? selectedLabel : label, LotSortButtonOptions)) return;
            lotSearch.SetSort(mode);
            inventoryScroll = Vector2.zero;
        }

        private bool IsLotRowsCacheCurrent(IReadOnlyList<WaxLot> lots)
        {
            if (!cachedLotRowsValid
                || !ReferenceEquals(cachedLotRowsState, productState)
                || cachedLotRowsSort != lotSearch.SortMode
                || cachedLotRowsSearchColour != lotSearch.SearchColour
                || cachedLotSources.Count != lots.Count)
                return false;

            for (int i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                var cached = cachedLotSources[i];
                if (!ReferenceEquals(cached.lot, lot)
                    || cached.lotId != lot.LotId
                    || cached.shapeId != lot.ShapeId
                    || cached.grams != lot.AmountGrams
                    || cached.colour != lot.ColourTotals
                    || cached.lastUsedSeq != lot.LastUsedSeq)
                    return false;
            }
            return true;
        }

        private void DrawLotRows()
        {
            // 同じレイアウトを使うイベント間では、行の順序と件数を固定する。
            if (Event.current.type == EventType.Layout)
            {
                var lots = productState.Lots;
                if (!IsLotRowsCacheCurrent(lots))
                {
                    lotSearch.QueryInto(lots, orderedLots);

                    lotRows.Clear();
                    if (lotRows.Capacity < orderedLots.Count) lotRows.Capacity = orderedLots.Count;
                    for (int i = 0; i < orderedLots.Count; i++)
                    {
                        var lot = orderedLots[i];
                        lotRows.Add((GetLotChip(lot.MeanColor), $"#{lot.LotId}  {lot.ShapeId}  {lot.AmountGrams:0.####}g"));
                    }

                    cachedLotSources.Clear();
                    if (cachedLotSources.Capacity < lots.Count) cachedLotSources.Capacity = lots.Count;
                    for (int i = 0; i < lots.Count; i++)
                    {
                        var lot = lots[i];
                        cachedLotSources.Add((lot, lot.LotId, lot.ShapeId, lot.AmountGrams, lot.ColourTotals, lot.LastUsedSeq));
                    }
                    cachedLotRowsState = productState;
                    cachedLotRowsSort = lotSearch.SortMode;
                    cachedLotRowsSearchColour = lotSearch.SearchColour;
                    cachedLotRowsValid = true;
                }
            }

            string heading = (lotSearch.SearchColour.HasValue, lotSearch.HexInvalid) switch
            {
                (true, true) => "在庫ロット（近い色順）　色コードは #RRGGBB または RRGGBB で入力してください。",
                (true, false) => "在庫ロット（近い色順）",
                (false, true) => "在庫ロット　色コードは #RRGGBB または RRGGBB で入力してください。",
                (false, false) => "在庫ロット",
            };
            if (lotSearch.SearchColour is Color searchTarget)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(GetLotChip(searchTarget), InventoryChipOptions);
                GUILayout.Label(heading, statusStyle);
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Label(heading, statusStyle);
            }
            foreach (var (chip, label) in lotRows)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(chip, InventoryChipOptions);
                GUILayout.Label(label, statusStyle);
                GUILayout.EndHorizontal();
            }
        }

        private Texture2D GetLotChip(Color mean)
        {
            Color32 srgb = mean.gamma;
            uint key = (uint)(srgb.r | (srgb.g << 8) | (srgb.b << 16) | (srgb.a << 24));
            if (lotChipCache.TryGetValue(key, out var chip)) return chip;

            chip = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            chip.SetPixel(0, 0, srgb);
            chip.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            lotChipCache.Add(key, chip);
            return chip;
        }

        private void DrawSheetInventoryGrid(float contentWidth)
        {
            const int columns = 5;
            const int rows = 2;
            const float gap = 8f;
            const float slotSize = 84f;
            float gridWidth = columns * slotSize + (columns - 1) * gap;
            float gridHeight = rows * slotSize + (rows - 1) * gap;
            Rect areaRect = GUILayoutUtility.GetRect(contentWidth, gridHeight);
            float startX = areaRect.x + Mathf.Max(0f, (contentWidth - gridWidth) * 0.5f);

            IReadOnlyList<WaxSpoonFilm> sheets = spoonFilmStock.Sheets;
            WaxSpoonFilm targetFilm = ActiveTargetSpoonFilm;

            for (int slot = 0; slot < WaxSpoonFilmStock.Capacity; slot++)
            {
                int col = slot % columns;
                int row = slot / columns;
                Rect slotRect = new(
                    startX + col * (slotSize + gap),
                    areaRect.y + row * (slotSize + gap),
                    slotSize,
                    slotSize);

                WaxSpoonFilm film = slot < sheets.Count ? sheets[slot] : null;
                bool isSelected = film != null && ReferenceEquals(film, targetFilm)
                    && !selectedInventoryWaxKind.HasValue && !selectedInventoryThinSheetPalette.HasValue;
                bool isPlacementTarget = film != null && ReferenceEquals(film, targetFilm);
                DrawSlotFrame(slotRect, isSelected, isPlacementTarget);

                if (film != null)
                {
                    Texture2D icon = GetOrCreateFilmIcon(film);
                    if (icon != null)
                    {
                        Rect iconRect = new(slotRect.x + 10f, slotRect.y + 10f, slotSize - 20f, slotSize - 20f);
                        GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit, alphaBlend: true);
                    }
                    GUI.Label(new Rect(slotRect.x + 5f, slotRect.y + 3f, 24f, 18f),
                        WaxSheetSizes.Label(film.Size), inventoryBadgeStyle);
                    if (isPlacementTarget)
                    {
                        GUI.Label(new Rect(slotRect.x + 4f, slotRect.y + slotSize - 20f, slotSize - 8f, 18f),
                            "対象", inventoryCountStyle);
                    }
                    if (GUI.Button(slotRect, GUIContent.none, GUIStyle.none))
                    {
                        selectedInventoryFilm = film;
                        selectedInventoryWaxKind = null;
                        selectedInventoryThinSheetPalette = null;
                        selectedInventoryThinSheetSlot = null;
                    }
                }
            }
        }

        private void DrawThinSheetInventoryGrid(float contentWidth)
        {
            const int columns = 5;
            const int rows = 2;
            const float gap = 8f;
            const float slotSize = 84f;
            float gridWidth = columns * slotSize + (columns - 1) * gap;
            float gridHeight = rows * slotSize + (rows - 1) * gap;
            Rect areaRect = GUILayoutUtility.GetRect(contentWidth, gridHeight);
            float startX = areaRect.x + Mathf.Max(0f, (contentWidth - gridWidth) * 0.5f);
            int slot = 0;
            for (int palette = 0; palette < WaxParticleColor.PaletteCount; palette++)
            for (int copy = 0; copy < thinSheetStock.CountOf(palette); copy++)
            {
                int column = slot % columns;
                int row = slot / columns;
                Rect slotRect = new(startX + column * (slotSize + gap),
                    areaRect.y + row * (slotSize + gap), slotSize, slotSize);
                bool selected = selectedInventoryThinSheetSlot == slot
                    && selectedInventoryThinSheetPalette == palette && !selectedInventoryWaxKind.HasValue;
                DrawSlotFrame(slotRect, selected, false);
                GUI.DrawTexture(new Rect(slotRect.x + 10f, slotRect.y + 10f, slotSize - 20f, slotSize - 20f),
                    GetOrCreateThinSheetIcon(palette), ScaleMode.ScaleToFit, alphaBlend: true);
                GUI.Label(new Rect(slotRect.x + 4f, slotRect.y + slotSize - 20f, slotSize - 8f, 18f),
                    "旧", inventoryCountStyle);
                if (GUI.Button(slotRect, GUIContent.none, GUIStyle.none))
                {
                    thinSheetColorIndex = palette;
                    selectedInventoryThinSheetPalette = palette;
                    selectedInventoryThinSheetSlot = slot;
                    selectedInventoryWaxKind = null;
                }
                slot++;
            }
            for (; slot < WaxThinSheetStock.Capacity; slot++)
            {
                int column = slot % columns;
                int row = slot / columns;
                Rect slotRect = new(startX + column * (slotSize + gap),
                    areaRect.y + row * (slotSize + gap), slotSize, slotSize);
                DrawSlotFrame(slotRect, false, false);
            }
        }

        private void DrawWaxInventoryGrid(float contentWidth)
        {
            WaxKind[] kinds = WaxKindStock.AllKinds;
            const float gap = 8f;
            float slotWidth = Mathf.Floor((contentWidth - gap * (kinds.Length - 1)) / kinds.Length);
            const float slotHeight = 76f;
            Rect areaRect = GUILayoutUtility.GetRect(contentWidth, slotHeight);

            for (int i = 0; i < kinds.Length; i++)
            {
                WaxKind kind = kinds[i];
                Rect slotRect = new(areaRect.x + i * (slotWidth + gap), areaRect.y, slotWidth, slotHeight);
                bool isSelected = selectedInventoryWaxKind.HasValue && selectedInventoryWaxKind.Value == kind;
                bool isActiveKind = fluid.Kind == kind;
                DrawSlotFrame(slotRect, isSelected, isActiveKind);

                Texture2D icon = GetOrCreateWaxKindIcon(kind);
                if (icon != null)
                {
                    float iconSize = 40f;
                    Rect iconRect = new(slotRect.x + (slotWidth - iconSize) * 0.5f, slotRect.y + 16f, iconSize, iconSize);
                    GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit, alphaBlend: true);
                }

                GUI.Label(new Rect(slotRect.x + 3f, slotRect.y + 2f, slotWidth - 6f, 18f),
                    WaxKindShortLabel(kind), inventorySlotLabelStyle);
                inventoryWaxCountText[i] ??= new();
                GUI.Label(new Rect(slotRect.x + 4f, slotRect.y + slotHeight - 22f, slotWidth - 8f, 20f),
                    inventoryWaxCountText[i].Get(waxKindStock.BeadEquivalents(kind), static beads => beads.ToString("0.###")),
                    inventoryCountStyle);

                if (GUI.Button(slotRect, GUIContent.none, GUIStyle.none))
                {
                    selectedInventoryWaxKind = kind;
                }
            }
        }

        private void DrawInventoryDetailPanel(float contentWidth)
        {
            // Keep the detail in the scroll layout so its position follows the grids on every event.
            // GetLastRect is not allowed right after BeginVertical, so the background uses the
            // group rect captured after EndVertical on the previous event (correct by Repaint).
            if (Event.current.type == EventType.Repaint && inventoryDetailPanelRect.width > 0f)
            {
                DrawSolidRect(inventoryDetailPanelRect, new Color(0.11f, 0.11f, 0.13f, 0.95f));
            }
            GUILayout.BeginVertical(inventoryDetailPanelStyle, InventoryDetailPanelOptions);

            if (selectedInventoryWaxKind is WaxKind kind)
            {
                DrawSelectedWaxDetail(kind);
            }
            else if (selectedInventoryThinSheetPalette is int palette
                && thinSheetStock.CountOf(palette) > 0)
            {
                DrawSelectedThinSheetDetail(palette);
            }
            else if (ActiveTargetSpoonFilm is WaxSpoonFilm film)
            {
                DrawSelectedFilmDetail(film);
            }
            else
            {
                GUILayout.Label("シート在庫が空です", inventoryDetailTitleStyle);
                GUILayout.Label(InventoryEmptyGuideText, wrappedLabelStyle);
                GUILayout.Label(InventoryEmptySizeBandsText, wrappedLabelStyle);
            }

            GUILayout.EndVertical();
            inventoryDetailPanelRect = GUILayoutUtility.GetLastRect();
        }

        private void DrawSelectedThinSheetDetail(int palette)
        {
            GUILayout.BeginHorizontal();
            Texture2D icon = GetOrCreateThinSheetIcon(palette);
            Rect previewRect = GUILayoutUtility.GetRect(88f, 88f, InventoryPreviewOptions);
            DrawSolidRect(previewRect, new Color(0.16f, 0.16f, 0.19f, 1f));
            GUI.DrawTexture(new Rect(previewRect.x + 4f, previewRect.y + 4f, 80f, 80f),
                icon, ScaleMode.ScaleToFit, alphaBlend: true);
            GUILayout.Space(12f);
            GUILayout.BeginVertical();
            GUILayout.Label("選択中の旧ペラペラ（下地の配置対象）", inventoryDetailTitleStyle);
            GUILayout.Label(inventoryThinSheetDetailText.Get((palette, (int)sheetSize), static v =>
                $"色：{WaxParticleColor.PaletteName(v.palette)} 100%／配置サイズ：{WaxSheetSizes.Label((WaxSheetSize)v.size)}（{WaxSheetSizes.DiameterMm((WaxSheetSize)v.size):F0}mm）"));
            bool previousEnabled = GUI.enabled;
            GUI.enabled = CanPlaceThinSheet;
            if (GUILayout.Button("下地に載せる（エンボス用）", InventoryPlaceThinSheetButtonOptions))
            {
                PlaceThinSheet();
                selectedInventoryThinSheetPalette = null;
                selectedInventoryThinSheetSlot = null;
                ToggleInventory();
            }
            GUI.enabled = previousEnabled;
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        private void DrawSelectedFilmDetail(WaxSpoonFilm film)
        {
            GUILayout.BeginHorizontal();
            Texture2D icon = GetOrCreateFilmIcon(film);
            Rect previewRect = GUILayoutUtility.GetRect(88f, 88f, InventoryPreviewOptions);
            DrawSolidRect(previewRect, new Color(0.16f, 0.16f, 0.19f, 1f));
            if (icon != null)
            {
                GUI.DrawTexture(new Rect(previewRect.x + 4f, previewRect.y + 4f, 80f, 80f),
                    icon, ScaleMode.ScaleToFit, alphaBlend: true);
            }

            GUILayout.Space(12f);
            GUILayout.BeginVertical();
            GUILayout.Label("選択中のシート（配置対象）", inventoryDetailTitleStyle);
            GUILayout.Label(inventoryFilmDetailText.Get(((int)film.Size, film.ResidueParticleCount), static v =>
                $"サイズ：{WaxSheetSizes.Label((WaxSheetSize)v.size)}（{WaxSheetSizes.DiameterMm((WaxSheetSize)v.size):F0}mm）／生成時残量：{v.residue:N0} 粒子"));

            // Color chips + fraction percentages sorted by share descending.
            var (sorted, labels) = GetOrCreateFilmColorDisplay(film);

            GUILayout.BeginHorizontal();
            for (int i = 0; i < sorted.Length; i++)
            {
                WaxSpoonFilmColor part = sorted[i];
                Rect chipRect = GUILayoutUtility.GetRect(14f, 14f, InventoryChipOptions);
                chipRect.y += 3f;
                DrawSolidRect(new Rect(chipRect.x - 1f, chipRect.y - 1f, chipRect.width + 2f, chipRect.height + 2f),
                    new Color(0.8f, 0.8f, 0.8f, 0.9f));
                Color chipSrgb = WaxParticleColor.ToColor(part.Units).gamma;
                chipSrgb.a = 1f;
                DrawSolidRect(chipRect, chipSrgb);
                GUILayout.Label(labels[i], InventoryChipLabelOptions);
                if (i < sorted.Length - 1) GUILayout.Space(8f);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            bool previousEnabled = GUI.enabled;
            GUI.enabled = CanPlacePoolFilm;
            if (GUILayout.Button("池に載せる（全面）", InventoryActionButtonHeightOptions))
            {
                PlacePoolFilm();
                ToggleInventory();
            }
            GUI.enabled = CanPlaceSpoonFilmSheet;
            if (GUILayout.Button("下地に載せる（エンボス用）", InventoryActionButtonHeightOptions))
            {
                PlaceSpoonFilmSheet();
                ToggleInventory();
            }
            GUI.enabled = previousEnabled;
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        private void DrawSelectedWaxDetail(WaxKind kind)
        {
            GUILayout.BeginHorizontal();
            Texture2D icon = GetOrCreateWaxKindIcon(kind);
            Rect previewRect = GUILayoutUtility.GetRect(88f, 88f, InventoryPreviewOptions);
            DrawSolidRect(previewRect, new Color(0.16f, 0.16f, 0.19f, 1f));
            if (icon != null)
            {
                GUI.DrawTexture(new Rect(previewRect.x + 8f, previewRect.y + 8f, 72f, 72f),
                    icon, ScaleMode.ScaleToFit, alphaBlend: true);
            }

            GUILayout.Space(12f);
            GUILayout.BeginVertical();
            GUILayout.Label(inventoryWaxDetailTitleText.Get(((int)kind, waxKindStock.BeadEquivalents(kind)), static v =>
                $"{WaxKindLabel((WaxKind)v.kind)}（所持 {v.beads:0.###} 粒）"), inventoryDetailTitleStyle);
            GUILayout.Label(inventoryWaxDetailThermalText.Get((int)kind, static k =>
            {
                var waxKind = (WaxKind)k;
                return $"融点 {WaxThermalModel.MeltingTemperature(waxKind):F0}℃／固化 {WaxThermalModel.SolidificationTemperature(waxKind):F0}℃以下／再流動 {WaxThermalModel.RemeltingTemperature(waxKind):F0}℃以上";
            }));
            GUILayout.Space(6f);
            if (fluid.Kind == kind)
            {
                GUILayout.Label("現在この種類の蝋を選択しています。");
            }
            else
            {
                bool previousEnabled = GUI.enabled;
                GUI.enabled = previousEnabled && CanSelectWaxKind;
                if (GUILayout.Button("この種類の蝋を使う", InventoryUseWaxButtonOptions))
                    SelectWaxKind(kind);
                GUI.enabled = previousEnabled;
                if (!CanSelectWaxKind) GUILayout.Label("仕込み中は種類を変更できません。");
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }
    }
}
