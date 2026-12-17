using System;
using System.Runtime.CompilerServices;
using Godot;
using AetherCrown.RealmData;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;

namespace AetherCrown.Rendering;

public partial class RwVfxRenderer
{
    private const int RealmStride = 16;
    private const int InitialRealmVfxCap = 1024;
    private const int MaxRealmVfxCap = 16384;
    private const int InitialRealmProjCap = 1024;
    private const int MaxRealmProjCap = 32768;

    private RealmMasterCatalog? _realmCatalog;
    private RealmSpriteAtlas? _realmAtlas;
    private readonly RealmCombatAtlasCache _realmCombatCache = new();

    private MultiMesh? _realmLowVfxMesh;
    private MultiMeshInstance2D? _realmLowVfxNode;
    private ShaderMaterial? _realmLowVfxMat;
    private float[] _realmLowVfxBuf = new float[InitialRealmVfxCap * RealmStride];

    private MultiMesh? _realmProjMesh;
    private MultiMeshInstance2D? _realmProjNode;
    private ShaderMaterial? _realmProjMat;
    private float[] _realmProjBuf = new float[InitialRealmProjCap * RealmStride];

    private MultiMesh? _realmHighVfxMesh;
    private MultiMeshInstance2D? _realmHighVfxNode;
    private ShaderMaterial? _realmHighVfxMat;
    private float[] _realmHighVfxBuf = new float[InitialRealmVfxCap * RealmStride];

    private Font? _popupFont;
    private static readonly string[] s_negIntLabels = BuildSignedIntCache("-");
    private static readonly string[] s_posIntLabels = BuildSignedIntCache("+");

    private static string[] BuildSignedIntCache(string prefix)
    {
        var arr = new string[2048];
        for (int i = 0; i < arr.Length; i++)
            arr[i] = string.Concat(prefix, i.ToString());
        return arr;
    }

    private void InitRealmCombatBatches()
    {
        _popupFont = ThemeDB.FallbackFont;
        Shader? realmShader = ResourceLoader.Load<Shader>("res://shaders/realm_sprite_instanced.gdshader");
        var quad = new QuadMesh { Size = new Vector2(1f, 1f) };

        (_realmLowVfxMesh, _realmLowVfxNode, _realmLowVfxMat) = CreateRealmBatch("RealmLowVfxMultiMesh", quad, realmShader, InitialRealmVfxCap, zIndex: 2);
        (_realmProjMesh, _realmProjNode, _realmProjMat) = CreateRealmBatch("RealmProjectilesMultiMesh", quad, realmShader, InitialRealmProjCap, zIndex: 6);
        (_realmHighVfxMesh, _realmHighVfxNode, _realmHighVfxMat) = CreateRealmBatch("RealmHighVfxMultiMesh", quad, realmShader, InitialRealmVfxCap, zIndex: 7);

        AddChild(_realmLowVfxNode);
        AddChild(_realmProjNode);
        AddChild(_realmHighVfxNode);

        if (_realmCatalog != null && _realmAtlas != null && _realmAtlas.IsBuilt)
            ApplyRealmAtlasToCombatMaterials();
    }

