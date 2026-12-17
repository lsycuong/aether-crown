using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public sealed partial class AetherKingdomBrain
{
    public void ExportState(BinaryWriter bw, UnitStore store, IReadOnlyDictionary<int, int> slotToIdx)
    {
        bw.Write(GlobalPaused);
        bw.Write(Config.AllowNukes);
        bw.Write(MatchSeed);
        bw.Write(PlayerTeamId);
        bw.Write(Config.EnableLivingDiplomacy);
        bw.Write(WWIntel.MaxTeams);
        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            TeamState st = States[t];
            bw.Write(st.IsAiControlled);
            bw.Write(st.AiDifficulty);
            bw.Write((byte)st.Kind);
            bw.Write((byte)st.Race);
            bw.Write(st.ArchetypeId);
            bw.Write((byte)st.LodTier);
            bw.Write(st.Strategic.PowerPool);
            bw.Write(st.Strategic.FoodStock);
            bw.Write(st.Strategic.AlloyStock);
            bw.Write(st.Strategic.AetherStock);
            bw.Write(st.Strategic.VirtualCorpsCount);
            bw.Write(st.Strategic.SettlementCount);

            bw.Write((byte)st.Goal);
            bw.Write(store.IsAlive(st.GoalTargetUnit) && slotToIdx.TryGetValue(st.GoalTargetUnit.Index, out int gtIdx) ? gtIdx : -1);
            bw.Write(st.GoalUnitTypeId);
            bw.Write(st.GoalCost);
            bw.Write(st.GoalExpireTick);
            bw.Write(st.GoalCooldownUntilTick);
            bw.Write(st.ConsecutiveUpgradeGoals);
            bw.Write(st.LastFabWantedTick);
            bw.Write(st.LastFabPrice);
            bw.Write(st.UpgradeScanCursor);
            bw.Write(st.LandConnectedToEnemy);
            bw.Write(st.HasWaterAccess);
            bw.Write(st.MacroTimer);
            bw.Write(st.ProdTimer);
            bw.Write(st.TacticsTimer);
            bw.Write(st.StrategicTimer);
            bw.Write(st.ConnectivityTimer);
            bw.Write(st.OutpostDefendTimerRw);
            bw.Write(st.EscortTimerRw);
            bw.Write(st.AllyRescueTimerRw);
            bw.Write(st.PatrolTimerRw);
            bw.Write(store.IsAlive(st.PrimaryTarget) && slotToIdx.TryGetValue(st.PrimaryTarget.Index, out int ptIdx) ? ptIdx : -1);
            bw.Write(store.IsAlive(st.SecondaryTarget) && slotToIdx.TryGetValue(st.SecondaryTarget.Index, out int stIdx) ? stIdx : -1);
            bw.Write(st.AttackSquadCounter);
            bw.Write(st.AttackSquadsLaunched);
            bw.Write(st.DefenseSquadCounter);
            bw.Write(st.DefensivePersonality);
            bw.Write(st.RallyTimerSec);
            bw.Write(st.ExpandPoolTimerSec);
            bw.Write(st.ExpandForwardTimerSec);
            bw.Write(st.BatchUpgradeTimerSec);
            bw.Write(st.BatchUpgradeWaitSec);
            bw.Write(st.InitialPoolBasesScanned);
            bw.Write(st.NextBaseZoneId);
            bw.Write(st.BaseExpansionCount);
            bw.Write(st.IsDefeated);
            bw.Write(st.RngState);
            bw.Write(st.LastTransportQueuedTick);
            bw.Write(st.NextSquadId);

            bw.Write(st.BaseZones.Count);
            foreach (BaseZone bz in st.BaseZones)
            {
                bw.Write(bz.ZoneId);
                bw.Write((byte)bz.Kind);
                bw.Write((byte)bz.Stage);
                bw.Write(bz.X);
                bw.Write(bz.Y);
                bw.Write(bz.Radius);
                bw.Write(bz.Destroyed);
                bw.Write(bz.UnderAttack);
                bw.Write(bz.UnderAttackSec);
                bw.Write(bz.HasFactory);
                bw.Write(bz.EverHadFactory);
                bw.Write(bz.BuildTimerSec);
                bw.Write(bz.TransferTimerSec);
                bw.Write(bz.BuilderCheckTimerSec);
                bw.Write(bz.DefendTimerSec);
                bw.Write(bz.EmptyAbandonTimerSec);
                bw.Write(bz.PromoteTimerSec);
                bw.Write(bz.ProductionCharge);
                bw.Write(bz.CreatedTick);
                bw.Write(bz.LastRallyTick);
            }

            bw.Write(st.Squads.Count);
            foreach (AiSquad sq in st.Squads)
            {
                bw.Write(sq.Id);
                bw.Write((byte)sq.Domain);
                bw.Write((byte)sq.State);
                bw.Write(sq.IsDefense);
                bw.Write(sq.IsNaval);
                bw.Write(sq.Launched);
                bw.Write(sq.StagingActive);
                bw.Write(sq.StagingSpotPicked);
                bw.Write(sq.DesiredSize);
                bw.Write(sq.AnchorBaseZoneId);
                bw.Write(store.IsAlive(sq.TargetUnit) && slotToIdx.TryGetValue(sq.TargetUnit.Index, out int tuIdx) ? tuIdx : -1);
                bw.Write(sq.StagingX);
                bw.Write(sq.StagingY);
                bw.Write(sq.TargetX);
                bw.Write(sq.TargetY);
                bw.Write(sq.CreatedTick);
                bw.Write(sq.LastProgressTick);
                bw.Write(sq.LastCenterX);
                bw.Write(sq.LastCenterY);
                bw.Write(sq.GatherTimerRw);
                bw.Write(sq.LaunchDelayRw);
                bw.Write(sq.ReissueTimerRw);
                bw.Write(sq.StagingRetryRw);
                bw.Write(sq.StagingTimeoutRw);
                bw.Write(sq.ActiveAgeRw);
                bw.Write(sq.DefendTimerRw);
                bw.Write(store.IsAlive(sq.Transport) && slotToIdx.TryGetValue(sq.Transport.Index, out int trIdx) ? trIdx : -1);
                bw.Write(sq.TransportDispatched);

                bw.Write(sq.Members.Count);
                foreach (UnitHandle mh in sq.Members)
                {
                    bw.Write(store.IsAlive(mh) && slotToIdx.TryGetValue(mh.Index, out int mIdx) ? mIdx : -1);
                }
            }
        }

        Diplomacy.ExportState(bw);
        Espionage.ExportState(bw);
    }

    public void ImportState(BinaryReader br, UnitHandle[] spawnedHandles)
    {
        GlobalPaused = br.ReadBoolean();
        Config.AllowNukes = br.ReadBoolean();
        MatchSeed = br.ReadInt32();
        PlayerTeamId = br.ReadInt32();
        Config.EnableLivingDiplomacy = br.ReadBoolean();
        int maxT = br.ReadInt32();
        for (int t = 0; t < maxT; t++)
        {
            bool isAi = br.ReadBoolean();
            int diff = br.ReadInt32();
            var kind = (FactionKind)br.ReadByte();
            var race = (KingdomRace)br.ReadByte();
            byte archId = br.ReadByte();
            var lod = (SimLodTier)br.ReadByte();
            float pPool = br.ReadSingle();
            float fStock = br.ReadSingle();
            float aStock = br.ReadSingle();
            float aeStock = br.ReadSingle();
            ushort vCorps = br.ReadUInt16();
            ushort sCount = br.ReadUInt16();

            var goal = (GoalKind)br.ReadByte();
            int gtIdx = br.ReadInt32();
            ushort goalType = br.ReadUInt16();
            float goalCost = br.ReadSingle();
            long goalExp = br.ReadInt64();
            long goalCooldown = br.ReadInt64();
            int consecUpg = br.ReadInt32();
            long lastFabTick = br.ReadInt64();
            int lastFabPrice = br.ReadInt32();
            int upgCursor = br.ReadInt32();
            bool landConn = br.ReadBoolean();
            bool waterAcc = br.ReadBoolean();
            float macroT = br.ReadSingle();
            float prodT = br.ReadSingle();
            float tacT = br.ReadSingle();
            float stratT = br.ReadSingle();
            float connT = br.ReadSingle();
            float outpT = br.ReadSingle();
            float escT = br.ReadSingle();
            float allyT = br.ReadSingle();
            float patT = br.ReadSingle();
            int ptIdx = br.ReadInt32();
            int stIdx = br.ReadInt32();
            int atkCnt = br.ReadInt32();
            int atkLaunchCnt = br.ReadInt32();
            int defCnt = br.ReadInt32();
            bool defPers = br.ReadBoolean();
            float rallySec = br.ReadSingle();
            float expPoolSec = br.ReadSingle();
            float expFwdSec = br.ReadSingle();
            float batchUpgSec = br.ReadSingle();
            float batchWaitSec = br.ReadSingle();
            bool initPools = br.ReadBoolean();
            int nextBzId = br.ReadInt32();
            int expCount = br.ReadInt32();
            bool defeated = br.ReadBoolean();
            ulong rngState = br.ReadUInt64();
            long lastTransTick = br.ReadInt64();
            int nextSqId = br.ReadInt32();

            int bzCount = br.ReadInt32();
            var bzs = new List<BaseZone>(bzCount);
            for (int b = 0; b < bzCount; b++)
            {
                bzs.Add(new BaseZone
                {
                    ZoneId = br.ReadInt32(),
                    Kind = (BaseZoneKind)br.ReadByte(),
                    Stage = (BaseZoneStage)br.ReadByte(),
                    X = br.ReadSingle(),
                    Y = br.ReadSingle(),
                    Radius = br.ReadSingle(),
                    Destroyed = br.ReadBoolean(),
                    UnderAttack = br.ReadBoolean(),
                    UnderAttackSec = br.ReadSingle(),
                    HasFactory = br.ReadBoolean(),
                    EverHadFactory = br.ReadBoolean(),
                    BuildTimerSec = br.ReadSingle(),
                    TransferTimerSec = br.ReadSingle(),
                    BuilderCheckTimerSec = br.ReadSingle(),
                    DefendTimerSec = br.ReadSingle(),
                    EmptyAbandonTimerSec = br.ReadSingle(),
                    PromoteTimerSec = br.ReadSingle(),
                    ProductionCharge = br.ReadSingle(),
                    CreatedTick = br.ReadInt64(),
                    LastRallyTick = br.ReadInt64()
                });
            }

            int sqCount = br.ReadInt32();
            var sqs = new List<AiSquad>(sqCount);
            for (int s = 0; s < sqCount; s++)
            {
                var sq = new AiSquad
                {
                    Id = br.ReadInt32(),
                    Domain = (SquadDomain)br.ReadByte(),
                    State = (SquadState)br.ReadByte(),
                    IsDefense = br.ReadBoolean(),
                    IsNaval = br.ReadBoolean(),
                    Launched = br.ReadBoolean(),
                    StagingActive = br.ReadBoolean(),
                    StagingSpotPicked = br.ReadBoolean(),
                    DesiredSize = br.ReadInt32(),
                    AnchorBaseZoneId = br.ReadInt32(),
                    TargetUnit = ReadHandle(br.ReadInt32(), spawnedHandles),
                    StagingX = br.ReadSingle(),
                    StagingY = br.ReadSingle(),
                    TargetX = br.ReadSingle(),
                    TargetY = br.ReadSingle(),
                    CreatedTick = br.ReadInt64(),
                    LastProgressTick = br.ReadInt64(),
                    LastCenterX = br.ReadSingle(),
                    LastCenterY = br.ReadSingle(),
                    GatherTimerRw = br.ReadSingle(),
                    LaunchDelayRw = br.ReadSingle(),
                    ReissueTimerRw = br.ReadSingle(),
                    StagingRetryRw = br.ReadSingle(),
                    StagingTimeoutRw = br.ReadSingle(),
                    ActiveAgeRw = br.ReadSingle(),
                    DefendTimerRw = br.ReadSingle(),
                };
                int trIdx = br.ReadInt32();
                sq.Transport = (uint)trIdx < (uint)spawnedHandles.Length ? spawnedHandles[trIdx] : UnitHandle.Invalid;
                sq.TransportDispatched = br.ReadBoolean();
                int memCount = br.ReadInt32();
                for (int m = 0; m < memCount; m++)
                {
                    int mIdx = br.ReadInt32();
                    if ((uint)mIdx < (uint)spawnedHandles.Length && spawnedHandles[mIdx].IsValid)
                        sq.Members.Add(spawnedHandles[mIdx]);
                }
                sqs.Add(sq);
            }

            if (t < States.Length)
            {
                TeamState st = States[t];
                st.IsAiControlled = isAi;
                st.AiDifficulty = diff;
                st.Kind = kind;
                st.Race = race;
                st.ArchetypeId = archId;
                st.Personality = KingdomCatalog.Archetypes[archId % KingdomCatalog.Archetypes.Length].Personality;
                st.VassalBonus = KingdomCatalog.Archetypes[archId % KingdomCatalog.Archetypes.Length].VassalBonus;
                st.LodTier = lod;
                st.Strategic = new StrategicKingdomState
                {
                    PowerPool = pPool,
                    FoodStock = fStock,
                    AlloyStock = aStock,
                    AetherStock = aeStock,
                    VirtualCorpsCount = vCorps,
                    SettlementCount = sCount
                };

                st.Goal = goal;
                st.GoalTargetUnit = (uint)gtIdx < (uint)spawnedHandles.Length ? spawnedHandles[gtIdx] : UnitHandle.Invalid;
                st.GoalUnitTypeId = goalType;
                st.GoalCost = goalCost;
                st.GoalExpireTick = goalExp;
                st.GoalCooldownUntilTick = goalCooldown;
                st.ConsecutiveUpgradeGoals = consecUpg;
                st.LastFabWantedTick = lastFabTick;
                st.LastFabPrice = lastFabPrice;
                st.UpgradeScanCursor = upgCursor;
                st.LandConnectedToEnemy = landConn;
                st.HasWaterAccess = waterAcc;
                st.MacroTimer = macroT;
                st.ProdTimer = prodT;
                st.TacticsTimer = tacT;
                st.StrategicTimer = stratT;
                st.ConnectivityTimer = connT;
                st.OutpostDefendTimerRw = outpT;
                st.EscortTimerRw = escT;
                st.AllyRescueTimerRw = allyT;
                st.PatrolTimerRw = patT;
                st.PrimaryTarget = ReadHandle(ptIdx, spawnedHandles);
                st.SecondaryTarget = ReadHandle(stIdx, spawnedHandles);
                st.AttackSquadCounter = atkCnt;
                st.AttackSquadsLaunched = atkLaunchCnt;
                st.DefenseSquadCounter = defCnt;
                st.DefensivePersonality = defPers;
                st.RallyTimerSec = rallySec;
                st.ExpandPoolTimerSec = expPoolSec;
                st.ExpandForwardTimerSec = expFwdSec;
                st.BatchUpgradeTimerSec = batchUpgSec;
                st.BatchUpgradeWaitSec = batchWaitSec;
                st.InitialPoolBasesScanned = initPools;
                st.NextBaseZoneId = nextBzId;
                st.BaseExpansionCount = expCount;
                st.IsDefeated = defeated;
                st.RngState = rngState == 0 ? 1UL : rngState;
                st.LastTransportQueuedTick = lastTransTick;
                st.NextSquadId = nextSqId;
                st.BaseZones.Clear();
                st.BaseZones.AddRange(bzs);
                st.Squads.Clear();
                st.Squads.AddRange(sqs);
            }
        }

        Diplomacy.ImportState(br);
        Espionage.ImportState(br);
    }

    private static UnitHandle ReadHandle(int idx, UnitHandle[] spawnedHandles)
        => (uint)idx < (uint)spawnedHandles.Length ? spawnedHandles[idx] : UnitHandle.Invalid;
}
