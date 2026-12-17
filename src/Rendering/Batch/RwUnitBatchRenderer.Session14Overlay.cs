using System;
using Godot;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Mercenaries;
using AetherCrown.SimCore.Trade;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private sealed partial class SelectionOverlayNode
    {
        private static readonly string[] RomanTiers = { "I", "II", "III", "IV", "V" };

        private void DrawSession14Overlays(SimWorld world)
        {
            RwTmxMap? map = world.CurrentMap;
            if (map == null) return;

            Vector2 camPos = _owner._camera?.Position ?? new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f);
            float zoom = MathF.Max(0.15f, _owner._camera?.Zoom.X ?? 1f);
            Vector2 vpSize = _owner._camera?.GetViewportRect().Size ?? new Vector2(1280f, 720f);
            float halfW = (vpSize.X / zoom) * 0.55f + 100f;
            float halfH = (vpSize.Y / zoom) * 0.55f + 100f;
            float minWx = camPos.X - halfW, maxWx = camPos.X + halfW;
            float minWy = camPos.Y - halfH, maxWy = camPos.Y + halfH;
            float nowSec = Time.GetTicksMsec() * 0.001f;
            Font? font = ThemeDB.FallbackFont;

            // 1. Commercial & Smuggling Trade Caravans
            var ss = world.Colony.Settlements;
            for (int i = 0; i < TradeAndMarketSystem.MaxTradeRoutes; i++)
            {
                ref readonly var r = ref world.Trade.TradeRoutes[i];
                if (r.Active == 0) continue;

                float wx = r.WorldX, wy = r.WorldY;
                if ((uint)r.SourceSettlementId < (uint)ss.SettlementCount && (uint)r.DestSettlementId < (uint)ss.SettlementCount)
                {
                    var p0 = new Vector2(ss.PosX[r.SourceSettlementId], ss.PosY[r.SourceSettlementId]);
                    var p1 = new Vector2(ss.PosX[r.DestSettlementId], ss.PosY[r.DestSettlementId]);
                    bool smuggle = (r.Flags & 1) != 0;
                    bool lend = (r.Flags & 2) != 0;
                    Color routeCol = smuggle
                        ? new Color(0.78f, 0.32f, 0.96f, 0.42f)
                        : (lend ? new Color(0.30f, 0.90f, 1.0f, 0.42f) : new Color(0.95f, 0.82f, 0.25f, 0.36f));
                    DrawDashedSegment(p0, p1, routeCol, 1.4f);
                }

                if (wx < minWx || wx > maxWx || wy < minWy || wy > maxWy) continue;
                bool isSmug = (r.Flags & 1) != 0;
                bool suspended = (r.Flags & 8) != 0;
                Color cartCol = suspended
                    ? new Color(0.95f, 0.28f, 0.25f, 0.9f)
                    : (isSmug ? new Color(0.84f, 0.40f, 1.0f, 0.95f) : new Color(1.0f, 0.86f, 0.28f, 0.95f));
                var c = new Vector2(wx, wy);
                DrawRect(new Rect2(wx - 7f, wy - 5f, 14f, 10f), new Color(0.08f, 0.08f, 0.12f, 0.88f), filled: true);
                DrawRect(new Rect2(wx - 7f, wy - 5f, 14f, 10f), cartCol, filled: false, width: 1.6f);
                DrawCircle(c + new Vector2(-4f, 5f), 2.2f, cartCol);
                DrawCircle(c + new Vector2(4f, 5f), 2.2f, cartCol);
                if (font != null)
                {
                    string lbl = suspended ? "BLK" : (r.RefinedId != RefinedGoodId.None ? "REF" : (isSmug ? "SMG" : "TRD"));
                    DrawString(font, new Vector2(wx - 10f, wy - 8f), lbl, HorizontalAlignment.Left, -1, 9, cartCol);
                }
            }

            // 2. Active Nemesis Warlords & KneelingDuel rings
            UnitStore store = world.Store;
            for (int i = 0; i < MercenaryAndNemesisSystem.MaxNemeses; i++)
            {
                ref readonly var nem = ref world.Mercenaries.Nemeses[i];
                if (nem.State != NemesisLifecycleState.Active && nem.State != NemesisLifecycleState.KneelingDuel)
                    continue;
                int us = nem.UnitSlot;
                if ((uint)us >= UnitStore.Capacity || (store.Flags[us] & UnitFlags.Active) == 0)
                    continue;

                float ux = store.PosX[us], uy = store.PosY[us];
                if (ux < minWx || ux > maxWx || uy < minWy || uy > maxWy) continue;

                byte tier = nem.Tier;
                float pulse = 0.65f + 0.35f * MathF.Sin(nowSec * 4.5f + i);
                Color ringCol = nem.State == NemesisLifecycleState.KneelingDuel
                    ? new Color(1.0f, 0.86f, 0.20f, 0.95f)
                    : (tier >= 4 ? new Color(1.0f, 0.24f, 0.38f, 0.85f * pulse) : new Color(0.95f, 0.45f, 0.20f, 0.78f * pulse));
                var center = new Vector2(ux, uy);
                float rad = MathF.Max(22f, store.Radius[us] + 8f + tier * 2f);
                DrawArc(center, rad, 0f, Mathf.Tau, 28, ringCol, nem.State == NemesisLifecycleState.KneelingDuel ? 2.6f : 1.8f);

                if (font != null)
                {
                    string tStr = RomanTiers[Math.Clamp(tier - 1, 0, 4)];
                    string tag = nem.State == NemesisLifecycleState.KneelingDuel ? $"DUEL T-{tStr}!" : $"NEM T-{tStr}";
                    DrawString(font, new Vector2(ux - 20f, uy - rad - 4f), tag, HorizontalAlignment.Left, -1, 10, ringCol);
                }
            }

            // 3. Hired Mercenary Banner Anchors (compact badge)
            for (int i = 0; i < MercenaryAndNemesisSystem.MaxHiredSlots; i++)
            {
                ref readonly var hm = ref world.Mercenaries.HiredSlots[i];
                if (hm.Active == 0) continue;
                int ls = hm.LeadUnitSlot;
                if ((uint)ls >= UnitStore.Capacity || (store.Flags[ls] & UnitFlags.Active) == 0) continue;
                float ux = store.PosX[ls], uy = store.PosY[ls];
                if (ux < minWx || ux > maxWx || uy < minWy || uy > maxWy) continue;
                DrawArc(new Vector2(ux, uy), MathF.Max(18f, store.Radius[ls] + 5f), 0f, Mathf.Tau, 20, new Color(0.32f, 0.92f, 1.0f, 0.65f), 1.4f);
            }
        }
    }
}
