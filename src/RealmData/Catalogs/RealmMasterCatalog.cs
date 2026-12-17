using System;
using System.Threading;
using System.Threading.Tasks;
using AetherCrown.IO;

namespace AetherCrown.RealmData;

/// <summary>
/// Boot-loaded master data catalog for all character/combat/companion and world JSONs.
/// Exposes flat <c>int</c>-indexed arrays for 0-alloc O(1) lookups in SimCore and MultiMesh hot paths.
/// </summary>
public sealed partial class RealmMasterCatalog
{
    public RealmVfsBridge Bridge { get; }
    public bool IsLoaded { get; private set; }

    private RealmMasterCatalog(RealmVfsBridge bridge)
    {
        Bridge = bridge;
    }

    /// <summary>
    /// Synchronously loads 100% of realm JSON catalogs once at boot from <paramref name="vfs"/>.
    /// </summary>
    public static RealmMasterCatalog Load(RwAssetVfs vfs)
    {
        var bridge = new RealmVfsBridge(vfs);
        var catalog = new RealmMasterCatalog(bridge);
        catalog.LoadCharacterDomain(bridge);
        catalog.LoadCombatDomain(bridge);
        catalog.LoadCompanionDomain(bridge);
        catalog.LoadWorldDomain(bridge);
        catalog.IsLoaded = true;
        return catalog;
    }

    /// <summary>
    /// Asynchronously loads 100% of realm JSON catalogs once at boot from <paramref name="vfs"/>.
    /// </summary>
    public static Task<RealmMasterCatalog> LoadAsync(RwAssetVfs vfs, CancellationToken ct = default)
    {
        return Task.Run(() => Load(vfs), ct);
    }
}
