using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Ecology;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Campaign;

public sealed partial class CampaignAndDirectorSystem
{
    private void StepCampaign5Chapters1Hz(SimWorld world, long tick)
    {
        if (Campaign.Enabled == 0 || Campaign.Completed != 0) return;

        int team = PlayerTeamId;
        byte era = world.Empire.GetTeamEra(team);
        var ss = world.Colony.Settlements;
        float homeX = 500f, homeY = 500f;
        int totalPlayerPop = 0;
        bool hasLivingSettlement = false;
        for (int s = 0; s < ss.SettlementCount; s++)
        {
            if (!ss.Active[s] || ss.OwnerTeam[s] != team) continue;
            if (!hasLivingSettlement) { homeX = ss.PosX[s]; homeY = ss.PosY[s]; }
            hasLivingSettlement = true;
            totalPlayerPop += ss.Cohorts[s].TotalPopulation;
        }

        switch (Campaign.CurrentChapter)
        {
            case 1: // Chapter I: Windmill Heartlands (Ring 1 Hives + save farming village)
                if (!Campaign.Has(CampaignStoryFlags.Ch1GoblinSpawned) && tick >= 900L)
                {
                    Campaign.Set(CampaignStoryFlags.Ch1GoblinSpawned);
                    float raidX = homeX + 780f;
                    float raidY = homeY - 620f;
                    if (world.CurrentMap != null)
                    {
                        raidX = Math.Clamp(raidX, 120f, world.CurrentMap.WorldWidth - 120f);
                        raidY = Math.Clamp(raidY, 120f, world.CurrentMap.WorldHeight - 120f);
                    }
                    EnsureEnemyStoryEncounter(world, raidX, raidY, homeX, homeY, "aby_imp", 6, 0u, teamId: 1);
                    if (world.Ecology.HiveCount == 0)
                    {
                        float hiveX = Math.Clamp(homeX + 860f, 140f, (world.CurrentMap?.WorldWidth ?? 2560f) - 140f);
                        float hiveY = Math.Clamp(homeY + 480f, 140f, (world.CurrentMap?.WorldHeight ?? 2560f) - 140f);
                        world.Ecology.SpawnHive(world, HiveArchetypeKind.Pack, hiveX, hiveY, initialTier: 1, regionId: 0);
                    }
                    PushDispatch(PendingDirectorDispatchKind.CampaignNarrative, 71, (byte)team, 1, homeX, homeY);
                }

                if (!Campaign.Has(CampaignStoryFlags.Ch1VillageSaved) &&
                    hasLivingSettlement &&
                    totalPlayerPop >= 6 &&
                    (Onboarding.HasFlag(OnboardingTutorialFlags.KitchenBuilt) ||
                     Onboarding.HasFlag(OnboardingTutorialFlags.Night1Survived) ||
                     Onboarding.HasFlag(OnboardingTutorialFlags.SafetyNetUsed)))
                {
                    Campaign.Set(CampaignStoryFlags.Ch1VillageSaved);
                }

                if (Campaign.Has(CampaignStoryFlags.Ch1GoblinSpawned) &&
                    Campaign.Has(CampaignStoryFlags.Ch1VillageSaved) &&
                    Onboarding.HasFlag(OnboardingTutorialFlags.Hive1Cleared) &&
                    AreRing1HivesCleared(world))
                {
                    Campaign.CurrentChapter = 2;
                    PushDispatch(PendingDirectorDispatchKind.CampaignNarrative, 72, (byte)team, 2, homeX, homeY);
                }
                break;

            case 2: // Chapter II: Sacred Woods & Ironspine (Ring 2 Malakor Outpost + Elf/Dwarf Pact)
                if (!Campaign.Has(CampaignStoryFlags.Ch2MalakorSpawned))
                {
                    Campaign.Set(CampaignStoryFlags.Ch2MalakorSpawned);
                    Campaign.PendingChoiceKind = 1;
                    FindCampaignRegionPoint(world, homeX, homeY, targetRing: 2, preferBiome: BiomeId.IronspineCanyons, minDistPx: 1100f, out float outX, out float outY);
                    SpawnMalakorOutpost(world, outX, outY, homeX, homeY);
                    PushDispatch(PendingDirectorDispatchKind.CampaignNarrative, 73, (byte)team, 2, outX, outY);
                }

                if (!Campaign.Has(CampaignStoryFlags.Ch2OutpostCleared) &&
                    !HasLivingCampaignTaggedForces(world, UnitStore.CustomFlagCampaignCh2Malakor))
                {
                    Campaign.Set(CampaignStoryFlags.Ch2OutpostCleared);
                }

                if (era >= 2 &&
                    Campaign.Has(CampaignStoryFlags.Ch2OutpostCleared) &&
                    (Campaign.Has(CampaignStoryFlags.AlliedElfAndDwarf) || Campaign.Has(CampaignStoryFlags.ConqueredElfAndDwarf)))
                {
                    Campaign.CurrentChapter = 3;
                    PushDispatch(PendingDirectorDispatchKind.CampaignNarrative, 74, (byte)team, 3, homeX, homeY);
                }
                break;

            case 3: // Chapter III: Brimstone Marshes (Krag honor duel/pact + Malakor Marsh Fortress -> Seal #3)
                if (!Campaign.Has(CampaignStoryFlags.Ch3KragSpawned))
                {
                    Campaign.Set(CampaignStoryFlags.Ch3KragSpawned);
                    Campaign.PendingChoiceKind = 2;
                    FindCampaignRegionPoint(world, homeX, homeY, targetRing: 2, preferBiome: BiomeId.BrimstoneMarshes, minDistPx: 1400f, out float kragX, out float kragY);
                    EnsureEnemyStoryEncounter(world, kragX, kragY, homeX, homeY, "orc_wolfrider", 5, UnitStore.CustomFlagCampaignCh3Krag, teamId: 2, holdPosition: true);
                    EnsureEnemyStoryEncounter(world, kragX + 48f, kragY + 32f, homeX, homeY, "orc_warshaman", 2, UnitStore.CustomFlagCampaignCh3Krag, teamId: 2, holdPosition: true);

                    FindCampaignRegionPoint(world, homeX, homeY, targetRing: 3, preferBiome: BiomeId.CinderforgeWastes, minDistPx: 1750f, out float fortX, out float fortY);
                    SpawnMalakorFortress(world, fortX, fortY, homeX, homeY);
                    PushDispatch(PendingDirectorDispatchKind.CampaignNarrative, 75, (byte)team, 3, fortX, fortY);
                }

                if (!Campaign.Has(CampaignStoryFlags.Ch3KragResolved) &&
                    (Campaign.Has(CampaignStoryFlags.PersuadedKrag) ||
                     !HasLivingCampaignTaggedForces(world, UnitStore.CustomFlagCampaignCh3Krag)))
                {
                    Campaign.Set(CampaignStoryFlags.Ch3KragResolved);
                }

                if (!Campaign.Has(CampaignStoryFlags.MalakorDefeated) &&
                    !HasLivingCampaignTaggedForces(world, UnitStore.CustomFlagCampaignCh3MalakorFort))
                {
                    Campaign.Set(CampaignStoryFlags.MalakorDefeated);
                    Campaign.Set(CampaignStoryFlags.Seal3Cracked);
                }

                if (era >= 3 &&
                    Campaign.Has(CampaignStoryFlags.Ch3KragResolved) &&
                    Campaign.Has(CampaignStoryFlags.MalakorDefeated))
                {
                    Campaign.CurrentChapter = 4;
                    PushDispatch(PendingDirectorDispatchKind.CampaignNarrative, 76, (byte)team, 4, homeX, homeY);
                }
                break;

            case 4: // Chapter IV: Continental Council (Multi-Race Coalition + Era IV + Real Titan or Dragon)
                if (!Campaign.Has(CampaignStoryFlags.Ch4CoalitionReady) &&
                    CountHarmoniousRaces(world, team) >= 3)
                {
                    Campaign.Set(CampaignStoryFlags.Ch4CoalitionReady);
                }

                bool hasFlagshipOrDragon = world.Titans.CountTeamTitans(team) > 0 || world.Empire.CountActiveDragons(team) > 0;
                if (!Campaign.Has(CampaignStoryFlags.Ch4TitanBuilt) && era >= 4 && hasFlagshipOrDragon)
                {
                    Campaign.Set(CampaignStoryFlags.Ch4TitanBuilt);
                    PushDispatch(PendingDirectorDispatchKind.CampaignNarrative, 77, (byte)team, 4, homeX, homeY);
                }

                if (era >= 4 &&
                    Campaign.Has(CampaignStoryFlags.Ch4CoalitionReady) &&
                    Campaign.Has(CampaignStoryFlags.Ch4TitanBuilt) &&
                    hasFlagshipOrDragon)
                {
                    Campaign.CurrentChapter = 5;
                    Campaign.Set(CampaignStoryFlags.Ch5AbyssalAwakened);
                    TriggerEndgameCrisis(world, EndgameCrisisTrack.AbyssalAwakening, skipWarning: false);
                    PushDispatch(PendingDirectorDispatchKind.CampaignNarrative, 78, (byte)team, 5, homeX, homeY);
                }
                break;

            case 5: // Chapter V: Abyssal Scar Eclipse (Slay Vael-Nyx & Void Pillars in Ring 4)
                if (Campaign.Has(CampaignStoryFlags.VaelNyxDefeated) &&
                    Crisis.ObjectiveAliveMask == 0 &&
                    !IsCrisisBossAlive(world))
                {
                    Campaign.Completed = 1;
                    PushDispatch(PendingDirectorDispatchKind.CampaignNarrative, 79, (byte)team, 5, homeX, homeY);
                }
                break;
        }
    }

