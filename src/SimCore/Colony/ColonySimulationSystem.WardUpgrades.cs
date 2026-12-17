using System;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    /// <summary>
    /// Starts a Rise-of-Kingdoms style timed resource upgrade for a Settlement Main Hall (Lv 1..10).
    /// </summary>
    public bool TryStartMainHallUpgrade(SimWorld world, int sid)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid]) return false;
        byte curLv = Math.Clamp(Settlements.MainHallLevel[sid], (byte)1, SettlementStore.MaxMainHallLevel);
        if (curLv >= SettlementStore.MaxMainHallLevel) return false;
        if (Settlements.IsMainHallUpgrading[sid] != 0) return false;

        SettlementStore.GetMainHallUpgradeCost(curLv, out float alloyCost, out double crownsCost, out float rationsCost, out float fuelCost, out float durationSec);
        TeamState team = world.Economy.GetTeam(Settlements.OwnerTeam[sid]);
        if (!world.InstantBuildEnabled)
        {
            if (team.Credits < crownsCost ||
                Settlements.StockAlloy[sid] < alloyCost ||
                Settlements.StockRations[sid] < rationsCost ||
                Settlements.StockFuel[sid] < fuelCost)
                return false;

            team.Credits -= crownsCost;
            Settlements.StockAlloy[sid] -= alloyCost;
            Settlements.StockRations[sid] -= rationsCost;
            Settlements.StockFuel[sid] -= fuelCost;
        }

        if (world.InstantBuildEnabled || durationSec <= 0.01f)
        {
            CompleteMainHallUpgrade(world, sid);
            return true;
        }

        Settlements.IsMainHallUpgrading[sid] = 1;
        Settlements.MainHallUpgradeDurationSec[sid] = durationSec;
        Settlements.MainHallUpgradeRemainingSec[sid] = durationSec;
        _activeUpgradeCount++;
        int hallIdx = Settlements.HallBuildingIdx[sid];
        if ((uint)hallIdx < (uint)Settlements.BuildingCount && Settlements.Buildings[hallIdx].Active != 0)
        {
            Settlements.Buildings[hallIdx].IsUpgrading = 1;
            Settlements.Buildings[hallIdx].UpgradeDurationSec = durationSec;
            Settlements.Buildings[hallIdx].UpgradeRemainingSec = durationSec;
        }
        world.Combat.RecentSounds.Add(new SoundEvent("forge_anvil_clang", Settlements.PosX[sid], Settlements.PosY[sid]));
        return true;
    }

    internal void CompleteMainHallUpgrade(SimWorld world, int sid)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid]) return;
        byte curLv = Math.Clamp(Settlements.MainHallLevel[sid], (byte)1, SettlementStore.MaxMainHallLevel);
        byte nextLv = (byte)Math.Min((int)SettlementStore.MaxMainHallLevel, curLv + 1);
        Settlements.MainHallLevel[sid] = nextLv;
        if (Settlements.IsMainHallUpgrading[sid] != 0 && _activeUpgradeCount > 0) _activeUpgradeCount--;
        Settlements.IsMainHallUpgrading[sid] = 0;
        Settlements.MainHallUpgradeDurationSec[sid] = 0f;
        Settlements.MainHallUpgradeRemainingSec[sid] = 0f;

        SettlementTier targetTier = SettlementStore.GetTierForMainHallLevel(nextLv);
        if (Settlements.Tier[sid] < targetTier)
            Settlements.Tier[sid] = targetTier;

        float newMaxHp = MathF.Max(SettlementStore.GetTierMaxHp(Settlements.Tier[sid]), SettlementStore.GetMainHallMaxHp(nextLv));
        Settlements.MaxHp[sid] = newMaxHp;
        Settlements.Hp[sid] = newMaxHp;

        int hallIdx = Settlements.HallBuildingIdx[sid];
        if ((uint)hallIdx < (uint)Settlements.BuildingCount && Settlements.Buildings[hallIdx].Active != 0)
        {
            ref var hb = ref Settlements.Buildings[hallIdx];
            hb.Level = nextLv;
            hb.IsUpgrading = 0;
            hb.UpgradeDurationSec = 0f;
            hb.UpgradeRemainingSec = 0f;
            hb.MaxHp = newMaxHp;
            hb.Hp = newMaxHp;
            hb.FootprintRegistered = 0;
        }
        Settlements.SyncBuildingFootprints(world);
        Settlements.RecalculateSettlementInfrastructure(sid);
        world.Combat.RecentSounds.Add(new SoundEvent("dynasty_succession_bell", Settlements.PosX[sid], Settlements.PosY[sid]));
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.SanctifiedPulse, Settlements.PosX[sid], Settlements.PosY[sid], Settlements.PosX[sid], Settlements.PosY[sid], 96f, Settlements.OwnerTeam[sid], 0.90f, 0xFFDD66FFu));
    }

    /// <summary>
    /// Starts a RoK-style timed resource upgrade for a Ward Banner / Formation Tower (Lv 1..10),
    /// strictly capped so its level can never exceed the owning Settlement's Main Hall level.
    /// </summary>
    public bool TryStartWardBannerUpgrade(SimWorld world, int buildingIdx)
    {
        if ((uint)buildingIdx >= (uint)Settlements.BuildingCount) return false;
        ref var b = ref Settlements.Buildings[buildingIdx];
        if (b.Active == 0 || b.Kind != ColonyBuildingKind.WardBanner || b.IsUpgrading != 0) return false;
        int sid = b.SettlementId;
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid]) return false;

        byte curLv = Math.Clamp(b.Level == 0 ? (byte)1 : b.Level, (byte)1, SettlementStore.MaxWardBannerLevel);
        byte hallLv = Math.Clamp(Settlements.MainHallLevel[sid], (byte)1, SettlementStore.MaxMainHallLevel);
        if (curLv >= SettlementStore.MaxWardBannerLevel || curLv >= hallLv)
            return false;

        SettlementStore.GetWardBannerUpgradeCost(curLv, out float alloyCost, out double crownsCost, out float rationsCost, out float fuelCost, out float durationSec);
        TeamState team = world.Economy.GetTeam(b.TeamId);
        if (!world.InstantBuildEnabled)
        {
            if (team.Credits < crownsCost ||
                Settlements.StockAlloy[sid] < alloyCost ||
                Settlements.StockRations[sid] < rationsCost ||
                Settlements.StockFuel[sid] < fuelCost)
                return false;

            team.Credits -= crownsCost;
            Settlements.StockAlloy[sid] -= alloyCost;
            Settlements.StockRations[sid] -= rationsCost;
            Settlements.StockFuel[sid] -= fuelCost;
        }

        if (world.InstantBuildEnabled || durationSec <= 0.01f)
        {
            CompleteWardBannerUpgrade(world, buildingIdx);
            return true;
        }

        b.IsUpgrading = 1;
        b.UpgradeDurationSec = durationSec;
        b.UpgradeRemainingSec = durationSec;
        _activeUpgradeCount++;
        world.Combat.RecentSounds.Add(new SoundEvent("forge_anvil_clang", b.PosX, b.PosY));
        return true;
    }

    internal void CompleteWardBannerUpgrade(SimWorld world, int buildingIdx)
    {
        if ((uint)buildingIdx >= (uint)Settlements.BuildingCount) return;
        ref var b = ref Settlements.Buildings[buildingIdx];
        if (b.Active == 0 || b.Kind != ColonyBuildingKind.WardBanner) return;
        int sid = b.SettlementId;
        byte hallLv = (uint)sid < SettlementStore.MaxSettlements && Settlements.Active[sid]
            ? Math.Clamp(Settlements.MainHallLevel[sid], (byte)1, SettlementStore.MaxMainHallLevel)
            : SettlementStore.MaxWardBannerLevel;

        byte curLv = Math.Clamp(b.Level == 0 ? (byte)1 : b.Level, (byte)1, SettlementStore.MaxWardBannerLevel);
        byte nextLv = (byte)Math.Min(Math.Min((int)SettlementStore.MaxWardBannerLevel, (int)hallLv), curLv + 1);
        b.Level = nextLv;
        if (b.IsUpgrading != 0 && _activeUpgradeCount > 0) _activeUpgradeCount--;
        b.IsUpgrading = 0;
        b.UpgradeDurationSec = 0f;
        b.UpgradeRemainingSec = 0f;
        float maxHp = SettlementStore.GetWardBannerMaxHp(nextLv);
        b.MaxHp = maxHp;
        b.Hp = maxHp;
        world.Combat.RecentSounds.Add(new SoundEvent("sanctum_seal_open", b.PosX, b.PosY));
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.SanctifiedPulse, b.PosX, b.PosY, b.PosX, b.PosY, 64f, b.TeamId, 0.70f, 0x66E8D8FFu));
    }

    /// <summary>
    /// Applies combat damage from Bosses or Boss-led monsters to a Colony building.
    /// </summary>
    public bool DamageColonyBuilding(SimWorld world, int buildingIdx, float damage)
    {
        if ((uint)buildingIdx >= (uint)Settlements.BuildingCount || damage <= 0f) return false;
        ref var b = ref Settlements.Buildings[buildingIdx];
        if (b.Active == 0) return false;

        b.Hp = MathF.Max(0f, b.Hp - damage);
        int sid = b.SettlementId;
        if (b.Kind == ColonyBuildingKind.SettlementHall && (uint)sid < SettlementStore.MaxSettlements && Settlements.Active[sid])
        {
            Settlements.Hp[sid] = b.Hp;
            Settlements.StatusFlags[sid] |= SettlementStatusFlags.UnderSiege;
        }

        if (b.Hp > 0f) return false;

        if (b.Kind != ColonyBuildingKind.SettlementHall)
        {
            b.Active = 0;
            if (b.IsUpgrading != 0 && _activeUpgradeCount > 0) _activeUpgradeCount--;
        b.IsUpgrading = 0;
            if ((uint)sid < SettlementStore.MaxSettlements && Settlements.Active[sid])
                Settlements.RecalculateSettlementInfrastructure(sid);
            world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, b.PosX, b.PosY, b.PosX, b.PosY, 44f, b.TeamId, 0.65f, 0xFF8844FFu));
        }
        else
        {
            b.Hp = MathF.Max(1f, b.MaxHp * 0.05f);
            if ((uint)sid < SettlementStore.MaxSettlements && Settlements.Active[sid])
                Settlements.Hp[sid] = b.Hp;
        }
        return true;
    }
}
