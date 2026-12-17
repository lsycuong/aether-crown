using System;

namespace AetherCrown.Units;

public sealed partial class RwUnitRegistry
{
    private static void ResolveKinematicsImages(RwUnitDef def, Func<string, string, string?> check)
    {
        foreach (LegDef l in def.Legs)
        {
            l.ResolvedImageFootPath = check(l.ImageFoot, $"leg_{l.Name}.image_foot");
            l.ResolvedImageLegPath = check(l.ImageLeg, $"leg_{l.Name}.image_leg");
            l.ResolvedImageFootShadowPath = check(l.ImageFootShadow, $"leg_{l.Name}.image_foot_shadow");
        }
        foreach (ArmDef a in def.Arms)
        {
            a.ResolvedImageLegPath = check(a.ImageLeg, $"arm_{a.Name}.image_leg");
            a.ResolvedImageEndPath = check(a.ImageEnd, $"arm_{a.Name}.image_end");
            a.ResolvedImageEndShadowPath = check(a.ImageEndShadow, $"arm_{a.Name}.image_end_shadow");
        }
        foreach (DecalDef dec in def.Decals)
        {
            dec.ResolvedImagePath = check(dec.Image, $"decal_{dec.Name}.image");
            dec.ResolvedImageShadowPath = check(dec.ImageShadow, $"decal_{dec.Name}.image_shadow");
            dec.ResolvedImageStackPaths.Clear();
            foreach (string raw in dec.ImageStack)
            {
                string? p = check(raw, $"decal_{dec.Name}.imageStack");
                if (!string.IsNullOrEmpty(p)) dec.ResolvedImageStackPaths.Add(p);
            }
        }
    }
}
