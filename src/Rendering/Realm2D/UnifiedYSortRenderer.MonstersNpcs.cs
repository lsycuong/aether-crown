using System;
using Godot;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.Rendering.Realm2D;

public sealed partial class UnifiedYSortRenderer
{
    private const int MaxWorldHpBars = 256;
    private const int MaxNpcOverlays = 128;
    private const int MaxCarcassOverlays = 256;

    private struct WorldMonsterHpOverlay
    {
        public float X;
        public float Y;
        public float Width;
        public float Ratio;
        public byte IsBoss;
        public string Label;
    }

    private struct WorldNpcOverlay
    {
        public float X;
        public float Y;
        public string Name;
        public NpcQuestStatus Badge;
    }

    private struct WorldCarcassBarOverlay
    {
        public float X;
        public float Y;
        public float Width;
        public float Ratio;
        public byte IsBones;
    }

    private readonly RealmWorldEntityPainter _worldEntityPainter = new();
    private readonly WorldMonsterHpOverlay[] _worldHpBars = new WorldMonsterHpOverlay[MaxWorldHpBars];
    private readonly WorldNpcOverlay[] _npcOverlays = new WorldNpcOverlay[MaxNpcOverlays];
    private readonly WorldCarcassBarOverlay[] _carcassOverlays = new WorldCarcassBarOverlay[MaxCarcassOverlays];
    private int _worldHpBarCount;
    private int _npcOverlayCount;
    private int _carcassOverlayCount;

    public RealmWorldEntityPainter WorldEntityPainter => _worldEntityPainter;

    private void BindWorldEntityPainter(RealmMasterCatalog catalog, RealmSpriteAtlas atlas)
    {
        _worldEntityPainter.BindFromAtlas(
            catalog,
            atlas.Packer,
            path => atlas.ResolveHandle(path, isWorldDomain: true),
            _actorCache.ShadowHandle);
    }

    private void ClearWorldOverlays()
    {
        _worldHpBarCount = 0;
        _npcOverlayCount = 0;
        _carcassOverlayCount = 0;
    }

    private bool HasWorldOverlays => _worldHpBarCount > 0 || _npcOverlayCount > 0 || _carcassOverlayCount > 0;

