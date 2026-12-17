using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public sealed partial class AetherKingdomBrain
{
    public void SetTeamLodOverride(int teamId, SimLodTier tier)
    {
        if ((uint)teamId >= WWIntel.MaxTeams) return;
        States[teamId].LodOverrideActive = true;
        States[teamId].LodOverrideTier = tier;
        States[teamId].LodTier = tier;
    }

    public void ClearTeamLodOverride(int teamId)
    {
        if ((uint)teamId >= WWIntel.MaxTeams) return;
        States[teamId].LodOverrideActive = false;
    }

    private float _lastLodFocusX = float.NaN;
    private float _lastLodFocusY = float.NaN;

    private void UpdateLodTiersAndTierCSlice(SimWorld world, RwUnitRegistry registry, float dt)
    {
        float camMovedSq = float.IsNaN(_lastLodFocusX)
            ? float.MaxValue
            : (CameraFocusX - _lastLodFocusX) * (CameraFocusX - _lastLodFocusX) + (CameraFocusY - _lastLodFocusY) * (CameraFocusY - _lastLodFocusY);
        // Re-evaluate LOD tiers every 15 ticks (0.5s) or immediately when camera jumps > 250px
        if ((world.TickNumber % 15) == 0 || world.TickNumber <= 2 || camMovedSq > 250f * 250f)
        {
            _lastLodFocusX = CameraFocusX;
            _lastLodFocusY = CameraFocusY;
            EvaluateAllTeamLodTiers(world);
        }

        // Process up to 2 Tier C teams per tick (time-sliced ~0.2Hz across 20 teams)
        int processed = 0;
        for (int pass = 0; pass < WWIntel.MaxTeams && processed < 2; pass++)
        {
            int t = (_tierCCursor + pass) % WWIntel.MaxTeams;
            TeamState st = States[t];
            if (!st.IsAiControlled || st.IsDefeated || st.LodTier != SimLodTier.TierC_StrategicAbstract)
                continue;

            StepTierCKingdomAbstract(world, t, st, dt);
            processed++;
        }
        _tierCCursor = (_tierCCursor + 2) % WWIntel.MaxTeams;

        // Materialize pending budget (<= MaxMaterializeUnitsPerTick per tick) for kingdoms transitioning Tier C -> A/B
        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            TeamState st = States[t];
            if (st.MaterializeBudgetLeft > 0 && st.LodTier != SimLodTier.TierC_StrategicAbstract)
                MaterializeKingdomStep(world, registry, t, st);
        }

        // Periodic Tier C <-> Tier C deterministic Lanchester border clash
        int interval = Math.Max(30, Config.LodTierCClashIntervalTicks);
        if ((world.TickNumber % interval) == 0)
            StepTierCAbstractClashes(world);
    }

    public void EvaluateAllTeamLodTiers(SimWorld world)
    {
        float focusX = CameraFocusX > 1f ? CameraFocusX : (Intel.Teams[PlayerTeamId].Alive ? Intel.Teams[PlayerTeamId].CenterX : world.CurrentMap!.WorldWidth * 0.5f);
        float focusY = CameraFocusY > 1f ? CameraFocusY : (Intel.Teams[PlayerTeamId].Alive ? Intel.Teams[PlayerTeamId].CenterY : world.CurrentMap!.WorldHeight * 0.5f);
        float tierAR2 = Config.LodTierARadiusPx * Config.LodTierARadiusPx;
        float tierBR2 = Config.LodTierBRadiusPx * Config.LodTierBRadiusPx;

        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            TeamState st = States[t];
            if (!st.IsAiControlled)
            {
                st.LodTier = SimLodTier.TierA_ActiveTactical;
                continue;
            }
            if (st.LodOverrideActive)
            {
                ApplyLodTransition(world, t, st, st.LodOverrideTier);
                continue;
            }

            WWIntel.TeamSnapshot snap = Intel.Teams[t];
            if (!snap.Alive && st.Strategic.SettlementCount == 0) continue;

            bool attackedByPlayerAlly = snap.UnderMajorAttack &&
                snap.AttackedBuildingAttacker.IsValid &&
                world.Store.IsAlive(snap.AttackedBuildingAttacker) &&
                world.AreTeamsAllied(world.Store.TeamId[snap.AttackedBuildingAttacker.Index], PlayerTeamId);
            if (world.AreTeamsAllied(t, PlayerTeamId) || attackedByPlayerAlly)
            {
                ApplyLodTransition(world, t, st, SimLodTier.TierA_ActiveTactical);
                continue;
            }

            GetTeamAnchor(world, snap, st, out float ax, out float ay);
            float dx = ax - focusX;
            float dy = ay - focusY;
            float d2 = dx * dx + dy * dy;

            SimLodTier next = d2 <= tierAR2
                ? SimLodTier.TierA_ActiveTactical
                : (d2 <= tierBR2 ? SimLodTier.TierB_RegionalSkirmish : SimLodTier.TierC_StrategicAbstract);

            // Dematerialize hysteresis: only drop B -> C after idle far window
            if (st.LodTier != SimLodTier.TierC_StrategicAbstract && next == SimLodTier.TierC_StrategicAbstract)
            {
                st.Strategic.IdleFarTicks += 15;
                if (st.Strategic.IdleFarTicks < Math.Min(300, Config.DematerializeIdleTicks))
                    next = SimLodTier.TierB_RegionalSkirmish;
            }
            else
            {
                st.Strategic.IdleFarTicks = 0;
            }

            ApplyLodTransition(world, t, st, next);
        }
    }

    private void ApplyLodTransition(SimWorld world, int teamId, TeamState st, SimLodTier nextTier)
    {
        SimLodTier prev = st.LodTier;
        if (prev == nextTier) return;
        st.LodTier = nextTier;

        if (prev != SimLodTier.TierC_StrategicAbstract && nextTier == SimLodTier.TierC_StrategicAbstract)
            DematerializeKingdomUnits(world, teamId, st);
        else if (prev == SimLodTier.TierC_StrategicAbstract && nextTier != SimLodTier.TierC_StrategicAbstract)
            st.MaterializeBudgetLeft = Math.Clamp((int)(st.Strategic.PowerPool / 120f), 2, 24);
    }

    public void DematerializeKingdomUnits(SimWorld world, int teamId, TeamState st)
    {
        UnitStore store = world.Store;
        int removed = 0;
        for (int i = store.ActiveCount - 1; i >= 0; i--)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId) continue;
            if ((store.Flags[s] & (UnitFlags.Building | UnitFlags.Dead)) != 0) continue;
            if ((store.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0) continue;

            RwUnitDef? def = world.Registry?.GetUnitById(store.TypeId[s]);
            if (def != null && def.Core.IsBuilder) continue;

            float val = def != null ? MathF.Max(80f, def.Core.Price) : 120f;
            st.Strategic.PowerPool += val;
            store.Despawn(new UnitHandle(s, store.Gen[s]));
            removed++;
        }
        st.Strategic.VirtualCorpsCount = (ushort)Math.Clamp((int)(st.Strategic.PowerPool / 600f), 0, 32);
        st.Strategic.SettlementCount = CountTeamSettlements(world, teamId);
        _ = removed;
    }

    private void MaterializeKingdomStep(SimWorld world, RwUnitRegistry registry, int teamId, TeamState st)
    {
        int budget = Math.Min(Config.MaxMaterializeUnitsPerTick, st.MaterializeBudgetLeft);
        if (budget <= 0) return;

        RwUnitDef? unitDef = registry.GetUnit("hum_knight") ?? registry.GetUnit("t1_spear");
        if (unitDef == null) { st.MaterializeBudgetLeft = 0; return; }

        GetTeamAnchor(world, Intel.Teams[teamId], st, out float ax, out float ay);
        int spawned = 0;
        for (int i = 0; i < budget && st.Strategic.PowerPool >= 100f; i++)
        {
            float angle = st.NextFloat(0f, MathF.Tau);
            float dist = 48f + (i % 4) * 26f;
            float sx = ax + MathF.Cos(angle) * dist;
            float sy = ay + MathF.Sin(angle) * dist;
            if (world.CurrentMap != null)
            {
                sx = Math.Clamp(sx, 40f, world.CurrentMap.WorldWidth - 40f);
                sy = Math.Clamp(sy, 40f, world.CurrentMap.WorldHeight - 40f);
            }
            UnitHandle h = world.Economy.SpawnFromDef(world, unitDef, sx, sy, teamId, builtInstant: true);
            if (h.IsValid)
            {
                st.Strategic.PowerPool = MathF.Max(0f, st.Strategic.PowerPool - MathF.Max(100f, unitDef.Core.Price));
                spawned++;
            }
        }
        st.MaterializeBudgetLeft -= budget;
        if (spawned == 0 || st.Strategic.PowerPool < 100f)
            st.MaterializeBudgetLeft = 0;
        st.Strategic.VirtualCorpsCount = (ushort)Math.Clamp((int)(st.Strategic.PowerPool / 600f), 0, 32);
    }

    private void StepTierCKingdomAbstract(SimWorld world, int teamId, TeamState st, float dt)
    {
        _ = dt;
        ushort settlements = CountTeamSettlements(world, teamId);
        st.Strategic.SettlementCount = settlements;
        float income = 45f + settlements * 35f;
        st.Strategic.PowerPool = MathF.Min(25000f, st.Strategic.PowerPool + income);
        st.Strategic.FoodStock = MathF.Min(5000f, st.Strategic.FoodStock + 15f + settlements * 12f);
        st.Strategic.AlloyStock = MathF.Min(5000f, st.Strategic.AlloyStock + 12f + settlements * 10f);
        st.Strategic.VirtualCorpsCount = (ushort)Math.Clamp((int)(st.Strategic.PowerPool / 600f), 0, 32);
        world.Economy.GetTeam(teamId).Credits += income * 0.5;
        st.Strategic.DematerializedTicks++;
    }

    private void StepTierCAbstractClashes(SimWorld world)
    {
        for (int a = 0; a < WWIntel.MaxTeams; a++)
        {
            TeamState sa = States[a];
            if (!sa.IsAiControlled || sa.IsDefeated || sa.LodTier != SimLodTier.TierC_StrategicAbstract) continue;
            for (int b = a + 1; b < WWIntel.MaxTeams; b++)
            {
                TeamState sb = States[b];
                if (!sb.IsAiControlled || sb.IsDefeated || sb.LodTier != SimLodTier.TierC_StrategicAbstract) continue;
                if (!world.AreTeamsHostile(a, b)) continue;

                float powA = MathF.Max(100f, sa.Strategic.PowerPool);
                float powB = MathF.Max(100f, sb.Strategic.PowerPool);
                float rollA = sa.NextFloat(0.85f, 1.15f) * (sa.Race == KingdomRace.Orc ? 1.10f : 1.0f);
                float rollB = sb.NextFloat(0.85f, 1.15f) * (sb.Race == KingdomRace.IronDwarf ? 1.10f : 1.0f);
                float effA = powA * rollA;
                float effB = powB * rollB;

                float lossBase = MathF.Min(powA, powB) * 0.12f;
                sa.Strategic.PowerPool = MathF.Max(0f, sa.Strategic.PowerPool - lossBase * (effB / effA));
                sb.Strategic.PowerPool = MathF.Max(0f, sb.Strategic.PowerPool - lossBase * (effA / effB));
                sa.Strategic.VirtualCorpsCount = (ushort)Math.Clamp((int)(sa.Strategic.PowerPool / 600f), 0, 32);
                sb.Strategic.VirtualCorpsCount = (ushort)Math.Clamp((int)(sb.Strategic.PowerPool / 600f), 0, 32);

                int winner = effA >= effB ? a : b;
                int loser = winner == a ? b : a;
                Diplomacy.AddWarScore(winner, loser, 6);
            }
        }
    }

    private static ushort CountTeamSettlements(SimWorld world, int teamId)
    {
        ushort n = 0;
        var ss = world.Colony.Settlements;
        for (int i = 0; i < ss.SettlementCount; i++)
            if (ss.Active[i] && ss.OwnerTeam[i] == teamId) n++;
        return n;
    }
}
