using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

public partial class RwVfxRenderer
{
    private const int ProjAtlasGrid = 8;
    private const int ProjCellSize = 64;
    private const int ProjAtlasPx = ProjAtlasGrid * ProjCellSize; // 512x512
    private const int ScorchAtlasGrid = 4;
    private const int ScorchCellSize = 128;
    private const int ScorchAtlasPx = ScorchAtlasGrid * ScorchCellSize; // 512x512
    private const int MaxScorchInstances = 512;

    private ImageTexture? _projAtlasTex;
    private ImageTexture? _scorchAtlasTex;
    private MultiMeshInstance2D? _scorchMeshNode;
    private MultiMesh? _scorchMesh;
    private float[] _scorchBuffer = Array.Empty<float>();
    private int _lastScorchCount = -1;
    private int _lastScorchFogVer = -1;
    private int _lastScorchAlliance = int.MinValue;
    private bool _lastScorchFilterFog;

    private readonly Dictionary<string, int> _customProjCells = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture2D> _beamTextures = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<ImageTexture> _explodeFrames = new();
    private readonly List<ImageTexture> _explodeLargeFrames = new();
    private readonly List<ImageTexture> _flameFrames = new();
    private readonly List<ImageTexture> _smokeBlackFrames = new();
    private readonly List<ImageTexture> _smokeWhiteFrames = new();
    private readonly List<ImageTexture> _scorchFrames = new();
    private readonly List<ImageTexture> _lightningShockFrames = new();

    private ImageTexture? _scorchNukeTex;
    private ImageTexture? _shockwaveTex;
    private ImageTexture? _shockwaveLargeTex;
    private ImageTexture? _shockwaveNormal256;
    private ImageTexture? _shockwaveNormal128;
    private ImageTexture? _shockwaveNormal64;
    private ImageTexture? _rippleTex;
    private ImageTexture? _beam1Tex;
    private ImageTexture? _beam2Tex;
    private ImageTexture? _beam3Tex;
    private ImageTexture? _beamStartTex;
    private ImageTexture? _beamEndTex;
    private ImageTexture? _meleeSlashTex;
    private ImageTexture? _fireBurstTex;
    private ImageTexture? _frostShatterTex;
    private ImageTexture? _aetherOverloadTex;
    private ImageTexture? _acidSplashTex;
    private ImageTexture? _telegraphRingTex;
    private ImageTexture? _craterScarTex;
    private ImageTexture? _scorchedScarTex;
    private ImageTexture? _brokenIceScarTex;

    public void LoadVfxSprites(RwAssetVfs vfs)
    {
        _vfs = vfs;
        _explodeFrames.Clear();
        _explodeLargeFrames.Clear();
        _flameFrames.Clear();
        _smokeBlackFrames.Clear();
        _smokeWhiteFrames.Clear();
        _scorchFrames.Clear();
        _lightningShockFrames.Clear();

        _meleeSlashTex = LoadSingleTexture(vfs, "assets/vfx/melee_slash.png");
        _fireBurstTex = LoadSingleTexture(vfs, "assets/vfx/fx_fire_burst.png");
        _frostShatterTex = LoadSingleTexture(vfs, "assets/vfx/fx_frost_shatter.png");
        _aetherOverloadTex = LoadSingleTexture(vfs, "assets/vfx/fx_aether_overload.png");
        _acidSplashTex = LoadSingleTexture(vfs, "assets/vfx/fx_acid_splash.png");
        _telegraphRingTex = LoadSingleTexture(vfs, "assets/vfx/fx_telegraph_ring.png");
        _craterScarTex = LoadSingleTexture(vfs, "assets/vfx/scar_crater.png");
        _scorchedScarTex = LoadSingleTexture(vfs, "assets/vfx/scar_scorched.png");
        _brokenIceScarTex = LoadSingleTexture(vfs, "assets/vfx/scar_broken_ice.png");

        _shockwaveNormal256 = LoadSingleTexture(vfs, "assets/vfx/shockwave_normal_256.png");
        _shockwaveNormal128 = LoadSingleTexture(vfs, "assets/vfx/shockwave_normal_128.png") ?? _shockwaveNormal256;
        _shockwaveNormal64 = LoadSingleTexture(vfs, "assets/vfx/shockwave_normal_64.png") ?? _shockwaveNormal128;
        _rippleTex = LoadSingleTexture(vfs, "assets/vfx/ripple.png");
        _shockwaveTex = _rippleTex;
        _shockwaveLargeTex = _rippleTex;

        _beam1Tex = LoadSingleTexture(vfs, "assets/vfx/beam1.png");
        _beam2Tex = _beam1Tex;
        _beam3Tex = _beam1Tex;
        _beamStartTex = _rippleTex;
        _beamEndTex = _fireBurstTex;

        BuildProjectileAtlas(vfs);
        BuildScorchAtlas();
    }

