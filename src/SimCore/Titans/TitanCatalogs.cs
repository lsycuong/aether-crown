using System;
using AetherCrown.Map;

namespace AetherCrown.SimCore.Titans;

/// <summary>
/// Zero-allocation static tables for 3 Titan Citadels, 24 Modular Deck Hardpoints,
/// 3 1-Click Presets, and 16-byte Base32 Share Codes (CATALOG_TITAN_MODULES §1-5).
/// </summary>
public static class TitanCatalogs
{
    public const int ArchetypeCount = 3;
    public const int ModuleCount = 24;

    public static readonly TitanArchetypeSpec[] Archetypes =
    {
        new(TitanArchetypeId.Strider, "titan_strider", "Strider Golem-Ark", MovementType.OverCliff,
            16500f, 2500f, 1.50f, 300, 360, 9, 120, 140, 8, 1400f, 700f, 600f,
            2200, 1600, 650, 120, 22, 35f, 12f),
        new(TitanArchetypeId.Rail, "titan_rail", "Crystal Leviathan Train", MovementType.Land,
            14000f, 2000f, 6.80f, 240, 240, 12, 145, 180, 10, 2200f, 1000f, 1000f,
            1950, 1450, 550, 80, 20, 30f, 10f),
        new(TitanArchetypeId.Sky, "titan_sky", "Aether Sky-Citadel", MovementType.Air,
            11500f, 4200f, 2.30f, 360, 360, 7, 110, 105, 6, 1000f, 900f, 400f,
            2400, 1850, 900, 80, 22, 40f, 22f)
    };

