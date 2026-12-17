using System;
using Godot;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;

namespace AetherCrown.Rendering;

public sealed partial class ColonyAndCitizenRenderer
{
    private const int RigTrackerConvoyBase = 640;     // 640..895
    private const int RigTrackerBuildingBase = 896;   // 896..1407

    private readonly RigRuntimeTracker _rigTracker = new(1536);
    private Texture2D? _vehiclePartsTex;
    private Texture2D? _dynamicFxTex;
    private Texture2D? _beastDragonTex;
    private Texture2D? _empireBuildingsTex;
    private Texture2D? _mainHallsTex;
    private bool _hasModularPartTextures;

    public int SelectedCitizenIdx { get; set; } = -1;
    public int SelectedColonyBuildingIdx { get; set; } = -1;
    public int GhostColonyKind { get; set; } = -1;
    public int GhostColonySid { get; set; } = -1;
    public Vector2 GhostColonyWorldPos { get; set; }
    public bool GhostColonyValid { get; set; } = true;
    public byte ObjectiveStep { get; set; }
    public int ObjectiveTargetBldIdx { get; set; } = -1;
    public Vector2 ObjectiveTargetWorldPos { get; set; }

    private void LoadModularRigTextures(IO.RwAssetVfs vfs)
    {
        DragonBonesCurveBank.LoadFromVfs(vfs);
        _vehiclePartsTex = LoadPngTexture(vfs, "assets/rig_parts/vehicle_parts_atlas.png");
        _dynamicFxTex = LoadPngTexture(vfs, "assets/rig_parts/dynamic_fx_atlas.png");
        _beastDragonTex = LoadPngTexture(vfs, "assets/rig_parts/beast_dragon_parts_atlas.png");
        _empireBuildingsTex = LoadPngTexture(vfs, "assets/settlements/empire_buildings_atlas.png");
        _mainHallsTex = LoadPngTexture(vfs, "assets/settlements/main_halls_atlas.png");

        _hasModularPartTextures = _vehiclePartsTex != null && _dynamicFxTex != null;
        if (_ySortMat != null)
        {
            if (_vehiclePartsTex != null) _ySortMat.SetShaderParameter("u_vehicle_parts_tex", _vehiclePartsTex);
            if (_dynamicFxTex != null) _ySortMat.SetShaderParameter("u_dynamic_fx_tex", _dynamicFxTex);
            if (_beastDragonTex != null) _ySortMat.SetShaderParameter("u_beast_dragon_tex", _beastDragonTex);
            if (_empireBuildingsTex != null) _ySortMat.SetShaderParameter("u_empire_buildings_tex", _empireBuildingsTex);
            if (_mainHallsTex != null) _ySortMat.SetShaderParameter("u_main_halls_tex", _mainHallsTex);
        }
    }

    private static float SheetToAtlasId(PartAtlasSheet sheet) => sheet switch
    {
        PartAtlasSheet.VehicleParts => 6.0f,
        PartAtlasSheet.DynamicFx => 7.0f,
        PartAtlasSheet.BeastDragonParts => 9.0f,
        PartAtlasSheet.EmpireBuildings => 10.0f,
        _ => 0.0f
    };

    private void EmitRigPartsToYSort(
        Span<RigPartDrawCmd> parts,
        int partCount,
        float worldX,
        float worldY,
        float baseBottomY,
        ref int itemCount)
    {
        for (int p = 0; p < partCount && itemCount < MaxYSortInstances; p++)
        {
            ref readonly RigPartDrawCmd cmd = ref parts[p];
            if (cmd.Sheet == PartAtlasSheet.BaseUnitHull || cmd.Alpha <= 0.01f)
                continue;

            float aid = SheetToAtlasId(cmd.Sheet);
            float du = 1f / Math.Max(1, (int)cmd.SheetCols);
            float dv = 1f / Math.Max(1, (int)cmd.SheetRows);
            float u0 = cmd.CellCol * du;
            float v0 = cmd.CellRow * dv;
            if (cmd.FlipX != 0) du = -du;

            int flashBucket = Math.Clamp((int)MathF.Round(cmd.Flash * 10f), 0, 10);
            float u0Packed = u0 + flashBucket * 2.0f;
            float v0Packed = aid * 2.0f + v0;

            float cr = cmd.IsShadow != 0 ? 0f : cmd.TintR;
            float cg = cmd.IsShadow != 0 ? 0f : cmd.TintG;
            float cb = cmd.IsShadow != 0 ? 0f : cmd.TintB;

            PushItemRotated(
                baseBottomY + cmd.ZBias,
                worldX + cmd.OffsetX,
                worldY + cmd.OffsetY,
                cmd.Width,
                cmd.Height,
                cmd.RotRad,
                cr, cg, cb, cmd.Alpha,
                u0Packed, v0Packed, du, dv,
                ref itemCount);
        }
    }

