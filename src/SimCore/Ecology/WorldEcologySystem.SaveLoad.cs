using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Combat;

namespace AetherCrown.SimCore.Ecology;

public sealed partial class WorldEcologySystem
{
    public void ExportState(BinaryWriter bw)
    {
        bw.Write(UseOriginalBossStats);
        bw.Write(MonsterKillsTotal);
        bw.Write(BossKillsTotal);
        bw.Write(BloodEclipseWavesSpawned);
        bw.Write(_lastEclipseCycleId);
        bw.Write(_rngState);

        bw.Write(Monsters.ActiveCount);
        for (int i = 0; i < Monsters.ActiveCount; i++)
        {
            int s = Monsters.ActiveSlots[i];
            bw.Write(Monsters.TemplateId[s]);
            bw.Write(Monsters.SpawnX[s]);
            bw.Write(Monsters.SpawnY[s]);
            bw.Write(Monsters.PosX[s]);
            bw.Write(Monsters.PosY[s]);
            bw.Write(Monsters.Facing[s]);
            bw.Write(Monsters.ZoneId[s]);
            bw.Write(Monsters.RingTier[s]);
            bw.Write(Monsters.Element[s]);
            bw.Write(Monsters.IsEliteVariant[s]);
            bw.Write((byte)Monsters.State[s]);
            bw.Write(Monsters.Hp[s]);
            bw.Write(Monsters.RespawnTimerSec[s]);
        }

        bw.Write(Npcs.ActiveCount);
        for (int i = 0; i < Npcs.ActiveCount; i++)
        {
            int s = Npcs.ActiveSlots[i];
            bw.Write(Npcs.TemplateId[s]);
            bw.Write(Npcs.PosX[s]);
            bw.Write(Npcs.PosY[s]);
            bw.Write(Npcs.ZoneId[s]);
            bw.Write(Npcs.SettlementId[s]);
            bw.Write((byte)Npcs.QuestBadge[s]);
        }
    }

    public void ImportState(BinaryReader br, SimWorld world)
        => ImportStateInternal(br, world, null, null);

    internal void ImportStateInternal(
        BinaryReader br,
        SimWorld world,
        List<int>? spawnedMonsterSlotsOut,
        List<int>? spawnedNpcSlotsOut)
    {
        Monsters.Clear();
        Npcs.Clear();
        Carcasses.Clear();

        UseOriginalBossStats = br.ReadBoolean();
        MonsterKillsTotal = br.ReadInt64();
        BossKillsTotal = br.ReadInt32();
        BloodEclipseWavesSpawned = br.ReadInt32();
        _lastEclipseCycleId = br.ReadInt32();
        _rngState = br.ReadUInt32();

        RealmMasterCatalog? catalog = world.Actors.Catalog;

        int mCount = br.ReadInt32();
        for (int i = 0; i < mCount; i++)
        {
            short tplId = br.ReadInt16();
            float sx = br.ReadSingle();
            float sy = br.ReadSingle();
            float px = br.ReadSingle();
            float py = br.ReadSingle();
            float facing = br.ReadSingle();
            byte zoneId = br.ReadByte();
            byte ringTier = br.ReadByte();
            byte elem = br.ReadByte();
            byte elite = br.ReadByte();
            var state = (MonsterState)br.ReadByte();
            double hp = br.ReadDouble();
            float respawn = br.ReadSingle();

            MonsterTemplate? tpl = catalog?.GetMonster(tplId);
            if (tpl == null)
            {
                spawnedMonsterSlotsOut?.Add(-1);
                continue;
            }
            int slot = Monsters.Spawn(tpl, sx, sy, zoneId, ringTier, UseOriginalBossStats, facing, elem);
            if (slot < 0)
            {
                spawnedMonsterSlotsOut?.Add(-1);
                continue;
            }

            Monsters.PosX[slot] = px;
            Monsters.PosY[slot] = py;
            Monsters.IsEliteVariant[slot] = elite;
            Monsters.State[slot] = state;
            Monsters.Hp[slot] = hp;
            Monsters.RespawnTimerSec[slot] = respawn;
            if (state == MonsterState.Dead && Monsters.AliveCount > 0)
                Monsters.AliveCount--;
            spawnedMonsterSlotsOut?.Add(slot);
        }

        int nCount = br.ReadInt32();
        for (int i = 0; i < nCount; i++)
        {
            short tplId = br.ReadInt16();
            float px = br.ReadSingle();
            float py = br.ReadSingle();
            byte zoneId = br.ReadByte();
            short sid = br.ReadInt16();
            var badge = (NpcQuestStatus)br.ReadByte();

            NpcTemplate? tpl = catalog?.GetNpc(tplId);
            if (tpl == null)
            {
                spawnedNpcSlotsOut?.Add(-1);
                continue;
            }
            int nSlot = Npcs.Spawn(tpl, px, py, zoneId, sid, badge, applyCenterOffset: false);
            if (nSlot >= 0 && tpl.IsZoneChanger && tpl.BlockWidthTiles > 0 && tpl.BlockHeightTiles > 0 && world.CurrentMap != null)
            {
                RwTmxMap map = world.CurrentMap;
                int bestTx = (int)MathF.Round((px - 12f) / map.TileWidth);
                int bestTy = (int)MathF.Floor(py / map.TileHeight);
                int bw = Math.Clamp(tpl.BlockWidthTiles, 1, 2);
                int bh = Math.Clamp(tpl.BlockHeightTiles, 1, 2);
                int minTx = Math.Clamp(bestTx, 1, map.Width - bw - 1);
                int minTy = Math.Clamp(bestTy - bh + 1, 1, map.Height - bh - 1);
                world.Pathing.SetBuildingFootprint(minTx, minTy, bw, bh, blocked: true);
            }
            spawnedNpcSlotsOut?.Add(nSlot);
        }

        Monsters.Grid.Rebuild(Monsters);
    }

