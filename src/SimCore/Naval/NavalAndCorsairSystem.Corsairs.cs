using System;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Naval;

public sealed partial class NavalAndCorsairSystem
{
    private void SeedCorsairHavens(RwTmxMap map, int matchSeed)
    {
        int count = map.Width >= 3000 ? 7 : (map.Width >= 1800 ? 4 : 2);
        HavenCount = 0;
        for (int i = 0; i < count && i < MaxHavens; i++)
        {
            byte tier = (byte)(i == count - 1 && count >= 4 ? 4 : Math.Clamp(1 + (i % 3), 1, 3));
            bool sky = tier >= 3 && (i & 1) == 1;
            int hx = (int)(map.Width * (0.14f + 0.72f * (((i * 37 + matchSeed) & 15) / 15f)));
            int hy = (int)(map.Height * (0.14f + 0.72f * (((i * 53 + matchSeed) & 15) / 15f)));
            if (!sky) FindNearestWaterTile(map, hx, hy, 40, out hx, out hy);

            Havens[i] = new CorsairHavenState
            {
                Active = 1,
                Alive = 1,
                Tier = tier,
                SkyHaven = (byte)(sky ? 1 : 0),
                TeamId = (byte)(16 + (i % 4)),
                WorldX = (hx + 0.5f) * map.TileWidth,
                WorldY = (hy + 0.5f) * map.TileHeight,
                Hp = 2200f * tier,
                MaxHp = 2200f * tier,
                PlunderPoolCrowns = 250u * tier,
                PlunderCapCrowns = NavalCatalogs.GetPlunderCapForTier(tier),
                MarqueTargetTeam = 0xFFFF,
                RaidCooldownTicks = (ushort)(600 + i * 180)
            };
            HavenCount = i + 1;
        }
    }

    public void OnConvoyPlundered(int havenIdx, uint stolenValueCrowns)
    {
        if ((uint)havenIdx >= HavenCount || Havens[havenIdx].Alive == 0) return;
        ref var h = ref Havens[havenIdx];
        uint add = (uint)(stolenValueCrowns * 0.35f);
        h.PlunderPoolCrowns = Math.Min(h.PlunderCapCrowns, h.PlunderPoolCrowns + add);
    }

