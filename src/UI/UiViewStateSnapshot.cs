using System;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Combat;

namespace AetherCrown.UI;

public enum StrategicZoomTier : byte
{
    VillageLife = 1, // >= 1.35x (exit < 1.30x)
    TacticalRts = 2, // 0.65x .. 1.34x
    EmpireAtlas = 3  // < 0.65x (exit >= 0.70x)
}

public enum EmpireDrawerKind : sbyte
{
    None = -1,
    RoyalCourt = 0, // F6: Triều Đình, Luật Pháp & Ngoại Giao
    Society = 1,    // F7: Đời Sống Dân Cư, Học Viện & Gia Phả
    WarForge = 2,   // F8: Xưởng Rèn Cổ Ngữ & Tùy Biến Quân
    Hatchery = 3,   // F9: Trại Thuần Dưỡng Rồng & Thánh Địa Thần
    AstralSpire = 4 // F10: Astral Summoning Spire & Dynasty
}

public enum MapOverlayLens : byte
{
    MilitarySupply = 0,     // F1
    LifeAndHealth = 1,      // F2
    DiplomacyAndRaces = 2,  // F3
    ResourcesAndEcology = 3,// F4
    SeasonAndDisaster = 4   // F5
}

public enum DispatchSeverity : byte
{
    Green = 0,
    Yellow = 1,
    Red = 2
}

public enum DispatchActionType : byte
{
    None = 0,
    JumpCamera = 1,
    PumpRations = 2,
    HoldFestival = 3,
    SendEscort = 4,
    OpenDrawer = 5,
    AcceptTradePact = 6,
    AcceptAlliance = 7,
    AcceptPeace = 8,
    SendReliefAid = 9,
    ResolveEventOpt1 = 10
}

/// <summary>
/// Fixed-layout Dispatch Feed card (zero heap strings in SimStep).
/// </summary>
public struct DispatchCardState
{
    public ushort CardId;       // 1..27 (DSP_01..DSP_27) or 53..55
    public byte Severity;       // 0=Green, 1=Yellow, 2=Red
    public byte ActionType;     // DispatchActionType
    public short TargetId;      // SettlementId / CommanderId / DrawerId / TeamId
    public float GraceSecLeft;  // Countdown to auto-hide / default action
    public float WorldX;
    public float WorldY;
    public uint SequenceId;
    public byte SourceTeamId;
    public byte ExtraArg;
}

public struct SettlementSummaryState
{
    public bool Active;
    public ushort SettlementId;
    public byte Tier;
    public byte MainHallLevel;
    public byte IsMainHallUpgrading;
    public byte MainHallUpgradeProgressPct;
    public ushort Population;
    public ushort PopCap;
    public int Rations;
    public int Alloy;
    public byte AvgMood;
    public ushort StrikeCount;
    public ushort SickCount;
    public byte TombstoneCount;
    public byte StatusMask;
    public float WorldX;
    public float WorldY;
}

/// <summary>
/// One-way zero-allocation bridge between SimCore and AETHER CROWN Godot HUD (PHASE_09 §7).
/// </summary>
public sealed class UiViewStateSnapshot
{
    public const int MaxDispatchCards = 16;
    public const int MaxSettlementSummaries = 16;

