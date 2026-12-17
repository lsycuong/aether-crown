using System;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Command;

namespace AetherCrown.Rendering.Realm2D;

public sealed partial class UnifiedYSortRenderer
{
    private const int MaxSparseLabels = 96;

    private struct SparseActorLabel
    {
        public float X;
        public float Y;
        public byte Level;
        public byte IsCommander;
        public int TeamId;
        public int CmdIdx;
    }

    private static readonly string[] s_levelTags = BuildLevelTags();
    private readonly SparseActorLabel[] _labels = new SparseActorLabel[MaxSparseLabels];
    private int _labelCount;
    private bool _hadLabelsLastFrame;

    private static string[] BuildLevelTags()
    {
        var arr = new string[ActorProfileData.MaxLevel + 1];
        for (int i = 0; i < arr.Length; i++)
            arr[i] = $"[Lv.{i}]";
        return arr;
    }

    private void PushSparseLabel(float x, float y, byte level, int teamId, bool isCommander, int cmdIdx)
    {
        if (_labelCount >= MaxSparseLabels) return;
        _labels[_labelCount++] = new SparseActorLabel
        {
            X = x,
            Y = y,
            Level = level > ActorProfileData.MaxLevel ? ActorProfileData.MaxLevel : level,
            IsCommander = isCommander ? (byte)1 : (byte)0,
            TeamId = teamId,
            CmdIdx = cmdIdx
        };
    }

    private void FlushEmittedQuads(ReadOnlySpan<RealmQuadEmit> quads, int qn, ref int shadowCount, ref int mainCount)
    {
        for (int q = 0; q < qn; q++)
        {
            ref readonly RealmQuadEmit it = ref quads[q];
            float cx = it.DestX + it.Width * 0.5f;
            float cy = it.DestY + it.Height * 0.5f;
            RealmSpriteAtlas.PackCustomUv(it.AtlasPage, it.U0, it.V0, it.Du, it.Dv,
                it.FlipX != 0, it.HitFlash != 0,
                out float c0, out float c1, out float c2, out float c3);

            if (it.LayerGroup == (byte)RealmQuadLayer.Shadow)
            {
                if (shadowCount >= MaxShadowCapacity) continue;
                GrowIfNeeded(_shadowMesh, ref _shadowBuf, shadowCount + 1, MaxShadowCapacity);
                WriteSpriteQuad(_shadowBuf, shadowCount++, cx, cy, it.Width, it.Height,
                    it.TintR, it.TintG, it.TintB, it.Alpha, c0, c1, c2, c3);
            }
            else
            {
                if (mainCount >= MaxMainCapacity) continue;
                GrowIfNeeded(_mainMesh, ref _mainBuf, mainCount + 1, MaxMainCapacity);
                WriteSpriteQuad(_mainBuf, mainCount++, cx, cy, it.Width, it.Height,
                    it.TintR, it.TintG, it.TintB, it.Alpha, c0, c1, c2, c3);
            }
        }
    }

    private void PushTeamRing(int teamId, float x, float y, bool isCommander, bool isSelected, ref int ringCount)
    {
        if (!isSelected) return;
        _ = teamId;
        GrowIfNeeded(_teamRingMesh, ref _teamRingBuf, ringCount + 1, MaxTeamRingCapacity);
        float w = isCommander ? 26f : 20f;
        float h = isCommander ? 13f : 10f;
        WriteSpriteQuad(_teamRingBuf, ringCount++, x, y - 1f, w, h, 0.24f, 0.96f, 0.42f, 0.92f, 2f, 0.18f, 0f, 0f);
    }

    private bool IsEnemyHiddenByFog(
        int teamId, float x, float y,
        byte[]? fogGrid, int fogW, int fogH, float invTw, float invTh)
    {
        int ally = (uint)teamId < EconomyAndBuildSystem.MaxTeams
            ? _teamAlliances[teamId]
            : _world!.Economy.GetTeam(teamId).Alliance;
        if (ally == ViewerAlliance) return false;

        int ftx = Math.Clamp((int)(x * invTw), 0, fogW - 1);
        int fty = Math.Clamp((int)(y * invTh), 0, fogH - 1);
        byte st = fogGrid != null ? fogGrid[fty * fogW + ftx] : _world!.Fog.GetTileState(ViewerAlliance, ftx, fty);
        return st != FogOfWarSystem.StateVisible;
    }

