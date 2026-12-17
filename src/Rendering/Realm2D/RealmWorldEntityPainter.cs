using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// 0-alloc sprite quad emitter for all 220 <see cref="MonsterTemplate"/>s (grid, multi-part,
/// and 34 attached effects) and 86 <see cref="NpcTemplate"/>s with 1:1 sprite facing, KnockZ, HitFlash,
/// BottomCenter grid / TopLeft parts anchoring, and tick-divisor animation timing.
/// </summary>
public sealed class RealmWorldEntityPainter
{
    public const float MonsterAnimFps = 10f;
    public const float EffectAnimFps = 15f;
    public const float NpcBaseFps = 20f;
    public const int CarcassSpriteSize = 24;

    private RealmSpriteAtlasPacker? _packer;
    private int _shadowHandle = -1;
    private int _carcassMeatHandle = -1;
    private int _carcassBonesHandle = -1;
    private int[] _monsterHandles = Array.Empty<int>();
    private int[] _attachedEffectHandles = Array.Empty<int>();
    private int[] _effectByIdHandles = Array.Empty<int>();
    private int[] _npcHandles = Array.Empty<int>();
    private int _npcMinId;

    public bool IsBound => _packer != null;

    public void BindFromAtlas(
        RealmMasterCatalog catalog,
        RealmSpriteAtlasPacker packer,
        Func<string, int> resolveWorldHandle,
        int shadowHandle)
    {
        _packer = packer;
        _shadowHandle = shadowHandle;

        var mobs = catalog.MonstersById;
        _monsterHandles = new int[mobs.Length];
        _attachedEffectHandles = new int[mobs.Length];
        for (int i = 0; i < mobs.Length; i++)
        {
            MonsterTemplate? m = mobs[i];
            if (m == null)
            {
                _monsterHandles[i] = -1;
                _attachedEffectHandles[i] = -1;
                continue;
            }
            _monsterHandles[i] = (m.SpriteAvailable && !string.IsNullOrEmpty(m.SpriteFile))
                ? ResolveWithPrefix(resolveWorldHandle, "monsters/", m.SpriteFile)
                : -1;
            _attachedEffectHandles[i] = (m.AttachedEffect != null && !string.IsNullOrEmpty(m.AttachedEffect.SpriteFile))
                ? ResolveWithPrefix(resolveWorldHandle, "monsters/", m.AttachedEffect.SpriteFile)
                : -1;
        }

        var effs = catalog.MonsterEffectsById;
        _effectByIdHandles = new int[effs.Length];
        for (int i = 0; i < effs.Length; i++)
        {
            MonsterAttachedEffect? e = effs[i];
            _effectByIdHandles[i] = (e != null && !string.IsNullOrEmpty(e.SpriteFile))
                ? ResolveWithPrefix(resolveWorldHandle, "monsters/", e.SpriteFile)
                : -1;
        }

        _npcMinId = catalog.NpcMinId;
        int npcSpan = Math.Max(1, -catalog.NpcMinId + 2);
        _npcHandles = new int[npcSpan];
        Array.Fill(_npcHandles, -1);
        var npcs = catalog.AllNpcs;
        for (int i = 0; i < npcs.Length; i++)
        {
            NpcTemplate n = npcs[i];
            int idx = n.Id - _npcMinId;
            if ((uint)idx < (uint)_npcHandles.Length)
            {
                _npcHandles[idx] = (n.SpriteAvailable && !string.IsNullOrEmpty(n.SpriteFile))
                    ? ResolveWithPrefix(resolveWorldHandle, "npcs/", n.SpriteFile)
                    : -1;
            }
        }

        _carcassMeatHandle = ResolveWithPrefix(resolveWorldHandle, "objects/", "carcass_meat.png");
        _carcassBonesHandle = ResolveWithPrefix(resolveWorldHandle, "objects/", "carcass_bones.png");
    }

