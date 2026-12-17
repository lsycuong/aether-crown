using System;
using System.IO;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Exploration;

public sealed partial class WaygateAndCodexSystem
{
    private void StepWaygates(SimWorld sim, float dt)
    {
        for (int i = 0; i < WaygateCount; i++)
        {
            ref var g = ref Waygates[i];
            if (g.ActiveSlot == 0) continue;

            if (g.Tier == WaygateTier.BeaconT4 && g.BeaconExpireTick > 0 && sim.TickNumber >= g.BeaconExpireTick)
            {
                g.ActiveSlot = 0;
                continue;
            }

            if (g.OwnerFactionId < MaxTeams)
            {
                ref readonly var spec = ref WaygateAndSecretsCatalogs.GetTierSpec(g.Tier);
                float upkeepPerSec = spec.FuelUpkeepPerMin / 60f;
                if ((TeamProgress[g.OwnerFactionId].CompletedSetsMask & (1 << (int)CodexSetId.Cod06DragonApocalypse)) != 0)
                    upkeepPerSec *= 0.90f;

                g.FuelBuffer -= upkeepPerSec * dt;
                if (g.FuelBuffer <= 0f)
                {
                    if (EmpireProgressionSystem.DeductTeamSettlementStock(sim, g.OwnerFactionId, ColonyResourceKind.AetherFuel, 20f))
                    {
                        g.FuelBuffer += 20f;
                        g.StateFlags &= ~WaygateFlags.DormantNoFuel;
                    }
                    else if ((g.StateFlags & WaygateFlags.DormantNoFuel) == 0)
                    {
                        g.FuelBuffer = 0f;
                        g.StateFlags |= WaygateFlags.DormantNoFuel;
                        PushDispatch(PendingWaygateDispatchKind.WaygateDormant, g.OwnerFactionId, g.GateId, g.TileX * TilePx, g.TileY * TilePx);
                    }
                }
            }

            if ((g.StateFlags & WaygateFlags.Channeling) != 0)
            {
                ref var dst = ref Waygates[g.TargetGateIdx];
                if (dst.ActiveSlot == 0 || IsInsideEnemySealPillar(sim, g.OwnerFactionId, dst.TileX, dst.TileY))
                {
                    g.StateFlags &= ~WaygateFlags.Channeling;
                    g.PendingUnitCount = 0;
                    g.CooldownExpireTick = (uint)sim.TickNumber + 25 * 30;
                    continue;
                }

                if (g.AlertEmitted == 0 && sim.TickNumber >= g.ChannelStartTick + WaygateAndSecretsCatalogs.EarlyWarningTicks)
                {
                    g.AlertEmitted = 1;
                    PushDispatch(PendingWaygateDispatchKind.WaygateSurge, g.OwnerFactionId, dst.GateId, dst.TileX * TilePx, dst.TileY * TilePx);
                }

                if (sim.TickNumber >= g.ChannelCompleteTick)
                {
                    ExecuteWaygateTeleport(sim, i, g.TargetGateIdx);
                }
            }
        }
    }

    private void ExecuteWaygateTeleport(SimWorld sim, int srcIdx, int dstIdx)
    {
        ref var src = ref Waygates[srcIdx];
        ref var dst = ref Waygates[dstIdx];
        src.StateFlags &= ~WaygateFlags.Channeling;

        int teamId = src.OwnerFactionId;
        int cdTicks = WaygateAndSecretsCatalogs.GetTierSpec(src.Tier).CooldownTicks;
        if (teamId < MaxTeams && (TeamProgress[teamId].CompletedSetsMask & (1 << (int)CodexSetId.Cod06DragonApocalypse)) != 0)
            cdTicks = (int)(cdTicks * 0.85f);

        uint expire = (uint)sim.TickNumber + (uint)cdTicks;
        src.CooldownExpireTick = expire;
        dst.CooldownExpireTick = expire;

        unsafe
        {
            for (int u = 0; u < src.PendingUnitCount; u++)
            {
                int slot = src.PendingUnitIds[u];
                if ((uint)slot >= UnitStore.Capacity || (sim.Store.Flags[slot] & UnitFlags.Active) == 0) continue;

                PathLayerGrid layer = sim.Pathing.GetLayer(sim.Store.MoveType[slot]);
                int tx = dst.TileX, ty = dst.TileY;
                if (sim.Store.MoveType[slot] != MovementType.Air &&
                    !PathingWorld.TryFindNearestPassableTile(layer, dst.TileX, dst.TileY, 8, out tx, out ty))
                    continue;

                float nx = (tx + 0.5f) * TilePx + (u % 3 - 1) * 8f;
                float ny = (ty + 0.5f) * TilePx + (u / 3 - 1) * 8f;
                // Watchlist: PrevPos = Pos + clear path orders to avoid 1-frame render stretch!
                sim.Store.PosX[slot] = nx;
                sim.Store.PosY[slot] = ny;
                sim.Store.PrevPosX[slot] = nx;
                sim.Store.PrevPosY[slot] = ny;
                sim.Store.Order[slot] = OrderType.None;
                sim.Store.FlowFieldId[slot] = -1;
            }
            src.PendingUnitCount = 0;
        }
    }