    internal void ExportV15Details(
        BinaryWriter bw,
        SimWorld world,
        IReadOnlyDictionary<int, int> unitSlotToIdx,
        IReadOnlyDictionary<int, int> monsterSlotToIdx)
    {
        bw.Write(Monsters.ActiveCount);
        for (int i = 0; i < Monsters.ActiveCount; i++)
        {
            int s = Monsters.ActiveSlots[i];
            bw.Write(Monsters.Gen[s]);
            bw.Write(Monsters.IsBoss[s]);
            bw.Write(Monsters.Level[s]);
            bw.Write(Monsters.MaxHp[s]);
            bw.Write(Monsters.Attack[s]);
            bw.Write(Monsters.Defense[s]);
            bw.Write(Monsters.MagicDefense[s]);
            bw.Write(Monsters.CritChancePct[s]);
            bw.Write(Monsters.DodgeChancePct[s]);
            bw.Write(Monsters.ArmorPiercePct[s]);
            bw.Write(Monsters.MoveSpeed[s]);
            bw.Write(Monsters.AggroRange[s]);
            bw.Write(Monsters.AttackRange[s]);
            bw.Write(Monsters.LeashRange[s]);
            bw.Write(Monsters.PatrolRadius[s]);
            bw.Write(Monsters.AttackCooldownSec[s]);
            bw.Write(Monsters.RespawnSec[s]);
            bw.Write(Monsters.StateTimerSec[s]);
            bw.Write(Monsters.AttackCooldownTimerSec[s]);
            bw.Write(Monsters.HurtTimerSec[s]);
            bw.Write(Monsters.HitFlashTimerSec[s]);
            bw.Write(Monsters.AnimTimeSec[s]);
            bw.Write(Monsters.RoamTargetX[s]);
            bw.Write(Monsters.RoamTargetY[s]);
            bw.Write(Monsters.KnockZ[s]);
            bw.Write(Monsters.KnockDz[s]);
            bw.Write(Monsters.IsSuspendedAirborne[s]);

            ActorSaveCodec.WriteActorRef(bw, world, Monsters.TargetActorIndex[s], Monsters.TargetGen[s], unitSlotToIdx, monsterSlotToIdx);
            ActorSaveCodec.WriteActorRef(bw, world, Monsters.LastAttackerActorIndex[s], Monsters.LastAttackerGen[s], unitSlotToIdx, monsterSlotToIdx);
            bw.Write(Monsters.LastAttackerTeam[s]);
            ActorSaveCodec.WriteActorRef(bw, world, Monsters.SecondAttackerActorIndex[s], Monsters.SecondAttackerGen[s], unitSlotToIdx, monsterSlotToIdx);
            bw.Write(Monsters.PrimaryDamageDealt[s]);
            bw.Write(Monsters.SecondDamageDealt[s]);
        }

        bw.Write(Npcs.ActiveCount);
        for (int i = 0; i < Npcs.ActiveCount; i++)
        {
            int s = Npcs.ActiveSlots[i];
            bw.Write(Npcs.AnimTimeSec[s]);
            bw.Write(Npcs.InteractRadius[s]);
        }

        ExportCarcasses(bw);
    }

