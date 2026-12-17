using System;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.UI;

public static partial class InGameHudLogic
{
    /// <summary>
    /// Synchronizes selected Actor (Unit / Commander / Citizen), WorldMonster / WorldBoss, and WorldNpc
    /// fields into <see cref="UiViewStateSnapshot"/> with strictly ZERO heap allocations.
    /// </summary>
    public static void SyncSelectedActorAndWorldInspector(
        SimWorld world,
        RealmMasterCatalog? catalog,
        UiViewStateSnapshot snap,
        int selectedMonsterSlot,
        int selectedNpcSlot)
    {
        SyncSelectedActorSection(world, catalog, snap);
        SyncSelectedMonsterSection(world, snap, selectedMonsterSlot);
        SyncSelectedNpcSection(world, snap, selectedNpcSlot);
    }

    private static void SyncSelectedActorSection(SimWorld world, RealmMasterCatalog? catalog, UiViewStateSnapshot snap)
    {
        int primaryUnitSlot = FindPrimarySelectedActorUnitSlot(world);
        int citIdx = snap.SelectedCitizenIdx;

        if (primaryUnitSlot >= 0)
        {
            snap.SelectedActorUnitSlot = primaryUnitSlot;
            snap.SelectedActorIndex = ActorBuffCooldownStore.UnitToActorIndex(primaryUnitSlot);
            snap.SelectedActorTeamId = (byte)Math.Clamp(world.Store.TeamId[primaryUnitSlot], 0, 255);
            snap.SelectedActorIsCitizen = 0;
            snap.SelectedActorIsDead = (byte)((world.Store.Flags[primaryUnitSlot] & UnitFlags.Dead) != 0 ? 1 : 0);
            snap.SelectedActorProfile = world.Actors.UnitProfiles[primaryUnitSlot];
            snap.SelectedActorHp = world.Store.Hp[primaryUnitSlot];
            snap.SelectedActorMaxHp = world.Store.MaxHp[primaryUnitSlot];
            FillActorSkillsAndBuffs(world.SkillCombat.Buffs, catalog, snap.SelectedActorIndex, in snap.SelectedActorProfile, snap);
            return;
        }

        if (citIdx >= 0 && citIdx < world.Colony.VisualCitizenCount && world.Colony.Citizens[citIdx].Alive != 0)
        {
            ref readonly var cit = ref world.Colony.Citizens[citIdx];
            snap.SelectedActorUnitSlot = -1;
            snap.SelectedActorIndex = ActorBuffCooldownStore.CitizenToActorIndex(citIdx);
            snap.SelectedActorTeamId = cit.TeamId;
            snap.SelectedActorIsCitizen = 1;
            snap.SelectedActorIsDead = 0;
            snap.SelectedActorProfile = cit.Profile;
            snap.SelectedActorHp = cit.Hp;
            snap.SelectedActorMaxHp = cit.MaxHp;
            FillActorSkillsAndBuffs(world.SkillCombat.Buffs, catalog, snap.SelectedActorIndex, in snap.SelectedActorProfile, snap);
            return;
        }

        snap.SelectedActorUnitSlot = -1;
        snap.SelectedActorIndex = -1;
        snap.SelectedActorIsCitizen = 0;
        snap.SelectedActorIsDead = 0;
        snap.SelectedActorProfile = default;
        snap.SelectedActorHp = 0f;
        snap.SelectedActorMaxHp = 0f;
        snap.SelectedActorSkillCount = 0;
        snap.SelectedActorClanSkillActive = 0;
        snap.SelectedActorBuffCount = 0;
    }