    private static int ResolveWithPrefix(Func<string, int> resolve, string subDir, string spriteFile)
    {
        if (spriteFile.StartsWith(subDir, StringComparison.OrdinalIgnoreCase) ||
            spriteFile.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
            return resolve(spriteFile);
        int h = resolve(subDir + spriteFile);
        return h >= 0 ? h : resolve(spriteFile);
    }

    public int ResolveMonsterHandle(int monsterId)
        => (uint)monsterId < (uint)_monsterHandles.Length ? _monsterHandles[monsterId] : -1;

    public int ResolveAttachedEffectHandle(int monsterId, int effectId = -1)
    {
        if ((uint)monsterId < (uint)_attachedEffectHandles.Length && _attachedEffectHandles[monsterId] >= 0)
            return _attachedEffectHandles[monsterId];
        return (uint)effectId < (uint)_effectByIdHandles.Length ? _effectByIdHandles[effectId] : -1;
    }

    public int ResolveNpcHandle(int npcId)
    {
        int idx = npcId - _npcMinId;
        return (uint)idx < (uint)_npcHandles.Length ? _npcHandles[idx] : -1;
    }

    /// <summary>
    /// Emits shadow + monster grid/parts sprite + attached effect quads into <paramref name="output"/>.
    /// Zero heap allocations. Mirrors <c>MonsterController.BuildRenderCommand</c> 1:1 (<c>flipX = facing &gt; 0</c>).
    /// </summary>
    public int EmitMonster(
        MonsterTemplate tpl,
        MonsterState state,
        float animTimeSec,
        float posX,
        float posY,
        float knockZ,
        float facing,
        bool isHitFlashing,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        if (_packer == null) return 0;
        int start = count;

        int fw = Math.Max(16, tpl.SpriteLayout.FrameWidth);
        int fh = Math.Max(16, tpl.SpriteLayout.FrameHeight);

        // 1. Ground shadow (always grounded at posX, posY — never lifted by KnockZ)
        if (_shadowHandle >= 0)
        {
            float sRx = Math.Clamp(fw * 0.34f, 10f, 28f);
            float sRy = Math.Clamp(fw * 0.13f, 4f, 10f);
            TryEmitQuad(output, ref count, _shadowHandle, 0, 0, 16, 8,
                posX - sRx, posY - sRy, sRx * 2f, sRy * 2f,
                flipX: false, hitFlash: false, RealmQuadLayer.Shadow, RealmQuadSlotTag.WorldMonsterShadow, 0.85f);
        }

        // Native monster sheets face Left (< 0); facing > 0 flips X horizontally.
        bool flipX = facing > 0f;
        int texHandle = ResolveMonsterHandle(tpl.Id);
        float drawBaseY = posY + knockZ;

        // 2. Monster body sprite (grid or parts)
        if (tpl.SpriteAvailable && texHandle >= 0)
        {
            MonsterSpriteLayout layout = tpl.SpriteLayout;
            if (string.Equals(layout.Type, "parts", StringComparison.OrdinalIgnoreCase) &&
                layout.Parts is { Frames.Count: > 0, SpriteRegions.Count: > 0 } parts)
            {
                int[] seq = ResolveMonsterSequence(layout.Sequences, state);
                int animIdx = ResolveSequenceIndex(parts.Sequence, seq, animTimeSec, MonsterAnimFps, parts.Frames.Count);
                EmitPartFrame(parts, animIdx, texHandle, posX, drawBaseY, flipX, isHitFlashing,
                    RealmQuadSlotTag.WorldMonsterSprite, output, ref count);
            }
            else
            {
                int cols = Math.Max(1, layout.Cols);
                int rows = Math.Max(1, layout.Rows);
                int totalFrames = Math.Max(1, cols * rows);
                int[] seq = ResolveMonsterSequence(layout.Sequences, state);
                int frame = seq.Length > 0
                    ? Math.Clamp(seq[(int)MathF.Floor(MathF.Max(0f, animTimeSec) * MonsterAnimFps) % seq.Length], 0, totalFrames - 1)
                    : 0;
                int col = frame % cols;
                int row = frame / cols;
                int srcX = col * layout.FrameWidth;
                int srcY = row * layout.FrameHeight;
                float destX = posX - layout.FrameWidth * 0.5f;
                float destY = drawBaseY - layout.FrameHeight;

                TryEmitQuad(output, ref count, texHandle, srcX, srcY, layout.FrameWidth, layout.FrameHeight,
                    destX, destY, layout.FrameWidth, layout.FrameHeight,
                    flipX, isHitFlashing, RealmQuadLayer.Main, RealmQuadSlotTag.WorldMonsterSprite);
            }
        }

        // 3. Optional attached parts effect (always flipX = false per reference MonsterController.cs)
        if (tpl.AttachedEffect is { Parts: { Frames.Count: > 0, SpriteRegions.Count: > 0 } effParts } attached)
        {
            int effHandle = ResolveAttachedEffectHandle(tpl.Id, attached.EffectId);
            if (effHandle >= 0)
            {
                int effIdx = ResolveSequenceIndex(effParts.Sequence, Array.Empty<int>(), animTimeSec, EffectAnimFps, effParts.Frames.Count);
                EmitPartFrame(effParts, effIdx, effHandle, posX, drawBaseY, flipX: false, hitFlash: false,
                    RealmQuadSlotTag.WorldMonsterAttachedEffect, output, ref count);
            }
        }

        return count - start;
    }

    /// <summary>
    /// Emits shadow + NPC sprite quads into <paramref name="output"/> with 1:1 <c>TickDivisor</c> timing
    /// and <c>flipX = false</c>.
    /// </summary>
    public int EmitNpc(
        NpcTemplate tpl,
        float animTimeSec,
        float posX,
        float posY,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        if (_packer == null) return 0;
        int start = count;

        // 1. Ground shadow (11x4 half-extents -> 22x8 quad per NpcController.cs)
        if (_shadowHandle >= 0)
        {
            TryEmitQuad(output, ref count, _shadowHandle, 0, 0, 16, 8,
                posX - 11f, posY - 4f, 22f, 8f,
                flipX: false, hitFlash: false, RealmQuadLayer.Shadow, RealmQuadSlotTag.WorldNpcShadow, 0.85f);
        }

        int texHandle = ResolveNpcHandle(tpl.Id);
        if (!tpl.SpriteAvailable || texHandle < 0)
            return count - start;

        int tick = (int)MathF.Floor(MathF.Max(0f, animTimeSec) * NpcBaseFps);
        int step = tick / Math.Max(1, tpl.TickDivisor);
        NpcSpriteLayout layout = tpl.SpriteLayout;

        if (string.Equals(layout.Type, "parts", StringComparison.OrdinalIgnoreCase) &&
            layout.Parts is { Frames.Count: > 0, SpriteRegions.Count: > 0 } parts)
        {
            int seqLen = parts.Sequence.Count > 0 ? parts.Sequence.Count : parts.Frames.Count;
            int idx = seqLen > 0 ? Math.Clamp(parts.Sequence.Count > 0 ? parts.Sequence[step % seqLen] : (step % seqLen), 0, parts.Frames.Count - 1) : 0;
            EmitPartFrame(parts, idx, texHandle, posX, posY, flipX: false, hitFlash: false,
                RealmQuadSlotTag.WorldNpcSprite, output, ref count);
        }
        else
        {
            int cols = Math.Max(1, layout.Cols);
            int rows = Math.Max(1, layout.Rows);
            int totalFrames = Math.Max(1, cols * rows);
            int[] seq = layout.Sequences.Idle;
            int frame = seq.Length > 0
                ? Math.Clamp(seq[step % seq.Length], 0, totalFrames - 1)
                : 0;
            int col = frame % cols;
            int row = frame / cols;
            int srcX = col * layout.FrameWidth;
            int srcY = row * layout.FrameHeight;
            float destX = posX - layout.FrameWidth * 0.5f;
            float destY = posY - layout.FrameHeight;

            TryEmitQuad(output, ref count, texHandle, srcX, srcY, layout.FrameWidth, layout.FrameHeight,
                destX, destY, layout.FrameWidth, layout.FrameHeight,
                flipX: false, hitFlash: false, RealmQuadLayer.Main, RealmQuadSlotTag.WorldNpcSprite);
        }

        return count - start;
    }

    /// <summary>
    /// Emits ground shadow + Meat/Bones carcass sprite quads cleanly into <paramref name="output"/> (0-alloc).
    /// </summary>
    public int EmitCarcass(
        CarcassStage stage,
        float posX,
        float posY,
        float drawScale,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        if (_packer == null || stage == CarcassStage.Empty) return 0;
        int start = count;
        float scale = Math.Clamp(drawScale, 0.75f, 2.0f);
        float drawW = CarcassSpriteSize * scale;
        float drawH = CarcassSpriteSize * scale;

        if (_shadowHandle >= 0)
        {
            float sRx = drawW * 0.36f;
            float sRy = drawW * 0.14f;
            TryEmitQuad(output, ref count, _shadowHandle, 0, 0, 16, 8,
                posX - sRx, posY - sRy, sRx * 2f, sRy * 2f,
                flipX: false, hitFlash: false, RealmQuadLayer.Shadow, RealmQuadSlotTag.WorldCarcassShadow, 0.72f);
        }

        int texHandle = stage == CarcassStage.Bones
            ? (_carcassBonesHandle >= 0 ? _carcassBonesHandle : _shadowHandle)
            : (_carcassMeatHandle >= 0 ? _carcassMeatHandle : _shadowHandle);

        if (texHandle >= 0)
        {
            TryEmitQuad(output, ref count, texHandle, 0, 0, CarcassSpriteSize, CarcassSpriteSize,
                posX - drawW * 0.5f, posY - drawH + 4f, drawW, drawH,
                flipX: false, hitFlash: false, RealmQuadLayer.Main, RealmQuadSlotTag.WorldCarcassSprite, 1f);
        }

        return count - start;
    }

    private void EmitPartFrame(
        PartSpriteFrameData parts,
        int frameIdx,
        int texHandle,
        float originX,
        float originY,
        bool flipX,
        bool hitFlash,
        RealmQuadSlotTag tag,
        Span<RealmQuadEmit> output,
        ref int count)
    {
        IReadOnlyList<PartFrameElement> frameElems = parts.Frames[frameIdx];
        int regCount = parts.SpriteRegions.Count;
        for (int i = 0; i < frameElems.Count && count < output.Length; i++)
        {
            PartFrameElement elem = frameElems[i];
            if ((uint)elem.RegionIndex >= (uint)regCount) continue;
            PartSpriteRegion reg = parts.SpriteRegions[elem.RegionIndex];
            if (reg.W <= 0 || reg.H <= 0) continue;

            float destX = flipX ? (originX - elem.Dx - reg.W) : (originX + elem.Dx);
            float destY = originY + elem.Dy;
            TryEmitQuad(output, ref count, texHandle, reg.X, reg.Y, reg.W, reg.H,
                destX, destY, reg.W, reg.H, flipX, hitFlash, RealmQuadLayer.Main, tag);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryEmitQuad(
        Span<RealmQuadEmit> output,
        ref int count,
        int texHandle,
        int srcX,
        int srcY,
        int srcW,
        int srcH,
        float destX,
        float destY,
        float drawW,
        float drawH,
        bool flipX,
        bool hitFlash,
        RealmQuadLayer layerGroup,
        RealmQuadSlotTag slotTag,
        float alpha = 1f)
    {
        if (_packer == null || count >= output.Length || texHandle < 0 || srcW <= 0 || srcH <= 0)
            return false;

        if (!_packer.ResolveSubRegion(texHandle, srcX, srcY, srcW, srcH,
                out float page, out float u0, out float v0, out float du, out float dv))
            return false;

        output[count++] = new RealmQuadEmit
        {
            DestX = destX,
            DestY = destY,
            Width = drawW,
            Height = drawH,
            AtlasPage = page,
            U0 = u0,
            V0 = v0,
            Du = du,
            Dv = dv,
            TintR = 1f,
            TintG = 1f,
            TintB = 1f,
            Alpha = alpha,
            TexHandle = texHandle,
            SrcX = (short)srcX,
            SrcY = (short)srcY,
            SrcW = (short)srcW,
            SrcH = (short)srcH,
            FlipX = flipX ? (byte)1 : (byte)0,
            HitFlash = hitFlash ? (byte)1 : (byte)0,
            LayerGroup = (byte)layerGroup,
            SlotTag = (byte)slotTag
        };
        return true;
    }

    private static int[] ResolveMonsterSequence(MonsterAnimationSequences seqs, MonsterState state)
    {
        int[] candidate = state switch
        {
            MonsterState.Roam => seqs.Roam,
            MonsterState.Chase => seqs.Chase,
            MonsterState.Attack => seqs.Attack,
            MonsterState.Dead => seqs.Dead,
            _ => seqs.Idle
        };
        return candidate.Length > 0 ? candidate : seqs.Idle;
    }

    private static int ResolveSequenceIndex(
        IReadOnlyList<int> partSeq,
        int[] stateSeq,
        float animTimeSec,
        float fps,
        int frameCount)
    {
        if (frameCount <= 0) return 0;
        int tick = (int)MathF.Floor(MathF.Max(0f, animTimeSec) * fps);
        if (stateSeq.Length > 0)
            return Math.Clamp(stateSeq[tick % stateSeq.Length], 0, frameCount - 1);
        if (partSeq.Count > 0)
            return Math.Clamp(partSeq[tick % partSeq.Count], 0, frameCount - 1);
        return tick % frameCount;
    }
}
