using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

public sealed partial class RwMegaAtlas
{
    public enum StrategicIconKind : byte
    {
        Land = 0,
        LandExp = 1,
        Air = 2,
        Hover = 3,
        Water = 4,
        Underwater = 5,
        Builder = 6,
        Building = 7,
        BuildingTurret = 8,
        BuildingAirTurret = 9
    }

    private readonly Dictionary<string, (int Slot, float BaseQuadSize, int Width, int OpaqueHeight)> _kinCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly (int Cell, float QuadSize)[] _strategicIcons = new (int, float)[10];
    public ImageTexture? CloudNoiseTexture { get; private set; }

    public (int Cell, float QuadSize) GetStrategicIconSpec(RwUnitDef def)
    {
        StrategicIconKind kind = ClassifyStrategicIcon(def);
        var spec = _strategicIcons[(int)kind];
        return spec.Cell > 0 ? spec : _strategicIcons[(int)StrategicIconKind.Land];
    }

    private static StrategicIconKind ClassifyStrategicIcon(RwUnitDef def)
    {
        if (def.Core.IsBuilding)
        {
            if (def.Turrets.Count > 0 || def.Attack.CanAttack)
            {
                bool aaOnly = def.Attack.CanAttackFlyingUnits && !def.Attack.CanAttackLandUnits;
                return aaOnly ? StrategicIconKind.BuildingAirTurret : StrategicIconKind.BuildingTurret;
            }
            return StrategicIconKind.Building;
        }
        if (def.Core.IsBuilder) return StrategicIconKind.Builder;
        return def.Movement.MovementType switch
        {
            MovementType.Air => StrategicIconKind.Air,
            MovementType.Hover or MovementType.OverCliff or MovementType.OverCliffWater => StrategicIconKind.Hover,
            MovementType.Water => def.Core.MaxShield > 0f || def.Core.IsExperimental ? StrategicIconKind.Water : StrategicIconKind.Water,
            _ => def.Core.IsExperimental ? StrategicIconKind.LandExp : StrategicIconKind.Land
        };
    }

    private void ClearKinematicsAssets()
    {
        _kinCache.Clear();
        Array.Clear(_strategicIcons);
        CloudNoiseTexture = null;
    }

    private void PackStrategicAssets(RwAssetVfs vfs)
    {
        PackIcon(vfs, StrategicIconKind.Land, "res/drawable/unit_icon_land.png");
        PackIcon(vfs, StrategicIconKind.LandExp, "res/drawable/unit_icon_land_exp.png");
        PackIcon(vfs, StrategicIconKind.Air, "res/drawable/unit_icon_air.png");
        PackIcon(vfs, StrategicIconKind.Hover, "res/drawable/unit_icon_hover.png");
        PackIcon(vfs, StrategicIconKind.Water, "res/drawable/unit_icon_water.png");
        PackIcon(vfs, StrategicIconKind.Underwater, "res/drawable/unit_icon_underwater.png");
        PackIcon(vfs, StrategicIconKind.Builder, "res/drawable/unit_icon_builder.png");
        PackIcon(vfs, StrategicIconKind.Building, "res/drawable/unit_icon_building.png");
        PackIcon(vfs, StrategicIconKind.BuildingTurret, "res/drawable/unit_icon_building_turrent.png");
        PackIcon(vfs, StrategicIconKind.BuildingAirTurret, "res/drawable/unit_icon_building_air_turrent.png");

        const string noisePath = "res/drawable/noise.png";
        if (vfs.Exists(noisePath) && TryLoadPngFrame(vfs, noisePath, 1, 0, out Godot.Image? noiseImg) && noiseImg != null)
            CloudNoiseTexture = ImageTexture.CreateFromImage(noiseImg);
        else
            CloudNoiseTexture = BuildProceduralNoiseTexture();
    }

