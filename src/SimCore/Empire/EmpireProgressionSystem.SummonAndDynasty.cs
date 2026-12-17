using System;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;

namespace AetherCrown.SimCore.Empire;

public sealed partial class EmpireProgressionSystem
{
    /// <summary>
    /// 3 Ethical Gameplay-Earned Banners (Astral Spire Summoning — 0 paywall, deterministic RNG, Wishlist 100%, No-Dupe Blueprints).
    /// </summary>
    public bool TryPullBanner(SimWorld world, int teamId, SummonBannerKind banner, int pullCount)
    {
        if ((uint)teamId >= MaxTeams || (pullCount != 1 && pullCount != 10)) return false;
        ref var bn = ref Banners[teamId * MaxBanners + (int)banner];
        ref var fs = ref ForgeStates[teamId];

        if (banner == SummonBannerKind.GuildDispatch && bn.WeeklyPullsUsed + pullCount > Banner3WeeklyCap)
            return false;

        if (!world.InstantBuildEnabled)
        {
            if (banner == SummonBannerKind.HallOfCrowns)
            {
                if (world.Ecology.TeamLoot[teamId].GloryTokens < pullCount) return false;
                world.Ecology.TeamLoot[teamId].GloryTokens -= pullCount;
            }
            else if (banner == SummonBannerKind.ArcaneReliquary)
            {
                if (world.Ecology.TeamLoot[teamId].CrystalCores < pullCount) return false;
                world.Ecology.TeamLoot[teamId].CrystalCores -= pullCount;
            }
            else
            {
                int crownCost = pullCount == 10 ? 4500 : 500;
                if (world.Economy.GetTeam(teamId).Credits < crownCost) return false;
                world.Economy.GetTeam(teamId).Credits -= crownCost;
            }
        }

        for (int p = 0; p < pullCount; p++)
            ExecuteSinglePull(world, teamId, banner, ref bn, ref fs);
        return true;
    }