    private void PushItemRotated(
        float bottomY, float x, float y, float w, float h, float rotRad,
        float r, float g, float b, float a,
        float u0Packed, float v0Packed, float du, float dv,
        ref int itemCount)
    {
        if (itemCount >= MaxYSortInstances) return;
        _sortBottomY[itemCount] = bottomY;
        _sortIndices[itemCount] = itemCount;
        _items[itemCount++] = new YSortItem
        {
            X = x, Y = y, W = w, H = h, RotRad = rotRad,
            R = r, G = g, B = b, A = a,
            U0 = u0Packed, V0Packed = v0Packed, Du = du, Dv = dv
        };
    }

    private void EmitModularConvoy(
        int routeIdx,
        in SupplyRouteSlot rt,
        float renderDelta,
        float tr, float tg, float tb,
        ref int itemCount)
    {
        float hpRatio = rt.ConvoyMaxHp > 0.01f ? Math.Clamp(rt.ConvoyHp / rt.ConvoyMaxHp, 0f, 1f) : 1f;
        RigAnimState desired = hpRatio < 0.30f ? RigAnimState.Wounded : RigAnimState.Walk;

        _rigTracker.UpdateChannel(
            RigTrackerConvoyBase + Math.Clamp(routeIdx, 0, 255), renderDelta, rt.ConvoyX, rt.ConvoyY, rt.ConvoyHp,
            0f, false, desired, 6.5f, 0.4f,
            out RigAnimState prevSt, out float cf01, out _, out float hurt01,
            out float wheelRad, out _, out _);

        var inp = new RigEvalInput
        {
            Archetype = RigArchetypeKind.VehicleConvoy,
            State = desired,
            PrevState = prevSt,
            CrossFade01 = cf01,
            AnimTimeSec = _rigTracker.ClockSec,
            HurtFlash01 = hurt01,
            WheelAngleRad = wheelRad,
            SpeedPx = 64f,
            HpRatio = hpRatio,
            BaseSizePx = 54f,
            Dir5 = rt.ConvoyDir5,
            FlipX = rt.ConvoyFlipX,
            SeedSalt = (uint)(routeIdx * 43)
        };

        Span<RigPartDrawCmd> parts = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
        int pCount = ProceduralBoneRigEvaluator.Evaluate(in inp, tr, tg, tb, 1f, parts);
        EmitRigPartsToYSort(parts, pCount, rt.ConvoyX, rt.ConvoyY - 6f, rt.ConvoyY + 4f, ref itemCount);
    }

