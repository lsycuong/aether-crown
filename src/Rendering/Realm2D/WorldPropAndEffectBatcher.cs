using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// Blittable sprite entry emitted into the Unified Y-Sort Pipeline (Phase 03 Props,
/// extended in Phase 06 &amp; 08 to interleave actors, mounts, pets, monsters, and NPCs).
/// </summary>
public struct WorldYSortSpriteItem
{
    public float DrawX, DrawY, Width, Height, SortY;
    public float AtlasPage, U0, V0, Du, Dv;
    public float TintR, TintG, TintB, Alpha;
    public byte FlipX, HitFlash, Kind;
    public int Order;
}

/// <summary>Pre-resolved GPU UV/size descriptor for one <c>table_item.json</c> world prop template.</summary>
public readonly struct WorldPropTemplateGpuInfo
{
    public readonly int TexHandle;
    public readonly float Page;
    public readonly float U0;
    public readonly float V0;
    public readonly float Du;
    public readonly float Dv;
    public readonly int Width;
    public readonly int Height;
    public readonly int OffsetX;
    public readonly int OffsetY;
    public readonly bool IsValid;

    public WorldPropTemplateGpuInfo(
        int texHandle,
        float page,
        float u0,
        float v0,
        float du,
        float dv,
        int width,
        int height,
        int offsetX,
        int offsetY)
    {
        TexHandle = texHandle;
        Page = page;
        U0 = u0;
        V0 = v0;
        Du = du;
        Dv = dv;
        Width = width;
        Height = height;
        OffsetX = offsetX;
        OffsetY = offsetY;
        IsValid = texHandle >= 0 && width > 0 && height > 0 && du > 0f && dv > 0f;
    }
}

/// <summary>
/// Zero-allocation collector and stable Y-sorter for world <c>table_item.json</c> props
/// (both <see cref="RwTmxMap.StaticDecorProps"/> via <see cref="RwTmxMap.StaticDecorPropIndex"/>
/// and live harvestable resources in <see cref="BuildingAndPropStore"/>).
/// Pure C# (no Godot dependency) — directly verified by 300-frame 0-alloc unit tests.
/// </summary>
public sealed class WorldPropAndEffectBatcher
{
    public const int DefaultCapacity = 16384;

    private WorldPropTemplateGpuInfo[] _templateLookup = Array.Empty<WorldPropTemplateGpuInfo>();
    private WorldYSortSpriteItem[] _scratchItems;
    private long[] _sortKeys;
    private int[] _sortIndices;

    public int Capacity => _scratchItems.Length;
    public int BoundTemplateCount { get; private set; }
    public ReadOnlySpan<WorldYSortSpriteItem> ScratchItems => _scratchItems;
    public ReadOnlySpan<int> SortedIndices => _sortIndices;

    public WorldPropAndEffectBatcher(int capacity = DefaultCapacity)
    {
        int cap = Math.Max(256, capacity);
        _scratchItems = new WorldYSortSpriteItem[cap];
        _sortKeys = new long[cap];
        _sortIndices = new int[cap];
    }

    /// <summary>
    /// Pre-resolves UV rects for all 363 <c>table_item.json</c> templates once at initialization.
    /// </summary>
    public void BindTemplates(
        RealmMasterCatalog catalog,
        Func<string, int> resolveWorldHandle,
        RealmSpriteAtlasPacker packer)
    {
        int maxId = catalog.PropsById.Length;
        var table = new WorldPropTemplateGpuInfo[maxId];
        int valid = 0;

        for (int id = 0; id < maxId; id++)
        {
            MapObjectProp? tpl = catalog.PropsById[id];
            if (tpl == null || !tpl.ImageAvailable || string.IsNullOrEmpty(tpl.ImageFile))
                continue;

            int handle = resolveWorldHandle($"objects/{tpl.ImageFile}");
            if (handle < 0) continue;

            ref readonly RealmAtlasRect rect = ref packer.GetRectRef(handle);
            if (!rect.IsValid) continue;

            int w = tpl.ImageWidth ?? rect.W;
            int h = tpl.ImageHeight ?? rect.H;
            table[id] = new WorldPropTemplateGpuInfo(
                handle,
                rect.Page,
                rect.U0,
                rect.V0,
                rect.Du,
                rect.Dv,
                w,
                h,
                tpl.OffsetX,
                tpl.OffsetY);
            valid++;
        }

        _templateLookup = table;
        BoundTemplateCount = valid;
    }

