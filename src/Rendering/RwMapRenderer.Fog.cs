using System;
using Godot;

namespace AetherCrown.Rendering;

public partial class RwMapRenderer
{
    private const int FogWindowMaxDim = 512;

    private Sprite2D _fogSprite = null!;
    private ShaderMaterial? _fogShaderMat;
    private ImageTexture? _fogTexture;
    private byte[] _fogWindowR8 = Array.Empty<byte>();
    private byte[] _fogMaskData = Array.Empty<byte>();
    private int _fogTexWidth;
    private int _fogTexHeight;
    private int _lastUploadedFogVersion = -1;
    private int _lastUploadedAlliance = int.MinValue;
    private int _lastFogWinX = -1, _lastFogWinY = -1, _lastFogStep = -1;

    private void InitializeFogLayer()
    {
        _fogSprite = new Sprite2D
        {
            Name = "FogOfWarOverlay",
            Centered = false,
            Visible = false,
            ZIndex = 9,
            TextureFilter = TextureFilterEnum.Nearest
        };

        Shader? shader = ResourceLoader.Load<Shader>("res://shaders/rw_fog_of_war.gdshader");
        if (shader != null)
        {
            _fogShaderMat = new ShaderMaterial { Shader = shader };
            _fogSprite.Material = _fogShaderMat;
        }
        AddChild(_fogSprite);
    }

    public void InvalidateFogOverlay() => ResetFogOverlay();

    private void ResetFogOverlay()
    {
        _lastUploadedFogVersion = -1;
        _lastUploadedAlliance = int.MinValue;
        _lastFogWinX = -1;
        _lastFogWinY = -1;
        _lastFogStep = -1;
        if (_fogSprite != null)
            _fogSprite.Visible = false;
    }

