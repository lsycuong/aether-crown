using System;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWDoctrine
{
    /// <summary>
    /// Updates Fog-of-War honest 16-bit TacticalTagMask exposure memory for an AI Kingdom.
    /// Reads UnitDef.Core.TacticalTagMask directly (works for catalog, racial, and custom War-Forge units).
    /// </summary>
    public static void UpdateEnemyTagExposure(
        SimWorld world,
        RwUnitRegistry registry,
        EspionageSystem? espionage,
        AetherKingdomBrain.TeamState state,
        int myTeamId,
        float alpha = 0.25f)
    {
        Span<float> observed = stackalloc float[16];
        UnitStore store = world.Store;
        int myAlliance = world.Economy.GetTeam(myTeamId).Alliance;
        bool fogOn = world.Fog.FogEnabled;
        float totalObserved = 0f;

        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & (UnitFlags.Dead | UnitFlags.CarriedInTransport)) != 0) continue;
            int enemyTeam = store.TeamId[s];
            if (!world.AreTeamsHostile(myTeamId, enemyTeam)) continue;

            // Fog-honest visibility check: visible in Fog, revealed by ScoutLedger, or within direct combat proximity
            bool visible = !fogOn || (espionage != null && espionage.IsScoutRevealed(myTeamId, enemyTeam));
            if (!visible)
            {
                int tx = world.Pathing.WorldToTileX(store.PosX[s]);
                int ty = world.Pathing.WorldToTileY(store.PosY[s]);
                if (world.Fog.GetTileState(myAlliance, tx, ty) == FogOfWarSystem.StateVisible)
                    visible = true;
            }
            if (!visible) continue;

            RwUnitDef? def = registry.GetUnitById(store.TypeId[s]);
            if (def == null) continue;

            ushort tagMask = def.Core.TacticalTagMask;
            float weight = (store.Flags[s] & UnitFlags.Building) != 0 ? 0.5f : MathF.Max(1f, def.Core.ValueScore / 200f);
            for (int bit = 0; bit < 16; bit++)
            {
                if ((tagMask & (1 << bit)) != 0)
                    observed[bit] += weight;
            }
            if (def.Movement.MovementType == Map.MovementType.Air)
                observed[14] += weight; // OverCliff / Air exposure
            totalObserved += weight;
        }

        if (totalObserved <= 0.001f) return;

        for (int bit = 0; bit < 16; bit++)
        {
            float ratio = Math.Clamp(observed[bit] / totalObserved, 0f, 1f);
            state.EnemyTagExposure[bit] = state.EnemyTagExposure[bit] * (1f - alpha) + ratio * alpha;
        }
    }

    /// <summary>
    /// Computes counter-doctrine multiplier from observed enemy TacticalTagMask exposure + Kingdom Race identity.
    /// </summary>
    public static float ComputeTacticalTagCounterMultiplier(AetherKingdomBrain.TeamState? state, WWUnitProfile candProf)
    {
        if (state == null) return 1.0f;

        float raceBias = KingdomCatalog.GetRaceRoleMultiplier(state.Race, candProf.Role);
        ushort myTags = candProf.Def.Core.TacticalTagMask;
        if (myTags == 0) return raceBias;

        float[] exp = state.EnemyTagExposure;
        // Bit indices match TacticalTagMask enum:
        // 0:SwarmClear, 1:AntiArmor, 2:AntiAir, 3:Siege, 4:AntiShield, 5:Frontline,
        // 6:Raider, 7:RangedBack, 8:Stealth, 9:Detector, 14:OverCliff/Air, 15:MythicCap
        float enemyFrontlineHeavy = exp[5] + exp[15] * 1.3f;
        float enemyAir = exp[14];
        float enemySwarm = exp[6] + exp[7] * 0.6f;
        float enemyStealth = exp[8];
        float enemySiege = exp[3] + exp[7] * 0.7f;
        float enemyShielded = exp[4] + exp[15] * 0.6f;

        float counterBoost = 1.0f;
        if ((myTags & (ushort)TacticalTagMask.AntiArmor) != 0 && enemyFrontlineHeavy > 0.25f)
            counterBoost += MathF.Min(1.25f, enemyFrontlineHeavy * 1.4f);
        if ((myTags & (ushort)TacticalTagMask.AntiAir) != 0 && enemyAir > 0.20f)
            counterBoost += MathF.Min(1.60f, enemyAir * 2.1f);
        if ((myTags & (ushort)TacticalTagMask.SwarmClear) != 0 && enemySwarm > 0.28f)
            counterBoost += MathF.Min(1.20f, enemySwarm * 1.3f);
        if ((myTags & (ushort)TacticalTagMask.Detector) != 0 && enemyStealth > 0.12f)
            counterBoost += MathF.Min(1.40f, enemyStealth * 2.2f);
        if ((myTags & (ushort)TacticalTagMask.Raider) != 0 && enemySiege > 0.25f)
            counterBoost += MathF.Min(1.00f, enemySiege * 1.2f);
        if ((myTags & (ushort)TacticalTagMask.AntiShield) != 0 && enemyShielded > 0.20f)
            counterBoost += MathF.Min(1.10f, enemyShielded * 1.4f);

        // Blend: 65% Race Identity + 35% Counter Demand
        return Math.Clamp(raceBias * 0.65f + counterBoost * 0.35f, 0.55f, 2.40f);
    }
}
