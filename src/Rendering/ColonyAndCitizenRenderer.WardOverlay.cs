using System;
using Godot;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.Rendering;

public sealed partial class ColonyAndCitizenRenderer
{
    public bool ShowProtectiveWards { get; set; } = true;

    private sealed partial class RouteLinesNode
    {
        private readonly WardSquareRect[] _wardRectBuf = new WardSquareRect[96];
        private readonly WardSquareRect[] _teamRectBuf = new WardSquareRect[48];
        private readonly WardFillSpan[] _fillSpanBuf = new WardFillSpan[512];
        private readonly WardPerimeterEdge[] _edgeBuf = new WardPerimeterEdge[512];
        private readonly byte[] _seenTeams = new byte[32];

        private void DrawProtectiveFormationWards(SettlementStore ss)
        {
            if (!_owner.ShowProtectiveWards || ss.BuildingCount == 0) return;

            int total = ss.CollectActiveWardRects(_wardRectBuf);
            if (total == 0) return;

            // Collect unique team IDs present (0-alloc)
            int teamCount = 0;
            for (int i = 0; i < total; i++)
            {
                byte tid = _wardRectBuf[i].TeamId;
                bool exists = false;
                for (int k = 0; k < teamCount; k++)
                {
                    if (_seenTeams[k] == tid) { exists = true; break; }
                }
                if (!exists && teamCount < _seenTeams.Length)
                    _seenTeams[teamCount++] = tid;
            }

            float pulse = 0.5f + 0.5f * MathF.Sin((float)Time.GetTicksMsec() * 0.0018f);
            bool includeGhostWard = _owner.GhostColonyKind == (int)ColonyBuildingKind.WardBanner && _owner.GhostColonyValid;
            byte ghostTeam = includeGhostWard && (uint)_owner.GhostColonySid < SettlementStore.MaxSettlements
                ? ss.OwnerTeam[_owner.GhostColonySid]
                : (byte)255;

            for (int t = 0; t < teamCount; t++)
            {
                byte teamId = _seenTeams[t];
                int n = 0;
                for (int i = 0; i < total && n < _teamRectBuf.Length; i++)
                {
                    if (_wardRectBuf[i].TeamId == teamId)
                        _teamRectBuf[n++] = _wardRectBuf[i];
                }

                // Live merge preview when placing a Ward Banner next to existing wards of this team!
                if (includeGhostWard && teamId == ghostTeam && n < _teamRectBuf.Length)
                {
                    float gh = SettlementStore.GetWardBannerHalfExtentPx(1);
                    Vector2 gp = _owner.GhostColonyWorldPos;
                    _teamRectBuf[n++] = new WardSquareRect
                    {
                        MinX = gp.X - gh,
                        MinY = gp.Y - gh,
                        MaxX = gp.X + gh,
                        MaxY = gp.Y + gh,
                        TeamId = teamId,
                        Level = 1,
                        IsMainHall = 0,
                        BuildingIdx = -1
                    };
                }

                if (n == 0) continue;

                SettlementStore.BuildMergedWardUnion(
                    _teamRectBuf.AsSpan(0, n),
                    _fillSpanBuf, out int fillCount,
                    _edgeBuf, out int edgeCount,
                    SettlementStore.WardEdgeSnapMergePx);

                bool isFriendly = _owner._world == null || _owner._world.Economy.GetTeam(teamId).Alliance == _owner.ViewerAlliance;

                // Subtle, airy, non-cluttered formation palette (pale celestial jade for friendly, soft warm amber for rival)
                Color fillCol = isFriendly
                    ? new Color(0.56f, 0.86f, 0.82f, 0.042f)
                    : new Color(0.84f, 0.56f, 0.46f, 0.038f);
                Color softGlowCol = isFriendly
                    ? new Color(0.58f, 0.88f, 0.84f, 0.09f + pulse * 0.03f)
                    : new Color(0.86f, 0.54f, 0.44f, 0.08f + pulse * 0.03f);
                Color mainBorderCol = isFriendly
                    ? new Color(0.68f, 0.92f, 0.86f, 0.30f + pulse * 0.06f)
                    : new Color(0.90f, 0.62f, 0.50f, 0.28f + pulse * 0.05f);
                Color innerRuneDashCol = isFriendly
                    ? new Color(0.86f, 0.92f, 0.72f, 0.16f + pulse * 0.04f)
                    : new Color(0.92f, 0.74f, 0.56f, 0.14f + pulse * 0.03f);
                Color cornerGlyphCol = isFriendly
                    ? new Color(0.84f, 0.95f, 0.86f, 0.40f + pulse * 0.08f)
                    : new Color(0.92f, 0.68f, 0.54f, 0.36f + pulse * 0.06f);

                // 1. Disjoint single-pass subtle ground veil (zero alpha seam where squares overlap!)
                for (int f = 0; f < fillCount; f++)
                {
                    ref readonly var sp = ref _fillSpanBuf[f];
                    DrawRect(new Rect2(sp.MinX, sp.MinY, sp.MaxX - sp.MinX, sp.MaxY - sp.MinY), fillCol, filled: true);
                }

                // 2. Clean merged outer perimeter edges ONLY (all shared inner walls eliminated!)
                for (int e = 0; e < edgeCount; e++)
                {
                    ref readonly var ed = ref _edgeBuf[e];
                    Vector2 p0 = new(ed.X0, ed.Y0);
                    Vector2 p1 = new(ed.X1, ed.Y1);

                    // Soft diffused backing band + crisp subtle border hairline
                    DrawLine(p0, p1, softGlowCol, 4.0f);
                    DrawLine(p0, p1, mainBorderCol, 1.5f);

                    // Subtle inset formation rune dash (4px inward from outer edge)
                    if (ed.IsHorizontal != 0)
                    {
                        float inY = ed.NormalSign == 0 ? ed.Y0 + 4.5f : ed.Y0 - 4.5f;
                        if (ed.X1 - ed.X0 > 18f)
                            DrawDashedLine(new Vector2(ed.X0 + 5f, inY), new Vector2(ed.X1 - 5f, inY), innerRuneDashCol, 1.0f, 8f);
                    }
                    else
                    {
                        float inX = ed.NormalSign == 0 ? ed.X0 + 4.5f : ed.X0 - 4.5f;
                        if (ed.Y1 - ed.Y0 > 18f)
                            DrawDashedLine(new Vector2(inX, ed.Y0 + 5f), new Vector2(inX, ed.Y1 - 5f), innerRuneDashCol, 1.0f, 8f);
                    }

                    // Small refined corner rune nodes at outer vertices
                    DrawRect(new Rect2(p0.X - 2f, p0.Y - 2f, 4f, 4f), cornerGlyphCol, filled: true);
                    DrawRect(new Rect2(p1.X - 2f, p1.Y - 2f, 4f, 4f), cornerGlyphCol, filled: true);
                }
            }
        }

