using System;
using AetherCrown.Map;
using AetherCrown.RealmData;

namespace AetherCrown.Net;

public static partial class AcSaveGame
{
    private static RwTmxMap LoadProceduralFromUri(string uri, RealmMasterCatalog? catalog = null)
    {
        int w = OpenWorldGenerator.StandardWidth, h = OpenWorldGenerator.StandardHeight, seed = 4242;
        string body = uri.Length > 7 ? uri[7..] : "";
        int q = body.IndexOf('?');
        string dimPart = q >= 0 ? body[..q] : body;
        string queryPart = q >= 0 ? body[(q + 1)..] : "";
        int xIdx = dimPart.IndexOf('x');
        if (xIdx > 0) { int.TryParse(dimPart[..xIdx], out w); int.TryParse(dimPart[(xIdx + 1)..], out h); }
        if (queryPart.StartsWith("seed=", StringComparison.OrdinalIgnoreCase)) int.TryParse(queryPart[5..], out seed);
        return OpenWorldGenerator.Generate(w > 0 ? w : OpenWorldGenerator.StandardWidth, h > 0 ? h : OpenWorldGenerator.StandardHeight, seed, catalog: catalog);
    }
}