    /// <summary>
    /// Binds templates directly using synthetic/catalog metadata when running headless unit tests
    /// without decoding PNG pixels.
    /// </summary>
    public void BindTemplatesFromCatalogOnly(RealmMasterCatalog catalog, int pageSize = 2048)
    {
        int maxId = catalog.PropsById.Length;
        var table = new WorldPropTemplateGpuInfo[maxId];
        int valid = 0;
        float inv = 1f / Math.Max(64, pageSize);

        for (int id = 0; id < maxId; id++)
        {
            MapObjectProp? tpl = catalog.PropsById[id];
            if (tpl == null || !tpl.ImageAvailable || string.IsNullOrEmpty(tpl.ImageFile))
                continue;

            int w = tpl.ImageWidth ?? 24;
            int h = tpl.ImageHeight ?? 24;
            table[id] = new WorldPropTemplateGpuInfo(
                texHandle: id,
                page: 0f,
                u0: (id % 32) * 0.03125f,
                v0: (id / 32) * 0.03125f,
                du: w * inv,
                dv: h * inv,
                width: w,
                height: h,
                offsetX: tpl.OffsetX,
                offsetY: tpl.OffsetY);
            valid++;
        }

        _templateLookup = table;
        BoundTemplateCount = valid;
    }

    /// <summary>
    /// Zero-allocation visibility query over both static world props and live <see cref="BuildingAndPropStore"/>
    /// resources in <c>[viewMinX..viewMaxX, viewMinY..viewMaxY]</c>, writing directly into <paramref name="outputBuffer"/>.
    /// </summary>
    public int CollectVisiblePropsForYSort(
        RwTmxMap map,
        BuildingAndPropStore? liveProps,
        float viewMinX,
        float viewMinY,
        float viewMaxX,
        float viewMaxY,
        Span<WorldYSortSpriteItem> outputBuffer,
        FogOfWarSystem? fog = null,
        int viewerAlliance = -1,
        bool filterByFog = false,
        float nightFactor = 0f,
        bool sortOutput = true)
    {
        WorldPropTemplateGpuInfo[] lookup = _templateLookup;
        int lookupLen = lookup.Length;
        if (lookupLen == 0 || outputBuffer.Length == 0)
            return 0;

        int maxOut = outputBuffer.Length;
        int tw = map.TileWidth > 0 ? map.TileWidth : WorldWaterAnimation.DefaultTileSize;
        int th = map.TileHeight > 0 ? map.TileHeight : WorldWaterAnimation.DefaultTileSize;
        bool checkFog = filterByFog && fog != null && fog.FogEnabled && viewerAlliance >= 0;

        // Grow culling margins slightly so tall trees/houses anchored below the screen edge don't pop
        float cullMinX = viewMinX - 192f;
        float cullMinY = viewMinY - 224f;
        float cullMaxX = viewMaxX + 192f;
        float cullMaxY = viewMaxY + 224f;

        int count = 0;

        // 1. Static Decor / Village Architecture world props (via CSR 64x64 StaticDecorPropIndex)
        WorldPropSectorIndex staticIndex = map.StaticDecorPropIndex;
        List<WorldPlacedProp> staticProps = map.StaticDecorProps;
        if (staticIndex.SectorsX > 0 && staticIndex.SectorsY > 0 && staticProps.Count > 0)
        {
            int secPxW = staticIndex.SectorSize * tw;
            int secPxH = staticIndex.SectorSize * th;
            int minSx = Math.Clamp((int)MathF.Floor(cullMinX / secPxW), 0, staticIndex.SectorsX - 1);
            int maxSx = Math.Clamp((int)MathF.Floor(cullMaxX / secPxW), 0, staticIndex.SectorsX - 1);
            int minSy = Math.Clamp((int)MathF.Floor(cullMinY / secPxH), 0, staticIndex.SectorsY - 1);
            int maxSy = Math.Clamp((int)MathF.Floor(cullMaxY / secPxH), 0, staticIndex.SectorsY - 1);

            for (int sy = minSy; sy <= maxSy && count < maxOut; sy++)
            {
                for (int sx = minSx; sx <= maxSx && count < maxOut; sx++)
                {
                    ReadOnlySpan<int> secIndices = staticIndex.GetSectorPropIndices(sx, sy);
                    for (int i = 0; i < secIndices.Length && count < maxOut; i++)
                    {
                        WorldPlacedProp p = staticProps[secIndices[i]];
                        int tid = p.TemplateId;
                        if ((uint)tid >= (uint)lookupLen) continue;
                        ref readonly WorldPropTemplateGpuInfo info = ref lookup[tid];
                        if (!info.IsValid) continue;

                        float dx = p.DrawX;
                        float dy = p.DrawY;
                        if (dx + info.Width < viewMinX || dx > viewMaxX ||
                            dy + info.Height < viewMinY || dy > viewMaxY)
                            continue;

                        if (checkFog && fog!.GetTileState(viewerAlliance, p.TileX, p.TileY) == FogOfWarSystem.StateUnexplored)
                            continue;

                        outputBuffer[count] = new WorldYSortSpriteItem
                        {
                            DrawX = dx,
                            DrawY = dy,
                            Width = info.Width,
                            Height = info.Height,
                            SortY = p.SortY,
                            AtlasPage = info.Page,
                            U0 = info.U0,
                            V0 = info.V0,
                            Du = info.Du,
                            Dv = info.Dv,
                            TintR = 1f,
                            TintG = 1f,
                            TintB = 1f,
                            Alpha = 1f,
                            FlipX = 0,
                            HitFlash = 0,
                            Kind = (byte)RenderableKind.Prop,
                            Order = count
                        };
                        count++;
                    }
                }
            }
        }

        // 2. Harvestable Living Resource props (via BuildingAndPropStore CSR 64x64)
        if (liveProps != null && liveProps.ActiveCount > 0 && liveProps.SectorsX > 0 && liveProps.SectorsY > 0)
        {
            int secPxW = BuildingAndPropStore.SectorSize * tw;
            int secPxH = BuildingAndPropStore.SectorSize * th;
            int minSx = Math.Clamp((int)MathF.Floor(cullMinX / secPxW), 0, liveProps.SectorsX - 1);
            int maxSx = Math.Clamp((int)MathF.Floor(cullMaxX / secPxW), 0, liveProps.SectorsX - 1);
            int minSy = Math.Clamp((int)MathF.Floor(cullMinY / secPxH), 0, liveProps.SectorsY - 1);
            int maxSy = Math.Clamp((int)MathF.Floor(cullMaxY / secPxH), 0, liveProps.SectorsY - 1);

            for (int sy = minSy; sy <= maxSy && count < maxOut; sy++)
            {
                for (int sx = minSx; sx <= maxSx && count < maxOut; sx++)
                {
                    int sec = sy * liveProps.SectorsX + sx;
                    int start = liveProps.SectorStart[sec];
                    int end = liveProps.SectorStart[sec + 1];
                    for (int i = start; i < end && count < maxOut; i++)
                    {
                        int s = liveProps.SectorPropSlots[i];
                        if (!liveProps.IsActiveSlot(s)) continue;

                        int tid = liveProps.WorldTemplateId[s];
                        if ((uint)tid >= (uint)lookupLen) continue;
                        ref readonly WorldPropTemplateGpuInfo info = ref lookup[tid];
                        if (!info.IsValid) continue;

                        float baseDx = liveProps.DrawX[s];
                        float baseDy = liveProps.DrawY[s];
                        float baseW = info.Width;
                        float baseH = info.Height;
                        if (baseDx + baseW < viewMinX || baseDx > viewMaxX ||
                            baseDy + baseH < viewMinY || baseDy > viewMaxY)
                            continue;

                        if (checkFog && fog!.GetTileState(viewerAlliance, liveProps.TileX[s], liveProps.TileY[s]) == FogOfWarSystem.StateUnexplored)
                            continue;

                        ResourceNodeState vst = liveProps.VisualState[s];
                        PropKind pKind = liveProps.Kind[s];
                        float drawX = baseDx;
                        float drawY = baseDy;
                        float drawW = baseW;
                        float drawH = baseH;
                        float u0 = info.U0;
                        float v0 = info.V0;
                        float du = info.Du;
                        float dv = info.Dv;
                        float tr = 1f, tg = 1f, tb = 1f, alpha = 1f;
                        float sortY = liveProps.SortY[s];

                        if (vst == ResourceNodeState.Half)
                        {
                            // Scale down gently anchored at bottom-center + slight darkening
                            const float sc = 0.88f;
                            drawW = baseW * sc;
                            drawH = baseH * sc;
                            drawX = baseDx + (baseW - drawW) * 0.5f;
                            drawY = baseDy + (baseH - drawH);
                            tr = 0.86f; tg = 0.85f; tb = 0.84f;
                        }
                        else if (vst == ResourceNodeState.Regrowing)
                        {
                            // Young sapling / regenerating deposit anchored at bottom-center
                            const float sc = 0.56f;
                            drawW = baseW * sc;
                            drawH = baseH * sc;
                            drawX = baseDx + (baseW - drawW) * 0.5f;
                            drawY = baseDy + (baseH - drawH);
                            tr = 0.84f; tg = 0.94f; tb = 0.82f;
                            alpha = 0.88f;
                            sortY -= 6f;
                        }
                        else if (vst == ResourceNodeState.Depleted)
                        {
                            // Hide canopy, keep bottom 30% stump/base anchored at ground
                            const float stumpFrac = 0.30f;
                            drawH = MathF.Max(8f, baseH * stumpFrac);
                            drawW = baseW * 0.82f;
                            drawX = baseDx + (baseW - drawW) * 0.5f;
                            drawY = baseDy + (baseH - drawH);
                            v0 = info.V0 + info.Dv * (1f - stumpFrac);
                            dv = info.Dv * stumpFrac;
                            tr = 0.65f; tg = 0.62f; tb = 0.60f;
                            alpha = 0.78f;
                            sortY -= 12f;
                        }

                        // Subtle emissive highlight on active Aether deposits / glowing mushrooms at night
                        if (nightFactor > 0.05f && vst != ResourceNodeState.Depleted)
                        {
                            if (pKind == PropKind.AetherDeposit)
                            {
                                tr = MathF.Min(1.25f, tr + nightFactor * 0.22f);
                                tg = MathF.Min(1.30f, tg + nightFactor * 0.34f);
                                tb = MathF.Min(1.35f, tb + nightFactor * 0.44f);
                            }
                            else if (pKind == PropKind.MushroomTree)
                            {
                                tr = MathF.Min(1.18f, tr + nightFactor * 0.16f);
                                tg = MathF.Min(1.22f, tg + nightFactor * 0.24f);
                                tb = MathF.Min(1.28f, tb + nightFactor * 0.32f);
                            }
                        }

                        outputBuffer[count] = new WorldYSortSpriteItem
                        {
                            DrawX = drawX,
                            DrawY = drawY,
                            Width = drawW,
                            Height = drawH,
                            SortY = sortY,
                            AtlasPage = info.Page,
                            U0 = u0,
                            V0 = v0,
                            Du = du,
                            Dv = dv,
                            TintR = tr,
                            TintG = tg,
                            TintB = tb,
                            Alpha = alpha,
                            FlipX = 0,
                            HitFlash = 0,
                            Kind = (byte)RenderableKind.Prop,
                            Order = count
                        };
                        count++;
                    }
                }
            }
        }

        if (sortOutput && count > 1)
            SortStableBySortY(outputBuffer, count);

        return count;
    }