    private static (MultiMesh Mesh, MultiMeshInstance2D Node, ShaderMaterial? Mat) CreateRealmBatch(
        string name, QuadMesh quad, Shader? shader, int capacity, int zIndex)
    {
        var mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = quad,
            CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
            InstanceCount = capacity,
            VisibleInstanceCount = 0
        };
        ShaderMaterial? mat = shader != null ? new ShaderMaterial { Shader = shader } : null;
        var node = new MultiMeshInstance2D
        {
            Name = name,
            Multimesh = mesh,
            ZAsRelative = false,
            ZIndex = zIndex,
            TextureFilter = TextureFilterEnum.Nearest,
            Material = mat
        };
        return (mesh, node, mat);
    }

    public void BindRealmAssets(RealmMasterCatalog? catalog, RealmSpriteAtlas? atlas)
    {
        _realmCatalog = catalog;
        _realmAtlas = atlas;
        if (catalog == null || !catalog.IsLoaded || atlas == null || !atlas.IsBuilt)
            return;

        _realmCombatCache.BindFromAtlas(catalog, path => atlas.ResolveHandle(path, isWorldDomain: false));
        ApplyRealmAtlasToCombatMaterials();
    }

    private void ApplyRealmAtlasToCombatMaterials()
    {
        if (_realmAtlas == null) return;
        ApplyRealmAtlasMat(_realmLowVfxMat, _realmLowVfxNode, _realmAtlas);
        ApplyRealmAtlasMat(_realmProjMat, _realmProjNode, _realmAtlas);
        ApplyRealmAtlasMat(_realmHighVfxMat, _realmHighVfxNode, _realmAtlas);
    }

    private static void ApplyRealmAtlasMat(ShaderMaterial? mat, MultiMeshInstance2D? node, RealmSpriteAtlas atlas)
    {
        if (mat == null || node == null) return;
        mat.SetShaderParameter("atlas_page_size", (float)RealmSpriteAtlas.PageSize);
        if (atlas.AtlasTextureArray != null)
        {
            mat.SetShaderParameter("use_atlas_array", true);
            mat.SetShaderParameter("realm_atlas_array", atlas.AtlasTextureArray);
            node.Texture = null;
        }
        else if (atlas.FallbackPage0Texture != null)
        {
            mat.SetShaderParameter("use_atlas_array", false);
            node.Texture = atlas.FallbackPage0Texture;
        }
    }

    private void ProcessRealmCombatBatches(float vMinX, float vMaxX, float vMinY, float vMaxY, out bool hasRealmCanvasDraw)
    {
        hasRealmCanvasDraw = false;
        if (_world == null || _realmCatalog == null || _realmAtlas == null || !_realmCombatCache.IsBound ||
            _realmLowVfxMesh == null || _realmProjMesh == null || _realmHighVfxMesh == null)
        {
            return;
        }

        ActorSkillCombatSystem skillCombat = _world.SkillCombat;
        RealmVfxAndPopupStore vfxStore = skillCombat.Vfx;
        RealmProjectilePool projPool = skillCombat.Projectiles;

        WorldClock clock = _world.Clock;
        var tintVec = new Vector3(clock.TintR, clock.TintG, clock.TintB);
        SyncRealmMatClock(_realmLowVfxMat, tintVec, clock);
        SyncRealmMatClock(_realmProjMat, tintVec, clock);
        SyncRealmMatClock(_realmHighVfxMat, tintVec, clock);

        int lowCount = 0;
        int projCount = 0;
        int highCount = 0;

        // 1. Active buff auras (BuffSystem.EmitAuraRenderOps 1:1)
        EmitBuffAurasToBatches(skillCombat.Buffs, vMinX, vMaxX, vMinY, vMaxY, ref lowCount, ref highCount);

        // 2. Low & High classic/explosion/static VFX
        EmitVfxArrayToBatch(vfxStore.LowEffects, vfxStore.LowEffectCount, vMinX, vMaxX, vMinY, vMaxY, _realmLowVfxMesh, ref _realmLowVfxBuf, ref lowCount, MaxRealmVfxCap);
        EmitVfxArrayToBatch(vfxStore.HighEffects, vfxStore.HighEffectCount, vMinX, vMaxX, vMinY, vMaxY, _realmHighVfxMesh, ref _realmHighVfxBuf, ref highCount, MaxRealmVfxCap);

        // 3. Multi-part d_effect / hieuung
        EmitDEffectsToBatches(vfxStore, vMinX, vMaxX, vMinY, vMaxY, ref lowCount, ref highCount);

        // 4. Active projectiles (with renderAlpha interpolation & HelixTrail behind heads)
        EmitProjectilesToBatches(projPool, vMinX, vMaxX, vMinY, vMaxY, ref lowCount, ref projCount);

        FlushRealmMesh(_realmLowVfxMesh, _realmLowVfxBuf, lowCount);
        FlushRealmMesh(_realmProjMesh, _realmProjBuf, projCount);
        FlushRealmMesh(_realmHighVfxMesh, _realmHighVfxBuf, highCount);

        hasRealmCanvasDraw = projPool.ActiveBeamCount > 0 || vfxStore.PopupCount > 0;
    }

    private void EmitBuffAurasToBatches(
        ActorBuffCooldownStore buffs, float vMinX, float vMaxX, float vMinY, float vMaxY, ref int lowCount, ref int highCount)
    {
        if (_world == null || _realmCatalog == null) return;
        int actorCount = buffs.BuffedActorCount;
        if (actorCount == 0) return;

        int animTick = (int)(buffs.ElapsedSec * 7.5);
        UnitStore store = _world.Store;
        ActorMotionState[] uMotions = _world.ActorMotions.UnitMotions;
        ColonySimulationSystem col = _world.Colony;
        ActorMotionState[] cMotions = _world.ActorMotions.CitizenMotions;

        for (int a = 0; a < actorCount; a++)
        {
            int actorIdx = buffs.GetBuffedActorAt(a);
            float ax, ay, jumpZ;
            if ((uint)actorIdx < UnitStore.Capacity)
            {
                if ((store.Flags[actorIdx] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active) continue;
                ax = store.PosX[actorIdx];
                ay = store.PosY[actorIdx];
                jumpZ = uMotions[actorIdx].JumpZ;
            }
            else if (ActorBuffCooldownStore.IsCitizenActor(actorIdx))
            {
                int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIdx);
                if ((uint)cIdx >= (uint)col.VisualCitizenCount || col.Citizens[cIdx].Alive == 0) continue;
                ax = col.Citizens[cIdx].PosX;
                ay = col.Citizens[cIdx].PosY;
                jumpZ = cMotions[cIdx].JumpZ;
            }
            else continue;

            if (ax < vMinX || ax > vMaxX || ay < vMinY || ay > vMaxY) continue;
            int bCount = buffs.ActiveBuffCount[actorIdx];
            int bBase = actorIdx * ActorBuffCooldownStore.MaxActiveBuffsPerActor;
            for (int i = 0; i < bCount; i++)
            {
                ref readonly ActorActiveBuff b = ref buffs.ActiveBuffs[bBase + i];
                if (b.IsPassive || b.EffectId < 0) continue;
                VfxSpriteData? sp = _realmCatalog.GetClassicEffect(b.EffectId);
                if (sp == null || sp.FrameSequence.Length == 0) continue;
                int texH = _realmCombatCache.GetClassicEffectHandle(b.EffectId);
                if (texH < 0) continue;

                int frameIdx = Math.Clamp(sp.FrameSequence[animTick % sp.FrameSequence.Length], 0, Math.Max(0, sp.FrameCount - 1));
                float drawY = b.IsCenter ? ay + jumpZ - 16f : ay - 4f;
                if (b.IsCenter)
                    TryPushRealmQuad(_realmHighVfxMesh!, ref _realmHighVfxBuf, ref highCount, MaxRealmVfxCap, texH, 0, frameIdx * sp.FrameHeight, sp.FrameWidth, sp.FrameHeight, ax, drawY, SpriteTransform.None, SpriteAnchorKind.Center, 0.85f);
                else
                    TryPushRealmQuad(_realmLowVfxMesh!, ref _realmLowVfxBuf, ref lowCount, MaxRealmVfxCap, texH, 0, frameIdx * sp.FrameHeight, sp.FrameWidth, sp.FrameHeight, ax, drawY, SpriteTransform.None, SpriteAnchorKind.Center, 0.85f);
            }
        }
    }

    private void EmitVfxArrayToBatch(
        RealmVfxInstance[] arr, int count, float vMinX, float vMaxX, float vMinY, float vMaxY,
        MultiMesh mesh, ref float[] buf, ref int writeCount, int maxCap)
    {
        for (int i = 0; i < count; i++)
        {
            ref readonly RealmVfxInstance inst = ref arr[i];
            if (inst.X < vMinX || inst.X > vMaxX || inst.Y < vMinY || inst.Y > vMaxY) continue;

            int texH = (RealmVfxVisualKind)inst.VisualKind switch
            {
                RealmVfxVisualKind.ClassicEffect => _realmCombatCache.GetClassicEffectHandle(inst.EffectId),
                RealmVfxVisualKind.Explosion => _realmCombatCache.ExplosionHandle,
                RealmVfxVisualKind.Arrow7Linger => _realmCombatCache.GetArrowHandle(7),
                RealmVfxVisualKind.NovaSkillSprite => _realmCombatCache.GetSkillNovaHandle(inst.ClassId, inst.EffectId),
                _ => -1
            };
            if (texH < 0) continue;

            int frameIdx = RealmVfxAndPopupStore.ResolveFrameIndex(_realmCatalog, in inst);
            int sy = inst.SrcY + frameIdx * inst.FrameHeight;
            TryPushRealmQuad(mesh, ref buf, ref writeCount, maxCap, texH, inst.SrcX, sy, inst.FrameWidth, inst.FrameHeight,
                inst.X, inst.Y, (SpriteTransform)inst.Transform, (SpriteAnchorKind)inst.Anchor, inst.Alpha);
        }
    }

    private void EmitDEffectsToBatches(
        RealmVfxAndPopupStore vfxStore, float vMinX, float vMaxX, float vMinY, float vMaxY, ref int lowCount, ref int highCount)
    {
        if (_realmCatalog == null || vfxStore.DEffectCount == 0) return;
        for (int i = 0; i < vfxStore.DEffectCount; i++)
        {
            ref readonly RealmDEffectInstance d = ref vfxStore.DEffects[i];
            if (d.X < vMinX || d.X > vMaxX || d.Y < vMinY || d.Y > vMaxY) continue;

            bool isH = d.IsHieuung != 0;
            DEffectDescriptor[] descs = isH ? _realmCatalog.AllHieuungs : _realmCatalog.AllDEffects;
            int[] handles = isH ? _realmCombatCache.HieuungHandles : _realmCombatCache.DEffectHandles;
            if ((uint)d.DescriptorIndex >= (uint)descs.Length) continue;
            int texH = handles[d.DescriptorIndex];
            if (texH < 0) continue;

            DEffectDescriptor desc = descs[d.DescriptorIndex];
            if (desc.Sequence.Length == 0 || desc.Frames.Count == 0) continue;
            int frameIdx = Math.Clamp(desc.Sequence[Math.Clamp((int)d.SeqIndex, 0, desc.Sequence.Length - 1)], 0, desc.Frames.Count - 1);
            var parts = desc.Frames[frameIdx];
            for (int p = 0; p < parts.Count; p++)
            {
                DEffectPartFrame pf = parts[p];
                DEffectSmallImage? sm = FindSmallImage(desc, pf.SmallId);
                if (sm == null || sm.W <= 0 || sm.H <= 0) continue;

                SpriteTransform tf = pf.Flip != 0 ? SpriteTransform.Mirror : SpriteTransform.None;
                float px = d.X + pf.Dx + sm.W * 0.5f;
                float py = d.Y + pf.Dy + sm.H * 0.5f;
                bool onTop = pf.OnTop != 0 || d.Layer == (byte)CombatEffectLayer.High;
                if (onTop)
                    TryPushRealmQuad(_realmHighVfxMesh!, ref _realmHighVfxBuf, ref highCount, MaxRealmVfxCap, texH, sm.X, sm.Y, sm.W, sm.H, px, py, tf, SpriteAnchorKind.Center, d.Alpha);
                else
                    TryPushRealmQuad(_realmLowVfxMesh!, ref _realmLowVfxBuf, ref lowCount, MaxRealmVfxCap, texH, sm.X, sm.Y, sm.W, sm.H, px, py, tf, SpriteAnchorKind.Center, d.Alpha);
            }
        }
    }

    private static DEffectSmallImage? FindSmallImage(DEffectDescriptor desc, int smallId)
    {
        var list = desc.SmallImages;
        if ((uint)smallId < (uint)list.Count && list[smallId].Id == smallId)
            return list[smallId];
        for (int i = 0; i < list.Count; i++)
            if (list[i].Id == smallId) return list[i];
        return null;
    }

    private void EmitProjectilesToBatches(
        RealmProjectilePool pool, float vMinX, float vMaxX, float vMinY, float vMaxY, ref int lowCount, ref int projCount)
    {
        if (_realmCatalog == null || pool.ActiveProjectileCount == 0) return;
        float alpha = Math.Clamp(RenderAlpha, 0f, 1f);

        for (int i = 0; i < pool.ActiveProjectileCount; i++)
        {
            ref readonly RealmProjectileSlot p = ref pool.Projectiles[i];
            float px = p.LastX != p.X ? p.LastX + (p.X - p.LastX) * alpha : p.X;
            float py = p.LastY != p.Y ? p.LastY + (p.Y - p.LastY) * alpha : p.Y;
            if (px < vMinX || px > vMaxX || py < vMinY || py > vMaxY) continue;

            SkillDefinition? skill = RealmProjectilePool.ResolveSkill(_realmCatalog, in p);
            if (skill == null) continue;
            var motion = (RealmProjectileMotionKind)p.MotionKind;

            if (motion == RealmProjectileMotionKind.SkyRain && !string.IsNullOrEmpty(skill.SkySpriteFile))
            {
                int skyH = _realmCombatCache.GetSkillSkyHandle(skill.ClassId, skill.SkillId);
                if (skyH < 0) continue;

                if (p.HasFlag(RealmProjectileFlags.IsIceShard))
                {
                    int frame = p.HasFlag(RealmProjectileFlags.IsIceShattering) ? Math.Clamp((int)(p.IceShatterIndex / 3f), 1, 3) : 0;
                    if (p.HasFlag(RealmProjectileFlags.IsIceShattering))
                        TryPushRealmQuad(_realmLowVfxMesh!, ref _realmLowVfxBuf, ref lowCount, MaxRealmVfxCap, skyH, 0, frame * 15, 13, 15, px, py, SpriteTransform.None, SpriteAnchorKind.Center, 1f);
                    else
                        TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, skyH, 0, frame * 15, 13, 15, px, py, SpriteTransform.None, SpriteAnchorKind.Center, 1f);
                    continue;
                }

                if (p.HasFlag(RealmProjectileFlags.IsBoulderArc))
                {
                    float shX = p.StartX + (p.TargetX - p.StartX) * p.ArcProgress;
                    float shY = p.StartY + (p.TargetY - p.StartY) * p.ArcProgress;
                    if (_realmCombatCache.ShadowHandle >= 0)
                        TryPushRealmQuad(_realmLowVfxMesh!, ref _realmLowVfxBuf, ref lowCount, MaxRealmVfxCap, _realmCombatCache.ShadowHandle, 0, 0, 16, 8, shX, shY, SpriteTransform.None, SpriteAnchorKind.Center, 0.75f);
                    TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, skyH, 0, 0, 50, 49, px, py, SpriteTransform.None, SpriteAnchorKind.Center, 1f);
                    continue;
                }

                bool isSword = skill.SkySpriteFile.Contains("kiem", StringComparison.OrdinalIgnoreCase);
                int w = isSword ? 12 : 13;
                int h = isSword ? 39 : 15;
                int fCount = isSword ? 2 : 4;
                int fy = ((p.LifeTicks / 3) % fCount) * h;
                TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, skyH, 0, fy, w, h, px, py,
                    SpriteTransform.None, isSword ? SpriteAnchorKind.BottomCenter : SpriteAnchorKind.Center, 1f);
                continue;
            }

            if (motion == RealmProjectileMotionKind.SkyRain && skill.SkyEffectId >= 0)
            {
                VfxSpriteData? skyFx = _realmCatalog.GetClassicEffect(skill.SkyEffectId);
                int skyFxH = _realmCombatCache.GetClassicEffectHandle(skill.SkyEffectId);
                if (skyFx != null && skyFxH >= 0 && skyFx.FrameWidth > 0 && skyFx.FrameHeight > 0)
                {
                    int frame = (p.LifeTicks / 3) % Math.Max(1, skyFx.FrameCount);
                    TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, skyFxH, 0, frame * skyFx.FrameHeight, skyFx.FrameWidth, skyFx.FrameHeight, px, py, SpriteTransform.None, SpriteAnchorKind.Center, 1f);
                    continue;
                }
            }

            if (p.HasFlag(RealmProjectileFlags.IsDao5FireColumn))
            {
                if (_realmCombatCache.ShadowHandle >= 0)
                    TryPushRealmQuad(_realmLowVfxMesh!, ref _realmLowVfxBuf, ref lowCount, MaxRealmVfxCap, _realmCombatCache.ShadowHandle, 0, 0, 16, 8, px, py, SpriteTransform.None, SpriteAnchorKind.Center, 0.7f);
                VfxSpriteData? fireFx = _realmCatalog.GetClassicEffect(15);
                int fireH = _realmCombatCache.GetClassicEffectHandle(15);
                if (fireFx != null && fireH >= 0)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int fIdx = ((p.LifeTicks + k) / 2) % Math.Max(1, fireFx.FrameCount);
                        TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, fireH, 0, fIdx * fireFx.FrameHeight, fireFx.FrameWidth, fireFx.FrameHeight,
                            px + (k - 1) * 6f, py + (k == 1 ? -12f : -6f), SpriteTransform.None, SpriteAnchorKind.Center, 1f);
                    }
                }
                continue;
            }

            // HelixWave draws its trail BEHIND dragon heads
            if (motion == RealmProjectileMotionKind.HelixWave && p.FirstTrailDot >= 0)
            {
                int trailId = p.HasFlag(RealmProjectileFlags.IsAscendingHelix) ? 8 : skill.TrailEffectId;
                VfxSpriteData? trailFx = trailId >= 0 ? _realmCatalog.GetClassicEffect(trailId) : null;
                int trailH = trailId >= 0 ? _realmCombatCache.GetClassicEffectHandle(trailId) : -1;
                if (trailFx != null && trailH >= 0 && trailFx.FrameWidth > 0 && trailFx.FrameHeight > 0)
                {
                    bool reversed = trailId == 29;
                    int cur = p.FirstTrailDot;
                    while (cur >= 0)
                    {
                        ref readonly HelixTrailDotSlot dot = ref pool.HelixDots[cur];
                        int follow = (int)dot.FollowTick;
                        int fIdx = reversed
                            ? Math.Clamp(17 - follow, 0, trailFx.FrameCount - 1)
                            : Math.Clamp(follow, 0, trailFx.FrameCount - 1);
                        TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, trailH, 0, fIdx * trailFx.FrameHeight, trailFx.FrameWidth, trailFx.FrameHeight, dot.X, dot.Y, SpriteTransform.None, SpriteAnchorKind.Center, 1f);
                        cur = dot.NextDot;
                    }
                }
            }

            int arrowId = RealmProjectilePool.ResolveArrowId(_realmCatalog, in p, skill);
            ArrowSpriteDef? arrow = arrowId >= 0 ? _realmCatalog.GetArrow(arrowId) : null;
            int arrowH = arrowId >= 0 ? _realmCombatCache.GetArrowHandle(arrowId) : -1;
            if (arrow == null || arrowH < 0) continue;

            int frameRow = arrow.IsAnimatedLoop
                ? p.LifeTicks % Math.Max(1, arrow.FrameCount)
                : Math.Clamp((int)p.Frame, 0, Math.Max(0, arrow.FrameCount - 1));
            SpriteTransform tf = arrow.IsAnimatedLoop ? SpriteTransform.None : (SpriteTransform)p.Transform;

            if (motion == RealmProjectileMotionKind.HelixWave)
            {
                TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, arrowH, 0, frameRow * arrow.FrameHeight, arrow.FrameWidth, arrow.FrameHeight, p.HelixX1, p.HelixY1, tf, SpriteAnchorKind.Center, 1f);
                TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, arrowH, 0, frameRow * arrow.FrameHeight, arrow.FrameWidth, arrow.FrameHeight, p.HelixX2, p.HelixY2, tf, SpriteAnchorKind.Center, 1f);
                if (p.HasFlag(RealmProjectileFlags.IsDoubleDragon))
                {
                    TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, arrowH, 0, frameRow * arrow.FrameHeight, arrow.FrameWidth, arrow.FrameHeight, p.HelixX3, p.HelixY3, tf, SpriteAnchorKind.Center, 1f);
                    TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, arrowH, 0, frameRow * arrow.FrameHeight, arrow.FrameWidth, arrow.FrameHeight, p.HelixX4, p.HelixY4, tf, SpriteAnchorKind.Center, 1f);
                }
            }
            else
            {
                TryPushRealmQuad(_realmProjMesh!, ref _realmProjBuf, ref projCount, MaxRealmProjCap, arrowH, 0, frameRow * arrow.FrameHeight, arrow.FrameWidth, arrow.FrameHeight, px, py, tf, SpriteAnchorKind.Center, 1f);
            }
        }
    }
}
