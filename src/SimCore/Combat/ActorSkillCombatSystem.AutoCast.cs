using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Combat;

public sealed partial class ActorSkillCombatSystem
{
    public bool AutoCastEnabled { get; set; } = true;

    private void StepMpRegeneration(SimWorld world, float dt)
    {
        _mpRegenAccumSec += dt;
        if (_mpRegenAccumSec < 1.0f) return;
        _mpRegenAccumSec -= 1.0f;

        UnitStore store = world.Store;
        ActorProfileData[] profiles = world.Actors.UnitProfiles;
        int count = store.ActiveCount;
        int[] active = store.ActiveIndices;
        for (int i = 0; i < count; i++)
        {
            int s = active[i];
            ref ActorProfileData p = ref profiles[s];
            if (p.Enabled == 0 || p.CurrentMp >= p.MaxMp) continue;
            int regen = Math.Max(4, p.MaxMp / 25);
            p.CurrentMp = Math.Min(p.MaxMp, p.CurrentMp + regen);
        }

        int cCount = world.Colony.VisualCitizenCount;
        VisualCitizenSlot[] cits = world.Colony.Citizens;
        for (int i = 0; i < cCount; i++)
        {
            ref VisualCitizenSlot c = ref cits[i];
            if (c.Alive == 0 || c.Profile.Enabled == 0 || c.Profile.CurrentMp >= c.Profile.MaxMp) continue;
            int regen = Math.Max(4, c.Profile.MaxMp / 25);
            c.Profile.CurrentMp = Math.Min(c.Profile.MaxMp, c.Profile.CurrentMp + regen);
        }
    }

    private void StepAutoCastForUnits(SimWorld world, RealmMasterCatalog catalog)
    {
        if (!AutoCastEnabled) return;

        UnitStore store = world.Store;
        int activeCount = store.ActiveCount;
        if (activeCount == 0) return;

        ActorProfileData[] profiles = world.Actors.UnitProfiles;
        ActorMotionState[] motions = world.ActorMotions.UnitMotions;
        int[] active = store.ActiveIndices;
        UnitFlags[] flagsArr = store.Flags;
        long tick = world.TickNumber;
        int staggerMask = activeCount > 4096 ? 7 : (activeCount > 1024 ? 3 : 1);
        Span<int> nearby = stackalloc int[24];

        for (int i = 0; i < activeCount; i++)
        {
            int s = active[i];
            ref readonly ActorProfileData profile = ref profiles[s];
            if (profile.Enabled == 0) continue;

            UnitFlags flags = flagsArr[s];
            if ((flags & (UnitFlags.Building | UnitFlags.Dead | UnitFlags.UnderConstruction | UnitFlags.CarriedInTransport)) != 0)
                continue;

            SyncPassiveSkillsIfNeeded(catalog, s, in profile);

            if (((i + tick) & staggerMask) != 0)
                continue;

            if (Buffs.IsCrowdControlled(s))
                continue;

            if (motions[s].AnimState == (byte)CharacterAnimState.Attack)
                continue;

            if (HasPendingApproachForCaster(s))
                continue;

            OrderType curOrd = store.Order[s];
            if (curOrd is OrderType.Move or OrderType.Stop or OrderType.Build or OrderType.Repair or OrderType.Reclaim or OrderType.LoadCargo)
                continue;

            int myTeam = store.TeamId[s];
            float myX = store.PosX[s];
            float myY = store.PosY[s];

            int targetSlot = FindBestHostileTargetForUnit(world, store, s, myTeam, myX, myY, nearby);
            if (targetSlot < 0) continue;

            float targetX = myX, targetY = myY;
            TryGetActorPosition(world, targetSlot, out targetX, out targetY, out _, out _);
            int clusterCount = CountHostilesNear(world, store, myTeam, targetX, targetY, 96f, nearby);
            if (SelectBestSkillForActor(catalog, s, in profile, clusterCount, out int chosenSkillId, out bool isClan))
            {
                bool manualHold = curOrd == OrderType.HoldPosition ||
                    (curOrd == OrderType.None && (store.ControlLockFlags[s] & (uint)Command.ControlLockFlags.ManualLock) != 0);
                TryCastSkill(world, s, chosenSkillId, targetSlot, isClan, allowApproach: !manualHold);
            }
        }
    }

