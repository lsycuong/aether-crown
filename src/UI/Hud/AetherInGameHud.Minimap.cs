using System;
using Godot;
using AetherCrown.Map;
using AetherCrown.Rendering;
using AetherCrown.SimCore;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private PanelContainer _minimapShell = null!;
    private AetherMinimapControl _minimap = null!;
    private bool _minimapExpanded;
    private readonly Button[] _lensButtons = new Button[5];
    private readonly Button[] _zoomMiniBtns = new Button[4];

    private void BuildMinimapAndLenses()
    {
        // Bottom-left column: single compact Zoom + Lens icon bar flush above the 216x216 Minimap
        var dock = new VBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        dock.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        dock.AnchorTop = 1f;
        dock.AnchorBottom = 1f;
        dock.OffsetLeft = 10f;
        dock.OffsetBottom = -8f;
        dock.OffsetTop = -246f;
        dock.AddThemeConstantOverride("separation", 3);
        AddChild(dock);

        var miniStrip = new HBoxContainer();
        miniStrip.AddThemeConstantOverride("separation", 2);
        dock.AddChild(miniStrip);

        _zoomMiniBtns[0] = MakeMiniBtn("Z1", T("minimap.z1_tip"), () => _camera?.SetStrategicZoomTier(StrategicZoomTier.VillageLife));
        _zoomMiniBtns[1] = MakeMiniBtn("Z2", T("minimap.z2_tip"), () => _camera?.SetStrategicZoomTier(StrategicZoomTier.TacticalRts));
        _zoomMiniBtns[2] = MakeMiniBtn("Z3", T("minimap.z3_tip"), () => _camera?.SetStrategicZoomTier(StrategicZoomTier.EmpireAtlas));
        _zoomMiniBtns[3] = MakeMiniBtn("M", T("minimap.expand_tip"), ToggleMinimapSize);
        for (int i = 0; i < 4; i++) miniStrip.AddChild(_zoomMiniBtns[i]);

        (MapOverlayLens Lens, string Icon, string TipKey)[] lenses =
        {
            (MapOverlayLens.MilitarySupply,      "ico_corps",     "lens.0_tip"),
            (MapOverlayLens.LifeAndHealth,       "ico_society",   "lens.1_tip"),
            (MapOverlayLens.DiplomacyAndRaces,   "ico_dispatch",  "lens.2_tip"),
            (MapOverlayLens.ResourcesAndEcology, "ico_crowns",    "lens.3_tip"),
            (MapOverlayLens.SeasonAndDisaster,   "ico_era",       "lens.4_tip")
        };

        for (int i = 0; i < lenses.Length; i++)
        {
            var item = lenses[i];
            Button lb = _theme.CreateButton("", i == 0 ? "primary" : "wood", 10, item.Icon, () => SetOverlayLens(item.Lens), padX: 2);
            lb.CustomMinimumSize = new Vector2(24, 24);
            lb.TooltipText = T(item.TipKey);
            miniStrip.AddChild(lb);
            _lensButtons[i] = lb;
        }

        _minimapShell = new PanelContainer
        {
            CustomMinimumSize = new Vector2(216, 216),
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _minimapShell.AddThemeStyleboxOverride("panel", _theme.PanelMinimapFrame());
        dock.AddChild(_minimapShell);

        _minimap = new AetherMinimapControl(this)
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _minimapShell.AddChild(_minimap);
    }

    private Button MakeMiniBtn(string label, string tip, Action onClick)
    {
        Button b = _theme.CreateButton(label, "wood", 10, null, onClick, padX: 3);
        b.CustomMinimumSize = new Vector2(22, 24);
        b.TooltipText = tip;
        return b;
    }

    private void RefreshMinimapLocalization()
    {
        string[] zTips = { "minimap.z1_tip", "minimap.z2_tip", "minimap.z3_tip", "minimap.expand_tip" };
        for (int i = 0; i < 4; i++)
            if (_zoomMiniBtns[i] != null) _zoomMiniBtns[i].TooltipText = T(zTips[i]);
        for (int i = 0; i < 5; i++)
            if (_lensButtons[i] != null) _lensButtons[i].TooltipText = T($"lens.{i}_tip");
    }

    public void ToggleMinimapSize()
    {
        _minimapExpanded = !_minimapExpanded;
        float sz = _minimapExpanded ? 286f : 216f;
        _minimapShell.CustomMinimumSize = new Vector2(sz, sz);
        if (_minimapShell.GetParent() is Control dock)
            dock.OffsetTop = -(sz + 30f);
    }

    public void SetOverlayLens(MapOverlayLens lens)
    {
        Snapshot.ActiveLens = lens;
        for (int i = 0; i < _lensButtons.Length; i++)
        {
            if (_lensButtons[i] == null) continue;
            string prefix = i == (int)lens ? "btn_primary" : "btn_wood";
            _lensButtons[i].AddThemeStyleboxOverride("normal", _uiAtlas.CreateNineSliceStyle($"{prefix}_normal", 3, 4, 3, 4));
        }
        if (_atlasOverlay != null)
        {
            _atlasOverlay.Visible = Snapshot.ZoomTier == StrategicZoomTier.EmpireAtlas || lens == MapOverlayLens.DiplomacyAndRaces;
            _atlasOverlay.QueueRedraw();
        }
        _minimap?.QueueRedraw();
        ShowToast(T($"lens.{(int)lens}_tip", $"Lens: {lens}"));
    }

    private sealed partial class AetherMinimapControl : Control
    {
        private readonly AetherInGameHud _hud;
        private readonly System.Collections.Generic.List<(float X, float Y, string Kind, float Age)> _pings = new();
        private ImageTexture? _terrainTex;
        private RwTmxMap? _lastBakedMap;
        private ImageTexture? _fogTex;
        private byte[] _fogPixels = Array.Empty<byte>();
        private int _lastFogVer = -1;
        private int _lastFogAlliance = int.MinValue;
        private bool _dragging;

        public AetherMinimapControl(AetherInGameHud hud) => _hud = hud;

        public void StepPings(float dt)
        {
            for (int i = _pings.Count - 1; i >= 0; i--)
            {
                var p = _pings[i];
                float age = p.Age + dt;
                if (age >= 5f) _pings.RemoveAt(i);
                else _pings[i] = (p.X, p.Y, p.Kind, age);
            }
        }

        public void BakeTerrainPreview(RwTmxMap? map)
        {
            if (map == null) return;
            if (map.IsContinentWorld && _hud._mapRenderer?.ContinentalOverviewTexture is { } continentOvTex)
            {
                _lastBakedMap = map;
                _terrainTex = continentOvTex;
                return;
            }
            if (ReferenceEquals(_lastBakedMap, map) && _terrainTex != null && !map.HasRuntimeTerrainEdits)
                return;
            _lastBakedMap = map;
            const int size = 128;
            byte[] rgba = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
            {
                int ty = (y * map.Height) / size;
                for (int x = 0; x < size; x++)
                {
                    int tx = (x * map.Width) / size;
                    TileTerrainFlags f = map.GetTerrainFlags(tx, ty);
                    byte r = 54, g = 92, b = 48;
                    if (map.IsProcedural && map.BiomeGrid.Length > 0)
                    {
                        ref readonly BiomeSpec spec = ref BiomeCatalog.Get(map.GetBiome(tx, ty));
                        r = spec.MinimapR; g = spec.MinimapG; b = spec.MinimapB;
                    }

                    if ((f & (TileTerrainFlags.DeepWater | TileTerrainFlags.Water | TileTerrainFlags.ShallowWater)) != 0 &&
                        (f & TileTerrainFlags.WaterBridge) == 0)
                    {
                        r = 26; g = 68; b = 128;
                    }
                    else if ((f & (TileTerrainFlags.Lava | TileTerrainFlags.LavaCliff)) != 0)
                    {
                        r = 210; g = 75; b = 26;
                    }
                    else if ((f & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff)) != 0)
                    {
                        r = (byte)(r * 55 / 100); g = (byte)(g * 55 / 100); b = (byte)(b * 55 / 100);
                    }
                    else if ((f & TileTerrainFlags.ResPool) != 0)
                    {
                        r = 80; g = 225; b = 245;
                    }

                    int p = (y * size + x) * 4;
                    rgba[p] = r; rgba[p + 1] = g; rgba[p + 2] = b; rgba[p + 3] = 255;
                }
            }
            using var img = Godot.Image.CreateFromData(size, size, false, Godot.Image.Format.Rgba8, rgba);
            _terrainTex?.Dispose();
            _terrainTex = ImageTexture.CreateFromImage(img);
        }

        public override void _GuiInput(InputEvent @event)
        {
            RwTmxMap? map = _hud._world?.CurrentMap;
            RwCamera? cam = _hud._camera;
            if (map == null || cam == null) return;

            int orderMode = InGameHudLogic.GetEffectiveMouseOrders(_hud._settings?.MouseOrders ?? 1);
            MouseButton panBtn = orderMode == 2 ? MouseButton.Right : MouseButton.Left;
            MouseButton orderBtn = orderMode == 2 ? MouseButton.Left : MouseButton.Right;

            if (@event is InputEventMouseButton mb)
            {
                if (mb.ButtonIndex == panBtn)
                {
                    _dragging = mb.Pressed;
                    if (mb.Pressed) cam.Position = LocalToWorld(mb.Position, map);
                }
                else if (mb.ButtonIndex == orderBtn && mb.Pressed)
                {
                    Vector2 world = LocalToWorld(mb.Position, map);
                    _hud._world?.IssueMoveOrderSelected(world.X, world.Y);
                }
            }
            else if (@event is InputEventMouseMotion mm && _dragging)
            {
                cam.Position = LocalToWorld(mm.Position, map);
            }
        }

        private Vector2 LocalToWorld(Vector2 local, RwTmxMap map)
        {
            float nx = Math.Clamp(local.X / MathF.Max(1f, Size.X), 0f, 1f);
            float ny = Math.Clamp(local.Y / MathF.Max(1f, Size.Y), 0f, 1f);
            return new Vector2(nx * map.WorldWidth, ny * map.WorldHeight);
        }

        public override void _Draw()
        {
            long perfTs = RwFrameProfiler.BeginScope();
            try { DrawCore(); }
            finally { RwFrameProfiler.EndScope(PerfScope.Minimap, perfTs); }
        }

        private void DrawCore()
        {
            if (Size.X < 8f || Size.Y < 8f) return;
            if (_terrainTex != null)
                DrawTextureRect(_terrainTex, new Rect2(Vector2.Zero, Size), false);

            SimWorld? world = _hud._world;
            RwTmxMap? map = world?.CurrentMap;
            if (world == null || map == null) return;

            float sx = Size.X / MathF.Max(1f, map.WorldWidth);
            float sy = Size.Y / MathF.Max(1f, map.WorldHeight);
            int step = world.Store.ActiveCount > 6000 ? 4 : (world.Store.ActiveCount > 2000 ? 2 : 1);
            int myAlliance = world.Economy.GetTeam(_hud.PlayerTeamId).Alliance;
            bool fogOn = world.Fog.FogEnabled;

            if (fogOn)
            {
                if (_lastFogVer != world.Fog.Version || _lastFogAlliance != myAlliance || _fogTex == null)
                {
                    const int MaxMiniFog = 128;
                    int fw = world.Fog.Width, fh = world.Fog.Height;
                    int mw = Math.Min(fw, MaxMiniFog), mh = Math.Min(fh, MaxMiniFog);
                    if (_fogPixels.Length != mw * mh * 4) _fogPixels = new byte[mw * mh * 4];
                    for (int y = 0; y < mh; y++)
                    {
                        int fy = (y * fh) / mh;
                        int dstRow = y * mw;
                        for (int x = 0; x < mw; x++)
                        {
                            int fx = (x * fw) / mw;
                            int p = (dstRow + x) * 4;
                            _fogPixels[p] = 0; _fogPixels[p + 1] = 0; _fogPixels[p + 2] = 0;
                            _fogPixels[p + 3] = world.Fog.GetTileState(myAlliance, fx, fy) switch
                            {
                                FogOfWarSystem.StateVisible => 0,
                                FogOfWarSystem.StateExplored => 115,
                                _ => 220
                            };
                        }
                    }
                    using var fImg = Godot.Image.CreateFromData(mw, mh, false, Godot.Image.Format.Rgba8, _fogPixels);
                    if (_fogTex == null || _fogTex.GetWidth() != mw || _fogTex.GetHeight() != mh)
                    {
                        _fogTex?.Dispose();
                        _fogTex = ImageTexture.CreateFromImage(fImg);
                    }
                    else _fogTex.Update(fImg);
                    _lastFogVer = world.Fog.Version;
                    _lastFogAlliance = myAlliance;
                }
                DrawTextureRect(_fogTex, new Rect2(Vector2.Zero, Size), false);
            }

            bool diploLens = _hud.Snapshot.ActiveLens == MapOverlayLens.DiplomacyAndRaces && _hud._brain != null;
            for (int i = 0; i < world.Store.ActiveCount; i += step)
            {
                int s = world.Store.ActiveIndices[i];
                if ((world.Store.Flags[s] & UnitFlags.CarriedInTransport) != 0) continue;
                int uTeam = world.Store.TeamId[s];
                if (fogOn && world.Economy.GetTeam(uTeam).Alliance != myAlliance)
                {
                    int tx = world.Pathing.WorldToTileX(world.Store.PosX[s]);
                    int ty = world.Pathing.WorldToTileY(world.Store.PosY[s]);
                    if (world.Fog.GetTileState(myAlliance, tx, ty) != FogOfWarSystem.StateVisible) continue;
                }
                Color col;
                if (diploLens)
                {
                    col = GetDiplomaticColor(_hud._brain!, _hud._playerTeamId, uTeam);
                }
                else
                {
                    RwColorRgb c = RwTeamColors.GetColor(uTeam);
                    col = new Color(c.R / 255f, c.G / 255f, c.B / 255f, 1f);
                }
                var pt = new Vector2(world.Store.PosX[s] * sx, world.Store.PosY[s] * sy);
                float sz = (world.Store.Flags[s] & UnitFlags.Building) != 0 ? 3.2f : 2.2f;
                DrawRect(new Rect2(pt, new Vector2(sz, sz)), col);
            }

            if (diploLens)
            {
                var ss = world.Colony.Settlements;
                for (int r = 0; r < world.Colony.RouteCount; r++)
                {
                    ref readonly var rt = ref world.Colony.Routes[r];
                    if (rt.Active == 0) continue;
                    Vector2 p0 = new(ss.PosX[rt.SourceSettlementId] * sx, ss.PosY[rt.SourceSettlementId] * sy);
                    Vector2 p1 = new(ss.PosX[rt.DestSettlementId] * sx, ss.PosY[rt.DestSettlementId] * sy);
                    DrawLine(p0, p1, new Color(0.45f, 0.95f, 0.55f, 0.85f), 1.3f);
                }
                for (int sid = 0; sid < ss.SettlementCount; sid++)
                {
                    if (!ss.Active[sid]) continue;
                    Color dc = GetDiplomaticColor(_hud._brain!, _hud._playerTeamId, ss.OwnerTeam[sid]);
                    DrawArc(new Vector2(ss.PosX[sid] * sx, ss.PosY[sid] * sy), 5.5f, 0f, Mathf.Tau, 14, dc, 1.5f);
                }
            }

            if (_hud.Snapshot.ObjectiveStep > 0 && _hud.Snapshot.ObjectiveTargetX > 0f)
            {
                Vector2 op = new(_hud.Snapshot.ObjectiveTargetX * sx, _hud.Snapshot.ObjectiveTargetY * sy);
                float p = 0.5f + 0.5f * MathF.Sin((float)Time.GetTicksMsec() * 0.008f);
                DrawArc(op, 5f + p * 3f, 0f, Mathf.Tau, 16, new Color(1.0f, 0.88f, 0.25f, 0.95f), 1.8f);
            }
            for (int hi = 0; hi < world.Ecology.HiveCount; hi++)
            {
                ref readonly var hv = ref world.Ecology.Hives[hi];
                if (hv.Active == 0) continue;
                Vector2 hp = new(hv.PosX * sx, hv.PosY * sy);
                DrawRect(new Rect2(hp - new Vector2(2.2f, 2.2f), new Vector2(4.4f, 4.4f)), new Color(0.95f, 0.22f, 0.26f, 0.90f));
            }

            if (map.WorldZones.Count > 0)
            {
                for (int zi = 0; zi < map.WorldZones.Count; zi++)
                {
                    WorldZoneMetadata z = map.WorldZones[zi];
                    Vector2 zp = new((z.CenterTileX + 0.5f) * map.TileWidth * sx, (z.CenterTileY + 0.5f) * map.TileHeight * sy);
                    Color zCol = z.IsVillageSafeZone
                        ? new Color(0.32f, 0.92f, 0.62f, 0.55f)
                        : new Color(0.88f, 0.72f, 0.34f, 0.35f);
                    DrawArc(zp, Math.Max(3.5f, z.RadiusTiles * map.TileWidth * sx * 0.45f), 0f, Mathf.Tau, 12, zCol, 1.0f);
                }
            }

            var ssAll = world.Colony.Settlements;
            for (int sid = 0; sid < ssAll.SettlementCount; sid++)
            {
                if (!ssAll.Active[sid]) continue;
                int stx = ssAll.TileX[sid];
                int sty = ssAll.TileY[sid];
                if (fogOn && ssAll.OwnerTeam[sid] != _hud._playerTeamId &&
                    world.Fog.GetTileState(myAlliance, stx, sty) == FogOfWarSystem.StateUnexplored)
                    continue;
                RwColorRgb sc = RwTeamColors.GetColor(ssAll.OwnerTeam[sid]);
                Vector2 sp = new(ssAll.PosX[sid] * sx, ssAll.PosY[sid] * sy);
                DrawRect(new Rect2(sp - new Vector2(2.5f, 2.5f), new Vector2(5f, 5f)), new Color(sc.R / 255f, sc.G / 255f, sc.B / 255f, 1f));
                DrawRect(new Rect2(sp - new Vector2(3f, 3f), new Vector2(6f, 6f)), Colors.White, filled: false, width: 1.0f);
            }

            for (int ci = 0; ci < world.Colony.VisualCitizenCount; ci++)
            {
                ref readonly var cz = ref world.Colony.Citizens[ci];
                if (cz.Alive == 0) continue;
                if (fogOn && cz.TeamId != _hud._playerTeamId &&
                    world.Fog.GetTileState(myAlliance, world.Pathing.WorldToTileX(cz.PosX), world.Pathing.WorldToTileY(cz.PosY)) != FogOfWarSystem.StateVisible)
                    continue;
                RwColorRgb cc = RwTeamColors.GetColor(cz.TeamId);
                DrawRect(new Rect2(cz.PosX * sx - 1f, cz.PosY * sy - 1f, 2f, 2f), new Color(cc.R / 255f, cc.G / 255f, cc.B / 255f, 0.95f));
            }

            var wms = world.WorldEcology.Monsters;
            for (int mi = 0; mi < wms.ActiveCount; mi++)
            {
                int ms = wms.ActiveSlots[mi];
                if (wms.IsBoss[ms] == 0 || !wms.IsAliveSlot(ms)) continue;
                if (fogOn && world.Fog.GetTileState(myAlliance, world.Pathing.WorldToTileX(wms.PosX[ms]), world.Pathing.WorldToTileY(wms.PosY[ms])) == FogOfWarSystem.StateUnexplored)
                    continue;
                Vector2 bp = new(wms.PosX[ms] * sx, wms.PosY[ms] * sy);
                DrawRect(new Rect2(bp - new Vector2(3f, 3f), new Vector2(6f, 6f)), new Color(0.88f, 0.14f, 0.16f, 0.96f));
                DrawRect(new Rect2(bp - new Vector2(3.5f, 3.5f), new Vector2(7f, 7f)), new Color(1.0f, 0.84f, 0.22f, 0.96f), filled: false, width: 1.2f);
            }

            if (_hud._camera != null)
            {
                Rect2 vr = _hud._camera.GetVisibleWorldRect();
                var miniRect = new Rect2(
                    Math.Clamp(vr.Position.X * sx, 0f, Size.X),
                    Math.Clamp(vr.Position.Y * sy, 0f, Size.Y),
                    Math.Clamp(vr.Size.X * sx, 4f, Size.X),
                    Math.Clamp(vr.Size.Y * sy, 4f, Size.Y));
                DrawRect(miniRect, new Color(0.96f, 0.86f, 0.48f, 0.95f), filled: false, width: 1.4f);
            }
        }
    }
}