    public static readonly TitanModuleSpec[] Modules =
    {
        // Group A — Logistics & Production (6)
        new(TitanModuleId.TM_A01_ForwardBarracks,   "TM_A01", "Forward Barracks",      TitanModuleGroup.A_Logistics, TitanChassisMask.All,       15, 15, 260, 40,  5f, 0f, false, TacticalTagMask.Support, 0),
        new(TitanModuleId.TM_A02_FieldGolemFoundry, "TM_A02", "Field Golem Foundry",   TitanModuleGroup.A_Logistics, TitanChassisMask.Land,      22, 24, 420, 90,  8f, 3f, true,  TacticalTagMask.Frontline, 0),
        new(TitanModuleId.TM_A03_FieldKitchen,      "TM_A03", "Field Kitchen & Pantry",TitanModuleGroup.A_Logistics, TitanChassisMask.All,       10, 12, 180, 20,  2f, 0f, false, TacticalTagMask.Support, 0),
        new(TitanModuleId.TM_A04_ReclaimForge,      "TM_A04", "Reclaim Forge",         TitanModuleGroup.A_Logistics, TitanChassisMask.All,       14, 16, 300, 50,  3f, 0f, true,  TacticalTagMask.Builder, 0),
        new(TitanModuleId.TM_A05_AetherCapacitor,   "TM_A05", "Aether Capacitor Bank", TitanModuleGroup.A_Logistics, TitanChassisMask.All,        0, 14, 240, 110, 4f, 0f, false, TacticalTagMask.Raider, 0),
        new(TitanModuleId.TM_A06_RepairMuleDock,    "TM_A06", "Repair Mule Dock",      TitanModuleGroup.A_Logistics, TitanChassisMask.All,       12, 10, 250, 60,  4f, 2f, true,  TacticalTagMask.Builder, 0),

        // Group B — Defense, Wards & Command (5)
        new(TitanModuleId.TM_B01_AegisWardDome,     "TM_B01", "Aegis Ward Dome",       TitanModuleGroup.B_Defense,   TitanChassisMask.All,       22, 16, 380, 140, 5f, 4f, true,  TacticalTagMask.AntiShield, 0),
        new(TitanModuleId.TM_B02_ScryingSpire,      "TM_B02", "Scrying & Disruptor",   TitanModuleGroup.B_Defense,   TitanChassisMask.All,       16, 10, 290, 100, 4f, 2f, false, TacticalTagMask.Detector, 0),
        new(TitanModuleId.TM_B03_MarshalCommandDeck,"TM_B03", "Marshal Command Deck",  TitanModuleGroup.B_Defense,   TitanChassisMask.All,       14, 12, 320, 80,  6f, 0f, false, TacticalTagMask.Support, 0),
        new(TitanModuleId.TM_B04_ReactiveRunePlating,"TM_B04","Reactive Rune Plating", TitanModuleGroup.B_Defense,   TitanChassisMask.Land,       8, 22, 340, 60,  3f, 0f, true,  TacticalTagMask.Frontline, 120),
        new(TitanModuleId.TM_B05_CryoVentCooler,    "TM_B05", "Cryo-Vent Cooler",      TitanModuleGroup.B_Defense,   TitanChassisMask.All,       12, 12, 220, 70,  3f, 1f, false, TacticalTagMask.Support, 600),

        // Group C — Siege & Anti-Swarm Firepower (6)
        new(TitanModuleId.TM_C01_CrystalLance,      "TM_C01", "Crystal Lance Cannon",  TitanModuleGroup.C_Firepower, TitanChassisMask.All,       28, 24, 520, 160, 6f, 4f, true,  TacticalTagMask.AntiArmor | TacticalTagMask.Siege, 90),
        new(TitanModuleId.TM_C02_SiegeMortar,       "TM_C02", "Siege Mortar Battery",  TitanModuleGroup.C_Firepower, TitanChassisMask.Land,      24, 22, 460, 110, 5f, 2f, true,  TacticalTagMask.Siege | TacticalTagMask.SwarmClear, 105),
        new(TitanModuleId.TM_C03_SkySpearFlak,      "TM_C03", "Sky-Spear Flak Battery",TitanModuleGroup.C_Firepower, TitanChassisMask.All,       18, 14, 350, 90,  4f, 2f, false, TacticalTagMask.AntiAir, 45),
        new(TitanModuleId.TM_C04_InfernoTar,        "TM_C04", "Inferno Tar Projector", TitanModuleGroup.C_Firepower, TitanChassisMask.Land,      16, 16, 310, 70,  4f, 2f, false, TacticalTagMask.SwarmClear, 60),
        new(TitanModuleId.TM_C05_ArcaneDisruptor,   "TM_C05", "Arcane Disruptor Pulse",TitanModuleGroup.C_Firepower, TitanChassisMask.All,       20, 14, 390, 130, 5f, 3f, true,  TacticalTagMask.AntiShield, 240),
        new(TitanModuleId.TM_C06_BroadsideVolley,   "TM_C06", "Broadside Scatter",     TitanModuleGroup.C_Firepower, TitanChassisMask.RailOrSky, 16, 15, 330, 60,  4f, 0f, false, TacticalTagMask.SwarmClear | TacticalTagMask.AntiArmor, 75),

        // Group D — Mobility, Hangar & Recall (3)
        new(TitanModuleId.TM_D01_SkySkiffHangar,    "TM_D01", "Sky-Skiff Hangar",      TitanModuleGroup.D_Mobility,  TitanChassisMask.RailOrSky, 20, 16, 440, 120, 6f, 3f, false, TacticalTagMask.AntiAir | TacticalTagMask.Raider, 300),
        new(TitanModuleId.TM_D02_OverdriveBoiler,   "TM_D02", "Overdrive Boiler",      TitanModuleGroup.D_Mobility,  TitanChassisMask.All,       14, 10, 320, 110, 4f, 4f, false, TacticalTagMask.Raider, 900),
        new(TitanModuleId.TM_D03_RecallBeaconBay,   "TM_D03", "Recall Beacon Bay",     TitanModuleGroup.D_Mobility,  TitanChassisMask.All,       10,  8, 280, 90,  2f, 0f, false, TacticalTagMask.Support, 0),

        // Group E — Boss Core Mythic Modules (4, hard cap 1 per Titan)
        new(TitanModuleId.TM_E01_IgnisFurnaceCore,  "TM_E01", "Ignis-Furnace Core",    TitanModuleGroup.E_BossCore,  TitanChassisMask.All,       24, 18, 1000, 400, 8f, 4f, false, TacticalTagMask.Siege | TacticalTagMask.SwarmClear, 420),
        new(TitanModuleId.TM_E02_GlacirathMirrorArray,"TM_E02","Glacirath Mirror Array",TitanModuleGroup.E_BossCore, TitanChassisMask.All,       22, 14, 1000, 400, 7f, 3f, false, TacticalTagMask.AntiShield, 750),
        new(TitanModuleId.TM_E03_KragThulHammerRig, "TM_E03", "Krag-Thul Hammer Rig",  TitanModuleGroup.E_BossCore,  TitanChassisMask.Land,      20, 24, 1000, 400, 7f, 2f, false, TacticalTagMask.Siege | TacticalTagMask.AntiArmor, 480),
        new(TitanModuleId.TM_E04_VaelNyxSingularity,"TM_E04", "Vael-Nyx Singularity",  TitanModuleGroup.E_BossCore,  TitanChassisMask.SkyOrStrider,26,16, 1000, 400, 9f, 5f, true, TacticalTagMask.MythicCap | TacticalTagMask.Frontline, 1050)
    };

