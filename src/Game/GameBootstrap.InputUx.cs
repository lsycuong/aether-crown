using System;
using Godot;
using AetherCrown.IO;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown;

public partial class GameBootstrap
{
    private readonly Texture2D?[] _cursorTextures = new Texture2D?[5];
    private RwContextCursorKind _activeCursorKind = (RwContextCursorKind)255;
    private ushort _lastClickTypeId;
    private ulong _lastClickTimeMs;
    private int _clickComboCount;

    private void InitContextCursors()
    {
        if (_vfs.Exists("assets/ui/aether_crown/cursor_pointer.png"))
        {
            using var img = new Godot.Image();
            if (img.LoadPngFromBuffer(_vfs.ReadAllBytes("assets/ui/aether_crown/cursor_pointer.png")) == Error.Ok)
                _cursorTextures[(int)RwContextCursorKind.Normal] = ImageTexture.CreateFromImage(img);
        }

        _cursorTextures[(int)RwContextCursorKind.Attack] = BuildProceduralCursorTexture(RwContextCursorKind.Attack);
        _cursorTextures[(int)RwContextCursorKind.RepairOrBuild] = BuildProceduralCursorTexture(RwContextCursorKind.RepairOrBuild);
        _cursorTextures[(int)RwContextCursorKind.LoadTransport] = BuildProceduralCursorTexture(RwContextCursorKind.LoadTransport);
        _cursorTextures[(int)RwContextCursorKind.Invalid] = BuildProceduralCursorTexture(RwContextCursorKind.Invalid);
    }

    private void UpdateContextCursor(Vector2 worldPos)
    {
        if (_inMenuMode)
        {
            ApplyContextCursor(RwContextCursorKind.Normal);
            return;
        }

        bool hasPlacement =
            !string.IsNullOrEmpty(_inGameHud.PendingBuildUnitName) ||
            _inGameHud.PendingColonyBuildKind >= 0 ||
            _inGameHud.PendingConvoySourceSid >= 0 ||
            _inGameHud.PendingTargetedAction != null ||
            (_inGameHud.PendingTargetOrder ?? OrderType.None) != OrderType.None ||
            _inGameHud.RallyModeActive || _inGameHud.UnloadTargetModeActive ||
            _inGameHud.ReclaimModeActive || _inGameHud.GuardModeActive ||
            _inGameHud.PingModeActive;
        bool invalidPlace = (!string.IsNullOrEmpty(_inGameHud.PendingBuildUnitName) && !_unitRenderer.GhostValid) ||
                            (_inGameHud.PendingColonyBuildKind >= 0 && !_colonyRenderer.GhostColonyValid);
        bool isAtkMode = _inGameHud.PendingTargetOrder is OrderType.AttackMove or OrderType.Patrol;
        bool isSupMode = _inGameHud.ReclaimModeActive || _inGameHud.GuardModeActive || _inGameHud.RallyModeActive;

        bool hoverEnemy = false, hoverRepair = false, hoverTransport = false;
        bool hasMob = false, hasBuilder = false;
        UnitStore st = _simWorld.Store;
        int myTeam = _inGameHud.PlayerTeamId;
        int myAll = _simWorld.Economy.GetTeam(myTeam).Alliance;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if ((st.Flags[s] & UnitFlags.Selected) == 0 || !IsControllableTeam(st.TeamId[s])) continue;
            if ((st.Flags[s] & UnitFlags.Building) == 0) hasMob = true;
            if ((st.Flags[s] & (UnitFlags.Builder | UnitFlags.Building)) == UnitFlags.Builder) hasBuilder = true;
            if (hasMob && hasBuilder) break;
        }

        if (hasMob || hasBuilder)
        {
            Span<int> buf = stackalloc int[32];
            for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
            {
                int n = _simWorld.SpatialGrid.QueryRadius(st, worldPos.X, worldPos.Y, 34f, plane, buf);
                for (int i = 0; i < n; i++)
                {
                    int c = buf[i];
                    float dx = st.PosX[c] - worldPos.X, dy = st.PosY[c] - worldPos.Y;
                    float r = MathF.Max(18f, st.Radius[c] + 10f);
                    if (dx * dx + dy * dy > r * r) continue;
                    int cAll = _simWorld.Economy.GetTeam(st.TeamId[c]).Alliance;
                    if (cAll != myAll && st.TeamId[c] >= 0) hoverEnemy = true;
                    else if (cAll == myAll)
                    {
                        if ((st.Flags[c] & UnitFlags.UnderConstruction) != 0 || st.Hp[c] < st.MaxHp[c] - 0.5f)
                            hoverRepair = true;
                        var def = _unitRegistry.GetUnitById(st.TypeId[c]);
                        if (def != null && def.Core.MaxTransportingUnits > 0 && IsControllableTeam(st.TeamId[c]))
                            hoverTransport = true;
                    }
                }
            }
        }