    public void BindRegistry(RwUnitRegistry registry)
    {
        _registry = registry;
        if (_vfs != null)
            BuildProjectileAtlas(_vfs);
    }

    private void BuildProjectileAtlas(RwAssetVfs vfs)
    {
        _customProjCells.Clear();
        _beamTextures.Clear();
        byte[] rgba = new byte[ProjAtlasPx * ProjAtlasPx * 4];

        BlitSingleVfxCell(vfs, "assets/vfx/proj_arrow.png", rgba, 0);
        BlitSingleVfxCell(vfs, "assets/vfx/proj_arcane.png", rgba, 1);
        BlitSingleVfxCell(vfs, "assets/vfx/proj_boulder.png", rgba, 2);
        BlitSingleVfxCell(vfs, "assets/vfx/proj_skyspear.png", rgba, 3);
        // Cell 32: crisp procedural glow fallback
        WriteGlowFallbackCell(rgba, 32);

        int nextCell = 33;
        if (_registry != null)
        {
            foreach (RwUnitDef def in _registry.AllUnits)
            {
                foreach (ProjectileDef pd in def.Projectiles)
                {
                    if (!string.IsNullOrEmpty(pd.ResolvedImagePath) &&
                        !_customProjCells.ContainsKey(pd.ResolvedImagePath) &&
                        nextCell < ProjAtlasGrid * ProjAtlasGrid &&
                        TryLoadPng(vfs, pd.ResolvedImagePath, out Godot.Image? pImg) && pImg != null)
                    {
                        BlitImageCenteredIntoAtlas(pImg, rgba, nextCell);
                        pImg.Dispose();
                        _customProjCells[pd.ResolvedImagePath] = nextCell++;
                    }
                    if (!string.IsNullOrEmpty(pd.ResolvedBeamImagePath) && !_beamTextures.ContainsKey(pd.ResolvedBeamImagePath))
                    {
                        ImageTexture? bt = LoadSingleTexture(vfs, pd.ResolvedBeamImagePath);
                        if (bt != null) _beamTextures[pd.ResolvedBeamImagePath] = bt;
                    }
                }
            }
        }

        using var atlasImg = Godot.Image.CreateFromData(ProjAtlasPx, ProjAtlasPx, false, Godot.Image.Format.Rgba8, rgba);
        _projAtlasTex?.Dispose();
        _projAtlasTex = ImageTexture.CreateFromImage(atlasImg);
        if (_projMeshNode != null)
        {
            _projMeshNode.Texture = _projAtlasTex;
            if (_projMeshNode.Material is ShaderMaterial sm)
            {
                sm.SetShaderParameter("use_mega_atlas", true);
                sm.SetShaderParameter("atlas_grid_cols", (float)ProjAtlasGrid);
            }
        }
    }

