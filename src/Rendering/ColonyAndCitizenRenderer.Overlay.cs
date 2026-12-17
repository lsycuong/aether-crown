using System;
using Godot;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.Rendering;

public sealed partial class ColonyAndCitizenRenderer
{
    private sealed partial class RouteLinesNode : Node2D
    {
        private readonly ColonyAndCitizenRenderer _owner;
        public RouteLinesNode(ColonyAndCitizenRenderer owner) => _owner = owner;

        public override void _Draw()
        {
            if (_owner._world == null) return;
            ColonySimulationSystem col = _owner._world.Colony;
            DrawProtectiveFormationWards(col.Settlements);
            DrawRoKUpgradeBars(col.Settlements);

            int selCit = _owner.SelectedCitizenIdx;
            if (!_owner.SkipRealmActors && (uint)selCit < (uint)col.VisualCitizenCount && col.Citizens[selCit].Alive != 0)
            {
                ref readonly var cu = ref col.Citizens[selCit];
                DrawArc(new Vector2(cu.PosX, cu.PosY + 2f), 11f, 0f, MathF.Tau, 24, new Color(0.28f, 0.96f, 0.56f, 0.92f), 2f);
            }

            SettlementStore ss = col.Settlements;
            int selBld = _owner.SelectedColonyBuildingIdx;
            if ((uint)selBld < (uint)ss.BuildingCount && ss.Buildings[selBld].Active != 0)
            {
                ref readonly var b = ref ss.Buildings[selBld];
                SettlementTier tier = (uint)b.SettlementId < SettlementStore.MaxSettlements ? ss.Tier[b.SettlementId] : SettlementTier.HamletT1;
                SettlementStore.GetVisualHitBounds(b.Kind, tier, out float hw, out float topH, out float botH);
                float rad = MathF.Max(hw, (topH + botH) * 0.42f);
                var center = new Vector2(b.PosX, b.PosY);
                DrawArc(center, rad + 4f, 0f, MathF.Tau, 32, new Color(1.0f, 0.86f, 0.25f, 0.95f), 2.5f);
                DrawArc(center, rad + 1f, 0f, MathF.Tau, 32, new Color(0.32f, 0.95f, 0.85f, 0.65f), 1.4f);

                if (b.Kind == ColonyBuildingKind.SettlementHall && (uint)b.SettlementId < SettlementStore.MaxSettlements)
                {
                    float supR = SettlementStore.GetSupplyRadiusPx(tier);
                    DrawArc(center, supR, 0f, MathF.Tau, 56, new Color(0.95f, 0.84f, 0.36f, 0.28f), 1.5f);
                }
            }

            if (_owner.ObjectiveStep > 0 && _owner.ObjectiveTargetWorldPos.X > 0f)
            {
                Vector2 tp = _owner.ObjectiveTargetWorldPos;
                float pulse = 0.5f + 0.5f * MathF.Sin((float)Time.GetTicksMsec() * 0.006f);
                float rad = 46f + pulse * 8f;
                Color gold = new(1.0f, 0.88f, 0.28f, 0.48f + pulse * 0.42f);
                DrawArc(tp, rad, 0f, MathF.Tau, 36, gold, 2.4f);
                float tipY = tp.Y - 64f - pulse * 7f;
                DrawLine(new Vector2(tp.X - 9f, tipY - 11f), new Vector2(tp.X, tipY), gold, 3.0f);
                DrawLine(new Vector2(tp.X + 9f, tipY - 11f), new Vector2(tp.X, tipY), gold, 3.0f);
                DrawLine(new Vector2(tp.X, tipY - 22f), new Vector2(tp.X, tipY), gold, 2.6f);
            }

            if (_owner.GhostColonyKind >= 0)
            {
                var gKind = (ColonyBuildingKind)_owner.GhostColonyKind;
                Vector2 gp = _owner.GhostColonyWorldPos;
                bool ok = _owner.GhostColonyValid;
                Color gCol = ok ? new Color(0.25f, 1.0f, 0.45f, 0.85f) : new Color(1.0f, 0.28f, 0.28f, 0.85f);
                Color gFill = ok ? new Color(0.20f, 0.90f, 0.40f, 0.20f) : new Color(0.95f, 0.22f, 0.22f, 0.24f);
                SettlementStore.GetBuildingFootprint(gKind, SettlementTier.HamletT1, out float ghw, out float ghh, out _);
                if (ghw <= 1f) { ghw = 28f; ghh = 22f; }
                var box = new Rect2(gp.X - ghw, gp.Y - ghh, ghw * 2f, ghh * 2f);
                DrawRect(box, gFill, filled: true);
                DrawRect(box, gCol, filled: false, width: 2.0f);
                DrawArc(gp, MathF.Max(ghw, ghh) + 8f, 0f, MathF.Tau, 28, gCol, 1.8f);

                int gSid = _owner.GhostColonySid;
                if (gKind == ColonyBuildingKind.WardBanner)
                {
                    float wHalf = SettlementStore.GetWardBannerHalfExtentPx(1);
                    var wRect = new Rect2(gp.X - wHalf, gp.Y - wHalf, wHalf * 2f, wHalf * 2f);
                    Color wCol = ok ? new Color(0.54f, 0.88f, 0.84f, 0.45f) : new Color(0.95f, 0.35f, 0.30f, 0.45f);
                    DrawRect(wRect, new Color(wCol.R, wCol.G, wCol.B, 0.06f), filled: true);
                    DrawRect(wRect, wCol, filled: false, width: 1.5f);
                }
                else if (gKind != ColonyBuildingKind.SettlementHall && (uint)gSid < SettlementStore.MaxSettlements && ss.Active[gSid])
                {
                    float maxR = SettlementStore.GetSupplyRadiusPx(ss.Tier[gSid]) + 80f;
                    DrawArc(new Vector2(ss.PosX[gSid], ss.PosY[gSid]), maxR, 0f, MathF.Tau, 56, new Color(0.45f, 0.92f, 1.0f, 0.30f), 1.4f);
                }
            }

            if (!_owner.ShowLogisticsLines) return;
            for (int i = 0; i < col.RouteCount; i++)
            {
                ref readonly var r = ref col.Routes[i];
                if (r.Active == 0) continue;
                Vector2 a = new(ss.PosX[r.SourceSettlementId], ss.PosY[r.SourceSettlementId]);
                Vector2 b = new(ss.PosX[r.DestSettlementId], ss.PosY[r.DestSettlementId]);
                bool susp = (r.Flags & SupplyRouteFlags.Suspended) != 0;
                Color lineCol = susp
                    ? new Color(0.92f, 0.25f, 0.22f, 0.55f)
                    : (r.ResourceKind == ColonyResourceKind.Rations
                        ? new Color(0.45f, 0.88f, 0.45f, 0.42f)
                        : new Color(0.92f, 0.78f, 0.35f, 0.42f));
                DrawDashedLine(a, b, lineCol, 2.5f, 10f);
            }
        }
    }
}
