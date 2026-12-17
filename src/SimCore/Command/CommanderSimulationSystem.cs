using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Command;

/// <summary>
/// Deterministic 30Hz zero-allocation simulation for Chibi Commanders (Vaelen, Lyra, Mira &amp; Officers),
/// Aura Broadcast, Standing Orders, 3-Tier ControlLockFlags, Q/W/E Skills, and Governors.
/// </summary>
public sealed partial class CommanderSimulationSystem
{
    public const int MaxPendingDispatches = 16;
    public const int MaxPendingTelegraphs = 16;
    public const int MaxFieldOfficersPerTeam = 8;

    public CommanderStore Store { get; } = new();
    public readonly PendingCommandDispatch[] PendingDispatches = new PendingCommandDispatch[MaxPendingDispatches];
    private readonly PendingSkillTelegraph[] _telegraphs = new PendingSkillTelegraph[MaxPendingTelegraphs];
    private readonly float[] _teamLastCommissionSec = new float[EconomyAndBuildSystem.MaxTeams];

    public int PendingDispatchCount { get; private set; }
    public float SimTimeSec { get; private set; }

    private struct PendingSkillTelegraph
    {
        public byte Active;
        public byte TeamId;
        public short CommanderId;
        public CommanderArchetype Archetype;
        public float TargetX;
        public float TargetY;
        public float DelayLeftSec;
    }

    public void Reset()
    {
        Store.Clear();
        Array.Clear(PendingDispatches);
        Array.Clear(_telegraphs);
        Array.Clear(_teamLastCommissionSec);
        PendingDispatchCount = 0;
        SimTimeSec = 0f;
    }

    public int DrainPendingDispatches(Span<PendingCommandDispatch> dest)
    {
        int n = Math.Min(PendingDispatchCount, dest.Length);
        for (int i = 0; i < n; i++)
            dest[i] = PendingDispatches[i];
        if (n < PendingDispatchCount)
        {
            for (int i = n; i < PendingDispatchCount; i++)
                PendingDispatches[i - n] = PendingDispatches[i];
            PendingDispatchCount -= n;
        }
        else
        {
            PendingDispatchCount = 0;
        }
        return n;
    }