    public void ExportCarcasses(BinaryWriter bw)
    {
        bw.Write(Carcasses.ActiveCount);
        for (int i = 0; i < Carcasses.ActiveCount; i++)
        {
            int s = Carcasses.ActiveSlots[i];
            bw.Write(Carcasses.Gen[s]);
            bw.Write(Carcasses.SourceTemplateId[s]);
            bw.Write(Carcasses.Level[s]);
            bw.Write(Carcasses.IsBoss[s]);
            bw.Write((byte)Carcasses.Stage[s]);
            bw.Write(Carcasses.PosX[s]);
            bw.Write(Carcasses.PosY[s]);
            bw.Write(Carcasses.MeatRemaining[s]);
            bw.Write(Carcasses.MeatMax[s]);
            bw.Write(Carcasses.BoneRemaining[s]);
            bw.Write(Carcasses.BoneMax[s]);
            bw.Write(Carcasses.DecayTimerSec[s]);
            bw.Write(Carcasses.DrawScale[s]);
        }
    }

    public void ImportCarcasses(BinaryReader br)
    {
        Carcasses.Clear();
        int cCount = br.ReadInt32();
        for (int i = 0; i < cCount; i++)
        {
            uint gen = br.ReadUInt32();
            short tplId = br.ReadInt16();
            ushort lvl = br.ReadUInt16();
            byte isBoss = br.ReadByte();
            var stage = (CarcassStage)br.ReadByte();
            float px = br.ReadSingle();
            float py = br.ReadSingle();
            float mRem = br.ReadSingle();
            float mMax = br.ReadSingle();
            float bRem = br.ReadSingle();
            float bMax = br.ReadSingle();
            float decay = br.ReadSingle();
            float scale = br.ReadSingle();

            int slot = Carcasses.AllocateSlotDirect();
            if (slot < 0) continue;
            Carcasses.Gen[slot] = gen == 0u ? 1u : gen;
            Carcasses.SourceTemplateId[slot] = tplId;
            Carcasses.Level[slot] = lvl;
            Carcasses.IsBoss[slot] = isBoss;
            Carcasses.Stage[slot] = stage;
            Carcasses.PosX[slot] = px;
            Carcasses.PosY[slot] = py;
            Carcasses.MeatRemaining[slot] = mRem;
            Carcasses.MeatMax[slot] = mMax;
            Carcasses.BoneRemaining[slot] = bRem;
            Carcasses.BoneMax[slot] = bMax;
            Carcasses.DecayTimerSec[slot] = decay;
            Carcasses.DrawScale[slot] = scale;
        }
    }

