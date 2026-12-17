using System;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Combat;

public sealed partial class ActorSkillCombatSystem
{
    public const int MaxPendingApproaches = 2048;
    public const int MaxPendingReleases = 2048;
    public const int MaxPendingBursts = 1024;
    public const int MaxPendingIceWaves = 512;
    public const int MaxPendingAerialLifts = 512;

    // Exact 1:1 Skill_Kiem_Type3 angle[dir][lvSkill - 1] table
    private static readonly int[][][] KiemType3Angles =
    {
        // Down (0)
        new[]
        {
            new[] { 90, 315, 225 },
            new[] { 90, 315, 225 },
            new[] { 90, 315, 225 },
            new[] { 90, 315, 225, 270 },
            new[] { 90, 315, 225, 270 },
            new[] { 90, 315, 225, 270, 45 },
            new[] { 90, 315, 225, 270, 45, 135 },
            new[] { 90, 315, 225, 270, 45, 135, 180 },
            new[] { 90, 315, 225, 270, 45, 135, 0, 180 },
            new[] { 90, 315, 225, 270, 45, 135, 0, 180 }
        },
        // Up (1)
        new[]
        {
            new[] { 270, 135, 45 },
            new[] { 270, 135, 45 },
            new[] { 270, 135, 45 },
            new[] { 270, 135, 45, 90 },
            new[] { 270, 135, 45, 90 },
            new[] { 270, 135, 45, 90, 315 },
            new[] { 270, 135, 45, 90, 315, 235 },
            new[] { 270, 135, 45, 90, 315, 235, 180 },
            new[] { 270, 135, 45, 90, 315, 235, 180, 0 },
            new[] { 270, 135, 45, 90, 315, 235, 180, 0 }
        },
        // Left (2)
        new[]
        {
            new[] { 180, 45, 315 },
            new[] { 180, 45, 315 },
            new[] { 180, 45, 315 },
            new[] { 180, 45, 315, 0 },
            new[] { 180, 45, 315, 0 },
            new[] { 180, 45, 315, 0, 135 },
            new[] { 180, 45, 315, 0, 135, 225 },
            new[] { 180, 45, 315, 0, 135, 225, 270 },
            new[] { 180, 45, 315, 0, 135, 225, 270, 90 },
            new[] { 180, 45, 315, 0, 135, 225, 270, 90 }
        },
        // Right (3)
        new[]
        {
            new[] { 0, 135, 225 },
            new[] { 0, 135, 225 },
            new[] { 0, 135, 225 },
            new[] { 0, 135, 225, 180 },
            new[] { 0, 135, 225, 180 },
            new[] { 0, 135, 225, 180, 45 },
            new[] { 0, 135, 225, 180, 45, 90 },
            new[] { 0, 135, 225, 180, 45, 90, 270 },
            new[] { 0, 135, 225, 180, 45, 90, 270, 315 },
            new[] { 0, 135, 225, 180, 45, 90, 270, 315 }
        }
    };

    private static readonly int[] KiemDaoX2 = { 0, 20, 20, 0, 0, 20, 20, 20, 20, 20, 20, 20, 20 };
    private static readonly int[] KiemDaoY2 = { 0, 0, 0, 20, 20, 20, 20, 20, 20, 20, 20, 20, 20 };

    private static readonly int[][] BurstSpreadAnglesByDir =
    {
        new[] { 90, 315, 225, 270, 315, 225, 90, 315, 225, 315, 225, 225 }, // Down (0)
        new[] { 270, 135, 45, 90, 135, 45, 270, 135, 45, 135, 45, 45 },     // Up (1)
        new[] { 180, 45, 315, 180, 45, 315, 180, 45, 315, 45, 315, 315 },   // Left (2)
        new[] { 0, 135, 225, 0, 135, 225, 0, 135, 225, 135, 225, 225 }      // Right (3)
    };

    private static readonly int[] RotateSplashDaoX = { -30, -15, 0, 15, 30, 15, 0, -15 };
    private static readonly int[] RotateSplashDaoY = { 0, 13, 20, 13, 0, -13, -20, -13 };

