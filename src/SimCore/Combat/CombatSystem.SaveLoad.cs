using System;
using System.Collections.Generic;
using System.IO;

namespace AetherCrown.SimCore;

public sealed partial class CombatSystem
{
    public void ExportState(BinaryWriter bw, UnitStore store, IReadOnlyList<int> savedSlots, IReadOnlyDictionary<int, int> slotToIdx)
    {
        bw.Write(InterceptedByLaserCount);
        bw.Write(InterceptedNukesCount);
        bw.Write(KillCount);
        bw.Write(CombatIntensity);
        bw.Write(_lastTeamDamagedTick.Length);
        for (int i = 0; i < _lastTeamDamagedTick.Length; i++)
            bw.Write(_lastTeamDamagedTick[i]);

        bw.Write(savedSlots.Count);
        for (int i = 0; i < savedSlots.Count; i++)
        {
            int s = savedSlots[i];
            bw.Write(_initUnitGen[s]);
            bw.Write(_initUnitType[s]);
            int baseIdx = s * MaxTurretsPerUnit;
            for (int t = 0; t < MaxTurretsPerUnit; t++)
            {
                int ti = baseIdx + t;
                bw.Write(TurretCooldowns[ti]);
                bw.Write(TurretHeadings[ti]);
                bw.Write(TurretTurnVelocities[ti]);
                bw.Write(TurretWarmups[ti]);
                bw.Write(TurretRecoilElapsed[ti]);
                int tSlot = TurretTargetSlots[ti];
                int mappedT = (tSlot >= 0 && slotToIdx.TryGetValue(tSlot, out int mIdx)) ? mIdx : -1;
                bw.Write(mappedT);
                bw.Write(_turretOddShot[ti]);
                bw.Write(_turretIdleHold[ti]);
            }
            int cBase = s * 12;
            for (int c = 0; c < 12; c++)
                bw.Write(store.LastComboTick[cBase + c]);
        }

        int pCount = Projectiles.ActiveCount;
        bw.Write(pCount);
        for (int i = 0; i < pCount; i++)
        {
            int p = Projectiles.ActiveIndices[i];
            bw.Write(Projectiles.OwnerSlot[p] >= 0 && slotToIdx.TryGetValue(Projectiles.OwnerSlot[p], out int oIdx) ? oIdx : -1);
            bw.Write(Projectiles.TeamId[p]);
            bw.Write((byte)Projectiles.Kind[p]);
            bw.Write(Projectiles.X[p]);
            bw.Write(Projectiles.Y[p]);
            bw.Write(Projectiles.Z[p]);
            bw.Write(Projectiles.Vx[p]);
            bw.Write(Projectiles.Vy[p]);
            bw.Write(Projectiles.Vz[p]);
            bw.Write(Projectiles.Gravity[p]);
            bw.Write(Projectiles.Speed[p]);
            bw.Write(Projectiles.TargetSpeed[p]);
            bw.Write(Projectiles.TargetSpeedAccel[p]);
            bw.Write(Projectiles.TurnSpeedRadPerSec[p]);
            bw.Write(Projectiles.TurnSpeedNearRadPerSec[p]);
            bw.Write(Projectiles.WobbleAmp[p]);
            bw.Write(Projectiles.WobbleFreq[p]);
            bw.Write(Projectiles.WobblePhase[p]);
            bw.Write(Projectiles.Life[p]);
            bw.Write(Projectiles.MaxLife[p]);
            bw.Write(Projectiles.TargetSlot[p] >= 0 && slotToIdx.TryGetValue(Projectiles.TargetSlot[p], out int tIdx) ? tIdx : -1);
            bw.Write(Projectiles.TargetX[p]);
            bw.Write(Projectiles.TargetY[p]);
            bw.Write(Projectiles.DirectDamage[p]);
            bw.Write(Projectiles.AreaDamage[p]);
            bw.Write(Projectiles.AreaRadius[p]);
            bw.Write(Projectiles.ShieldMultiplier[p]);
            bw.Write(Projectiles.BuildingDamageMult[p]);
            bw.Write(Projectiles.DeflectionPower[p]);
            bw.Write(Projectiles.DrawSize[p]);
            bw.Write(Projectiles.Frame[p]);
            bw.Write(Projectiles.ColorRgba[p]);
            bw.Write(Projectiles.OwnerTypeId[p]);
            bw.Write(Projectiles.TurretIdx[p]);
            bw.Write(Projectiles.HitsUnderwater[p]);
            bw.Write(Projectiles.HitsAir[p]);
            bw.Write(Projectiles.LargeHitEffect[p]);
            bw.Write(Projectiles.TrailEffect[p]);
            bw.Write(Projectiles.TrailRateSec[p]);
            bw.Write(Projectiles.TrailTimer[p]);
            bw.Write(Projectiles.HitSound[p]);
            bw.Write(Projectiles.AreaHitUnderwaterAlways[p]);
            bw.Write(Projectiles.AreaHitAirAndLandSameTime[p]);
            bw.Write(Projectiles.Invisible[p]);
            bw.Write((byte)Projectiles.ProjDamageType[p]);
            bw.Write((byte)Projectiles.StatusApply[p]);
            bw.Write(Projectiles.StatusDurationSec[p]);
            bw.Write(Projectiles.CreatesCrater[p]);
            bw.Write(Projectiles.CraterRadius[p]);
            bw.Write(Projectiles.GroundsFlying[p]);
            bw.Write(Projectiles.HealAmount[p]);
            bw.Write(Projectiles.SanctifiesAllies[p]);
        }

        bw.Write(Wrecks.Count);
        foreach (WreckEvent w in Wrecks)
        {
            bw.Write(w.TypeId);
            bw.Write(w.X);
            bw.Write(w.Y);
            bw.Write(w.Heading);
            bw.Write(w.IsBuilding);
            bw.Write(w.CreatedTick);
        }
        bw.Write(ScorchMarks.Count);
        foreach (VfxEvent v in ScorchMarks)
        {
            bw.Write((byte)v.Kind);
            bw.Write(v.X1);
            bw.Write(v.Y1);
            bw.Write(v.X2);
            bw.Write(v.Y2);
            bw.Write(v.Radius);
            bw.Write(v.TeamId);
            bw.Write(v.DurationSec);
            bw.Write(v.ColorRgba);
            bw.Write(v.UnitTypeId);
            bw.Write(v.TurretIndex);
        }

        bw.Write(_hazardCursor);
        bw.Write(ActiveHazardCount);
        bw.Write(CombosTriggeredCount);
        bw.Write(TerrainScarsCount);
        for (int h = 0; h < MaxActiveHazards; h++)
        {
            ref readonly var hz = ref _hazards[h];
            bw.Write(hz.Active);
            if (hz.Active == 0) continue;
            bw.Write(hz.Kind);
            bw.Write(hz.TeamId);
            bw.Write(hz.X);
            bw.Write(hz.Y);
            bw.Write(hz.Radius);
            bw.Write(hz.RemainingSec);
            bw.Write(hz.TickAccSec);
        }
    }

