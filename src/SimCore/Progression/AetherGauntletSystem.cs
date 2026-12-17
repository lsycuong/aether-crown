using System;
using System.IO;
using AetherCrown.IO;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Titans;

namespace AetherCrown.SimCore.Progression;

public sealed partial class ProgressionAndChronicleSystem
{
    public unsafe void ExportState(BinaryWriter bw)
    {
        bw.Write(MatchSeed);
        bw.Write(ChronicleCount);
        for (int i = 0; i < ChronicleCount; i++)
        {
            ref readonly var c = ref Chronicles[i];
            bw.Write(c.TickStamp);
            bw.Write(c.EventCode);
            bw.Write(c.ActorId0);
            bw.Write(c.ActorId1);
            bw.Write(c.TileX);
            bw.Write(c.TileY);
            bw.Write(c.NumericArg);
        }

        bw.Write(DynastyNodeCount);
        for (int i = 0; i < DynastyNodeCount; i++)
        {
            ref readonly var d = ref DynastyNodes[i];
            bw.Write(d.NodeId);
            bw.Write(d.ParentNodeId);
            bw.Write(d.CommanderOrJobId);
            bw.Write(d.Generation);
            bw.Write(d.RaceId);
            bw.Write(d.Stars);
            bw.Write((byte)d.NodeKind);
            bw.Write(d.BirthDay);
            bw.Write(d.RetireOrDeathDay);
            bw.Write(d.BattlesWon);
            bw.Write(d.HeirloomsPassed);
            bw.Write(d.PortraitSeed);
            bw.Write(d.NameHashOrToken);
            bw.Write(d.RenownScore);
        }

        bw.Write(MonumentCount);
        for (int i = 0; i < MonumentCount; i++)
        {
            ref readonly var m = ref Monuments[i];
            bw.Write(m.MonumentId);
            bw.Write((byte)m.TypeId);
            bw.Write(m.OwnerFactionId);
            bw.Write(m.NonBlockingDecal);
            bw.Write(m.PilgrimEventKind);
            bw.Write(m.TileX);
            bw.Write(m.TileY);
            bw.Write(m.CreatedTick);
            bw.Write(m.NextPilgrimEventTick);
            bw.Write(m.BattleScore);
            bw.Write(m.CasualtySupply);
            bw.Write(m.ChronicleEntryIdx);
        }

        bw.Write(HasTimelapseKeyframe);
        if (HasTimelapseKeyframe) bw.Write(TimelapseKeyframe);
        bw.Write(DailySampleCount);
        bw.Write(TimelapseDeltaBytesUsed);
        for (int i = 0; i < DailySampleCount; i++)
        {
            bw.Write(TimelapseDayOffsets[i]);
            bw.Write(DailyStats[i].DayIndex);
            bw.Write(DailyStats[i].SectorCount);
            bw.Write(DailyStats[i].TotalPop);
            bw.Write(DailyStats[i].CrownsPerMin);
            bw.Write(DailyStats[i].SupplyCount);
            bw.Write(DailyStats[i].HappinessAvg);
        }
        if (TimelapseDeltaBytesUsed > 0)
            bw.Write(TimelapseDeltaStream, 0, TimelapseDeltaBytesUsed);
    }

