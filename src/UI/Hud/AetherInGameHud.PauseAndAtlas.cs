using System;
using Godot;
using AetherCrown.Map;
using AetherCrown.Rendering;
using AetherCrown.SimCore;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private Control _pauseOverlay = null!;
    private Label _pauseTitleLbl = null!;
    private readonly Button[] _pauseBtns = new Button[7];
    private PanelContainer _toastPanel = null!;
    private Label _toastLbl = null!;
    private PanelContainer _perfPanel = null!;
    private Label _perfLbl = null!;
    private EmpireAtlasOverlay _atlasOverlay = null!;

    private void BuildAtlasOverlay()
    {
        _atlasOverlay = new EmpireAtlasOverlay(this)
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _atlasOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_atlasOverlay);
    }

    private void BuildPauseAndPerfOverlays()
    {
        // Toast notification pill (non-blocking bottom-above-selection)
        var toastAnchor = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        toastAnchor.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        toastAnchor.OffsetTop = 142f;
        toastAnchor.OffsetBottom = 178f;
        AddChild(toastAnchor);

        _toastPanel = new PanelContainer
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _toastPanel.AddThemeStyleboxOverride("panel", _theme.PanelTooltip(14, 5));
        toastAnchor.AddChild(_toastPanel);

        _toastLbl = _theme.CreateLabel("", 13, AetherTheme.TextGold, bold: true);
        _toastPanel.AddChild(_toastLbl);

        // F3 Perf Overlay (top-right below Dispatch Feed or top-left below Corps)
        _perfPanel = new PanelContainer
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _perfPanel.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        _perfPanel.Position = new Vector2(80, 98);
        _perfPanel.AddThemeStyleboxOverride("panel", _theme.PanelTooltip(10, 6));
        AddChild(_perfPanel);

        _perfLbl = _theme.CreateLabel("", 11, AetherTheme.TextCyan);
        _perfPanel.AddChild(_perfLbl);

        // Pause Menu Overlay
        _pauseOverlay = new Control
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _pauseOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_pauseOverlay);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _pauseOverlay.AddChild(center);

        var card = new PanelContainer
        {
            CustomMinimumSize = new Vector2(360, 0),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        card.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(22, 20, 0.97f));
        center.AddChild(card);

        var vb = new VBoxContainer();
        vb.AddThemeConstantOverride("separation", 8);
        card.AddChild(vb);

        _pauseTitleLbl = _theme.CreateLabel(T("pause.title", "COMMAND PAUSED"), 20, AetherTheme.TextGold, bold: true, title: true);
        _pauseTitleLbl.HorizontalAlignment = HorizontalAlignment.Center;
        vb.AddChild(_pauseTitleLbl);

        _pauseBtns[0] = MakePauseBtn(T("pause.resume"), "primary", TogglePauseMenu);
        _pauseBtns[1] = MakePauseBtn(T("pause.quicksave"), "wood", () => { TogglePauseMenu(); QuickSaveRequested?.Invoke(); });
        _pauseBtns[2] = MakePauseBtn(T("pause.quickload"), "wood", () => { TogglePauseMenu(); QuickLoadRequested?.Invoke(); });
        _pauseBtns[3] = MakePauseBtn(T("pause.load"), "wood", () => OpenLoadSaveRequested?.Invoke());
        _pauseBtns[4] = MakePauseBtn(T("pause.settings"), "wood", () => OpenSettingsRequested?.Invoke());
        _pauseBtns[5] = MakePauseBtn(T("pause.log"), "wood", () => OpenDebugLogRequested?.Invoke());
        _pauseBtns[6] = MakePauseBtn(T("pause.exit"), "danger", () =>
        {
            _pauseOverlay.Visible = false;
            ExitMatchToMenuRequested?.Invoke();
        });
        for (int i = 0; i < 7; i++) vb.AddChild(_pauseBtns[i]);
    }

    private void RefreshPauseMenuLocalization()
    {
        if (_pauseTitleLbl != null) _pauseTitleLbl.Text = T("pause.title", "COMMAND PAUSED");
        string[] keys = { "pause.resume", "pause.quicksave", "pause.quickload", "pause.load", "pause.settings", "pause.log", "pause.exit" };
        for (int i = 0; i < 7; i++)
            if (_pauseBtns[i] != null) _pauseBtns[i].Text = T(keys[i]);
    }

    private Button MakePauseBtn(string text, string family, Action onClick)
    {
        Button b = _theme.CreateButton(text, family, 14, null, onClick);
        b.CustomMinimumSize = new Vector2(0, 44);
        return b;
    }

    private void UpdatePerfOverlay(float dt)
    {
        if (_perfPanel == null) return;
        _perfPanel.Visible = RwFrameProfiler.Enabled;
        if (!RwFrameProfiler.Enabled) return;
        _perfAccum += dt;
        if (_perfAccum < 0.25f) return;
        _perfAccum = 0f;
        _perfLbl.Text = $"FPS {Engine.GetFramesPerSecond():0}  |  Units {_world?.Store.ActiveCount ?? 0}  |  Zoom {_camera?.Zoom.X ?? 1f:F2} ({Snapshot.ZoomTier})";
    }

    /// <summary>
    /// Tier 3 Empire Atlas Overlay (< 0.65x zoom): draws Geopolitical Sector Grid,
    /// Active Overlay Lens tint, and High-Contrast Citadel / Corps Atlas Pins.
    /// </summary>
    private sealed partial class EmpireAtlasOverlay : Control
    {
        private readonly AetherInGameHud _hud;
        public EmpireAtlasOverlay(AetherInGameHud hud) => _hud = hud;

        public override void _Draw()
        {
            if (_hud._camera == null || _hud._world?.CurrentMap == null) return;
            RwTmxMap map = _hud._world.CurrentMap;
            RwCamera cam = _hud._camera;
            Vector2 vp = GetViewportRect().Size;
            if (vp.X <= 1f || vp.Y <= 1f) return;

            bool isTier3 = _hud.Snapshot.ZoomTier == StrategicZoomTier.EmpireAtlas;
            bool isDiplo = _hud.Snapshot.ActiveLens == MapOverlayLens.DiplomacyAndRaces;

            Color lensTint = _hud.Snapshot.ActiveLens switch
            {
                MapOverlayLens.LifeAndHealth => new Color(0.16f, 0.50f, 0.28f, isTier3 ? 0.20f : 0.08f),
                MapOverlayLens.DiplomacyAndRaces => new Color(0.28f, 0.14f, 0.36f, isTier3 ? 0.24f : 0.09f),
                MapOverlayLens.ResourcesAndEcology => new Color(0.55f, 0.45f, 0.15f, isTier3 ? 0.20f : 0.08f),
                MapOverlayLens.SeasonAndDisaster => new Color(0.14f, 0.36f, 0.62f, isTier3 ? 0.22f : 0.08f),
                _ => new Color(0.10f, 0.18f, 0.28f, isTier3 ? 0.18f : 0.06f)
            };
            DrawRect(new Rect2(Vector2.Zero, vp), lensTint);

            // Sector boundary lines mapped from world coordinates
            float z = MathF.Max(0.02f, cam.Zoom.X);
            Vector2 WorldToScreen(float wx, float wy) => (new Vector2(wx, wy) - cam.Position) * z + vp * 0.5f;

            if (isTier3)
            {
                float stepWorld = map.IsProcedural ? (map.SectorSize * map.TileWidth * 4f) : 800f;
                Color gridCol = new(0.96f, 0.80f, 0.36f, 0.28f);
                for (float wx = stepWorld; wx < map.WorldWidth; wx += stepWorld)
                    DrawLine(WorldToScreen(wx, 0f), WorldToScreen(wx, map.WorldHeight), gridCol, 1.2f);
                for (float wy = stepWorld; wy < map.WorldHeight; wy += stepWorld)
                    DrawLine(WorldToScreen(0f, wy), WorldToScreen(map.WorldWidth, wy), gridCol, 1.2f);
            }

            if (isDiplo && _hud._brain != null)
            {
                DrawDiplomacyLensOverlay(WorldToScreen, z, vp);
                return;
            }

            if (_hud.Snapshot.ActiveLens == MapOverlayLens.SeasonAndDisaster)
            {
                DrawSeasonDisasterLensOverlay(WorldToScreen, z, vp, map);
                return;
            }

            if (_hud.Snapshot.ActiveLens == MapOverlayLens.ResourcesAndEcology)
                DrawMarketAndBountyLensOverlay(WorldToScreen, z, vp, map);

            if (isTier3 && _hud._brain != null && _hud.Snapshot.ActiveLens == MapOverlayLens.MilitarySupply)
                DrawMilitarySupplyLensOverlay(WorldToScreen, z, vp);

            if (isTier3 && map.IsProcedural && map.Regions.Count > 0)
            {
                Font font = ThemeDB.FallbackFont;
                for (int i = 0; i < map.Regions.Count; i++)
                {
                    ProceduralRegionInfo reg = map.Regions[i];
                    Vector2 scr = WorldToScreen(reg.CenterTileX * map.TileWidth, reg.CenterTileY * map.TileHeight);
                    if (scr.X < -80 || scr.Y < -40 || scr.X > vp.X + 80 || scr.Y > vp.Y + 40) continue;
                    ref readonly BiomeSpec spec = ref BiomeCatalog.Get(reg.Biome);
                    var bCol = new Color(spec.MinimapR / 255f, spec.MinimapG / 255f, spec.MinimapB / 255f, 0.9f);
                    DrawCircle(scr, 7f, bCol);
                    DrawArc(scr, 8f, 0f, Mathf.Tau, 16, new Color(0.96f, 0.84f, 0.40f, 0.9f), 1.5f);
                    if (font != null)
                        DrawString(font, scr + new Vector2(11f, 4f), $"{spec.Key} [T{reg.RingTier}]", HorizontalAlignment.Left, -1, 11, Colors.White);
                }
            }
            else if (_hud._uiAtlas.GetIcon("ico_era") is { } crownPin)
            {
                int pins = Math.Min(6, Math.Max(1, map.UnitSpawns.Count));
                for (int i = 0; i < pins; i++)
                {
                    Vector2 sp = map.UnitSpawns.Count > 0
                        ? new Vector2((map.UnitSpawns[i].TileX + 0.5f) * map.TileWidth, (map.UnitSpawns[i].TileY + 0.5f) * map.TileHeight)
                        : new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f);
                    Vector2 scr = WorldToScreen(sp.X, sp.Y);
                    if (scr.X < -32 || scr.Y < -32 || scr.X > vp.X + 32 || scr.Y > vp.Y + 32) continue;
                    DrawTextureRect(crownPin, new Rect2(scr - new Vector2(14, 14), new Vector2(28, 28)), false);
                }
            }
        }

        private void DrawMilitarySupplyLensOverlay(Func<float, float, Vector2> worldToScreen, float zoom, Vector2 vp)
        {
            SimWorld world = _hud._world!;
            AI.AetherKingdomBrain brain = _hud._brain!;
            var ss = world.Colony.Settlements;
            Font? font = ThemeDB.FallbackFont;
            for (int t = 0; t < AI.WWIntel.MaxTeams; t++)
            {
                var snap = brain.Intel.Teams[t];
                if (!snap.Alive) continue;
                Vector2 scr = worldToScreen(snap.CenterX, snap.CenterY);
                if (scr.X < -100 || scr.Y < -40 || scr.X > vp.X + 100 || scr.Y > vp.Y + 40) continue;
                RwColorRgb rc = RwTeamColors.GetColor(t);
                Color tc = new(rc.R / 255f, rc.G / 255f, rc.B / 255f, 0.95f);
                float rad = Math.Clamp(260f * zoom, 16f, 120f);
                DrawArc(scr, rad, 0f, Mathf.Tau, 24, tc, 2.0f);
                if (font != null)
                {
                    Vector2 lScr = new(Math.Clamp(scr.X, 180f, vp.X - 360f), Math.Clamp(scr.Y, 96f, vp.Y - 170f));
                    string lbl = $"T{t} · Combat:{snap.TotalCombatUnits} · Bld:{snap.TotalBuildings} · LOD:{brain.States[t].LodTier}";
                    DrawRect(new Rect2(lScr + new Vector2(-6f, -26f), new Vector2(lbl.Length * 6.2f + 10f, 18f)), new Color(0.06f, 0.08f, 0.12f, 0.78f));
                    DrawString(font, lScr + new Vector2(0f, -12f), lbl, HorizontalAlignment.Left, -1, 11, tc);
                }
            }
            for (int sid = 0; sid < ss.SettlementCount; sid++)
            {
                if (!ss.Active[sid]) continue;
                Vector2 sc = worldToScreen(ss.PosX[sid], ss.PosY[sid]);
                DrawCircle(sc, 6f, new Color(0.96f, 0.85f, 0.36f, 0.9f));
            }
        }

        private void DrawMarketAndBountyLensOverlay(Func<float, float, Vector2> worldToScreen, float zoom, Vector2 vp, RwTmxMap map)
        {
            SimWorld world = _hud._world!;
            Font? font = ThemeDB.FallbackFont;
            if (font == null || map.Regions.Count == 0) return;

            int regCount = Math.Min(SimCore.Trade.TradeAndMarketSystem.MaxRegions, map.Regions.Count);
            for (int r = 0; r < regCount; r++)
            {
                var reg = map.Regions[r];
                Vector2 scr = worldToScreen(reg.CenterTileX * map.TileWidth, reg.CenterTileY * map.TileHeight);
                if (scr.X < 40 || scr.Y < 40 || scr.X > vp.X - 40 || scr.Y > vp.Y - 40) continue;

                ref readonly var rat = ref world.Trade.GetSlot(r, SimCore.Trade.CommodityKind.Rations);
                ref readonly var exo = ref world.Trade.GetSlot(r, SimCore.Trade.CommodityKind.Exotic);
                sbyte dRat = rat.PriceDeltaPct;
                sbyte dExo = exo.PriceDeltaPct;
                string arrowR = dRat > 8 ? $"Rat+{dRat}%^" : (dRat < -8 ? $"Rat{dRat}%v" : $"Rat={rat.CurrentPrice:F0}");
                string arrowE = dExo > 8 ? $"Exo+{dExo}%^" : (dExo < -8 ? $"Exo{dExo}%v" : $"Exo={exo.CurrentPrice:F0}");
                Color col = dRat > 12 || dExo > 12
                    ? new Color(1.0f, 0.38f, 0.25f, 0.95f)
                    : (dRat < -8 || dExo < -8 ? new Color(0.32f, 0.95f, 0.45f, 0.95f) : new Color(0.96f, 0.86f, 0.36f, 0.92f));
                DrawRect(new Rect2(scr + new Vector2(-42f, -30f), new Vector2(96f, 18f)), new Color(0.06f, 0.08f, 0.12f, 0.82f));
                DrawString(font, scr + new Vector2(-38f, -17f), $"{arrowR} {arrowE}", HorizontalAlignment.Left, -1, 10, col);
            }

            for (int b = 0; b < SimCore.Mercenaries.MercenaryAndNemesisSystem.MaxBountyEntries; b++)
            {
                ref readonly var be = ref world.Mercenaries.BountyBoard[b];
                if (be.Active == 0) continue;
                Vector2 bScr = worldToScreen(be.WorldX, be.WorldY);
                if (bScr.X < 20 || bScr.Y < 20 || bScr.X > vp.X - 20 || bScr.Y > vp.Y - 20) continue;
                DrawArc(bScr, 16f, 0f, Mathf.Tau, 18, new Color(1.0f, 0.28f, 0.32f, 0.92f), 2.2f);
                DrawString(font, bScr + new Vector2(-18f, -18f), $"BOUNTY T{be.Tier} ({be.RewardCrowns}c)", HorizontalAlignment.Left, -1, 10, new Color(1f, 0.82f, 0.25f, 1f));
            }
        }

        private void DrawSeasonDisasterLensOverlay(Func<float, float, Vector2> worldToScreen, float zoom, Vector2 vp, RwTmxMap map)
        {
            SimWorld world = _hud._world!;
            var tSys = world.Terraforming;

            int cellsX = Math.Min(SimCore.Terraforming.TerraformingSystem.HazardGridDim, (map.Width + 15) / 16);
            int cellsY = Math.Min(SimCore.Terraforming.TerraformingSystem.HazardGridDim, (map.Height + 15) / 16);
            for (int gy = 0; gy < cellsY; gy++)
            {
                for (int gx = 0; gx < cellsX; gx++)
                {
                    byte m = tSys.SeasonHazardFlags[gy * SimCore.Terraforming.TerraformingSystem.HazardGridDim + gx];
                    if (m == 0) continue;
                    Vector2 scr = worldToScreen((gx * 16 + 8) * map.TileWidth, (gy * 16 + 8) * map.TileHeight);
                    if (scr.X < -40 || scr.Y < -40 || scr.X > vp.X + 40 || scr.Y > vp.Y + 40) continue;
                    float r = Math.Clamp(160f * zoom, 5f, 42f);
                    if ((m & (byte)SimCore.Terraforming.SeasonHazardMask.BrittleIce) != 0)
                        DrawCircle(scr, r, new Color(0.32f, 0.76f, 1.0f, 0.28f));
                    if ((m & (byte)SimCore.Terraforming.SeasonHazardMask.FloodRisk) != 0)
                        DrawCircle(scr, r * 0.85f, new Color(0.12f, 0.44f, 0.92f, 0.32f));
                }
            }

            // Dam downstream flood arrows & active Cataclysm red rings
            for (int i = 0; i < tSys.StructureCount; i++)
            {
                ref readonly var st = ref tSys.Structures[i];
                if (st.Active == 0 || st.Kind != SimCore.Terraforming.TerraformKind.TER_09_HydroAetherDam) continue;
                Vector2 p0 = worldToScreen(st.WorldX, st.WorldY);
                Vector2 p1 = worldToScreen(st.WorldX + st.RiverDirX * 48f * 20f, st.WorldY + st.RiverDirY * 48f * 20f);
                DrawLine(p0, p1, new Color(0.28f, 0.90f, 1.0f, 0.85f), 2.5f);
            }

            for (int i = 0; i < SimCore.Terraforming.TerraformingSystem.MaxCataclysms; i++)
            {
                ref readonly var cat = ref tSys.Cataclysms[i];
                if (cat.Active == 0) continue;
                Vector2 scr = worldToScreen((cat.TileX + 0.5f) * map.TileWidth, (cat.TileY + 0.5f) * map.TileHeight);
                float r = Math.Max(14f, cat.RadiusTiles * map.TileWidth * zoom);
                DrawArc(scr, r, 0f, Mathf.Tau, 32, new Color(1.0f, 0.24f, 0.20f, 0.92f), 2.5f);
            }
        }

        private void DrawDiplomacyLensOverlay(Func<float, float, Vector2> worldToScreen, float zoom, Vector2 vp)
        {
            SimWorld world = _hud._world!;
            AI.AetherKingdomBrain brain = _hud._brain!;
            var ss = world.Colony.Settlements;
            Font? font = ThemeDB.FallbackFont;
            int playerTeam = _hud._playerTeamId;

            // 1. Supply & Trade Caravan lines + live convoys
            for (int r = 0; r < world.Colony.RouteCount; r++)
            {
                ref readonly var rt = ref world.Colony.Routes[r];
                if (rt.Active == 0) continue;
                Vector2 a = worldToScreen(ss.PosX[rt.SourceSettlementId], ss.PosY[rt.SourceSettlementId]);
                Vector2 b = worldToScreen(ss.PosX[rt.DestSettlementId], ss.PosY[rt.DestSettlementId]);
                Color routeCol = rt.OwnerTeam == playerTeam ? new Color(0.40f, 0.96f, 0.55f, 0.85f) : new Color(0.95f, 0.85f, 0.35f, 0.75f);
                DrawLine(a, b, routeCol, 2.4f);
                if (rt.ConvoyAlive != 0)
                {
                    Vector2 cScr = worldToScreen(rt.ConvoyX, rt.ConvoyY);
                    DrawCircle(cScr, 6f, routeCol);
                    DrawArc(cScr, 7f, 0f, Mathf.Tau, 12, Colors.White, 1.2f);
                }
            }

            // 1b. Diplomatic Trade Pact & Alliance arcs between all living kingdoms
            for (int a = 0; a < AI.WWIntel.MaxTeams; a++)
            {
                var sa = brain.Intel.Teams[a];
                if (!sa.Alive) continue;
                Vector2 pA = worldToScreen(sa.CenterX, sa.CenterY);
                for (int b = a + 1; b < AI.WWIntel.MaxTeams; b++)
                {
                    var sb = brain.Intel.Teams[b];
                    if (!sb.Alive) continue;
                    var pair = brain.Diplomacy.GetPair(a, b);
                    Vector2 pB = worldToScreen(sb.CenterX, sb.CenterY);
                    if (pair.Status == AI.DiplomaticState.TotalWar || pair.Status == AI.DiplomaticState.Hostile)
                    {
                        DrawLine(pA, pB, new Color(0.95f, 0.24f, 0.24f, 0.65f), 2.2f);
                    }
                    else if ((pair.Treaties & (AI.DiplomaticTreatyMask.TradePact | AI.DiplomaticTreatyMask.DefensivePact | AI.DiplomaticTreatyMask.MilitaryAlliance | AI.DiplomaticTreatyMask.VassalOf)) != 0)
                    {
                        DrawLine(pA, pB, new Color(0.32f, 0.90f, 0.60f, 0.70f), 2.0f);
                    }
                }
            }

            // 2. Settlement Territory Rings colored by Diplomatic Status
            for (int sid = 0; sid < ss.SettlementCount; sid++)
            {
                if (!ss.Active[sid]) continue;
                int owner = ss.OwnerTeam[sid];
                Color col = GetDiplomaticColor(brain, playerTeam, owner);
                Vector2 ctr = worldToScreen(ss.PosX[sid], ss.PosY[sid]);
                float rad = Math.Clamp(320f * zoom, 22f, 220f);
                DrawCircle(ctr, rad, new Color(col.R, col.G, col.B, 0.16f));
                DrawArc(ctr, rad, 0f, Mathf.Tau, 32, col, 2.4f);
            }

            // 3. Kingdom Banners & Racial / Diplomatic / Spy Labels
            for (int t = 0; t < AI.WWIntel.MaxTeams; t++)
            {
                var snap = brain.Intel.Teams[t];
                if (!snap.Alive && !HasTeamSettlement(ss, t)) continue;
                float cx = snap.Alive ? snap.CenterX : GetTeamSettlementX(ss, t);
                float cy = snap.Alive ? snap.CenterY : GetTeamSettlementY(ss, t);
                Vector2 rawScr = worldToScreen(cx, cy);
                Vector2 scr = new(Math.Clamp(rawScr.X, 180f, vp.X - 360f), Math.Clamp(rawScr.Y, 96f, vp.Y - 170f));

                Color col = GetDiplomaticColor(brain, playerTeam, t);
                float baseRad = Math.Clamp(220f * zoom, 20f, 120f);
                DrawArc(rawScr, baseRad, 0f, Mathf.Tau, 24, col, 2.0f);

                if (font != null)
                {
                    if (t == playerTeam)
                    {
                        string pTxt = "PLAYER CROWN [Human]";
                        DrawRect(new Rect2(scr + new Vector2(-6f, -28f), new Vector2(pTxt.Length * 6.8f + 12f, 20f)), new Color(0.06f, 0.08f, 0.10f, 0.85f));
                        DrawString(font, scr + new Vector2(0f, -14f), pTxt, HorizontalAlignment.Left, -1, 12, col);
                    }
                    else
                    {
                        var ks = brain.States[t];
                        ref readonly var arch = ref AI.KingdomCatalog.Archetypes[ks.ArchetypeId % AI.KingdomCatalog.Archetypes.Length];
                        var pair = brain.Diplomacy.GetPair(playerTeam, t);
                        float spy = brain.Espionage.GetSpyNetwork(playerTeam, t);
                        string txt = $"{arch.KingdomName} [{AI.KingdomCatalog.GetRaceDisplayName(ks.Race)}] • {pair.Status} (T:{pair.Trust:+0;-0;0} S:{spy:0}%)";
                        DrawRect(new Rect2(scr + new Vector2(-6f, -28f), new Vector2(txt.Length * 6.5f + 12f, 20f)), new Color(0.06f, 0.06f, 0.10f, 0.86f));
                        DrawString(font, scr + new Vector2(0f, -14f), txt, HorizontalAlignment.Left, -1, 12, col);
                    }
                }
            }
        }

        private static float GetTeamSettlementX(SimCore.Colony.SettlementStore ss, int teamId)
        {
            for (int i = 0; i < ss.SettlementCount; i++) if (ss.Active[i] && ss.OwnerTeam[i] == teamId) return ss.PosX[i];
            return 0f;
        }

        private static float GetTeamSettlementY(SimCore.Colony.SettlementStore ss, int teamId)
        {
            for (int i = 0; i < ss.SettlementCount; i++) if (ss.Active[i] && ss.OwnerTeam[i] == teamId) return ss.PosY[i];
            return 0f;
        }
    }

    internal static Color GetDiplomaticColor(AI.AetherKingdomBrain brain, int playerTeam, int otherTeam)
    {
        if (otherTeam == playerTeam) return new Color(0.28f, 0.90f, 0.40f, 1f);
        var rel = brain.Diplomacy.GetPair(playerTeam, otherTeam);
        return rel.Status switch
        {
            AI.DiplomaticState.Vassal => new Color(0.20f, 0.88f, 0.82f, 1f),
            AI.DiplomaticState.MilitaryAlliance => new Color(0.27f, 0.59f, 1.00f, 1f),
            AI.DiplomaticState.TradePartner => new Color(0.35f, 0.83f, 0.48f, 1f),
            AI.DiplomaticState.Hostile => new Color(0.96f, 0.55f, 0.16f, 1f),
            AI.DiplomaticState.TotalWar => new Color(0.92f, 0.20f, 0.20f, 1f),
            _ => new Color(0.95f, 0.82f, 0.33f, 1f)
        };
    }
}