    private static bool AreRing1HivesCleared(SimWorld world)
    {
        for (int i = 0; i < world.Ecology.HiveCount; i++)
        {
            ref readonly var h = ref world.Ecology.Hives[i];
            if (h.Active == 0) continue;
            if (h.BiomeId == (byte)BiomeId.WindmillHeartlands || h.RegionId == 0)
                return false;
        }
        return true;
    }

    private static bool HasLivingCampaignTaggedForces(SimWorld world, uint customFlag)
    {
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.CustomFlags[s] & customFlag) != 0 && (store.Flags[s] & UnitFlags.Dead) == 0)
                return true;
        }
        return false;
    }

    private int CountHarmoniousRaces(SimWorld world, int team)
    {
        byte mask = (byte)(1 << world.Empire.GetTeamPrimaryRace(team));
        if (Campaign.Has(CampaignStoryFlags.AlliedElfAndDwarf)) mask |= 0b0110;
        if (Campaign.Has(CampaignStoryFlags.PersuadedKrag)) mask |= 0b1000;
        mask |= world.Empire.Multiracial[team].UnlockedEnclaveMask;

        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != team) continue;
            for (int r = 0; r < 4; r++)
            {
                if (ss.Cohorts[sid].GetRaceHarmony(r) >= 55 && ss.Cohorts[sid].GetRacePop(r) > 0)
                    mask |= (byte)(1 << r);
            }
        }

        int count = 0;
        for (int r = 0; r < 4; r++)
            if ((mask & (1 << r)) != 0) count++;
        return count;
    }

    private static void FindCampaignRegionPoint(
        SimWorld world,
        float homeX,
        float homeY,
        byte targetRing,
        BiomeId preferBiome,
        float minDistPx,
        out float outX,
        out float outY)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null)
        {
            outX = homeX + minDistPx;
            outY = homeY;
            return;
        }

        float mw = map.WorldWidth, mh = map.WorldHeight;
        int tw = map.TileWidth, th = map.TileHeight;
        float bestScore = -1f;
        outX = Math.Clamp(mw - homeX * 0.5f, 160f, mw - 160f);
        outY = Math.Clamp(mh - homeY * 0.5f, 160f, mh - 160f);

        for (int i = 0; i < map.Regions.Count; i++)
        {
            var reg = map.Regions[i];
            float rx = (reg.CenterTileX + 0.5f) * tw;
            float ry = (reg.CenterTileY + 0.5f) * th;
            float dx = rx - homeX, dy = ry - homeY;
            float dist = MathF.Sqrt(dx * dx + dy * dy);
            float score = dist * 0.001f;
            if (reg.Biome == preferBiome) score += 100f;
            if (reg.RingTier == targetRing) score += 40f;
            if (dist >= minDistPx) score += 20f;
            if (score > bestScore)
            {
                bestScore = score;
                outX = rx;
                outY = ry;
            }
        }

        var land = world.Pathing.GetLayer(MovementType.Land);
        int cx = Math.Clamp((int)(outX / tw), 12, map.Width - 13);
        int cy = Math.Clamp((int)(outY / th), 12, map.Height - 13);
        if (PathingWorld.TryFindNearestPassableTile(land, cx, cy, 24, out int px, out int py))
        {
            outX = (px + 0.5f) * tw;
            outY = (py + 0.5f) * th;
        }
    }

    private static void SpawnMalakorOutpost(SimWorld world, float ox, float oy, float homeX, float homeY)
    {
        if (world.Registry == null) return;
        const uint flag = UnitStore.CustomFlagCampaignCh2Malakor;
        string[] blds = { "bld_barracks", "bld_watchtower" };
        for (int i = 0; i < blds.Length; i++)
        {
            RwUnitDef? bd = world.Registry.GetUnit(blds[i]);
            if (bd == null) continue;
            UnitHandle bh = world.Economy.SpawnFromDef(world, bd, ox + (i == 0 ? 0f : -75f), oy + (i == 0 ? 0f : 45f), 1, builtInstant: true);
            if (bh.IsValid) world.Store.CustomFlags[bh.Index] |= flag;
        }
        EnsureEnemyStoryEncounter(world, ox + 55f, oy + 20f, homeX, homeY, "hum_knight", 4, flag, teamId: 1, holdPosition: true);
        EnsureEnemyStoryEncounter(world, ox - 45f, oy - 30f, homeX, homeY, "hum_arbalest", 3, flag, teamId: 1, holdPosition: true);
    }

    private static void SpawnMalakorFortress(SimWorld world, float fx, float fy, float homeX, float homeY)
    {
        if (world.Registry == null) return;
        const uint flag = UnitStore.CustomFlagCampaignCh3MalakorFort;
        (string Def, float Dx, float Dy)[] structs =
        {
            ("bld_command_citadel", 0f, 0f),
            ("bld_inferno_tower", -90f, -55f),
            ("bld_inferno_tower", 90f, 55f),
            ("bld_bastion_wall", -65f, 45f),
            ("bld_bastion_wall", 65f, -45f)
        };
        for (int i = 0; i < structs.Length; i++)
        {
            RwUnitDef? sd = world.Registry.GetUnit(structs[i].Def);
            if (sd == null) continue;
            UnitHandle sh = world.Economy.SpawnFromDef(world, sd, fx + structs[i].Dx, fy + structs[i].Dy, 1, builtInstant: true);
            if (sh.IsValid) world.Store.CustomFlags[sh.Index] |= flag;
        }
        EnsureEnemyStoryEncounter(world, fx + 45f, fy + 65f, homeX, homeY, "hum_paladin_mech", 2, flag, teamId: 1, holdPosition: true);
        EnsureEnemyStoryEncounter(world, fx - 55f, fy + 65f, homeX, homeY, "hum_steamwagon", 2, flag, teamId: 1, holdPosition: true);
    }
}
