using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private string selectedMouldId = WaxShopCatalog.ShapeId;
        internal string SelectedMouldId => selectedMouldId;
        private readonly PanelText<(string shape, decimal grams, string status)> mouldStatusText = new();
        private (decimal grams, WaxColorTotals colours, Dictionary<WaxKind, decimal> kinds,
            WaxGlitterKind glitterKind, long glitterUnits)? loadedMouldSessionBase;
        private int lastSyncedMouldParticleCount = -1;
        private float nextMouldSyncTime;

        private void UpdateMouldPlate()
        {
            string sessionShape = productState?.CastSession?.ShapeId;
            workbenchStage?.MouldPlate.Select(sessionShape ?? (meltingMode ? selectedMouldId : null));
        }

        private void UpdateMouldDisplay()
        {
            workbenchStage?.UpdateMouldCavity(productState?.CastSession?.ShapeId);
            UpdateMouldPlate();
        }

        private void SelectMould(string shapeId)
        {
            selectedMouldId = WaxShopCatalog.NormalizeShapeId(shapeId);
            UpdateMouldPlate();
        }

        private bool CanStartMouldCast => meltingMode && fluid.SpoonActive
            && productState != null && productState.CastSession == null && !beadMelting.Heating;

        private bool CanBeginMouldCast => meltingMode && fluid.SpoonActive
            && productState != null && productState.CastSession == null;

        private bool TryBeginMouldCast(string shapeId)
        {
            if (!CanBeginMouldCast) return false;
            bool started = CommitWorkshopTransaction(id =>
                WaxMouldCasting.BeginPourCast(productState, productTransactions, id, shapeId));
            if (!started) return false;
            loadedMouldSessionBase = null;
            lastSyncedMouldParticleCount = 0;
            nextMouldSyncTime = 0f;
            fluid.SetMouldCavity(shapeId);
            UpdateMouldDisplay();
            return true;
        }

        private bool TryStartMouldCast(string shapeId)
        {
            if (!CanStartMouldCast) return false;
            int placed = 0;
            bool started = fluid.TryPourToMould(shapeId, (grams, composition) =>
            {
                bool committed = CommitWorkshopTransaction(id =>
                    WaxMouldCasting.StartCast(productState, productTransactions, id, shapeId, grams,
                        composition.ColourTotals, composition.KindRatios, composition.GlitterKind, composition.GlitterUnits));
                if (committed) placed = fluid.MouldParticleCount;
                return committed;
            });
            if (!started) return false;
            loadedMouldSessionBase = null;
            lastSyncedMouldParticleCount = placed > 0 ? placed : fluid.MouldParticleCount;
            nextMouldSyncTime = Time.unscaledTime + 0.5f;
            UpdateMouldDisplay();
            return true;
        }

        private void SyncMouldCavityFromState()
        {
            var session = productState?.CastSession;
            lastSyncedMouldParticleCount = 0;
            nextMouldSyncTime = 0f;
            if (session == null)
            {
                loadedMouldSessionBase = null;
                fluid?.SetMouldCavity(null);
                UpdateMouldDisplay();
                return;
            }
            if (session.AmountGrams > 0m)
            {
                var kinds = session.KindRatios != null
                    ? new Dictionary<WaxKind, decimal>(session.KindRatios)
                    : new Dictionary<WaxKind, decimal>();
                loadedMouldSessionBase = (session.AmountGrams, session.ColourTotals, kinds,
                    session.GlitterKind, session.GlitterUnits);
            }
            else
            {
                loadedMouldSessionBase = null;
            }
            fluid?.SetMouldCavity(session.ShapeId);
            UpdateMouldDisplay();
        }

        private void UpdateMouldCastSync()
        {
            if (productState?.CastSession == null || fluid?.ActiveMouldCavity == null) return;
            if (fluid.MouldParticleCount == 0 || fluid.MouldParticleCount == lastSyncedMouldParticleCount) return;
            if (Time.unscaledTime < nextMouldSyncTime) return;
            nextMouldSyncTime = Time.unscaledTime + 0.5f;
            SyncMouldCastSession();
        }

        private bool SyncMouldCastSession()
        {
            var session = productState?.CastSession;
            if (session == null || fluid?.ActiveMouldCavity == null) return false;
            if (!fluid.TryCaptureMouldComposition(out int count, out decimal grams, out WaxFinishedPiece composition))
                return false;
            if (count == 0)
            {
                lastSyncedMouldParticleCount = 0;
                return false;
            }
            if (!loadedMouldSessionBase.HasValue && count == lastSyncedMouldParticleCount && session.AmountGrams > 0m)
                return true;

            decimal totalGrams = grams;
            WaxColorTotals totalColours = composition.ColourTotals;
            Dictionary<WaxKind, decimal> totalKinds = composition.KindRatios != null
                ? new Dictionary<WaxKind, decimal>(composition.KindRatios)
                : new Dictionary<WaxKind, decimal>();
            WaxGlitterKind glitterKind = composition.GlitterKind;
            long glitterUnits = composition.GlitterUnits;

            if (loadedMouldSessionBase is { } saved && saved.grams > 0m)
            {
                totalGrams = saved.grams + grams;
                totalColours = saved.colours + composition.ColourTotals;
                var merged = new Dictionary<WaxKind, decimal>();
                foreach (var pair in saved.kinds)
                {
                    merged.TryGetValue(pair.Key, out decimal cur);
                    merged[pair.Key] = cur + pair.Value * saved.grams;
                }
                foreach (var pair in totalKinds)
                {
                    merged.TryGetValue(pair.Key, out decimal cur);
                    merged[pair.Key] = cur + pair.Value * grams;
                }
                totalKinds = new Dictionary<WaxKind, decimal>();
                if (totalGrams > 0m)
                {
                    foreach (var pair in merged)
                        totalKinds[pair.Key] = pair.Value / totalGrams;
                }
                glitterUnits = saved.glitterUnits + composition.GlitterUnits;
                if (glitterUnits <= 0) glitterKind = WaxGlitterKind.None;
                else if (saved.glitterUnits > 0 && composition.GlitterUnits > 0 && saved.glitterKind != composition.GlitterKind)
                    glitterKind = saved.glitterUnits >= composition.GlitterUnits ? saved.glitterKind : composition.GlitterKind;
                else
                    glitterKind = composition.GlitterUnits > 0 ? composition.GlitterKind : saved.glitterKind;
            }

            bool savedCommit = CommitWorkshopTransaction(id =>
                WaxMouldCasting.UpdateCastSession(productState, productTransactions, id, totalGrams,
                    totalColours, totalKinds, glitterKind, glitterUnits));
            if (savedCommit) lastSyncedMouldParticleCount = count;
            return savedCommit;
        }

        private bool TryRemoveFromMould()
        {
            var session = productState?.CastSession;
            if (session == null) return false;
            if (fluid.MouldParticleCount > 0 || fluid.ActiveMouldCavity != null)
            {
                fluid.ReadThermalSummary();
                if (fluid.MouldParticleCount > 0)
                {
                    if (!fluid.MouldSolid) return false;
                    if (!SyncMouldCastSession()) return false;
                }
                else if (session.AmountGrams <= 0m)
                {
                    return false;
                }
            }
            else if (session.AmountGrams <= 0m)
            {
                return false;
            }
            return FinishMouldCast(cancel: false);
        }

        private bool CancelMouldCastIfActive()
        {
            if (productState?.CastSession == null) return true;
            if (fluid?.ActiveMouldCavity != null)
            {
                fluid.ReadThermalSummary();
                if (fluid.MouldParticleCount > 0) SyncMouldCastSession();
            }
            return FinishMouldCast(cancel: true);
        }

        private bool FinishMouldCast(bool cancel)
        {
            bool saved = CommitWorkshopTransaction(id => cancel
                ? WaxMouldCasting.CancelCast(productState, productTransactions, id)
                : WaxMouldCasting.CompleteCast(productState, productTransactions, id));
            if (saved)
            {
                loadedMouldSessionBase = null;
                lastSyncedMouldParticleCount = -1;
                fluid.RemoveMouldParticles(clearCavity: true);
                UpdateMouldDisplay();
            }
            return saved;
        }

        private bool CommitWorkshopTransaction(Func<long, bool> commit)
        {
            long id = productState.NextTransactionId++;
            bool committed = false;
            try
            {
                committed = commit(id);
                if (committed && finishTransactionId == id) finishTransactionId = productState.NextTransactionId;
                return committed;
            }
            finally
            {
                if (!committed) productState.NextTransactionId = id;
            }
        }

        private static readonly Dictionary<string, string> MouldSelectedLabels = new();

        private static string MouldName(string id) => id switch
        {
            null or "" or WaxShopCatalog.ShapeId => "八角形",
            "heart" => "ハート",
            "star" => "星",
            "sphere" => "球体",
            "sunflower" => "ひまわり",
            "duck" => "アヒル",
            "paw" => "肉球",
            _ => id
        };

        private static string MouldSelectedName(string id)
        {
            string key = id ?? "";
            if (!MouldSelectedLabels.TryGetValue(key, out string label))
            {
                label = $"【{MouldName(id)}】";
                MouldSelectedLabels.Add(key, label);
            }
            return label;
        }

        private void DrawMouldControls()
        {
            bool enabled = GUI.enabled;
            var session = productState.CastSession;
            DrawLabel("モールド", statusStyle);
            if (session == null)
            {
                GUILayout.BeginHorizontal();
                foreach (var mould in WaxShopCatalog.AllMoulds)
                {
                    if (!mould.IsDefaultOwned && !productState.OwnedMouldIds.Contains(mould.MouldId)) continue;
                    string buttonLabel = selectedMouldId == mould.MouldId
                        ? MouldSelectedName(mould.MouldId)
                        : MouldName(mould.MouldId);
                    if (DrawButton(buttonLabel))
                        SelectMould(mould.MouldId);
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                decimal displayGrams = fluid.MouldParticleCount > 0
                    ? (loadedMouldSessionBase?.grams ?? 0m) + fluid.MouldParticleCount * fluid.ParticleGrams
                    : session.AmountGrams;
                string status = fluid.MouldParticleCount == 0
                    ? (session.AmountGrams > 0m ? "粒子なし" : "注ぎ待ち")
                    : fluid.MouldSolid ? "固化済み" : "固化待ち";
                DrawLabel(mouldStatusText.Get((session.ShapeId, displayGrams, status),
                    static v => $"{MouldName(v.shape)} {v.grams:F2}g　{v.status}"));
            }

            GUILayout.BeginHorizontal();
            GUI.enabled = enabled && CanBeginMouldCast;
            if (DrawButton("型をセット")) TryBeginMouldCast(selectedMouldId);
            GUI.enabled = enabled && CanStartMouldCast && fluid.SpoonLiquidCount >= fluid.PortionsPerBead;
            if (DrawButton("型に流す")) TryStartMouldCast(selectedMouldId);
            bool canRemove = session != null && (fluid.MouldParticleCount > 0 ? fluid.MouldSolid : session.AmountGrams > 0m);
            GUI.enabled = enabled && canRemove;
            if (DrawButton(session != null && fluid.MouldParticleCount == 0 && session.AmountGrams > 0m
                ? "完了（粒子なしでロット化）" : "型から外す")) TryRemoveFromMould();
            GUI.enabled = enabled && session != null;
            if (DrawButton("鋳造をやめる")) CancelMouldCastIfActive();
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
        }
    }

    internal sealed partial class WaxFluidSimulation
    {
        internal WaxMouldCavity ActiveMouldCavity { get; private set; }
        internal int MouldParticleCount { get; private set; }
        internal int MouldSolidCount { get; private set; }
        internal int SpoonLiquidCount { get; private set; }
        internal bool MouldSolid => MouldParticleCount > 0 && MouldSolidCount == MouldParticleCount;

        internal void SetMouldCavity(string shapeId)
        {
            ActiveMouldCavity = string.IsNullOrEmpty(shapeId) ? null : WaxMouldCavity.Create(shapeId, activeMouldCenterXZ);
            MouldParticleCount = MouldSolidCount = 0;
            UploadMouldCavity();
            if (solver != null) ReadThermalSummary();
        }

        private void ClearMouldCavityState()
        {
            ActiveMouldCavity = null;
            MouldParticleCount = MouldSolidCount = 0;
            UploadMouldCavity();
        }

        private void UploadMouldCavity()
        {
            if (solver == null) return;
            var cavity = ActiveMouldCavity;
            if (cavity == null)
            {
                solver.SetInt(ShaderId.MouldActive, 0);
                solver.SetInt(ShaderId.MouldVertexCount, 0);
                return;
            }
            solver.SetInt(ShaderId.MouldActive, 1);
            solver.SetInt(ShaderId.MouldVertexCount, cavity.IsCircle ? 0 : cavity.Vertices.Length);
            solver.SetVector(ShaderId.MouldParams, cavity.ShaderParams);
            solver.SetVector(ShaderId.MouldInterior, cavity.ShaderInterior);
            solver.SetVectorArray(ShaderId.MouldOutline, cavity.PackedVertices);
        }

        internal bool TryCaptureMouldComposition(out int particleCount, out decimal grams, out WaxFinishedPiece composition)
        {
            particleCount = 0;
            grams = 0m;
            composition = null;
            var cavity = ActiveMouldCavity;
            if (solver == null || cavity == null || Count == 0) return false;

            var positions = new Vector4[Count];
            Positions.GetData(positions, 0, 0, Count);
            var colors = new WaxColorState[Count];
            ColorUnits.GetData(colors, 0, 0, Count);
            var glitter = CaptureGlitter();

            var kinds = new Dictionary<WaxKind, int>();
            var glitterList = glitter == null ? null : new List<Vector3Int>();
            WaxColorTotals totals = WaxColorTotals.Zero;
            for (int i = 0; i < Count; i++)
            {
                if (!cavity.ContainsParticle(positions[i])) continue;
                particleCount++;
                totals += colors[i].Units;
                var kind = (WaxKind)particleKinds[i];
                kinds.TryGetValue(kind, out int previous);
                kinds[kind] = previous + 1;
                glitterList?.Add(glitter[i]);
            }
            if (particleCount == 0) return true;

            composition = new WaxFinishedPiece { ColourTotals = totals };
            composition.RecordKinds(kinds);
            if (glitterList != null) composition.RecordGlitter(glitterList.ToArray());
            if (PortionsPerBead != WaxBeadMelting.ParticlesPerBead)
            {
                long Scale(long units) => (long)Math.Round((decimal)units * WaxBeadMelting.ParticlesPerBead / PortionsPerBead);
                composition.ColourTotals = new WaxColorTotals(Scale(totals.R), Scale(totals.G), Scale(totals.B));
            }
            grams = particleCount * WaxBeadMelting.GramsPerBead / PortionsPerBead;
            return true;
        }

        internal bool TryPourToMould(string shapeId, Func<decimal, WaxFinishedPiece, bool> startCast)
        {
            if (!spoonActive || Count < PortionsPerBead || ActiveMouldCavity != null) return false;
            var (positions, speeds, colors, glitter, thermal) = CaptureParticleBuffers();
            var liquid = new List<int>();
            for (int i = 0; i < Count; i++)
                if (positions[i].w < 0.5f && IsParticleLiquid(i, thermal[i])) liquid.Add(i);

            int beads = liquid.Count / PortionsPerBead;
            if (beads == 0) return false;
            int count = beads * PortionsPerBead;
            var kinds = new Dictionary<WaxKind, int>();
            var composition = new WaxFinishedPiece();
            var castGlitter = glitter == null ? null : new Vector3Int[count];
            for (int n = 0; n < count; n++)
            {
                int i = liquid[n];
                composition.ColourTotals += colors[i].Units;
                var kind = (WaxKind)particleKinds[i];
                kinds.TryGetValue(kind, out int previous);
                kinds[kind] = previous + 1;
                if (glitter != null) castGlitter[n] = glitter[i];
            }
            composition.RecordKinds(kinds);
            if (castGlitter != null) composition.RecordGlitter(castGlitter);
            // ロットの色合計は Standard の粒子数を基準とする。各成分の平均値を保つ。
            if (PortionsPerBead != WaxBeadMelting.ParticlesPerBead)
            {
                long Scale(long units) => (long)Math.Round((decimal)units * WaxBeadMelting.ParticlesPerBead / PortionsPerBead);
                var totals = composition.ColourTotals;
                composition.ColourTotals = new WaxColorTotals(Scale(totals.R), Scale(totals.G), Scale(totals.B));
            }

            if (!startCast(beads * WaxBeadMelting.GramsPerBead, composition)) return false;

            var cavity = WaxMouldCavity.Create(shapeId, activeMouldCenterXZ);
            var slots = cavity.BuildLatticeSlots(ParticleSpacing, CollisionRadius);
            int perLayer = slots.Length;
            float maxY = activeDomainMax.y - CollisionRadius;
            for (int n = 0; n < count; n++)
            {
                int i = liquid[n];
                Vector2 local = slots[n % perLayer];
                float x = cavity.CenterXZ.x + local.x;
                float z = cavity.CenterXZ.y + local.y;
                float y = Mathf.Min(maxY, CollisionRadius + (n / perLayer) * ParticleSpacing);
                positions[i] = new Vector4(x, y, z, 1f);
                speeds[i] = Vector4.zero;
                thermal[i].y = 1f;
            }
            Positions.SetData(positions);
            velocities.SetData(speeds);
            ThermalState.SetData(thermal);
            ActiveMouldCavity = cavity;
            UploadMouldCavity();
            ReadPouredCount();
            countReadback[0] += count;
            RefreshMouldState();
            return true;
        }

        internal void RemoveMouldParticles(bool clearCavity = true)
        {
            if (solver == null || ActiveMouldCavity == null)
            {
                if (clearCavity) ClearMouldCavityState();
                return;
            }
            var cavity = ActiveMouldCavity;
            var (positions, speeds, colors, glitter, thermal) = CaptureParticleBuffers();
            var oldToNew = new int[Count];
            var remove = new bool[Count];
            int removedCount = 0;
            for (int i = 0; i < Count; i++)
            {
                if (cavity.ContainsParticle(positions[i]))
                {
                    remove[i] = true;
                    removedCount++;
                }
            }
            if (removedCount == 0)
            {
                if (clearCavity)
                {
                    ClearMouldCavityState();
                    RefreshMouldState();
                }
                return;
            }

            var kinds = new uint[Count - removedCount];
            int remaining = 0;
            int firstLoose = int.MaxValue;
            for (int i = 0; i < Count; i++)
            {
                if (remove[i])
                {
                    oldToNew[i] = -1;
                    continue;
                }
                if (i >= LooseBeadStart && firstLoose == int.MaxValue) firstLoose = remaining;
                oldToNew[i] = remaining;
                positions[remaining] = positions[i];
                speeds[remaining] = speeds[i];
                colors[remaining] = colors[i];
                thermal[remaining] = thermal[i];
                kinds[remaining] = particleKinds[i];
                if (glitter != null) glitter[remaining] = glitter[i];
                remaining++;
            }
            LooseBeadStart = firstLoose;
            solver.SetInt("_LooseBeadStart", LooseBeadStart);

            ReadBubbles();
            for (int i = 0; i < BubbleSamples.Length; i++)
            {
                ref var bubble = ref BubbleSamples[i];
                if (bubble.Phase == 0 || bubble.Host < 0 || bubble.Host >= oldToNew.Length) continue;
                int host = oldToNew[bubble.Host];
                if (host < 0) bubble = default;
                else bubble.OffsetHost.w = host;
            }
            bubblesBuffer.SetData(BubbleSamples);
            SummarizeBubbles();

            ReadPouredCount();
            countReadback[0] = Mathf.Max(0, countReadback[0] - removedCount);
            countReadback[1] = Mathf.Clamp(countReadback[1], 0, countReadback[0]);
            countReadback[2] = Mathf.Clamp(countReadback[2], 0, countReadback[0]);
            if (clearCavity)
            {
                ClearMouldCavityState();
            }
            else
            {
                MouldParticleCount = MouldSolidCount = 0;
            }
            SetActiveCount(remaining);
            Array.Resize(ref colors, remaining);
            SetInitialColors(colors);
            if (glitter != null) Array.Resize(ref glitter, remaining);
            SetInitialGlitter(glitter);
            if (remaining > 0)
            {
                SetParticleKinds(0, remaining, kinds);
                Positions.SetData(positions, 0, 0, remaining);
                velocities.SetData(speeds, 0, 0, remaining);
                ThermalState.SetData(thermal, 0, 0, remaining);
            }
            RefreshMouldState();
        }

        private void RefreshMouldState()
        {
            stateVersion++;
            surfaceGridCurrent = surfaceAnisotropyCurrent = supportGridValid = gridAppendPending = false;
            pourCount.SetData(countReadback);
            ReadPouredCount();
            ReadThermalSummary();
        }
    }
}