    public void UpdateFogOverlay(SimCore.FogOfWarSystem fog, int viewerAlliance)
    {
        if (CurrentMap == null || !fog.FogEnabled)
        {
            _fogSprite.Visible = false;
            return;
        }

        int tw = CurrentMap.TileWidth;
        int th = CurrentMap.TileHeight;
        int mapW = fog.Width;
        int mapH = fog.Height;

        int winStartX = 0, winStartY = 0;
        int winW = mapW, winH = mapH;
        int stepTiles = 1;

        if (fog.IsSparseMode || mapW > FogWindowMaxDim || mapH > FogWindowMaxDim)
        {
            if (_camera != null)
            {
                Rect2 vis = _camera.GetVisibleWorldRect().Grow(tw * 24f);
                int minTx = Math.Clamp((int)MathF.Floor(vis.Position.X / tw), 0, mapW - 1);
                int maxTx = Math.Clamp((int)MathF.Ceiling(vis.End.X / tw), 0, mapW - 1);
                int minTy = Math.Clamp((int)MathF.Floor(vis.Position.Y / th), 0, mapH - 1);
                int maxTy = Math.Clamp((int)MathF.Ceiling(vis.End.Y / th), 0, mapH - 1);

                int spanX = Math.Max(64, maxTx - minTx + 1);
                int spanY = Math.Max(64, maxTy - minTy + 1);
                int maxSpan = Math.Max(spanX, spanY);
                stepTiles = 1;
                while ((maxSpan + stepTiles - 1) / stepTiles > FogWindowMaxDim)
                    stepTiles *= 2;

                winW = Math.Min(FogWindowMaxDim, Math.Max(1, (mapW + stepTiles - 1) / stepTiles));
                winH = Math.Min(FogWindowMaxDim, Math.Max(1, (mapH + stepTiles - 1) / stepTiles));

                int centerTx = (minTx + maxTx) >> 1;
                int centerTy = (minTy + maxTy) >> 1;
                winStartX = Math.Clamp(centerTx - ((winW * stepTiles) >> 1), 0, Math.Max(0, mapW - winW * stepTiles));
                winStartY = Math.Clamp(centerTy - ((winH * stepTiles) >> 1), 0, Math.Max(0, mapH - winH * stepTiles));
            }
            else
            {
                stepTiles = Math.Max(1, (Math.Max(mapW, mapH) + FogWindowMaxDim - 1) / FogWindowMaxDim);
                winW = (mapW + stepTiles - 1) / stepTiles;
                winH = (mapH + stepTiles - 1) / stepTiles;
            }
        }

        bool windowChanged = winStartX != _lastFogWinX || winStartY != _lastFogWinY || stepTiles != _lastFogStep;
        if (_lastUploadedFogVersion == fog.Version &&
            _lastUploadedAlliance == viewerAlliance &&
            !windowChanged &&
            _fogTexture != null)
        {
            _fogSprite.Visible = true;
            return;
        }

        long perfTs = RwFrameProfiler.BeginScope();
        try
        {
            int cellCount = winW * winH;
            byte[] grid;
            if (!fog.IsSparseMode && stepTiles == 1 && winStartX == 0 && winStartY == 0 && winW == mapW && winH == mapH)
            {
                grid = fog.GetOrCreateAllianceGrid(viewerAlliance);
            }
            else
            {
                if (_fogWindowR8.Length != cellCount)
                    _fogWindowR8 = new byte[cellCount];
                fog.FillWindowR8(viewerAlliance, winStartX, winStartY, winW, winH, stepTiles, _fogWindowR8);
                grid = _fogWindowR8;
            }

            if (_fogShaderMat != null)
            {
                using var img = Godot.Image.CreateFromData(winW, winH, false, Godot.Image.Format.R8, grid);
                if (_fogTexture == null || _fogTexWidth != winW || _fogTexHeight != winH)
                {
                    _fogTexture?.Dispose();
                    _fogTexture = ImageTexture.CreateFromImage(img);
                    _fogTexWidth = winW;
                    _fogTexHeight = winH;
                    _fogSprite.Texture = _fogTexture;
                }
                else
                {
                    _fogTexture.Update(img);
                }

                _fogShaderMat.SetShaderParameter("fog_tex", _fogTexture);
                _fogShaderMat.SetShaderParameter("map_tiles", new Vector2(winW, winH));
            }
            else
            {
                if (_fogMaskData.Length != cellCount * 4)
                    _fogMaskData = new byte[cellCount * 4];
                for (int i = 0; i < cellCount; i++)
                {
                    int p = i * 4;
                    _fogMaskData[p] = 0;
                    _fogMaskData[p + 1] = 0;
                    _fogMaskData[p + 2] = 0;
                    _fogMaskData[p + 3] = grid[i] switch
                    {
                        SimCore.FogOfWarSystem.StateVisible => 0,
                        SimCore.FogOfWarSystem.StateExplored => 125,
                        _ => 235
                    };
                }
                using var img = Godot.Image.CreateFromData(winW, winH, false, Godot.Image.Format.Rgba8, _fogMaskData);
                if (_fogTexture == null || _fogTexWidth != winW || _fogTexHeight != winH)
                {
                    _fogTexture?.Dispose();
                    _fogTexture = ImageTexture.CreateFromImage(img);
                    _fogTexWidth = winW;
                    _fogTexHeight = winH;
                    _fogSprite.Texture = _fogTexture;
                }
                else
                {
                    _fogTexture.Update(img);
                }
                _fogSprite.TextureFilter = TextureFilterEnum.Linear;
            }

            _fogSprite.Position = new Vector2(winStartX * tw, winStartY * th);
            _fogSprite.Scale = new Vector2(tw * stepTiles, th * stepTiles);
            _fogSprite.Visible = true;
            _lastUploadedFogVersion = fog.Version;
            _lastUploadedAlliance = viewerAlliance;
            _lastFogWinX = winStartX;
            _lastFogWinY = winStartY;
            _lastFogStep = stepTiles;
        }
        finally
        {
            RwFrameProfiler.EndScope(PerfScope.Fog, perfTs);
        }
    }
}