    public unsafe void ImportState(BinaryReader br)
    {
        Reset(br.ReadInt32());
        ChronicleCount = Math.Min(MaxChronicleEntries, br.ReadInt32());
        for (int i = 0; i < ChronicleCount; i++)
        {
            Chronicles[i] = new ChronicleEntry
            {
                TickStamp = br.ReadUInt32(),
                EventCode = br.ReadUInt16(),
                ActorId0 = br.ReadUInt16(),
                ActorId1 = br.ReadUInt16(),
                TileX = br.ReadInt16(),
                TileY = br.ReadInt16(),
                NumericArg = br.ReadInt32()
            };
        }

        DynastyNodeCount = Math.Min(MaxDynastyNodes, br.ReadInt32());
        for (int i = 0; i < DynastyNodeCount; i++)
        {
            DynastyNodes[i] = new DynastyNode
            {
                NodeId = br.ReadUInt16(),
                ParentNodeId = br.ReadUInt16(),
                CommanderOrJobId = br.ReadUInt16(),
                Generation = br.ReadByte(),
                RaceId = br.ReadByte(),
                Stars = br.ReadByte(),
                NodeKind = (DynastyNodeKind)br.ReadByte(),
                BirthDay = br.ReadUInt16(),
                RetireOrDeathDay = br.ReadUInt16(),
                BattlesWon = br.ReadUInt16(),
                HeirloomsPassed = br.ReadUInt16(),
                PortraitSeed = br.ReadUInt32(),
                NameHashOrToken = br.ReadUInt32(),
                RenownScore = br.ReadUInt32()
            };
        }

        MonumentCount = Math.Min(MaxMonuments, br.ReadInt32());
        for (int i = 0; i < MonumentCount; i++)
        {
            Monuments[i] = new MonumentRecord
            {
                MonumentId = br.ReadUInt16(),
                TypeId = (MonumentTypeId)br.ReadByte(),
                OwnerFactionId = br.ReadByte(),
                NonBlockingDecal = br.ReadByte(),
                PilgrimEventKind = br.ReadByte(),
                TileX = br.ReadInt16(),
                TileY = br.ReadInt16(),
                CreatedTick = br.ReadUInt32(),
                NextPilgrimEventTick = br.ReadUInt32(),
                BattleScore = br.ReadUInt16(),
                CasualtySupply = br.ReadUInt16(),
                ChronicleEntryIdx = br.ReadUInt32()
            };
        }

        HasTimelapseKeyframe = br.ReadBoolean();
        if (HasTimelapseKeyframe) br.Read(TimelapseKeyframe, 0, TimelapseSectorBytes);
        DailySampleCount = Math.Min(MaxDailySamples, br.ReadInt32());
        TimelapseDeltaBytesUsed = Math.Min(TimelapseDeltaStream.Length, br.ReadInt32());
        for (int i = 0; i < DailySampleCount; i++)
        {
            TimelapseDayOffsets[i] = br.ReadInt32();
            DailyStats[i] = new DailyStatSample
            {
                DayIndex = br.ReadUInt16(),
                SectorCount = br.ReadUInt16(),
                TotalPop = br.ReadUInt32(),
                CrownsPerMin = br.ReadInt32(),
                SupplyCount = br.ReadUInt16(),
                HappinessAvg = br.ReadByte()
            };
        }
        if (TimelapseDeltaBytesUsed > 0)
            br.Read(TimelapseDeltaStream, 0, TimelapseDeltaBytesUsed);
    }
}

/// <summary>
/// Isolated Roguelite Aether Gauntlet controller (5 Acts, Heat 1..10, 32 Mutators,
/// Watchlist #1 strict Economic Firewall -> zero bleed into Campaign saves).
/// </summary>
public sealed class AetherGauntletSystem
{
    public RogueliteRunState Run;
    private readonly float[] _mutatorIcdSec = new float[33];

    public void Reset()
    {
        Run = default;
        Array.Clear(_mutatorIcdSec);
    }

    public unsafe void StartNewRun(ulong runSeed, byte heatLevel, byte factionId, TitanArchetypeId titanId, bool isWeeklySeed = false)
    {
        Reset();
        byte clampedHeat = Math.Clamp(heatLevel, (byte)1, (byte)10);
        Run = new RogueliteRunState
        {
            RunSeed = runSeed == 0 ? 1337UL : runSeed,
            IsActive = 1,
            IsWeeklySeed = (byte)(isWeeklySeed ? 1 : 0),
            HeatLevel = clampedHeat,
            ActIndex = 0,
            NodeIndex = 0,
            FactionId = Math.Clamp(factionId, (byte)0, (byte)3),
            TitanId = (byte)titanId,
            GenerateGauntletRailLoop = (byte)(titanId == TitanArchetypeId.Rail ? 1 : 0), // Watchlist #5
            TitanHpPctX100 = 10000,
            Gold = 200,
            Scrap = 40,
            Rations = 100,
            SupplyCap = 32,
            FreeReinforceSupply = 10
        };
        Run.DeckModuleIds[0] = 1;
        Run.DeckModuleIds[1] = 2;
        Run.CarryUnitTypeIds[0] = 1;
        Run.CarryUnitCounts[0] = 16;
        Run.CarryUnitVetLevels[0] = 1;
    }