    public int Crowns;
    public int CrownsNetPerMin;
    public int RelicShards;
    public int GloryTokens;
    public int RelicCores;
    public int CitizenTotal;
    public int PopCap;
    public int RationsTotal;
    public int AlloyTotal;
    public int AetherFuelTotal;
    public byte SettlementCount;
    public byte ActiveConvoyCount;
    public ushort TotalStrikeCount;
    public ushort TotalSickCount;
    public ushort TotalTombstoneCount;
    public byte HappinessAvg = 78;
    public byte EraIndex = 1;       // 1..4 (I..IV)
    public byte SeasonIndex = 0;    // 0=Spring, 1=Summer, 2=Autumn, 3=Winter
    public byte DayPhase = 0;       // 0=Day, 1=Dusk, 2=Night, 3=Dawn
    public byte EclipsePhase = 0;   // 0=Dormant, 1=Warn, 2=Dusk, 3=Active
    public int TotalEggs;
    public int Faith;
    public int FaithMax = 500;
    public float MiracleCooldownSec;
    public byte PatronDeityId;
    public byte EraMilestoneBits;
    public bool EraAscendReady;
    public bool PeacefulFallbackReady;
    public byte AuxSupplyUsed;
    public byte AuxSupplyCap;
    public ushort Crests;
    public byte BlueprintCount;
    public byte IncubationActiveCount;
    public byte RebirthEggCount;
    public byte RaceLawId;
    public byte UnityFestivalActive;
    public byte ActiveBossCount;
    public bool BossActive;
    public string BossTitle = "";
    public float BossHpRatio;
    public float BossShieldRatio;
    public float BossWingBreak01;
    public float BossInterrupt01;
    public byte BossStaggered;
    public byte RationWarningCount;
    public byte ActiveDrawerMask;   // 0 = none open
    public EmpireDrawerKind ActiveDrawer = EmpireDrawerKind.None;
    public MapOverlayLens ActiveLens = MapOverlayLens.MilitarySupply;
    public StrategicZoomTier ZoomTier = StrategicZoomTier.TacticalRts;
    public float CameraZoom = 1.0f;
    public bool SelectionManualLocked;
    public int SelectedCitizenIdx = -1;
    public int SelectedColonyBuildingIdx = -1;
    public int SelectedWaygateIdx = -1;
    public int SelectedTerraStructIdx = -1;
    public byte CampaignChapter;
    public byte OnboardingStage;
    public byte ObjectiveStep;       // 0 = done/sandbox, 1..4 = live step
    public byte ObjectiveMask;       // sub-goal completion bits 0..7
    public float ObjectiveTargetX;
    public float ObjectiveTargetY;
    public int ObjectiveTargetBldIdx = -1;
    public float ObjectiveNightCountdownSec;
    public byte UnlockedDrawerMask;
    public byte ActiveCrisisTrack;
    public byte CrisisProgressPct;
    public byte ActiveAscensionTier;

    // Zero-alloc selected Actor / Monster / Boss / NPC inspector snapshot
    public int SelectedActorUnitSlot = -1;
    public int SelectedActorIndex = -1;
    public byte SelectedActorTeamId;
    public byte SelectedActorIsCitizen;
    public byte SelectedActorIsDead;
    public ActorProfileData SelectedActorProfile;
    public float SelectedActorHp;
    public float SelectedActorMaxHp;
    public byte SelectedActorSkillCount;
    public byte SelectedActorClanSkillActive;
    public readonly short[] SelectedActorSkillIds = new short[ActorBuffCooldownStore.MaxSkillSlotsPerActor];
    public readonly byte[] SelectedActorSkillLevels = new byte[ActorBuffCooldownStore.MaxSkillSlotsPerActor];
    public readonly float[] SelectedActorSkillCooldowns = new float[ActorBuffCooldownStore.MaxSkillSlotsPerActor];
    public readonly float[] SelectedActorSkillMaxCooldowns = new float[ActorBuffCooldownStore.MaxSkillSlotsPerActor];
    public byte SelectedActorBuffCount;
    public readonly short[] SelectedActorBuffIds = new short[ActorBuffCooldownStore.MaxActiveBuffsPerActor];
    public readonly byte[] SelectedActorBuffKinds = new byte[ActorBuffCooldownStore.MaxActiveBuffsPerActor];
    public readonly byte[] SelectedActorBuffIsDebuff = new byte[ActorBuffCooldownStore.MaxActiveBuffsPerActor];
    public readonly float[] SelectedActorBuffRemSec = new float[ActorBuffCooldownStore.MaxActiveBuffsPerActor];

    public int SelectedMonsterSlot = -1;
    public uint SelectedMonsterGen;
    public short SelectedMonsterTemplateId;
    public ushort SelectedMonsterLevel;
    public byte SelectedMonsterIsBoss;
    public byte SelectedMonsterElement;
    public double SelectedMonsterHp;
    public double SelectedMonsterMaxHp;
    public float SelectedMonsterAtk;
    public float SelectedMonsterDef;
    public float SelectedMonsterMDef;
    public float SelectedMonsterX;
    public float SelectedMonsterY;
    public byte SelectedMonsterBuffCount;
    public readonly short[] SelectedMonsterBuffIds = new short[ActorBuffCooldownStore.MaxActiveBuffsPerActor];
    public readonly byte[] SelectedMonsterBuffKinds = new byte[ActorBuffCooldownStore.MaxActiveBuffsPerActor];
    public readonly byte[] SelectedMonsterBuffIsDebuff = new byte[ActorBuffCooldownStore.MaxActiveBuffsPerActor];
    public readonly float[] SelectedMonsterBuffRemSec = new float[ActorBuffCooldownStore.MaxActiveBuffsPerActor];

    public int SelectedNpcSlot = -1;
    public uint SelectedNpcGen;
    public short SelectedNpcTemplateId;
    public byte SelectedNpcZoneId;
    public byte SelectedNpcIsZoneChanger;
    public byte SelectedNpcChatIdx;
    public byte SelectedNpcDialogOpen;
    public float SelectedNpcX;
    public float SelectedNpcY;