    private int FindCommanderIndex(int unitSlot)
    {
        if (_world == null) return -1;
        CommanderStore cs = _world.Commanders.Store;
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            if (cs.Commanders[i].Active != 0 && cs.Commanders[i].UnitSlot == unitSlot)
                return i;
        }
        return -1;
    }

    private void ClearMeshes()
    {
        VisibleEntityCount = 0;
        if (_shadowMesh != null) _shadowMesh.VisibleInstanceCount = 0;
        if (_teamRingMesh != null) _teamRingMesh.VisibleInstanceCount = 0;
        if (_mainMesh != null) _mainMesh.VisibleInstanceCount = 0;
        ClearWorldOverlays();
        if (_hadLabelsLastFrame)
        {
            _labelCount = 0;
            _hadLabelsLastFrame = false;
            _labelNode?.QueueRedraw();
        }
    }

    private static void ApplyAtlasToMaterial(ShaderMaterial? mat, MultiMeshInstance2D node, RealmSpriteAtlas atlas)
    {
        if (mat == null) return;
        mat.SetShaderParameter("atlas_page_size", (float)RealmSpriteAtlas.PageSize);
        if (atlas.AtlasTextureArray != null)
        {
            mat.SetShaderParameter("use_atlas_array", true);
            mat.SetShaderParameter("realm_atlas_array", atlas.AtlasTextureArray);
        }
        else if (atlas.FallbackPage0Texture != null)
        {
            mat.SetShaderParameter("use_atlas_array", false);
            node.Texture = atlas.FallbackPage0Texture;
        }
    }

    private static void GrowIfNeeded(MultiMesh mesh, ref float[] buf, int needed, int maxCap)
    {
        if (needed <= mesh.InstanceCount && buf.Length >= needed * Stride) return;
        int nextCap = Math.Max(1, mesh.InstanceCount);
        while (nextCap < needed && nextCap < maxCap) nextCap = Math.Min(maxCap, nextCap * 2);
        if (buf.Length < nextCap * Stride) Array.Resize(ref buf, nextCap * Stride);
        if (mesh.InstanceCount < nextCap) mesh.InstanceCount = nextCap;
    }

    private void FlushMultiMesh(MultiMesh mesh, ref float[] buf, int visibleCount, int minCap, int maxCap)
    {
        GrowIfNeeded(mesh, ref buf, visibleCount, maxCap);
        if (mesh.InstanceCount > minCap && visibleCount <= (mesh.InstanceCount >> 2) && (_lowUsageFrames % 90) == 89)
        {
            int nextCap = minCap;
            while (nextCap < visibleCount) nextCap *= 2;
            if (nextCap < mesh.InstanceCount)
            {
                var shrunk = new float[nextCap * Stride];
                if (visibleCount > 0) Array.Copy(buf, shrunk, visibleCount * Stride);
                buf = shrunk;
                mesh.InstanceCount = nextCap;
            }
        }
        mesh.VisibleInstanceCount = visibleCount;
        if (visibleCount > 0)
            RenderingServer.MultimeshSetBuffer(mesh.GetRid(), buf);
    }

    private static void WriteSpriteQuad(
        float[] buf, int index,
        float cx, float cy, float w, float h,
        float r, float g, float b, float a,
        float c0, float c1, float c2, float c3)
    {
        int off = index * Stride;
        buf[off + 0] = w;  buf[off + 1] = 0f; buf[off + 2] = 0f; buf[off + 3] = cx;
        buf[off + 4] = 0f; buf[off + 5] = h;  buf[off + 6] = 0f; buf[off + 7] = cy;
        buf[off + 8] = r;  buf[off + 9] = g;  buf[off + 10] = b; buf[off + 11] = a;
        buf[off + 12] = c0; buf[off + 13] = c1; buf[off + 14] = c2; buf[off + 15] = c3;
    }

    private sealed partial class ActorLabelOverlayNode : Node2D
    {
        private readonly UnifiedYSortRenderer _owner;
        private Font? _font;

        public ActorLabelOverlayNode(UnifiedYSortRenderer owner) => _owner = owner;

        public override void _Ready()
        {
            _font = ThemeDB.FallbackFont;
        }

        public override void _Draw()
        {
            Font? font = _font ?? ThemeDB.FallbackFont;
            if (font == null || (_owner._labelCount <= 0 && !_owner.HasWorldOverlays)) return;

            var shadowCol = new Color(0f, 0f, 0f, 0.85f);
            _owner.DrawWorldEntityOverlays(this, font, shadowCol);
            for (int i = 0; i < _owner._labelCount; i++)
            {
                ref readonly SparseActorLabel lb = ref _owner._labels[i];
                string text = s_levelTags[lb.Level];
                RwColorRgb tc = RwTeamColors.GetColor(lb.TeamId);
                var col = lb.IsCommander != 0
                    ? new Color(1.0f, 0.90f, 0.36f, 0.96f)
                    : new Color(
                        MathF.Min(1f, tc.R / 255f * 0.55f + 0.45f),
                        MathF.Min(1f, tc.G / 255f * 0.55f + 0.45f),
                        MathF.Min(1f, tc.B / 255f * 0.55f + 0.45f),
                        0.95f);

                const float boxW = 90f;
                var pos = new Vector2(lb.X - boxW * 0.5f, lb.Y);
                DrawString(font, pos + new Vector2(1f, 1f), text, HorizontalAlignment.Center, boxW, 9, shadowCol);
                DrawString(font, pos, text, HorizontalAlignment.Center, boxW, 9, col);
            }
        }
    }
}