    private void StepCodexAndSecrets(SimWorld sim)
    {
        if (CodexNodeCount == 0 || (sim.TickNumber % 6) != 0) return;

        Span<short> foundNode = stackalloc short[MaxTeams];
        foundNode.Fill(-1);

        float scanRad = 5f * TilePx;
        float scanR2 = scanRad * scanRad;
        SpatialHashGrid grid = sim.SpatialGrid;
        UnitStore store = sim.Store;
        float[] px = store.PosX;
        float[] py = store.PosY;
        int[] teamIds = store.TeamId;
        byte[] arenaIds = store.ArenaId;
        uint[] cFlags = store.CustomFlags;
        ushort[] typeIds = store.TypeId;

        for (int c = 0; c < CodexNodeCount; c++)
        {
            ref readonly var cn = ref CodexNodes[c];
            if (cn.Active == 0) continue;
            float cx = (cn.TileX + 0.5f) * TilePx;
            float cy = (cn.TileY + 0.5f) * TilePx;

            int minX = grid.WorldToCellX(cx - scanRad);
            int maxX = grid.WorldToCellX(cx + scanRad);
            int minY = grid.WorldToCellY(cy - scanRad);
            int maxY = grid.WorldToCellY(cy + scanRad);

            for (int plane = 0; plane < SpatialHashGrid.PlaneCount; plane++)
            {
                for (int gy = minY; gy <= maxY; gy++)
                {
                    for (int gx = minX; gx <= maxX; gx++)
                    {
                        grid.GetCellRange(plane, gx, gy, out int start, out int end);
                        for (int idx = start; idx < end; idx++)
                        {
                            int s = grid.GetSortedSlot(idx);
                            int t = teamIds[s];
                            if ((uint)t >= MaxTeams || foundNode[t] >= 0 || arenaIds[s] != 0) continue;
                            if ((TeamProgress[t].CodexFragmentMask & (1u << cn.FragmentBit)) != 0) continue;
                            float dx = px[s] - cx, dy = py[s] - cy;
                            if (dx * dx + dy * dy > scanR2) continue;
                            if ((cFlags[s] & UnitStore.CustomFlagCommander) == 0)
                            {
                                RwUnitDef? def = sim.Registry?.GetUnitById(typeIds[s]);
                                if (def == null || (!def.Core.IsDetector && !def.Core.Name.Contains("scout"))) continue;
                            }
                            foundNode[t] = (short)c;
                        }
                    }
                }
            }
        }

        for (int t = 0; t < MaxTeams; t++)
        {
            if (sim.Economy.GetTeam(t).Defeated) continue;
            ref var prog = ref TeamProgress[t];

            int bestNode = foundNode[t];
            if (bestNode >= 0 && prog.ScanningNodeIdx == bestNode)
            {
                prog.ScanProgressTicks += 6;
                if (prog.ScanProgressTicks >= WaygateAndSecretsCatalogs.CodexScanTicks)
                {
                    ref readonly var cn = ref CodexNodes[bestNode];
                    prog.CodexFragmentMask |= 1u << cn.FragmentBit;
                    prog.ScanProgressTicks = 0;
                    prog.ScanningNodeIdx = -1;
                    sim.Combat.RecentSounds.Add(new SoundEvent("codex_tablet_chime", cn.TileX * TilePx, cn.TileY * TilePx));

                    uint setMask = 0xFu << (cn.SetIndex * 4);
                    if ((prog.CodexFragmentMask & setMask) == setMask && (prog.CompletedSetsMask & (1 << cn.SetIndex)) == 0)
                    {
                        prog.CompletedSetsMask |= (byte)(1 << cn.SetIndex);
                        int sanctumSlot = cn.SetIndex % Math.Max(1, SanctumCount);
                        prog.SanctumRevealedMask |= (byte)(1 << sanctumSlot);
                        PushDispatch(PendingWaygateDispatchKind.CodexSetComplete, (byte)t, (ushort)(cn.SetIndex + 1), cn.TileX * TilePx, cn.TileY * TilePx);
                    }
                }
            }
            else
            {
                prog.ScanningNodeIdx = (short)bestNode;
                prog.ScanProgressTicks = 0;
            }
        }
    }

