using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Terraforming;

public sealed partial class TerraformingSystem
{
    public bool TryScheduleCataclysm(
        SimWorld world,
        CataclysmKind kind,
        int tileX,
        int tileY,
        ushort warnTicksOverride = 0,
        bool bypassGuardsForSandbox = false)
    {
        if (world.CurrentMap == null || kind == CataclysmKind.None) return false;
        RwTmxMap map = world.CurrentMap;

        // Disaster Spacing Guards (PHASE_17 §3.2)
        if (!bypassGuardsForSandbox)
        {
            bool anyEra2 = world.Empire.GetTeamEra(0) >= 2;
            if (world.TickNumber < 45000L && !anyEra2) return false; // locked < 25m unless Era II+
            if (CataclysmSpacingCdTicks > 0) return false;

            // Block Ring-1 capital strike (r=24t) before t = 40m (72,000 ticks)
            if (world.TickNumber < 72000L)
            {
                var ss = world.Colony.Settlements;
                for (int sid = 0; sid < ss.SettlementCount; sid++)
                {
                    if (!ss.Active[sid]) continue;
                    int dx = tileX - ss.TileX[sid], dy = tileY - ss.TileY[sid];
                    if (dx * dx + dy * dy <= 24 * 24) return false;
                }
            }

            // No overlap with Blood Eclipse active
            if (world.Ecology.IsBloodEclipseActive) return false;
        }

        int activeCount = 0;
        int slot = -1;
        for (int i = 0; i < MaxCataclysms; i++)
        {
            if (Cataclysms[i].Active != 0) activeCount++;
            else if (slot < 0) slot = i;
        }
        if (activeCount >= 2 || slot < 0) return false;

        ref readonly var spec = ref TerraformingCatalogs.GetCataclysm(kind);
        int tx = Math.Clamp(tileX, 8, map.Width - 9);
        int ty = Math.Clamp(tileY, 8, map.Height - 9);
        int secX = tx / 64, secY = ty / 64;
        int secW = Math.Max(1, (map.Width + 63) / 64);

        ushort warnTicks = warnTicksOverride > 0 ? warnTicksOverride : (ushort)(spec.WarnSec * 30);
        Cataclysms[slot] = new ActiveCataclysmState
        {
            Active = 1,
            Kind = kind,
            Phase = warnTicks > 0 ? CataclysmPhase.Warning : CataclysmPhase.Active,
            SectorId = (ushort)(secY * secW + secX),
            TileX = (short)tx,
            TileY = (short)ty,
            WarnTicksLeft = warnTicks,
            ActiveTicksLeft = (ushort)(spec.DurationSec * 30),
            SubTimerTicks = 0,
            RadiusTiles = spec.RadiusTiles
        };
        CataclysmSpacingCdTicks = 25200; // ~14 min spacing

        float wx = (tx + 0.5f) * map.TileWidth;
        float wy = (ty + 0.5f) * map.TileHeight;
        PushDispatch(PendingTerraDispatchKind.CataclysmWarn, 255, (short)kind, (byte)slot, wx, wy);
        return true;
    }

    private void StepCataclysms(SimWorld world, long tick)
    {
        if (CataclysmSpacingCdTicks > 0) CataclysmSpacingCdTicks--;

        // Auto-schedule deterministic regional cataclysm after spacing cooldown
        if (CataclysmSpacingCdTicks == 0 && (tick % 300L) == 0L && world.TickNumber >= 45000L && world.CurrentMap != null)
        {
            int rx = NextInt(32, Math.Max(33, world.CurrentMap.Width - 32));
            int ry = NextInt(32, Math.Max(33, world.CurrentMap.Height - 32));
            CataclysmKind k = world.Ecology.Season.CurrentSeason == SeasonKind.Spring
                ? CataclysmKind.CAT_04_GlacialMeltSurge
                : (CataclysmKind)(1 + NextInt(0, TerraformingCatalogs.CataclysmCount));
            TryScheduleCataclysm(world, k, rx, ry);
        }

        for (int i = 0; i < MaxCataclysms; i++)
        {
            ref var cat = ref Cataclysms[i];
            if (cat.Active == 0) continue;

            if (cat.Phase == CataclysmPhase.Warning)
            {
                if (cat.WarnTicksLeft > 0) cat.WarnTicksLeft--;
                if (cat.WarnTicksLeft == 0)
                {
                    cat.Phase = CataclysmPhase.Active;
                    OnCataclysmImpactStart(world, ref cat);
                }
                continue;
            }

            if (cat.ActiveTicksLeft > 0) cat.ActiveTicksLeft--;
            StepCataclysmActiveTick(world, ref cat);

            if (cat.ActiveTicksLeft == 0)
                cat.Active = 0;
        }
    }

