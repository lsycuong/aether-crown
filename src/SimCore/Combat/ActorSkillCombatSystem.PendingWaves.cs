using System;
using System.Runtime.InteropServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Combat;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct PendingApproachSlot
{
    public int CasterActorIndex;
    public uint CasterGen;
    public int TargetActorIndex;
    public uint TargetGen;
    public short ClassId;
    public short SkillId;
    public byte SkillLevel;
    public byte IsClanSkill;
    public float ApproachElapsedSec;
    public float LastChaseTargetX;
    public float LastChaseTargetY;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct PendingCastReleaseSlot
{
    public int CasterActorIndex;
    public uint CasterGen;
    public int PrimaryTargetActorIndex;
    public uint PrimaryTargetGen;
    public short ClassId;
    public short SkillId;
    public byte SkillLevel;
    public byte IsClanSkill;
    public short LastWindupTickEmitted;
    public double RemainingDelaySec;
    public double ElapsedWindupSec;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct PendingMultiBurstSlot
{
    public int CasterActorIndex;
    public uint CasterGen;
    public int TargetActorIndex;
    public uint TargetGen;
    public short ClassId;
    public short SkillId;
    public byte SkillLevel;
    public byte RemainingHits;
    public byte TotalHits;
    public byte HitIndex;
    public double IntervalSec;
    public double IntervalAccumSec;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct PendingIceRainWaveSlot
{
    public int CasterActorIndex;
    public uint CasterGen;
    public int PrimaryTargetActorIndex;
    public uint PrimaryTargetGen;
    public short ClassId;
    public short SkillId;
    public byte SkillLevel;
    public byte RemainingWaves;
    public double WaveAccumSec;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal unsafe struct PendingAerialVolleyLiftSlot
{
    public const int MaxTargets = 11;
    public int CasterActorIndex;
    public uint CasterGen;
    public short ClassId;
    public short SkillId;
    public byte SkillLevel;
    public byte TargetCount;
    public sbyte Dir;
    public byte Pad0;
    public int V;
    public int Count;
    public int Dem;
    public float Dy;
    public double StartDelaySec;
    public double TickAccumSec;
    public fixed int TargetActorIndices[MaxTargets];
    public fixed uint TargetGens[MaxTargets];
}

public sealed partial class ActorSkillCombatSystem
{
    private void TickPendingBursts(SimWorld world, RealmMasterCatalog catalog, float dt)
    {
        for (int i = _pendingBurstCount - 1; i >= 0; i--)
        {
            ref PendingMultiBurstSlot b = ref _pendingBursts[i];
            if (!IsActorAlive(world, b.CasterActorIndex, b.CasterGen) ||
                !IsActorAlive(world, b.TargetActorIndex, b.TargetGen))
            {
                _pendingBurstCount--;
                if (i < _pendingBurstCount) _pendingBursts[i] = _pendingBursts[_pendingBurstCount];
                continue;
            }

            SkillDefinition? skill = catalog.GetClassSkill(b.ClassId, b.SkillId);
            if (skill == null ||
                !TryGetActorState(world, b.CasterActorIndex, out ActorProfileData cProf, out float cx, out float cy, out byte cDir, out _, out _, out _, out _) ||
                !TryGetActorPosition(world, b.TargetActorIndex, out float tx, out float ty, out _, out _))
            {
                _pendingBurstCount--;
                if (i < _pendingBurstCount) _pendingBursts[i] = _pendingBursts[_pendingBurstCount];
                continue;
            }

            b.IntervalAccumSec += dt;
            while (b.IntervalAccumSec >= b.IntervalSec && b.RemainingHits > 0)
            {
                b.IntervalAccumSec -= b.IntervalSec;
                int dirIdx = Math.Clamp((int)cDir, 0, 3);
                int[] dirAngles = BurstSpreadAnglesByDir[dirIdx];
                int angle = dirAngles[b.HitIndex % dirAngles.Length];

                if (b.HitIndex > 0)
                {
                    byte facing = ActorMotionSystem.DirectionFromDelta(tx - cx, ty - cy, cDir);
                    ushort? attackTicks = skill.AttackTickCount > 0 ? (ushort)skill.AttackTickCount : null;
                    StartActorAttackAnimation(world, catalog, b.CasterActorIndex, b.TargetActorIndex, facing, skill, attackTicks);
                }

                if (skill.ArrowId >= 0 || skill.MagicBeamType >= 0)
                {
                    RealmProjectileSpawnArgs req = BuildProjectileArgs(
                        world, catalog, b.CasterActorIndex, b.CasterGen, in cProf, cx, cy, cDir,
                        b.TargetActorIndex, skill, b.SkillLevel, RealmProjectileMotionKind.Homing16, angle, b.TotalHits);
                    if (skill.ClassId == (int)ClassId.ChienBinh && skill.SkillId == 3)
                    {
                        req.StartX += KiemDaoX2[b.HitIndex % KiemDaoX2.Length];
                        req.StartY += KiemDaoY2[b.HitIndex % KiemDaoY2.Length];
                    }
                    Projectiles.SpawnProjectile(catalog, in req);
                }
                else
                {
                    ApplyHitToTarget(world, catalog, b.CasterActorIndex, b.TargetActorIndex, skill, b.SkillLevel, b.TotalHits);
                    if (skill.ClassId == (int)ClassId.DauSi && skill.SkillId == 3)
                    {
                        float j = (float)((NextDouble() * 40.0) - 20.0);
                        float jx = (cDir == (byte)CharacterDirection.Down || cDir == (byte)CharacterDirection.Up) ? j : 0f;
                        float jy = (cDir == (byte)CharacterDirection.Left || cDir == (byte)CharacterDirection.Right) ? j : 0f;
                        Vfx.SpawnClassicEffect(catalog, 14, tx - 10f + jx, ty - 25f + jy, CombatEffectLayer.Low);
                        Vfx.SpawnClassicEffect(catalog, 14, tx + 10f + jx, ty - 25f + jy, CombatEffectLayer.Low);
                        Vfx.SpawnClassicEffect(catalog, 14, tx + jx, ty - 35f + jy, CombatEffectLayer.Low);
                        Vfx.PushCameraShake(tx, ty, 0.22f, 1.6f);
                    }
                }

                TotalMultiBurstShotsFired++;
                b.HitIndex++;
                b.RemainingHits--;
            }

            if (b.RemainingHits <= 0)
            {
                _pendingBurstCount--;
                if (i < _pendingBurstCount) _pendingBursts[i] = _pendingBursts[_pendingBurstCount];
            }
        }
    }

    private void TickPendingIceWaves(SimWorld world, RealmMasterCatalog catalog, float dt)
    {
        const double waveIntervalSec = 0.15;
        Span<int> targets = stackalloc int[11];
        for (int i = _pendingIceWaveCount - 1; i >= 0; i--)
        {
            ref PendingIceRainWaveSlot w = ref _pendingIceWaves[i];
            if (!IsActorAlive(world, w.CasterActorIndex, w.CasterGen))
            {
                _pendingIceWaveCount--;
                if (i < _pendingIceWaveCount) _pendingIceWaves[i] = _pendingIceWaves[_pendingIceWaveCount];
                continue;
            }

            SkillDefinition? skill = catalog.GetClassSkill(w.ClassId, w.SkillId);
            if (skill == null || !TryGetActorState(world, w.CasterActorIndex, out _, out _, out _, out byte cDir, out _, out _, out int cTeam, out _))
            {
                _pendingIceWaveCount--;
                if (i < _pendingIceWaveCount) _pendingIceWaves[i] = _pendingIceWaves[_pendingIceWaveCount];
                continue;
            }

            w.WaveAccumSec += dt;
            while (w.WaveAccumSec >= waveIntervalSec && w.RemainingWaves > 0)
            {
                w.WaveAccumSec -= waveIntervalSec;
                int tCount = CollectTargets(world, w.CasterActorIndex, cTeam, skill, w.PrimaryTargetActorIndex, w.PrimaryTargetGen, targets);
                for (int k = 0; k < tCount; k++)
                    SpawnIceRainShardWave(world, catalog, w.CasterActorIndex, w.CasterGen, cDir, targets[k], skill, w.SkillLevel);
                w.RemainingWaves--;
            }

            if (w.RemainingWaves <= 0)
            {
                _pendingIceWaveCount--;
                if (i < _pendingIceWaveCount) _pendingIceWaves[i] = _pendingIceWaves[_pendingIceWaveCount];
            }
        }
    }

    /// <summary>
    /// Exact 1:1 port of <c>Skill_AEO_CUNG_5</c>: lifts targets (<c>v = 12..0, dir = 1</c>),
    /// hovers at apex firing 4 aerial volleys of <c>arrow_1</c> (<c>dem = 0..3</c>), then lowers targets (<c>dir = -1, v = 0..11</c>).
    /// </summary>
    private unsafe void TickPendingAerialLifts(SimWorld world, RealmMasterCatalog catalog, float dt)
    {
        for (int i = _pendingAerialLiftCount - 1; i >= 0; i--)
        {
            ref PendingAerialVolleyLiftSlot lift = ref _pendingAerialLifts[i];
            if (!TryGetActorState(world, lift.CasterActorIndex, out ActorProfileData cProf, out float cx, out float cy, out byte cDir, out uint curGen, out bool casterDead, out _, out _) ||
                casterDead || curGen != lift.CasterGen)
            {
                ReleaseAerialLiftTargets(world, ref lift);
                _pendingAerialLiftCount--;
                if (i < _pendingAerialLiftCount) _pendingAerialLifts[i] = _pendingAerialLifts[_pendingAerialLiftCount];
                continue;
            }

            if (lift.StartDelaySec > 0.0)
            {
                lift.StartDelaySec -= dt;
                continue;
            }

            SkillDefinition? skill = catalog.GetClassSkill(lift.ClassId, lift.SkillId);
            if (skill == null)
            {
                ReleaseAerialLiftTargets(world, ref lift);
                _pendingAerialLiftCount--;
                if (i < _pendingAerialLiftCount) _pendingAerialLifts[i] = _pendingAerialLifts[_pendingAerialLiftCount];
                continue;
            }

            lift.TickAccumSec += dt;
            bool finished = false;
            while (lift.TickAccumSec >= SkillTickSec && !finished)
            {
                lift.TickAccumSec -= SkillTickSec;
                lift.Count++;

                if (lift.Dem > 6 && lift.V == 0)
                    lift.Dir = -1;
                if (lift.Dir == -1 && lift.V != 11)
                    lift.V++;
                if (lift.V > 0 && lift.Dir == 1)
                    lift.V--;

                if (lift.Dir == -1 && lift.V == 11)
                {
                    ReleaseAerialLiftTargets(world, ref lift);
                    finished = true;
                    break;
                }

                lift.Dy -= lift.V * lift.Dir;
                float clampedKnockZ = MathF.Min(0f, lift.Dy);
                for (int t = 0; t < lift.TargetCount; t++)
                {
                    int tid = lift.TargetActorIndices[t];
                    if (IsActorAlive(world, tid, lift.TargetGens[t]))
                        SetActorAirborne(world, tid, clampedKnockZ, suspended: true);
                }

                if (lift.V == 0 && lift.Dir == 1 && (lift.Count % 3) == 0)
                {
                    if (lift.Dem <= 3)
                    {
                        for (int t = 0; t < lift.TargetCount; t++)
                        {
                            int tid = lift.TargetActorIndices[t];
                            if (IsActorAlive(world, tid, lift.TargetGens[t]) &&
                                TryGetActorPosition(world, tid, out float tx, out float ty, out int th, out _))
                            {
                                RealmProjectileSpawnArgs req = BuildProjectileArgs(
                                    world, catalog, lift.CasterActorIndex, lift.CasterGen, in cProf, cx, cy, cDir,
                                    tid, skill, lift.SkillLevel, RealmProjectileMotionKind.Homing16, -1, 4);
                                req.StartX = cx;
                                req.StartY = cy - 15f;
                                req.TargetX = tx;
                                req.TargetY = ty + clampedKnockZ - Math.Max(10, th / 2);
                                req.ArrowIdOverride = 1;
                                Projectiles.SpawnProjectile(catalog, in req);
                            }
                        }
                        TotalAerialVolleysFired++;
                    }
                    lift.Dem++;
                }
            }

            if (finished)
            {
                _pendingAerialLiftCount--;
                if (i < _pendingAerialLiftCount) _pendingAerialLifts[i] = _pendingAerialLifts[_pendingAerialLiftCount];
            }
        }
    }

    private unsafe void ReleaseAerialLiftTargets(SimWorld world, ref PendingAerialVolleyLiftSlot lift)
    {
        for (int t = 0; t < lift.TargetCount; t++)
        {
            int tid = lift.TargetActorIndices[t];
            if (IsActorAlive(world, tid, lift.TargetGens[t]))
                SetActorAirborne(world, tid, 0f, suspended: false);
        }
    }
}
