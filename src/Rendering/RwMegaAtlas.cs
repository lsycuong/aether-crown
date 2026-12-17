using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

/// <summary>
/// Multi-page 4096x4096 GPU <see cref="Texture2DArray"/> Mega-Atlas backed by <see cref="RwMegaAtlasPacker"/>.
/// Automatically allocates standard (32x32 @ 128px) and hi-res (16x16 @ 256px) pages on demand
/// with zero sprite drops across vanilla units, multi-frame sheets, legs/arms/attachments, and external mods.
/// </summary>
public sealed partial class RwMegaAtlas
{
    public const int GridCols = RwMegaAtlasPacker.StandardGridCols;
    public const int CellSize = RwMegaAtlasPacker.StandardCellSize;
    public const int AtlasSize = RwMegaAtlasPacker.AtlasSize;

    private readonly RwMegaAtlasPacker _packer = new(allocatePixels: true);
    private readonly Dictionary<ushort, UnitVisualSpec> _specs = new();
    private UnitVisualSpec[] _fastSpecs = new UnitVisualSpec[2048];
    private readonly Dictionary<ushort, ImageTexture> _uiIcons = new();
    private readonly Dictionary<string, (int Slot, float BaseQuadSize)> _turretCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int Slot, float BaseQuadSize)> _wreakCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int Slot, float BaseQuadSize)> _backCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int Slot, float BaseQuadSize)> _shieldCache = new(StringComparer.OrdinalIgnoreCase);

    public Texture2DArray? AtlasTextureArray { get; private set; }
    public ImageTexture? AtlasTexture { get; private set; }
    public int PackedUnitCount { get; private set; }
    public int PackedPages => _packer.PackedPages;
    public int TotalPackedCells => _packer.TotalAllocatedCells;
    public int DroppedSpriteCount => _packer.DroppedCount;

    public RwMegaAtlas()
    {
        _packer.WarningCallback = msg => GD.PushWarning(msg);
    }

    public int GetCellIndex(ushort typeId) => GetVisualSpec(typeId).HullCell;

    public UnitVisualSpec GetVisualSpec(ushort typeId)
    {
        if (typeId < _fastSpecs.Length && _fastSpecs[typeId].HullQuadSize > 0f)
            return _fastSpecs[typeId];
        return _specs.TryGetValue(typeId, out var spec) ? spec : UnitVisualSpec.Default;
    }

    public ref readonly UnitVisualSpec GetVisualSpecRef(ushort typeId)
    {
        if ((uint)typeId < (uint)_fastSpecs.Length && _fastSpecs[typeId].HullQuadSize > 0f)
            return ref _fastSpecs[typeId];
        return ref UnitVisualSpec.Default;
    }

    public Texture2D? GetUnitIconTexture(ushort typeId)
        => _uiIcons.TryGetValue(typeId, out var tex) ? tex : null;

    public void BuildFromRegistry(RwAssetVfs vfs, RwUnitRegistry registry)
    {
        _packer.Reset();
        _specs.Clear();
        Array.Clear(_fastSpecs);
        foreach (ImageTexture iconTex in _uiIcons.Values)
            iconTex.Dispose();
        _uiIcons.Clear();
        _turretCache.Clear();
        _wreakCache.Clear();
        _backCache.Clear();
        _shieldCache.Clear();
        ClearKinematicsAssets();
        ClearModularRigAssets();
        PackedUnitCount = 0;

        PackStrategicAssets(vfs);
        PackModularRigParts(vfs);

        foreach (RwUnitDef def in registry.AllUnits)
            PackUnitInternal(vfs, def);

        UploadGpuTextures();
    }

    private void DisposeGpuTextures()
    {
        AtlasTextureArray?.Dispose();
        AtlasTextureArray = null;
        AtlasTexture?.Dispose();
        AtlasTexture = null;
    }

    /// <summary>
    /// Incrementally packs an additional unit (e.g. dynamically loaded external mod) and optionally re-uploads GPU pages.
    /// </summary>
    public void AppendUnit(RwAssetVfs vfs, RwUnitDef def, bool uploadGpu = true)
    {
        PackUnitInternal(vfs, def);
        if (uploadGpu)
            UploadGpuTextures();
    }

    /// <summary>
    /// Registers a runtime War-Forge custom unit visual spec (uses PartAtlasSheet.WarForgeChassis + WarForgeWeapons -> 0 extra GPU VRAM).
    /// </summary>
    public void RegisterDynamicWarForgeSpec(RwUnitDef def)
    {
        if (def.Core.WarForgeChassisId == 0) return;
        if ((uint)def.RuntimeTypeId < (uint)_fastSpecs.Length &&
            _fastSpecs[def.RuntimeTypeId].WarForgePacked != 0)
            return;

        byte ch = def.Core.WarForgeChassisId;
        ref readonly var chSpec = ref SimCore.WarForge.WarForgeCatalogs.GetChassis(ch);
        int baseSlot = ResolveRigPartSlot(Rig.PartAtlasSheet.WarForgeChassis, chSpec.AtlasCellCol, chSpec.AtlasCellRow, out float _);
        float visualHalfExtent = MathF.Max(14f, def.Core.Radius);
        ulong wfPacked = UnitVisualSpec.PackWarForge(
            ch, def.Core.WarForgeCoreId,
            def.Core.WarForgeWeapon0, def.Core.WarForgeWeapon1, def.Core.WarForgeWeapon2,
            def.Core.WarForgeAugmentId);
        var spec = new UnitVisualSpec(
            hullCell: baseSlot,
            hullFrameCount: 1,
            hullQuadSize: chSpec.CellSizePx >= 96 ? 68f : 52f,
            turretCell: 0,
            turretQuadSize: 0f,
            turretOffsetX: 0f,
            turretOffsetY: 0f,
            hasTurret: false,
            wreakCell: 0,
            wreakQuadSize: 0f,
            shadowOffsetX: 2f,
            shadowOffsetY: 2f,
            isBuilding: false,
            isAir: def.Movement.MovementType == MovementType.Air,
            showHealthBar: true,
            visualHalfExtent: visualHalfExtent,
            factionOwnerId: def.Core.FactionOwnerId,
            modularRigKindPlusOne: (byte)(1 + (byte)Rig.RigArchetypeKind.WarForgeCustom),
            warForgePacked: wfPacked);

        _specs[def.RuntimeTypeId] = spec;
        if (def.RuntimeTypeId >= _fastSpecs.Length)
            Array.Resize(ref _fastSpecs, Math.Max(_fastSpecs.Length * 2, def.RuntimeTypeId + 256));
        _fastSpecs[def.RuntimeTypeId] = spec;
    }

    public void UploadGpuTextures()
    {
        var pageImages = new Godot.Collections.Array<Godot.Image>();
        for (int i = 0; i < _packer.Pages.Count; i++)
        {
            var page = _packer.Pages[i];
            if (page.Pixels.Length == 0) continue;
            var img = Godot.Image.CreateFromData(AtlasSize, AtlasSize, false, Godot.Image.Format.Rgba8, page.Pixels);
            pageImages.Add(img);
        }

        if (pageImages.Count == 0) return;

        var texArr = new Texture2DArray();
        Error err = texArr.CreateFromImages(pageImages);
        AtlasTextureArray = err == Error.Ok ? texArr : null;
        AtlasTexture = err == Error.Ok ? null : ImageTexture.CreateFromImage(pageImages[0]);
        if (err != Error.Ok)
            GD.PushError($"[RwMegaAtlas] Failed to create Texture2DArray ({pageImages.Count} pages): {err}");

        for (int i = 0; i < pageImages.Count; i++)
            pageImages[i].Dispose();
        _packer.ReleaseAllCpuPixels();
    }

    private void PackUnitInternal(RwAssetVfs vfs, RwUnitDef def)
    {
        int hullSlot = 0;
        int hullFrameCount = 1;
        float hullQuadSize = 128f;
        float visualHalfExtent = MathF.Max(10f, def.Core.Radius);
        int backSlot = 0;
        float backQuadSize = 0f;
        int doorSlot = 0;
        float doorQuadSize = 0f;
        float doorOffsetX = 0f;
        float doorClosedY = 0f;
        float doorOpenY = 0f;
        float bayOffsetY = 0f;

        string? bodyPath = def.ResolvedBodyImagePath
            ?? (def.ReferencedImagePaths.Count > 0 ? def.ReferencedImagePaths[0] : null);

        float bldScaleBoost = def.Core.IsBuilding ? (def.Core.Radius >= 15f ? 1.55f : 1.15f) : 1f;
        float effImageScale = def.Graphics.ImageScale * bldScaleBoost;
        float effTurretScale = def.Graphics.TurretImageScale * bldScaleBoost;

        Godot.Image? backImg = null;
        if (!string.IsNullOrEmpty(def.ResolvedBackImagePath))
            TryLoadCachedCell(vfs, def.ResolvedBackImagePath, _backCache, effImageScale, out backSlot, out backQuadSize, out backImg);

        if (!string.IsNullOrWhiteSpace(def.Graphics.Image) &&
            !RwIniDocument.IsSentinelNone(def.Graphics.Image) &&
            bodyPath != null &&
            TryLoadPngAllFrames(vfs, bodyPath, def.Graphics.TotalFrames, out List<Godot.Image>? frames) &&
            frames != null && frames.Count > 0)
        {
            if (def.Core.IsBuilding && backImg != null)
                bayOffsetY = DetectFactoryBayCenterOffsetY(frames[0], backImg, effImageScale);

            Godot.Image uiComposed = backImg != null ? CompositeBackAndFront(backImg, frames[0]) : frames[0];
            _uiIcons[def.RuntimeTypeId] = ImageTexture.CreateFromImage(uiComposed);

            var rawFrames = new List<(byte[] Rgba, int Width, int Height)>(Math.Min(frames.Count, 32));
            int cap = Math.Min(frames.Count, 32);
            for (int f = 0; f < cap; f++)
                rawFrames.Add((frames[f].GetData(), frames[f].GetWidth(), frames[f].GetHeight()));

            if (_packer.TryPackFramesRgba(rawFrames, out int firstSlot, out int packedFrames, out float downScale, out int pw, out int ph))
            {
                hullSlot = firstSlot;
                hullFrameCount = packedFrames;
                int cellSz = RwMegaAtlasPacker.DecodeCellSize(firstSlot);
                hullQuadSize = (cellSz / downScale) * effImageScale;
                visualHalfExtent = MathF.Max(8f, MathF.Max(pw, ph) * (effImageScale / downScale) * 0.5f);
                PackedUnitCount++;
            }
        }

        if (def.Core.IsBuilding && def.Arms.Count > 0)
        {
            for (int aIdx = 0; aIdx < def.Arms.Count; aIdx++)
            {
                ArmDef arm = def.Arms[aIdx];
                if (string.IsNullOrEmpty(arm.ResolvedImageEndPath)) continue;
                if (arm.ResolvedImageEndPath.Contains("door", StringComparison.OrdinalIgnoreCase) || def.Core.CanBuildUnits.Count > 0)
                {
                    if (TryLoadCachedCell(vfs, arm.ResolvedImageEndPath, _backCache, effImageScale, out doorSlot, out doorQuadSize, out _))
                    {
                        doorOffsetX = arm.X * effImageScale;
                        doorClosedY = bayOffsetY > 4f ? (bayOffsetY - 4f * effImageScale) : (-arm.Y * effImageScale);
                        doorOpenY = doorClosedY - 12f * effImageScale;
                    }
                    break;
                }
            }
        }

        // Pack all per-turret sprites (shared turret PNGs consume 1 slot globally)
        int turretSlot = 0;
        float turretQuadSize = 0f;
        float turretOffX = def.Turrets.Count > 0 ? def.Turrets[0].X * effImageScale : 0f;
        float turretOffY = def.Turrets.Count > 0 ? def.Turrets[0].Y * effImageScale : 0f;
        bool hasTurret = false;
        TurretVisualSpec[]? multiTurrets = null;

        if (def.Turrets.Count > 0)
        {
            int tCap = Math.Min(def.Turrets.Count, CombatSystem.MaxTurretsPerUnit);
            bool anyVisible = false;
            var arr = new TurretVisualSpec[tCap];
            for (int t = 0; t < tCap; t++)
            {
                TurretDef td = def.Turrets[t];
                if (td.Invisible) continue;
                string? tPath = td.ResolvedImagePath;
                if (string.IsNullOrEmpty(tPath)) continue;

                if (TryLoadCachedCell(vfs, tPath, _turretCache, effTurretScale, out int tSlot, out float tQuad, out _))
                {
                    arr[t] = new TurretVisualSpec(
                        tSlot, tQuad,
                        td.X * effImageScale,
                        td.Y * effImageScale,
                        td.ImageDrawOffsetX * effImageScale,
                        td.ImageDrawOffsetY * effImageScale,
                        td.ImageApplyTeamColors ?? def.Graphics.TeamColorsOnTurret);
                    anyVisible = true;
                    if (!hasTurret)
                    {
                        turretSlot = tSlot;
                        turretQuadSize = tQuad;
                        turretOffX = arr[t].OffsetX;
                        turretOffY = arr[t].OffsetY;
                        hasTurret = true;
                    }
                }
            }
            if (anyVisible) multiTurrets = arr;
        }
        else if (!string.IsNullOrEmpty(def.ResolvedTurretImagePath) &&
                 TryLoadCachedCell(vfs, def.ResolvedTurretImagePath, _turretCache, effTurretScale, out int singleSlot, out float singleQuad, out _))
        {
            turretSlot = singleSlot;
            turretQuadSize = singleQuad;
            hasTurret = true;
        }

        // Pack shield bubble texture
        int shieldSlot = 0;
        float shieldQuadSize = 0f;
        if (def.Core.MaxShield > 0f)
        {
            string shieldPath = !string.IsNullOrEmpty(def.ResolvedShieldImagePath)
                ? def.ResolvedShieldImagePath
                : (vfs.Exists("assets/vfx/ripple.png") ? "assets/vfx/ripple.png" : "res/drawable/shield_mid.png");
            if (vfs.Exists(shieldPath) &&
                TryLoadCachedCell(vfs, shieldPath, _shieldCache, effImageScale, out int sc, out float sq, out _))
            {
                shieldSlot = sc;
                shieldQuadSize = MathF.Max(sq, visualHalfExtent * 2.4f);
            }
        }

        // Pack wreak sprite
        int wreakSlot = 0;
        float wreakQuadSize = 0f;
        if (!string.IsNullOrEmpty(def.ResolvedWreakImagePath))
            TryLoadCachedCell(vfs, def.ResolvedWreakImagePath, _wreakCache, effImageScale, out wreakSlot, out wreakQuadSize, out _);

        if (!string.IsNullOrEmpty(def.ResolvedIconPath) &&
            TryLoadPngFrame(vfs, def.ResolvedIconPath, 1, 0, out Godot.Image? iconImg) &&
            iconImg != null)
        {
            _uiIcons[def.RuntimeTypeId] = ImageTexture.CreateFromImage(iconImg);
        }

        UnitKinematicsSpec? kinSpec = BuildUnitKinematicsSpec(vfs, def);

        byte rigKindPlusOne = ResolveModularRigKindPlusOne(def);
        ulong wfPacked = def.Core.WarForgeChassisId > 0
            ? UnitVisualSpec.PackWarForge(def.Core.WarForgeChassisId, def.Core.WarForgeCoreId, def.Core.WarForgeWeapon0, def.Core.WarForgeWeapon1, def.Core.WarForgeWeapon2, def.Core.WarForgeAugmentId)
            : 0UL;
        var spec = new UnitVisualSpec(
            hullSlot, hullFrameCount, hullQuadSize,
            turretSlot, turretQuadSize, turretOffX, turretOffY, hasTurret,
            wreakSlot, wreakQuadSize,
            def.Graphics.ShadowOffsetX, def.Graphics.ShadowOffsetY,
            def.Core.IsBuilding, def.Movement.MovementType == MovementType.Air,
            def.Graphics.ShowHealthBar, visualHalfExtent,
            backSlot, backQuadSize,
            shieldSlot, shieldQuadSize,
            def.Graphics.SplastEffect || def.Movement.MovementType == MovementType.Water,
            multiTurrets,
            doorSlot, doorQuadSize, doorOffsetX, doorClosedY, doorOpenY, bayOffsetY,
            kinSpec,
            canCarryCargo: def.Core.MaxTransportingUnits > 0,
            isDirectional8: def.Graphics.Directional8,
            dirActionCols: (byte)def.Graphics.DirActionCols,
            factionOwnerId: def.Core.FactionOwnerId,
            modularRigKindPlusOne: rigKindPlusOne,
            warForgePacked: wfPacked);

        _specs[def.RuntimeTypeId] = spec;
        if (def.RuntimeTypeId >= _fastSpecs.Length)
            Array.Resize(ref _fastSpecs, Math.Max(_fastSpecs.Length * 2, def.RuntimeTypeId + 256));
        _fastSpecs[def.RuntimeTypeId] = spec;
    }

    private bool TryLoadCachedCell(
        RwAssetVfs vfs,
        string path,
        Dictionary<string, (int Slot, float BaseQuadSize)> cache,
        float scale,
        out int slot,
        out float quadSize,
        out Godot.Image? loadedImg)
    {
        loadedImg = null;
        if (cache.TryGetValue(path, out var cached))
        {
            slot = cached.Slot;
            quadSize = cached.BaseQuadSize * scale;
            return true;
        }
        if (TryLoadPngFrame(vfs, path, 1, 0, out Godot.Image? img) && img != null)
        {
            loadedImg = img;
            if (_packer.TryPackSingleRgba(img.GetData(), img.GetWidth(), img.GetHeight(), out slot, out float downScale, out _, out _))
            {
                float baseQuad = RwMegaAtlasPacker.DecodeCellSize(slot) / downScale;
                cache[path] = (slot, baseQuad);
                quadSize = baseQuad * scale;
                return true;
            }
        }
        slot = 0;
        quadSize = 0f;
        return false;
    }

    private static float DetectFactoryBayCenterOffsetY(Godot.Image frontImg, Godot.Image backImg, float scale)
    {
        int fw = frontImg.GetWidth(), fh = frontImg.GetHeight();
        int bw = backImg.GetWidth(), bh = backImg.GetHeight();
        int minX = (int)(fw * 0.36f), maxX = (int)(fw * 0.64f);
        int minY = (int)(fh * 0.52f), maxY = (int)(fh * 0.94f);
        int ox = (bw - fw) / 2;
        int oy = (bh - fh) / 2;

        float sumY = 0f;
        int count = 0;
        for (int y = minY; y < maxY; y++)
        {
            int by = y + oy;
            if ((uint)by >= (uint)bh) continue;
            for (int x = minX; x < maxX; x++)
            {
                int bx = x + ox;
                if ((uint)bx >= (uint)bw) continue;
                if (frontImg.GetPixel(x, y).A8 < 180 && backImg.GetPixel(bx, by).A8 > 128)
                {
                    sumY += y;
                    count++;
                }
            }
        }
        if (count == 0) return fh * 0.24f * scale;
        return ((sumY / count) - fh * 0.5f) * scale;
    }

    private static Godot.Image CompositeBackAndFront(Godot.Image back, Godot.Image front)
    {
        int w = Math.Max(back.GetWidth(), front.GetWidth());
        int h = Math.Max(back.GetHeight(), front.GetHeight());
        var outImg = Godot.Image.CreateEmpty(w, h, false, Godot.Image.Format.Rgba8);
        outImg.BlendRect(back, new Rect2I(0, 0, back.GetWidth(), back.GetHeight()), new Vector2I((w - back.GetWidth()) / 2, (h - back.GetHeight()) / 2));
        outImg.BlendRect(front, new Rect2I(0, 0, front.GetWidth(), front.GetHeight()), new Vector2I((w - front.GetWidth()) / 2, (h - front.GetHeight()) / 2));
        return outImg;
    }

    private static bool TryLoadPngAllFrames(RwAssetVfs vfs, string vfsPath, int totalFrames, out List<Godot.Image>? frames)
    {
        frames = null;
        if (!vfs.Exists(vfsPath)) return false;
        var srcImg = new Godot.Image();
        if (srcImg.LoadPngFromBuffer(vfs.ReadAllBytes(vfsPath)) != Error.Ok) return false;
        if (srcImg.GetFormat() != Godot.Image.Format.Rgba8) srcImg.Convert(Godot.Image.Format.Rgba8);

        int count = Math.Max(1, totalFrames);
        int frameW = Math.Max(1, srcImg.GetWidth() / count);
        int frameH = srcImg.GetHeight();
        frames = new List<Godot.Image>(count);
        if (count == 1 || frameW >= srcImg.GetWidth())
            frames.Add(srcImg);
        else
            for (int i = 0; i < count && i * frameW + frameW <= srcImg.GetWidth(); i++)
                frames.Add(srcImg.GetRegion(new Rect2I(i * frameW, 0, frameW, frameH)));
        return frames.Count > 0;
    }

    private static bool TryLoadPngFrame(RwAssetVfs vfs, string vfsPath, int totalFrames, int frameIdx, out Godot.Image? frame)
    {
        frame = null;
        if (!vfs.Exists(vfsPath)) return false;
        var srcImg = new Godot.Image();
        if (srcImg.LoadPngFromBuffer(vfs.ReadAllBytes(vfsPath)) != Error.Ok) return false;
        if (srcImg.GetFormat() != Godot.Image.Format.Rgba8) srcImg.Convert(Godot.Image.Format.Rgba8);

        int frames = Math.Max(1, totalFrames);
        int frameW = Math.Max(1, srcImg.GetWidth() / frames);
        int frameH = srcImg.GetHeight();
        int idx = Math.Clamp(frameIdx, 0, frames - 1);
        frame = frameW >= srcImg.GetWidth() ? srcImg : srcImg.GetRegion(new Rect2I(idx * frameW, 0, frameW, frameH));
        return true;
    }
}