    private void PushDispatch(PendingCommandDispatchKind kind, short cmdId, short targetId, float wx, float wy)
    {
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++)
                PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingCommandDispatch
        {
            Kind = kind,
            CommanderId = cmdId,
            TargetId = targetId,
            WorldX = wx,
            WorldY = wy
        };
    }

    public int SpawnHeroCommander(
        SimWorld world,
        byte teamId,
        CommanderArchetype archetype,
        float wx,
        float wy,
        bool createCorps = true,
        byte level = 1,
        byte starRank = 1)
    {
        CommanderRace race = archetype switch
        {
            CommanderArchetype.Lyra => CommanderRace.SylvanElf,
            CommanderArchetype.Mira => CommanderRace.IronDwarf,
            _ => CommanderRace.Human
        };
        float maxHp = archetype switch
        {
            CommanderArchetype.Vaelen => 820f,
            CommanderArchetype.Lyra => 640f,
            CommanderArchetype.Mira => 760f,
            _ => 540f
        };
        float speed = archetype switch
        {
            CommanderArchetype.Lyra => 58f,
            CommanderArchetype.Mira => 48f,
            _ => 52f
        };
        maxHp *= 1f + (level - 1) * 0.018f;

        ColonySimulationSystem.ClampPointOutsideObstacles(world, world.Colony.Settlements, ref wx, ref wy, 10f);
        UnitHandle uh = world.Store.Spawn(wx, wy, teamId, MovementType.Land, maxSpeed: speed, turnRate: 7.5f, radius: 11f, maxHp: maxHp, typeId: 0, isBuilding: false);
        if (!uh.IsValid) return -1;

        world.Store.CustomFlags[uh.Index] |= UnitStore.CustomFlagCommander;
        world.Store.SightRange[uh.Index] = 18f;
        int cmdSalt = Store.CommanderCount * 131 + (int)archetype * 37 + teamId * 17;
        Actors.ActorProgressionSystem.InitCommander(world.Actors, world.Store, uh.Index, archetype, level, world.MatchSeed, world.TickNumber, cmdSalt);
        world.Store.AttackRange[uh.Index] = world.Actors.UnitProfiles[uh.Index].ClassEnum switch
        {
            RealmData.ClassId.PhapSu => 90f,
            RealmData.ClassId.CungThu => 100f,
            _ => 42f
        };

        var slot = new CommanderSlot
        {
            Active = 1,
            TeamId = teamId,
            Archetype = archetype,
            Race = race,
            RoleMode = CommanderRoleMode.Field,
            Tier = CommandTier.Marshal,
            IsFieldOfficer = (byte)(archetype == CommanderArchetype.FieldOfficer ? 1 : 0),
            Level = level,
            StarRank = starRank,
            Dir5 = 4,
            FlipX = 0,
            AnimFrame = 0,
            UnitSlot = (short)uh.Index,
            UnitGen = uh.Generation,
            AssignedSettlementId = -1,
            CorpsId = -1,
            PrimaryStance = StandingOrderStance.SectorSweep,
            AutoToggles = StandingOrderFlags.AutoUpkeep | StandingOrderFlags.CivicCare | StandingOrderFlags.FormationSync,
            PosX = wx,
            PosY = wy,
            Hp = maxHp,
            MaxHp = maxHp,
            Xp = 0f,
            Energy = 65f,
            Loyalty = 85f,
            BudgetCapRatio = 0.25f,
            PatrolX = wx,
            PatrolY = wy,
            PatrolRadius = 420f
        };

        int cmdId = Store.AddCommander(in slot);
        if (cmdId < 0)
        {
            world.Store.Despawn(uh);
            return -1;
        }

        if (createCorps)
        {
            // Legacy parameter preserved for caller compatibility; Corps grouping removed.
        }
        return cmdId;
    }

    public void BootstrapDefaultCommanders(SimWorld world, int playerTeam)
    {
        if (world.CurrentMap == null) return;
        float cx = world.CurrentMap.WorldWidth * 0.5f;
        float cy = world.CurrentMap.WorldHeight * 0.5f;
        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (ss.Active[sid] && ss.OwnerTeam[sid] == playerTeam)
            {
                cx = ss.PosX[sid];
                cy = ss.PosY[sid];
                break;
            }
        }

        int cVaelen = SpawnHeroCommander(world, (byte)playerTeam, CommanderArchetype.Vaelen, cx - 54f, cy + 56f, createCorps: false);
        int cLyra = SpawnHeroCommander(world, (byte)playerTeam, CommanderArchetype.Lyra, cx, cy + 62f, createCorps: false);
        int cMira = SpawnHeroCommander(world, (byte)playerTeam, CommanderArchetype.Mira, cx + 56f, cy + 54f, createCorps: false);

        if (cVaelen >= 0) Store.SetCabinetCommander(playerTeam, RoyalCabinetRole.GrandMarshal, (short)cVaelen);
        if (cMira >= 0) Store.SetCabinetCommander(playerTeam, RoyalCabinetRole.HighTreasurer, (short)cMira);
        if (cLyra >= 0) Store.SetCabinetCommander(playerTeam, RoyalCabinetRole.HighPriest, (short)cLyra);
    }

    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f) return;
        SimTimeSec += dt;
        long tick = world.TickNumber;

        StepPendingTelegraphs(world, dt);

        UnitStore us = world.Store;
        for (int i = 0; i < Store.CommanderCount; i++)
        {
            ref var c = ref Store.Commanders[i];
            if (c.Active == 0) continue;

            // Cooldowns & Energy regen (3.5/s, +15% if Loyalty >= 80, +Soft-Capped Gear EnergyRegen)
            float energyMult = c.Loyalty >= 80f ? 1.15f : 1.0f;
            var gearSt = world.Empire.ComputeCommanderSoftCappedStats(world, i);
            energyMult += gearSt.EnergyRegenMult;
            if (c.RoleMode != CommanderRoleMode.Wounded && c.RoleMode != CommanderRoleMode.OnStrike)
                c.Energy = MathF.Min(100f, c.Energy + 3.5f * energyMult * dt);

            if (c.SkillQCdSec > 0f) c.SkillQCdSec = MathF.Max(0f, c.SkillQCdSec - dt);
            if (c.SkillWCdSec > 0f) c.SkillWCdSec = MathF.Max(0f, c.SkillWCdSec - dt);
            if (c.SkillECdSec > 0f) c.SkillECdSec = MathF.Max(0f, c.SkillECdSec - dt);
            if (c.AttackCdSec > 0f) c.AttackCdSec = MathF.Max(0f, c.AttackCdSec - dt);
            if (c.SkillCastAnimTicks > 0) c.SkillCastAnimTicks--;

            // Wounded Medevac recovery
            if (c.RoleMode == CommanderRoleMode.Wounded)
            {
                c.WoundedTimerSec -= dt;
                if (c.WoundedTimerSec <= 0f)
                {
                    c.WoundedTimerSec = 0f;
                    c.RoleMode = c.AssignedSettlementId >= 0 ? CommanderRoleMode.Governor : CommanderRoleMode.Field;
                    c.Hp = c.MaxHp * 0.65f;
                    if (c.UnitSlot >= 0 && us.IsAlive(new UnitHandle(c.UnitSlot, c.UnitGen)))
                    {
                        us.Flags[c.UnitSlot] &= ~UnitFlags.Dead;
                        us.Hp[c.UnitSlot] = c.Hp;
                    }
                }
                continue;
            }

            // Sync position/facing/HP with UnitStore backing slot
            if (c.UnitSlot >= 0 && us.IsAlive(new UnitHandle(c.UnitSlot, c.UnitGen)))
            {
                int s = c.UnitSlot;
                c.PosX = us.PosX[s];
                c.PosY = us.PosY[s];
                c.Hp = us.Hp[s];
                c.MaxHp = us.MaxHp[s];

                float vx = us.VelX[s];
                float vy = us.VelY[s];
                bool moving = (vx * vx + vy * vy) > 9f;
                if (moving)
                {
                    ColonySimulationSystem.ComputeFacing5(vx, vy, out c.Dir5, out c.FlipX);
                    c.AnimTimerSec += dt * 7f;
                    if (c.AnimTimerSec >= 1f)
                    {
                        c.AnimTimerSec -= 1f;
                        c.AnimFrame = (byte)(1 + (c.AnimFrame & 1));
                    }
                }
                else
                {
                    c.AnimFrame = c.SkillCastAnimTicks > 0 ? (byte)3 : (byte)0;
                }

                // Basic commander strike against nearby enemies when idle/attack-moving
                StepCommanderBasicAttack(world, ref c, s);
            }
        }

        // 2Hz Aura broadcast ((tick % 15) == 0)
        if ((tick % 15) == 0)
            StepCommanderAuras(world, tick);

        // 0.5Hz Governor & Marshal autonomousStanding Orders ((tick % 60) == 0)
        if ((tick % 60) == 0)
            StepGovernorsAndMarshals(world);
    }

    private void StepCommanderBasicAttack(SimWorld world, ref CommanderSlot c, int unitSlot)
    {
        if (c.AttackCdSec > 0f || c.RoleMode == CommanderRoleMode.OnStrike) return;
        UnitStore store = world.Store;
        float range = store.AttackRange[unitSlot];
        if (range <= 1f) return;

        Span<int> candidates = stackalloc int[24];
        int n = world.SpatialGrid.QueryRadius(store, c.PosX, c.PosY, range, SpatialHashGrid.PlaneGround, candidates);
        int myAlly = world.Economy.GetTeam(c.TeamId).Alliance;
        int bestTarget = -1;
        float bestD2 = range * range;

        for (int i = 0; i < n; i++)
        {
            int other = candidates[i];
            if (other == unitSlot || (store.Flags[other] & UnitFlags.Dead) != 0) continue;
            if (world.Economy.GetTeam(store.TeamId[other]).Alliance == myAlly) continue;
            float dx = store.PosX[other] - c.PosX;
            float dy = store.PosY[other] - c.PosY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                bestTarget = other;
            }
        }
        if (bestTarget < 0) return;

        c.AttackCdSec = 1.05f;
        c.SkillCastAnimTicks = 8;
        ColonySimulationSystem.ComputeFacing5(store.PosX[bestTarget] - c.PosX, store.PosY[bestTarget] - c.PosY, out c.Dir5, out c.FlipX);

        float dmg = (c.Archetype == CommanderArchetype.Lyra ? 28f : 34f) * (1f + (c.Level - 1) * 0.018f);
        ApplyCommanderDamage(world, bestTarget, dmg, c.TeamId, unitSlot);
        world.Combat.RecentVfx.Add(new VfxEvent(
            c.Archetype == CommanderArchetype.Lyra ? VfxKind.Beam : VfxKind.MuzzleFlash,
            c.PosX, c.PosY, store.PosX[bestTarget], store.PosY[bestTarget],
            14f, c.TeamId, 0.16f));
    }

    internal void ApplyCommanderDamage(SimWorld world, int targetSlot, float dmg, int attackerTeam, int attackerSlot)
    {
        if (world.Registry != null)
        {
            world.Combat.ApplySingleHitForTest(world, world.Registry, targetSlot, dmg, 1f, 1f, attackerTeam, attackerSlot);
            return;
        }
        UnitStore store = world.Store;
        if ((store.Flags[targetSlot] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active) return;
        store.Hp[targetSlot] = MathF.Max(0f, store.Hp[targetSlot] - dmg);
        if (store.Hp[targetSlot] <= 0f)
        {
            if ((store.CustomFlags[targetSlot] & UnitStore.CustomFlagCommander) != 0 && HandleCommanderZeroHp(world, targetSlot))
                return;
            store.Despawn(new UnitHandle(targetSlot, store.Gen[targetSlot]));
        }
    }

    public bool HandleCommanderZeroHp(SimWorld world, int unitSlot)
    {
        if ((uint)unitSlot >= UnitStore.Capacity) return false;
        int cmdId = Store.FindByUnitSlot(unitSlot, world.Store.Gen[unitSlot]);
        if (cmdId < 0) return false;

        ref var c = ref Store.Commanders[cmdId];
        c.RoleMode = CommanderRoleMode.Wounded;
        c.WoundedTimerSec = 180f;
        c.Hp = 1f;
        world.Store.Hp[unitSlot] = 1f;
        world.Store.Order[unitSlot] = OrderType.Stop;

        // Retreat Commander safely to nearest owned Settlement
        var ss = world.Colony.Settlements;
        float bestD2 = float.MaxValue;
        float rx = c.PosX, ry = c.PosY;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != c.TeamId) continue;
            float dx = ss.PosX[sid] - c.PosX;
            float dy = ss.PosY[sid] - c.PosY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                rx = ss.PosX[sid];
                ry = ss.PosY[sid] + 32f;
            }
        }
        world.Store.PosX[unitSlot] = rx;
        world.Store.PosY[unitSlot] = ry;
        c.PosX = rx;
        c.PosY = ry;

        PushDispatch(PendingCommandDispatchKind.CommanderWounded, (short)cmdId, -1, rx, ry);
        return true;
    }

    public void AddCommanderXp(int cmdId, float amount)
    {
        if ((uint)cmdId >= (uint)Store.CommanderCount || amount <= 0f) return;
        ref var c = ref Store.Commanders[cmdId];
        if (c.Active == 0) return;
        byte cap = c.IsFieldOfficer != 0 ? (byte)20 : (byte)30;
        if (c.Level >= cap) return;

        c.Xp += amount;
        while (c.Level < cap)
        {
            float req = 100f * c.Level;
            if (c.Xp < req) break;
            c.Xp -= req;
            c.Level++;
            c.MaxHp *= 1.018f;
            c.Hp = MathF.Min(c.MaxHp, c.Hp + c.MaxHp * 0.05f);
        }
    }

    public bool TryEquipItem(int cmdId, int gearSlot, int itemId)
    {
        if ((uint)cmdId >= (uint)Store.CommanderCount || Store.Commanders[cmdId].Active == 0) return false;
        int maxSlots = Store.Commanders[cmdId].IsFieldOfficer != 0 ? 4 : CommanderStore.GearSlotsPerCommander;
        if ((uint)gearSlot >= (uint)maxSlots) return false;
        Store.EquippedItems[cmdId * CommanderStore.GearSlotsPerCommander + gearSlot] = itemId;
        return true;
    }
}
