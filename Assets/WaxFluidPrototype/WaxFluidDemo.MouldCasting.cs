using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private string selectedMouldId = WaxShopCatalog.ShapeId;
        private readonly PanelText<(string shape, decimal grams, string status)> mouldStatusText = new();

        private bool CanStartMouldCast => meltingMode && fluid.SpoonActive
            && productState != null && productState.CastSession == null && !beadMelting.Heating;

        private bool TryStartMouldCast(string shapeId)
        {
            if (!CanStartMouldCast) return false;
            return fluid.TryPourToMould((grams, composition) => CommitWorkshopTransaction(id =>
                WaxMouldCasting.StartCast(productState, productTransactions, id, shapeId, grams,
                    composition.ColourTotals, composition.KindRatios, composition.GlitterKind, composition.GlitterUnits)));
        }

        private bool TryRemoveFromMould()
        {
            if (productState?.CastSession == null) return false;
            if (fluid.MouldParticleCount > 0)
            {
                fluid.ReadThermalSummary();
                if (!fluid.MouldSolid) return false;
            }
            return FinishMouldCast(cancel: false);
        }

        private bool CancelMouldCastIfActive()
            => productState?.CastSession == null || FinishMouldCast(cancel: true);

        private bool FinishMouldCast(bool cancel)
        {
            bool saved = CommitWorkshopTransaction(id => cancel
                ? WaxMouldCasting.CancelCast(productState, productTransactions, id)
                : WaxMouldCasting.CompleteCast(productState, productTransactions, id));
            if (saved) fluid.RemoveMouldParticles();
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

        private static string MouldName(string id) => id switch
        {
            WaxShopCatalog.ShapeId => "八角形",
            "heart" => "ハート",
            "star" => "星",
            "sphere" => "球体",
            "sunflower" => "ひまわり",
            "duck" => "アヒル",
            _ => id
        };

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
                    string name = MouldName(mould.MouldId);
                    if (DrawButton(selectedMouldId == mould.MouldId ? $"【{name}】" : name))
                        selectedMouldId = mould.MouldId;
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                string status = fluid.MouldParticleCount == 0 ? "粒子なし"
                    : fluid.MouldSolid ? "固化済み" : "固化待ち";
                DrawLabel(mouldStatusText.Get((session.ShapeId, session.AmountGrams, status),
                    static v => $"{MouldName(v.shape)} {v.grams:F1}g　{v.status}"));
            }

            GUILayout.BeginHorizontal();
            GUI.enabled = enabled && CanStartMouldCast && fluid.SpoonLiquidCount >= fluid.PortionsPerBead;
            if (DrawButton("型に流す")) TryStartMouldCast(selectedMouldId);
            GUI.enabled = enabled && session != null && (fluid.MouldParticleCount == 0 || fluid.MouldSolid);
            if (DrawButton(session != null && fluid.MouldParticleCount == 0
                ? "完了（粒子なしでロット化）" : "型から外す")) TryRemoveFromMould();
            GUI.enabled = enabled && session != null;
            if (DrawButton("鋳造をやめる")) CancelMouldCastIfActive();
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
        }
    }

    internal sealed partial class WaxFluidSimulation
    {
        // 位置が冷却中に変わっても、通常の注ぎ分とは粒子番号で区別する。
        private bool[] mouldParticles;
        internal int MouldParticleCount { get; private set; }
        internal int MouldSolidCount { get; private set; }
        internal int SpoonLiquidCount { get; private set; }
        internal bool MouldSolid => MouldParticleCount > 0 && MouldSolidCount == MouldParticleCount;

        private bool IsMouldParticle(int index)
            => mouldParticles != null && index < mouldParticles.Length && mouldParticles[index];

        internal bool TryPourToMould(Func<decimal, WaxFinishedPiece, bool> startCast)
        {
            if (!spoonActive || Count < PortionsPerBead || mouldParticles != null) return false;
            var (positions, speeds, colors, glitter, thermal) = CaptureParticleBuffers();
            var liquid = new List<int>();
            for (int i = 0; i < Count; i++)
                if (positions[i].w < 0.5f && IsParticleLiquid(i, thermal[i])) liquid.Add(i);

            int beads = liquid.Count / PortionsPerBead;
            if (beads == 0) return false;
            int count = beads * PortionsPerBead;
            var selected = new bool[Count];
            var kinds = new Dictionary<WaxKind, int>();
            var composition = new WaxFinishedPiece();
            var castGlitter = glitter == null ? null : new Vector3Int[count];
            for (int n = 0; n < count; n++)
            {
                int i = liquid[n];
                selected[i] = true;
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

            var size = WaxWorkbenchStage.MouldSize;
            var center = WaxWorkbenchStage.MouldCenter;
            int columns = Mathf.FloorToInt((size.x - 2f * CollisionRadius) / ParticleSpacing);
            int rows = Mathf.FloorToInt((size.y - 2f * CollisionRadius) / ParticleSpacing);
            int perLayer = columns * rows;
            for (int n = 0; n < count; n++)
            {
                int i = liquid[n];
                int column = n % columns;
                int row = n / columns % rows;
                float x = center.x + (column - (columns - 1) * 0.5f) * ParticleSpacing;
                float z = center.z + (row - (rows - 1) * 0.5f) * ParticleSpacing;
                float y = CollisionRadius + n / perLayer * ParticleSpacing;
                positions[i] = new Vector4(x, y, z, 1f);
                speeds[i] = Vector4.zero;
                thermal[i].y = 1f;
            }
            Positions.SetData(positions);
            velocities.SetData(speeds);
            ThermalState.SetData(thermal);
            mouldParticles = selected;
            MouldParticleCount = count;
            ReadPouredCount();
            countReadback[0] += count;
            RefreshMouldState();
            return true;
        }

        internal void RemoveMouldParticles()
        {
            if (mouldParticles == null) return;
            var (positions, speeds, colors, glitter, thermal) = CaptureParticleBuffers();
            var oldToNew = new int[Count];
            var kinds = new uint[Count - MouldParticleCount];
            int remaining = 0;
            int firstLoose = int.MaxValue;
            for (int i = 0; i < Count; i++)
            {
                if (IsMouldParticle(i))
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
            countReadback[0] -= MouldParticleCount;
            mouldParticles = null;
            MouldParticleCount = 0;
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
