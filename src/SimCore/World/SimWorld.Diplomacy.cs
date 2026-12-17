using System;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    public bool DiplomacyMaskActive { get; set; }
    public readonly uint[] HostileTeamMask = new uint[EconomyAndBuildSystem.MaxTeams];
    public readonly uint[] AlliedTeamMask = new uint[EconomyAndBuildSystem.MaxTeams];

    public void ResetDiplomacyMasks()
    {
        DiplomacyMaskActive = false;
        Array.Clear(HostileTeamMask);
        Array.Clear(AlliedTeamMask);
    }

    public bool AreTeamsHostile(int teamA, int teamB)
    {
        if (teamA == teamB) return false;
        if (DiplomacyMaskActive &&
            (uint)teamA < EconomyAndBuildSystem.MaxTeams &&
            (uint)teamB < EconomyAndBuildSystem.MaxTeams)
        {
            return (HostileTeamMask[teamA] & (1u << teamB)) != 0;
        }
        return Economy.GetTeam(teamA).Alliance != Economy.GetTeam(teamB).Alliance;
    }

    public bool AreTeamsAllied(int teamA, int teamB)
    {
        if (teamA == teamB) return true;
        if (DiplomacyMaskActive &&
            (uint)teamA < EconomyAndBuildSystem.MaxTeams &&
            (uint)teamB < EconomyAndBuildSystem.MaxTeams)
        {
            return (AlliedTeamMask[teamA] & (1u << teamB)) != 0;
        }
        return Economy.GetTeam(teamA).Alliance == Economy.GetTeam(teamB).Alliance;
    }
}
