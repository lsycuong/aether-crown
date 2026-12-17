using System;

namespace AetherCrown.SimCore.Ecology;

public sealed partial class EcologySystem
{
    public void TriggerBloodEclipseNow(SimWorld world)
    {
        // Disaster Budget Spacing: prevent Blizzard overlap on first 2 eclipses
        if (Eclipse.EclipseCount < 2 && Season.BlizzardActive != 0)
            Season.BlizzardActive = 0;

        Eclipse.Phase = BloodEclipsePhase.EclipseActive;
        Eclipse.ActiveTicksRemaining = DefaultEclipseActiveTicks;
        Eclipse.WaveIndex = 0;
        Eclipse.HarvestClaimedForCycle = 0;
        Eclipse.SettlementsDamagedInEclipse = 0;
        Eclipse.Wave1Fired = 0;
        Eclipse.Wave2Fired = 0;
        Eclipse.Wave3Fired = 0;
        Eclipse.EclipseCount++;

        SpawnBloodEclipseWave(world, 1);
    }

    private void StepBloodEclipse(SimWorld world, float dt)
    {
        if (Eclipse.Phase == BloodEclipsePhase.EclipseActive)
        {
            Eclipse.ActiveTicksRemaining--;
            int elapsed = DefaultEclipseActiveTicks - Eclipse.ActiveTicksRemaining;

            // Wave 1 at 0:00, Wave 2 at 1:45 (3150 ticks), Wave 3 + Apex at 3:20 (6000 ticks)
            if (Eclipse.Wave1Fired == 0) SpawnBloodEclipseWave(world, 1);
            if (Eclipse.Wave2Fired == 0 && elapsed >= 3150) SpawnBloodEclipseWave(world, 2);
            if (Eclipse.Wave3Fired == 0 && elapsed >= 6000) SpawnBloodEclipseWave(world, 3);

            if (Eclipse.ActiveTicksRemaining <= 0)
            {
                EndBloodEclipse(world);
            }
            return;
        }

        if (Eclipse.CycleTicksRemaining > 0)
            Eclipse.CycleTicksRemaining--;

        // 3 psychological beats: EarlyWarning (T-12m = 21600), BloodDusk (T-90s = 2700), EclipseActive (0)
        if (Eclipse.CycleTicksRemaining <= 0)
        {
            TriggerBloodEclipseNow(world);
            Eclipse.CycleTicksRemaining = Eclipse.CycleDurationTicks;
        }
        else if (Eclipse.CycleTicksRemaining <= 2700)
        {
            Eclipse.Phase = BloodEclipsePhase.BloodDusk;
        }
        else if (Eclipse.CycleTicksRemaining <= 21600)
        {
            Eclipse.Phase = BloodEclipsePhase.EarlyWarning;
        }
        else
        {
            Eclipse.Phase = BloodEclipsePhase.Dormant;
        }
    }

    private void SpawnBloodEclipseWave(SimWorld world, int waveIdx)
    {
        Eclipse.WaveIndex = (byte)waveIdx;
        if (waveIdx == 1) Eclipse.Wave1Fired = 1;
        else if (waveIdx == 2) Eclipse.Wave2Fired = 1;
        else Eclipse.Wave3Fired = 1;

        for (int i = 0; i < HiveCount; i++)
        {
            if (Hives[i].Active == 0) continue;
            int count = Math.Clamp(1 + Hives[i].Tier + (waveIdx == 3 ? 1 : 0), 2, 6);
            for (int u = 0; u < count; u++)
            {
                // 60% gate push, 40% weak-point flank (stealth/flying)
                string? unitOver = (u >= (count * 3) / 5)
                    ? (Hives[i].Tier >= 2 ? "aby_drake" : "aby_stalker")
                    : (waveIdx == 3 && u == 0 && Hives[i].Tier >= 3 ? "aby_wyrm" : null);
                SpawnHivePatrolUnit(world, i, isRaid: true, unitOverride: unitOver);
            }
        }
    }

    private void EndBloodEclipse(SimWorld world)
    {
        Eclipse.Phase = BloodEclipsePhase.Dormant;
        if (Eclipse.HarvestClaimedForCycle == 0 && Eclipse.SettlementsDamagedInEclipse == 0)
        {
            Eclipse.HarvestClaimedForCycle = 1;
            // Dawn Triumph Harvest (Team 0 + surviving kingdoms)
            ref var loot = ref TeamLoot[0];
            loot.GloryTokens += 4;
            loot.CrystalCores += 1;
            loot.RelicShards += 350;
            loot.EquipmentDrops += 1;
            TryRollAndGrantEgg(0, 0, EggKind.BeastBloodDrake, 0.50f, isHiveClear: false);
            world.Economy.GetTeam(0).Credits += 400;
        }
    }
}