    private void ExecuteSinglePull(SimWorld world, int teamId, SummonBannerKind banner, ref BannerRuntimeState bn, ref TeamForgeAndSummonState fs)
    {
        bn.TotalPulls++;
        bn.HighPityCounter++;
        bn.MidPityCounter++;
        if (banner == SummonBannerKind.GuildDispatch) bn.WeeklyPullsUsed++;

        float roll = (NextXorshift32(ref bn.RngState) % 10000u) / 10000f;

        if (banner == SummonBannerKind.HallOfCrowns)
        {
            float mythicRate = bn.HighPityCounter >= Banner1HardPity ? 1.0f : (bn.HighPityCounter >= 36 ? 0.02f + (bn.HighPityCounter - 35) * 0.04f : 0.02f);
            bool hitMythic = roll < mythicRate;
            bool hitEpic = !hitMythic && (bn.MidPityCounter >= Banner1MidPity || roll < mythicRate + 0.12f);

            if (hitMythic)
            {
                bn.HighPityCounter = 0;
                bn.MidPityCounter = 0;
                ushort target = bn.WishlistTargetId < EmpireCatalogs.MaxHeroPool ? bn.WishlistTargetId : (ushort)3;
                bool wonWishlist = bn.GuaranteedWishlist != 0 || (NextXorshift32(ref bn.RngState) & 1) == 0;
                ushort heroId = wonWishlist ? target : (ushort)(3 + (NextXorshift32(ref bn.RngState) % 4));
                bn.GuaranteedWishlist = wonWishlist ? (byte)0 : (byte)1;
                GrantHeroStarOrCrest(teamId, heroId, isMythic: true, ref bn, ref fs);
            }
            else if (hitEpic)
            {
                bn.MidPityCounter = 0;
                ushort heroId = (ushort)(4 + (NextXorshift32(ref bn.RngState) % 6));
                GrantHeroStarOrCrest(teamId, heroId, isMythic: false, ref bn, ref fs);
            }
            else
            {
                ushort heroId = (ushort)(10 + (NextXorshift32(ref bn.RngState) % 6));
                GrantHeroStarOrCrest(teamId, heroId, isMythic: false, ref bn, ref fs, isRare: true);
            }
        }
        else if (banner == SummonBannerKind.ArcaneReliquary)
        {
            float mythicRate = bn.HighPityCounter >= Banner2HardPity ? 1.0f : (bn.HighPityCounter >= 26 ? 0.04f + (bn.HighPityCounter - 25) * 0.06f : 0.04f);
            bool hitHigh = roll < mythicRate;
            bool hitMid = !hitHigh && (bn.MidPityCounter >= Banner2MidPity || roll < mythicRate + 0.20f);

            if (hitHigh)
            {
                bn.HighPityCounter = 0;
                bn.MidPityCounter = 0;
                // Smart No-Dupe Blueprints first!
                int availBp = -1;
                for (int bp = 0; bp < 10; bp++)
                    if ((fs.BlueprintUnlockedMask & (1 << bp)) == 0) { availBp = bp; break; }
                if (availBp >= 0)
                {
                    fs.BlueprintUnlockedMask |= (ushort)(1 << availBp);
                    bn.LastPullCatalogId = (ushort)(1000 + availBp);
                    bn.LastPullWasNew = 1;
                }
                else
                {
                    ushort itemCat = (ushort)(11 + (NextXorshift32(ref bn.RngState) % 7));
                    GrantItem(world, teamId, itemCat, ItemRarity.Mythic);
                    bn.LastPullCatalogId = itemCat;
                    bn.LastPullWasNew = 0;
                }
                bn.LastPullRarity = (byte)ItemRarity.Mythic;
            }
            else if (hitMid)
            {
                bn.MidPityCounter = 0;
                ushort itemCat = (ushort)(1 + (NextXorshift32(ref bn.RngState) % 10));
                GrantItem(world, teamId, itemCat, ItemRarity.Epic);
                bn.LastPullCatalogId = itemCat;
                bn.LastPullRarity = (byte)ItemRarity.Epic;
                int rId = (int)(NextXorshift32(ref bn.RngState) % 12);
                TeamRuneStock[teamId * 36 + rId * 3 + 1]++;
            }
            else
            {
                world.Ecology.TeamLoot[teamId].RelicShards += 60;
                bn.LastPullCatalogId = 1;
                bn.LastPullRarity = (byte)ItemRarity.Rare;
            }
        }
        else // GuildDispatch (Crowns, Weekly Cap 15)
        {
            bool hitEpic = bn.HighPityCounter >= Banner3HardPity || roll < 0.10f;
            if (hitEpic)
            {
                bn.HighPityCounter = 0;
                ushort itemCat = (ushort)(1 + (NextXorshift32(ref bn.RngState) % 9));
                GrantItem(world, teamId, itemCat, ItemRarity.Epic);
                GrantEgg(teamId, (BeastSpeciesId)(NextXorshift32(ref bn.RngState) % 5), 1);
                bn.LastPullCatalogId = itemCat;
                bn.LastPullRarity = (byte)ItemRarity.Epic;
            }
            else
            {
                GrantItem(world, teamId, (ushort)(1 + (NextXorshift32(ref bn.RngState) % 6)), roll < 0.45f ? ItemRarity.Rare : ItemRarity.Uncommon);
                bn.LastPullRarity = roll < 0.45f ? (byte)ItemRarity.Rare : (byte)ItemRarity.Uncommon;
            }
        }
    }

    private void GrantHeroStarOrCrest(int teamId, ushort heroId, bool isMythic, ref BannerRuntimeState bn, ref TeamForgeAndSummonState fs, bool isRare = false)
    {
        int idx = teamId * EmpireCatalogs.MaxHeroPool + Math.Clamp((int)heroId, 0, EmpireCatalogs.MaxHeroPool - 1);
        byte cur = HeroStars[idx];
        bn.LastPullCatalogId = heroId;
        bn.LastPullRarity = (byte)(isMythic ? ItemRarity.Mythic : (isRare ? ItemRarity.Rare : ItemRarity.Epic));
        if (cur == 0)
        {
            HeroStars[idx] = 1;
            bn.LastPullWasNew = 1;
        }
        else if (cur < 5)
        {
            HeroStars[idx] = (byte)(cur + 1);
            bn.LastPullWasNew = 0;
        }
        else
        {
            fs.AetherCrests += (ushort)(isMythic ? 30 : 10);
            bn.LastPullWasNew = 0;
        }
    }

