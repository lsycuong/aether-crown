using System;
using AetherCrown.SimCore.Command;

namespace AetherCrown.SimCore.Titans;

public sealed partial class TitanAndRailSystem
{
    private unsafe void HandleTitanDied(SimWorld world, int titanIdx)
    {
        ref var t = ref Titans[titanIdx];
        int s = t.UnitSlot;
        float wx = world.Store.PosX[s], wy = world.Store.PosY[s];
        byte team = t.TeamId;

        // 1. Escape Recall Pod: preserve loadout blueprint & rescue Commanders on/near ship
        ref var bp = ref LastBlueprints[team];
        bp.ArchetypeId = (byte)t.Archetype;
        bp.FactionStyle = world.Empire.GetTeamPrimaryRace(team);
        float modVal = 0f;
        byte bossMod = 0;
        for (int i = 0; i < 12; i++)
        {
            bp.ModuleIds[i] = t.ModuleIds[i];
            if (t.ModuleIds[i] != 0 && TitanCatalogs.TryGetModule((TitanModuleId)t.ModuleIds[i], out var ms))
            {
                modVal += ms.AlloyCost;
                if (ms.Group == TitanModuleGroup.E_BossCore) bossMod = t.ModuleIds[i];
            }
        }
        HasLastBlueprint[team] = 1;

        var cs = world.Commanders.Store;
        for (int c = 0; c < cs.CommanderCount; c++)
        {
            if (cs.Commanders[c].Active != 0 && cs.Commanders[c].TeamId == team)
            {
                float cdx = cs.Commanders[c].PosX - wx, cdy = cs.Commanders[c].PosY - wy;
                if (cdx * cdx + cdy * cdy <= 140f * 140f)
                {
                    cs.Commanders[c].RoleMode = CommanderRoleMode.Wounded;
                    cs.Commanders[c].WoundedTimerSec = 60f;
                }
            }
        }

        // 2. Spawn Titan Wreckage (420s total, 300s salvage race)
        for (int w = 0; w < MaxWrecks; w++)
        {
            if (Wrecks[w].Active == 0)
            {
                Wrecks[w] = new TitanWreckState
                {
                    Active = 1,
                    OwnerTeamId = team,
                    Archetype = t.Archetype,
                    BossCoreModuleId = bossMod,
                    RemainingTicks = 12600, // 420s
                    RaceTicksLeft = 9000,   // 300s
                    WorldX = wx,
                    WorldY = wy,
                    SalvageAlloy = 650f + (int)t.Archetype * 125f,
                    SalvageFuel = 200f,
                    ModuleRefundValue = modVal * 0.50f
                };
                if (w >= WreckCount) WreckCount = w + 1;
                PushDispatch(PendingTitanDispatchKind.WreckSalvageRace, team, wx, wy);
                break;
            }
        }

        t.Active = 0;
        RecountActive();
    }

    public bool TryClaimWreckSalvage(SimWorld world, int wreckIdx, int claimTeamId)
    {
        if ((uint)wreckIdx >= MaxWrecks || Wrecks[wreckIdx].Active == 0) return false;
        ref var w = ref Wrecks[wreckIdx];
        w.Active = 0;
        w.Claimed = 1;

        TeamState ts = world.Economy.GetTeam(claimTeamId);
        ts.Credits += w.SalvageAlloy + w.SalvageFuel * 0.5f;
        if (claimTeamId == w.OwnerTeamId && w.RaceTicksLeft > 0)
        {
            ts.Credits += w.ModuleRefundValue;
            if (w.BossCoreModuleId != 0 && (uint)claimTeamId < EconomyAndBuildSystem.MaxTeams)
                world.Ecology.TeamLoot[claimTeamId].MythicMaterials++;
        }
        else if (claimTeamId != w.OwnerTeamId && (uint)claimTeamId < EconomyAndBuildSystem.MaxTeams)
        {
            ReverseEngProgress[claimTeamId] = MathF.Min(100f, ReverseEngProgress[claimTeamId] + 40f);
        }
        return true;
    }

    private void StepWrecks(float dt)
    {
        _ = dt;
        int activeMax = 0;
        for (int i = 0; i < WreckCount; i++)
        {
            if (Wrecks[i].Active == 0) continue;
            if (Wrecks[i].RaceTicksLeft > 0) Wrecks[i].RaceTicksLeft--;
            if (Wrecks[i].RemainingTicks > 0) Wrecks[i].RemainingTicks--;
            if (Wrecks[i].RemainingTicks == 0) Wrecks[i].Active = 0;
            else activeMax = i + 1;
        }
        WreckCount = activeMax;
    }
}