    /// <summary>
    /// Collects and stably sorts visible props into the internal scratch buffer with 0 heap allocation.
    /// </summary>
    public int CollectVisiblePropsIntoScratch(
        RwTmxMap map,
        BuildingAndPropStore? liveProps,
        float viewMinX,
        float viewMinY,
        float viewMaxX,
        float viewMaxY,
        FogOfWarSystem? fog = null,
        int viewerAlliance = -1,
        bool filterByFog = false,
        float nightFactor = 0f,
        bool sortOutput = true)
    {
        return CollectVisiblePropsForYSort(
            map, liveProps, viewMinX, viewMinY, viewMaxX, viewMaxY,
            _scratchItems.AsSpan(), fog, viewerAlliance, filterByFog, nightFactor, sortOutput);
    }

    /// <summary>
    /// Stable 0-alloc ascending sort by <see cref="WorldYSortSpriteItem.SortY"/> (tie-break by Kind, then Order).
    /// Props draw before entities at equal <c>SortY</c>.
    /// </summary>
    public void SortStableBySortY(Span<WorldYSortSpriteItem> items, int count)
    {
        if (count <= 1) return;
        EnsureSortScratch(count);

        for (int i = 0; i < count; i++)
        {
            ref readonly WorldYSortSpriteItem it = ref items[i];
            // Quantize SortY to 1/4 px precision shifted into unsigned 36-bit range + 4-bit Kind + 24-bit Order
            long qy = Math.Clamp((long)MathF.Round(it.SortY * 4f) + 0x1000_0000L, 0L, 0x0FFF_FFFF_FL);
            long key = (qy << 28) | ((long)(it.Kind & 0x0F) << 24) | ((uint)it.Order & 0x00FF_FFFFu);
            _sortKeys[i] = key;
            _sortIndices[i] = i;
        }

        Array.Sort(_sortKeys, _sortIndices, 0, count);

        // Permute into _scratchItems if items is external, or swap via temporary if items IS _scratchItems
        if (items.Overlaps(_scratchItems))
        {
            // In-place cycle permutation using _sortKeys as visited flags (0-alloc!)
            for (int i = 0; i < count; i++)
            {
                if (_sortIndices[i] == i || _sortIndices[i] < 0) continue;
                int cur = i;
                WorldYSortSpriteItem temp = items[cur];
                while (true)
                {
                    int next = _sortIndices[cur];
                    _sortIndices[cur] = -1;
                    if (next == i)
                    {
                        items[cur] = temp;
                        break;
                    }
                    items[cur] = items[next];
                    cur = next;
                }
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
                _scratchItems[i] = items[_sortIndices[i]];
            _scratchItems.AsSpan(0, count).CopyTo(items);
        }
    }

    private void EnsureSortScratch(int needed)
    {
        if (needed <= _sortKeys.Length) return;
        int cap = Math.Max(needed, _sortKeys.Length * 2);
        _scratchItems = new WorldYSortSpriteItem[cap];
        _sortKeys = new long[cap];
        _sortIndices = new int[cap];
    }
}