    private static int FindPrimarySelectedActorUnitSlot(SimWorld world)
    {
        UnitStore store = world.Store;
        int firstAny = -1;
        int firstActor = -1;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & UnitFlags.Selected) == 0 || (store.Flags[s] & UnitFlags.Dead) != 0)
                continue;
            if ((store.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0)
                return s;
            if (firstActor < 0 && (store.Flags[s] & UnitFlags.Building) == 0 && world.Actors.UnitProfiles[s].Enabled != 0)
                firstActor = s;
            if (firstAny < 0)
                firstAny = s;
        }
        return firstActor >= 0 ? firstActor : firstAny;
    }

    private static void FillActorSkillsAndBuffs(
        ActorBuffCooldownStore store,
        RealmMasterCatalog? catalog,
        int actorIndex,
        in ActorProfileData profile,
        UiViewStateSnapshot snap)
    {
        int skillCount = 0;
        int maxSlots = ActorBuffCooldownStore.MaxSkillSlotsPerActor - 1;
        if (profile.Enabled != 0 && catalog != null)
        {
            int clsIdx = Math.Clamp((int)profile.ClassId, 0, catalog.ClassSkillsByClass.Length - 1);
            SkillDefinition[] classSkills = catalog.ClassSkillsByClass[clsIdx];
            int len = Math.Min(classSkills.Length, maxSlots);
            for (int s = 0; s < len; s++)
            {
                SkillDefinition sk = classSkills[s];
                byte skLv = profile.GetSkillLevel(sk.SkillId);
                snap.SelectedActorSkillIds[skillCount] = (short)sk.SkillId;
                snap.SelectedActorSkillLevels[skillCount] = skLv;
                snap.SelectedActorSkillCooldowns[skillCount] = store.GetCooldownRemaining(actorIndex, sk.SkillId, isClanSkill: false);
                float maxCd = 0.8f;
                if (sk.CooldownMsByLevel.Length > 0)
                {
                    int cdIdx = Math.Clamp((int)skLv, 0, sk.CooldownMsByLevel.Length - 1);
                    maxCd = MathF.Max(0.25f, sk.CooldownMsByLevel[cdIdx] * 0.001f);
                }
                snap.SelectedActorSkillMaxCooldowns[skillCount] = maxCd;
                skillCount++;
            }

            if (profile.ClanSkillId < catalog.AllClanSkills.Length && profile.ClanSkillLv > 0)
            {
                SkillDefinition clanSk = catalog.AllClanSkills[profile.ClanSkillId];
                snap.SelectedActorClanSkillActive = 1;
                snap.SelectedActorSkillIds[skillCount] = (short)profile.ClanSkillId;
                snap.SelectedActorSkillLevels[skillCount] = profile.ClanSkillLv;
                snap.SelectedActorSkillCooldowns[skillCount] = store.GetCooldownRemaining(actorIndex, profile.ClanSkillId, isClanSkill: true);
                snap.SelectedActorSkillMaxCooldowns[skillCount] = clanSk.CooldownMsByLevel.Length > 0
                    ? MathF.Max(1f, clanSk.CooldownMsByLevel[Math.Clamp((int)profile.ClanSkillLv, 0, clanSk.CooldownMsByLevel.Length - 1)] * 0.001f)
                    : 15f;
                skillCount++;
            }
            else
            {
                snap.SelectedActorClanSkillActive = 0;
            }
        }
        else
        {
            snap.SelectedActorClanSkillActive = 0;
        }
        snap.SelectedActorSkillCount = (byte)skillCount;

        CopyActiveBuffs(store, actorIndex, snap.SelectedActorBuffIds, snap.SelectedActorBuffKinds, snap.SelectedActorBuffIsDebuff, snap.SelectedActorBuffRemSec, out byte buffCount);
        snap.SelectedActorBuffCount = buffCount;
    }

    private static void SyncSelectedMonsterSection(SimWorld world, UiViewStateSnapshot snap, int selectedMonsterSlot)
    {
        WorldMonsterStore wms = world.WorldEcology.Monsters;
        if (selectedMonsterSlot >= 0 && wms.IsAliveSlot(selectedMonsterSlot))
        {
            snap.SelectedMonsterSlot = selectedMonsterSlot;
            snap.SelectedMonsterGen = wms.Gen[selectedMonsterSlot];
            snap.SelectedMonsterTemplateId = wms.TemplateId[selectedMonsterSlot];
            snap.SelectedMonsterLevel = wms.Level[selectedMonsterSlot];
            snap.SelectedMonsterIsBoss = wms.IsBoss[selectedMonsterSlot];
            snap.SelectedMonsterElement = wms.Element[selectedMonsterSlot];
            snap.SelectedMonsterHp = wms.Hp[selectedMonsterSlot];
            snap.SelectedMonsterMaxHp = wms.MaxHp[selectedMonsterSlot];
            snap.SelectedMonsterAtk = wms.Attack[selectedMonsterSlot];
            snap.SelectedMonsterDef = wms.Defense[selectedMonsterSlot];
            snap.SelectedMonsterMDef = wms.MagicDefense[selectedMonsterSlot];
            snap.SelectedMonsterX = wms.PosX[selectedMonsterSlot];
            snap.SelectedMonsterY = wms.PosY[selectedMonsterSlot];

            int mActorIdx = ActorBuffCooldownStore.WorldMonsterToActorIndex(selectedMonsterSlot);
            CopyActiveBuffs(world.SkillCombat.Buffs, mActorIdx, snap.SelectedMonsterBuffIds, snap.SelectedMonsterBuffKinds, snap.SelectedMonsterBuffIsDebuff, snap.SelectedMonsterBuffRemSec, out byte mBuffs);
            snap.SelectedMonsterBuffCount = mBuffs;
            return;
        }

        snap.SelectedMonsterSlot = -1;
        snap.SelectedMonsterGen = 0;
        snap.SelectedMonsterTemplateId = 0;
        snap.SelectedMonsterLevel = 0;
        snap.SelectedMonsterIsBoss = 0;
        snap.SelectedMonsterHp = 0.0;
        snap.SelectedMonsterMaxHp = 0.0;
        snap.SelectedMonsterBuffCount = 0;
    }

    private static void SyncSelectedNpcSection(SimWorld world, UiViewStateSnapshot snap, int selectedNpcSlot)
    {
        WorldNpcStore npcs = world.WorldEcology.Npcs;
        if ((uint)selectedNpcSlot < WorldNpcStore.Capacity && npcs.Active[selectedNpcSlot] != 0)
        {
            snap.SelectedNpcSlot = selectedNpcSlot;
            snap.SelectedNpcGen = npcs.Gen[selectedNpcSlot];
            snap.SelectedNpcTemplateId = npcs.TemplateId[selectedNpcSlot];
            snap.SelectedNpcZoneId = npcs.ZoneId[selectedNpcSlot];
            snap.SelectedNpcIsZoneChanger = npcs.IsZoneChanger[selectedNpcSlot];
            snap.SelectedNpcX = npcs.PosX[selectedNpcSlot];
            snap.SelectedNpcY = npcs.PosY[selectedNpcSlot];
            return;
        }

        snap.SelectedNpcSlot = -1;
        snap.SelectedNpcGen = 0;
        snap.SelectedNpcTemplateId = 0;
        snap.SelectedNpcIsZoneChanger = 0;
    }

    private static void CopyActiveBuffs(
        ActorBuffCooldownStore store,
        int actorIndex,
        short[] outIds,
        byte[] outKinds,
        byte[] outIsDebuff,
        float[] outRemSec,
        out byte outCount)
    {
        if ((uint)actorIndex >= ActorBuffCooldownStore.Capacity)
        {
            outCount = 0;
            return;
        }

        int count = Math.Min((int)store.ActiveBuffCount[actorIndex], ActorBuffCooldownStore.MaxActiveBuffsPerActor);
        int baseIdx = actorIndex * ActorBuffCooldownStore.MaxActiveBuffsPerActor;
        for (int i = 0; i < count; i++)
        {
            ref readonly ActorActiveBuff b = ref store.ActiveBuffs[baseIdx + i];
            outIds[i] = (short)b.BuffId;
            outKinds[i] = b.Kind;
            outIsDebuff[i] = (byte)(b.IsDebuff ? 1 : 0);
            outRemSec[i] = b.IsPassive ? 999f : MathF.Max(0f, b.RemainingSec);
        }
        outCount = (byte)count;
    }
}