    private void PackIcon(RwAssetVfs vfs, StrategicIconKind kind, string path)
    {
        if (vfs.Exists(path) && TryLoadKinCell(vfs, path, 1.0f, out int cell, out float quad, out _, out _))
        {
            _strategicIcons[(int)kind] = (cell, quad);
            return;
        }

        // Procedural 12x12 cleanroom strategic silhouette fallback (replaces legacy res/drawable/unit_icon_*.png)
        const int sz = 12;
        byte[] rgba = new byte[sz * sz * 4];
        for (int y = 1; y < sz - 1; y++)
        {
            for (int x = 1; x < sz - 1; x++)
            {
                bool fill = kind switch
                {
                    StrategicIconKind.Air => Math.Abs(x - 6) + y <= 10 && y >= 2 && y <= 9,
                    StrategicIconKind.Hover => Math.Abs(x - 6) + Math.Abs(y - 6) <= 4,
                    StrategicIconKind.Water or StrategicIconKind.Underwater => Math.Abs(x - 6) <= 4 && y >= 4 && y <= 8,
                    StrategicIconKind.Building or StrategicIconKind.BuildingTurret or StrategicIconKind.BuildingAirTurret => x >= 2 && x <= 9 && y >= 2 && y <= 9,
                    StrategicIconKind.LandExp => x >= 1 && x <= 10 && y >= 1 && y <= 10,
                    _ => x >= 3 && x <= 8 && y >= 3 && y <= 8
                };
                if (!fill) continue;
                int p = (y * sz + x) * 4;
                rgba[p] = 245; rgba[p + 1] = 245; rgba[p + 2] = 245; rgba[p + 3] = 255;
            }
        }
        if (_packer.TryPackSingleRgba(rgba, sz, sz, out int pCell, out float downScale, out _, out _))
            _strategicIcons[(int)kind] = (pCell, RwMegaAtlasPacker.DecodeCellSize(pCell) / downScale);
    }

