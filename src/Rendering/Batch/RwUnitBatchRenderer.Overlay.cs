using System;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private sealed partial class SelectionOverlayNode : Node2D
    {
        private struct OrderPulse
        {
            public float X, Y, Age;
            public byte Kind, Active; // 0=Move, 1=Attack, 2=Assist/Build, 3=Rally/Load
        }

        private readonly RwUnitBatchRenderer _owner;
        private readonly System.Collections.Generic.List<(float X, float Y, string Kind, float Age)> _bfPings = new();
        private readonly OrderPulse[] _orderPulses = new OrderPulse[16];
        private int _orderPulseCursor;
        private readonly System.Collections.Generic.Dictionary<int, string> _cargoBadgeCache = new(32);
        private int _consumedBfPingCount;
        private ulong _lastDrawTicksMsec;

        public bool HasActivePings => _bfPings.Count > 0;
        public bool HasActiveOrderPulses
        {
            get
            {
                for (int i = 0; i < _orderPulses.Length; i++)
                    if (_orderPulses[i].Active != 0) return true;
                return false;
            }
        }

        public void AddOrderPulse(float wx, float wy, byte kind)
        {
            _orderPulses[_orderPulseCursor] = new OrderPulse { X = wx, Y = wy, Age = 0f, Kind = kind, Active = 1 };
            _orderPulseCursor = (_orderPulseCursor + 1) % _orderPulses.Length;
            QueueRedraw();
        }

        public SelectionOverlayNode(RwUnitBatchRenderer owner) => _owner = owner;

        private string GetCargoBadge(int used, int max)
        {
            int key = (used << 16) | (max & 0xFFFF);
            if (!_cargoBadgeCache.TryGetValue(key, out string? s))
            {
                s = $"{used}/{max}";
                if (_cargoBadgeCache.Count < 128)
                    _cargoBadgeCache[key] = s;
            }
            return s;
        }

        private void DrawDashedSegment(Vector2 a, Vector2 b, Color col, float width)
        {
            float len = a.DistanceTo(b);
            if (len < 6f) return;
            Vector2 dir = (b - a) / len;
            for (float d = 0f; d < len; d += 14f)
            {
                float dEnd = MathF.Min(len, d + 8f);
                DrawLine(a + dir * d, a + dir * dEnd, col, width);
            }
        }

        public override void _Draw()
        {
            long perfTs = RwFrameProfiler.BeginScope();
            try
            {
                DrawOverlayCore();
            }
            finally
            {
                RwFrameProfiler.EndScope(PerfScope.Overlay, perfTs);
            }
        }

        private void DrawOverlayCore()
        {
            if (_owner.IsDragSelecting)
            {
                Vector2 a = _owner.DragStartWorld;
                Vector2 b = _owner.DragEndWorld;
                var rect = new Rect2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y), Mathf.Abs(b.X - a.X), Mathf.Abs(b.Y - a.Y));
                DrawRect(rect, new Color(0.22f, 0.96f, 0.35f, 0.14f), filled: true);
                DrawRect(rect, new Color(0.30f, 1.0f, 0.42f, 0.92f), filled: false, width: 1.8f);
            }

            if (_owner.GhostUnitDef is { } ghost && _owner._atlas != null)
            {
                UnitVisualSpec gSpec = _owner._atlas.GetVisualSpec(ghost.RuntimeTypeId);
                float half = gSpec.VisualHalfExtent;
                Color gCol = _owner.GhostValid ? new Color(0.25f, 1.0f, 0.4f, 0.78f) : new Color(1.0f, 0.25f, 0.25f, 0.78f);

                if (ghost.Core.IsBuilding && _owner._world?.CurrentMap is { } map)
                {
                    int tw = map.TileWidth, th = map.TileHeight;
                    int tx = _owner._world.Pathing.WorldToTileX(_owner.GhostWorldPos.X);
                    int ty = _owner._world.Pathing.WorldToTileY(_owner.GhostWorldPos.Y);
                    int minX = Math.Min(ghost.Core.FootprintMinX, ghost.Core.ConstructionFootprintMinX);
                    int minY = Math.Min(ghost.Core.FootprintMinY, ghost.Core.ConstructionFootprintMinY);
                    int maxX = Math.Max(ghost.Core.FootprintMaxX, ghost.Core.ConstructionFootprintMaxX);
                    int maxY = Math.Max(ghost.Core.FootprintMaxY, ghost.Core.ConstructionFootprintMaxY);

                    Color tileFill = _owner.GhostValid ? new Color(0.2f, 0.95f, 0.35f, 0.22f) : new Color(0.95f, 0.2f, 0.2f, 0.26f);
                    Color tileEdge = _owner.GhostValid ? new Color(0.3f, 1.0f, 0.45f, 0.65f) : new Color(1.0f, 0.3f, 0.3f, 0.72f);

                    for (int dy = minY; dy <= maxY; dy++)
                        for (int dx = minX; dx <= maxX; dx++)
                        {
                            var tr = new Rect2((tx + dx) * tw, (ty + dy) * th, tw, th);
                            DrawRect(tr, tileFill, filled: true);
                            DrawRect(tr, tileEdge, filled: false, width: 1.0f);
                        }

                    if (ghost.Core.ResourceRate > 0f)
                    {
                        foreach (var (rx, ry) in map.ResourcePools)
                        {
                            var rp = new Vector2((rx + 0.5f) * tw, (ry + 0.5f) * th);
                            if (rp.DistanceSquaredTo(_owner.GhostWorldPos) <= 260f * 260f)
                                DrawArc(rp, tw * 0.75f, 0f, Mathf.Tau, 20, new Color(1f, 0.88f, 0.15f, 0.9f), 2f);
                        }
                    }
                }

                Texture2D? iconTex = _owner._atlas.GetUnitIconTexture(ghost.RuntimeTypeId);
                if (iconTex != null)
                {
                    Vector2 sz = iconTex.GetSize() * ghost.Graphics.ImageScale;
                    DrawTextureRect(iconTex, new Rect2(_owner.GhostWorldPos - sz * 0.5f, sz), false, gCol);
                }
                DrawArc(_owner.GhostWorldPos, half + 3f, 0f, Mathf.Tau, 24, gCol, 2f);
            }

            SimWorld? world = _owner._world;
            if (world == null) return;

            // Session #11 Overlays: Titans & Naval
            DrawTitansAndNavalOverlays(world);
            // Session #14 Overlays: War-Forge Overheat, Nemesis Vendetta/Duel & Trade Caravans
            DrawSession14Overlays(world);

            // Delegation Overlay (G): Governor/Marshal Zones of Responsibility & Selected Commander Aura
            var cmdStore = world.Commanders.Store;
            if (_owner.ShowDelegationOverlay)
            {
                for (int i = 0; i < cmdStore.CommanderCount; i++)
                {
                    ref readonly var c = ref cmdStore.Commanders[i];
                    if (c.Active == 0 || c.PatrolRadius <= 10f) continue;
                    Color zoneCol = c.RoleMode == SimCore.Command.CommanderRoleMode.Wounded
                        ? new Color(1.0f, 0.28f, 0.25f, 0.45f)
                        : (c.RoleMode == SimCore.Command.CommanderRoleMode.Governor
                            ? new Color(0.28f, 0.92f, 0.45f, 0.42f)
                            : new Color(0.95f, 0.80f, 0.25f, 0.38f));
                    DrawArc(new Vector2(c.PatrolX, c.PatrolY), c.PatrolRadius, 0f, Mathf.Tau, 48, zoneCol, 2.0f);
                }
            }

            UnitStore store = world.Store;
            float alphaInterp = _owner.RenderAlpha;

            // Selected units waypoints & factory rallies (gathered sparsely in SyncFromSimCore)
            var selSlots = _owner._selectedDrawSlots;
            bool showWaypoints = _owner._settings?.ShowUnitWaypoints ?? true;
            if (showWaypoints && selSlots.Count > 0)
            {
                for (int i = 0; i < selSlots.Count; i++)
                {
                    int s = selSlots[i];
                    if ((store.Flags[s] & UnitFlags.Active) == 0) continue;
                    float x1 = store.PosX[s], y1 = store.PosY[s];
                    float x0 = store.PrevPosX[s], y0 = store.PrevPosY[s];
                    var pos = new Vector2(x0 != x1 ? x0 + (x1 - x0) * alphaInterp : x1, y0 != y1 ? y0 + (y1 - y0) * alphaInterp : y1);

                    OrderType ord = store.Order[s];
                    if (ord is OrderType.AttackTarget or OrderType.Guard)
                    {
                        int ts = store.TargetSlot[s];
                        Vector2 dst = (ts >= 0 && store.IsAlive(new UnitHandle(ts, store.TargetGen[s])))
                            ? new Vector2(store.PosX[ts], store.PosY[ts])
                            : new Vector2(store.TargetX[s], store.TargetY[s]);
                        Color tCol = ord == OrderType.AttackTarget
                            ? new Color(1.0f, 0.28f, 0.24f, 0.72f)
                            : new Color(0.28f, 0.86f, 1.0f, 0.65f);
                        if (pos.DistanceSquaredTo(dst) > 100f)
                        {
                            DrawDashedSegment(pos, dst, tCol, 1.6f);
                            DrawArc(dst, ord == OrderType.AttackTarget ? 7f : 5f, 0f, Mathf.Tau, 16, tCol, 1.6f);
                        }
                    }
                    else if (ord is OrderType.Move or OrderType.AttackMove or OrderType.Patrol or OrderType.LoadCargo or OrderType.Build or OrderType.Repair or OrderType.Reclaim)
                    {
                        var dst = new Vector2(store.TargetX[s], store.TargetY[s]);
                        Color lineCol = ord == OrderType.AttackMove
                            ? new Color(1.0f, 0.32f, 0.28f, 0.55f)
                            : (ord == OrderType.LoadCargo
                                ? new Color(0.25f, 0.85f, 1.0f, 0.6f)
                                : (ord is OrderType.Build or OrderType.Repair ? new Color(1.0f, 0.85f, 0.28f, 0.65f) : new Color(0.32f, 1.0f, 0.42f, 0.55f)));
                        if (pos.DistanceSquaredTo(dst) > 100f)
                        {
                            DrawDashedSegment(pos, dst, lineCol, 1.4f);
                            DrawCircle(dst, 3.0f, lineCol);
                        }

                        var qOrders = world.GetQueuedOrders(s);
                        if (qOrders != null)
                        {
                            Vector2 prevPt = dst;
                            for (int qi = 0; qi < qOrders.Count; qi++)
                            {
                                var qOrd = qOrders[qi];
                                var qPt = new Vector2(qOrd.X, qOrd.Y);
                                Color qCol = qOrd.Order == OrderType.AttackMove
                                    ? new Color(1.0f, 0.36f, 0.30f, 0.55f)
                                    : (qOrd.Order == OrderType.Build ? new Color(1.0f, 0.86f, 0.28f, 0.65f) : new Color(0.35f, 0.96f, 0.55f, 0.50f));
                                DrawDashedSegment(prevPt, qPt, qCol, 1.3f);
                                DrawArc(qPt, qOrd.Order == OrderType.Build ? 10f : 4f, 0f, Mathf.Tau, 12, qCol, 1.4f);
                                prevPt = qPt;
                            }
                        }
                    }
                    else if ((store.Flags[s] & UnitFlags.Building) != 0 && world.Economy.TryGetFactoryRally(s, out float rlx, out float rly))
                    {
                        var rallyPt = new Vector2(rlx, rly);
                        DrawLine(pos, rallyPt, new Color(0.32f, 1.0f, 0.52f, 0.55f), 1.4f);
                        DrawArc(rallyPt, 6f, 0f, Mathf.Tau, 12, new Color(0.32f, 1.0f, 0.52f, 0.85f), 1.5f);
                    }
                }
            }

            // Visible transport cargo pips & text badges (sparse)
            var cargoSlots = _owner._cargoDrawSlots;
            if (cargoSlots.Count > 0 && world.Registry != null)
            {
                for (int i = 0; i < cargoSlots.Count; i++)
                {
                    int s = cargoSlots[i];
                    UnitFlags f = store.Flags[s];
                    if ((f & UnitFlags.Active) == 0) continue;
                    float x1 = store.PosX[s], y1 = store.PosY[s];
                    float x0 = store.PrevPosX[s], y0 = store.PrevPosY[s];
                    float ux = x0 != x1 ? x0 + (x1 - x0) * alphaInterp : x1;
                    float uy = y0 != y1 ? y0 + (y1 - y0) * alphaInterp : y1;
                    bool underConst = (f & UnitFlags.UnderConstruction) != 0;
                    bool selected = (f & UnitFlags.Selected) != 0;

                    if (world.Economy.TryGetTransportCargoSummary(s, world.Registry, out int usedSlots, out int maxSlots, out _) &&
                        (usedSlots > 0 || selected))
                    {
                        ref readonly UnitVisualSpec spec = ref (_owner._atlas != null ? ref _owner._atlas.GetVisualSpecRef(store.TypeId[s]) : ref UnitVisualSpec.Default);
                        float ringR = MathF.Max(store.Radius[s], spec.VisualHalfExtent * 0.85f) + 3f;
                        float pipW = 5f, gap = 2f;
                        int shownMax = Math.Min(maxSlots, 12);
                        float totalW = shownMax * pipW + Math.Max(0, shownMax - 1) * gap;
                        float startX = ux - totalW * 0.5f;
                        float pipY = uy + ringR + (underConst ? 8f : 3f);
                        for (int p = 0; p < shownMax; p++)
                        {
                            Color pipCol = p < usedSlots ? new Color(1.0f, 0.85f, 0.18f, 0.95f) : new Color(0.15f, 0.18f, 0.22f, 0.72f);
                            DrawRect(new Rect2(startX + p * (pipW + gap), pipY, pipW, 4f), pipCol, filled: true);
                        }

                        if (usedSlots > 0)
                        {
                            string badge = GetCargoBadge(usedSlots, maxSlots);
                            float bw = MathF.Max(22f, badge.Length * 6.5f + 6f);
                            var badgeRect = new Rect2(ux + ringR * 0.2f, uy - ringR * 0.55f, bw, 13f);
                            DrawRect(badgeRect, new Color(0.06f, 0.09f, 0.14f, 0.86f), filled: true);
                            DrawRect(badgeRect, new Color(1.0f, 0.85f, 0.18f, 0.92f), filled: false, width: 1.0f);
                            Font? font = ThemeDB.FallbackFont;
                            if (font != null)
                                DrawString(font, new Vector2(badgeRect.Position.X + 3f, badgeRect.Position.Y + 10f), badge, HorizontalAlignment.Left, -1, 10, new Color(1f, 0.92f, 0.35f, 1f));
                        }
                    }
                }
            }

            // Battlefield map pings (showMapPingsOnBattlefield)
            ulong nowMs = Time.GetTicksMsec();
            float bfDt = _lastDrawTicksMsec == 0 ? 0.016f : Math.Clamp((nowMs - _lastDrawTicksMsec) / 1000f, 0.001f, 0.1f);
            _lastDrawTicksMsec = nowMs;
            var recentPings = world.Triggers.RecentPings;
            if (recentPings.Count < _consumedBfPingCount) _consumedBfPingCount = 0;
            while (_consumedBfPingCount < recentPings.Count)
            {
                var ev = recentPings[_consumedBfPingCount++];
                if (_owner._settings?.ShowMapPingsOnBattlefield ?? true)
                    _bfPings.Add((ev.WorldX, ev.WorldY, ev.Kind, 0f));
            }
            for (int i = _bfPings.Count - 1; i >= 0; i--)
            {
                var p = _bfPings[i];
                float age = p.Age + bfDt;
                if (age >= 4.5f) { _bfPings.RemoveAt(i); continue; }
                _bfPings[i] = (p.X, p.Y, p.Kind, age);
                float fade = 1f - age / 4.5f;
                float pulse = (age * 2.0f) % 1f;
                float r = 14f + pulse * 58f;
                Color col = p.Kind == "attack"
                    ? new Color(1f, 0.22f, 0.22f, fade)
                    : (p.Kind == "ping_ally" ? new Color(0.28f, 0.9f, 1f, fade) : new Color(1f, 0.9f, 0.25f, fade));
                var center = new Vector2(p.X, p.Y);
                DrawArc(center, r, 0f, Mathf.Tau, 28, col, 2.5f);
                DrawArc(center, MathF.Max(4f, r * 0.45f), 0f, Mathf.Tau, 20, col, 1.8f);
            }

            // Crisp right-click order confirmation ripples (0-alloc ring buffer)
            for (int i = 0; i < _orderPulses.Length; i++)
            {
                if (_orderPulses[i].Active == 0) continue;
                float age = _orderPulses[i].Age + bfDt;
                if (age >= 0.42f) { _orderPulses[i].Active = 0; continue; }
                _orderPulses[i].Age = age;
                float t01 = age / 0.42f;
                float fade = 1f - t01;
                float rad = _orderPulses[i].Kind == 1 ? (18f - t01 * 10f) : (5f + t01 * 18f);
                Color pCol = _orderPulses[i].Kind switch
                {
                    1 => new Color(1.0f, 0.30f, 0.25f, fade * 0.92f),
                    2 => new Color(1.0f, 0.86f, 0.28f, fade * 0.92f),
                    3 => new Color(0.28f, 0.90f, 1.0f, fade * 0.92f),
                    _ => new Color(0.32f, 1.0f, 0.46f, fade * 0.92f)
                };
                var pt = new Vector2(_orderPulses[i].X, _orderPulses[i].Y);
                DrawArc(pt, MathF.Max(3f, rad), 0f, Mathf.Tau, 20, pCol, 2.0f);
                DrawCircle(pt, 2.2f * fade, pCol);
            }
        }
    }
}
