using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.Units;

namespace AetherCrown.AI;

public sealed partial class AetherKingdomBrain
{
    private void StepKingdomLivingActions(
        SimWorld world,
        RwUnitRegistry registry,
        int teamId,
        TeamState st,
        WWIntel.TeamSnapshot own)
    {
        EnsureKingdomCommander(world, teamId, st, own);
        CastAiCommanderCombatSkills(world, teamId);
        EnsureKingdomSettlementsAndConvoys(world, teamId, st, own);
        EnsureBorderDefenseWalls(world, registry, teamId, st, own);
        StepKingdomEraFaithAndMultiracial(world, teamId, st, own);
        WWBrainActorProgression.StepKingdomActorProgressionAndBossRaids(world, registry, teamId, st, own);
    }

    private static void EnsureKingdomCommander(SimWorld world, int teamId, TeamState st, WWIntel.TeamSnapshot own)
    {
        CommanderStore cs = world.Commanders.Store;
        int activeCmd = -1;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            if (cs.Commanders[i].Active != 0 && cs.Commanders[i].TeamId == teamId)
            {
                activeCmd = i;
                break;
            }
        }

        if (activeCmd < 0)
        {
            GetTeamAnchor(world, own, st, out float ax, out float ay);
            ref readonly KingdomArchetypeDef arch = ref KingdomCatalog.Archetypes[st.ArchetypeId % KingdomCatalog.Archetypes.Length];
            activeCmd = world.Commanders.SpawnHeroCommander(
                world,
                (byte)teamId,
                arch.PreferredCommander,
                ax + 45f,
                ay + 35f,
                createCorps: false,
                level: 1,
                starRank: 1);
        }

        if (activeCmd < 0) return;

