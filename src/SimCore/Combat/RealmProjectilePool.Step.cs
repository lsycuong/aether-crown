using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Combat;

public sealed partial class RealmProjectilePool
{
    public unsafe void SpawnBeamRay(
        float originX,
        float originY,
        ReadOnlySpan<float> targetXs,
        ReadOnlySpan<float> targetYs,
        int targetCount,
        bool chained,
        uint colorRgba,
        float durationSec = 0.55f)
    {
        if (targetCount <= 0 || ActiveBeamCount >= MaxActiveBeams) return;
        int clampedCount = Math.Min(targetCount, RealmBeamRaySlot.MaxTargets);

        int idx = ActiveBeamCount++;
        ref RealmBeamRaySlot beam = ref Beams[idx];
        beam.RemainingSec = durationSec;
        beam.TotalSec = MathF.Max(0.01f, durationSec);
        beam.OriginX = originX;
        beam.OriginY = originY;
        beam.ColorRgba = colorRgba != 0u ? colorRgba : 0xFDFDFDFFu;
        beam.Chained = chained ? (byte)1 : (byte)0;
        beam.TargetCount = (byte)clampedCount;
        beam.RejaggedAccumSec = 0.0;
        for (int i = 0; i < clampedCount; i++)
        {
            beam.TargetX[i] = targetXs[i];
            beam.TargetY[i] = targetYs[i];
        }
        RebuildBeamSegments(idx);
    }

    public static SkillDefinition? ResolveSkill(RealmMasterCatalog? catalog, in RealmProjectileSlot p)
    {
        if (catalog == null) return null;
        return p.HasFlag(RealmProjectileFlags.IsClanSkill)
            ? catalog.GetClanSkill(p.SkillId)
            : catalog.GetClassSkill(p.ClassId, p.SkillId);
    }

    public static int ResolveArrowId(RealmMasterCatalog? catalog, in RealmProjectileSlot p, SkillDefinition? skill)
    {
        if (p.ArrowIdOverride >= 0) return p.ArrowIdOverride;
        if (skill == null) return -1;
        if (skill.ArrowId >= 0) return skill.ArrowId;
        int[]? heads = catalog?.ArrowsCatalog?.MagicHeadArrowIndex;
        if (heads != null && skill.MagicBeamType >= 0 && skill.MagicBeamType < heads.Length)
            return heads[skill.MagicBeamType];
        return -1;
    }

    public int Step(
        RealmMasterCatalog? catalog,
        double dtSeconds,
        RealmVfxAndPopupStore vfx,
        TargetPositionResolver? targetLookup,
        Span<RealmProjectileHitEvent> hitsOut)
    {
        if (dtSeconds <= 0.0) return 0;

        StepBeams(dtSeconds);

        int hitCount = 0;
        double remaining = dtSeconds;
        while (remaining > 1e-6)
        {
            double stepDt = Math.Min(remaining, TickIntervalSec);
            remaining -= stepDt;
            float tickFrac = (float)(stepDt / TickIntervalSec);

            for (int i = ActiveProjectileCount - 1; i >= 0; i--)
            {
                ref RealmProjectileSlot p = ref Projectiles[i];
                SkillDefinition? skill = ResolveSkill(catalog, in p);

                if (targetLookup != null && !p.HasFlag(RealmProjectileFlags.IsIceShard) && !p.HasFlag(RealmProjectileFlags.IsAscendingHelix))
                {
                    if (targetLookup(p.TargetActorIndex, p.TargetGen, out float tx, out float ty, out int th, out float knockZ))
                    {
                        p.TargetX = tx;
                        p.TargetY = (RealmProjectileMotionKind)p.MotionKind == RealmProjectileMotionKind.SkyRain
                            ? ty
                            : ty + knockZ - Math.Max(12, th / 2);
                    }
                }

                // Advance helix trail dots
                if (p.FirstTrailDot >= 0)
                {
                    int maxFollow = (!p.HasFlag(RealmProjectileFlags.IsAscendingHelix) && skill != null && skill.TrailEffectId == 29) ? 18 : 10;
                    AdvanceHelixTrailDots(ref p, tickFrac, maxFollow);
                }

                bool arrived = StepProjectileContinuous(catalog, ref p, tickFrac);

                p.TickAccumSec += stepDt;
                while (p.TickAccumSec >= TickIntervalSec)
                {
                    p.TickAccumSec -= TickIntervalSec;
                    p.LifeTicks++;
                    if (!arrived && !p.HasFlag(RealmProjectileFlags.IsIceShattering) && skill != null)
                    {
                        EmitTrailEffects20Hz(catalog, ref p, skill, vfx);
                    }
                }

                if (arrived)
                {
                    // Copy before potential spawn inside SpawnImpactEffects (Dao5 ascending helix)
                    RealmProjectileSlot finished = p;

                    // Swap-remove current slot first so SpawnProjectile in SpawnImpactEffects cannot overwrite it
                    ActiveProjectileCount--;
                    if (i < ActiveProjectileCount)
                        Projectiles[i] = Projectiles[ActiveProjectileCount];

                    if (skill != null && !finished.HasFlag(RealmProjectileFlags.IsIceShard))
                    {
                        SpawnImpactEffects(catalog, ref finished, skill, vfx);
                    }
                    else
                    {
                        FreeAllTrailDots(ref finished);
                    }

                    if (!finished.HasFlag(RealmProjectileFlags.VisualOnly) && hitCount < hitsOut.Length)
                    {
                        hitsOut[hitCount++] = new RealmProjectileHitEvent
                        {
                            CasterActorIndex = finished.CasterActorIndex,
                            CasterGen = finished.CasterGen,
                            TargetActorIndex = finished.TargetActorIndex,
                            TargetGen = finished.TargetGen,
                            ClassId = finished.ClassId,
                            SkillId = finished.SkillId,
                            SkillLevel = finished.SkillLevel,
                            IsClanSkill = finished.HasFlag(RealmProjectileFlags.IsClanSkill) ? (byte)1 : (byte)0,
                            HasPrecomputedHit = finished.HasFlag(RealmProjectileFlags.HasPrecomputedHit) ? (byte)1 : (byte)0,
                            HitX = finished.TargetX,
                            HitY = finished.TargetY,
                            DamageOverride = finished.DamageOverride,
                            PrecomputedHit = finished.PrecomputedHit
                        };
                    }
                }
            }
        }

        return hitCount;
    }