    private void BuildScorchAtlas()
    {
        byte[] rgba = new byte[ScorchAtlasPx * ScorchAtlasPx * 4];
        for (int i = 0; i < Math.Min(4, _scorchFrames.Count); i++)
        {
            using Godot.Image? img = _scorchFrames[i].GetImage();
            if (img != null) BlitImageIntoGrid(img, rgba, i, ScorchAtlasGrid, ScorchCellSize, ScorchAtlasPx);
        }
        if (_scorchNukeTex != null)
        {
            using Godot.Image? nImg = _scorchNukeTex.GetImage();
            if (nImg != null) BlitImageIntoGrid(nImg, rgba, 4, ScorchAtlasGrid, ScorchCellSize, ScorchAtlasPx);
        }
        // Cell 5: procedural fallback circle
        int cx0 = (5 % ScorchAtlasGrid) * ScorchCellSize + ScorchCellSize / 2;
        int cy0 = (5 / ScorchAtlasGrid) * ScorchCellSize + ScorchCellSize / 2;
        float rad = ScorchCellSize * 0.42f;
        for (int y = -ScorchCellSize / 2; y < ScorchCellSize / 2; y++)
            for (int x = -ScorchCellSize / 2; x < ScorchCellSize / 2; x++)
            {
                float d = MathF.Sqrt(x * x + y * y) / rad;
                if (d >= 1f) continue;
                byte a = (byte)(Math.Clamp(1f - d * d, 0f, 1f) * 140f);
                int dp = ((cy0 + y) * ScorchAtlasPx + (cx0 + x)) * 4;
                rgba[dp] = 20; rgba[dp + 1] = 18; rgba[dp + 2] = 16; rgba[dp + 3] = a;
            }

        if (_craterScarTex != null)
        {
            using Godot.Image? cImg = _craterScarTex.GetImage();
            if (cImg != null) BlitImageIntoGrid(cImg, rgba, 6, ScorchAtlasGrid, ScorchCellSize, ScorchAtlasPx);
        }
        if (_scorchedScarTex != null)
        {
            using Godot.Image? scImg = _scorchedScarTex.GetImage();
            if (scImg != null) BlitImageIntoGrid(scImg, rgba, 7, ScorchAtlasGrid, ScorchCellSize, ScorchAtlasPx);
        }
        if (_brokenIceScarTex != null)
        {
            using Godot.Image? biImg = _brokenIceScarTex.GetImage();
            if (biImg != null) BlitImageIntoGrid(biImg, rgba, 8, ScorchAtlasGrid, ScorchCellSize, ScorchAtlasPx);
        }

        using var sImg = Godot.Image.CreateFromData(ScorchAtlasPx, ScorchAtlasPx, false, Godot.Image.Format.Rgba8, rgba);
        _scorchAtlasTex?.Dispose();
        _scorchAtlasTex = ImageTexture.CreateFromImage(sImg);
        if (_scorchMeshNode != null)
            _scorchMeshNode.Texture = _scorchAtlasTex;
    }

    private void InitScorchPass(Shader shader)
    {
        _scorchMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = new QuadMesh { Size = new Vector2(1f, 1f) },
            CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
            InstanceCount = MaxScorchInstances,
            VisibleInstanceCount = 0
        };
        _scorchBuffer = new float[MaxScorchInstances * _stride];

        var mat = new ShaderMaterial { Shader = shader };
        mat.SetShaderParameter("use_instance_color", true);
        mat.SetShaderParameter("use_mega_atlas", true);
        mat.SetShaderParameter("atlas_grid_cols", (float)ScorchAtlasGrid);