    public static ref readonly TitanArchetypeSpec GetArchetype(TitanArchetypeId id)
        => ref Archetypes[(int)id < ArchetypeCount ? (int)id : 0];

    public static bool TryGetModule(TitanModuleId id, out TitanModuleSpec spec)
    {
        int idx = (int)id - 1;
        if ((uint)idx < ModuleCount)
        {
            spec = Modules[idx];
            return true;
        }
        spec = default;
        return false;
    }

    public static bool TryResolveArchetypeByName(string unitName, out TitanArchetypeId id)
    {
        if (string.Equals(unitName, "titan_strider", StringComparison.OrdinalIgnoreCase)) { id = TitanArchetypeId.Strider; return true; }
        if (string.Equals(unitName, "titan_rail", StringComparison.OrdinalIgnoreCase)) { id = TitanArchetypeId.Rail; return true; }
        if (string.Equals(unitName, "titan_sky", StringComparison.OrdinalIgnoreCase)) { id = TitanArchetypeId.Sky; return true; }
        id = TitanArchetypeId.Strider;
        return false;
    }

    public static TitanChassisMask ToMask(TitanArchetypeId id) => id switch
    {
        TitanArchetypeId.Strider => TitanChassisMask.Strider,
        TitanArchetypeId.Rail => TitanChassisMask.Rail,
        TitanArchetypeId.Sky => TitanChassisMask.Sky,
        _ => TitanChassisMask.Strider
    };

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static unsafe string EncodeShareCode(TitanArchetypeId arch, byte factionStyle, ReadOnlySpan<byte> moduleIds)
    {
        byte* raw = stackalloc byte[16];
        raw[0] = (byte)(((int)arch & 0x3) | ((factionStyle & 0x3) << 2) | (0x5 << 4));
        int sum = raw[0] * 17;
        for (int i = 0; i < 12; i++)
        {
            byte m = i < moduleIds.Length ? moduleIds[i] : (byte)0;
            raw[1 + i] = m;
            sum += m * (31 + i);
        }
        raw[13] = (byte)(sum & 0xFF);
        raw[14] = (byte)((sum >> 8) & 0xFF);
        raw[15] = (byte)(sum ^ 0xA5);

        Span<char> chars = stackalloc char[26];
        int bitBuf = 0, bitCount = 0, outIdx = 0;
        for (int i = 0; i < 16; i++)
        {
            bitBuf = (bitBuf << 8) | raw[i];
            bitCount += 8;
            while (bitCount >= 5)
            {
                bitCount -= 5;
                chars[outIdx++] = Base32Alphabet[(bitBuf >> bitCount) & 31];
            }
        }
        if (bitCount > 0)
            chars[outIdx++] = Base32Alphabet[(bitBuf << (5 - bitCount)) & 31];
        return new string(chars[..outIdx]);
    }

