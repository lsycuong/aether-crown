using System;
using System.Collections.Generic;
using System.Linq;
using AetherCrown.IO;
using AetherCrown.UI;

namespace AetherCrown.Units;

/// <summary>
/// Loads and validates all .ini units from Aether Crown (`assets/aether_crown/units/`) and built-in void leviathans
/// using RwAssetVfs (supports both encrypted .acpack and loose dev files).
/// </summary>
public sealed partial class RwUnitRegistry
{
    private readonly RwAssetVfs _vfs;
    public StringsLoader Strings { get; } = new();

    public List<RwUnitDef> AllUnits { get; } = new();
    public Dictionary<string, RwUnitDef> UnitsByName { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ResourceDef> GlobalResources { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ParseErrors { get; } = new();
    public List<string> MissingImages { get; } = new();
    public List<string> LegacyPurgedImages { get; } = new();

    public bool IsGlobalResource(string name) => !string.IsNullOrWhiteSpace(name) && GlobalResources.ContainsKey(name);

    public int VanillaCount { get; private set; }
    public int AbyssalCount { get; private set; }
    public int EmpireSession9Count { get; private set; }
    public int TitansAndNavalCount { get; private set; }
    public int HardcodedVanillaCount { get; private set; }
    public int ModCount { get; private set; }
    public int DontLoadTemplateCount { get; private set; }

    public Dictionary<ushort, RwUnitDef> UnitsById { get; } = new();
    private readonly RwUnitDef?[] _fastById = new RwUnitDef?[2048];

    public RwUnitRegistry(RwAssetVfs vfs)
    {
        _vfs = vfs ?? throw new ArgumentNullException(nameof(vfs));
    }

    public RwUnitDef RegisterSyntheticUnit(string rawIni, string vfsPath = "synthetic/unit.ini", string modName = "test")
    {
        RwIniDocument doc = RwIniDocument.ParseRaw(vfsPath, modName, rawIni);
        RwUnitDef def = RwUnitDef.FromIniDocument(doc, modName);
        RegisterOrOverrideDef(def, new[] { "assets/aether_crown" }, "assets/aether_crown");
        MergeBuiltFromLinks();
        return def;
    }

    public void LoadAll(bool includeVoidLeviathans = false, bool includeHardcodedVanilla = false)
    {
        AllUnits.Clear();
        UnitsByName.Clear();
        GlobalResources.Clear();
        UnitsById.Clear();
        Array.Clear(_fastById);
        ParseErrors.Clear();
        MissingImages.Clear();
        LegacyPurgedImages.Clear();
        VanillaCount = 0;
        AbyssalCount = 0;
        EmpireSession9Count = 0;
        TitansAndNavalCount = 0;
        HardcodedVanillaCount = 0;
        ModCount = 0;
        DontLoadTemplateCount = 0;
        Strings.Load(_vfs);

        // 1. Primary Aether Crown units under assets/aether_crown/units/
        foreach (string iniPath in _vfs.EnumerateFiles("assets/aether_crown/units", ".ini"))
        {
            int before = AllUnits.Count;
            TryRegisterUnit(iniPath, modRootPrefix: "assets/aether_crown/units", modName: "aether_crown", isMod: false);
            if (AllUnits.Count > before &&
                (iniPath.Contains("/enclaves/", StringComparison.OrdinalIgnoreCase) ||
                 iniPath.Contains("/beasts/", StringComparison.OrdinalIgnoreCase)))
            {
                VanillaCount = Math.Max(0, VanillaCount - 1);
                EmpireSession9Count++;
            }
            else if (AllUnits.Count > before &&
                (iniPath.Contains("/titans/", StringComparison.OrdinalIgnoreCase) ||
                 iniPath.Contains("/naval_sky/", StringComparison.OrdinalIgnoreCase)))
            {
                VanillaCount = Math.Max(0, VanillaCount - 1);
                TitansAndNavalCount++;
            }
        }

        // 1b. Abyssal Wyrmbrood faction, 5 Hives, 7 World Bosses & Arena Objectives
        foreach (string iniPath in _vfs.EnumerateFiles("assets/aether_crown/abyssal", ".ini"))
        {
            int before = AllUnits.Count;
            TryRegisterUnit(iniPath, modRootPrefix: "assets/aether_crown/abyssal", modName: "aether_crown", isMod: false);
            if (AllUnits.Count > before)
            {
                VanillaCount = Math.Max(0, VanillaCount - 1);
                AbyssalCount++;
            }
        }

        // 2. Optional built-in void leviathan units (only when explicitly enabled)
        if (includeVoidLeviathans)
        {
            foreach (string iniPath in _vfs.EnumerateFiles("assets/void_leviathans", ".ini"))
            {
                TryRegisterUnit(iniPath, modRootPrefix: "assets/void_leviathans", modName: "void_leviathans", isMod: true);
            }
        }

        // 3. Reverse-wire `builtFrom_*_name` from child .ini/mod units into parent factories & builders
        MergeBuiltFromLinks();
    }

    private void MergeBuiltFromLinks()
    {
        var additions = new Dictionary<RwUnitDef, List<(string ChildName, float Pos)>>();
        foreach (RwUnitDef def in AllUnits)
        {
            if (def.Core.Disabled || def.Core.BuiltFrom.Count == 0) continue;
            foreach (var (factoryName, pos) in def.Core.BuiltFrom)
            {
                RwUnitDef? fac = GetUnit(factoryName);
                if (fac == null || fac == def) continue;
                if (!additions.TryGetValue(fac, out var list))
                {
                    list = new List<(string, float)>();
                    additions[fac] = list;
                }
                if (!fac.Core.CanBuildUnits.Contains(def.Core.Name, StringComparer.OrdinalIgnoreCase))
                    list.Add((def.Core.Name, pos));
            }
        }

        foreach (var kv in additions)
        {
            kv.Value.Sort((a, b) => a.Pos.CompareTo(b.Pos));
            foreach (var (childName, _) in kv.Value)
            {
                if (!kv.Key.Core.CanBuildUnits.Contains(childName, StringComparer.OrdinalIgnoreCase))
                    kv.Key.Core.CanBuildUnits.Add(childName);
            }
        }
    }

    private void RegisterOrOverrideDef(RwUnitDef def, IReadOnlyList<string> searchDirs, string modRootPrefix)
    {
        RwUnitDef? overriddenTarget = null;
        if (!string.IsNullOrWhiteSpace(def.Core.OverrideAndReplace) &&
            !RwIniDocument.IsSentinelNone(def.Core.OverrideAndReplace))
        {
            foreach (string rawTarget in RwIniDocument.SplitCommaList(def.Core.OverrideAndReplace))
            {
                if (UnitsByName.TryGetValue(rawTarget, out var found))
                {
                    overriddenTarget ??= found;
                    UnitsByName[rawTarget] = def;
                }
            }
        }

        if (overriddenTarget != null)
        {
            PreserveVanillaMetadataOnOverride(overriddenTarget, def);
            def.RuntimeTypeId = overriddenTarget.RuntimeTypeId;
            int idx = AllUnits.IndexOf(overriddenTarget);
            if (idx >= 0) AllUnits[idx] = def;
            else AllUnits.Add(def);
            UnitsByName[overriddenTarget.Core.Name] = def;
        }
        else if (UnitsByName.TryGetValue(def.Core.Name, out var dup))
        {
            PreserveVanillaMetadataOnOverride(dup, def);
            def.RuntimeTypeId = dup.RuntimeTypeId;
            int idx = AllUnits.IndexOf(dup);
            if (idx >= 0) AllUnits[idx] = def;
        }
        else
        {
            def.RuntimeTypeId = (ushort)(AllUnits.Count + 1);
            AllUnits.Add(def);
        }

        UnitsByName[def.Core.Name] = def;
        UnitsById[def.RuntimeTypeId] = def;
        if (def.RuntimeTypeId < _fastById.Length)
            _fastById[def.RuntimeTypeId] = def;
        foreach (string alt in def.Core.AltNames)
        {
            UnitsByName[alt] = def;
        }

        ValidateUnitImages(def, searchDirs, modRootPrefix);
        RwUnitDefCacheBuilder.BuildDerivedCombatCaches(def);
    }

    private static void PreserveVanillaMetadataOnOverride(RwUnitDef prev, RwUnitDef next)
    {
        // Preserve localization display name when the overriding INI omits displayText
        if ((string.IsNullOrWhiteSpace(next.Core.DisplayText) ||
             next.Core.DisplayText.Equals(next.Core.Name, StringComparison.OrdinalIgnoreCase)) &&
            !string.IsNullOrWhiteSpace(prev.Core.DisplayText))
        {
            next.Core.DisplayText = prev.Core.DisplayText;
        }

        // Preserve vanilla aliases (e.g. "carrier", "sub") and original canonical name
        if (!string.Equals(prev.Core.Name, next.Core.Name, StringComparison.OrdinalIgnoreCase) &&
            !next.Core.AltNames.Contains(prev.Core.Name, StringComparer.OrdinalIgnoreCase))
        {
            next.Core.AltNames.Add(prev.Core.Name);
        }
        foreach (string alt in prev.Core.AltNames)
        {
            if (!next.Core.AltNames.Contains(alt, StringComparer.OrdinalIgnoreCase))
                next.Core.AltNames.Add(alt);
        }

        // Preserve extractor res_pool requirement and building back-layer if INI omitted them
        if (prev.Core.ResourceRate > 0f && next.Core.ResourceRate <= 0f)
            next.Core.ResourceRate = prev.Core.ResourceRate;
        if (!string.IsNullOrEmpty(prev.Graphics.ImageBack) && string.IsNullOrEmpty(next.Graphics.ImageBack))
            next.Graphics.ImageBack = prev.Graphics.ImageBack;

        // Keep builder capability / construction list if INI didn't explicitly clear or define them
        if (prev.Core.CanBuildUnits.Count > 0 && next.Core.CanBuildUnits.Count == 0 && !next.Core.IsBuilder && prev.Core.IsBuilding)
        {
            next.Core.CanBuildUnits.AddRange(prev.Core.CanBuildUnits);
        }
    }

    private void TryRegisterUnit(string vfsPath, string modRootPrefix, string modName, bool isMod)
    {
        try
        {
            RwIniDocument doc = RwIniDocument.Load(_vfs, vfsPath, modRootPrefix);

            // Check ONLY current file's own `dont_load: true` flag BEFORE inheriting or registering:
            // Note: in RwIniDocument.Load, child's own [core] keys override parent's, wait —
            // if a child didn't set `dont_load: false` and inherits from a `dont_load:true` parent,
            // wait: in RW `dont_load: true` is NEVER inherited across `copyFrom`!
            if (IsOwnDontLoad(_vfs, vfsPath))
            {
                DontLoadTemplateCount++;
                return;
            }

            var def = RwUnitDef.FromIniDocument(doc, modName);
            ApplyLocalization(def);

            if (string.IsNullOrWhiteSpace(def.Core.Name))
            {
                ParseErrors.Add($"{vfsPath}: missing [core] name");
                return;
            }

            var searchDirs = new List<string> { RwAssetVfs.GetDirectory(vfsPath) };
            foreach (string inh in doc.InheritedFiles)
            {
                string d = RwAssetVfs.GetDirectory(inh);
                if (!searchDirs.Contains(d, StringComparer.OrdinalIgnoreCase))
                    searchDirs.Add(d);
            }

            RegisterOrOverrideDef(def, searchDirs, modRootPrefix);

            if (isMod) ModCount++;
            else VanillaCount++;
        }
        catch (Exception ex)
        {
            ParseErrors.Add($"{vfsPath}: {ex.Message}");
        }
    }

    private static bool IsOwnDontLoad(RwAssetVfs vfs, string vfsPath)
    {
        string text = vfs.ReadAllText(vfsPath);
        foreach (string rawLine in text.Split('\n'))
        {
            string t = rawLine.Trim();
            if (t.StartsWith("dont_load", StringComparison.OrdinalIgnoreCase))
            {
                int colon = t.IndexOf(':');
                if (colon > 0 && t[(colon + 1)..].Trim().StartsWith("true", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private void ValidateUnitImages(RwUnitDef def, IReadOnlyList<string> searchDirs, string modRootPrefix)
    {
        string? Check(string rawImg, string field)
        {
            if (RwIniDocument.IsSentinelNone(rawImg)) return null;

            string? firstResolved = null;
            foreach (string token in RwIniDocument.SplitCommaList(rawImg))
            {
                string clean = token;
                int semi = clean.IndexOf(';');
                if (semi >= 0) clean = clean[..semi];
                clean = clean.Trim();
                if (RwIniDocument.IsSentinelNone(clean)) continue;
                if (clean.StartsWith("CUSTOM:", StringComparison.OrdinalIgnoreCase)) continue;

                string? resolved = ResolveImageVfsPath(clean, searchDirs, modRootPrefix);
                if (resolved == null)
                {
                    if (clean.StartsWith("res/drawable/", StringComparison.OrdinalIgnoreCase) ||
                        clean.StartsWith("SHARED:", StringComparison.OrdinalIgnoreCase))
                    {
                        LegacyPurgedImages.Add($"{def.Core.Name} ({field}): '{clean}' (from {def.SourcePath})");
                    }
                    else
                    {
                        MissingImages.Add($"{def.Core.Name} ({field}): '{clean}' (from {def.SourcePath})");
                    }
                }
                else
                {
                    def.ReferencedImagePaths.Add(resolved);
                    firstResolved ??= resolved;
                }
            }
            return firstResolved;
        }

        def.ResolvedBodyImagePath = Check(def.Graphics.Image, "graphics.image");
        def.ResolvedWreakImagePath = Check(def.Graphics.ImageWreak, "graphics.image_wreak");
        def.ResolvedTurretImagePath = Check(def.Graphics.ImageTurret, "graphics.image_turret");
        Check(def.Graphics.ImageShadow, "graphics.image_shadow");
        def.ResolvedBackImagePath = Check(def.Graphics.ImageBack, "graphics.image_back");
        def.ResolvedShieldImagePath = Check(def.Graphics.ImageShield, "graphics.image_shield");
        def.ResolvedIconPath = Check(def.Graphics.IconBuild, "graphics.icon_build");

        for (int tIdx = 0; tIdx < def.Turrets.Count; tIdx++)
        {
            TurretDef t = def.Turrets[tIdx];
            t.TurretIndex = tIdx;
            string? resolvedT = Check(t.Image, $"turret_{t.Name}.image");
            bool explicitNone = !string.IsNullOrWhiteSpace(t.Image) && RwIniDocument.IsSentinelNone(t.Image);
            t.ResolvedImagePath = !t.Invisible
                ? (resolvedT ?? (!explicitNone ? def.ResolvedTurretImagePath : null))
                : null;
            if (def.ResolvedTurretImagePath == null && resolvedT != null && !t.Invisible)
                def.ResolvedTurretImagePath = resolvedT;
            t.ResolvedChargeEffectPath = Check(t.ChargeEffectImage, $"turret_{t.Name}.chargeEffectImage");

            if (!string.IsNullOrEmpty(t.AttachedTo) && def.TurretsByName.TryGetValue(t.AttachedTo, out TurretDef? parentT))
                t.AttachedToTurretIndex = def.Turrets.IndexOf(parentT);
            if (!string.IsNullOrEmpty(t.LinkDelayWithTurret) && def.TurretsByName.TryGetValue(t.LinkDelayWithTurret, out TurretDef? linkT))
                t.LinkDelayTurretIndex = def.Turrets.IndexOf(linkT);
        }
        foreach (ProjectileDef p in def.Projectiles)
        {
            p.ResolvedImagePath = Check(p.Image, $"projectile_{p.Name}.image");
            p.ResolvedBeamImagePath = Check(p.BeamImage, $"projectile_{p.Name}.beamImage");
            p.ResolvedBeamStartPath = Check(p.BeamImageStart, $"projectile_{p.Name}.beamImageStart");
            p.ResolvedBeamEndPath = Check(p.BeamImageEnd, $"projectile_{p.Name}.beamImageEnd");
        }
        foreach (EffectDef e in def.Effects.Values)
            e.ResolvedImagePath = Check(e.Image, $"effect_{e.Name}.image");
        foreach (ResourceDef r in def.CustomResources.Values)
            if (r.IsGlobal) GlobalResources[r.Name] = r;
        ResolveKinematicsImages(def, Check);
        foreach (ActionDef act in def.Actions)
            act.ResolvedIconPath = Check(act.IconImage, $"action_{act.Name}.iconImage");
    }

    public string ResolveText(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        if (!raw.StartsWith("i:", StringComparison.OrdinalIgnoreCase)) return raw;
        string key = raw[2..].Trim();
        return Strings.T(key, raw);
    }

    private string TryTranslate(string key)
    {
        string v = Strings.T(key, "\0");
        return v == "\0" ? "" : v;
    }

    private void ApplyLocalization(RwUnitDef def)
    {
        if (string.IsNullOrWhiteSpace(def.Core.DisplayText) || def.Core.DisplayText.Equals(def.Core.Name, StringComparison.OrdinalIgnoreCase))
        {
            string locName = !string.IsNullOrWhiteSpace(def.Core.DisplayLocaleKey)
                ? TryTranslate($"units.{def.Core.DisplayLocaleKey}.name")
                : "";
            if (string.IsNullOrEmpty(locName))
                locName = TryTranslate($"units.{def.Core.Name}.name");
            if (!string.IsNullOrEmpty(locName))
                def.Core.DisplayText = locName;
        }
        else
        {
            def.Core.DisplayText = ResolveText(def.Core.DisplayText);
        }

        if (string.IsNullOrWhiteSpace(def.Core.DisplayDescription))
        {
            string locDesc = !string.IsNullOrWhiteSpace(def.Core.DisplayLocaleKey)
                ? TryTranslate($"units.{def.Core.DisplayLocaleKey}.description")
                : "";
            if (string.IsNullOrEmpty(locDesc))
                locDesc = TryTranslate($"units.{def.Core.Name}.description");
            if (!string.IsNullOrEmpty(locDesc))
                def.Core.DisplayDescription = locDesc;
        }
        else
        {
            def.Core.DisplayDescription = ResolveText(def.Core.DisplayDescription);
        }

        for (int i = 0; i < def.Actions.Count; i++)
        {
            ActionDef act = def.Actions[i];
            if (act.Text.StartsWith("i:", StringComparison.OrdinalIgnoreCase))
                act.Text = ResolveText(act.Text);
            if (act.Description.StartsWith("i:", StringComparison.OrdinalIgnoreCase))
                act.Description = ResolveText(act.Description);
        }
    }

    public string? ResolveImageVfsPath(string rawRef, IReadOnlyList<string> searchDirs, string modRootPrefix)
    {
        string clean = rawRef.Trim().Replace('\\', '/');

        if (clean.StartsWith("SHADOW:", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[7..].TrimStart('/');
        }

        if (clean.StartsWith("SHARED:", StringComparison.OrdinalIgnoreCase))
        {
            string file = clean[7..].TrimStart('/');
            string[] sharedCandidates = { RwAssetVfs.Combine("assets/vfx", file), RwAssetVfs.Combine("assets/aether_crown/shared", file), RwAssetVfs.Combine("res/drawable", file), RwAssetVfs.Combine(modRootPrefix, "shared", file) };
            foreach (string c in sharedCandidates) if (_vfs.Exists(c)) return c;
            return null;
        }
        if (clean.StartsWith("CORE:", StringComparison.OrdinalIgnoreCase))
        {
            string coreCandidate = RwAssetVfs.Combine("assets/aether_crown/units", clean[5..].TrimStart('/'));
            return _vfs.Exists(coreCandidate) ? coreCandidate : null;
        }
        if (clean.StartsWith("ROOT:", StringComparison.OrdinalIgnoreCase))
        {
            string tail = clean[5..].TrimStart('/');
            string c0 = RwAssetVfs.Combine(modRootPrefix, tail), c1 = RwAssetVfs.Combine("assets/aether_crown/units", tail);
            return _vfs.Exists(c0) ? c0 : (_vfs.Exists(c1) ? c1 : null);
        }
        if (_vfs.Exists(clean)) return clean;
        foreach (string dir in searchDirs)
        {
            string cand = RwAssetVfs.Combine(dir, clean);
            if (_vfs.Exists(cand)) return cand;
        }
        string[] fallbacks = { RwAssetVfs.Combine(modRootPrefix, clean), RwAssetVfs.Combine("assets/units", clean), RwAssetVfs.Combine("assets/units/shared", clean), RwAssetVfs.Combine("res/drawable", clean) };
        foreach (string c in fallbacks) if (_vfs.Exists(c)) return c;
        return null;
    }

    public RwUnitDef? GetUnit(string name)
        => UnitsByName.TryGetValue(name, out var def) ? def : null;

    public RwUnitDef? GetUnitById(ushort typeId)
        => typeId < _fastById.Length ? _fastById[typeId] : (UnitsById.TryGetValue(typeId, out var def) ? def : null);

    public void RegisterDynamicDef(RwUnitDef def)
    {
        if (def.RuntimeTypeId == 0)
            def.RuntimeTypeId = (ushort)(AllUnits.Count + 1);
        UnitsByName[def.Core.Name] = def;
        UnitsById[def.RuntimeTypeId] = def;
        if (def.RuntimeTypeId < _fastById.Length)
            _fastById[def.RuntimeTypeId] = def;
        foreach (ResourceDef r in def.CustomResources.Values)
            if (r.IsGlobal) GlobalResources[r.Name] = r;
        RwUnitDefCacheBuilder.BuildDerivedCombatCaches(def);
    }
}