    public bool TryExchangeCrestsForStar(int teamId, ushort heroId, bool isMythic)
    {
        if ((uint)teamId >= MaxTeams || heroId >= EmpireCatalogs.MaxHeroPool) return false;
        ref var fs = ref ForgeStates[teamId];
        ushort cost = (ushort)(isMythic ? 60 : 20);
        if (fs.AetherCrests < cost) return false;
        int idx = teamId * EmpireCatalogs.MaxHeroPool + heroId;
        if (HeroStars[idx] >= 5) return false;
        fs.AetherCrests -= cost;
        HeroStars[idx] = (byte)Math.Min(5, HeroStars[idx] + 1);
        return true;
    }

    /// <summary>
    /// Dynasty Succession (Watchlist #13):
    /// Ageless (Elf/Dwarf/Dragonblood) never decay. Human/Orc pass 100% Stars, Level,
    /// Skills &amp; all 6 Gear Slots to Heir + stamp Heirloom Seal onto Purple/Mythic gear.
    /// </summary>
    public bool TryExecuteDynastySuccession(SimWorld world, int teamId, int commanderId)
    {
        if ((uint)teamId >= MaxTeams || (uint)commanderId >= (uint)world.Commanders.Store.CommanderCount) return false;
        ref var oldCmd = ref world.Commanders.Store.Commanders[commanderId];
        if (oldCmd.Active == 0 || oldCmd.TeamId != teamId) return false;

        int invBase = teamId * InventoryCapacity;
        for (int g = 0; g < CommanderStore.GearSlotsPerCommander; g++)
        {
            int uid = world.Commanders.Store.EquippedItems[commanderId * CommanderStore.GearSlotsPerCommander + g];
            if (uid == 0) continue;
            for (int i = 0; i < InventoryCapacity; i++)
            {
                if (Inventory[invBase + i].ItemUid == (uint)uid && Inventory[invBase + i].Rarity >= ItemRarity.Epic)
                {
                    Inventory[invBase + i].Flags |= ItemFlags.Heirloom;
                    break;
                }
            }
        }

        oldCmd.GenerationNumber = (byte)Math.Min(255, oldCmd.GenerationNumber + 1);
        oldCmd.AgeYears = 22;
        oldCmd.ElderCounselorCount = (byte)Math.Min(5, oldCmd.ElderCounselorCount + 1); // +2%/elder up to +10%
        ApplyCommanderGearAndMountStats(world, commanderId);
        return true;
    }

    public static float GetTeamBlacksmithEfficiencyBonus(SimWorld world, int teamId)
    {
        float best = 0f;
        var col = world.Colony;
        for (int i = 0; i < col.VisualCitizenCount; i++)
        {
            ref readonly var u = ref col.Citizens[i];
            if (u.Alive == 0 || u.TeamId != teamId || u.JobId != CitizenJobKind.BlacksmithCrafter || u.State == CitizenState.Strike)
                continue;
            float spd = ColonySimulationSystem.GetJobSpeedBonus(u.JobId, u.JobLevel);
            if (spd > best) best = spd;
        }
        return MathF.Min(0.30f, best); // Hard cap +30% (PHASE_24 §2.3)
    }

    private void StepForgeWeekly1Hz(SimWorld world)
    {
        _ = world;
        for (int t = 0; t < MaxTeams; t++)
        {
            ref var fs = ref ForgeStates[t];
            if (fs.WeeklyResetTicks > 30) fs.WeeklyResetTicks -= 30;
            else
            {
                fs.WeeklyResetTicks = 65535;
                Banners[t * MaxBanners + (int)SummonBannerKind.GuildDispatch].WeeklyPullsUsed = 0;
            }
        }
    }
}