    public static unsafe bool TryDecodeShareCode(string code, out TitanArchetypeId arch, out byte factionStyle, Span<byte> outModuleIds)
    {
        arch = TitanArchetypeId.Strider;
        factionStyle = 0;
        if (string.IsNullOrWhiteSpace(code) || code.Length < 26) return false;

        byte* raw = stackalloc byte[16];
        int bitBuf = 0, bitCount = 0, rawIdx = 0;
        for (int i = 0; i < code.Length && rawIdx < 16; i++)
        {
            char c = char.ToUpperInvariant(code[i]);
            int val = c >= 'A' && c <= 'Z' ? (c - 'A') : (c >= '2' && c <= '7' ? (26 + c - '2') : -1);
            if (val < 0) return false;
            bitBuf = (bitBuf << 5) | val;
            bitCount += 5;
            if (bitCount >= 8)
            {
                bitCount -= 8;
                raw[rawIdx++] = (byte)((bitBuf >> bitCount) & 0xFF);
            }
        }
        if (rawIdx < 16) return false;

        int sum = raw[0] * 17;
        for (int i = 0; i < 12; i++) sum += raw[1 + i] * (31 + i);
        if (raw[13] != (byte)(sum & 0xFF) || raw[14] != (byte)((sum >> 8) & 0xFF) || raw[15] != (byte)(sum ^ 0xA5))
            return false;

        byte archByte = (byte)(raw[0] & 0x3);
        if (archByte >= ArchetypeCount) return false;
        arch = (TitanArchetypeId)archByte;
        factionStyle = (byte)((raw[0] >> 2) & 0x3);
        for (int i = 0; i < 12 && i < outModuleIds.Length; i++)
            outModuleIds[i] = raw[1 + i] <= ModuleCount ? raw[1 + i] : (byte)0;
        return true;
    }

    public static int GetPresetModules(int presetIdx, TitanArchetypeId arch, Span<byte> dest)
    {
        dest.Clear();
        return presetIdx switch
        {
            0 => FillPreset(arch, dest,
                (byte)TitanModuleId.TM_C01_CrystalLance,
                (byte)TitanModuleId.TM_B01_AegisWardDome,
                (byte)TitanModuleId.TM_A03_FieldKitchen,
                (byte)TitanModuleId.TM_A06_RepairMuleDock,
                arch == TitanArchetypeId.Sky ? (byte)TitanModuleId.TM_C03_SkySpearFlak : (byte)TitanModuleId.TM_C02_SiegeMortar),
            1 => FillPreset(arch, dest,
                (byte)TitanModuleId.TM_A01_ForwardBarracks,
                (byte)TitanModuleId.TM_A03_FieldKitchen,
                (byte)TitanModuleId.TM_A04_ReclaimForge,
                (byte)TitanModuleId.TM_A06_RepairMuleDock,
                (byte)TitanModuleId.TM_B03_MarshalCommandDeck),
            _ => FillPreset(arch, dest,
                (byte)TitanModuleId.TM_C03_SkySpearFlak,
                (byte)TitanModuleId.TM_B02_ScryingSpire,
                (byte)TitanModuleId.TM_B01_AegisWardDome,
                (byte)TitanModuleId.TM_C05_ArcaneDisruptor,
                (byte)TitanModuleId.TM_D02_OverdriveBoiler)
        };
    }

    private static int FillPreset(TitanArchetypeId arch, Span<byte> dest, params byte[] candidates)
    {
        TitanChassisMask mask = ToMask(arch);
        int maxSlots = GetArchetype(arch).DeckSlotCount;
        int count = 0;
        for (int i = 0; i < candidates.Length && count < maxSlots && count < dest.Length; i++)
        {
            if (TryGetModule((TitanModuleId)candidates[i], out var spec) && (spec.AllowedMask & mask) != 0)
                dest[count++] = candidates[i];
        }
        return count;
    }
}