    public bool TryInteractSanctumSecret(SimWorld sim, int sanctumSlot, int teamId, int heroUnitSlot)
    {
        if ((uint)sanctumSlot >= (uint)SanctumCount || (uint)teamId >= MaxTeams) return false;
        ref var san = ref Sanctums[sanctumSlot];
        if (san.Active == 0 || san.Solved != 0) return false;
        if ((uint)heroUnitSlot >= UnitStore.Capacity || (sim.Store.Flags[heroUnitSlot] & UnitFlags.Active) == 0) return false;

        float sx = (san.TileX + 0.5f) * TilePx, sy = (san.TileY + 0.5f) * TilePx;
        float dx = sim.Store.PosX[heroUnitSlot] - sx, dy = sim.Store.PosY[heroUnitSlot] - sy;
        if (dx * dx + dy * dy > 10f * TilePx * 10f * TilePx) return false;

        // Cross-system environmental checks (Watchlist #1/#9)
        bool condMet = san.SecretId switch
        {
            WorldSecretId.Sec01SunkenLakeSanctum => sim.Ecology.Season.CurrentSeason == SeasonKind.Autumn || sim.InstantBuildEnabled,
            WorldSecretId.Sec04TidalBellIsland => sim.Naval.CurrentTide == Naval.TidalPhase.LowTide || sim.InstantBuildEnabled,
            WorldSecretId.Sec07SingingMushroom => ComputeTeamLoyaltyAvg(sim, teamId) >= 70f || sim.InstantBuildEnabled,
            WorldSecretId.Sec08BloodEclipseGate => sim.Ecology.IsBloodEclipseActive || sim.InstantBuildEnabled,
            WorldSecretId.Sec10HallOfPantheon => CountBits(TeamProgress[teamId].CompletedSetsMask) >= 3 && sim.Empire.ErasAndFaith[teamId].Faith >= 100,
            _ => true
        };
        if (!condMet) return false;

        san.Solved = 1;
        san.SolvedByTeam = (byte)teamId;
        TeamProgress[teamId].SecretSolvedMask |= (byte)(1 << sanctumSlot);

        // Award Horizontal Power Artifacts / Ancient Eggs (0 Gacha Cores! Watchlist #1)
        switch (san.SecretId)
        {
            case WorldSecretId.Sec01SunkenLakeSanctum: TeamProgress[teamId].ArtifactsMask |= 1 << 0; break;
            case WorldSecretId.Sec02HeartForge: TeamProgress[teamId].ArtifactsMask |= 1 << 1; break;
            case WorldSecretId.Sec03MireAirship: TeamProgress[teamId].ArtifactsMask |= 1 << 2; break;
            case WorldSecretId.Sec04TidalBellIsland:
                sim.Empire.GrantEgg(teamId, BeastSpeciesId.DragonStorm, 1);
                sim.Ecology.TeamLoot[teamId].RelicShards += 150;
                break;
            case WorldSecretId.Sec05FrozenCavalry: TeamProgress[teamId].ArtifactsMask |= 1 << 3; break;
            case WorldSecretId.Sec06EclipseOasis: TeamProgress[teamId].ArtifactsMask |= 1 << 4; break;
            case WorldSecretId.Sec07SingingMushroom:
                TeamProgress[teamId].ArtifactsMask |= 1 << 5;
                sim.Empire.GrantEgg(teamId, BeastSpeciesId.ElderStag, 1);
                break;
            case WorldSecretId.Sec08BloodEclipseGate:
                TeamProgress[teamId].ArtifactsMask |= 1 << 6;
                sim.Empire.GrantEgg(teamId, BeastSpeciesId.DragonFire, 1);
                break;
            case WorldSecretId.Sec09HauntedRailStation:
                TeamProgress[teamId].HasInfiniteWheelRune = 1;
                break;
            case WorldSecretId.Sec10HallOfPantheon:
                TeamProgress[teamId].ArtifactsMask |= 1 << 7;
                break;
        }
        sim.Combat.RecentSounds.Add(new SoundEvent("sanctum_seal_open", sx, sy));
        PushDispatch(PendingWaygateDispatchKind.SecretSolved, (byte)teamId, san.SanctumId, sx, sy);
        return true;
    }

    public int DrainPendingDispatches(Span<PendingWaygateDispatch> dest)
    {
        int n = Math.Min(PendingDispatchCount, dest.Length);
        for (int i = 0; i < n; i++) dest[i] = PendingDispatches[i];
        PendingDispatchCount = 0;
        return n;
    }

