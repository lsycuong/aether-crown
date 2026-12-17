using System;
using Godot;
using AetherCrown.IO;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Dungeons;
using AetherCrown.SimCore.Exploration;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private Texture2D?[] _vaultTileTex = new Texture2D?[4];
    private Texture2D? _vaultTrapsTex;
    private Texture2D? _waygatesDioramasTex;

    public void LoadSession12Textures(RwAssetVfs vfs)
    {
        _vaultTileTex[0] = LoadOverlayTex(vfs, "assets/dungeons/tiles_vault_rune.png");
        _vaultTileTex[1] = LoadOverlayTex(vfs, "assets/dungeons/tiles_vault_dragon.png");
        _vaultTileTex[2] = LoadOverlayTex(vfs, "assets/dungeons/tiles_vault_warren.png");
        _vaultTileTex[3] = LoadOverlayTex(vfs, "assets/dungeons/tiles_vault_spire.png");
        _vaultTrapsTex = LoadOverlayTex(vfs, "assets/dungeons/vault_traps_props_atlas.png");
        _waygatesDioramasTex = LoadOverlayTex(vfs, "assets/waygates/waygates_dioramas_atlas.png");
    }

    private static Texture2D? LoadOverlayTex(RwAssetVfs vfs, string path)
    {
        if (!vfs.Exists(path)) return null;
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(vfs.ReadAllBytes(path)) != Error.Ok) return null;
        if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);
        return ImageTexture.CreateFromImage(img);
    }

    private sealed partial class DungeonPoiUnderlayNode : Node2D
    {
        private readonly RwUnitBatchRenderer _owner;

        public DungeonPoiUnderlayNode(RwUnitBatchRenderer owner)
        {
            _owner = owner;
            TextureFilter = TextureFilterEnum.Nearest;
        }

        public override void _Draw()
        {
            if (_owner._world != null)
                DrawDungeonsAndWaygatesOverlays(_owner._world);
        }

        private void DrawDungeonsAndWaygatesOverlays(SimWorld world)
        {
            Vector2 camPos = _owner._camera?.Position ?? Vector2.Zero;
            float zoom = MathF.Max(0.15f, _owner._camera?.Zoom.X ?? 1f);
            Vector2 vpSize = _owner._camera?.GetViewportRect().Size ?? new Vector2(1280f, 720f);
            float halfW = (vpSize.X / zoom) * 0.55f + 96f;
            float halfH = (vpSize.Y / zoom) * 0.55f + 96f;
            float minWx = camPos.X - halfW, maxWx = camPos.X + halfW;
            float minWy = camPos.Y - halfH, maxWy = camPos.Y + halfH;

            byte viewArena = _owner.ViewArenaId;
            if (viewArena > 0)
            {
                DrawActiveDungeonArena(world, viewArena - 1, minWx, maxWx, minWy, maxWy);
                return;
            }

            // Overworld POIs: Vault Entrances, Waygates, WG_SEAL, Codex Monoliths, 8 Dioramas & Sealed Sanctums
            float tilePx = world.CurrentMap?.TileWidth ?? AetherCrown.Map.OpenWorldGenerator.TilePx;
            float wgTilePx = world.Waygates.TilePx;
            var dSys = world.Dungeons;
            for (int i = 0; i < dSys.VaultPoiCount; i++)
            {
                ref readonly var vp = ref dSys.VaultPois[i];
                float wx = (vp.TileX + 0.5f) * DungeonSystem.GridTilePx;
                float wy = (vp.TileY + 0.5f) * DungeonSystem.GridTilePx;
                if (wx < minWx || wx > maxWx || wy < minWy || wy > maxWy) continue;

                if (_owner._vaultTrapsTex != null)
                {
                    // Row 3 Col 0 (0, 144, 48, 48) = vault_entrance
                    DrawTextureRectRegion(_owner._vaultTrapsTex, new Rect2(wx - 24f, wy - 24f, 48f, 48f), new Rect2(0f, 144f, 48f, 48f));
                }
                else
                {
                    DrawRect(new Rect2(wx - 18f, wy - 18f, 36f, 36f), new Color(0.32f, 0.24f, 0.45f, 0.9f), true);
                }
                bool locked = world.TickNumber < vp.LockoutUntilTick;
                DrawArc(new Vector2(wx, wy), 26f, 0f, Mathf.Tau, 24, locked ? new Color(0.6f, 0.3f, 0.3f, 0.7f) : new Color(0.4f, 0.92f, 1.0f, 0.85f), 2.0f);
            }

            var wgSys = world.Waygates;
            for (int i = 0; i < wgSys.WaygateCount; i++)
            {
                ref readonly var g = ref wgSys.Waygates[i];
                if (g.ActiveSlot == 0) continue;
                float wx = (g.TileX + 0.5f) * wgTilePx;
                float wy = (g.TileY + 0.5f) * wgTilePx;
                if (wx < minWx || wx > maxWx || wy < minWy || wy > maxWy) continue;

                int col = Math.Clamp((int)g.Tier - 1, 0, 3);
                if (_owner._waygatesDioramasTex != null)
                {
                    DrawTextureRectRegion(_owner._waygatesDioramasTex, new Rect2(wx - 36f, wy - 36f, 72f, 72f), new Rect2(col * 96f, 0f, 96f, 96f));
                }
                Color ringCol = (g.StateFlags & WaygateFlags.Channeling) != 0
                    ? new Color(1.0f, 0.86f, 0.28f, 0.95f)
                    : ((g.StateFlags & WaygateFlags.DormantNoFuel) != 0 ? new Color(0.65f, 0.35f, 0.35f, 0.7f) : new Color(0.28f, 0.92f, 1.0f, 0.85f));
                DrawArc(new Vector2(wx, wy), 38f, 0f, Mathf.Tau, 28, ringCol, 2.2f);
                if (_owner.SelectedWaygateIdx == i)
                    DrawArc(new Vector2(wx, wy), 45f, 0f, Mathf.Tau, 32, new Color(1.0f, 0.90f, 0.25f, 0.96f), 2.8f);
            }

            for (int i = 0; i < wgSys.SealPillarCount; i++)
            {
                ref readonly var pil = ref wgSys.SealPillars[i];
                if (pil.Active == 0) continue;
                float wx = (pil.TileX + 0.5f) * wgTilePx, wy = (pil.TileY + 0.5f) * wgTilePx;
                if (wx < minWx - 580f || wx > maxWx + 580f || wy < minWy - 580f || wy > maxWy + 580f) continue;
                if (_owner._waygatesDioramasTex != null)
                    DrawTextureRectRegion(_owner._waygatesDioramasTex, new Rect2(wx - 30f, wy - 30f, 60f, 60f), new Rect2(0f, 96f, 96f, 96f));
                DrawArc(new Vector2(wx, wy), WaygateAndSecretsCatalogs.SealRadiusTiles * wgTilePx, 0f, Mathf.Tau, 48, new Color(1.0f, 0.25f, 0.45f, 0.28f), 2.0f);
            }

            for (int i = 0; i < wgSys.CodexNodeCount; i++)
            {
                ref readonly var cn = ref wgSys.CodexNodes[i];
                if (cn.Active == 0) continue;
                float wx = (cn.TileX + 0.5f) * wgTilePx, wy = (cn.TileY + 0.5f) * wgTilePx;
                if (wx < minWx || wx > maxWx || wy < minWy || wy > maxWy) continue;

                if (cn.IsDiorama != 0 && _owner._waygatesDioramasTex != null)
                {
                    int dioIdx = Math.Clamp(cn.DioramaId - 1, 0, 7);
                    int atlasCell = 6 + dioIdx; // Cells 6..13 in 4x4 grid
                    DrawTextureRectRegion(_owner._waygatesDioramasTex, new Rect2(wx - 32f, wy - 32f, 64f, 64f),
                        new Rect2((atlasCell % 4) * 96f, (atlasCell / 4) * 96f, 96f, 96f));
                }
                else if (_owner._vaultTrapsTex != null)
                {
                    DrawTextureRectRegion(_owner._vaultTrapsTex, new Rect2(wx - 20f, wy - 20f, 40f, 40f), new Rect2(48f, 144f, 48f, 48f));
                }
            }

            for (int i = 0; i < wgSys.SanctumCount; i++)
            {
                ref readonly var san = ref wgSys.Sanctums[i];
                if (san.Active == 0) continue;
                float wx = (san.TileX + 0.5f) * wgTilePx, wy = (san.TileY + 0.5f) * wgTilePx;
                if (wx < minWx || wx > maxWx || wy < minWy || wy > maxWy) continue;
                if (_owner._vaultTrapsTex != null)
                    DrawTextureRectRegion(_owner._vaultTrapsTex, new Rect2(wx - 28f, wy - 28f, 56f, 56f), new Rect2(96f, 144f, 48f, 48f));
                DrawArc(new Vector2(wx, wy), 32f, 0f, Mathf.Tau, 24, san.Solved != 0 ? new Color(0.4f, 1f, 0.5f, 0.8f) : new Color(1.0f, 0.82f, 0.25f, 0.8f), 2.0f);
            }
        }

        private void DrawActiveDungeonArena(SimWorld world, int slot, float minWx, float maxWx, float minWy, float maxWy)
        {
            var dSys = world.Dungeons;
            if ((uint)slot >= DungeonCatalogs.MaxArenaSlots) return;
            ref readonly var ar = ref dSys.Arenas[slot];
            if (ar.Active == 0) return;

            int dim = ar.SubMapTiles;
            int tx0 = Math.Max(0, (int)(minWx / 20f));
            int tx1 = Math.Min(dim - 1, (int)(maxWx / 20f));
            int ty0 = Math.Max(0, (int)(minWy / 20f));
            int ty1 = Math.Min(dim - 1, (int)(maxWy / 20f));

            Texture2D? tileTex = _owner._vaultTileTex[Math.Clamp((int)ar.Archetype, 0, 3)];
            DrawRect(new Rect2(minWx, minWy, maxWx - minWx, maxWy - minWy), new Color(0.06f, 0.05f, 0.09f, 1f), true);

            if ((tx1 - tx0) <= 96 && (ty1 - ty0) <= 64)
            {
                for (int ty = ty0; ty <= ty1; ty++)
                {
                    for (int tx = tx0; tx <= tx1; tx++)
                    {
                        bool floor = dSys.IsArenaPassable((byte)(slot + 1), tx, ty);
                        var dst = new Rect2(tx * 20f, ty * 20f, 20f, 20f);
                        if (tileTex != null)
                        {
                            float u = floor ? (((tx + ty) & 3) == 0 ? 64f : 0f) : 32f;
                            DrawTextureRectRegion(tileTex, dst, new Rect2(u, 0f, 32f, 32f));
                        }
                        else
                        {
                            DrawRect(dst, floor ? new Color(0.22f, 0.20f, 0.26f, 1f) : new Color(0.09f, 0.08f, 0.12f, 1f), true);
                        }
                    }
                }
            }

            // Draw 12 Traps (TR_01..TR_12)
            int tBase = slot * DungeonCatalogs.MaxTrapsPerArena;
            for (int i = 0; i < DungeonCatalogs.MaxTrapsPerArena; i++)
            {
                ref readonly var tr = ref dSys.Traps[tBase + i];
                if (tr.Active == 0 || tr.Revealed == 0) continue;
                if (tr.WorldX < minWx || tr.WorldX > maxWx || tr.WorldY < minWy || tr.WorldY > maxWy) continue;

                int cell = Math.Clamp((int)tr.Kind - 1, 0, 11);
                if (_owner._vaultTrapsTex != null)
                {
                    DrawTextureRectRegion(_owner._vaultTrapsTex, new Rect2(tr.WorldX - 24f, tr.WorldY - 24f, 48f, 48f),
                        new Rect2((cell % 4) * 48f, (cell / 4) * 48f, 48f, 48f));
                }
                if (tr.Kind == VaultTrapKind.WardPylon)
                    DrawArc(new Vector2(tr.WorldX, tr.WorldY), 96f, 0f, Mathf.Tau, 32, new Color(0.28f, 0.90f, 1.0f, 0.55f), 2.0f);
                else if (tr.Kind == VaultTrapKind.RecallCircle)
                    DrawArc(new Vector2(tr.WorldX, tr.WorldY), 42f, 0f, Mathf.Tau, 28, ar.BossCleared != 0 ? new Color(0.35f, 1.0f, 0.55f, 0.9f) : new Color(0.55f, 0.55f, 0.6f, 0.45f), 2.5f);
            }
        }
    }
}

