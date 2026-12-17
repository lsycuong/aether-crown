using System;
using Godot;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// Single Unified Y-Sort GPU <see cref="MultiMeshInstance2D"/> renderer (0-alloc per frame) that
/// depth-sorts <see cref="UnifiedYSortEntityKind.WorldProp"/>, <see cref="UnifiedYSortEntityKind.CitizenActor"/>,
/// <see cref="UnifiedYSortEntityKind.UnitActor"/> (soldiers, officers, commanders), and
/// <see cref="UnifiedYSortEntityKind.CompanionPet"/> (with Phase 08 slots ready for WorldMonster/WorldNpc)
/// in one pass, then emits exact 1:1 multi-layer painter quads into <c>_shadowMesh</c> and <c>_mainMesh</c>.
/// </summary>
public sealed partial class UnifiedYSortRenderer : Node2D
{
    private const int Stride = 16;
    private const int MaxProps = WorldPropAndEffectBatcher.DefaultCapacity;
    private const int MaxSortEntities = 32768;
    private const int InitialMainCapacity = 4096;
    private const int MaxMainCapacity = 65536;
    private const int InitialShadowCapacity = 1024;
    private const int MaxShadowCapacity = 32768;
    private const int InitialTeamRingCapacity = 512;
    private const int MaxTeamRingCapacity = 16384;

    private const int PetCitizenBit = 1 << 23;
    private const int SlotIndexMask = 0x007FFFFF;
    private const int KindShift = 24;

    private RealmMasterCatalog? _catalog;
    private RealmSpriteAtlas? _atlas;
    private readonly RealmActorAtlasCache _actorCache = new();
    private RealmActorPainter? _painter;

    private WorldPropBatchRenderer? _worldPropRenderer;
    private SimWorld? _world;
    private RwCamera? _camera;

    private MultiMesh _shadowMesh = null!;
    private MultiMeshInstance2D _shadowNode = null!;
    private ShaderMaterial? _shadowMat;
    private float[] _shadowBuf = new float[InitialShadowCapacity * Stride];

    private MultiMesh _teamRingMesh = null!;
    private MultiMeshInstance2D _teamRingNode = null!;
    private float[] _teamRingBuf = new float[InitialTeamRingCapacity * Stride];

    private MultiMesh _mainMesh = null!;
    private MultiMeshInstance2D _mainNode = null!;
    private ShaderMaterial? _mainMat;
    private float[] _mainBuf = new float[InitialMainCapacity * Stride];

    private ActorLabelOverlayNode _labelNode = null!;

    // Pre-allocated 0-alloc per-frame scratch buffers
    private readonly WorldYSortSpriteItem[] _propScratch = new WorldYSortSpriteItem[MaxProps];
    private readonly long[] _sortKeys = new long[MaxSortEntities];
    private readonly int[] _sortRefs = new int[MaxSortEntities];
    private readonly RealmQuadEmit[] _quadScratch = new RealmQuadEmit[64];
    private readonly int[] _teamAlliances = new int[EconomyAndBuildSystem.MaxTeams];
    private readonly float[] _teamR = new float[EconomyAndBuildSystem.MaxTeams];
    private readonly float[] _teamG = new float[EconomyAndBuildSystem.MaxTeams];
    private readonly float[] _teamB = new float[EconomyAndBuildSystem.MaxTeams];

    private int _lowUsageFrames;

    public bool FilterByFog { get; set; }
    public int ViewerAlliance { get; set; }
    public byte ViewArenaId { get; set; }
    public int SelectedCitizenIdx { get; set; } = -1;
    public bool ShowTeamRings { get; set; } = true;

    public bool IsActive => _painter != null && _actorCache.IsBound && _atlas != null && _atlas.IsBuilt;
    public int VisibleEntityCount { get; private set; }
    public int VisibleMainQuadCount => _mainMesh?.VisibleInstanceCount ?? 0;
    public int VisibleShadowQuadCount => _shadowMesh?.VisibleInstanceCount ?? 0;
    public int VisibleTeamRingCount => _teamRingMesh?.VisibleInstanceCount ?? 0;