    /// <summary>
    /// Auto-casts the optimal unlocked skill for a hunting/defending citizen against a hostile unit slot.
    /// </summary>
    public bool TryAutoCastForCitizen(SimWorld world, int citizenIdx, int targetUnitSlot)
    {
        RealmMasterCatalog? catalog = world.Actors.Catalog;
        if (catalog == null || !catalog.IsLoaded) return false;
        if ((uint)citizenIdx >= (uint)world.Colony.VisualCitizenCount) return false;

        ref VisualCitizenSlot cit = ref world.Colony.Citizens[citizenIdx];
        if (cit.Alive == 0 || cit.Profile.Enabled == 0) return false;

        int actorIndex = ActorBuffCooldownStore.CitizenToActorIndex(citizenIdx);
        SyncPassiveSkillsIfNeeded(catalog, actorIndex, in cit.Profile);
        if (Buffs.IsCrowdControlled(actorIndex)) return false;

        int clusterCount = 1;
        if (TryGetActorPosition(world, targetUnitSlot, out float tgtX, out float tgtY, out _, out _))
        {
            Span<int> nearby = stackalloc int[12];
            clusterCount = CountHostilesNear(world, world.Store, cit.TeamId, tgtX, tgtY, 96f, nearby);
        }

        if (!SelectBestSkillForActor(catalog, actorIndex, in cit.Profile, clusterCount, out int skillId, out bool isClan))
            return false;

        SkillCastOutcome outcome = TryCastSkill(world, actorIndex, skillId, targetUnitSlot, isClan);
        return outcome.Status == SkillCastStatus.Executed;
    }

    /// <summary>
    /// Resolves the effective engage range (in pixels) of the actor's best ready/primary offensive skill
    /// against <paramref name="targetActorIdx"/> so hunt movement aligns 1:1 with skill <c>Range</c> (0-alloc).
    /// </summary>
    public float GetActiveSkillEngageRange(SimWorld world, int actorIndex, in ActorProfileData profile, int targetActorIdx)
    {
        RealmMasterCatalog? catalog = world.Actors.Catalog;
        if (catalog == null || !catalog.IsLoaded || profile.Enabled == 0)
            return ComputeEffectiveSkillRange(world, actorIndex, targetActorIdx, 30);

        SkillDefinition[] classSkills = catalog.GetClassSkills(profile.ClassId);
        int bestRange = 30;
        int bestScore = int.MinValue;
        for (int i = 0; i < classSkills.Length; i++)
        {
            SkillDefinition s = classSkills[i];
            if (s.IsPassive || s.Archetype == SkillArchetype.SelfBuff) continue;
            byte lv = profile.GetSkillLevel(s.SkillId);
            if (lv == 0 || profile.Level < ActorProgressionSystem.RequiredLevelForNext(s, 0)) continue;
            if (Buffs.GetCooldownRemaining(actorIndex, s.SkillId, isClanSkill: false) > 0f) continue;
            int mpCost = ActorBuffCooldownStore.ReadLevelValue(s.MpCostByLevel, lv);
            if (profile.CurrentMp < mpCost) continue;

            int score = 40 + s.SkillId * 18 + lv * 4 + (s.IsAoe ? 20 : 0);
            if (score > bestScore)
            {
                bestScore = score;
                bestRange = s.Range;
            }
        }

        if (bestScore == int.MinValue)
        {
            SkillDefinition? basic = catalog.GetClassSkill(profile.ClassId, 0);
            if (basic != null) bestRange = basic.Range;
        }
        return ComputeEffectiveSkillRange(world, actorIndex, targetActorIdx, bestRange);
    }