    public unsafe bool TryAddOrReplaceMutator(GauntletMutatorId id, int replaceSlot = -1)
    {
        if (id == GauntletMutatorId.None) return false;
        for (int i = 0; i < Run.MutatorCount; i++)
        {
            if ((Run.MutatorIds[i] & 0x7F) == (byte)id) return false;
        }
        if (Run.MutatorCount < 8)
        {
            Run.MutatorIds[Run.MutatorCount++] = (byte)id;
            return true;
        }
        if ((uint)replaceSlot < 8)
        {
            Run.MutatorIds[replaceSlot] = (byte)id;
            return true;
        }
        return false;
    }

    public unsafe bool TryUpgradeMutatorAtInn(int slot)
    {
        if ((uint)slot >= Run.MutatorCount) return false;
        if ((Run.MutatorIds[slot] & 0x80) != 0) return false;
        Run.MutatorIds[slot] |= 0x80;
        return true;
    }

    public unsafe bool HasMutator(GauntletMutatorId id, out bool upgraded)
    {
        upgraded = false;
        for (int i = 0; i < Run.MutatorCount; i++)
        {
            if ((Run.MutatorIds[i] & 0x7F) == (byte)id)
            {
                upgraded = (Run.MutatorIds[i] & 0x80) != 0;
                return true;
            }
        }
        return false;
    }

    public GauntletNodeKind[] GetNodeChoices(int actIdx, int nodeIdx)
    {
        if (nodeIdx >= 3) return new[] { GauntletNodeKind.ActBoss };
        if (nodeIdx == 2) return new[] { GauntletNodeKind.FieldInn, GauntletNodeKind.VelvetCaravan };
        uint h = AcademyAndExpeditionSystem.Hash((uint)Run.RunSeed, (uint)actIdx, (uint)nodeIdx);
        return (h % 3u) switch
        {
            0 => new[] { GauntletNodeKind.Skirmish, GauntletNodeKind.ConvoyAmbush, GauntletNodeKind.QuickVault },
            1 => new[] { GauntletNodeKind.Skirmish, GauntletNodeKind.EliteDuel, GauntletNodeKind.QuickVault },
            _ => new[] { GauntletNodeKind.ConvoyAmbush, GauntletNodeKind.EliteDuel, GauntletNodeKind.Skirmish }
        };
    }

    public unsafe void ResolveNodeVictory(
        GauntletNodeKind nodeKind,
        ushort remainTitanHpPctX100,
        byte survivingSupply,
        ushort elapsedMinutes,
        DynastyVaultData? accountVault = null)
    {
        if (Run.IsActive == 0 || Run.Defeated != 0) return;
        GauntletHeatSpec heat = GauntletCatalogs.GetHeatSpec(Run.HeatLevel);

        // Floor guarantee >= 25% HP (or 20% at Heat 9-10) after winning any node
        Run.TitanHpPctX100 = Math.Clamp(remainTitanHpPctX100, heat.MinPostWinTitanHpPctX100, (ushort)10000);
        Run.ElapsedMinutes += elapsedMinutes;

        // Ration consumption: 1 Ration per 4 surviving Supply (unless RM_17 Miracle Hearth)
        if (!HasMutator(GauntletMutatorId.RM_17_MiracleHearth, out _))
        {
            ushort reqRations = (ushort)Math.Max(1, survivingSupply / 4);
            if (Run.Rations >= reqRations)
            {
                Run.Rations -= reqRations;
                Run.NextNodeHungryDebuff = 0;
            }
            else
            {
                Run.Rations = 0;
                Run.NextNodeHungryDebuff = 1;
            }
        }

        // Veteran Master RM_14 promotes survivors
        if (HasMutator(GauntletMutatorId.RM_14_VeteranMaster, out _))
        {
            for (int i = 0; i < 16; i++)
                if (Run.CarryUnitCounts[i] > 0 && Run.CarryUnitVetLevels[i] < 5)
                    Run.CarryUnitVetLevels[i]++;
        }

        // Node rewards (strictly isolated inside RogueliteRunState — Watchlist #1)
        Run.Gold += nodeKind switch
        {
            GauntletNodeKind.ActBoss => (ushort)260,
            GauntletNodeKind.EliteDuel => (ushort)180,
            GauntletNodeKind.ConvoyAmbush => (ushort)140,
            _ => (ushort)130
        };
        Run.Scrap += nodeKind == GauntletNodeKind.EliteDuel ? (ushort)60 : (ushort)35;
        if (nodeKind == GauntletNodeKind.ConvoyAmbush) Run.Rations += 90;
        Run.FreeReinforceSupply = (byte)(Run.ActIndex >= 3 ? 12 : 8);

        if (nodeKind == GauntletNodeKind.ActBoss)
        {
            Run.SupplyCap = (byte)Math.Min(64, Run.SupplyCap + 8);
            ushort heal = (ushort)(Run.HeatLevel >= 9 ? 2000 : 3500);
            Run.TitanHpPctX100 = (ushort)Math.Min(10000, Run.TitanHpPctX100 + heal);

            if (Run.ActIndex >= 4)
            {
                Run.Completed = 1;
                Run.IsActive = 0;
                float rawScore = (1500f + (Run.TitanHpPctX100 * 0.01f) * 10f + survivingSupply * 15f - Run.ElapsedMinutes * 20f) * heat.ScoreMultiplier;
                Run.FinalScore = (uint)Math.Max(100, (int)rawScore);
                if (accountVault != null) CommitAccountMetaRewards(accountVault);
                return;
            }
            Run.ActIndex++;
            Run.NodeIndex = 0;
        }
        else
        {
            Run.NodeIndex = (byte)Math.Min(3, Run.NodeIndex + 1);
        }
    }