    private readonly PendingApproachSlot[] _pendingApproaches = new PendingApproachSlot[MaxPendingApproaches];
    private readonly PendingCastReleaseSlot[] _pendingReleases = new PendingCastReleaseSlot[MaxPendingReleases];
    private readonly PendingMultiBurstSlot[] _pendingBursts = new PendingMultiBurstSlot[MaxPendingBursts];
    private readonly PendingIceRainWaveSlot[] _pendingIceWaves = new PendingIceRainWaveSlot[MaxPendingIceWaves];
    private readonly PendingAerialVolleyLiftSlot[] _pendingAerialLifts = new PendingAerialVolleyLiftSlot[MaxPendingAerialLifts];

    private int _pendingApproachCount;
    private int _pendingReleaseCount;
    private int _pendingBurstCount;
    private int _pendingIceWaveCount;
    private int _pendingAerialLiftCount;
    private bool _isTickingApproaches;
    private bool _isTickingReleases;

    public int PendingApproachCount => _pendingApproachCount;
    public int PendingReleaseCount => _pendingReleaseCount;
    public int PendingBurstCount => _pendingBurstCount;
    public int PendingIceWaveCount => _pendingIceWaveCount;
    public int ActiveAerialLiftCount => _pendingAerialLiftCount;

    private void ResetArchetypePools()
    {
        _pendingApproachCount = 0;
        _pendingReleaseCount = 0;
        _pendingBurstCount = 0;
        _pendingIceWaveCount = 0;
        _pendingAerialLiftCount = 0;
        _isTickingApproaches = false;
        _isTickingReleases = false;
    }

    private void QueuePendingApproach(SimWorld world, int casterIdx, uint casterGen, int targetIdx, uint targetGen, SkillDefinition skill, byte level)
    {
        // Update existing entry for this caster if present
        for (int i = 0; i < _pendingApproachCount; i++)
        {
            if (_pendingApproaches[i].CasterActorIndex == casterIdx)
            {
                _pendingApproaches[i].TargetActorIndex = targetIdx;
                _pendingApproaches[i].TargetGen = targetGen;
                _pendingApproaches[i].ClassId = (short)skill.ClassId;
                _pendingApproaches[i].SkillId = (short)skill.SkillId;
                _pendingApproaches[i].SkillLevel = level;
                _pendingApproaches[i].IsClanSkill = skill.IsClanSkill ? (byte)1 : (byte)0;
                _pendingApproaches[i].ApproachElapsedSec = 0f;
                IssueMoveApproachOrder(world, casterIdx, targetIdx, ref _pendingApproaches[i]);
                return;
            }
        }
        if (_pendingApproachCount >= MaxPendingApproaches) return;
        int slotIdx = _pendingApproachCount++;
        _pendingApproaches[slotIdx] = new PendingApproachSlot
        {
            CasterActorIndex = casterIdx,
            CasterGen = casterGen,
            TargetActorIndex = targetIdx,
            TargetGen = targetGen,
            ClassId = (short)skill.ClassId,
            SkillId = (short)skill.SkillId,
            SkillLevel = level,
            IsClanSkill = skill.IsClanSkill ? (byte)1 : (byte)0,
            ApproachElapsedSec = 0f
        };
        IssueMoveApproachOrder(world, casterIdx, targetIdx, ref _pendingApproaches[slotIdx]);
    }

    private bool HasPendingApproachForCaster(int casterIdx)
    {
        for (int i = 0; i < _pendingApproachCount; i++)
        {
            if (_pendingApproaches[i].CasterActorIndex == casterIdx)
                return true;
        }
        return false;
    }

    private void RemovePendingApproachForCaster(int casterIdx)
    {
        for (int i = _pendingApproachCount - 1; i >= 0; i--)
        {
            if (_pendingApproaches[i].CasterActorIndex == casterIdx)
            {
                if (_isTickingApproaches)
                {
                    _pendingApproaches[i].CasterActorIndex = -1;
                    continue;
                }
                _pendingApproachCount--;
                if (i < _pendingApproachCount)
                    _pendingApproaches[i] = _pendingApproaches[_pendingApproachCount];
            }
        }
    }

    private void RemovePendingReleaseForCaster(int casterIdx)
    {
        for (int i = _pendingReleaseCount - 1; i >= 0; i--)
        {
            if (_pendingReleases[i].CasterActorIndex == casterIdx)
            {
                if (_isTickingReleases)
                {
                    _pendingReleases[i].CasterActorIndex = -1;
                    continue;
                }
                _pendingReleaseCount--;
                if (i < _pendingReleaseCount)
                    _pendingReleases[i] = _pendingReleases[_pendingReleaseCount];
            }
        }
    }