    private static ImageTexture BuildProceduralNoiseTexture()
    {
        const int n = 64;
        byte[] data = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float v = 0.5f + 0.25f * MathF.Sin(x * 0.1963f) * MathF.Cos(y * 0.1963f) + 0.15f * MathF.Sin((x + y) * 0.2945f);
                byte b = (byte)Math.Clamp((int)(v * 255f), 0, 255);
                int idx = (y * n + x) * 4;
                data[idx] = b; data[idx + 1] = b; data[idx + 2] = b; data[idx + 3] = 255;
            }
        }
        var img = Godot.Image.CreateFromData(n, n, false, Godot.Image.Format.Rgba8, data);
        return ImageTexture.CreateFromImage(img);
    }

    private UnitKinematicsSpec? BuildUnitKinematicsSpec(RwAssetVfs vfs, RwUnitDef def)
    {
        bool hasAnim = def.Animations.Count > 0 || def.Graphics.Animation.HasMoving || def.Graphics.Animation.HasIdle || def.Graphics.Animation.HasAttack;
        bool needSpec = def.Legs.Count > 0 || def.Arms.Count > 0 || def.Decals.Count > 0 || hasAnim ||
                        def.Graphics.LockBodyRotationWithMainTurret || def.Graphics.Animation.LockLegRotationWithMainTurret ||
                        def.Graphics.Animation.ImageBackAlwaysUseFullImage || def.Graphics.TeamColoringMode != 0;
        if (!needSpec) return null;

        float scale = def.Graphics.ImageScale;
        LegVisualSpec[]? legs = null;
        bool underAllLegs = false, overBodyLegs = false;
        if (def.Legs.Count > 0)
        {
            legs = new LegVisualSpec[def.Legs.Count];
            for (int i = 0; i < def.Legs.Count; i++)
            {
                LegDef l = def.Legs[i];
                int legCell = 0, footCell = 0, footShadowCell = 0;
                float legQuad = 0f, footQuad = 0f, footShadowQuad = 0f;
                int legW = 0, legH = 0;
                if (!string.IsNullOrEmpty(l.ResolvedImageLegPath))
                    TryLoadKinCell(vfs, l.ResolvedImageLegPath, scale, out legCell, out legQuad, out legW, out legH);
                if (!string.IsNullOrEmpty(l.ResolvedImageFootPath))
                    TryLoadKinCell(vfs, l.ResolvedImageFootPath, scale, out footCell, out footQuad, out _, out _);
                if (!string.IsNullOrEmpty(l.ResolvedImageFootShadowPath))
                    TryLoadKinCell(vfs, l.ResolvedImageFootShadowPath, scale, out footShadowCell, out footShadowQuad, out _, out _);

                if (l.DrawUnderAllUnits) underAllLegs = true;
                if (l.DrawOverBody) overBodyLegs = true;
                legs[i] = new LegVisualSpec(legCell, legQuad, legW * scale, legH * scale, footCell, footQuad, footShadowCell, footShadowQuad, l);
            }
        }

        ArmVisualSpec[]? arms = null;
        bool overBodyArms = false;
        if (def.Arms.Count > 0)
        {
            arms = new ArmVisualSpec[def.Arms.Count];
            for (int i = 0; i < def.Arms.Count; i++)
            {
                ArmDef a = def.Arms[i];
                int endCell = 0, endShadowCell = 0, legCell = 0;
                float endQuad = 0f, endShadowQuad = 0f, legQuad = 0f;
                if (!string.IsNullOrEmpty(a.ResolvedImageEndPath))
                    TryLoadKinCell(vfs, a.ResolvedImageEndPath, scale, out endCell, out endQuad, out _, out _);
                if (!string.IsNullOrEmpty(a.ResolvedImageEndShadowPath))
                    TryLoadKinCell(vfs, a.ResolvedImageEndShadowPath, scale, out endShadowCell, out endShadowQuad, out _, out _);
                if (!string.IsNullOrEmpty(a.ResolvedImageLegPath))
                    TryLoadKinCell(vfs, a.ResolvedImageLegPath, scale, out legCell, out legQuad, out _, out _);

                if (a.DrawOverBody) overBodyArms = true;
                arms[i] = new ArmVisualSpec(endCell, endQuad, endShadowCell, endShadowQuad, legCell, legQuad, a);
            }
        }

        DecalVisualSpec[]? allDecals = null, shDec = null, befDec = null, aftDec = null, topDec = null, uiDec = null;
        if (def.Decals.Count > 0)
        {
            var packed = new List<DecalVisualSpec>(def.Decals.Count);
            for (int i = 0; i < def.Decals.Count; i++)
            {
                DecalDef d = def.Decals[i];
                if (d.Layer == DecalLayer.Inactive) continue;
                string? imgPath = d.ResolvedImagePath ?? (d.ResolvedImageStackPaths.Count > 0 ? d.ResolvedImageStackPaths[0] : null);
                int cell = 0, frames = 1, shadowCell = 0;
                float quad = 0f, shadowQuad = 0f;
                float decScale = scale * d.ImageScale;

                if (!string.IsNullOrEmpty(imgPath))
                    TryLoadDecalCell(vfs, imgPath, d, decScale, out cell, out frames, out quad);
                if (!string.IsNullOrEmpty(d.ResolvedImageShadowPath))
                    TryLoadKinCell(vfs, d.ResolvedImageShadowPath, decScale, out shadowCell, out shadowQuad, out _, out _);

                if (cell > 0 || shadowCell > 0)
                    packed.Add(new DecalVisualSpec(cell, frames, quad, shadowCell, shadowQuad, d));
            }

            if (packed.Count > 0)
            {
                packed.Sort((a, b) => a.Def.Order.CompareTo(b.Def.Order));
                allDecals = packed.ToArray();
                shDec = FilterLayer(allDecals, DecalLayer.Shadow);
                befDec = FilterLayer(allDecals, DecalLayer.BeforeBody);
                aftDec = FilterLayer(allDecals, DecalLayer.AfterBody);
                topDec = FilterLayer(allDecals, DecalLayer.OnTop);
                uiDec = FilterLayer(allDecals, DecalLayer.BeforeUI);
            }
        }

        AnimationDef? movingAnim = null, idleAnim = null, attackAnim = null, queuedAnim = null, buildAnim = null, createdAnim = null;
        foreach (AnimationDef anim in def.Animations.Values)
        {
            foreach (string oa in anim.OnActions)
            {
                switch (oa)
                {
                    case "moving": movingAnim ??= anim; break;
                    case "idle": idleAnim ??= anim; break;
                    case "attack": attackAnim ??= anim; break;
                    case "queuedunits": queuedAnim ??= anim; break;
                    case "underconstruction": case "building": buildAnim ??= anim; break;
                    case "created": createdAnim ??= anim; break;
                }
            }
            if (anim.OnActionsQueuedUnitPlayAt >= 0f) queuedAnim ??= anim;
        }

        return new UnitKinematicsSpec
        {
            Legs = legs,
            Arms = arms,
            Decals = allDecals,
            ShadowDecals = shDec,
            BeforeBodyDecals = befDec,
            AfterBodyDecals = aftDec,
            OnTopDecals = topDec,
            BeforeUiDecals = uiDec,
            GraphicsAnim = def.Graphics.Animation,
            NamedAnims = def.Animations.Count > 0 ? def.Animations : null,
            MovingAnim = movingAnim,
            IdleAnim = idleAnim,
            AttackAnim = attackAnim,
            QueuedUnitsAnim = queuedAnim,
            BuildingAnim = buildAnim,
            CreatedAnim = createdAnim,
            LockBodyRotationWithMainTurret = def.Graphics.LockBodyRotationWithMainTurret,
            LockLegRotationWithMainTurret = def.Graphics.Animation.LockLegRotationWithMainTurret,
            ImageBackAlwaysUseFullImage = def.Graphics.Animation.ImageBackAlwaysUseFullImage,
            DrawUnderAllLegs = underAllLegs,
            DrawOverBodyLegs = overBodyLegs,
            DrawOverBodyArms = overBodyArms,
            TeamColoringMode = def.Graphics.TeamColoringMode
        };
    }

    private static DecalVisualSpec[]? FilterLayer(DecalVisualSpec[] src, DecalLayer layer)
    {
        int n = 0;
        for (int i = 0; i < src.Length; i++) if (src[i].Def.Layer == layer) n++;
        if (n == 0) return null;
        var res = new DecalVisualSpec[n];
        int w = 0;
        for (int i = 0; i < src.Length; i++) if (src[i].Def.Layer == layer) res[w++] = src[i];
        return res;
    }

    private bool TryLoadKinCell(RwAssetVfs vfs, string path, float scale, out int slot, out float quadSize, out int w, out int h)
    {
        if (_kinCache.TryGetValue(path, out var c))
        {
            slot = c.Slot;
            quadSize = c.BaseQuadSize * scale;
            w = c.Width;
            h = c.OpaqueHeight;
            return true;
        }
        if (TryLoadPngFrame(vfs, path, 1, 0, out Godot.Image? img) && img != null)
        {
            int iw = img.GetWidth(), ih = img.GetHeight();
            byte[] rgba = img.GetData();
            int minY = ih, maxY = -1;
            for (int y = 0; y < ih; y++)
            {
                int rowOff = y * iw * 4;
                for (int x = 0; x < iw; x++)
                {
                    if (rgba[rowOff + x * 4 + 3] > 20)
                    {
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                        break;
                    }
                }
            }
            int opaqueH = maxY >= minY ? (maxY - minY + 1) : ih;
            if (_packer.TryPackSingleRgba(rgba, iw, ih, out slot, out float downScale, out _, out _))
            {
                float baseQuad = RwMegaAtlasPacker.DecodeCellSize(slot) / downScale;
                _kinCache[path] = (slot, baseQuad, iw, opaqueH);
                quadSize = baseQuad * scale;
                w = iw;
                h = opaqueH;
                return true;
            }
        }
        slot = 0; quadSize = 0f; w = 0; h = 0;
        return false;
    }

    private bool TryLoadDecalCell(RwAssetVfs vfs, string path, DecalDef d, float scale, out int firstSlot, out int packedFrames, out float quadSize)
    {
        firstSlot = 0; packedFrames = 1; quadSize = 0f;
        if (d.TotalFrames <= 1 && d.FrameWidth <= 0)
        {
            bool ok = TryLoadKinCell(vfs, path, scale, out firstSlot, out quadSize, out _, out _);
            return ok;
        }
        if (!vfs.Exists(path)) return false;
        var srcImg = new Godot.Image();
        if (srcImg.LoadPngFromBuffer(vfs.ReadAllBytes(path)) != Error.Ok) return false;
        if (srcImg.GetFormat() != Godot.Image.Format.Rgba8) srcImg.Convert(Godot.Image.Format.Rgba8);
        int fw = d.FrameWidth > 0 ? d.FrameWidth : Math.Max(1, srcImg.GetWidth() / Math.Max(1, d.TotalFrames));
        int fh = d.FrameHeight > 0 ? d.FrameHeight : srcImg.GetHeight();
        int count = Math.Max(1, srcImg.GetWidth() / Math.Max(1, fw));
        int cap = Math.Min(count, 16);
        var raw = new List<(byte[] Rgba, int Width, int Height)>(cap);
        for (int i = 0; i < cap && i * fw + fw <= srcImg.GetWidth(); i++)
        {
            Godot.Image reg = fw >= srcImg.GetWidth() && fh >= srcImg.GetHeight() ? srcImg : srcImg.GetRegion(new Rect2I(i * fw, 0, fw, Math.Min(fh, srcImg.GetHeight())));
            raw.Add((reg.GetData(), reg.GetWidth(), reg.GetHeight()));
        }
        if (raw.Count > 0 && _packer.TryPackFramesRgba(raw, out firstSlot, out packedFrames, out float downScale, out _, out _))
        {
            quadSize = (RwMegaAtlasPacker.DecodeCellSize(firstSlot) / downScale) * scale;
            return true;
        }
        return false;
    }
}
