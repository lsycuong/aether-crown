using System;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    private void StepVisualCitizenHealingOrCourtship(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        int sid,
        long tick,
        float dt)
    {
        switch (u.State)
        {
            case CitizenState.Heal:
                if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
                {
                    float healerBoost = 1.0f + GetSettlementHealerSpeedBonus(sid); // capped <= 1.30x (PHASE_24 §2.3)
                    float elfEnclaveMult = Settlements.CountBuildings(sid, ColonyBuildingKind.EnclaveElf) > 0 ? 2.0f : 1.0f;
                    float healMult = healerBoost * elfEnclaveMult;
                    u.Hp = MathF.Min(u.MaxHp, u.Hp + 12f * healMult * dt);
                    u.StateTimerSec += dt * healMult;
                    if (u.StateTimerSec >= 2.5f && u.Hp >= u.MaxHp * 0.95f)
                    {
                        u.DiseaseId = CitizenDisease.None;
                        u.Hp = u.MaxHp;
                        ReleaseCitizenBuildingSlot(ref u);
                        u.State = u.PrevTaskState;
                        u.BubbleIcon = CitizenBubble.None;
                    }
                }
                break;

            case CitizenState.PickFlower:
                if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
                {
                    int bIdx = u.TargetBuildingIdx;
                    if (bIdx >= 0 && bIdx < Settlements.BuildingCount && Settlements.Buildings[bIdx].Kind == ColonyBuildingKind.FlowerBush)
                    {
                        Settlements.Buildings[bIdx].IsDepleted = 1;
                        Settlements.Buildings[bIdx].RegrowTimerSec = 45f;
                        Settlements.RecalculateSettlementInfrastructure(sid);
                    }
                    int partner = u.PartnerCitizenIdx;
                    if (partner >= 0 && partner < VisualCitizenCount && Citizens[partner].Alive != 0)
                    {
                        int tentIdx = Citizens[partner].TargetBuildingIdx;
                        if (tentIdx >= 0 && tentIdx < Settlements.BuildingCount)
                        {
                            u.TargetBuildingIdx = (short)tentIdx;
                            Settlements.GetBuildingInteractionPoint(tentIdx, 1, out u.TargetX, out u.TargetY);
                            u.State = CitizenState.CarryFlower;
                            u.BubbleIcon = CitizenBubble.Flower;
                            break;
                        }
                    }
                    u.State = CitizenState.Idle;
                    u.PartnerCitizenIdx = -1;
                    u.TargetBuildingIdx = -1;
                }
                break;

            case CitizenState.CarryFlower:
                if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
                {
                    int partner = u.PartnerCitizenIdx;
                    if (partner >= 0 && partner < VisualCitizenCount && Citizens[partner].Alive != 0)
                    {
                        u.State = CitizenState.GiftFlower;
                        u.StateTimerSec = 1.6f;
                        Citizens[partner].State = CitizenState.GiftFlower;
                        Citizens[partner].StateTimerSec = 1.6f;
                        Citizens[partner].BubbleIcon = CitizenBubble.Flower;
                    }
                    else
                    {
                        u.State = CitizenState.Idle;
                        u.PartnerCitizenIdx = -1;
                        u.TargetBuildingIdx = -1;
                    }
                }
                break;

            case CitizenState.GiftFlower:
                u.StateTimerSec -= dt;
                if (u.StateTimerSec <= 0f)
                {
                    int tentIdx = u.TargetBuildingIdx;
                    if (tentIdx >= 0 && tentIdx < Settlements.BuildingCount)
                    {
                        Settlements.Buildings[tentIdx].HeartTimerSec = 4.5f;
                        u.PosX = Settlements.Buildings[tentIdx].PosX;
                        u.PosY = Settlements.Buildings[tentIdx].PosY;
                    }
                    u.State = CitizenState.TentHeart;
                    u.StateTimerSec = 4.5f;
                }
                break;

            case CitizenState.TentHeart:
                u.StateTimerSec -= dt;
                if (u.StateTimerSec <= 0f)
                {
                    int tentIdx = u.TargetBuildingIdx;
                    float exitX = u.PosX;
                    float exitY = u.PosY + 20f;
                    if (tentIdx >= 0 && tentIdx < Settlements.BuildingCount)
                        Settlements.GetBuildingInteractionPoint(tentIdx, idx, out exitX, out exitY);

                    // Step back out onto doorway ring before resuming work
                    u.PosX = exitX;
                    u.PosY = exitY;
                    u.TargetX = exitX;
                    u.TargetY = exitY;

                    // Female spawns the baby on TentHeart completion (deterministic random gender)
                    if (u.Gender == CitizenGender.Female)
                    {
                        SpawnVisualCitizenRandomGender(u.TeamId, (ushort)sid, ageYears: 0, exitX + 6f, exitY + 4f, tick + idx);
                        VisualBirthCount++;
                        TryAddCitizenSound(world, "civ_tent_birth_chime", exitX, exitY);
                        if (world.Combat.RecentVfx.Count < 384)
                            world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.SanctifiedPulse, exitX, exitY, exitX, exitY, 22f, u.TeamId, 0.55f, 0xFF99BBFFu));
                    }
                    u.CourtshipCdSec = 180f;
                    u.Mood = MathF.Min(100f, u.Mood + 16f);
                    u.BubbleIcon = CitizenBubble.None;
                    u.PartnerCitizenIdx = -1;
                    u.TargetBuildingIdx = -1;
                    u.State = CitizenState.Work;
                }
                break;
        }
    }

    private static void TryAddCitizenSound(SimWorld world, string sfxId, float wx, float wy)
    {
        // Cap below RecentSounds initial capacity (128) so standalone Colony.Step stays 0-alloc.
        if (world.Combat.RecentSounds.Count < 96)
            world.Combat.RecentSounds.Add(new SoundEvent(sfxId, wx, wy));
    }
}
