using System;

namespace AetherCrown.SimCore.Command;

/// <summary>
/// Zero-allocation fixed-capacity SoA storage for AETHER CROWN Commanders,
/// Corps (C1..C4+), 6 Gear Slots, and 4 Royal Cabinet seats per team.
/// </summary>
public sealed class CommanderStore
{
    public const int MaxCommanders = 128;
    public const int MaxCorps = 64;
    public const int GearSlotsPerCommander = 6;
    public const int CabinetSeatsPerTeam = 4;

    public readonly CommanderSlot[] Commanders = new CommanderSlot[MaxCommanders];
    public readonly int[] EquippedItems = new int[MaxCommanders * GearSlotsPerCommander];
    public readonly CorpsSlot[] Corps = new CorpsSlot[MaxCorps];
    public readonly short[] RoyalCabinet = new short[EconomyAndBuildSystem.MaxTeams * CabinetSeatsPerTeam];

    public int CommanderCount { get; private set; }
    public int CorpsCount { get; private set; }

    public CommanderStore()
    {
        Clear();
    }

    public void Clear()
    {
        Array.Clear(Commanders);
        Array.Fill(EquippedItems, 0);
        Array.Clear(Corps);
        Array.Fill(RoyalCabinet, (short)-1);
        CommanderCount = 0;
        CorpsCount = 0;
    }

    public void RestoreCounts(int commanderCount, int corpsCount)
    {
        CommanderCount = Math.Clamp(commanderCount, 0, MaxCommanders);
        CorpsCount = Math.Clamp(corpsCount, 0, MaxCorps);
    }

    public int AllocateCorps(byte teamId, short commanderId, ushort supplyCap = 24)
    {
        for (int i = 0; i < MaxCorps; i++)
        {
            if (Corps[i].Active != 0) continue;
            Corps[i] = new CorpsSlot
            {
                Active = 1,
                TeamId = teamId,
                CommanderId = commanderId,
                SupplyUsed = 0,
                SupplyCap = supplyCap,
                Morale = 80f,
                RetreatTimerSec = 0f,
                StandingStance = StandingOrderStance.SectorSweep,
                AutoToggles = StandingOrderFlags.AutoUpkeep | StandingOrderFlags.CivicCare | StandingOrderFlags.FormationSync,
                PatrolX = 0f,
                PatrolY = 0f,
                PatrolRadius = 420f
            };
            if (i >= CorpsCount) CorpsCount = i + 1;
            return i;
        }
        return -1;
    }

    public int AddCommander(in CommanderSlot initial)
    {
        for (int i = 0; i < MaxCommanders; i++)
        {
            if (Commanders[i].Active != 0) continue;
            Commanders[i] = initial;
            Commanders[i].Active = 1;
            for (int g = 0; g < GearSlotsPerCommander; g++)
                EquippedItems[i * GearSlotsPerCommander + g] = 0;
            if (i >= CommanderCount) CommanderCount = i + 1;
            return i;
        }
        return -1;
    }

    public int FindByUnitSlot(int unitSlot, uint unitGen)
    {
        if (unitSlot < 0) return -1;
        for (int i = 0; i < CommanderCount; i++)
        {
            ref readonly var c = ref Commanders[i];
            if (c.Active != 0 && c.UnitSlot == unitSlot && c.UnitGen == unitGen)
                return i;
        }
        return -1;
    }

    public int FindTeamCorpsIndex(int teamId, int nthTeamCorps)
    {
        int seen = 0;
        for (int i = 0; i < CorpsCount; i++)
        {
            if (Corps[i].Active == 0 || Corps[i].TeamId != teamId) continue;
            if (seen == nthTeamCorps) return i;
            seen++;
        }
        return -1;
    }

    public short GetCabinetCommander(int teamId, RoyalCabinetRole role)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams) return -1;
        return RoyalCabinet[teamId * CabinetSeatsPerTeam + (int)role];
    }

    public void SetCabinetCommander(int teamId, RoyalCabinetRole role, short commanderId)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams) return;
        RoyalCabinet[teamId * CabinetSeatsPerTeam + (int)role] = commanderId;
    }

    public static string GetDisplayName(in CommanderSlot c, int index)
    {
        return c.Archetype switch
        {
            CommanderArchetype.Vaelen => "Hạo Thiên (Kiếm Khách)",
            CommanderArchetype.Lyra => "Băng Tâm (Pháp Sư)",
            CommanderArchetype.Mira => "Phong Vũ (Cung Thủ)",
            _ => c.OriginKind == 2 ? $"Trưởng Lão #{index + 1}" : $"Tướng Quân #{index + 1}"
        };
    }

    public static string GetShortName(in CommanderSlot c, int index)
    {
        return c.Archetype switch
        {
            CommanderArchetype.Vaelen => "Hạo Thiên",
            CommanderArchetype.Lyra => "Băng Tâm",
            CommanderArchetype.Mira => "Phong Vũ",
            _ => c.OriginKind == 2 ? $"Dân Sự #{index + 1}" : $"Tướng #{index + 1}"
        };
    }
}
