using System;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Naval;
using AetherCrown.SimCore.Titans;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private sealed partial class SelectionOverlayNode
    {
        private void DrawTitansAndNavalOverlays(SimWorld world)
        {
            RwTmxMap? map = world.CurrentMap;
            if (map == null) return;

            // Compute visible world bounds around camera (0-alloc)
            Vector2 camPos = _owner._camera?.Position ?? new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f);
            float zoom = MathF.Max(0.15f, _owner._camera?.Zoom.X ?? 1f);
            Vector2 vpSize = _owner._camera?.GetViewportRect().Size ?? new Vector2(1280f, 720f);
            float halfW = (vpSize.X / zoom) * 0.55f + 80f;
            float halfH = (vpSize.Y / zoom) * 0.55f + 80f;
            float minWx = camPos.X - halfW, maxWx = camPos.X + halfW;
            float minWy = camPos.Y - halfH, maxWy = camPos.Y + halfH;

            // 1. Crystal Rune-Rail tracks in view
            if (world.Titans.TotalRailsLaid > 0 && map.TerrainDynamicGrid.Length > 0)
            {
                int tx0 = Math.Max(0, (int)(minWx / map.TileWidth));
                int tx1 = Math.Min(map.Width - 1, (int)(maxWx / map.TileWidth));
                int ty0 = Math.Max(0, (int)(minWy / map.TileHeight));
                int ty1 = Math.Min(map.Height - 1, (int)(maxWy / map.TileHeight));
                if ((tx1 - tx0) <= 140 && (ty1 - ty0) <= 100)
                {
                    var railIron = new Color(0.42f, 0.44f, 0.48f, 0.92f);
                    var runeGlow = new Color(0.28f, 0.90f, 1.0f, 0.85f);
                    for (int ty = ty0; ty <= ty1; ty++)
                    {
                        int row = ty * map.Width;
                        float wy = (ty + 0.5f) * map.TileHeight;
                        for (int tx = tx0; tx <= tx1; tx++)
                        {
                            if (!TileDynamicFlagsHelper.HasRail(map.TerrainDynamicGrid[row + tx])) continue;
                            float wx = (tx + 0.5f) * map.TileWidth;
                            DrawRect(new Rect2(wx - 8f, wy - 5f, 16f, 10f), railIron, filled: false, width: 1.5f);
                            DrawRect(new Rect2(wx - 2f, wy - 2f, 4f, 4f), runeGlow, filled: true);
                        }
                    }
                }
            }

            // 2. Titan Deploy Progress, Aegis Ward Dome (12t) & Kitchen Aura (22t)
            UnitStore store = world.Store;
            bool anyAirSelected = false;
            for (int i = 0; i < _owner._selectedDrawSlots.Count; i++)
            {
                int s = _owner._selectedDrawSlots[i];
                if ((store.Flags[s] & UnitFlags.Air) != 0) { anyAirSelected = true; break; }
            }

            for (int i = 0; i < TitanAndRailSystem.MaxTitans; i++)
            {
                ref var t = ref world.Titans.Titans[i];
                if (t.Active == 0) continue;
                int s = t.UnitSlot;
                if ((store.Flags[s] & UnitFlags.Active) == 0) continue;
                float tx = store.PosX[s], ty = store.PosY[s];
                if (tx < minWx || tx > maxWx || ty < minWy || ty > maxWy) continue;

                if (t.DeployState is TitanDeployState.Deploying or TitanDeployState.Packing)
                {
                    DrawArc(new Vector2(tx, ty), 52f, -MathF.PI * 0.5f, MathF.Tau - MathF.PI * 0.5f, 24,
                        new Color(1.0f, 0.82f, 0.25f, 0.85f), 2.5f);
                }
                else if (t.DeployState == TitanDeployState.Deployed)
                {
                    if (TitanAndRailSystem.HasModule(ref t, TitanModuleId.TM_B01_AegisWardDome))
                        DrawArc(new Vector2(tx, ty), 240f, 0f, Mathf.Tau, 48, new Color(0.32f, 0.88f, 1.0f, 0.30f), 2.0f);
                    if ((store.Flags[s] & UnitFlags.Selected) != 0 && TitanAndRailSystem.HasModule(ref t, TitanModuleId.TM_A03_FieldKitchen))
                        DrawArc(new Vector2(tx, ty), 440f, 0f, Mathf.Tau, 56, new Color(0.45f, 0.95f, 0.45f, 0.24f), 1.6f);
                }
            }

            // 3. Titan Wrecks (420s / 300s Salvage Race)
            for (int w = 0; w < world.Titans.WreckCount; w++)
            {
                ref readonly var wr = ref world.Titans.Wrecks[w];
                if (wr.Active == 0) continue;
                if (wr.WorldX < minWx || wr.WorldX > maxWx || wr.WorldY < minWy || wr.WorldY > maxWy) continue;
                var wp = new Vector2(wr.WorldX, wr.WorldY);
                DrawRect(new Rect2(wp.X - 24f, wp.Y - 16f, 48f, 32f), new Color(0.28f, 0.24f, 0.22f, 0.9f), filled: true);
                DrawArc(wp, 34f, 0f, Mathf.Tau, 24, new Color(1.0f, 0.84f, 0.22f, 0.78f), 2.0f);
            }

            // 4. Jetstream Wind Bands (Zero Clutter: visible when Air unit selected)
            if (anyAirSelected)
            {
                var jetCol = new Color(0.65f, 0.92f, 1.0f, 0.34f);
                for (int b = 0; b < world.Naval.JetstreamCount; b++)
                {
                    unsafe
                    {
                        ref var jb = ref world.Naval.Jetstreams[b];
                        if (jb.Active == 0 || jb.WaypointCount < 2) continue;
                        int cnt = jb.WaypointCount;
                        for (int k = 0; k < cnt; k++)
                        {
                            int next = (k + 1) % cnt;
                            var a = new Vector2(jb.WaypointX[k] * 20f, jb.WaypointY[k] * 20f);
                            var c = new Vector2(jb.WaypointX[next] * 20f, jb.WaypointY[next] * 20f);
                            DrawDashedSegment(a, c, jetCol, 3.0f);
                        }
                    }
                }
            }

            // 5. Sea Mines, Sonar Buoys, Offshore Spires & Multi-Modal Convoys
            int viewerAlly = _owner.ViewerAlliance;
            for (int m = 0; m < world.Naval.SeaMineCount; m++)
            {
                ref readonly var mn = ref world.Naval.SeaMines[m];
                if (mn.Active == 0) continue;
                if (mn.WorldX < minWx || mn.WorldX > maxWx || mn.WorldY < minWy || mn.WorldY > maxWy) continue;
                if (mn.Alliance != viewerAlly && !world.Naval.IsPositionRevealedBySonar(viewerAlly, mn.WorldX, mn.WorldY)) continue;
                DrawCircle(new Vector2(mn.WorldX, mn.WorldY), 5f, new Color(0.22f, 0.90f, 1.0f, 0.9f));
                DrawArc(new Vector2(mn.WorldX, mn.WorldY), 8f, 0f, Mathf.Tau, 10, new Color(1f, 0.35f, 0.3f, 0.55f), 1.2f);
            }

            for (int b = 0; b < world.Naval.SonarBuoyCount; b++)
            {
                ref readonly var sb = ref world.Naval.SonarBuoys[b];
                if (sb.Active == 0) continue;
                if (sb.WorldX < minWx || sb.WorldX > maxWx || sb.WorldY < minWy || sb.WorldY > maxWy) continue;
                DrawArc(new Vector2(sb.WorldX, sb.WorldY), sb.RevealRadiusPx, 0f, Mathf.Tau, 40, new Color(0.30f, 0.95f, 0.85f, 0.20f), 1.4f);
                DrawCircle(new Vector2(sb.WorldX, sb.WorldY), 6f, new Color(0.30f, 0.95f, 0.85f, 0.92f));
            }

            for (int r = 0; r < world.Colony.RouteCount; r++)
            {
                ref readonly SupplyRouteSlot rt = ref world.Colony.Routes[r];
                if (rt.Active == 0 || rt.ConvoyAlive == 0 || rt.Mode == SupplyRouteMode.Road) continue;
                if (rt.ConvoyX < minWx || rt.ConvoyX > maxWx || rt.ConvoyY < minWy || rt.ConvoyY > maxWy) continue;
                Color col = rt.Mode switch
                {
                    SupplyRouteMode.Rail => new Color(0.35f, 0.88f, 1.0f, 0.95f),
                    SupplyRouteMode.MultiModalSea => new Color(0.95f, 0.78f, 0.30f, 0.95f),
                    _ => new Color(0.92f, 0.96f, 1.0f, 0.95f)
                };
                DrawRect(new Rect2(rt.ConvoyX - 8f, rt.ConvoyY - 6f, 16f, 12f), col, filled: true);
                DrawRect(new Rect2(rt.ConvoyX - 9f, rt.ConvoyY - 7f, 18f, 14f), new Color(0.1f, 0.1f, 0.12f, 0.9f), filled: false, width: 1.2f);
            }
        }
    }
}
