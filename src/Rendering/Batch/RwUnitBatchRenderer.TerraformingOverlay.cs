using System;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Terraforming;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private Texture2D? _terBuildingsTex;
    private Texture2D? _cataclysmVfxTex;
    private TerraformingOverlayNode? _terraOverlay;

    private static bool HasActiveTerraCataclysm(SimWorld world)
    {
        for (int i = 0; i < TerraformingSystem.MaxCataclysms; i++)
            if (world.Terraforming.Cataclysms[i].Active != 0) return true;
        return false;
    }

    public void LoadSession13Textures(RwAssetVfs vfs)
    {
        _terBuildingsTex = LoadOverlayTex(vfs, "assets/terraforming/ter_buildings_atlas.png");
        _cataclysmVfxTex = LoadOverlayTex(vfs, "assets/terraforming/cataclysm_tiles_vfx_atlas.png");
    }

    /// <summary>
    /// Renders all 12 Terraforming structures, 6 Dynamic Cataclysms, Flood Wavefronts,
    /// Cracked Ice warnings, and drives pooled Godot Skeleton2D + Keyframe Curve parts
    /// for flagship animated TER_09 Dams and TER_12 Geo-Engine Spires (0-alloc per frame).
    /// </summary>
    private sealed partial class TerraformingOverlayNode : Node2D
    {
        private const int MaxSkeletonSlots = 8;
        private readonly RwUnitBatchRenderer _owner;

        private struct TerraSkeletonSlot
        {
            public bool InUse;
            public Node2D Root;
            public Skeleton2D Skeleton;
            public Bone2D BaseBone;
            public Bone2D DynamicBone;
            public Polygon2D DynamicPoly;
        }

        private readonly TerraSkeletonSlot[] _skelPool = new TerraSkeletonSlot[MaxSkeletonSlots];
        private bool _skelInitialized;
        private float _animTimeSec;

        public TerraformingOverlayNode(RwUnitBatchRenderer owner)
        {
            _owner = owner;
            TextureFilter = TextureFilterEnum.Nearest;
        }

        public void SyncAnimatedSkeletons(SimWorld world, float dt)
        {
            _animTimeSec += MathF.Max(0.001f, dt);
            if (_owner._terBuildingsTex == null || _owner.ViewArenaId != 0)
            {
                HideAllSkeletons();
                return;
            }
            EnsureSkeletonPool();
            for (int i = 0; i < MaxSkeletonSlots; i++)
                _skelPool[i].InUse = false;

            var tSys = world.Terraforming;
            int used = 0;
            for (int i = 0; i < tSys.StructureCount && used < MaxSkeletonSlots; i++)
            {
                ref readonly var st = ref tSys.Structures[i];
                if (st.Active == 0 || st.Ruined != 0) continue;
                if (st.Kind != TerraformKind.TER_09_HydroAetherDam && st.Kind != TerraformKind.TER_12_GeoEngineSpire)
                    continue;

                ref var slot = ref _skelPool[used++];
                slot.InUse = true;
                slot.Root.Visible = true;
                slot.Root.Position = new Vector2(st.WorldX, st.WorldY);

                // Drive Skeleton2D Bone2D transform via DragonBones Cubic Bezier keyframe curves
                float cyc = (_animTimeSec * 0.85f + i * 0.23f) % 1f;
                float bez = DragonBonesCurveBank.EvaluateCubicBezier(cyc < 0.5f ? cyc * 2f : (1f - cyc) * 2f, 0.42f, 0f, 0.58f, 1f);
                if (st.Kind == TerraformKind.TER_09_HydroAetherDam)
                {
                    // Atlas cell (col=2, row=2) = Dam waterwheel & sluice part
                    SetPolygonCell(slot.DynamicPoly, 2, 2, 4, 4, 62f);
                    float speed = st.FuseTicksLeft > 0 ? 5.5f : 1.8f;
                    slot.DynamicBone.Rotation = _animTimeSec * speed;
                    slot.DynamicBone.Position = new Vector2(0f, -6f + bez * 3f);
                }
                else
                {
                    // Atlas cell (col=2, row=3) = Geo-Spire floating concentric rune ring
                    SetPolygonCell(slot.DynamicPoly, 2, 3, 4, 4, 68f);
                    slot.DynamicBone.Rotation = MathF.Sin(_animTimeSec * 2.1f) * 0.35f;
                    slot.DynamicBone.Position = new Vector2(0f, -20f - bez * 10f);
                    slot.DynamicBone.Scale = new Vector2(0.95f + bez * 0.14f, 0.95f + bez * 0.14f);
                }
            }

            for (int i = used; i < MaxSkeletonSlots; i++)
                _skelPool[i].Root.Visible = false;
        }

        private void HideAllSkeletons()
        {
            if (!_skelInitialized) return;
            for (int i = 0; i < MaxSkeletonSlots; i++)
            {
                _skelPool[i].InUse = false;
                _skelPool[i].Root.Visible = false;
            }
        }

        private void EnsureSkeletonPool()
        {
            if (_skelInitialized || _owner._terBuildingsTex == null) return;
            _skelInitialized = true;
            for (int i = 0; i < MaxSkeletonSlots; i++)
            {
                var root = new Node2D { Name = $"TerraSkel{i}", Visible = false, ZIndex = 2, TextureFilter = TextureFilterEnum.Nearest };
                var skel = new Skeleton2D { Name = "Skeleton2D" };
                var baseBone = new Bone2D { Name = "Base", Rest = Transform2D.Identity };
                var dynBone = new Bone2D { Name = "Dynamic", Rest = Transform2D.Identity };
                baseBone.SetAutocalculateLengthAndAngle(false);
                baseBone.SetLength(8f);
                dynBone.SetAutocalculateLengthAndAngle(false);
                dynBone.SetLength(8f);
                baseBone.AddChild(dynBone);
                skel.AddChild(baseBone);
                root.AddChild(skel);

                var poly = new Polygon2D
                {
                    Name = "DynPart",
                    Texture = _owner._terBuildingsTex,
                    TextureFilter = TextureFilterEnum.Nearest,
                    Skeleton = new NodePath("../Skeleton2D"),
                    Polygon = new[] { new Vector2(-32, -32), new Vector2(32, -32), new Vector2(32, 32), new Vector2(-32, 32) }
                };
                poly.AddBone(new NodePath("Base/Dynamic"), new[] { 1f, 1f, 1f, 1f });
                root.AddChild(poly);
                AddChild(root);

                _skelPool[i] = new TerraSkeletonSlot
                {
                    Root = root,
                    Skeleton = skel,
                    BaseBone = baseBone,
                    DynamicBone = dynBone,
                    DynamicPoly = poly
                };
            }
        }

        private void SetPolygonCell(Polygon2D poly, int col, int row, int cols, int rows, float sizePx)
        {
            if (_owner._terBuildingsTex == null) return;
            float tw = _owner._terBuildingsTex.GetWidth();
            float th = _owner._terBuildingsTex.GetHeight();
            float cw = tw / cols, ch = th / rows;
            float u0 = col * cw, v0 = row * ch;
            float half = sizePx * 0.5f;
            poly.Polygon = new[] { new Vector2(-half, -half), new Vector2(half, -half), new Vector2(half, half), new Vector2(-half, half) };
            poly.UV = new[] { new Vector2(u0, v0), new Vector2(u0 + cw, v0), new Vector2(u0 + cw, v0 + ch), new Vector2(u0, v0 + ch) };
        }

        public override void _Draw()
        {
            if (_owner._world == null || _owner.ViewArenaId != 0) return;
            DrawTerraformingAndCataclysms(_owner._world);
        }

        private void DrawTerraformingAndCataclysms(SimWorld world)
        {
            Vector2 camPos = _owner._camera?.Position ?? Vector2.Zero;
            float zoom = MathF.Max(0.15f, _owner._camera?.Zoom.X ?? 1f);
            Vector2 vpSize = _owner._camera?.GetViewportRect().Size ?? new Vector2(1280f, 720f);
            float halfW = (vpSize.X / zoom) * 0.58f + 160f;
            float halfH = (vpSize.Y / zoom) * 0.58f + 160f;
            float minWx = camPos.X - halfW, maxWx = camPos.X + halfW;
            float minWy = camPos.Y - halfH, maxWy = camPos.Y + halfH;

            var tSys = world.Terraforming;
            RwTmxMap? map = world.CurrentMap;

            // 1. Draw visible CrackedIce / FissureHazard / Flooded overlays on terrain
            bool canHaveTerraTiles = HasActiveTerraCataclysm(world) || tSys.StructureCount > 0 ||
                                     world.Ecology.Season.CurrentSeason == SimCore.Colony.SeasonKind.Winter ||
                                     world.Combat.ScorchMarks.Count > 0;
            if (canHaveTerraTiles && map != null && _owner._cataclysmVfxTex != null && zoom >= 0.45f)
            {
                int x0 = Math.Clamp((int)(minWx / map.TileWidth), 0, map.Width - 1);
                int x1 = Math.Clamp((int)(maxWx / map.TileWidth), 0, map.Width - 1);
                int y0 = Math.Clamp((int)(minWy / map.TileHeight), 0, map.Height - 1);
                int y1 = Math.Clamp((int)(maxWy / map.TileHeight), 0, map.Height - 1);
                int step = zoom < 0.7f ? 2 : 1;

                for (int ty = y0; ty <= y1; ty += step)
                {
                    int row = ty * map.Width;
                    for (int tx = x0; tx <= x1; tx += step)
                    {
                        TileSurfaceState surf = TileDynamicFlagsHelper.GetSurfaceState(map.TerrainDynamicGrid[row + tx]);
                        if (surf == TileSurfaceState.Dry) continue;
                        if (surf is not (TileSurfaceState.CrackedIce or TileSurfaceState.FissureHazard or TileSurfaceState.Crater)) continue;

                        float wx = (tx + 0.5f) * map.TileWidth;
                        float wy = (ty + 0.5f) * map.TileHeight;
                        Rect2 src = surf switch
                        {
                            TileSurfaceState.CrackedIce => new Rect2(128f, 0f, 64f, 64f),
                            TileSurfaceState.FissureHazard => new Rect2(192f, 0f, 64f, 64f),
                            _ => new Rect2(128f, 64f, 64f, 64f) // Crater
                        };
                        DrawTextureRectRegion(_owner._cataclysmVfxTex, new Rect2(wx - 14f, wy - 14f, 28f, 28f), src);
                    }
                }
            }

            // 2. Draw 12 Terraforming Structures from ter_buildings_atlas.png (4x4 @ 96x96)
            for (int i = 0; i < tSys.StructureCount; i++)
            {
                ref readonly var st = ref tSys.Structures[i];
                if (st.Active == 0) continue;
                if (st.WorldX < minWx || st.WorldX > maxWx || st.WorldY < minWy || st.WorldY > maxWy) continue;

                (int col, int row) = ResolveStructureCell(in st);
                if (_owner._terBuildingsTex != null)
                {
                    float sz = st.Kind is TerraformKind.TER_09_HydroAetherDam or TerraformKind.TER_12_GeoEngineSpire ? 88f : 64f;
                    // Keyframe Curve subtle thermal pulse / sway
                    float pulse = DragonBonesCurveBank.SampleCycle(RigGroupKind.Building, RigAnimState.IdleBreathe, RigPartRole.BuildingBase, DragonBonesCurveBank.DbTrackProp.ScaleY, _animTimeSec, i * 0.17f);
                    float hSz = sz * (1f + pulse * 0.04f);
                    DrawTextureRectRegion(_owner._terBuildingsTex,
                        new Rect2(st.WorldX - sz * 0.5f, st.WorldY - hSz * 0.5f, sz, hSz),
                        new Rect2(col * 96f, row * 96f, 96f, 96f));
                }

                // Visual indicators for Dam sluice warning / Smokescreen / Brazier warmth radius
                if (st.Kind == TerraformKind.TER_09_HydroAetherDam && st.FuseTicksLeft > 0)
                    DrawArc(new Vector2(st.WorldX, st.WorldY), 64f, 0f, Mathf.Tau, 28, new Color(1.0f, 0.25f, 0.2f, 0.9f), 3f);
                else if (st.Kind == TerraformKind.TER_11_SmokescreenVent && st.ActiveTicksLeft > 0)
                    DrawCircle(new Vector2(st.WorldX, st.WorldY), 240f, new Color(0.75f, 0.78f, 0.82f, 0.22f));
                if (_owner.SelectedTerraStructIdx == i)
                    DrawArc(new Vector2(st.WorldX, st.WorldY), 46f, 0f, Mathf.Tau, 32, new Color(1.0f, 0.90f, 0.25f, 0.96f), 2.8f);
            }

            // 3. Draw active Flood Wavefronts (roaring wave sprite from cataclysm_tiles_vfx_atlas)
            float tilePx = world.CurrentMap?.TileWidth ?? OpenWorldGenerator.TilePx;
            for (int i = 0; i < TerraformingSystem.MaxWavefronts; i++)
            {
                ref readonly var wf = ref tSys.Wavefronts[i];
                if (wf.Active == 0) continue;
                float wx = (wf.TileX + 0.5f) * tilePx;
                float wy = (wf.TileY + 0.5f) * tilePx;
                if (wx < minWx || wx > maxWx || wy < minWy || wy > maxWy) continue;
                if (_owner._cataclysmVfxTex != null)
                {
                    DrawTextureRectRegion(_owner._cataclysmVfxTex, new Rect2(wx - 48f, wy - 48f, 96f, 96f), new Rect2(64f, 128f, 64f, 64f));
                }
                DrawArc(new Vector2(wx, wy), 72f, 0f, Mathf.Tau, 24, new Color(0.32f, 0.82f, 1.0f, 0.85f), 3f);
            }

            // 4. Draw 6 Dynamic Cataclysms (Telegraph circles + Active disaster bursts)
            for (int i = 0; i < TerraformingSystem.MaxCataclysms; i++)
            {
                ref readonly var cat = ref tSys.Cataclysms[i];
                if (cat.Active == 0) continue;
                float wx = (cat.TileX + 0.5f) * tilePx;
                float wy = (cat.TileY + 0.5f) * tilePx;
                float rPx = cat.RadiusTiles * tilePx;
                if (wx < minWx - rPx || wx > maxWx + rPx || wy < minWy - rPx || wy > maxWy + rPx) continue;

                Color ringCol = cat.Phase == CataclysmPhase.Warning
                    ? new Color(1.0f, 0.72f, 0.18f, 0.85f)
                    : new Color(1.0f, 0.22f, 0.20f, 0.90f);
                DrawArc(new Vector2(wx, wy), rPx, 0f, Mathf.Tau, 40, ringCol, 2.5f);

                if (cat.Phase == CataclysmPhase.Active && _owner._cataclysmVfxTex != null)
                {
                    (int cCol, int cRow) = cat.Kind switch
                    {
                        CataclysmKind.CAT_01_TectonicFissure => (2, 2),
                        CataclysmKind.CAT_02_ElderDragonAshfall => (3, 1),
                        CataclysmKind.CAT_03_VoidAcidSquall => (0, 3),
                        CataclysmKind.CAT_04_GlacialMeltSurge => (1, 2),
                        CataclysmKind.CAT_05_GeomagneticSurge => (3, 2),
                        _ => (2, 3)
                    };
                    DrawTextureRectRegion(_owner._cataclysmVfxTex, new Rect2(wx - 48f, wy - 48f, 96f, 96f), new Rect2(cCol * 64f, cRow * 64f, 64f, 64f));
                }
            }

            // 5. Draw Cataclysm Reward Crystal Veins (atlas col=3, row=3)
            for (int i = 0; i < tSys.RewardCount; i++)
            {
                ref readonly var rw = ref tSys.Rewards[i];
                if (rw.Active == 0) continue;
                if (rw.WorldX < minWx || rw.WorldX > maxWx || rw.WorldY < minWy || rw.WorldY > maxWy) continue;
                if (_owner._terBuildingsTex != null)
                    DrawTextureRectRegion(_owner._terBuildingsTex, new Rect2(rw.WorldX - 28f, rw.WorldY - 28f, 56f, 56f), new Rect2(288f, 288f, 96f, 96f));
            }
        }

        private static (int Col, int Row) ResolveStructureCell(in TerraformStructure st) => st.Kind switch
        {
            TerraformKind.TER_01_CausewayMat => (0, 0),
            TerraformKind.TER_02_ThermalBrazier => (1, 0),
            TerraformKind.TER_03_PontoonBridge => (2, 0),
            TerraformKind.TER_04_FloodLevee => (3, 0),
            TerraformKind.TER_05_StoneArchBridge => st.Ruined != 0 ? (1, 1) : (0, 1),
            TerraformKind.TER_06_StormbreakShelter => (2, 1),
            TerraformKind.TER_07_IcebreakerPylon => (3, 1),
            TerraformKind.TER_08_HeatedGlasshouse => (0, 2),
            TerraformKind.TER_09_HydroAetherDam => (1, 2),
            TerraformKind.TER_10_DwarfTunnel => (3, 2),
            TerraformKind.TER_11_SmokescreenVent => (0, 3),
            TerraformKind.TER_12_GeoEngineSpire => (1, 3),
            _ => (0, 0)
        };
    }
}