    public bool IsProtectedByTribute(int teamId, int havenIdx, long currentTick)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams || (uint)havenIdx >= MaxHavens) return false;
        return currentTick < TributeImmunityUntilTick[teamId * MaxHavens + havenIdx];
    }

    public bool TryPayCorsairTribute(SimWorld world, int teamId, int havenIdx)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams || (uint)havenIdx >= HavenCount) return false;
        ref var h = ref Havens[havenIdx];
        if (h.Active == 0 || h.Alive == 0) return false;

        double cost = Math.Clamp(h.PlunderPoolCrowns * 0.20, 180.0, 650.0);
        TeamState ts = world.Economy.GetTeam(teamId);
        if (ts.Credits < cost) return false;
        ts.Credits -= cost;
        TributeImmunityUntilTick[teamId * MaxHavens + havenIdx] = (uint)(world.TickNumber + 18000); // 600s
        return true;
    }

    public bool TrySignLetterOfMarque(
        SimWorld world,
        int sponsorTeamId,
        int targetTeamId,
        int havenIdx,
        MarqueTier tier,
        out bool exposed)
    {
        exposed = false;
        if ((uint)sponsorTeamId >= EconomyAndBuildSystem.MaxTeams || (uint)targetTeamId >= EconomyAndBuildSystem.MaxTeams)
            return false;
        if ((uint)havenIdx >= HavenCount || tier == MarqueTier.None) return false;

        // Anti-Self-Plunder & No-Ally guard (Watchlist #1)
        if (sponsorTeamId == targetTeamId || world.Economy.GetTeam(sponsorTeamId).Alliance == world.Economy.GetTeam(targetTeamId).Alliance)
            return false;

        ref var h = ref Havens[havenIdx];
        if (h.Active == 0 || h.Alive == 0) return false;

        ref readonly MarqueSpec spec = ref NavalCatalogs.MarqueSpecs[(int)tier];
        TeamState sponsor = world.Economy.GetTeam(sponsorTeamId);
        if (sponsor.Credits < spec.CostCrowns) return false;

        sponsor.Credits -= spec.CostCrowns;
        h.MarqueSponsorTeam = (ushort)sponsorTeamId;
        h.MarqueTargetTeam = (ushort)targetTeamId;
        h.MarqueTier = tier;
        h.MarqueTicksLeft = spec.DurationTicks;
        h.RaidCooldownTicks = 30;

        uint roll = (uint)((world.MatchSeed * 1103515245L + world.TickNumber * 12345L + havenIdx * 97 + sponsorTeamId * 31) & 0x7FFFFFFF) % 100u;
        exposed = roll < spec.ExposePercent;
        return true;
    }

    public bool TryDestroyHaven(SimWorld world, int havenIdx, int attackerTeamId, out bool unlockedBlueprint)
    {
        unlockedBlueprint = false;
        if ((uint)havenIdx >= HavenCount) return false;
        ref var h = ref Havens[havenIdx];
        if (h.Active == 0 || h.Alive == 0) return false;

        h.Alive = 0;
        h.Hp = 0f;
        h.RespawnTicksLeft = (uint)((8 + (h.Tier % 5)) * 1800); // 8..12 game days

        TeamState ts = world.Economy.GetTeam(attackerTeamId);
        uint tierBase = h.Tier switch { 1 => 400u, 2 => 850u, 3 => 1400u, _ => 2500u };
        uint bounty = h.Tier >= 3 ? (uint)(600 + h.Tier * 350) : 0u;
        ts.Credits += tierBase + h.PlunderPoolCrowns + bounty;
        h.PlunderPoolCrowns = 0;

        if (h.FirstClearClaimed == 0 && h.Tier >= 3 && (uint)attackerTeamId < EconomyAndBuildSystem.MaxTeams)
        {
            h.FirstClearClaimed = 1;
            unlockedBlueprint = true;
            if (h.SkyHaven != 0) UnlockedCloudPhantom[attackerTeamId] = 1;
            else UnlockedMoonBrig[attackerTeamId] = 1;
        }
        return true;
    }

    public bool TryDefectNemesisToCorsair(int commanderId)
    {
        // Watchlist #8: 40% of fallen Nemesis Admirals join Tier 4 Bastion (or highest alive Haven)
        if (((commanderId * 73 + MatchSeed) & 99) >= 40) return false;
        int bestIdx = -1;
        byte bestTier = 0;
        for (int i = 0; i < HavenCount; i++)
        {
            if (Havens[i].Active != 0 && Havens[i].Alive != 0 && Havens[i].Tier >= bestTier)
            {
                bestTier = Havens[i].Tier;
                bestIdx = i;
            }
        }
        if (bestIdx < 0) return false;
        Havens[bestIdx].NemesisCommanderId = (ushort)Math.Max(1, commanderId);
        return true;
    }

    private void StepCorsairs(SimWorld world, float dt)
    {
        _ = dt;
        for (int i = 0; i < HavenCount; i++)
        {
            ref var h = ref Havens[i];
            if (h.Active == 0) continue;

            if (h.Alive == 0)
            {
                if (h.RespawnTicksLeft > 0) h.RespawnTicksLeft--;
                if (h.RespawnTicksLeft == 0)
                {
                    h.Alive = 1;
                    h.Hp = h.MaxHp;
                }
                continue;
            }

            if (h.MarqueTicksLeft > 0)
            {
                h.MarqueTicksLeft--;
                if (h.MarqueTicksLeft == 0)
                {
                    h.MarqueTargetTeam = 0xFFFF;
                    h.MarqueTier = MarqueTier.None;
                }
            }

            if (h.RaidCooldownTicks > 0) h.RaidCooldownTicks--;
            if (h.RaidCooldownTicks == 0 && world.Registry != null)
            {
                h.RaidCooldownTicks = 1800; // 60s patrol cadence
                DispatchCorsairRaidOnRoutes(world, i, ref h);
            }
        }
    }

    private void DispatchCorsairRaidOnRoutes(SimWorld world, int havenIdx, ref CorsairHavenState h)
    {
        // Check active Multi-Modal or Sea/Sky routes and demand tribute / raid
        var routes = world.Colony.Routes;
        for (int r = 0; r < world.Colony.RouteCount; r++)
        {
            ref var route = ref routes[r];
            if (route.Active == 0 || route.ConvoyAlive == 0) continue;
            if (h.MarqueTargetTeam != 0xFFFF && route.OwnerTeam != h.MarqueTargetTeam) continue;
            if (IsProtectedByTribute(route.OwnerTeam, havenIdx, world.TickNumber)) continue;

            float dx = route.ConvoyX - h.WorldX, dy = route.ConvoyY - h.WorldY;
            if (dx * dx + dy * dy <= 1400f * 1400f)
            {
                PushDispatch(PendingNavalDispatchKind.CorsairTributeDemand, route.OwnerTeam, (short)havenIdx, route.ConvoyX, route.ConvoyY);
                if (h.MarqueTargetTeam != 0xFFFF)
                {
                    world.Colony.DamageConvoy(r, route.ConvoyMaxHp * 0.45f);
                    OnConvoyPlundered(havenIdx, (uint)Math.Max(60f, route.CargoAmount));
                }
                return;
            }
        }
    }
}