        _scorchMeshNode = new MultiMeshInstance2D
        {
            Name = "ScorchMarksMultiMesh",
            Multimesh = _scorchMesh,
            Texture = _scorchAtlasTex,
            Material = mat,
            TextureFilter = TextureFilterEnum.Nearest,
            ZAsRelative = false,
            ZIndex = 1
        };
        AddChild(_scorchMeshNode);
    }

    private void ResetScorchCache()
    {
        _lastScorchCount = -1;
        if (_scorchMesh != null) _scorchMesh.VisibleInstanceCount = 0;
    }

    private void SyncScorchMesh()
    {
        if (_world == null || _scorchMesh == null) return;
        var scorches = _world.Combat.ScorchMarks;
        int total = scorches.Count;
        int fogVer = _world.Fog.Version;
        if (total == _lastScorchCount &&
            (!FilterByFog || (fogVer == _lastScorchFogVer && ViewerAlliance == _lastScorchAlliance)) &&
            FilterByFog == _lastScorchFilterFog)
        {
            return;
        }

        _lastScorchCount = total;
        _lastScorchFogVer = fogVer;
        _lastScorchAlliance = ViewerAlliance;
        _lastScorchFilterFog = FilterByFog;

        int written = 0;
        int limit = Math.Min(total, MaxScorchInstances);
        int stride = _stride;
        for (int i = 0; i < limit; i++)
        {
            VfxEvent sc = scorches[i];
            if (!IsFogTileVisible(sc.X1, sc.Y1, allowExplored: true)) continue;

            int cell;
            float size;
            float alpha;
            if (sc.Kind == VfxKind.CraterScar && _craterScarTex != null)
            {
                cell = 6;
                size = MathF.Max(28f, sc.Radius * 1.6f);
                alpha = 0.88f;
            }
            else if (sc.Kind == VfxKind.ScorchedScar && _scorchedScarTex != null)
            {
                cell = 7;
                size = MathF.Max(32f, sc.Radius * 1.5f);
                alpha = 0.85f;
            }
            else if (sc.Kind == VfxKind.BrokenIceScar && _brokenIceScarTex != null)
            {
                cell = 8;
                size = MathF.Max(28f, sc.Radius * 1.5f);
                alpha = 0.90f;
            }
            else if (sc.Radius >= 100f && _scorchNukeTex != null)
            {
                cell = 4;
                size = sc.Radius * 1.5f;
                alpha = 0.72f;
            }
            else if (_scorchFrames.Count > 0)
            {
                cell = Math.Abs((int)(sc.X1 + sc.Y1)) % Math.Min(4, _scorchFrames.Count);
                size = MathF.Max(26f, sc.Radius * 1.8f);
                alpha = 0.65f;
            }
            else
            {
                cell = 5;
                size = MathF.Max(20f, sc.Radius * 2f);
                alpha = 0.55f;
            }

            int off = written * stride;
            _scorchBuffer[off + 0] = size; _scorchBuffer[off + 1] = 0f; _scorchBuffer[off + 2] = 0f; _scorchBuffer[off + 3] = sc.X1;
            _scorchBuffer[off + 4] = 0f; _scorchBuffer[off + 5] = size; _scorchBuffer[off + 6] = 0f; _scorchBuffer[off + 7] = sc.Y1;
            if (stride >= 12) { _scorchBuffer[off + 8] = 1f; _scorchBuffer[off + 9] = 1f; _scorchBuffer[off + 10] = 1f; _scorchBuffer[off + 11] = alpha; }
            if (stride >= 16) { _scorchBuffer[off + 12] = 4f; _scorchBuffer[off + 13] = cell; _scorchBuffer[off + 14] = 0f; _scorchBuffer[off + 15] = 0f; }
            written++;
        }

        _scorchMesh.VisibleInstanceCount = written;
        if (written > 0)
            RenderingServer.MultimeshSetBuffer(_scorchMesh.GetRid(), _scorchBuffer);
    }

    private static void BlitSingleVfxCell(RwAssetVfs vfs, string vfsPath, byte[] dstAtlas, int cellIdx)
    {
        if (TryLoadPng(vfs, vfsPath, out Godot.Image? img) && img != null)
        {
            BlitImageCenteredIntoAtlas(img, dstAtlas, cellIdx);
            img.Dispose();
        }
    }

    private static void LoadHorizontalStrip(RwAssetVfs vfs, string vfsPath, int frameCount, List<ImageTexture> dst)
    {
        if (!TryLoadPng(vfs, vfsPath, out Godot.Image? img) || img == null) return;
        int count = Math.Max(1, frameCount);
        int fw = Math.Max(1, img.GetWidth() / count);
        int fh = img.GetHeight();
        for (int i = 0; i < count && i * fw + fw <= img.GetWidth(); i++)
        {
            using Godot.Image reg = img.GetRegion(new Rect2I(i * fw, 0, fw, fh));
            dst.Add(ImageTexture.CreateFromImage(reg));
        }
        img.Dispose();
    }

    private static ImageTexture? LoadSingleTexture(RwAssetVfs vfs, string vfsPath)
    {
        if (!TryLoadPng(vfs, vfsPath, out Godot.Image? img) || img == null) return null;
        var tex = ImageTexture.CreateFromImage(img);
        img.Dispose();
        return tex;
    }

    private static bool TryLoadPng(RwAssetVfs vfs, string vfsPath, out Godot.Image? img)
    {
        img = null;
        if (!vfs.Exists(vfsPath)) return false;
        var parsed = new Godot.Image();
        if (parsed.LoadPngFromBuffer(vfs.ReadAllBytes(vfsPath)) != Error.Ok) { parsed.Dispose(); return false; }
        if (parsed.GetFormat() != Godot.Image.Format.Rgba8) parsed.Convert(Godot.Image.Format.Rgba8);
        img = parsed;
        return true;
    }

    private static void BlitStripFramesIntoAtlas(RwAssetVfs vfs, string vfsPath, int frameCount, byte[] dst, int startCell)
    {
        if (!TryLoadPng(vfs, vfsPath, out Godot.Image? img) || img == null) return;
        int fw = Math.Max(1, img.GetWidth() / frameCount);
        int fh = img.GetHeight();
        for (int i = 0; i < frameCount && startCell + i < ProjAtlasGrid * ProjAtlasGrid; i++)
        {
            int sx = i * fw;
            if (sx + fw > img.GetWidth()) break;
            using Godot.Image reg = img.GetRegion(new Rect2I(sx, 0, fw, fh));
            BlitImageCenteredIntoAtlas(reg, dst, startCell + i);
        }
        img.Dispose();
    }

    private static void BlitImageCenteredIntoAtlas(Godot.Image src, byte[] dst, int cellIndex)
        => BlitImageIntoGrid(src, dst, cellIndex, ProjAtlasGrid, ProjCellSize, ProjAtlasPx);

    private static void BlitImageIntoGrid(Godot.Image src, byte[] dst, int cellIndex, int gridCols, int cellSize, int atlasPx)
    {
        Godot.Image img = src;
        bool ownDup = false;
        if (img.GetFormat() != Godot.Image.Format.Rgba8)
        {
            img = (Godot.Image)img.Duplicate();
            img.Convert(Godot.Image.Format.Rgba8);
            ownDup = true;
        }
        if (img.GetWidth() > cellSize || img.GetHeight() > cellSize)
        {
            float s = MathF.Min((float)cellSize / img.GetWidth(), (float)cellSize / img.GetHeight());
            if (!ownDup) { img = (Godot.Image)img.Duplicate(); ownDup = true; }
            img.Resize(Math.Max(1, (int)(img.GetWidth() * s)), Math.Max(1, (int)(img.GetHeight() * s)), Godot.Image.Interpolation.Nearest);
        }
        int ox = (cellIndex % gridCols) * cellSize + (cellSize - img.GetWidth()) / 2;
        int oy = (cellIndex / gridCols) * cellSize + (cellSize - img.GetHeight()) / 2;
        byte[] sData = img.GetData();
        int sw = img.GetWidth(), sh = img.GetHeight();
        for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
            {
                int sp = (y * sw + x) * 4;
                if (sData[sp + 3] == 0) continue;
                int dp = ((oy + y) * atlasPx + (ox + x)) * 4;
                dst[dp] = sData[sp]; dst[dp + 1] = sData[sp + 1]; dst[dp + 2] = sData[sp + 2]; dst[dp + 3] = sData[sp + 3];
            }
        if (ownDup) img.Dispose();
    }

    private static void WriteGlowFallbackCell(byte[] dst, int cellIndex)
    {
        int ox = (cellIndex % ProjAtlasGrid) * ProjCellSize + 20;
        int oy = (cellIndex / ProjAtlasGrid) * ProjCellSize + 24;
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 24; x++)
            {
                int dp = ((oy + y) * ProjAtlasPx + (ox + x)) * 4;
                byte a = (y >= 4 && y <= 11 && x >= 3 && x <= 20) ? (byte)255 : (byte)95;
                dst[dp] = 255; dst[dp + 1] = 255; dst[dp + 2] = 255; dst[dp + 3] = a;
            }
    }

    private float ResolveProjectileAtlasCell(ProjectileStore ps, int slot, out float quadPx)
    {
        if (ps.Kind[slot] == ProjectileKind.Nuke) { quadPx = 56f; return 24f; }

        RwUnitDef? uDef = _registry?.GetUnitById(ps.OwnerTypeId[slot]);
        if (uDef != null && ps.TurretIdx[slot] < uDef.Turrets.Count)
        {
            TurretDef td = uDef.Turrets[ps.TurretIdx[slot]];
            ProjectileDef? pd = td.CachedProjectile ??
                (!string.IsNullOrEmpty(td.ProjectileName) && uDef.ProjectilesByName.TryGetValue(td.ProjectileName, out var f) ? f : (uDef.Projectiles.Count > 0 ? uDef.Projectiles[0] : null));
            if (pd != null)
            {
                if (pd.HasCachedVfxAtlasCell)
                {
                    if (pd.CachedVfxAtlasCell >= 0)
                    {
                        quadPx = pd.CachedVfxQuadPx;
                        return pd.CachedVfxAtlasCell;
                    }
                }
                else
                {
                    pd.HasCachedVfxAtlasCell = true;
                    if (!string.IsNullOrEmpty(pd.ResolvedImagePath) && _customProjCells.TryGetValue(pd.ResolvedImagePath, out int cCell))
                    {
                        pd.CachedVfxAtlasCell = cCell;
                        pd.CachedVfxQuadPx = 36f;
                        quadPx = 36f;
                        return cCell;
                    }
                }
            }
        }

        int frame = ps.Frame[slot];
        if (frame >= 0) { quadPx = 30f; return frame < 24 ? frame : (frame % 12); }
        if (ps.Kind[slot] == ProjectileKind.Torpedo) { quadPx = 28f; return 14f; }
        if (ps.Kind[slot] == ProjectileKind.HomingMissile) { quadPx = 30f; return 4f; }
        if (ps.AreaRadius[slot] > 20f) { quadPx = 32f; return 9f; }
        quadPx = 26f;
        return 0f;
    }

    private void RegenerateLightningJitter(ActiveVisualFx fx)
    {
        for (int k = 0; k < 20; k++)
            fx.LightningJitter[k] = ((float)_rng.NextDouble() * 2f - 1f) * 10f;
    }

    private bool IsFogTileVisible(float wx, float wy, bool allowExplored = false)
    {
        if (!FilterByFog || _world == null || !_world.Fog.FogEnabled || _world.CurrentMap == null)
            return true;
        int tx = _world.Pathing.WorldToTileX(wx);
        int ty = _world.Pathing.WorldToTileY(wy);
        byte st = _world.Fog.GetTileState(ViewerAlliance, tx, ty);
        return allowExplored ? st != FogOfWarSystem.StateUnexplored : st == FogOfWarSystem.StateVisible;
    }
}
