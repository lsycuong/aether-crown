using System;

namespace AetherCrown.SimCore.Colony;

/// <summary>
/// Zero-allocation fixed-capacity SoA storage for AETHER CROWN Settlements (T0..T3),
/// Colony Civic Buildings, and Cohort demographics.
/// </summary>
public sealed partial class SettlementStore
{
    public const int MaxSettlements = 128;
    public const int MaxColonyBuildings = 512;

    public readonly bool[] Active = new bool[MaxSettlements];
    public readonly byte[] OwnerTeam = new byte[MaxSettlements];
    public readonly SettlementTier[] Tier = new SettlementTier[MaxSettlements];
    public readonly SettlementProfession[] Profession = new SettlementProfession[MaxSettlements];
    public readonly CharterStance[] Stance = new CharterStance[MaxSettlements];
    public readonly SettlementStatusFlags[] StatusFlags = new SettlementStatusFlags[MaxSettlements];
    public readonly float[] PosX = new float[MaxSettlements];
    public readonly float[] PosY = new float[MaxSettlements];
    public readonly int[] TileX = new int[MaxSettlements];
    public readonly int[] TileY = new int[MaxSettlements];
    public readonly float[] Hp = new float[MaxSettlements];
    public readonly float[] MaxHp = new float[MaxSettlements];
    public readonly float[] Prosperity = new float[MaxSettlements];
    public readonly float[] Loyalty = new float[MaxSettlements];
    public readonly float[] StockAlloy = new float[MaxSettlements];
    public readonly float[] StockFuel = new float[MaxSettlements];
    public readonly float[] StockRations = new float[MaxSettlements];
    public readonly float[] FestivalTimerSec = new float[MaxSettlements];
    public readonly float[] FestivalCooldownSec = new float[MaxSettlements];
    public readonly float[] HighProsperitySec = new float[MaxSettlements];
    public readonly int[] HallBuildingIdx = new int[MaxSettlements];
    public readonly byte[] KitchenMealMode = new byte[MaxSettlements]; // 0=Frugal, 1=Hearty, 2=Feast
    public readonly byte[] MainHallLevel = new byte[MaxSettlements];   // 1..10
    public readonly byte[] IsMainHallUpgrading = new byte[MaxSettlements];
    public readonly float[] MainHallUpgradeDurationSec = new float[MaxSettlements];
    public readonly float[] MainHallUpgradeRemainingSec = new float[MaxSettlements];
    public readonly SettlementCohortSlot[] Cohorts = new SettlementCohortSlot[MaxSettlements];

    public readonly ColonyBuildingSlot[] Buildings = new ColonyBuildingSlot[MaxColonyBuildings];

    public int SettlementCount { get; private set; }
    public int BuildingCount { get; private set; }

    public void Clear()
    {
        Array.Clear(Active);
        Array.Clear(OwnerTeam);
        Array.Clear(Tier);
        Array.Clear(Profession);
        Array.Clear(Stance);
        Array.Clear(StatusFlags);
        Array.Clear(PosX);
        Array.Clear(PosY);
        Array.Clear(TileX);
        Array.Clear(TileY);
        Array.Clear(Hp);
        Array.Clear(MaxHp);
        Array.Clear(Prosperity);
        Array.Clear(Loyalty);
        Array.Clear(StockAlloy);
        Array.Clear(StockFuel);
        Array.Clear(StockRations);
        Array.Clear(FestivalTimerSec);
        Array.Clear(FestivalCooldownSec);
        Array.Clear(HighProsperitySec);
        Array.Fill(HallBuildingIdx, -1);
        Array.Fill(KitchenMealMode, (byte)1);
        Array.Fill(MainHallLevel, (byte)1);
        Array.Clear(IsMainHallUpgrading);
        Array.Clear(MainHallUpgradeDurationSec);
        Array.Clear(MainHallUpgradeRemainingSec);
        Array.Clear(Cohorts);
        Array.Clear(Buildings);
        SettlementCount = 0;
        BuildingCount = 0;
    }

    internal void RestoreCounts(int settlementCount, int buildingCount)
    {
        SettlementCount = Math.Clamp(settlementCount, 0, MaxSettlements);
        BuildingCount = Math.Clamp(buildingCount, 0, MaxColonyBuildings);
    }