    private void OnCataclysmImpactStart(SimWorld world, ref ActiveCataclysmState cat)
    {
        RwTmxMap map = world.CurrentMap!;
        float wx = (cat.TileX + 0.5f) * map.TileWidth;
        float wy = (cat.TileY + 0.5f) * map.TileHeight;

        switch (cat.Kind)
        {
            case CataclysmKind.CAT_01_TectonicFissure:
            {
                var landLayer = world.Pathing.GetLayer(MovementType.Land);
                int halfLen = 11;
                for (int d = -halfLen; d <= halfLen; d++)
                {
                    int fx = Math.Clamp(cat.TileX + d, 1, map.Width - 2);
                    int fy = Math.Clamp(cat.TileY + (d / 3), 1, map.Height - 2);
                    int idx = fy * map.Width + fx;
                    int hTier = TileDynamicFlagsHelper.GetHeightTier(map.TerrainDynamicGrid[idx]);
                    map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(hTier, TileSurfaceState.FissureHazard);
                    landLayer.SetBuildingRect(fx, fy, 1, 1, blocked: true);
                }
                map.HasRuntimeTerrainEdits = true;
                MarkDirtyTiles(world, cat.TileX - halfLen, cat.TileY - 5, cat.TileX + halfLen, cat.TileY + 5);
                ApplyAreaCataclysmDamage(world, wx, wy, 3f * 20f, 140f, skipIfSheltered: false);
                SpawnRewardNode(cat.Kind, cat.TileX, cat.TileY, wx, wy, 1500, 0, 0);
                world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, wx, wy, wx, wy, 84f, -1, 0.9f, 0xFF8833FFu));
                world.Combat.RecentSounds.Add(new SoundEvent("env_quake_rumble", wx, wy, AlwaysPlay: true));
                break;
            }
            case CataclysmKind.CAT_04_GlacialMeltSurge:
            {
                int r = cat.RadiusTiles;
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (dx * dx + dy * dy > r * r) continue;
                        int tx = Math.Clamp(cat.TileX + dx, 0, map.Width - 1);
                        int ty = Math.Clamp(cat.TileY + dy, 0, map.Height - 1);
                        int idx = ty * map.Width + tx;
                        if (TileDynamicFlagsHelper.GetHeightTier(map.TerrainDynamicGrid[idx]) == 0)
                        {
                            map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Flooded);
                        }
                    }
                }
                SweepUnanchoredPontoons(world, wx, wy, r * map.TileWidth);
                map.HasRuntimeTerrainEdits = true;
                MarkDirtyTiles(world, cat.TileX - r, cat.TileY - r, cat.TileX + r, cat.TileY + r);
                world.Combat.RecentSounds.Add(new SoundEvent("env_dam_flood_roar", wx, wy, AlwaysPlay: true));
                break;
            }
            case CataclysmKind.CAT_05_GeomagneticSurge:
                SpawnRewardNode(cat.Kind, cat.TileX, cat.TileY, wx, wy, 200, 300, 0);
                break;
        }
    }

    private void StepCataclysmActiveTick(SimWorld world, ref ActiveCataclysmState cat)
    {
        RwTmxMap map = world.CurrentMap!;
        float wx = (cat.TileX + 0.5f) * map.TileWidth;
        float wy = (cat.TileY + 0.5f) * map.TileHeight;
        float rPx = cat.RadiusTiles * map.TileWidth;

        if (cat.Kind is CataclysmKind.CAT_02_ElderDragonAshfall or CataclysmKind.CAT_03_VoidAcidSquall)
        {
            if ((world.TickNumber % 30L) == 0L)
            {
                float dps = cat.Kind == CataclysmKind.CAT_02_ElderDragonAshfall ? 12f : 6f;
                ApplyAreaCataclysmDamage(world, wx, wy, rPx, dps, skipIfSheltered: true);
            }
            if (cat.ActiveTicksLeft == 1)
            {
                if (cat.Kind == CataclysmKind.CAT_02_ElderDragonAshfall)
                {
                    SpawnRewardNode(cat.Kind, cat.TileX, cat.TileY, wx, wy, 180, 60, 0);
                    // +10% EggPity without direct Gacha Core (Watchlist #1)
                    byte curPity = world.Ecology.TeamLoot[0].GetPity(0);
                    world.Ecology.TeamLoot[0].SetPity(0, (byte)(curPity + 10));
                }
                else
                {
                    SpawnRewardNode(cat.Kind, cat.TileX, cat.TileY, wx, wy, 0, 120, 300);
                }
            }
        }
        else if (cat.Kind == CataclysmKind.CAT_06_CinderMeteorShower)
        {
            cat.SubTimerTicks++;
            if (cat.SubTimerTicks >= 300) // every 10s
            {
                cat.SubTimerTicks = 0;
                int mx = Math.Clamp(cat.TileX + NextInt(-cat.RadiusTiles / 2, cat.RadiusTiles / 2 + 1), 4, map.Width - 5);
                int my = Math.Clamp(cat.TileY + NextInt(-cat.RadiusTiles / 2, cat.RadiusTiles / 2 + 1), 4, map.Height - 5);
                float mwx = (mx + 0.5f) * map.TileWidth;
                float mwy = (my + 0.5f) * map.TileHeight;
                int idx = my * map.Width + mx;
                map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Crater);
                map.HasRuntimeTerrainEdits = true;
                MarkDirtyTiles(world, mx - 2, my - 2, mx + 2, my + 2);
                ApplyAreaCataclysmDamage(world, mwx, mwy, 4f * map.TileWidth, 380f, skipIfSheltered: true);
                SpawnRewardNode(cat.Kind, mx, my, mwx, mwy, 450, 150, 100);
                world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, mwx, mwy, mwx, mwy, 80f, -1, 0.7f, 0xFF6622FFu));
            }
        }
    }

    private void ApplyAreaCataclysmDamage(SimWorld world, float cx, float cy, float radiusPx, float dmg, bool skipIfSheltered)
    {
        Span<int> buf = stackalloc int[64];
        int n = world.SpatialGrid.QueryRadius(world.Store, cx, cy, radiusPx, SpatialHashGrid.PlaneGround, buf);
        for (int i = 0; i < n; i++)
        {
            int s = buf[i];
            if ((world.Store.Flags[s] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active) continue;
            float ux = world.Store.PosX[s], uy = world.Store.PosY[s];
            if (skipIfSheltered && (HasStructureInRadius(TerraformKind.TER_06_StormbreakShelter, ux, uy, 12f * 20f) || world.Store.Shield[s] > 5f))
                continue;
            world.Combat.ApplySingleHitForTest(world, world.Registry!, s, dmg, 1f, 1f, -1, -1);
        }
    }

    private void SpawnRewardNode(CataclysmKind kind, int tx, int ty, float wx, float wy, ushort alloy, ushort fuel, ushort shards)
    {
        for (int i = 0; i < MaxRewardNodes; i++)
        {
            if (Rewards[i].Active != 0) continue;
            Rewards[i] = new CataclysmRewardNode
            {
                Active = 1,
                SourceKind = kind,
                TileX = (short)tx,
                TileY = (short)ty,
                WorldX = wx,
                WorldY = wy,
                AlloyAmount = alloy,
                FuelAmount = fuel,
                ShardsAmount = shards,
                ExpiryTicksLeft = 21600 // 720s
            };
            if (i >= RewardCount) RewardCount = i + 1;
            return;
        }
    }

    private void StepRewards(SimWorld world, long tick)
    {
        if ((tick % 15L) != 0L) return;
        Span<int> nearby = stackalloc int[8];
        for (int i = 0; i < RewardCount; i++)
        {
            ref var r = ref Rewards[i];
            if (r.Active == 0) continue;
            if (r.ExpiryTicksLeft <= 15) { r.Active = 0; continue; }
            r.ExpiryTicksLeft -= 15;

            int n = world.SpatialGrid.QueryRadius(world.Store, r.WorldX, r.WorldY, 60f, SpatialHashGrid.PlaneGround, nearby);
            for (int j = 0; j < n; j++)
            {
                int s = nearby[j];
                int t = world.Store.TeamId[s];
                if ((uint)t >= EconomyAndBuildSystem.MaxTeams || t == EcologySystem.AbyssalTeamId) continue;
                world.Economy.GetTeam(t).Credits += r.AlloyAmount * 0.5 + r.FuelAmount * 0.5;
                world.Ecology.TeamLoot[t].RelicShards += r.ShardsAmount;
                r.Active = 0;
                break;
            }
        }
    }
}