    private void CollectWorldMonstersAndNpcsForYSort(
        bool fogCheck,
        byte[]? fogGrid,
        int fogW,
        int fogH,
        float invTw,
        float invTh,
        float minX,
        float maxX,
        float minY,
        float maxY,
        float camZoom,
        ref int entityCount)
    {
        _worldHpBarCount = 0;
        _npcOverlayCount = 0;
        _carcassOverlayCount = 0;
        if (_world == null || ViewArenaId != 0 || !_worldEntityPainter.IsBound)
            return;

        WorldEcologySystem we = _world.WorldEcology;
        WorldMonsterStore ms = we.Monsters;
        bool drawBars = camZoom >= 0.45f;

        // 1. WorldMonsters & WorldBosses
        int mCount = ms.ActiveCount;
        for (int i = 0; i < mCount && entityCount < MaxSortEntities; i++)
        {
            int s = ms.ActiveSlots[i];
            if (ms.Active[s] == 0 || ms.State[s] == MonsterState.Dead) continue;

            float mx = ms.PosX[s];
            float my = ms.PosY[s];
            if (mx < minX || mx > maxX || my < minY || my > maxY) continue;
            if (fogCheck && IsEnemyHiddenByFog(WorldMonsterStore.AbyssalTeamId, mx, my, fogGrid, fogW, fogH, invTw, invTh))
                continue;

            _sortKeys[entityCount] = RealmActorPainter.PackYSortKey(my, UnifiedYSortEntityKind.WorldMonster, entityCount);
            _sortRefs[entityCount] = ((int)UnifiedYSortEntityKind.WorldMonster << KindShift) | s;
            entityCount++;

            if (drawBars && _worldHpBarCount < MaxWorldHpBars)
            {
                bool isBoss = ms.IsBoss[s] != 0;
                double maxHp = ms.MaxHp[s];
                double curHp = ms.Hp[s];
                if (isBoss || curHp < maxHp)
                {
                    float ratio = (float)Math.Clamp(maxHp > 0.0 ? curHp / maxHp : 0.0, 0.0, 1.0);
                    float fh = Math.Max(20f, ms.FrameHeight[s]);
                    MonsterTemplate? tpl = _catalog?.GetMonster(ms.TemplateId[s]);
                    _worldHpBars[_worldHpBarCount++] = new WorldMonsterHpOverlay
                    {
                        X = mx,
                        Y = my + ms.KnockZ[s] - fh - 7f,
                        Width = isBoss ? 44f : 30f,
                        Ratio = ratio,
                        IsBoss = isBoss ? (byte)1 : (byte)0,
                        Label = isBoss ? (tpl?.Name ?? $"Boss Lv.{ms.Level[s]}") : string.Empty
                    };
                }
            }
        }

        // 2. WorldNpcs
        WorldNpcStore npcs = we.Npcs;
        int nCount = npcs.ActiveCount;
        bool drawNpcLabels = camZoom >= 0.65f;
        for (int i = 0; i < nCount && entityCount < MaxSortEntities; i++)
        {
            int s = npcs.ActiveSlots[i];
            if (npcs.Active[s] == 0) continue;

            float nx = npcs.PosX[s];
            float ny = npcs.PosY[s];
            if (nx < minX || nx > maxX || ny < minY || ny > maxY) continue;

            _sortKeys[entityCount] = RealmActorPainter.PackYSortKey(ny, UnifiedYSortEntityKind.WorldNpc, entityCount);
            _sortRefs[entityCount] = ((int)UnifiedYSortEntityKind.WorldNpc << KindShift) | s;
            entityCount++;

            if (drawNpcLabels && _npcOverlayCount < MaxNpcOverlays)
            {
                NpcTemplate? tpl = _catalog?.GetNpc(npcs.TemplateId[s]);
                if (tpl != null)
                {
                    float fh = Math.Max(24f, npcs.FrameHeight[s]);
                    _npcOverlays[_npcOverlayCount++] = new WorldNpcOverlay
                    {
                        X = nx,
                        Y = ny - fh - 6f,
                        Name = tpl.Name,
                        Badge = npcs.QuestBadge[s]
                    };
                }
            }
        }

        // 3. WorldCarcasses (Meat -> Bones remains dropped by slain monsters)
        WorldCarcassStore cs = we.Carcasses;
        int cCount = cs.ActiveCount;
        bool drawCarcassBars = camZoom >= 0.55f;
        for (int i = 0; i < cCount && entityCount < MaxSortEntities; i++)
        {
            int s = cs.ActiveSlots[i];
            if (cs.Active[s] == 0 || cs.Stage[s] == CarcassStage.Empty) continue;

            float cx = cs.PosX[s];
            float cy = cs.PosY[s];
            if (cx < minX || cx > maxX || cy < minY || cy > maxY) continue;
            if (fogCheck && IsEnemyHiddenByFog(WorldMonsterStore.AbyssalTeamId, cx, cy, fogGrid, fogW, fogH, invTw, invTh))
                continue;

            _sortKeys[entityCount] = RealmActorPainter.PackYSortKey(cy, UnifiedYSortEntityKind.WorldCarcass, entityCount);
            _sortRefs[entityCount] = ((int)UnifiedYSortEntityKind.WorldCarcass << KindShift) | s;
            entityCount++;

            if (drawCarcassBars && _carcassOverlayCount < MaxCarcassOverlays)
            {
                bool isBones = cs.Stage[s] == CarcassStage.Bones;
                float rem = isBones ? cs.BoneRemaining[s] : cs.MeatRemaining[s];
                float max = isBones ? cs.BoneMax[s] : cs.MeatMax[s];
                float ratio = max > 0.01f ? Math.Clamp(rem / max, 0f, 1f) : 0f;
                if (ratio < 0.999f || isBones)
                {
                    _carcassOverlays[_carcassOverlayCount++] = new WorldCarcassBarOverlay
                    {
                        X = cx,
                        Y = cy - 22f * cs.DrawScale[s],
                        Width = cs.IsBoss[s] != 0 ? 34f : 24f,
                        Ratio = ratio,
                        IsBones = isBones ? (byte)1 : (byte)0
                    };
                }
            }
        }
    }

    private void EmitWorldCarcassYSort(int slot, Span<RealmQuadEmit> quadSpan, ref int shadowCount, ref int mainCount)
    {
        if (_world == null) return;
        WorldCarcassStore cs = _world.WorldEcology.Carcasses;
        if ((uint)slot >= WorldCarcassStore.Capacity || cs.Active[slot] == 0) return;

        int qn = 0;
        _worldEntityPainter.EmitCarcass(
            cs.Stage[slot],
            cs.PosX[slot],
            cs.PosY[slot],
            cs.DrawScale[slot],
            quadSpan,
            ref qn);
        FlushEmittedQuads(quadSpan, qn, ref shadowCount, ref mainCount);
    }

    private void EmitWorldMonsterYSort(int slot, Span<RealmQuadEmit> quadSpan, ref int shadowCount, ref int mainCount)
    {
        if (_world == null || _catalog == null) return;
        WorldMonsterStore ms = _world.WorldEcology.Monsters;
        if ((uint)slot >= WorldMonsterStore.Capacity || ms.Active[slot] == 0) return;

        MonsterTemplate? tpl = _catalog.GetMonster(ms.TemplateId[slot]);
        if (tpl == null) return;

        int qn = 0;
        _worldEntityPainter.EmitMonster(
            tpl,
            ms.State[slot],
            ms.AnimTimeSec[slot],
            ms.PosX[slot],
            ms.PosY[slot],
            ms.KnockZ[slot],
            ms.Facing[slot],
            ms.IsHitFlashing(slot),
            quadSpan,
            ref qn);
        FlushEmittedQuads(quadSpan, qn, ref shadowCount, ref mainCount);
    }