    public void TryRepairTitanWithScrap(ushort scrapToSpend)
    {
        if (Run.Scrap < scrapToSpend || scrapToSpend == 0) return;
        Run.Scrap -= scrapToSpend;
        Run.TitanHpPctX100 = (ushort)Math.Min(10000, Run.TitanHpPctX100 + scrapToSpend * 250);
    }

    public void StepMutatorsInCombat(SimWorld world, float dt, byte teamId, bool enemyKilledThisTick)
    {
        if (Run.IsActive == 0) return;
        for (int i = 1; i < _mutatorIcdSec.Length; i++)
            if (_mutatorIcdSec[i] > 0f) _mutatorIcdSec[i] = MathF.Max(0f, _mutatorIcdSec[i] - dt);

        if (enemyKilledThisTick)
        {
            Run.MutatorKillCounter++;
            if (HasMutator(GauntletMutatorId.RM_18_AutoScrapRecycler, out bool upg18))
            {
                Run.Gold += (ushort)(upg18 ? 3 : 2);
                if ((Run.MutatorKillCounter % 5) == 0) Run.Scrap += 1;
            }
            if (HasMutator(GauntletMutatorId.RM_02_BloodEnergy, out bool upg02) &&
                (Run.MutatorKillCounter % 5) == 0 && _mutatorIcdSec[2] <= 0f)
            {
                _mutatorIcdSec[2] = 1.5f;
                for (int c = 0; c < world.Commanders.Store.CommanderCount; c++)
                {
                    if (world.Commanders.Store.Commanders[c].Active != 0 && world.Commanders.Store.Commanders[c].TeamId == teamId)
                        world.Commanders.Store.Commanders[c].Energy = MathF.Min(100f, world.Commanders.Store.Commanders[c].Energy + (upg02 ? 12f : 8f));
                }
            }
            if (HasMutator(GauntletMutatorId.RM_25_BloodBattleMeteor, out bool upg25) &&
                (Run.MutatorKillCounter % (upg25 ? 7 : 10)) == 0 && _mutatorIcdSec[25] <= 0f)
            {
                _mutatorIcdSec[25] = 4.0f;
                world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, 0f, 0f, 0f, 0f, 96f, teamId, 0.7f));
            }
        }
    }

    /// <summary>
    /// Watchlist #1 Economic Firewall:
    /// ONLY unlocks Account Emblems / Skins &amp; Codex Blueprint Pool flags (BP07, BP08) in DynastyVaultData.
    /// NEVER grants Crowns, Gold, Alloy, RelicShards, GloryTokens, RelicCores, or Items to Campaign saves.
    /// </summary>
    public void CommitAccountMetaRewards(DynastyVaultData vault)
    {
        if (Run.ActIndex >= 2 || Run.Completed != 0)
            vault.UnlockedAccountEmblemsMask |= 1u << 0; // Silver Rune Titan Skin + 4 Frames
        if (Run.Completed != 0)
        {
            vault.UnlockedAccountEmblemsMask |= 1u << 1; // Starter Hero Skin
            vault.UnlockedCodexPoolMask |= 1u << 7;      // BP07 Sky-Spear Tesla Pool Unlock
            if (Run.HeatLevel >= 3)
            {
                vault.UnlockedCodexPoolMask |= 1u << 8;  // BP08 Runic Winter Hearth Pool Unlock
                vault.UnlockedAccountEmblemsMask |= 1u << 2;
            }
            if (Run.HeatLevel >= 5) vault.UnlockedAccountEmblemsMask |= 1u << 3;
            if (Run.HeatLevel >= 8) vault.UnlockedAccountEmblemsMask |= 1u << 4;
            if (Run.HeatLevel >= vault.MaxGauntletHeatCleared)
                vault.MaxGauntletHeatCleared = Math.Min((byte)10, Math.Max(vault.MaxGauntletHeatCleared, Run.HeatLevel));
            DynastyVaultStore.Save(vault);
        }
    }

    public unsafe void ExportState(BinaryWriter bw)
    {
        bw.Write(Run.IsActive);
        if (Run.IsActive == 0) return;
        bw.Write(Run.RunSeed);
        bw.Write(Run.IsWeeklySeed);
        bw.Write(Run.HeatLevel);
        bw.Write(Run.ActIndex);
        bw.Write(Run.NodeIndex);
        bw.Write(Run.FactionId);
        bw.Write(Run.TitanId);
        bw.Write(Run.GenerateGauntletRailLoop);
        bw.Write(Run.MutatorCount);
        bw.Write(Run.NextNodeHungryDebuff);
        bw.Write(Run.Completed);
        bw.Write(Run.Defeated);
        bw.Write(Run.TitanHpPctX100);
        bw.Write(Run.Gold);
        bw.Write(Run.Scrap);
        bw.Write(Run.Rations);
        bw.Write(Run.SupplyCap);
        bw.Write(Run.FreeReinforceSupply);
        bw.Write(Run.ElapsedMinutes);
        bw.Write(Run.FinalScore);
        bw.Write(Run.MutatorKillCounter);
        for (int i = 0; i < 8; i++) bw.Write(Run.MutatorIds[i]);
        for (int i = 0; i < 12; i++) bw.Write(Run.DeckModuleIds[i]);
        for (int i = 0; i < 16; i++)
        {
            bw.Write(Run.CarryUnitTypeIds[i]);
            bw.Write(Run.CarryUnitCounts[i]);
            bw.Write(Run.CarryUnitVetLevels[i]);
        }
        for (int i = 0; i < _mutatorIcdSec.Length; i++) bw.Write(_mutatorIcdSec[i]);
    }

    public unsafe void ImportState(BinaryReader br)
    {
        Reset();
        byte active = br.ReadByte();
        if (active == 0) return;
        Run.IsActive = 1;
        Run.RunSeed = br.ReadUInt64();
        Run.IsWeeklySeed = br.ReadByte();
        Run.HeatLevel = br.ReadByte();
        Run.ActIndex = br.ReadByte();
        Run.NodeIndex = br.ReadByte();
        Run.FactionId = br.ReadByte();
        Run.TitanId = br.ReadByte();
        Run.GenerateGauntletRailLoop = br.ReadByte();
        Run.MutatorCount = br.ReadByte();
        Run.NextNodeHungryDebuff = br.ReadByte();
        Run.Completed = br.ReadByte();
        Run.Defeated = br.ReadByte();
        Run.TitanHpPctX100 = br.ReadUInt16();
        Run.Gold = br.ReadUInt16();
        Run.Scrap = br.ReadUInt16();
        Run.Rations = br.ReadUInt16();
        Run.SupplyCap = br.ReadByte();
        Run.FreeReinforceSupply = br.ReadByte();
        Run.ElapsedMinutes = br.ReadUInt16();
        Run.FinalScore = br.ReadUInt32();
        Run.MutatorKillCounter = br.ReadByte();
        for (int i = 0; i < 8; i++) Run.MutatorIds[i] = br.ReadByte();
        for (int i = 0; i < 12; i++) Run.DeckModuleIds[i] = br.ReadByte();
        for (int i = 0; i < 16; i++)
        {
            Run.CarryUnitTypeIds[i] = br.ReadUInt16();
            Run.CarryUnitCounts[i] = br.ReadByte();
            Run.CarryUnitVetLevels[i] = br.ReadByte();
        }
        for (int i = 0; i < _mutatorIcdSec.Length; i++) _mutatorIcdSec[i] = br.ReadSingle();
    }
}