    public override void _Ready()
    {
        ZIndex = 3;
        var quad = new QuadMesh { Size = new Vector2(1f, 1f) };
        Shader? realmShader = ResourceLoader.Load<Shader>("res://shaders/realm_sprite_instanced.gdshader");
        Shader? ringShader = ResourceLoader.Load<Shader>("res://shaders/rw_overlay_instanced.gdshader");

        (_shadowMesh, _shadowNode, _shadowMat) = CreateBatch("UnifiedShadowMultiMesh", quad, realmShader, InitialShadowCapacity, zIndex: 0);
        (_teamRingMesh, _teamRingNode, _) = CreateBatch("UnifiedTeamRingMultiMesh", quad, ringShader, InitialTeamRingCapacity, zIndex: 0);
        (_mainMesh, _mainNode, _mainMat) = CreateBatch("UnifiedActorPropYSortMultiMesh", quad, realmShader, InitialMainCapacity, zIndex: 1);

        AddChild(_shadowNode);
        AddChild(_teamRingNode);
        AddChild(_mainNode);

        _labelNode = new ActorLabelOverlayNode(this) { Name = "UnifiedActorLabels", ZIndex = 5 };
        AddChild(_labelNode);
    }

    private static (MultiMesh Mesh, MultiMeshInstance2D Node, ShaderMaterial? Mat) CreateBatch(
        string name, QuadMesh quad, Shader? shader, int capacity, int zIndex)
    {
        var mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = quad,
            CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
            InstanceCount = capacity,
            VisibleInstanceCount = 0
        };
        ShaderMaterial? mat = shader != null ? new ShaderMaterial { Shader = shader } : null;
        var node = new MultiMeshInstance2D
        {
            Name = name,
            Multimesh = mesh,
            ZIndex = zIndex,
            TextureFilter = TextureFilterEnum.Nearest,
            Material = mat
        };
        return (mesh, node, mat);
    }

    public void BindAssets(RealmMasterCatalog? catalog, RealmSpriteAtlas? atlas)
    {
        _catalog = catalog;
        _atlas = atlas;
        _painter = null;
        if (catalog == null || !catalog.IsLoaded || atlas == null || !atlas.IsBuilt)
            return;

        _actorCache.BindFromAtlas(catalog, path => atlas.ResolveHandle(path, isWorldDomain: false));
        _painter = new RealmActorPainter(catalog, atlas.Packer, _actorCache);
        BindWorldEntityPainter(catalog, atlas);

        ApplyAtlasToMaterial(_shadowMat, _shadowNode, atlas);
        ApplyAtlasToMaterial(_mainMat, _mainNode, atlas);
    }

    public void BindWorld(SimWorld world) => _world = world;
    public void BindCamera(RwCamera camera) => _camera = camera;
    public void BindWorldPropRenderer(WorldPropBatchRenderer? propRenderer) => _worldPropRenderer = propRenderer;

    public void SyncFromSim(float renderAlpha)
    {
        if (!IsActive || _world == null || _painter == null || _mainMesh == null)
        {
            ClearMeshes();
            return;
        }

        float alpha = Math.Clamp(renderAlpha, 0f, 1f);
        float camZoom = _camera?.Zoom.X ?? 1f;
        WorldClock clock = _world.Clock;

        var tintVec = new Vector3(clock.TintR, clock.TintG, clock.TintB);
        if (_mainMat != null)
        {
            _mainMat.SetShaderParameter("day_night_tint", tintVec);
            _mainMat.SetShaderParameter("night_factor", clock.NightFactor);
            _mainMat.SetShaderParameter("blood_eclipse", clock.BloodEclipseIntensity);
        }
        if (_shadowMat != null)
        {
            _shadowMat.SetShaderParameter("day_night_tint", tintVec);
            _shadowMat.SetShaderParameter("night_factor", clock.NightFactor);
            _shadowMat.SetShaderParameter("blood_eclipse", clock.BloodEclipseIntensity);
        }

        Rect2 rawView = _camera != null
            ? _camera.GetVisibleWorldRect()
            : new Rect2(-100000f, -100000f, 200000f, 200000f);
        Rect2 view = _camera != null ? rawView.Grow(160f) : rawView;
        float minX = view.Position.X, maxX = view.End.X;
        float minY = view.Position.Y, maxY = view.End.Y;

        bool fogCheck = FilterByFog && _world.Fog.FogEnabled && _world.CurrentMap != null;
        byte[]? fogGrid = (fogCheck && !_world.Fog.IsSparseMode) ? _world.Fog.GetOrCreateAllianceGrid(ViewerAlliance) : null;
        int fogW = _world.Fog.Width;
        int fogH = _world.Fog.Height;
        int tw = _world.CurrentMap?.TileWidth ?? 24;
        int th = _world.CurrentMap?.TileHeight ?? 24;
        float invTw = 1f / Math.Max(1, tw);
        float invTh = 1f / Math.Max(1, th);

        for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
        {
            _teamAlliances[t] = _world.Economy.GetTeam(t).Alliance;
            RwColorRgb tc = RwTeamColors.GetColor(t);
            _teamR[t] = tc.R / 255f;
            _teamG[t] = tc.G / 255f;
            _teamB[t] = tc.B / 255f;
        }

        int entityCount = 0;
        int ringCount = 0;
        bool drawRings = ShowTeamRings && camZoom >= 0.35f;
        _labelCount = 0;
        bool gatherLabels = camZoom >= 0.70f;

        // 1. Collect visible WorldProps (when on ContinentWorld and in overworld ViewArenaId == 0)
        int propCount = 0;
        if (ViewArenaId == 0 && camZoom >= 0.24f && _worldPropRenderer != null &&
            _world.CurrentMap != null && _world.CurrentMap.IsContinentWorld)
        {
            propCount = _worldPropRenderer.CollectVisiblePropsForYSort(
                view,
                _world.Props,
                _propScratch.AsSpan(),
                _world.Fog,
                ViewerAlliance,
                FilterByFog,
                clock.NightFactor,
                sortOutput: false);

            for (int i = 0; i < propCount && entityCount < MaxSortEntities; i++)
            {
                _sortKeys[entityCount] = RealmActorPainter.PackYSortKey(_propScratch[i].SortY, UnifiedYSortEntityKind.WorldProp, entityCount);
                _sortRefs[entityCount] = ((int)UnifiedYSortEntityKind.WorldProp << KindShift) | i;
                entityCount++;
            }
        }

        // 2. Collect visible Citizens & Citizen Companion Pets (overworld only)
        ColonySimulationSystem col = _world.Colony;
        ActorMotionState[] citizenMotions = _world.ActorMotions.CitizenMotions;
        if (ViewArenaId == 0)
        {
            int cCount = col.VisualCitizenCount;
            for (int i = 0; i < cCount && entityCount < MaxSortEntities; i++)
            {
                ref readonly VisualCitizenSlot u = ref col.Citizens[i];
                if (u.Alive == 0 || u.State == CitizenState.TentHeart || !u.Profile.IsEnabled) continue;

                float ux = (u.PrevPosX != 0f || u.PrevPosY != 0f) ? u.PrevPosX + (u.PosX - u.PrevPosX) * alpha : u.PosX;
                float uy = (u.PrevPosX != 0f || u.PrevPosY != 0f) ? u.PrevPosY + (u.PosY - u.PrevPosY) * alpha : u.PosY;
                if (ux < minX || ux > maxX || uy < minY || uy > maxY) continue;

                if (fogCheck && IsEnemyHiddenByFog(u.TeamId, ux, uy, fogGrid, fogW, fogH, invTw, invTh))
                    continue;

                _sortKeys[entityCount] = RealmActorPainter.PackYSortKey(uy, UnifiedYSortEntityKind.CitizenActor, entityCount);
                _sortRefs[entityCount] = ((int)UnifiedYSortEntityKind.CitizenActor << KindShift) | i;
                entityCount++;

                if (drawRings && i == SelectedCitizenIdx && ringCount < MaxTeamRingCapacity)
                    PushTeamRing(u.TeamId, ux, uy, isCommander: false, isSelected: true, ref ringCount);

                if (gatherLabels && i == SelectedCitizenIdx && _labelCount < MaxSparseLabels)
                    PushSparseLabel(ux, uy + citizenMotions[i].JumpZ - (u.Profile.MountKind != 0 ? 48f : 38f), u.Profile.Level, u.TeamId, isCommander: false, cmdIdx: -1);

                if (u.Profile.PetIndex >= 0 && citizenMotions[i].PetInitialized != 0 && entityCount < MaxSortEntities)
                {
                    ref readonly ActorMotionState cm = ref citizenMotions[i];
                    float px = cm.PrevPetX != cm.PetX ? cm.PrevPetX + (cm.PetX - cm.PrevPetX) * alpha : cm.PetX;
                    float py = cm.PrevPetY != cm.PetY ? cm.PrevPetY + (cm.PetY - cm.PrevPetY) * alpha : cm.PetY;
                    if (px >= minX && px <= maxX && py >= minY && py <= maxY)
                    {
                        _sortKeys[entityCount] = RealmActorPainter.PackYSortKey(py, UnifiedYSortEntityKind.CompanionPet, entityCount);
                        _sortRefs[entityCount] = ((int)UnifiedYSortEntityKind.CompanionPet << KindShift) | PetCitizenBit | i;
                        entityCount++;
                    }
                }
            }
        }

        // 3. Collect visible Units (Soldiers, Officers, Commanders) & Unit Companion Pets
        UnitStore store = _world.Store;
        ActorProfileData[] unitProfiles = _world.Actors.UnitProfiles;
        ActorMotionState[] unitMotions = _world.ActorMotions.UnitMotions;
        int activeUnits = store.ActiveCount;
        int[] activeIdx = store.ActiveIndices;
        UnitFlags[] uFlags = store.Flags;
        byte[] arenaIds = store.ArenaId;
        float[] uPosX = store.PosX, uPosY = store.PosY, uPrevX = store.PrevPosX, uPrevY = store.PrevPosY;
        int[] uTeams = store.TeamId;
        uint[] uCustom = store.CustomFlags;

        for (int a = 0; a < activeUnits && entityCount < MaxSortEntities; a++)
        {
            int s = activeIdx[a];
            if (arenaIds[s] != ViewArenaId) continue;
            UnitFlags uf = uFlags[s];
            if ((uf & UnitFlags.CarriedInTransport) != 0) continue;
            if (unitProfiles[s].Enabled == 0) continue;

            float x0 = uPrevX[s], x1 = uPosX[s], y0 = uPrevY[s], y1 = uPosY[s];
            float ux = x0 != x1 ? x0 + (x1 - x0) * alpha : x1;
            float uy = y0 != y1 ? y0 + (y1 - y0) * alpha : y1;
            if (ux < minX || ux > maxX || uy < minY || uy > maxY) continue;

            int team = uTeams[s];
            if (fogCheck && IsEnemyHiddenByFog(team, ux, uy, fogGrid, fogW, fogH, invTw, invTh))
                continue;

            _sortKeys[entityCount] = RealmActorPainter.PackYSortKey(uy, UnifiedYSortEntityKind.UnitActor, entityCount);
            _sortRefs[entityCount] = ((int)UnifiedYSortEntityKind.UnitActor << KindShift) | s;
            entityCount++;

            bool isCmd = (uCustom[s] & UnitStore.CustomFlagCommander) != 0;
            bool isSel = (uf & UnitFlags.Selected) != 0;
            if (drawRings && isSel && ringCount < MaxTeamRingCapacity)
                PushTeamRing(team, ux, uy, isCmd, isSelected: true, ref ringCount);

            if (gatherLabels && (isCmd || isSel) && _labelCount < MaxSparseLabels)
            {
                bool mounted = unitProfiles[s].MountKind != 0 && unitProfiles[s].MountIndex >= 0;
                float ly = uy + unitMotions[s].JumpZ - (mounted ? 48f : 38f);
                PushSparseLabel(ux, ly, unitProfiles[s].Level, team, isCmd, cmdIdx: isCmd ? FindCommanderIndex(s) : -1);
            }

            if (unitProfiles[s].PetIndex >= 0 && unitMotions[s].PetInitialized != 0 && entityCount < MaxSortEntities)
            {
                ref readonly ActorMotionState um = ref unitMotions[s];
                float px = um.PrevPetX != um.PetX ? um.PrevPetX + (um.PetX - um.PrevPetX) * alpha : um.PetX;
                float py = um.PrevPetY != um.PetY ? um.PrevPetY + (um.PetY - um.PrevPetY) * alpha : um.PetY;
                if (px >= minX && px <= maxX && py >= minY && py <= maxY)
                {
                    _sortKeys[entityCount] = RealmActorPainter.PackYSortKey(py, UnifiedYSortEntityKind.CompanionPet, entityCount);
                    _sortRefs[entityCount] = ((int)UnifiedYSortEntityKind.CompanionPet << KindShift) | s;
                    entityCount++;
                }
            }
        }

        // 3b. Collect visible WorldMonsters, WorldBosses & WorldNpcs (Phase 08)
        CollectWorldMonstersAndNpcsForYSort(fogCheck, fogGrid, fogW, fogH, invTw, invTh, minX, maxX, minY, maxY, camZoom, ref entityCount);

        // 4. Single 0-alloc Y-Sort across all entity kinds
        VisibleEntityCount = entityCount;
        if (entityCount > 1)
            Array.Sort(_sortKeys, _sortRefs, 0, entityCount);

        // 5. Emit all quads in sorted back-to-front order into _shadowMesh & _mainMesh
        int mainCount = 0;
        int shadowCount = 0;
        Span<RealmQuadEmit> quadSpan = _quadScratch.AsSpan();

        for (int i = 0; i < entityCount; i++)
        {
            int packed = _sortRefs[i];
            var kind = (UnifiedYSortEntityKind)(packed >> KindShift);
            int payload = packed & 0x00FFFFFF;

            switch (kind)
            {
                case UnifiedYSortEntityKind.WorldProp:
                {
                    if (mainCount >= MaxMainCapacity) break;
                    ref readonly WorldYSortSpriteItem p = ref _propScratch[payload];
                    GrowIfNeeded(_mainMesh, ref _mainBuf, mainCount + 1, MaxMainCapacity);
                    RealmSpriteAtlas.PackCustomUv(p.AtlasPage, p.U0, p.V0, p.Du, p.Dv,
                        p.FlipX != 0, p.HitFlash != 0,
                        out float c0, out float c1, out float c2, out float c3);
                    WriteSpriteQuad(_mainBuf, mainCount++,
                        p.DrawX + p.Width * 0.5f, p.DrawY + p.Height * 0.5f,
                        p.Width, p.Height,
                        p.TintR, p.TintG, p.TintB, p.Alpha,
                        c0, c1, c2, c3);
                    break;
                }

                case UnifiedYSortEntityKind.CitizenActor:
                {
                    ref readonly VisualCitizenSlot u = ref col.Citizens[payload];
                    ref readonly ActorMotionState cm = ref citizenMotions[payload];
                    float ux = (u.PrevPosX != 0f || u.PrevPosY != 0f) ? u.PrevPosX + (u.PosX - u.PrevPosX) * alpha : u.PosX;
                    float uy = (u.PrevPosX != 0f || u.PrevPosY != 0f) ? u.PrevPosY + (u.PosY - u.PrevPosY) * alpha : u.PosY;
                    int qn = 0;
                    _painter.EmitActor(in u.Profile, in cm, ux, uy, quadSpan, ref qn);
                    FlushEmittedQuads(quadSpan, qn, ref shadowCount, ref mainCount);
                    break;
                }

                case UnifiedYSortEntityKind.UnitActor:
                {
                    float x0 = uPrevX[payload], x1 = uPosX[payload], y0 = uPrevY[payload], y1 = uPosY[payload];
                    float ux = x0 != x1 ? x0 + (x1 - x0) * alpha : x1;
                    float uy = y0 != y1 ? y0 + (y1 - y0) * alpha : y1;
                    int qn = 0;
                    _painter.EmitActor(in unitProfiles[payload], in unitMotions[payload], ux, uy, quadSpan, ref qn);
                    FlushEmittedQuads(quadSpan, qn, ref shadowCount, ref mainCount);
                    break;
                }

                case UnifiedYSortEntityKind.CompanionPet:
                {
                    bool isCitizenPet = (payload & PetCitizenBit) != 0;
                    int slot = payload & SlotIndexMask;
                    int qn = 0;
                    if (isCitizenPet)
                    {
                        ref readonly VisualCitizenSlot u = ref col.Citizens[slot];
                        ref readonly ActorMotionState cm = ref citizenMotions[slot];
                        float px = cm.PrevPetX != cm.PetX ? cm.PrevPetX + (cm.PetX - cm.PrevPetX) * alpha : cm.PetX;
                        float py = cm.PrevPetY != cm.PetY ? cm.PrevPetY + (cm.PetY - cm.PrevPetY) * alpha : cm.PetY;
                        bool mounted = u.Profile.MountKind != (byte)MountCategory.None && u.Profile.MountIndex >= 0;
                        _painter.EmitPet(in u.Profile, in cm, px, py, mounted, quadSpan, ref qn);
                    }
                    else
                    {
                        ref readonly ActorProfileData prof = ref unitProfiles[slot];
                        ref readonly ActorMotionState um = ref unitMotions[slot];
                        float px = um.PrevPetX != um.PetX ? um.PrevPetX + (um.PetX - um.PrevPetX) * alpha : um.PetX;
                        float py = um.PrevPetY != um.PetY ? um.PrevPetY + (um.PetY - um.PrevPetY) * alpha : um.PetY;
                        bool mounted = prof.MountKind != (byte)MountCategory.None && prof.MountIndex >= 0;
                        _painter.EmitPet(in prof, in um, px, py, mounted, quadSpan, ref qn);
                    }
                    FlushEmittedQuads(quadSpan, qn, ref shadowCount, ref mainCount);
                    break;
                }

                case UnifiedYSortEntityKind.WorldMonster:
                {
                    EmitWorldMonsterYSort(payload, quadSpan, ref shadowCount, ref mainCount);
                    break;
                }

                case UnifiedYSortEntityKind.WorldNpc:
                {
                    EmitWorldNpcYSort(payload, quadSpan, ref shadowCount, ref mainCount);
                    break;
                }

                case UnifiedYSortEntityKind.WorldCarcass:
                {
                    EmitWorldCarcassYSort(payload, quadSpan, ref shadowCount, ref mainCount);
                    break;
                }
            }
        }

        _lowUsageFrames++;
        FlushMultiMesh(_shadowMesh, ref _shadowBuf, shadowCount, InitialShadowCapacity, MaxShadowCapacity);
        FlushMultiMesh(_teamRingMesh, ref _teamRingBuf, ringCount, InitialTeamRingCapacity, MaxTeamRingCapacity);
        FlushMultiMesh(_mainMesh, ref _mainBuf, mainCount, InitialMainCapacity, MaxMainCapacity);

        bool anyOverlays = _labelCount > 0 || HasWorldOverlays;
        if (anyOverlays || _hadLabelsLastFrame)
            _labelNode.QueueRedraw();
        _hadLabelsLastFrame = anyOverlays;
    }
}