    private void SpawnImpactEffects(RealmMasterCatalog? catalog, ref RealmProjectileSlot p, SkillDefinition skill, RealmVfxAndPopupStore vfx)
    {
        if ((RealmProjectileMotionKind)p.MotionKind == RealmProjectileMotionKind.HelixWave)
        {
            int trailId = p.HasFlag(RealmProjectileFlags.IsAscendingHelix) ? 8 : skill.TrailEffectId;
            int cur = p.FirstTrailDot;
            p.FirstTrailDot = -1;
            while (cur >= 0)
            {
                int next = HelixDots[cur].NextDot;
                if (trailId >= 0 && HelixDots[cur].FollowTick < 14f)
                    vfx.SpawnClassicEffect(catalog, trailId, HelixDots[cur].X, HelixDots[cur].Y, CombatEffectLayer.High);
                FreeDot(cur);
                cur = next;
            }

            if (p.HasFlag(RealmProjectileFlags.IsAscendingHelix))
            {
                vfx.SpawnClassicEffect(catalog, 28, p.TargetX, p.TargetY, CombatEffectLayer.High);
                return;
            }
        }
        else if (p.FirstTrailDot >= 0)
        {
            FreeAllTrailDots(ref p);
        }

        var motion = (RealmProjectileMotionKind)p.MotionKind;
        if (motion == RealmProjectileMotionKind.Homing16)
        {
            switch (skill.MagicBeamType)
            {
                case 0:
                    vfx.SpawnExplosion(p.TargetX, p.TargetY + 12f, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 11, p.TargetX, p.TargetY, CombatEffectLayer.High);
                    return;
                case 1:
                    vfx.SpawnClassicEffect(catalog, 3, p.TargetX, p.TargetY - 10f, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 11, p.TargetX, p.TargetY - 25f, CombatEffectLayer.Low);
                    vfx.SpawnClassicEffect(catalog, 11, p.TargetX, p.TargetY - 15f, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 11, p.TargetX - 10f, p.TargetY - 20f, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 11, p.TargetX + 10f, p.TargetY - 20f, CombatEffectLayer.High);
                    return;
                case 3:
                    vfx.SpawnClassicEffect(catalog, 7, p.TargetX, p.TargetY, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 11, p.TargetX, p.TargetY, CombatEffectLayer.High);
                    return;
                case 4:
                    vfx.SpawnClassicEffect(catalog, 15, p.TargetX, p.TargetY - 12f, CombatEffectLayer.Low);
                    vfx.SpawnClassicEffect(catalog, 15, p.TargetX, p.TargetY - 4f, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 15, p.TargetX - 10f, p.TargetY - 6f, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 15, p.TargetX + 10f, p.TargetY - 6f, CombatEffectLayer.High);
                    return;
                case 5:
                    vfx.SpawnClassicEffect(catalog, 30, p.TargetX, p.TargetY, CombatEffectLayer.High);
                    return;
            }
        }

        if (motion == RealmProjectileMotionKind.HelixWave && skill.ImpactEffectId >= 0)
        {
            if (skill.ImpactEffectId == 28)
            {
                vfx.SpawnEffBack(catalog, p.TargetX, p.TargetY, 28, withRingEff13: true, CombatEffectLayer.Low);
            }
            else
            {
                vfx.SpawnClassicEffect(catalog, skill.ImpactEffectId, p.TargetX, p.TargetY, CombatEffectLayer.Low);
                vfx.SpawnClassicEffect(catalog, skill.ImpactEffectId, p.TargetX, p.TargetY, CombatEffectLayer.Low);
            }
            return;
        }

        int arrowId = ResolveArrowId(catalog, in p, skill);
        if (p.HasFlag(RealmProjectileFlags.IsStraightArrow))
        {
            switch (arrowId)
            {
                case 1:
                    vfx.SpawnClassicEffect(catalog, 9, p.TargetX, p.TargetY - 10f, CombatEffectLayer.High);
                    return;
                case 2:
                    vfx.SpawnClassicEffect(catalog, 16, p.TargetX - 10f, p.TargetY, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 16, p.TargetX + 10f, p.TargetY, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 16, p.TargetX, p.TargetY - 10f, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 16, p.TargetX, p.TargetY - 10f, CombatEffectLayer.High);
                    return;
                case 5:
                    vfx.SpawnClassicEffect(catalog, 30, p.TargetX, p.TargetY - 10f, CombatEffectLayer.High);
                    return;
                case 7:
                    vfx.SpawnArrow7Linger(p.TargetX, p.TargetY, CombatEffectLayer.Low, (SpriteTransform)p.Transform, 2.5f);
                    vfx.SpawnArrow7Linger(p.TargetX, p.TargetY, CombatEffectLayer.High, (SpriteTransform)p.Transform, 2.5f);
                    return;
                case 8:
                    vfx.SpawnClassicEffect(catalog, 11, p.TargetX, p.TargetY - 10f, CombatEffectLayer.High);
                    return;
            }
        }

        if (p.HasFlag(RealmProjectileFlags.IsBoulderArc))
        {
            vfx.SpawnClassicEffect(catalog, 12, p.TargetX, p.TargetY - 10f, CombatEffectLayer.High);
            vfx.SpawnEffBack(catalog, p.TargetX, p.TargetY, 28, withRingEff13: false, CombatEffectLayer.Low);
            vfx.SpawnEffBack(catalog, p.TargetX, p.TargetY, 4, withRingEff13: false, CombatEffectLayer.Low);
            vfx.PushCameraShake(p.TargetX, p.TargetY, 0.45f, 2.2f);
            return;
        }

        if (p.HasFlag(RealmProjectileFlags.IsMeteorDrop))
        {
            vfx.SpawnClassicEffect(catalog, 12, p.TargetX, p.TargetY - 10f, CombatEffectLayer.High);
            vfx.SpawnEffBack(catalog, p.TargetX, p.TargetY, 28, withRingEff13: false, CombatEffectLayer.Low);
            vfx.PushCameraShake(p.TargetX, p.TargetY, 0.45f, 2.2f);
            return;
        }

        if (motion == RealmProjectileMotionKind.GroundNova && skill.ImpactEffectId == 35)
        {
            vfx.SpawnStalagmiteWaves(catalog, p.TargetX, p.TargetY, effectId: 35, waves: 4, perWave: 5, waveIntervalSec: 0.10);
            vfx.PushCameraShake(p.TargetX, p.TargetY, 0.40f, 1.8f);
            return;
        }

        if (p.HasFlag(RealmProjectileFlags.IsDao5FireColumn))
        {
            vfx.SpawnClassicEffect(catalog, 12, p.TargetX, p.TargetY - 10f, CombatEffectLayer.High);
            vfx.SpawnEffBack(catalog, p.TargetX, p.TargetY, 28, withRingEff13: true, CombatEffectLayer.Low);
            vfx.PushCameraShake(p.TargetX, p.TargetY, 0.40f, 2.0f);
            SpawnProjectile(catalog, new RealmProjectileSpawnArgs
            {
                CasterActorIndex = p.CasterActorIndex,
                CasterGen = p.CasterGen,
                TargetActorIndex = p.TargetActorIndex,
                TargetGen = p.TargetGen,
                Skill = skill,
                SkillLevel = p.SkillLevel,
                StartX = p.TargetX,
                StartY = p.TargetY,
                TargetX = p.TargetX,
                TargetY = p.TargetY - 200f,
                CasterDir = CharacterDirection.Up,
                MotionKind = RealmProjectileMotionKind.HelixWave,
                InitialAngleDeg = 270,
                DamageOverride = -1,
                VisualOnly = true,
                ArrowIdOverride = 3,
                IsDoubleDragon = p.SkillLevel >= 7,
                IsAscendingHelix = true
            });
            return;
        }

        if (skill.ImpactEffectId >= 0)
        {
            CombatEffectLayer layer = (motion == RealmProjectileMotionKind.GroundNova || p.HasFlag(RealmProjectileFlags.IsMeteorDrop))
                ? CombatEffectLayer.Low
                : CombatEffectLayer.High;
            vfx.SpawnClassicEffect(catalog, skill.ImpactEffectId, p.TargetX, p.TargetY, layer);
        }

        if (!string.IsNullOrEmpty(skill.NovaSpriteFile))
        {
            vfx.SpawnNovaSkillSprite(skill.ClassId, skill.SkillId, 13, 27, p.TargetX, p.TargetY, CombatEffectLayer.Low, 0.65f, SpriteAnchorKind.BottomCenter);
            vfx.SpawnExpandingRingVfx(catalog, p.TargetX, p.TargetY, effectId: 15, rings: 3, raysPerRing: 10, radiusStep: 10f, ringIntervalSec: 0.10);
            vfx.PushCameraShake(p.TargetX, p.TargetY, 0.35f, 1.8f);
        }
    }
}