    private void EmitWorldNpcYSort(int slot, Span<RealmQuadEmit> quadSpan, ref int shadowCount, ref int mainCount)
    {
        if (_world == null || _catalog == null) return;
        WorldNpcStore npcs = _world.WorldEcology.Npcs;
        if ((uint)slot >= WorldNpcStore.Capacity || npcs.Active[slot] == 0) return;

        NpcTemplate? tpl = _catalog.GetNpc(npcs.TemplateId[slot]);
        if (tpl == null) return;

        int qn = 0;
        _worldEntityPainter.EmitNpc(
            tpl,
            npcs.AnimTimeSec[slot],
            npcs.PosX[slot],
            npcs.PosY[slot],
            quadSpan,
            ref qn);
        FlushEmittedQuads(quadSpan, qn, ref shadowCount, ref mainCount);
    }

    private void DrawWorldEntityOverlays(Node2D canvas, Font font, Color shadowCol)
    {
        // Monster & Boss HP bars (30x4 normal / 44x5 boss matching MonsterController.cs)
        var bgCol = new Color(0.05f, 0.05f, 0.08f, 0.85f);
        var mobCol = new Color(0.92f, 0.22f, 0.22f, 0.95f);
        var bossBarCol = new Color(1.00f, 0.36f, 0.22f, 0.98f);
        var bossTextCol = new Color(1.00f, 0.84f, 0.32f, 0.98f);

        for (int i = 0; i < _worldHpBarCount; i++)
        {
            ref readonly WorldMonsterHpOverlay b = ref _worldHpBars[i];
            float h = b.IsBoss != 0 ? 5f : 4f;
            float left = b.X - b.Width * 0.5f;
            canvas.DrawRect(new Rect2(left - 1f, b.Y - 1f, b.Width + 2f, h + 2f), bgCol);
            canvas.DrawRect(new Rect2(left, b.Y, b.Width * b.Ratio, h), b.IsBoss != 0 ? bossBarCol : mobCol);
            if (b.IsBoss != 0 && !string.IsNullOrEmpty(b.Label))
            {
                const float boxW = 140f;
                var pos = new Vector2(b.X - boxW * 0.5f, b.Y - 4f);
                canvas.DrawString(font, pos + new Vector2(1f, 1f), b.Label, HorizontalAlignment.Center, boxW, 9, shadowCol);
                canvas.DrawString(font, pos, b.Label, HorizontalAlignment.Center, boxW, 9, bossTextCol);
            }
        }

        // NPC sky-blue labels (#64d2ff) & Quest badges (! / ? / ...) at labelY - 14f
        var npcCol = new Color(0.392f, 0.824f, 1.0f, 0.96f);
        var badgeAvailCol = new Color(1.0f, 0.84f, 0.22f, 0.98f);
        var badgeTurnInCol = new Color(0.32f, 1.0f, 0.48f, 0.98f);
        var badgeProgCol = new Color(0.82f, 0.84f, 0.89f, 0.92f);

        for (int i = 0; i < _npcOverlayCount; i++)
        {
            ref readonly WorldNpcOverlay n = ref _npcOverlays[i];
            const float boxW = 120f;
            var pos = new Vector2(n.X - boxW * 0.5f, n.Y);
            canvas.DrawString(font, pos + new Vector2(1f, 1f), n.Name, HorizontalAlignment.Center, boxW, 9, shadowCol);
            canvas.DrawString(font, pos, n.Name, HorizontalAlignment.Center, boxW, 9, npcCol);

            if (n.Badge != NpcQuestStatus.None)
            {
                string glyph = n.Badge switch
                {
                    NpcQuestStatus.Available => "!",
                    NpcQuestStatus.TurnIn => "?",
                    _ => "..."
                };
                Color bCol = n.Badge switch
                {
                    NpcQuestStatus.Available => badgeAvailCol,
                    NpcQuestStatus.TurnIn => badgeTurnInCol,
                    _ => badgeProgCol
                };
                var bPos = new Vector2(n.X - 24f, n.Y - 14f);
                canvas.DrawString(font, bPos + new Vector2(1f, 1f), glyph, HorizontalAlignment.Center, 48f, 11, shadowCol);
                canvas.DrawString(font, bPos, glyph, HorizontalAlignment.Center, 48f, 11, bCol);
            }
        }

        // Carcass Meat (ruby crimson) -> Bones (bleached ivory) remaining progress bars
        var meatCol = new Color(0.88f, 0.25f, 0.28f, 0.94f);
        var boneCol = new Color(0.92f, 0.88f, 0.74f, 0.94f);
        for (int i = 0; i < _carcassOverlayCount; i++)
        {
            ref readonly WorldCarcassBarOverlay cb = ref _carcassOverlays[i];
            float left = cb.X - cb.Width * 0.5f;
            canvas.DrawRect(new Rect2(left - 1f, cb.Y - 1f, cb.Width + 2f, 5f), bgCol);
            canvas.DrawRect(new Rect2(left, cb.Y, cb.Width * cb.Ratio, 3f), cb.IsBones != 0 ? boneCol : meatCol);
        }
    }
}