    internal void ImportV15Details(
        BinaryReader br,
        SimWorld world,
        UnitHandle[] spawnedUnits,
        int[] spawnedMonsterSlots,
        int[] spawnedNpcSlots)
    {
        int mCount = br.ReadInt32();
        var rawRefs = new (byte Tk, int Tid, bool Tgm, byte Lk, int Lid, bool Lgm, byte Sk, int Sid, bool Sgm)[mCount];

        // Pass 1: restore scalar stats & exact Gen[] before resolving monster->monster actor refs
        for (int i = 0; i < mCount; i++)
        {
            uint gen = br.ReadUInt32();
            byte isBoss = br.ReadByte();
            ushort level = br.ReadUInt16();
            double maxHp = br.ReadDouble();
            float atk = br.ReadSingle();
            float def = br.ReadSingle();
            float mdef = br.ReadSingle();
            float crit = br.ReadSingle();
            float dodge = br.ReadSingle();
            float ap = br.ReadSingle();
            float moveSpd = br.ReadSingle();
            float aggro = br.ReadSingle();
            float atkRange = br.ReadSingle();
            float leash = br.ReadSingle();
            float patrol = br.ReadSingle();
            float atkCd = br.ReadSingle();
            float respawnSec = br.ReadSingle();
            float stateTimer = br.ReadSingle();
            float atkCdTimer = br.ReadSingle();
            float hurtTimer = br.ReadSingle();
            float flashTimer = br.ReadSingle();
            float animTime = br.ReadSingle();
            float roamX = br.ReadSingle();
            float roamY = br.ReadSingle();
            float knockZ = br.ReadSingle();
            float knockDz = br.ReadSingle();
            byte suspended = br.ReadByte();

            ActorSaveCodec.ReadActorRefRaw(br, out byte tk, out int tid, out bool tgm);
            ActorSaveCodec.ReadActorRefRaw(br, out byte lk, out int lid, out bool lgm);
            byte lastTeam = br.ReadByte();
            ActorSaveCodec.ReadActorRefRaw(br, out byte sk, out int sid, out bool sgm);
            float pDmg = br.ReadSingle();
            float sDmg = br.ReadSingle();
            rawRefs[i] = (tk, tid, tgm, lk, lid, lgm, sk, sid, sgm);

            if ((uint)i < (uint)spawnedMonsterSlots.Length && spawnedMonsterSlots[i] >= 0)
            {
                int s = spawnedMonsterSlots[i];
                Monsters.Gen[s] = gen == 0u ? 1u : gen;
                Monsters.IsBoss[s] = isBoss;
                Monsters.Level[s] = level;
                Monsters.MaxHp[s] = maxHp;
                Monsters.Attack[s] = atk;
                Monsters.Defense[s] = def;
                Monsters.MagicDefense[s] = mdef;
                Monsters.CritChancePct[s] = crit;
                Monsters.DodgeChancePct[s] = dodge;
                Monsters.ArmorPiercePct[s] = ap;
                Monsters.MoveSpeed[s] = moveSpd;
                Monsters.AggroRange[s] = aggro;
                Monsters.AttackRange[s] = atkRange;
                Monsters.LeashRange[s] = leash;
                Monsters.PatrolRadius[s] = patrol;
                Monsters.AttackCooldownSec[s] = atkCd;
                Monsters.RespawnSec[s] = respawnSec;
                Monsters.StateTimerSec[s] = stateTimer;
                Monsters.AttackCooldownTimerSec[s] = atkCdTimer;
                Monsters.HurtTimerSec[s] = hurtTimer;
                Monsters.HitFlashTimerSec[s] = flashTimer;
                Monsters.AnimTimeSec[s] = animTime;
                Monsters.RoamTargetX[s] = roamX;
                Monsters.RoamTargetY[s] = roamY;
                Monsters.KnockZ[s] = knockZ;
                Monsters.KnockDz[s] = knockDz;
                Monsters.IsSuspendedAirborne[s] = suspended;
                Monsters.LastAttackerTeam[s] = lastTeam;
                Monsters.PrimaryDamageDealt[s] = pDmg;
                Monsters.SecondDamageDealt[s] = sDmg;
            }
        }

        // Pass 2: resolve ActorRefs now that every monster Gen is restored
        for (int i = 0; i < mCount; i++)
        {
            if ((uint)i >= (uint)spawnedMonsterSlots.Length || spawnedMonsterSlots[i] < 0) continue;
            int s = spawnedMonsterSlots[i];
            var r = rawRefs[i];
            ActorSaveCodec.ResolveActorRef(r.Tk, r.Tid, r.Tgm, world, spawnedUnits, spawnedMonsterSlots, out int ti, out uint tg);
            ActorSaveCodec.ResolveActorRef(r.Lk, r.Lid, r.Lgm, world, spawnedUnits, spawnedMonsterSlots, out int li, out uint lg);
            ActorSaveCodec.ResolveActorRef(r.Sk, r.Sid, r.Sgm, world, spawnedUnits, spawnedMonsterSlots, out int si, out uint sg);
            Monsters.TargetActorIndex[s] = ti;
            Monsters.TargetGen[s] = tg;
            Monsters.LastAttackerActorIndex[s] = li;
            Monsters.LastAttackerGen[s] = lg;
            Monsters.SecondAttackerActorIndex[s] = si;
            Monsters.SecondAttackerGen[s] = sg;
        }

        int nCount = br.ReadInt32();
        for (int i = 0; i < nCount; i++)
        {
            float anim = br.ReadSingle();
            float interactR = br.ReadSingle();
            if ((uint)i < (uint)spawnedNpcSlots.Length && spawnedNpcSlots[i] >= 0)
            {
                int ns = spawnedNpcSlots[i];
                Npcs.AnimTimeSec[ns] = anim;
                Npcs.InteractRadius[ns] = interactR;
            }
        }

        ImportCarcasses(br);
        Monsters.Grid.Rebuild(Monsters);
    }
}