    private void QueuePendingCastRelease(int casterIdx, uint casterGen, int targetIdx, uint targetGen, SkillDefinition skill, byte level, double delaySec)
    {
        if (_pendingReleaseCount < 0 || _pendingReleaseCount >= MaxPendingReleases) return;
        _pendingReleases[_pendingReleaseCount++] = new PendingCastReleaseSlot
        {
            CasterActorIndex = casterIdx,
            CasterGen = casterGen,
            PrimaryTargetActorIndex = targetIdx,
            PrimaryTargetGen = targetGen,
            ClassId = (short)skill.ClassId,
            SkillId = (short)skill.SkillId,
            SkillLevel = level,
            IsClanSkill = skill.IsClanSkill ? (byte)1 : (byte)0,
            LastWindupTickEmitted = -1,
            RemainingDelaySec = delaySec,
            ElapsedWindupSec = 0.0
        };
    }

    private unsafe void ReleaseSkillEffect(
        SimWorld world,
        RealmMasterCatalog catalog,
        int casterIdx,
        uint casterGen,
        SkillDefinition skill,
        int level,
        int primaryTargetIdx,
        uint primaryTargetGen)
    {
        if (!TryGetActorState(world, casterIdx, out ActorProfileData casterProfile, out float cx, out float cy, out byte casterDir, out uint curGen, out bool casterDead, out int casterTeam, out _))
            return;
        if (casterDead || curGen != casterGen) return;

        Span<int> targetIndices = stackalloc int[11];
        int targetCount = CollectTargets(world, casterIdx, casterTeam, skill, primaryTargetIdx, primaryTargetGen, targetIndices);
        if (targetCount == 0) return;

        switch (skill.Archetype)
        {
            case SkillArchetype.MeleeStrike:
                for (int i = 0; i < targetCount; i++)
                    ApplyHitToTarget(world, catalog, casterIdx, targetIndices[i], skill, level, hitDivisor: 1);
                if (skill.ClassId == (int)ClassId.DauSi && skill.SkillId >= 1)
                    Vfx.PushCameraShake(cx, cy, skill.SkillId == 6 ? 0.45f : 0.30f, skill.SkillId == 6 ? 2.0f : 1.5f);
                break;

            case SkillArchetype.HomingBolt:
                for (int i = 0; i < targetCount; i++)
                {
                    RealmProjectileSpawnArgs req = BuildProjectileArgs(world, catalog, casterIdx, casterGen, in casterProfile, cx, cy, casterDir, targetIndices[i], skill, (byte)level, RealmProjectileMotionKind.Homing16);
                    Projectiles.SpawnProjectile(catalog, in req);
                }
                if (skill.ClassId == (int)ClassId.CungThu && skill.SkillId == 7 && _pendingAerialLiftCount < MaxPendingAerialLifts)
                {
                    // Exact Skill_AEO_CUNG_5: airborne lift + 4 aerial volleys of arrow_1
                    ref PendingAerialVolleyLiftSlot lift = ref _pendingAerialLifts[_pendingAerialLiftCount++];
                    lift = default;
                    lift.CasterActorIndex = casterIdx;
                    lift.CasterGen = casterGen;
                    lift.ClassId = (short)skill.ClassId;
                    lift.SkillId = (short)skill.SkillId;
                    lift.SkillLevel = (byte)level;
                    lift.TargetCount = (byte)Math.Min(targetCount, PendingAerialVolleyLiftSlot.MaxTargets);
                    lift.StartDelaySec = 4 * SkillTickSec;
                    lift.V = 12;
                    lift.Dir = 1;
                    for (int i = 0; i < lift.TargetCount; i++)
                    {
                        lift.TargetActorIndices[i] = targetIndices[i];
                        lift.TargetGens[i] = GetActorGen(world, targetIndices[i]);
                    }
                }
                break;

            case SkillArchetype.MultiDragonBurst:
            {
                int totalHits = Math.Max(1, ActorBuffCooldownStore.ReadLevelValue(skill.MultiHitCountByLevel, level));
                if (skill.ClassId == (int)ClassId.KiemKhach && skill.SkillId == 3)
                {
                    int dirIdx = Math.Clamp((int)casterDir, 0, 3);
                    int lvIdx = Math.Clamp(level - 1, 0, KiemType3Angles[dirIdx].Length - 1);
                    int[] dirAngles = KiemType3Angles[dirIdx][lvIdx];
                    int count = dirAngles.Length;
                    for (int h = 0; h < count; h++)
                    {
                        RealmProjectileSpawnArgs req = BuildProjectileArgs(
                            world, catalog, casterIdx, casterGen, in casterProfile, cx, cy, casterDir,
                            targetIndices[0], skill, (byte)level, RealmProjectileMotionKind.Homing16, dirAngles[h], count);
                        req.StartX += KiemDaoX2[h % KiemDaoX2.Length];
                        req.StartY += KiemDaoY2[h % KiemDaoY2.Length];
                        Projectiles.SpawnProjectile(catalog, in req);
                        TotalMultiBurstShotsFired++;
                    }
                    break;
                }

                double waveInterval = skill.ClassId switch
                {
                    (int)ClassId.ChienBinh => 0.05,
                    (int)ClassId.PhapSu => 0.20,
                    _ => 0.15
                };
                if (_pendingBurstCount < MaxPendingBursts)
                {
                    _pendingBursts[_pendingBurstCount++] = new PendingMultiBurstSlot
                    {
                        CasterActorIndex = casterIdx,
                        CasterGen = casterGen,
                        TargetActorIndex = targetIndices[0],
                        TargetGen = GetActorGen(world, targetIndices[0]),
                        ClassId = (short)skill.ClassId,
                        SkillId = (short)skill.SkillId,
                        SkillLevel = (byte)level,
                        RemainingHits = (byte)Math.Clamp(totalHits, 1, 20),
                        TotalHits = (byte)Math.Clamp(totalHits, 1, 20),
                        HitIndex = 0,
                        IntervalSec = waveInterval,
                        IntervalAccumSec = waveInterval
                    };
                }
                break;
            }

            case SkillArchetype.HelixWave:
                for (int i = 0; i < targetCount; i++)
                {
                    RealmProjectileSpawnArgs req = BuildProjectileArgs(world, catalog, casterIdx, casterGen, in casterProfile, cx, cy, casterDir, targetIndices[i], skill, (byte)level, RealmProjectileMotionKind.HelixWave);
                    Projectiles.SpawnProjectile(catalog, in req);
                }
                break;

            case SkillArchetype.SkyRainAoe:
            {
                bool isIceRain = !string.IsNullOrEmpty(skill.SkySpriteFile) && skill.SkySpriteFile.Contains("muabang", StringComparison.OrdinalIgnoreCase);
                if (isIceRain)
                {
                    for (int i = 0; i < targetCount; i++)
                    {
                        SpawnIceRainShardWave(world, catalog, casterIdx, casterGen, casterDir, targetIndices[i], skill, (byte)level);
                        ApplyHitToTarget(world, catalog, casterIdx, targetIndices[i], skill, level, hitDivisor: 1);
                    }
                    if (_pendingIceWaveCount < MaxPendingIceWaves)
                    {
                        _pendingIceWaves[_pendingIceWaveCount++] = new PendingIceRainWaveSlot
                        {
                            CasterActorIndex = casterIdx,
                            CasterGen = casterGen,
                            PrimaryTargetActorIndex = primaryTargetIdx,
                            PrimaryTargetGen = primaryTargetGen,
                            ClassId = (short)skill.ClassId,
                            SkillId = (short)skill.SkillId,
                            SkillLevel = (byte)level,
                            RemainingWaves = 2,
                            WaveAccumSec = 0.0
                        };
                    }
                }
                else if (skill.ClassId == (int)ClassId.CungThu && skill.SkillId == 8)
                {
                    // Exact Skill_Cung_Type4 (Van tien quy tam): main arrow + 5 converging arrows
                    for (int i = 0; i < targetCount; i++)
                    {
                        int tid = targetIndices[i];
                        RealmProjectileSpawnArgs mainReq = BuildProjectileArgs(world, catalog, casterIdx, casterGen, in casterProfile, cx, cy, casterDir, tid, skill, (byte)level, RealmProjectileMotionKind.Homing16);
                        Projectiles.SpawnProjectile(catalog, in mainReq);

                        if (TryGetActorPosition(world, tid, out float tx, out float ty, out int th, out _))
                        {
                            uint tGen = GetActorGen(world, tid);
                            for (int k = 0; k < 5; k++)
                            {
                                double ang = (k * 30.0) * (Math.PI / 180.0);
                                float r = 50f + (float)(NextDouble() * 50.0);
                                Projectiles.SpawnProjectile(catalog, new RealmProjectileSpawnArgs
                                {
                                    CasterActorIndex = casterIdx,
                                    CasterGen = casterGen,
                                    TargetActorIndex = tid,
                                    TargetGen = tGen,
                                    Skill = skill,
                                    SkillLevel = (byte)level,
                                    StartX = tx + (float)(r * Math.Cos(ang)),
                                    StartY = ty - 20f - (float)(r * Math.Sin(ang)),
                                    TargetX = tx,
                                    TargetY = ty - Math.Max(10, th / 2),
                                    CasterDir = (CharacterDirection)casterDir,
                                    MotionKind = RealmProjectileMotionKind.Homing16,
                                    InitialAngleDeg = -1,
                                    DamageOverride = -1,
                                    VisualOnly = true,
                                    ArrowIdOverride = k & 1
                                });
                            }
                        }
                    }
                }
                else if (skill.ClassId == (int)ClassId.DauSi && skill.SkillId == 7)
                {
                    for (int i = 0; i < targetCount; i++)
                    {
                        RealmProjectileSpawnArgs req = BuildProjectileArgs(world, catalog, casterIdx, casterGen, in casterProfile, cx, cy, casterDir, targetIndices[i], skill, (byte)level, RealmProjectileMotionKind.SkyRain);
                        req.IsBoulderArc = true;
                        Projectiles.SpawnProjectile(catalog, in req);
                    }
                }
                else
                {
                    for (int i = 0; i < targetCount; i++)
                    {
                        if (!string.IsNullOrEmpty(skill.NovaSpriteFile) && skill.TrailEffectId >= 0 &&
                            TryGetActorPosition(world, targetIndices[i], out float tx, out float ty, out _, out _))
                        {
                            Vfx.SpawnClassicEffect(catalog, skill.TrailEffectId, tx, ty, CombatEffectLayer.Low, loops: 3);
                        }
                        RealmProjectileSpawnArgs req = BuildProjectileArgs(world, catalog, casterIdx, casterGen, in casterProfile, cx, cy, casterDir, targetIndices[i], skill, (byte)level, RealmProjectileMotionKind.SkyRain);
                        Projectiles.SpawnProjectile(catalog, in req);
                    }
                }
                break;
            }

            case SkillArchetype.BeamRay:
            {
                Span<float> ptsX = stackalloc float[11];
                Span<float> ptsY = stackalloc float[11];
                int ptCount = 0;
                for (int i = 0; i < targetCount; i++)
                {
                    int tid = targetIndices[i];
                    if (TryGetActorPosition(world, tid, out float tx, out float ty, out _, out _))
                    {
                        ptsX[ptCount] = tx;
                        ptsY[ptCount] = ty - 10f;
                        ptCount++;
                        ApplyHitToTarget(world, catalog, casterIdx, tid, skill, level, hitDivisor: 1);
                        Vfx.SpawnClassicEffect(catalog, 3, tx, ty - 12f, CombatEffectLayer.High);
                    }
                }
                float boltDur = skill.BeamChain ? 0.80f : 0.60f;
                uint beamCol = CombatSystem.ParseHexColorRgba(skill.BeamColorHex, 0xFDFDFDFFu);
                Projectiles.SpawnBeamRay(cx, cy - 40f, ptsX, ptsY, ptCount, skill.BeamChain, beamCol, boltDur);
                Vfx.SpawnClassicEffect(catalog, 3, cx, cy - 40f, CombatEffectLayer.High);
                Vfx.PushCameraShake(cx, cy, 0.35f, 1.8f);
                break;
            }

            case SkillArchetype.GroundNova:
                for (int i = 0; i < targetCount; i++)
                {
                    RealmProjectileSpawnArgs req = BuildProjectileArgs(world, catalog, casterIdx, casterGen, in casterProfile, cx, cy, casterDir, targetIndices[i], skill, (byte)level, RealmProjectileMotionKind.GroundNova);
                    Projectiles.SpawnProjectile(catalog, in req);
                }
                break;
        }
    }
}