    private void EmitColonyBuildingDynamicLayers(
        int bIdx,
        in ColonyBuildingSlot b,
        SettlementStore ss,
        float bottomY,
        float sizePx,
        float renderDelta,
        float tr, float tg, float tb,
        ref int itemCount)
    {
        if (b.Kind is ColonyBuildingKind.Farm4Season or ColonyBuildingKind.FlowerBush or ColonyBuildingKind.WardBanner)
            return;

        float hpRatio = b.MaxHp > 0.01f ? Math.Clamp(b.Hp / b.MaxHp, 0f, 1f) : 1f;
        RigAnimState desired = hpRatio < 0.30f ? RigAnimState.Wounded : RigAnimState.IdleBreathe;

        _rigTracker.UpdateChannel(
            RigTrackerBuildingBase + Math.Clamp(bIdx, 0, 511), renderDelta, b.PosX, b.PosY, b.Hp,
            0f, false, desired, 0f, 0.5f,
            out RigAnimState prevSt, out float cf01, out _, out float hurt01,
            out _, out _, out _);

        bool hasBanner = b.Kind is ColonyBuildingKind.SettlementHall or ColonyBuildingKind.EnclaveHuman or ColonyBuildingKind.EnclaveElf or ColonyBuildingKind.EnclaveDwarf or ColonyBuildingKind.EnclaveOrc;
        bool working = b.Kind is ColonyBuildingKind.Kitchen or ColonyBuildingKind.EnclaveDwarf or ColonyBuildingKind.EnclaveOrc ||
                       (b.Kind == ColonyBuildingKind.DanceFloor && ss.FestivalTimerSec[b.SettlementId] > 0f);
        byte teamEra = _world?.Empire.GetTeamEra(b.TeamId) ?? 1;
        bool hasCrystal = b.Kind is ColonyBuildingKind.HospitalSanctum or ColonyBuildingKind.GrandSanctum or ColonyBuildingKind.Wayshrine or ColonyBuildingKind.BreedingPen ||
                          (b.Kind == ColonyBuildingKind.SettlementHall && (ss.Tier[b.SettlementId] >= SettlementTier.CitadelT3 || teamEra >= 3));

        var inp = new RigEvalInput
        {
            Archetype = RigArchetypeKind.BuildingSettlementHall,
            State = desired,
            PrevState = prevSt,
            CrossFade01 = cf01,
            AnimTimeSec = _rigTracker.ClockSec,
            HurtFlash01 = hurt01,
            HpRatio = hpRatio,
            BaseSizePx = sizePx,
            BuildProgress01 = 1f,
            EraTier = teamEra,
            IsWorkingActive = (byte)(working ? 1 : 0),
            HasBanner = (byte)(hasBanner ? 1 : 0),
            HasAetherCrystal = (byte)(hasCrystal ? 1 : 0),
            IsWindmill = (byte)((b.Kind == ColonyBuildingKind.SettlementHall && (ss.Tier[b.SettlementId] == SettlementTier.MarketTownT2 || teamEra >= 4)) ? 1 : 0),
            SeedSalt = (uint)(bIdx * 59 + b.SettlementId)
        };

        Span<RigPartDrawCmd> parts = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
        int pCount = ProceduralBoneRigEvaluator.Evaluate(in inp, tr, tg, tb, 1f, parts);
        EmitRigPartsToYSort(parts, pCount, b.PosX, b.PosY - sizePx * 0.22f, bottomY + 0.02f, ref itemCount);

        // Hatchery wobbling eggs right inside nest!
        if (b.Kind == ColonyBuildingKind.Hatchery && _world != null && _beastDragonTex != null)
        {
            int incBase = b.TeamId * SimCore.Empire.EmpireProgressionSystem.IncubatorsPerTeam;
            for (int n = 0; n < SimCore.Empire.EmpireProgressionSystem.IncubatorsPerTeam; n++)
            {
                ref readonly var inc = ref _world.Empire.Incubators[incBase + n];
                if (inc.Active == 0) continue;
                float prog = inc.TargetTicks > 0 ? Math.Clamp(inc.ProgressTicks / (float)inc.TargetTicks, 0f, 1f) : 0.5f;
                var eggInp = new RigEvalInput
                {
                    Archetype = RigArchetypeKind.HatcheryEggNest,
                    State = RigAnimState.IdleBreathe,
                    AnimTimeSec = _rigTracker.ClockSec,
                    BaseSizePx = 28f,
                    EggProgress01 = prog,
                    SeedSalt = inc.Seed + (uint)n
                };
                int ep = ProceduralBoneRigEvaluator.Evaluate(in eggInp, tr, tg, tb, 1f, parts);
                float ox = (n - 1.5f) * 14f;
                EmitRigPartsToYSort(parts, ep, b.PosX + ox, b.PosY + 6f, bottomY + 0.05f, ref itemCount);
            }
        }
    }
}