        RwContextCursorKind kind = InGameHudLogic.ResolveContextCursorKind(
            invalidPlace, hasPlacement, isAtkMode, isSupMode,
            hoverEnemy, hoverRepair, hoverTransport, hasMob, hasBuilder);
        ApplyContextCursor(kind);
    }

    private void ApplyContextCursor(RwContextCursorKind kind)
    {
        if (_activeCursorKind == kind) return;
        _activeCursorKind = kind;
        Texture2D? tex = _cursorTextures[(int)kind] ?? _cursorTextures[(int)RwContextCursorKind.Normal];
        if (tex != null)
            Input.SetCustomMouseCursor(tex, Input.CursorShape.Arrow, kind == RwContextCursorKind.Normal ? Vector2.Zero : new Vector2(12, 12));
    }

    private static Texture2D BuildProceduralCursorTexture(RwContextCursorKind kind)
    {
        const int sz = 24;
        var img = Godot.Image.CreateEmpty(sz, sz, false, Godot.Image.Format.Rgba8);
        Color col = kind switch
        {
            RwContextCursorKind.Attack => new Color(1f, 0.22f, 0.22f, 1f),
            RwContextCursorKind.RepairOrBuild => new Color(0.28f, 0.96f, 0.42f, 1f),
            RwContextCursorKind.LoadTransport => new Color(0.25f, 0.88f, 1f, 1f),
            _ => new Color(1f, 0.22f, 0.22f, 1f)
        };
        Color blk = new(0f, 0f, 0f, 0.85f);
        void Dot(int x, int y, Color c)
        {
            if ((uint)x < sz && (uint)y < sz) img.SetPixel(x, y, c);
        }

        int cx = 12, cy = 12;
        if (kind == RwContextCursorKind.Attack)
        {
            for (int r = -8; r <= 8; r++)
            {
                if (Math.Abs(r) > 2) { Dot(cx + r, cy, col); Dot(cx, cy + r, col); }
            }
            for (int a = 0; a < 24; a++)
            {
                float ang = a * (MathF.Tau / 24f);
                Dot(cx + (int)MathF.Round(MathF.Cos(ang) * 7f), cy + (int)MathF.Round(MathF.Sin(ang) * 7f), col);
            }
        }
        else if (kind == RwContextCursorKind.RepairOrBuild)
        {
            for (int i = -6; i <= 6; i++)
            {
                Dot(cx + i, cy + i, col);
                Dot(cx + i + 1, cy + i, blk);
            }
            for (int dx = -3; dx <= 3; dx++)
                for (int dy = -3; dy <= 3; dy++)
                    if (dx * dx + dy * dy >= 4 && dx * dx + dy * dy <= 9) Dot(cx - 5 + dx, cy - 5 + dy, col);
        }
        else if (kind == RwContextCursorKind.LoadTransport)
        {
            for (int i = -7; i <= 4; i++) Dot(cx, cy + i, col);
            for (int i = 0; i <= 5; i++) { Dot(cx - i, cy + 5 - i, col); Dot(cx + i, cy + 5 - i, col); }
            for (int x = -6; x <= 6; x++) Dot(cx + x, cy + 8, col);
        }
        else
        {
            for (int i = -7; i <= 7; i++)
            {
                Dot(cx + i, cy + i, col); Dot(cx + i + 1, cy + i, blk);
                Dot(cx + i, cy - i, col); Dot(cx + i + 1, cy - i, blk);
            }
        }
        return ImageTexture.CreateFromImage(img);
    }

    private int HandleSingleClickSelection(Vector2 worldPos, float pad, bool shift, bool ctrl, int restrictTeam, int restrictAlliance)
    {
        int selN = _simWorld.SelectUnitsInWorldRectEx(
            worldPos.X - pad, worldPos.Y - pad, worldPos.X + pad, worldPos.Y + pad,
            additive: shift, toggleOnClick: shift, smartSelection: false, isBoxDrag: false,
            restrictTeamId: restrictTeam, restrictAllianceId: restrictAlliance);

        if (selN > 0)
        {
            _inGameHud.Snapshot.SelectedCitizenIdx = -1;
            _inGameHud.Snapshot.SelectedColonyBuildingIdx = -1;
            _inGameHud.Snapshot.SelectedWaygateIdx = -1;
            _inGameHud.Snapshot.SelectedTerraStructIdx = -1;
            _inGameHud.Snapshot.ClearSelectedWorldTargets();
        }
        else if (!shift)
        {
            _inGameHud.Snapshot.SelectedCitizenIdx = -1;
            _inGameHud.Snapshot.SelectedColonyBuildingIdx = -1;
            _inGameHud.Snapshot.SelectedWaygateIdx = -1;
            _inGameHud.Snapshot.SelectedTerraStructIdx = -1;
            _inGameHud.Snapshot.ClearSelectedWorldTargets();

            int teamFilter = _inGameHud.IsSandboxMode ? -1 : _inGameHud.PlayerTeamId;
            int citIdx = _simWorld.Colony.FindCitizenAtWorldPoint(worldPos.X, worldPos.Y, 22f, teamFilter);
            if (citIdx >= 0)
            {
                _inGameHud.Snapshot.SelectedCitizenIdx = citIdx;
                selN = 1;
            }
            else
            {
                int bldIdx = _simWorld.Colony.Settlements.FindColonyBuildingAtWorldPoint(worldPos.X, worldPos.Y, teamFilter);
                if (bldIdx >= 0)
                {
                    _inGameHud.Snapshot.SelectedColonyBuildingIdx = bldIdx;
                    selN = 1;
                }
                else
                {
                    int terIdx = _simWorld.Terraforming.FindStructureAtWorldPoint(worldPos.X, worldPos.Y, teamFilter);
                    if (terIdx >= 0)
                    {
                        _inGameHud.Snapshot.SelectedTerraStructIdx = terIdx;
                        selN = 1;
                    }
                    else
                    {
                        int wgIdx = _simWorld.Waygates.FindWaygateAtWorldPoint(worldPos.X, worldPos.Y);
                        if (wgIdx >= 0)
                        {
                            _inGameHud.Snapshot.SelectedWaygateIdx = wgIdx;
                            selN = 1;
                        }
                        else
                        {
                            int npcIdx = _simWorld.WorldEcology.Npcs.FindNearestNpc(worldPos.X, worldPos.Y, 34f, out _);
                            if (npcIdx >= 0)
                            {
                                _inGameHud.Snapshot.SelectedNpcSlot = npcIdx;
                                _inGameHud.ShowWorldNpcInteraction(npcIdx);
                                selN = 1;
                            }
                            else
                            {
                                int mobIdx = FindNearestWorldMonsterAt(worldPos, 34f);
                                if (mobIdx >= 0)
                                {
                                    _inGameHud.Snapshot.SelectedMonsterSlot = mobIdx;
                                    selN = 1;
                                }
                            }
                        }
                    }
                }
            }
        }

        ushort clickedType = 0;
        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
        {
            int s = _simWorld.Store.ActiveIndices[i];
            if ((_simWorld.Store.Flags[s] & UnitFlags.Selected) != 0)
            {
                clickedType = _simWorld.Store.TypeId[s];
                break;
            }
        }

        ulong now = Time.GetTicksMsec();
        if (clickedType != 0 && clickedType == _lastClickTypeId && now - _lastClickTimeMs <= 420)
            _clickComboCount = Math.Min(3, _clickComboCount + 1);
        else
            _clickComboCount = clickedType != 0 ? 1 : 0;

        _lastClickTypeId = clickedType;
        _lastClickTimeMs = now;

        if (clickedType != 0 && (_clickComboCount >= 2 || ctrl))
        {
            bool wholeMap = ctrl || _clickComboCount >= 3;
            Rect2 vr = _camera.GetVisibleWorldRect();
            selN = _simWorld.SelectUnitsOfType(
                clickedType, restrictTeam, restrictAlliance, additive: shift,
                clampToRect: !wholeMap,
                vr.Position.X, vr.Position.Y, vr.End.X, vr.End.Y);
        }
        return selN;
    }

    private bool HasOnlyBuildingsSelected()
    {
        bool anyBuilding = false;
        UnitStore st = _simWorld.Store;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if ((st.Flags[s] & UnitFlags.Selected) == 0 || !IsControllableTeam(st.TeamId[s])) continue;
            if ((st.Flags[s] & UnitFlags.Building) == 0) return false;
            anyBuilding = true;
        }
        return anyBuilding;
    }

    private void IssueMapPingAtWorld(Vector2 worldPos, bool alliesOnly = false)
    {
        if (!_settings.ShowMapPingsOnBattlefield && !_settings.ShowMapPingsOnMinimap)
        {
            _inGameHud.ShowToast("Map pings are disabled in settings");
            return;
        }
        string kind = alliesOnly ? "ping_ally" : "ping";
        _simWorld.Triggers.RecentPings.Add(new MinimapPingEvent(worldPos.X, worldPos.Y, kind));
        _camera.RecordAlert(worldPos);
        RecordOrQueuePlayerCommand(ReplayCommandKind.MapPing, worldPos.X, worldPos.Y, Array.Empty<int>(), boolArg: alliesOnly);
        _audioManager.PlayUiSfx("click_add", 85f);
        _inGameHud.ClearPendingBuild();
    }

    private void ReloadUnits()
    {
        _unitRegistry.LoadAll(includeVoidLeviathans: _menuScreens.CurrentLaunchConfig.EnableVoidLeviathans, includeHardcodedVanilla: false);
        _megaAtlas.BuildFromRegistry(_vfs, _unitRegistry);
        _unitRenderer.BindAtlas(_megaAtlas);
        _vfxRenderer.BindRegistry(_unitRegistry);
        _vfxRenderer.BindAtlas(_megaAtlas);
        _simWorld.Registry = _unitRegistry;
        _simWorld.Economy.BindRegistry(_unitRegistry);
        _aiBrain.Initialize(_aiConfig, _unitRegistry);
        RwGameLog.Info($"Reloaded units: {_unitRegistry.AllUnits.Count} units, {_unitRegistry.ParseErrors.Count} parse errors.");
    }

    private int FindNearestWorldMonsterAt(Vector2 worldPos, float radiusPx)
    {
        var wms = _simWorld.WorldEcology.Monsters;
        if (wms.ActiveCount == 0) return -1;
        Span<int> hits = stackalloc int[32];
        float queryR = MathF.Max(radiusPx, 80f);
        int n = wms.Grid.QueryRadius(wms, worldPos.X, worldPos.Y, queryR, hits);
        int best = -1;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            int ms = hits[i];
            if (!wms.IsAliveSlot(ms)) continue;
            float pickR = MathF.Max(radiusPx, MathF.Max(wms.FrameWidth[ms], wms.FrameHeight[ms]) * 0.65f);
            float dx = wms.PosX[ms] - worldPos.X;
            float dyFoot = wms.PosY[ms] - worldPos.Y;
            float dyBody = (wms.PosY[ms] - wms.FrameHeight[ms] * 0.40f) - worldPos.Y;
            float d2 = dx * dx + MathF.Min(dyFoot * dyFoot, dyBody * dyBody);
            if (d2 <= pickR * pickR && d2 < bestD2)
            {
                bestD2 = d2;
                best = ms;
            }
        }
        return best;
    }

    private bool TryOrderEngageWorldMonsterAt(Vector2 worldPos)
    {
        int ms = FindNearestWorldMonsterAt(worldPos, 36f);
        if (ms < 0) return false;

        var wms = _simWorld.WorldEcology.Monsters;
        float mx = wms.PosX[ms];
        float my = wms.PosY[ms];
        _inGameHud.Snapshot.SelectedMonsterSlot = ms;

        if (_simWorld.IssueAttackMoveOrderSelected(mx, my) > 0)
        {
            _inGameHud.Snapshot.SelectionManualLocked = true;
            return true;
        }

        int citIdx = _inGameHud.Snapshot.SelectedCitizenIdx;
        if (citIdx >= 0 && _simWorld.Colony.TryCommandCitizenHuntWorldMonster(_simWorld, citIdx, ms))
            return true;

        return false;
    }

    private bool TryOrderReclaimTileAt(Vector2 worldPos)
    {
        if (_simWorld.CurrentMap == null) return false;
        UnitStore store = _simWorld.Store;
        var builders = new List<int>(16);
        bool hasNonBuilderSelected = false;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & UnitFlags.Selected) == 0 || !IsControllableTeam(store.TeamId[s])) continue;
            if ((store.Flags[s] & UnitFlags.Builder) != 0 && (store.Flags[s] & UnitFlags.Building) == 0)
                builders.Add(s);
            else
                hasNonBuilderSelected = true;
        }
        if (builders.Count == 0 || hasNonBuilderSelected) return false;

        int tx = _simWorld.Pathing.WorldToTileX(worldPos.X);
        int ty = _simWorld.Pathing.WorldToTileY(worldPos.Y);
        if (!EconomyAndBuildSystem.TryFindNearbyReclaimableTile(_simWorld.CurrentMap, tx, ty, 1, out int rtx, out int rty))
            return false;

        return _simWorld.IssueReclaimTileOrder(builders.ToArray(), rtx, rty) > 0;
    }

    private bool ExecuteTargetedReclaimAt(Vector2 worldPos)
    {
        if (_simWorld.CurrentMap == null) return false;
        UnitStore store = _simWorld.Store;
        int myTeam = _inGameHud.PlayerTeamId;
        var builders = new List<int>(16);
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & (UnitFlags.Selected | UnitFlags.Builder)) == (UnitFlags.Selected | UnitFlags.Builder) &&
                (store.Flags[s] & UnitFlags.Building) == 0 &&
                IsControllableTeam(store.TeamId[s]))
                builders.Add(s);
        }
        if (builders.Count == 0) return false;

        Span<int> candidates = stackalloc int[64];
        for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
        {
            int n = _simWorld.SpatialGrid.QueryRadius(store, worldPos.X, worldPos.Y, 36f, plane, candidates);
            for (int i = 0; i < n; i++)
            {
                int c = candidates[i];
                if (store.TeamId[c] != myTeam) continue;
                float dx = store.PosX[c] - worldPos.X, dy = store.PosY[c] - worldPos.Y;
                float pickR = MathF.Max(20f, store.Radius[c] + 10f);
                if (dx * dx + dy * dy <= pickR * pickR)
                    return _simWorld.IssueReclaimUnitOrder(builders.ToArray(), new UnitHandle(c, store.Gen[c])) > 0;
            }
        }

        int tx = _simWorld.Pathing.WorldToTileX(worldPos.X);
        int ty = _simWorld.Pathing.WorldToTileY(worldPos.Y);
        if (EconomyAndBuildSystem.TryFindNearbyReclaimableTile(_simWorld.CurrentMap, tx, ty, 2, out int rtx, out int rty))
            return _simWorld.IssueReclaimTileOrder(builders.ToArray(), rtx, rty) > 0;

        return false;
    }

    private bool TryOrderBoardFriendlyTransportAt(Vector2 worldPos)
    {
        Span<int> candidates = stackalloc int[64];
        UnitStore store = _simWorld.Store;
        int transportSlot = -1;
        for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
        {
            int n = _simWorld.SpatialGrid.QueryRadius(store, worldPos.X, worldPos.Y, 34f, plane, candidates);
            for (int i = 0; i < n; i++)
            {
                int c = candidates[i];
                if (!IsControllableTeam(store.TeamId[c])) continue;
                RwUnitDef? cDef = _unitRegistry.GetUnitById(store.TypeId[c]);
                if (cDef == null || cDef.Core.MaxTransportingUnits <= 0) continue;
                float dx = store.PosX[c] - worldPos.X;
                float dy = store.PosY[c] - worldPos.Y;
                float pickR = MathF.Max(20f, store.Radius[c] + 10f);
                if (dx * dx + dy * dy <= pickR * pickR) { transportSlot = c; break; }
            }
            if (transportSlot >= 0) break;
        }
        if (transportSlot < 0) return false;

        var boarders = new List<int>(64);
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & UnitFlags.Selected) == 0 || (store.Flags[s] & UnitFlags.Building) != 0 || s == transportSlot) continue;
            if (!IsControllableTeam(store.TeamId[s])) continue;
            boarders.Add(s);
        }
        if (boarders.Count == 0) return false;

        var th = new UnitHandle(transportSlot, store.Gen[transportSlot]);
        if (_simWorld.IssueLoadIntoTransportOrder(boarders.ToArray(), th) > 0)
        {
            RecordOrQueuePlayerCommand(ReplayCommandKind.LoadTransport, worldPos.X, worldPos.Y, boarders.ToArray(), transportSlot, th.Generation);
            return true;
        }
        return false;
    }

    private bool TryOrderInteractWorldNpcAt(Vector2 worldPos)
    {
        var npcs = _simWorld.WorldEcology.Npcs;
        int npcSlot = npcs.FindNearestNpc(worldPos.X, worldPos.Y, 36f, out _);
        if (npcSlot < 0) return false;

        float nx = npcs.PosX[npcSlot];
        float ny = npcs.PosY[npcSlot];
        _simWorld.IssueMoveOrderSelected(nx, ny);
        int citIdx = _inGameHud.Snapshot.SelectedCitizenIdx;
        if (citIdx >= 0)
            _simWorld.Colony.TryCommandVisualCitizenMove(citIdx, nx, ny);

        _inGameHud.Snapshot.SelectedNpcSlot = npcSlot;
        _inGameHud.ShowWorldNpcInteraction(npcSlot);
        return true;
    }
}