    public int FindNearestSettlement(int teamId, float wx, float wy)
    {
        int best = -1;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < SettlementCount; i++)
        {
            if (!Active[i] || OwnerTeam[i] != teamId) continue;
            float dx = PosX[i] - wx, dy = PosY[i] - wy;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; best = i; }
        }
        return best;
    }

    public int CreateSettlement(
        byte ownerTeam,
        SettlementTier tier,
        SettlementProfession profession,
        float wx,
        float wy,
        int tileX,
        int tileY,
        float initialRations = 260f,
        float initialAlloy = 260f,
        float initialFuel = 60f,
        byte initialHallLevel = 0)
    {
        for (int i = 0; i < MaxSettlements; i++)
        {
            if (Active[i]) continue;
            byte hallLv = initialHallLevel > 0
                ? Math.Clamp(initialHallLevel, (byte)1, MaxMainHallLevel)
                : GetDefaultHallLevelForTier(tier);
            Active[i] = true;
            OwnerTeam[i] = ownerTeam;
            Tier[i] = tier;
            MainHallLevel[i] = hallLv;
            IsMainHallUpgrading[i] = 0;
            MainHallUpgradeDurationSec[i] = 0f;
            MainHallUpgradeRemainingSec[i] = 0f;
            Profession[i] = profession;
            Stance[i] = CharterStance.Standard;
            StatusFlags[i] = SettlementStatusFlags.None;
            PosX[i] = wx;
            PosY[i] = wy;
            TileX[i] = tileX;
            TileY[i] = tileY;
            MaxHp[i] = MathF.Max(GetTierMaxHp(tier), GetMainHallMaxHp(hallLv));
            Hp[i] = MaxHp[i];
            Prosperity[i] = tier >= SettlementTier.MarketTownT2 ? 65f : 50f;
            Loyalty[i] = 80f;
            StockAlloy[i] = initialAlloy;
            StockFuel[i] = initialFuel;
            StockRations[i] = initialRations;
            FestivalTimerSec[i] = 0f;
            FestivalCooldownSec[i] = 0f;
            HighProsperitySec[i] = 0f;
            KitchenMealMode[i] = 1;

            ref var ch = ref Cohorts[i];
            ch = default;
            ch.SettlementId = (ushort)i;
            ch.PopCap = (ushort)GetBasePopCap(tier);
            ch.AvgHunger = 20;
            ch.AvgMood = 78;
            ch.AvgFatigue = 15;

            int hallIdx = AddBuilding(i, ColonyBuildingKind.SettlementHall, wx, wy, tileX, tileY);
            HallBuildingIdx[i] = hallIdx;
            if (i >= SettlementCount) SettlementCount = i + 1;
            return i;
        }
        return -1;
    }

    public int AddBuilding(int settlementId, ColonyBuildingKind kind, float wx, float wy, int tileX, int tileY)
    {
        if ((uint)settlementId >= MaxSettlements || !Active[settlementId]) return -1;
        for (int i = 0; i < MaxColonyBuildings; i++)
        {
            if (Buildings[i].Active != 0) continue;
            byte slots = kind switch
            {
                ColonyBuildingKind.Kitchen => 6,
                ColonyBuildingKind.DanceFloor => 10,
                ColonyBuildingKind.Tent => 6,
                ColonyBuildingKind.HospitalSanctum => 6,
                ColonyBuildingKind.Farm4Season => 4,
                ColonyBuildingKind.Cemetery => 16,
                _ => 2
            };
            float hp = kind switch
            {
                ColonyBuildingKind.SettlementHall => MaxHp[settlementId],
                ColonyBuildingKind.WardBanner => GetWardBannerMaxHp(1),
                ColonyBuildingKind.FlowerBush => 120f,
                _ => 650f
            };
            byte bLevel = kind == ColonyBuildingKind.SettlementHall ? Math.Clamp(MainHallLevel[settlementId], (byte)1, MaxMainHallLevel) : (byte)1;
            Buildings[i] = new ColonyBuildingSlot
            {
                Active = 1,
                TeamId = OwnerTeam[settlementId],
                SettlementId = (ushort)settlementId,
                Kind = kind,
                PosX = wx,
                PosY = wy,
                TileX = tileX,
                TileY = tileY,
                Hp = hp,
                MaxHp = hp,
                MaxServiceSlots = slots,
                OccupiedSlots = 0,
                IsDepleted = 0,
                Level = bLevel,
                IsUpgrading = 0,
                UpgradeDurationSec = 0f,
                UpgradeRemainingSec = 0f,
                RegrowTimerSec = 0f,
                HeartTimerSec = 0f
            };
            if (i >= BuildingCount) BuildingCount = i + 1;
            RecalculateSettlementInfrastructure(settlementId);
            return i;
        }
        return -1;
    }

    public void RecalculateSettlementInfrastructure(int sid)
    {
        if ((uint)sid >= MaxSettlements || !Active[sid]) return;
        int tents = 0, kitchens = 0, dances = 0, meds = 0, bushes = 0;
        for (int i = 0; i < BuildingCount; i++)
        {
            ref readonly var b = ref Buildings[i];
            if (b.Active == 0 || b.SettlementId != sid) continue;
            switch (b.Kind)
            {
                case ColonyBuildingKind.Tent: tents++; break;
                case ColonyBuildingKind.Kitchen: kitchens += b.MaxServiceSlots; break;
                case ColonyBuildingKind.DanceFloor: dances += b.MaxServiceSlots; break;
                case ColonyBuildingKind.HospitalSanctum: meds += b.MaxServiceSlots; break;
                case ColonyBuildingKind.FlowerBush:
                    if (b.IsDepleted == 0) bushes++;
                    break;
            }
        }
        ref var c = ref Cohorts[sid];
        c.PopCap = (ushort)(GetBasePopCap(Tier[sid]) + tents * 6);
        c.KitchenSlots = (byte)Math.Min(255, kitchens);
        c.DanceSlots = (byte)Math.Min(255, dances);
        c.MedSlots = (byte)Math.Min(255, meds);
        c.FlowerBushAvail = (byte)Math.Min(255, bushes);
    }

    public int CountBuildings(int settlementId, ColonyBuildingKind kind)
    {
        int n = 0;
        for (int i = 0; i < BuildingCount; i++)
        {
            ref readonly var b = ref Buildings[i];
            if (b.Active != 0 && b.SettlementId == settlementId && b.Kind == kind)
                n++;
        }
        return n;
    }

    public int FindNearestAvailableBuilding(int settlementId, ColonyBuildingKind kind, float x, float y, bool requireFreeSlot = true, bool requireNonDepleted = true)
    {
        int best = -1;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < BuildingCount; i++)
        {
            ref readonly var b = ref Buildings[i];
            if (b.Active == 0 || b.SettlementId != settlementId || b.Kind != kind) continue;
            if (requireNonDepleted && b.IsDepleted != 0) continue;
            if (requireFreeSlot && b.OccupiedSlots >= b.MaxServiceSlots) continue;
            float dx = b.PosX - x;
            float dy = b.PosY - y;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = i;
            }
        }
        return best;
    }

    public int FindColonyBuildingAtWorldPoint(float wx, float wy, int restrictTeamId = -1)
    {
        int best = -1;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < BuildingCount; i++)
        {
            ref readonly var b = ref Buildings[i];
            if (b.Active == 0 || b.Kind == ColonyBuildingKind.FlowerBush) continue;
            if (restrictTeamId >= 0 && b.TeamId != restrictTeamId) continue;

            SettlementTier tier = (uint)b.SettlementId < MaxSettlements ? Tier[b.SettlementId] : SettlementTier.HamletT1;
            GetVisualHitBounds(b.Kind, tier, out float halfW, out float topH, out float botH);
            if (wx < b.PosX - halfW || wx > b.PosX + halfW || wy < b.PosY - topH || wy > b.PosY + botH)
                continue;

            float dx = wx - b.PosX, dy = wy - b.PosY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = i;
            }
        }
        return best;
    }

    public int FindSettlementAtWorldPoint(float wx, float wy, int restrictTeamId = -1, float radiusPx = 72f)
    {
        int best = -1;
        float bestD2 = radiusPx * radiusPx;
        for (int i = 0; i < SettlementCount; i++)
        {
            if (!Active[i]) continue;
            if (restrictTeamId >= 0 && OwnerTeam[i] != restrictTeamId) continue;
            float dx = wx - PosX[i], dy = wy - PosY[i];
            float d2 = dx * dx + dy * dy;
            if (d2 <= bestD2)
            {
                bestD2 = d2;
                best = i;
            }
        }
        if (best >= 0) return best;

        int bIdx = FindColonyBuildingAtWorldPoint(wx, wy, restrictTeamId);
        return bIdx >= 0 ? Buildings[bIdx].SettlementId : -1;
    }

    public static void GetVisualHitBounds(
        ColonyBuildingKind kind,
        SettlementTier tier,
        out float halfW,
        out float topH,
        out float botH)
    {
        switch (kind)
        {
            case ColonyBuildingKind.SettlementHall:
                if (tier >= SettlementTier.CitadelT3) { halfW = 58f; topH = 92f; botH = 38f; }
                else if (tier == SettlementTier.MarketTownT2) { halfW = 50f; topH = 80f; botH = 32f; }
                else { halfW = 44f; topH = 68f; botH = 28f; }
                break;
            case ColonyBuildingKind.Farm4Season:
                halfW = 46f; topH = 44f; botH = 32f;
                break;
            case ColonyBuildingKind.GrandSanctum:
                halfW = 48f; topH = 74f; botH = 30f;
                break;
            case ColonyBuildingKind.Wayshrine:
                halfW = 32f; topH = 52f; botH = 24f;
                break;
            case ColonyBuildingKind.WardBanner:
                halfW = 30f; topH = 62f; botH = 22f;
                break;
            default:
                halfW = 36f; topH = 58f; botH = 26f;
                break;
        }
    }

    public static bool IsBlockingBuildingKind(ColonyBuildingKind kind) => kind is
        ColonyBuildingKind.SettlementHall or
        ColonyBuildingKind.Tent or
        ColonyBuildingKind.Kitchen or
        ColonyBuildingKind.DanceFloor or
        ColonyBuildingKind.HospitalSanctum or
        ColonyBuildingKind.Cemetery or
        ColonyBuildingKind.Hatchery or
        ColonyBuildingKind.BreedingPen or
        ColonyBuildingKind.GrandSanctum or
        ColonyBuildingKind.Wayshrine or
        ColonyBuildingKind.EnclaveHuman or
        ColonyBuildingKind.EnclaveElf or
        ColonyBuildingKind.EnclaveDwarf or
        ColonyBuildingKind.EnclaveOrc or
        ColonyBuildingKind.WardBanner;

    public static void GetBuildingFootprint(
        ColonyBuildingKind kind,
        SettlementTier tier,
        out float halfW,
        out float halfH,
        out float doorOffsetY)
    {
        switch (kind)
        {
            case ColonyBuildingKind.SettlementHall:
                if (tier >= SettlementTier.CitadelT3) { halfW = 42f; halfH = 30f; doorOffsetY = 46f; }
                else if (tier == SettlementTier.MarketTownT2) { halfW = 35f; halfH = 25f; doorOffsetY = 40f; }
                else { halfW = 29f; halfH = 21f; doorOffsetY = 36f; }
                break;
            case ColonyBuildingKind.Tent:
                halfW = 22f; halfH = 16f; doorOffsetY = 29f;
                break;
            case ColonyBuildingKind.Wayshrine:
            case ColonyBuildingKind.WardBanner:
                halfW = 19f; halfH = 15f; doorOffsetY = 26f;
                break;
            case ColonyBuildingKind.GrandSanctum:
                halfW = 32f; halfH = 23f; doorOffsetY = 38f;
                break;
            case ColonyBuildingKind.Kitchen:
            case ColonyBuildingKind.DanceFloor:
            case ColonyBuildingKind.HospitalSanctum:
            case ColonyBuildingKind.Cemetery:
            case ColonyBuildingKind.Hatchery:
            case ColonyBuildingKind.BreedingPen:
            case ColonyBuildingKind.EnclaveHuman:
            case ColonyBuildingKind.EnclaveElf:
            case ColonyBuildingKind.EnclaveDwarf:
            case ColonyBuildingKind.EnclaveOrc:
                halfW = 25f; halfH = 18f; doorOffsetY = 32f;
                break;
            default:
                halfW = 0f; halfH = 0f; doorOffsetY = 12f;
                break;
        }
    }

    public void GetBuildingInteractionPoint(int buildingIdx, int slotSeed, out float ix, out float iy)
    {
        ref readonly var b = ref Buildings[buildingIdx];
        SettlementTier tier = (uint)b.SettlementId < MaxSettlements ? Tier[b.SettlementId] : SettlementTier.HamletT1;
        GetBuildingFootprint(b.Kind, tier, out float hw, out _, out float doorY);
        float spread = ((slotSeed % 5) - 2) * MathF.Min(12f, MathF.Max(6f, hw * 0.42f));
        ix = b.PosX + spread;
        iy = b.PosY + doorY;
    }

    public void SyncBuildingFootprints(SimWorld world)
    {
        if (world.CurrentMap == null) return;
        int tw = world.CurrentMap.TileWidth;
        int th = world.CurrentMap.TileHeight;
        for (int i = 0; i < BuildingCount; i++)
        {
            ref var b = ref Buildings[i];
            if (b.Active == 0 || b.FootprintRegistered != 0) continue;
            b.FootprintRegistered = 1;
            if (!IsBlockingBuildingKind(b.Kind)) continue;

            SettlementTier tier = (uint)b.SettlementId < MaxSettlements ? Tier[b.SettlementId] : SettlementTier.HamletT1;
            GetBuildingFootprint(b.Kind, tier, out float hw, out float hh, out float doorY);
            world.Props.ClearBlockingPropsInWorldRect(world, b.PosX - hw - 14f, b.PosX + hw + 14f, b.PosY - hh - 10f, b.PosY + doorY + 12f);
            int minTx = Math.Clamp((int)MathF.Floor((b.PosX - hw * 0.72f) / tw), 0, world.CurrentMap.Width - 1);
            int maxTx = Math.Clamp((int)MathF.Floor((b.PosX + hw * 0.72f) / tw), 0, world.CurrentMap.Width - 1);
            int minTy = Math.Clamp((int)MathF.Floor((b.PosY - hh * 0.72f) / th), 0, world.CurrentMap.Height - 1);
            float maxBodyY = MathF.Min(b.PosY + hh * 0.72f, b.PosY + doorY - 12f);
            int maxTy = Math.Clamp((int)MathF.Floor(maxBodyY / th), minTy, world.CurrentMap.Height - 1);
            world.Pathing.SetBuildingFootprint(minTx, minTy, maxTx - minTx + 1, maxTy - minTy + 1, blocked: true);
        }
    }

    public static float GetTierMaxHp(SettlementTier tier) => tier switch
    {
        SettlementTier.CitadelT3 => 16000f,
        SettlementTier.MarketTownT2 => 7500f,
        SettlementTier.HamletT1 => 3500f,
        _ => 1800f
    };

    public static int GetBasePopCap(SettlementTier tier) => tier switch
    {
        SettlementTier.CitadelT3 => 120,
        SettlementTier.MarketTownT2 => 54,
        SettlementTier.HamletT1 => 18,
        _ => 0
    };

    public static float GetSupplyRadiusPx(SettlementTier tier, int tilePx = AetherCrown.Map.OpenWorldGenerator.TilePx) => tier switch
    {
        SettlementTier.CitadelT3 => 32f * tilePx,
        SettlementTier.MarketTownT2 => 26f * tilePx,
        SettlementTier.HamletT1 => 22f * tilePx,
        _ => 18f * tilePx
    };

    public static float GetUpgradeAlloyCost(SettlementTier current) => current switch
    {
        SettlementTier.OutpostT0 => 200f,
        SettlementTier.HamletT1 => 450f,
        SettlementTier.MarketTownT2 => 1100f,
        _ => 999999f
    };

    public static double GetUpgradeCrownsCost(SettlementTier current) => current switch
    {
        SettlementTier.OutpostT0 => 200.0,
        SettlementTier.HamletT1 => 500.0,
        SettlementTier.MarketTownT2 => 1200.0,
        _ => 999999.0
    };
}