    public void ClearSelectedWorldTargets()
    {
        SelectedMonsterSlot = -1;
        SelectedMonsterGen = 0;
        SelectedMonsterBuffCount = 0;
        SelectedNpcSlot = -1;
        SelectedNpcGen = 0;
        SelectedNpcDialogOpen = 0;
    }

    public readonly DispatchCardState[] DispatchRing = new DispatchCardState[MaxDispatchCards];
    public byte DispatchCount;
    public uint DispatchVersion;
    private uint _nextSeq = 1;

    public readonly SettlementSummaryState[] Settlements = new SettlementSummaryState[MaxSettlementSummaries];

    public static StrategicZoomTier ResolveZoomTier(float zoom, StrategicZoomTier current)
    {
        return current switch
        {
            StrategicZoomTier.VillageLife => zoom < 1.30f
                ? (zoom < 0.65f ? StrategicZoomTier.EmpireAtlas : StrategicZoomTier.TacticalRts)
                : StrategicZoomTier.VillageLife,
            StrategicZoomTier.EmpireAtlas => zoom >= 0.70f
                ? (zoom >= 1.35f ? StrategicZoomTier.VillageLife : StrategicZoomTier.TacticalRts)
                : StrategicZoomTier.EmpireAtlas,
            _ => zoom >= 1.35f
                ? StrategicZoomTier.VillageLife
                : (zoom < 0.65f ? StrategicZoomTier.EmpireAtlas : StrategicZoomTier.TacticalRts)
        };
    }

    public void UpdateCameraZoom(float zoom)
    {
        CameraZoom = zoom;
        ZoomTier = ResolveZoomTier(zoom, ZoomTier);
    }

    public void SetActiveDrawer(EmpireDrawerKind drawer)
    {
        ActiveDrawer = drawer;
        ActiveDrawerMask = drawer == EmpireDrawerKind.None ? (byte)0 : (byte)(1 << (int)drawer);
    }

    public uint PushDispatch(
        ushort cardId,
        DispatchSeverity severity,
        DispatchActionType actionType,
        short targetId,
        float graceSeconds,
        float worldX = 0f,
        float worldY = 0f,
        byte sourceTeamId = 0,
        byte extraArg = 0,
        bool deduplicate = false)
    {
        if (deduplicate)
        {
            for (int i = 0; i < DispatchCount; i++)
            {
                if (DispatchRing[i].CardId == cardId && DispatchRing[i].SourceTeamId == sourceTeamId && DispatchRing[i].TargetId == targetId)
                {
                    DispatchRing[i].GraceSecLeft = graceSeconds;
                    DispatchVersion++;
                    return DispatchRing[i].SequenceId;
                }
            }
        }
        if (DispatchCount >= MaxDispatchCards)
        {
            for (int i = 1; i < MaxDispatchCards; i++)
                DispatchRing[i - 1] = DispatchRing[i];
            DispatchCount = MaxDispatchCards - 1;
        }

        uint seq = _nextSeq++;
        DispatchRing[DispatchCount++] = new DispatchCardState
        {
            CardId = cardId,
            Severity = (byte)severity,
            ActionType = (byte)actionType,
            TargetId = targetId,
            GraceSecLeft = graceSeconds,
            WorldX = worldX,
            WorldY = worldY,
            SequenceId = seq,
            SourceTeamId = sourceTeamId,
            ExtraArg = extraArg
        };
        DispatchVersion++;
        return seq;
    }

    public bool DismissDispatchBySeq(uint seq)
    {
        for (int i = 0; i < DispatchCount; i++)
        {
            if (DispatchRing[i].SequenceId != seq) continue;
            RemoveDispatchAt(i);
            return true;
        }
        return false;
    }

    public void TickDispatches(float dt)
    {
        if (dt <= 0f || DispatchCount == 0) return;
        for (int i = DispatchCount - 1; i >= 0; i--)
        {
            if (DispatchRing[i].GraceSecLeft <= 0f) continue; // persistent until handled
            DispatchRing[i].GraceSecLeft -= dt;
            if (DispatchRing[i].GraceSecLeft <= 0f)
                RemoveDispatchAt(i);
        }
    }

    public void ClearDispatches()
    {
        DispatchCount = 0;
        DispatchVersion++;
    }

    private void RemoveDispatchAt(int index)
    {
        for (int j = index + 1; j < DispatchCount; j++)
            DispatchRing[j - 1] = DispatchRing[j];
        DispatchCount--;
        DispatchRing[DispatchCount] = default;
        DispatchVersion++;
    }
}