    public void ImportState(BinaryReader br, UnitStore store, UnitHandle[] spawnedHandles)
    {
        InterceptedByLaserCount = br.ReadInt32();
        InterceptedNukesCount = br.ReadInt32();
        KillCount = br.ReadInt32();
        CombatIntensity = br.ReadSingle();
        int teamDamLen = br.ReadInt32();
        for (int i = 0; i < teamDamLen; i++)
        {
            long val = br.ReadInt64();
            if (i < _lastTeamDamagedTick.Length) _lastTeamDamagedTick[i] = val;
        }

        int uCount = br.ReadInt32();
        for (int i = 0; i < uCount; i++)
        {
            uint initGen = br.ReadUInt32();
            ushort initType = br.ReadUInt16();
            UnitHandle uh = i < spawnedHandles.Length ? spawnedHandles[i] : UnitHandle.Invalid;
            int s = uh.IsValid ? uh.Index : -1;
            if (s >= 0)
            {
                _initUnitGen[s] = initGen != 0 ? store.Gen[s] : 0u;
                _initUnitType[s] = initType;
            }
            for (int t = 0; t < MaxTurretsPerUnit; t++)
            {
                float cd = br.ReadSingle();
                float hd = br.ReadSingle();
                float tv = br.ReadSingle();
                float wu = br.ReadSingle();
                float rec = br.ReadSingle();
                int mappedT = br.ReadInt32();
                byte odd = br.ReadByte();
                float ih = br.ReadSingle();
                if (s >= 0)
                {
                    int ti = s * MaxTurretsPerUnit + t;
                    TurretCooldowns[ti] = cd;
                    TurretHeadings[ti] = hd;
                    TurretTurnVelocities[ti] = tv;
                    TurretWarmups[ti] = wu;
                    TurretRecoilElapsed[ti] = rec;
                    if ((uint)mappedT < (uint)spawnedHandles.Length && spawnedHandles[mappedT].IsValid)
                    {
                        TurretTargetSlots[ti] = spawnedHandles[mappedT].Index;
                        TurretTargetGens[ti] = spawnedHandles[mappedT].Generation;
                    }
                    else
                    {
                        TurretTargetSlots[ti] = -1;
                        TurretTargetGens[ti] = 0u;
                    }
                    _turretOddShot[ti] = odd;
                    _turretIdleHold[ti] = ih;
                }
            }
            for (int c = 0; c < 12; c++)
            {
                int ct = br.ReadInt32();
                if (s >= 0) store.LastComboTick[s * 12 + c] = ct;
            }
        }

        Projectiles.Clear();
        int pCount = br.ReadInt32();
        for (int i = 0; i < pCount; i++)
        {
            int oIdx = br.ReadInt32();
            int teamId = br.ReadInt32();
            var kind = (ProjectileKind)br.ReadByte();
            float x = br.ReadSingle(), y = br.ReadSingle(), z = br.ReadSingle();
            float vx = br.ReadSingle(), vy = br.ReadSingle(), vz = br.ReadSingle();
            float grav = br.ReadSingle(), spd = br.ReadSingle(), tspd = br.ReadSingle(), tacc = br.ReadSingle();
            float turn = br.ReadSingle(), turnNear = br.ReadSingle();
            float wAmp = br.ReadSingle(), wFreq = br.ReadSingle(), wPhase = br.ReadSingle();
            float life = br.ReadSingle(), maxLife = br.ReadSingle();
            int tIdx = br.ReadInt32();
            float tx = br.ReadSingle(), ty = br.ReadSingle();
            float dDmg = br.ReadSingle(), aDmg = br.ReadSingle(), aRad = br.ReadSingle();
            float shMult = br.ReadSingle(), bMult = br.ReadSingle(), defl = br.ReadSingle();
            float drawSz = br.ReadSingle();
            int frame = br.ReadInt32();
            uint col = br.ReadUInt32();
            ushort oType = br.ReadUInt16();
            byte tIdxByte = br.ReadByte();
            bool hitUw = br.ReadBoolean(), hitAir = br.ReadBoolean(), lgHit = br.ReadBoolean();
            bool trEff = br.ReadBoolean();
            float trRate = br.ReadSingle(), trTimer = br.ReadSingle();
            bool hitSnd = br.ReadBoolean(), aUw = br.ReadBoolean(), aAirLand = br.ReadBoolean(), invis = br.ReadBoolean();
            var dmgType = (DamageType)br.ReadByte();
            var stApply = (UnitStatusFlags)br.ReadByte();
            float stDur = br.ReadSingle();
            bool crCrater = br.ReadBoolean();
            float crRad = br.ReadSingle();
            bool grFly = br.ReadBoolean();
            float healAmt = br.ReadSingle();
            bool sanc = br.ReadBoolean();

            int ownerSlot = (uint)oIdx < (uint)spawnedHandles.Length && spawnedHandles[oIdx].IsValid ? spawnedHandles[oIdx].Index : -1;
            int targetSlot = (uint)tIdx < (uint)spawnedHandles.Length && spawnedHandles[tIdx].IsValid ? spawnedHandles[tIdx].Index : -1;
            uint targetGen = targetSlot >= 0 ? store.Gen[targetSlot] : 0u;

            int ps = Projectiles.Spawn(
                ownerSlot, teamId, kind, x, y, tx, ty, targetSlot, targetGen, spd, maxLife,
                dDmg, aDmg, aRad, shMult, tspd, tacc, turn, turnNear, z, vz, grav,
                drawSz, frame, col, oType, tIdxByte, hitUw, hitAir, lgHit, trEff, trRate,
                hitSnd, defl, bMult, wAmp, wFreq, aUw, aAirLand, invis,
                dmgType, stApply, stDur, crCrater, crRad, grFly, healAmt, sanc);
            if (ps >= 0)
            {
                Projectiles.Vx[ps] = vx;
                Projectiles.Vy[ps] = vy;
                Projectiles.WobblePhase[ps] = wPhase;
                Projectiles.Life[ps] = life;
                Projectiles.TrailTimer[ps] = trTimer;
            }
        }

        Wrecks.Clear();
        int wCount = br.ReadInt32();
        for (int i = 0; i < wCount; i++)
            Wrecks.Add(new WreckEvent(br.ReadUInt16(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadBoolean(), br.ReadInt64()));

        ScorchMarks.Clear();
        int sCount = br.ReadInt32();
        for (int i = 0; i < sCount; i++)
            ScorchMarks.Add(new VfxEvent((VfxKind)br.ReadByte(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadInt32(), br.ReadSingle(), br.ReadUInt32(), br.ReadUInt16(), br.ReadByte()));

        Array.Clear(_hazards);
        _hazardCursor = br.ReadInt32();
        ActiveHazardCount = br.ReadInt32();
        CombosTriggeredCount = br.ReadInt32();
        TerrainScarsCount = br.ReadInt32();
        for (int h = 0; h < MaxActiveHazards; h++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            _hazards[h] = new TerrainHazard
            {
                Active = 1,
                Kind = br.ReadByte(),
                TeamId = br.ReadInt32(),
                X = br.ReadSingle(),
                Y = br.ReadSingle(),
                Radius = br.ReadSingle(),
                RemainingSec = br.ReadSingle(),
                TickAccSec = br.ReadSingle()
            };
        }
    }
}