    /// <summary>
    /// Casts a player-triggered hotkey skill slot (<c>0..5</c> mapped to Q/W/E/R or 1..6) for all selected enabled units/citizens.
    /// Returns number of actors that accepted the cast.
    /// </summary>
    public int TryCastHotkeyForSelected(SimWorld world, int hotkeyIndex, float cursorWorldX, float cursorWorldY, int selectedCitizenIdx = -1)
    {
        RealmMasterCatalog? catalog = world.Actors.Catalog;
        if (catalog == null || !catalog.IsLoaded || hotkeyIndex == -1 || hotkeyIndex < -2) return 0;

        int casted = 0;
        UnitStore store = world.Store;
        Span<int> nearby = stackalloc int[24];

        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & (UnitFlags.Selected | UnitFlags.Active | UnitFlags.Dead)) != (UnitFlags.Selected | UnitFlags.Active))
                continue;
            ref readonly ActorProfileData profile = ref world.Actors.UnitProfiles[s];
            if (profile.Enabled == 0) continue;

            if (!ResolveHotkeySkill(catalog, in profile, hotkeyIndex, out int skillId, out bool isClan))
                continue;

            int targetSlot = FindNearestHostileNearPoint(world, store, store.TeamId[s], cursorWorldX, cursorWorldY, 240f, nearby);
            if (targetSlot < 0)
                targetSlot = FindBestHostileTargetForUnit(world, store, s, store.TeamId[s], store.PosX[s], store.PosY[s], nearby);

            if (TryCastSkill(world, s, skillId, targetSlot, isClan).Accepted)
                casted++;
        }

        if (selectedCitizenIdx >= 0 && selectedCitizenIdx < world.Colony.VisualCitizenCount)
        {
            ref readonly VisualCitizenSlot c = ref world.Colony.Citizens[selectedCitizenIdx];
            if (c.Alive != 0 && c.Profile.Enabled != 0 &&
                ResolveHotkeySkill(catalog, in c.Profile, hotkeyIndex, out int skillId, out bool isClan))
            {
                int targetSlot = FindNearestHostileNearPoint(world, store, c.TeamId, cursorWorldX, cursorWorldY, 240f, nearby);
                int actorIdx = ActorBuffCooldownStore.CitizenToActorIndex(selectedCitizenIdx);
                if (TryCastSkill(world, actorIdx, skillId, targetSlot, isClan).Accepted)
                    casted++;
            }
        }

        return casted;
    }

    private static bool ResolveHotkeySkill(RealmMasterCatalog catalog, in ActorProfileData profile, int hotkeyIndex, out int skillId, out bool isClan)
    {
        skillId = 0;
        isClan = false;
        if (hotkeyIndex == -2)
        {
            if (profile.ClanSkillId != ActorProfileData.NoClanSkill && profile.ClanSkillLv > 0)
            {
                skillId = profile.ClanSkillId;
                isClan = true;
                return true;
            }
            return false;
        }

        SkillDefinition[] classSkills = catalog.GetClassSkills(profile.ClassId);
        if ((uint)hotkeyIndex < (uint)classSkills.Length)
        {
            SkillDefinition s = classSkills[hotkeyIndex];
            if (s.IsPassive || profile.GetSkillLevel(s.SkillId) == 0 ||
                profile.Level < ActorProgressionSystem.RequiredLevelForNext(s, 0))
                return false;
            skillId = s.SkillId;
            return true;
        }

        if (hotkeyIndex == classSkills.Length && profile.ClanSkillId != ActorProfileData.NoClanSkill && profile.ClanSkillLv > 0)
        {
            skillId = profile.ClanSkillId;
            isClan = true;
            return true;
        }
        return false;
    }

    private bool SelectBestSkillForActor(
        RealmMasterCatalog catalog,
        int actorIndex,
        in ActorProfileData profile,
        int enemyClusterCount,
        out int chosenSkillId,
        out bool isClanSkill)
    {
        chosenSkillId = 0;
        isClanSkill = false;

        // 1. Clan buff if unlocked and not yet active
        if (profile.ClanSkillId != ActorProfileData.NoClanSkill && profile.ClanSkillLv > 0)
        {
            SkillDefinition? clanSk = catalog.GetClanSkill(profile.ClanSkillId);
            if (clanSk != null && !clanSk.IsPassive &&
                Buffs.GetCooldownRemaining(actorIndex, clanSk.SkillId, isClanSkill: true) <= 0f)
            {
                int mpCost = ActorBuffCooldownStore.ReadLevelValue(clanSk.MpCostByLevel, profile.ClanSkillLv);
                BuffDefinition? bDef = clanSk.ApplyBuffId >= 0 ? catalog.GetBuff(clanSk.ApplyBuffId) : null;
                if (profile.CurrentMp >= mpCost && (bDef == null || !Buffs.HasBuff(actorIndex, bDef.Kind)))
                {
                    chosenSkillId = clanSk.SkillId;
                    isClanSkill = true;
                    return true;
                }
            }
        }

        SkillDefinition[] classSkills = catalog.GetClassSkills(profile.ClassId);
        int bestSkillId = -1;
        int bestScore = int.MinValue;

        for (int i = 0; i < classSkills.Length; i++)
        {
            SkillDefinition s = classSkills[i];
            if (s.IsPassive) continue;
            byte lv = profile.GetSkillLevel(s.SkillId);
            if (lv == 0 || profile.Level < ActorProgressionSystem.RequiredLevelForNext(s, 0)) continue;
            if (Buffs.GetCooldownRemaining(actorIndex, s.SkillId, isClanSkill: false) > 0f) continue;

            int mpCost = ActorBuffCooldownStore.ReadLevelValue(s.MpCostByLevel, lv);
            if (profile.CurrentMp < mpCost) continue;

            if (s.Archetype == SkillArchetype.SelfBuff)
            {
                BuffDefinition? bDef = s.ApplyBuffId >= 0 ? catalog.GetBuff(s.ApplyBuffId) : null;
                if (bDef != null && Buffs.HasBuff(actorIndex, bDef.Kind))
                    continue;
                // Prioritize entering battle with self buff ready
                int buffScore = 300 + lv * 5;
                if (buffScore > bestScore)
                {
                    bestScore = buffScore;
                    bestSkillId = s.SkillId;
                }
                continue;
            }

            int score = 40 + s.SkillId * 18 + lv * 4;
            if (s.IsAoe && enemyClusterCount >= 2)
                score += 120 + enemyClusterCount * 10;
            else if (s.IsAoe)
                score += 20;

            if (score > bestScore)
            {
                bestScore = score;
                bestSkillId = s.SkillId;
            }
        }

        if (bestSkillId >= 0)
        {
            chosenSkillId = bestSkillId;
            return true;
        }

        // Fallback to basic skillId = 0 if ready
        SkillDefinition? basic = catalog.GetClassSkill(profile.ClassId, 0);
        if (basic != null && Buffs.GetCooldownRemaining(actorIndex, 0, isClanSkill: false) <= 0f)
        {
            int mp = ActorBuffCooldownStore.ReadLevelValue(basic.MpCostByLevel, Math.Max(1, (int)profile.SkillLv0));
            if (profile.CurrentMp >= mp)
            {
                chosenSkillId = 0;
                return true;
            }
        }
        return false;
    }

    private int FindBestHostileTargetForUnit(SimWorld world, UnitStore store, int unitSlot, int myTeam, float myX, float myY, Span<int> scratch)
    {
        int explicitTarget = store.TargetSlot[unitSlot];
        if ((uint)explicitTarget < UnitStore.Capacity &&
            store.Gen[explicitTarget] == store.TargetGen[unitSlot] &&
            (store.Flags[explicitTarget] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) == UnitFlags.Active &&
            AreTeamsHostile(world, myTeam, store.TeamId[explicitTarget]))
        {
            return explicitTarget;
        }

        float searchR = MathF.Max(220f, store.AttackRange[unitSlot] + 80f);
        if (world.SpatialGrid.HasCells)
        {
            int mob = FindNearestHostileNearPoint(world, store, myTeam, myX, myY, searchR, scratch, excludeSlot: unitSlot);
            if (mob >= 0) return mob;
        }
        return FindNearestHostileWorldMonster(world, myTeam, myX, myY, searchR, scratch);
    }

    private int FindNearestHostileNearPoint(SimWorld world, UnitStore store, int myTeam, float px, float py, float radius, Span<int> scratch, int excludeSlot = -1)
    {
        if (!world.SpatialGrid.HasCells) return -1;
        int n = world.SpatialGrid.QueryRadius(store, px, py, radius, SpatialHashGrid.PlaneGround, scratch);
        int best = -1;
        float bestDistSq = radius * radius;
        for (int i = 0; i < n; i++)
        {
            int c = scratch[i];
            if (c == excludeSlot) continue;
            if ((store.Flags[c] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active) continue;
            if (!AreTeamsHostile(world, myTeam, store.TeamId[c])) continue;
            float dx = store.PosX[c] - px;
            float dy = store.PosY[c] - py;
            float dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = c;
            }
        }
        return best;
    }

    private int CountHostilesNear(SimWorld world, UnitStore store, int myTeam, float cx, float cy, float radius, Span<int> scratch)
    {
        int count = 0;
        if (world.SpatialGrid.HasCells)
        {
            int n = world.SpatialGrid.QueryRadius(store, cx, cy, radius, SpatialHashGrid.PlaneGround, scratch);
            float radSq = radius * radius;
            for (int i = 0; i < n; i++)
            {
                int c = scratch[i];
                if ((store.Flags[c] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active) continue;
                if (!AreTeamsHostile(world, myTeam, store.TeamId[c])) continue;
                float dx = store.PosX[c] - cx;
                float dy = store.PosY[c] - cy;
                if (dx * dx + dy * dy <= radSq) count++;
            }
        }
        count += CountWorldMonstersNear(world, myTeam, cx, cy, radius, scratch);
        return Math.Max(1, count);
    }
}
