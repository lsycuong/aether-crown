using System;
using AetherCrown.Map;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    public int CreateMultiModalSupplyRoute(
        SimWorld world,
        byte ownerTeam,
        int sourceSid,
        int destSid,
        ColonyResourceKind kind,
        float portAX, float portAY,
        float portBX, float portBY,
        SupplyRouteMode mode = SupplyRouteMode.MultiModalSea)
    {
        int idx = CreateSupplyRoute(ownerTeam, sourceSid, destSid, kind, autoReplace: true, virtualLod: false);
        if (idx < 0) return -1;
        ref var r = ref Routes[idx];
        r.Mode = mode;
        r.CurrentLeg = 0;
        r.TargetTitanIdx = -1;
        r.PortAX = portAX;
        r.PortAY = portAY;
        r.PortBX = portBX;
        r.PortBY = portBY;
        r.CargoCapacity = mode switch
        {
            SupplyRouteMode.Rail => 650f,
            SupplyRouteMode.MultiModalSea => 600f,
            SupplyRouteMode.SkySkiff => 320f,
            _ => 150f
        };
        r.ConvoyMaxHp = mode == SupplyRouteMode.MultiModalSea ? 950f : 650f;
        r.ConvoyHp = r.ConvoyMaxHp;
        r.CargoAmount = 0f;
        LoadConvoyAtSource(ref r);
        _ = world;
        return idx;
    }

    public int CreateSkySkiffTitanRoute(SimWorld world, byte ownerTeam, int sourceSid, int titanIdx, ColonyResourceKind kind)
    {
        if ((uint)sourceSid >= SettlementStore.MaxSettlements || !Settlements.Active[sourceSid]) return -1;
        if ((uint)titanIdx >= Titans.TitanAndRailSystem.MaxTitans || world.Titans.Titans[titanIdx].Active == 0) return -1;

        for (int i = 0; i < MaxSupplyRoutes; i++)
        {
            if (Routes[i].Active != 0) continue;
            Routes[i] = new SupplyRouteSlot
            {
                Active = 1,
                OwnerTeam = ownerTeam,
                SourceSettlementId = (ushort)sourceSid,
                DestSettlementId = (ushort)sourceSid,
                ResourceKind = kind,
                Flags = SupplyRouteFlags.AutoReplace,
                ConvoyAlive = 1,
                Returning = 0,
                ConvoyX = Settlements.PosX[sourceSid],
                ConvoyY = Settlements.PosY[sourceSid],
                ConvoyHp = 650f,
                ConvoyMaxHp = 650f,
                CargoCapacity = 320f,
                Mode = SupplyRouteMode.SkySkiff,
                TargetTitanIdx = (sbyte)titanIdx
            };
            LoadConvoyAtSource(ref Routes[i]);
            if (i >= RouteCount) RouteCount = i + 1;
            return i;
        }
        return -1;
    }

    public static float GetSeasonFarmMultiplier(SeasonKind season) => season switch
    {
        SeasonKind.Spring => 1.40f,
        SeasonKind.Summer => 1.15f,
        SeasonKind.Autumn => 1.35f,
        SeasonKind.Winter => 0.0f,
        _ => 1.0f
    };

    private float GetStock(int sid, ColonyResourceKind kind) => kind switch
    {
        ColonyResourceKind.Rations => Settlements.StockRations[sid],
        ColonyResourceKind.Alloy => Settlements.StockAlloy[sid],
        _ => Settlements.StockFuel[sid]
    };

    private void AddStock(int sid, ColonyResourceKind kind, float delta)
    {
        switch (kind)
        {
            case ColonyResourceKind.Rations:
                Settlements.StockRations[sid] = MathF.Max(0f, Settlements.StockRations[sid] + delta);
                break;
            case ColonyResourceKind.Alloy:
                Settlements.StockAlloy[sid] = MathF.Max(0f, Settlements.StockAlloy[sid] + delta);
                break;
            default:
                Settlements.StockFuel[sid] = MathF.Max(0f, Settlements.StockFuel[sid] + delta);
                break;
        }
    }

    public static void ComputeFacing5(float dx, float dy, out byte dir5, out byte flipX)
    {
        if (MathF.Abs(dx) < 1e-4f && MathF.Abs(dy) < 1e-4f)
        {
            dir5 = 4; // S
            flipX = 0;
            return;
        }
        // atan2: 0=E, +PI/2=S, +-PI=W, -PI/2=N
        float ang = MathF.Atan2(dy, dx);
        // Quantize to 8 sectors starting from N (-PI/2): 0=N, 1=NE, 2=E, 3=SE, 4=S, 5=SW, 6=W, 7=NW
        float shifted = ang + MathF.PI * 0.5f;
        if (shifted < 0f) shifted += MathF.Tau;
        int dir8 = ((int)MathF.Round(shifted / (MathF.Tau / 8f))) & 7;
        switch (dir8)
        {
            case 0: dir5 = 0; flipX = 0; break; // N
            case 1: dir5 = 1; flipX = 0; break; // NE
            case 2: dir5 = 2; flipX = 0; break; // E
            case 3: dir5 = 3; flipX = 0; break; // SE
            case 4: dir5 = 4; flipX = 0; break; // S
            case 5: dir5 = 3; flipX = 1; break; // SW = FlipX(SE)
            case 6: dir5 = 2; flipX = 1; break; // W  = FlipX(E)
            default: dir5 = 1; flipX = 1; break;// NW = FlipX(NE)
        }
    }

    private static uint DeterministicHash(int seed, long tick, int salt)
    {
        unchecked
        {
            uint h = (uint)seed ^ (uint)(tick * 0x9E3779B9u) ^ (uint)(salt * 0x85EBCA6Bu);
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            h *= 0x846CA68Bu;
            h ^= h >> 16;
            return h;
        }
    }
}