        private void DrawRoKUpgradeBars(SettlementStore ss)
        {
            for (int i = 0; i < ss.BuildingCount; i++)
            {
                ref readonly var b = ref ss.Buildings[i];
                if (b.Active == 0 || b.IsUpgrading == 0 || b.UpgradeDurationSec <= 0.01f) continue;

                float pct = Math.Clamp(1f - b.UpgradeRemainingSec / b.UpgradeDurationSec, 0f, 1f);
                float barW = b.Kind == ColonyBuildingKind.SettlementHall ? 76f : 56f;
                float barH = 7f;
                float offY = b.Kind == ColonyBuildingKind.SettlementHall ? -94f : -66f;
                float bx = b.PosX - barW * 0.5f;
                float by = b.PosY + offY;

                DrawRect(new Rect2(bx - 1.5f, by - 1.5f, barW + 3f, barH + 3f), new Color(0.09f, 0.08f, 0.10f, 0.88f), filled: true);
                DrawRect(new Rect2(bx, by, barW, barH), new Color(0.20f, 0.17f, 0.22f, 0.90f), filled: true);
                DrawRect(new Rect2(bx, by, barW * pct, barH), new Color(0.91f, 0.72f, 0.26f, 0.96f), filled: true);
                DrawRect(new Rect2(bx, by, barW, barH), new Color(0.95f, 0.88f, 0.65f, 0.55f), filled: false, width: 1.0f);
            }
        }
    }
}