        // Attach up to 12 unassigned combat units of this team under the Commander's SquadCaptainId
        UnitStore store = world.Store;
        Span<int> candidates = stackalloc int[12];
        int count = 0;
        for (int i = 0; i < own.CombatUnits.Count && count < candidates.Length; i++)
        {
            UnitHandle h = own.CombatUnits[i];
            if (!store.IsAlive(h)) continue;
            if (store.SquadCaptainId[h.Index] != 0xFFFF) continue;
            if ((store.CustomFlags[h.Index] & UnitStore.CustomFlagCommander) != 0) continue;
            candidates[count++] = h.Index;
        }
        if (count > 0)
            world.Commanders.AssignUnitsToCommander(world, candidates[..count], activeCmd);
    }

    private void CastAiCommanderCombatSkills(SimWorld world, int teamId)
    {
        CommanderStore cs = world.Commanders.Store;
        UnitStore store = world.Store;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref readonly var c = ref cs.Commanders[i];
            if (c.Active == 0 || c.TeamId != teamId || c.RoleMode == CommanderRoleMode.Wounded) continue;
            if (c.Energy < 35f) continue;

            // Find nearest hostile unit within 220px
            int nearestEnemy = -1;
            float bestD2 = 220f * 220f;
            for (int u = 0; u < store.ActiveCount; u++)
            {
                int s = store.ActiveIndices[u];
                if ((store.Flags[s] & UnitFlags.Dead) != 0) continue;
                if (!world.AreTeamsHostile(teamId, store.TeamId[s])) continue;
                float dx = store.PosX[s] - c.PosX;
                float dy = store.PosY[s] - c.PosY;
                float d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; nearestEnemy = s; }
            }

            if (nearestEnemy < 0) continue;

            if (c.Hp < c.MaxHp * 0.72f && c.SkillQCdSec <= 0f)
                world.Commanders.TryCastSkill(world, i, CommanderSkillSlot.SkillQ, c.PosX, c.PosY);
            else if (c.SkillWCdSec <= 0f)
                world.Commanders.TryCastSkill(world, i, CommanderSkillSlot.SkillW, store.PosX[nearestEnemy], store.PosY[nearestEnemy]);
            else if (c.Level >= 10 && c.SkillECdSec <= 0f)
                world.Commanders.TryCastSkill(world, i, CommanderSkillSlot.SkillE, store.PosX[nearestEnemy], store.PosY[nearestEnemy]);
        }
    }

    private void EnsureKingdomSettlementsAndConvoys(SimWorld world, int teamId, TeamState st, WWIntel.TeamSnapshot own)
    {
        if (world.CurrentMap == null) return;
        ColonySimulationSystem col = world.Colony;
        SettlementStore ss = col.Settlements;

        int ownedCount = 0;
        int firstSid = -1;
        int secondSid = -1;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            if (firstSid < 0) firstSid = sid;
            else if (secondSid < 0) secondSid = sid;
            ownedCount++;
        }

        SimCore.TeamState simTeam = world.Economy.GetTeam(teamId);

        // 1. Ensure initial capital settlement if missing, or expand frontier Hamlet when economy allows
        if (ownedCount == 0 && own.Alive)
        {
            GetTeamAnchor(world, own, st, out float ax, out float ay);
            int tx = world.Pathing.WorldToTileX(ax);
            int ty = world.Pathing.WorldToTileY(ay);
            if (PathingWorld.TryFindNearestPassableTile(world.Pathing.GetLayer(MovementType.Land), tx, ty, 18, out tx, out ty))
            {
                float wx = (tx + 0.5f) * world.CurrentMap.TileWidth;
                float wy = (ty + 0.5f) * world.CurrentMap.TileHeight;
                SettlementProfession prof = st.Race switch
                {
                    KingdomRace.IronDwarf => SettlementProfession.FoundryHamlet,
                    KingdomRace.SylvanElf => SettlementProfession.AetherWellspring,
                    _ => SettlementProfession.GranaryStead
                };
                int sid = ss.CreateSettlement((byte)teamId, SettlementTier.MarketTownT2, prof, wx, wy, tx, ty);
                if (sid >= 0)
                {
                    ss.AddBuilding(sid, ColonyBuildingKind.Farm4Season, wx - 80f, wy + 55f, tx - 4, ty + 2);
                    ss.AddBuilding(sid, ColonyBuildingKind.Tent, wx + 65f, wy + 35f, tx + 3, ty + 2);
                    ss.AddBuilding(sid, ColonyBuildingKind.Kitchen, wx - 55f, wy - 45f, tx - 3, ty - 2);
                    ss.SyncBuildingFootprints(world);
                    firstSid = sid;
                    ownedCount = 1;
                }
            }
        }
        else if (ownedCount < Config.MaxAiSettlementsPerKingdom && simTeam.Credits >= 650.0 && firstSid >= 0)
        {
            float baseX = ss.PosX[firstSid];
            float baseY = ss.PosY[firstSid];
            float ang = st.NextFloat(0f, MathF.Tau);
            float dist = 460f + ownedCount * 140f;
            float candX = Math.Clamp(baseX + MathF.Cos(ang) * dist, 120f, world.CurrentMap.WorldWidth - 120f);
            float candY = Math.Clamp(baseY + MathF.Sin(ang) * dist, 120f, world.CurrentMap.WorldHeight - 120f);
            int tx = world.Pathing.WorldToTileX(candX);
            int ty = world.Pathing.WorldToTileY(candY);

            if (PathingWorld.TryFindNearestPassableTile(world.Pathing.GetLayer(MovementType.Land), tx, ty, 14, out tx, out ty))
            {
                float wx = (tx + 0.5f) * world.CurrentMap.TileWidth;
                float wy = (ty + 0.5f) * world.CurrentMap.TileHeight;
                if (!IsTooCloseToAnySettlement(ss, wx, wy, 360f) && Intel.GetEnemyTurretDensityAt(world, teamId, wx, wy) <= 0.1f)
                {
                    simTeam.Credits -= 320.0;
                    SettlementProfession prof = (ownedCount % 3) switch
                    {
                        1 => SettlementProfession.FoundryHamlet,
                        2 => SettlementProfession.AetherWellspring,
                        _ => SettlementProfession.GranaryStead
                    };
                    int newSid = ss.CreateSettlement((byte)teamId, SettlementTier.HamletT1, prof, wx, wy, tx, ty, initialRations: 180f, initialAlloy: 240f, initialFuel: 50f);
                    if (newSid >= 0)
                    {
                        ss.AddBuilding(newSid, ColonyBuildingKind.Farm4Season, wx + 75f, wy + 45f, tx + 4, ty + 2);
                        ss.AddBuilding(newSid, ColonyBuildingKind.Tent, wx - 65f, wy + 40f, tx - 3, ty + 2);
                        ss.SyncBuildingFootprints(world);
                        if (secondSid < 0) secondSid = newSid;
                    }
                }
            }
        }

        // 2. Upgrade capital / prosperous settlements T1->T2->T3
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            if (ss.Tier[sid] < SettlementTier.CitadelT3 && simTeam.Credits >= 900.0 && ss.StockAlloy[sid] >= 350f)
            {
                if (col.TryUpgradeSettlement(world, sid)) break;
            }
        }

        // 3. Establish internal Supply Convoys between AI settlements
        if (firstSid >= 0 && secondSid >= 0)
        {
            int teamRoutes = 0;
            bool hasFirstToSecond = false;
            for (int r = 0; r < col.RouteCount; r++)
            {
                if (col.Routes[r].Active != 0 && col.Routes[r].OwnerTeam == teamId)
                {
                    teamRoutes++;
                    if (col.Routes[r].SourceSettlementId == firstSid && col.Routes[r].DestSettlementId == secondSid)
                        hasFirstToSecond = true;
                }
            }
            if (!hasFirstToSecond && teamRoutes < 4)
            {
                bool virtualLod = st.LodTier != SimLodTier.TierA_ActiveTactical;
                col.CreateSupplyRoute((byte)teamId, firstSid, secondSid, ColonyResourceKind.Rations, autoReplace: true, virtualLod: virtualLod);
                col.CreateSupplyRoute((byte)teamId, secondSid, firstSid, ColonyResourceKind.Alloy, autoReplace: true, virtualLod: virtualLod);
            }
        }

        // 4. Winter / Famine emergency care for Solarian / Elf / Dwarf
        if (firstSid >= 0 && ss.StockRations[firstSid] < 55f && simTeam.Credits >= 120.0 && st.Race != KingdomRace.Orc)
            col.TryPumpEmergencyRations(world, firstSid);
    }

    private void EnsureBorderDefenseWalls(SimWorld world, RwUnitRegistry registry, int teamId, TeamState st, WWIntel.TeamSnapshot own)
    {
        if (world.CurrentMap == null || !own.Alive) return;
        SimCore.TeamState simTeam = world.Economy.GetTeam(teamId);
        if (simTeam.Credits < 350.0) return;

        // Count existing wall/gate structures for this team
        UnitStore store = world.Store;
        int wallCount = 0;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId || (store.Flags[s] & UnitFlags.Building) == 0) continue;
            RwUnitDef? ud = registry.GetUnitById(store.TypeId[s]);
            if (ud != null && IsFortificationWall(ud))
                wallCount++;
        }

        int desiredWalls = st.Race == KingdomRace.IronDwarf ? 6 : (st.Race == KingdomRace.Orc ? 2 : 4);
        if (wallCount >= desiredWalls) return;

        string wallName = st.Race switch
        {
            KingdomRace.IronDwarf => "bld_aegis_wall",
            KingdomRace.Solarian => wallCount == 0 ? "bld_bastion_wall" : "bld_aegis_wall",
            _ => "bld_palisade"
        };
        RwUnitDef? wallDef = registry.GetUnit(wallName) ?? registry.GetUnit("bld_palisade") ?? registry.GetUnit("bld_aegis_wall");
        if (wallDef == null || simTeam.Credits < wallDef.Core.Price) return;

        GetTeamAnchor(world, own, st, out float ax, out float ay);
        float targetX = ax + 320f, targetY = ay;
        float nearestDistSq = float.MaxValue;
        for (int e = 0; e < WWIntel.MaxTeams; e++)
        {
            if (e == teamId || !Intel.Teams[e].Alive) continue;
            if (!world.AreTeamsHostile(teamId, e) && Diplomacy.GetPair(teamId, e).Status != DiplomaticState.Neutral) continue;
            float dx = Intel.Teams[e].CenterX - ax;
            float dy = Intel.Teams[e].CenterY - ay;
            float d2 = dx * dx + dy * dy;
            if (d2 < nearestDistSq && d2 > 1f)
            {
                nearestDistSq = d2;
                targetX = Intel.Teams[e].CenterX;
                targetY = Intel.Teams[e].CenterY;
            }
        }

        float dirX = targetX - ax;
        float dirY = targetY - ay;
        float len = MathF.Sqrt(dirX * dirX + dirY * dirY);
        if (len < 1f) { dirX = 1f; dirY = 0f; len = 1f; }
        dirX /= len; dirY /= len;

        // Place wall along forward border arc perpendicular to enemy direction
        float perpX = -dirY;
        float perpY = dirX;
        float lateral = ((wallCount % 3) - 1) * 56f;
        float wx = Math.Clamp(ax + dirX * 260f + perpX * lateral, 80f, world.CurrentMap.WorldWidth - 80f);
        float wy = Math.Clamp(ay + dirY * 260f + perpY * lateral, 80f, world.CurrentMap.WorldHeight - 80f);
        int tx = world.Pathing.WorldToTileX(wx);
        int ty = world.Pathing.WorldToTileY(wy);
        if (!PathingWorld.TryFindNearestPassableTile(world.Pathing.GetLayer(MovementType.Land), tx, ty, 6, out tx, out ty))
            return;

        wx = (tx + 0.5f) * world.CurrentMap.TileWidth;
        wy = (ty + 0.5f) * world.CurrentMap.TileHeight;
        float clearRad = MathF.Max(24f, wallDef.Core.Radius * 2.2f + 16f);
        if (!IsSpotClearOfBuildings(world, wx, wy, clearRad))
            return;

        UnitHandle builder = UnitHandle.Invalid;
        for (int b = 0; b < own.BuildersList.Count; b++)
        {
            UnitHandle cand = own.BuildersList[b];
            if (store.IsAlive(cand) && store.Order[cand.Index] == OrderType.None)
            {
                builder = cand;
                break;
            }
        }
        if (builder.IsValid)
            world.Economy.TryStartBuild(world, builder, wallDef, wx, wy);
    }

    private static bool IsSpotClearOfBuildings(SimWorld world, float wx, float wy, float minClearance)
    {
        Span<int> hits = stackalloc int[32];
        int n = world.SpatialGrid.QueryRadius(world.Store, wx, wy, minClearance + 48f, SpatialHashGrid.PlaneGround, hits);
        UnitStore store = world.Store;
        for (int i = 0; i < n; i++)
        {
            int s = hits[i];
            if ((store.Flags[s] & (UnitFlags.Active | UnitFlags.Building)) != (UnitFlags.Active | UnitFlags.Building))
                continue;
            float dx = store.PosX[s] - wx;
            float dy = store.PosY[s] - wy;
            float req = minClearance + store.Radius[s];
            if (dx * dx + dy * dy < req * req)
                return false;
        }
        return true;
    }

    public static bool IsFortificationWall(RwUnitDef ud) =>
        ud.Core.IsPalisade ||
        ud.Core.HasShieldWall ||
        ud.Core.HasLoadSharingShield ||
        ud.Core.IsSmartGate ||
        ud.Core.Name.Contains("_wall", StringComparison.OrdinalIgnoreCase);

    private static bool IsTooCloseToAnySettlement(SettlementStore ss, float x, float y, float minDist)
    {
        float minD2 = minDist * minDist;
        for (int i = 0; i < ss.SettlementCount; i++)
        {
            if (!ss.Active[i]) continue;
            float dx = ss.PosX[i] - x;
            float dy = ss.PosY[i] - y;
            if (dx * dx + dy * dy < minD2) return true;
        }
        return false;
    }
}