    private void PushDispatch(PendingWaygateDispatchKind kind, byte teamId, ushort targetId, float wx, float wy)
    {
        if (PendingDispatchCount >= PendingDispatches.Length)
        {
            for (int i = 1; i < PendingDispatches.Length; i++) PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = PendingDispatches.Length - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingWaygateDispatch
        {
            Kind = kind, TeamId = teamId, TargetId = targetId, WorldX = wx, WorldY = wy
        };
    }

    public void ExportState(BinaryWriter bw)
    {
        bw.Write(WaygateCount);
        for (int i = 0; i < WaygateCount; i++)
        {
            ref readonly var g = ref Waygates[i];
            bw.Write(g.ActiveSlot);
            bw.Write(g.GateId);
            bw.Write(g.TileX);
            bw.Write(g.TileY);
            bw.Write(g.OwnerFactionId);
            bw.Write((byte)g.Tier);
            bw.Write((byte)g.StateFlags);
            bw.Write(g.TargetGateIdx);
            bw.Write(g.FuelBuffer);
            bw.Write(g.CooldownExpireTick);
            bw.Write(g.BeaconExpireTick);
        }
        bw.Write(SealPillarCount);
        for (int i = 0; i < SealPillarCount; i++)
        {
            ref readonly var p = ref SealPillars[i];
            bw.Write(p.Active); bw.Write(p.PillarId); bw.Write(p.TileX); bw.Write(p.TileY);
            bw.Write(p.OwnerFactionId); bw.Write(p.CooldownExpireTick);
        }
        for (int t = 0; t < MaxTeams; t++)
        {
            ref readonly var tp = ref TeamProgress[t];
            bw.Write(tp.CodexFragmentMask); bw.Write(tp.CompletedSetsMask);
            bw.Write(tp.SanctumRevealedMask); bw.Write(tp.SecretSolvedMask);
            bw.Write(tp.ArtifactsMask); bw.Write(tp.HasInfiniteWheelRune);
        }
    }

    public void ImportState(BinaryReader br)
    {
        WaygateCount = Math.Clamp(br.ReadInt32(), 0, WaygateAndSecretsCatalogs.MaxWaygates);
        for (int i = 0; i < WaygateCount; i++)
        {
            Waygates[i] = new WaygateNode
            {
                ActiveSlot = br.ReadByte(), GateId = br.ReadUInt16(),
                TileX = br.ReadInt16(), TileY = br.ReadInt16(),
                OwnerFactionId = br.ReadByte(), Tier = (WaygateTier)br.ReadByte(),
                StateFlags = (WaygateFlags)br.ReadByte(), TargetGateIdx = br.ReadByte(),
                FuelBuffer = br.ReadSingle(), CooldownExpireTick = br.ReadUInt32(),
                BeaconExpireTick = br.ReadUInt32(), Hp = 2400f, MaxHp = 2400f
            };
        }
        SealPillarCount = Math.Clamp(br.ReadInt32(), 0, WaygateAndSecretsCatalogs.MaxSealPillars);
        for (int i = 0; i < SealPillarCount; i++)
        {
            SealPillars[i] = new SealPillarNode
            {
                Active = br.ReadByte(), PillarId = br.ReadUInt16(),
                TileX = br.ReadInt16(), TileY = br.ReadInt16(),
                OwnerFactionId = br.ReadByte(), CooldownExpireTick = br.ReadUInt32(),
                Hp = 2200f, MaxHp = 2200f
            };
        }
        for (int t = 0; t < MaxTeams; t++)
        {
            TeamProgress[t] = new CodexAndSecretState
            {
                CodexFragmentMask = br.ReadUInt32(), CompletedSetsMask = br.ReadByte(),
                SanctumRevealedMask = br.ReadByte(), SecretSolvedMask = br.ReadByte(),
                ArtifactsMask = br.ReadByte(), HasInfiniteWheelRune = br.ReadByte(),
                ScanningNodeIdx = -1
            };
        }
    }

    private static float ComputeTeamLoyaltyAvg(SimWorld sim, int teamId)
    {
        var ss = sim.Colony.Settlements;
        float sum = 0f;
        int count = 0;
        for (int i = 0; i < ss.SettlementCount; i++)
        {
            if (!ss.Active[i] || ss.OwnerTeam[i] != teamId) continue;
            sum += ss.Loyalty[i];
            count++;
        }
        return count > 0 ? sum / count : 0f;
    }

    private static bool TrySnapDryTile(RwTmxMap map, ref int tx, ref int ty, int rad)
    {
        for (int r = 0; r <= rad; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int x = tx + dx, y = ty + dy;
                    if ((uint)x >= (uint)map.Width || (uint)y >= (uint)map.Height) continue;
                    var tf = map.GetTerrainFlags(x, y);
                    if ((tf & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.Cliff | TileTerrainFlags.Lava | TileTerrainFlags.LavaCliff)) == 0)
                    { tx = x; ty = y; return true; }
                }
        return false;
    }

    private static int CountBits(byte b)
    {
        int c = 0;
        for (int i = 0; i < 8; i++) if ((b & (1 << i)) != 0) c++;
        return c;
    }

    private static uint Hash(uint a, uint b, uint c)
    {
        uint h = a * 374761393u + b * 668265263u + c * 2147483647u;
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }
}

