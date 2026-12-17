using System;
using System.IO;
using System.Text;
using AetherCrown.Units;

namespace AetherCrown.SimCore.WarForge;

public sealed partial class WarForgeSystem
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string EncodeShareCode(in CustomPatternBlueprint bp)
    {
        Span<byte> raw = stackalloc byte[10];
        raw[0] = (byte)((1 << 4) | (bp.FactionOwnerId & 0x0F));
        raw[1] = bp.ChassisId;
        raw[2] = bp.CoreId;
        raw[3] = bp.WeaponId0;
        raw[4] = bp.WeaponId1;
        raw[5] = bp.WeaponId2;
        raw[6] = bp.AugmentId;
        raw[7] = (byte)(bp.NameTokenId & 0xFF);
        ushort crc = ComputeCrc16(raw[..8]);
        raw[8] = (byte)(crc >> 8);
        raw[9] = (byte)(crc & 0xFF);

        Span<char> chars = stackalloc char[16];
        int bitBuf = 0;
        int bitsLeft = 0;
        int outIdx = 0;
        for (int i = 0; i < 10; i++)
        {
            bitBuf = (bitBuf << 8) | raw[i];
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                chars[outIdx++] = Base32Alphabet[(bitBuf >> bitsLeft) & 0x1F];
            }
        }
        return $"ACWF-{new string(chars[..4])}-{new string(chars[4..8])}-{new string(chars[8..12])}-{new string(chars[12..16])}";
    }

    public static bool TryDecodeShareCode(string code, out CustomPatternBlueprint bp, out string error)
    {
        bp = default;
        error = "";
        if (string.IsNullOrWhiteSpace(code))
        {
            error = "Empty Share Code";
            return false;
        }
        string clean = code.Trim().ToUpperInvariant().Replace("-", "");
        if (clean.StartsWith("ACWF", StringComparison.Ordinal))
            clean = clean[4..];
        if (clean.Length != 16)
        {
            error = "Invalid Share Code length";
            return false;
        }

        Span<byte> raw = stackalloc byte[10];
        int bitBuf = 0;
        int bitsLeft = 0;
        int rawIdx = 0;
        for (int i = 0; i < clean.Length; i++)
        {
            int val = Base32Alphabet.IndexOf(clean[i]);
            if (val < 0)
            {
                error = "Invalid Base32 character";
                return false;
            }
            bitBuf = (bitBuf << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                raw[rawIdx++] = (byte)((bitBuf >> bitsLeft) & 0xFF);
            }
        }

        ushort expectedCrc = (ushort)((raw[8] << 8) | raw[9]);
        ushort actualCrc = ComputeCrc16(raw[..8]);
        if (expectedCrc != actualCrc)
        {
            error = "CRC16 mismatch";
            return false;
        }

        bp = new CustomPatternBlueprint
        {
            FactionOwnerId = (byte)(raw[0] & 0x0F),
            ChassisId = raw[1],
            CoreId = raw[2],
            WeaponId0 = raw[3],
            WeaponId1 = raw[4],
            WeaponId2 = raw[5],
            AugmentId = raw[6],
            NameTokenId = raw[7]
        };
        bp.TacticalTagMask = ComputeWarForgeTags(in bp);
        return true;
    }

    public bool TryImportShareCode(SimWorld world, int teamId, int slotIdx, string code, out bool hasLockedParts, out string error)
    {
        hasLockedParts = false;
        if (!TryDecodeShareCode(code, out CustomPatternBlueprint bp, out error))
            return false;

        ref readonly var ch = ref WarForgeCatalogs.GetChassis(bp.ChassisId);
        int raceIdx = teamId % 4;
        if (ch.IsExclusiveLock && ch.FactionOwnerId != raceIdx)
        {
            error = $"Requires exclusive chassis of faction #{ch.FactionOwnerId}";
            return false;
        }

        hasLockedParts =
            !IsPartUnlocked(teamId, PartBitForChassis(bp.ChassisId)) ||
            !IsPartUnlocked(teamId, PartBitForCore(bp.CoreId)) ||
            !IsPartUnlocked(teamId, PartBitForWeapon(bp.WeaponId0)) ||
            (bp.WeaponId1 > 0 && !IsPartUnlocked(teamId, PartBitForWeapon(bp.WeaponId1))) ||
            (bp.WeaponId2 > 0 && !IsPartUnlocked(teamId, PartBitForWeapon(bp.WeaponId2)));

        if (hasLockedParts && !world.UnlockAllTech)
        {
            error = "Contains undecoded parts (pinned as decode target)";
            return false;
        }

        return TrySavePattern(world, teamId, slotIdx, bp, out error, bypassUnlockCheck: world.UnlockAllTech);
    }

    public static RwUnitDef CompileToUnitDef(int teamId, int slotIdx, in CustomPatternBlueprint bp, in WarForgeComputedStats stats)
    {
        ref readonly var ch = ref WarForgeCatalogs.GetChassis(bp.ChassisId);
        ref readonly var cr = ref WarForgeCatalogs.GetCore(bp.CoreId);

        var def = new RwUnitDef
        {
            SourcePath = $"warforge://team_{teamId}/slot_{slotIdx}",
            ModName = "warforge",
            RuntimeTypeId = (ushort)(RuntimeTypeIdBase + (teamId % MaxFactions) * MaxSlotsPerFaction + (slotIdx % MaxSlotsPerFaction))
        };

        def.Core.Name = $"wf_t{teamId}_s{slotIdx}";
        def.Core.DisplayText = $"{ch.Name} [{cr.Code}]";
        def.Core.Price = Math.Max(150f, stats.TotalValue);
        def.Core.MaxHp = stats.MaxHp;
        def.Core.MaxShield = stats.MaxShield;
        def.Core.ShieldRegen = cr.Id == WarForgeCoreId.CR_03_AegisWardCapacitor ? 18f : 0f;
        def.Core.SelfRegenRate = stats.MaxHp * cr.SelfRegenPct;
        def.Core.Mass = 1200f + stats.WeightUsed * 20f;
        def.Core.Radius = ch.CellSizePx >= 96 ? 18f : 14f;
        def.Core.DisplayRadius = def.Core.Radius;
        def.Core.BuildSpeed = 1f / (Math.Max(4f, stats.BuildTimeSec) * 60f);
        def.Core.TechLevel = 3;
        def.Core.EraTier = 3;
        def.Core.FactionOwnerId = (byte)(teamId % 4);
        def.Core.SupplyCost = stats.SupplyCost;
        def.Core.ArmorClass = (ArmorClass)stats.ArmorClass;
        def.Core.IsStealth = cr.IsStealth || bp.AugmentId == (byte)WarForgeAugmentId.R08_ShadowVeil;
        def.Core.IsDetector = ch.DetectsStealthNearby || bp.WeaponId0 == (byte)WarForgeWeaponId.WP_11_ScryingSearchlight ||
                              bp.WeaponId1 == (byte)WarForgeWeaponId.WP_11_ScryingSearchlight ||
                              bp.WeaponId2 == (byte)WarForgeWeaponId.WP_11_ScryingSearchlight;
        def.Core.IsBuilder = cr.AutoReclaim || bp.WeaponId0 == (byte)WarForgeWeaponId.WP_10_MendingPrismArray;
        def.Core.CanRepairUnits = bp.WeaponId0 == (byte)WarForgeWeaponId.WP_10_MendingPrismArray ||
                                  bp.WeaponId1 == (byte)WarForgeWeaponId.WP_10_MendingPrismArray;
        def.Core.NanoRepairSpeed = def.Core.CanRepairUnits ? 1.5f : 1.0f;
        def.Core.NanoRange = def.Core.CanRepairUnits ? 180f : 0f;
        def.Core.ValueScore = (ushort)Math.Clamp(stats.TotalValue, 1, 65000);
        def.Core.TacticalTagMask = stats.TacticalTagMask;
        def.Core.WarForgeChassisId = bp.ChassisId;
        def.Core.WarForgeCoreId = bp.CoreId;
        def.Core.WarForgeWeapon0 = bp.WeaponId0;
        def.Core.WarForgeWeapon1 = bp.WeaponId1;
        def.Core.WarForgeWeapon2 = bp.WeaponId2;
        def.Core.WarForgeAugmentId = bp.AugmentId;

        def.Graphics.Directional8 = true;
        def.Graphics.TeamColoringMode = 5;
        def.Graphics.ImageScale = 1.0f;

        def.Movement.MovementType = ch.MoveType;
        def.Movement.MoveSpeed = Math.Max(0.35f, stats.SpeedTilesPerSec * 20f / 60f);
        def.Movement.MoveAccelerationSpeed = 0.08f;
        def.Movement.MoveDecelerationSpeed = 0.14f;
        def.Movement.MaxTurnSpeed = ch.MoveType == Map.MovementType.Air ? 4.5f : 3.2f;
        def.Movement.TargetHeight = ch.MoveType == Map.MovementType.Air ? 26f : (ch.MoveType == Map.MovementType.Hover ? 6f : 0f);

        def.Attack.CanAttack = true;
        def.Attack.CanAttackLandUnits = true;
        def.Attack.MaxAttackRange = Math.Max(40f, stats.MaxRangeTiles * 20f);
        def.Attack.TurretTurnSpeed = 4.5f;
        def.Attack.TurretMultiTargeting = true;

        Span<byte> wIds = stackalloc byte[3] { bp.WeaponId0, bp.WeaponId1, bp.WeaponId2 };
        float fastestDelay = 5f;
        for (int s = 0; s < 3; s++)
        {
            if (wIds[s] == 0) continue;
            ref readonly var wp = ref WarForgeCatalogs.GetWeapon(wIds[s]);
            float delay = wp.FireIntervalSec / Math.Max(0.5f, cr.FireRateMult);
            if (delay < fastestDelay) fastestDelay = delay;

            bool hitsAir = wp.System == DamageSystem5x5.SkyPiercer || wp.Id == WarForgeWeaponId.WP_13_CrystalRailLance ||
                           wp.Id == WarForgeWeaponId.WP_14_FocusedAstralPrism || wp.Id == WarForgeWeaponId.WP_01_RapidSteamRepeater ||
                           bp.AugmentId == (byte)WarForgeAugmentId.R02_SkyHunter;
            if (hitsAir) def.Attack.CanAttackFlyingUnits = true;
            if (wp.WaterSubHoverOnly) def.Attack.CanAttackUnderwaterUnits = true;

            string pName = $"wf_p{s}";
            var proj = new ProjectileDef
            {
                Name = pName,
                DirectDamage = wp.Dps * wp.FireIntervalSec,
                AreaDamage = wp.SplashRadiusTiles > 0f ? wp.Dps * wp.FireIntervalSec * 0.55f : 0f,
                AreaRadius = wp.SplashRadiusTiles * 20f,
                Speed = wp.System == DamageSystem5x5.Pierce ? 12f : 7.5f,
                LifeSeconds = Math.Max(1.0f, (wp.RangeTiles * 20f) / 140f),
                BuildingDamageMultiplier = wp.System == DamageSystem5x5.Siege ? 1.40f : 1.0f,
                ShieldDamageMultiplier = wp.System == DamageSystem5x5.Arcane ? 1.45f : 1.0f,
                DamageTypeOverride = (DamageType)wp.System,
                GroundsFlying = wp.System == DamageSystem5x5.SkyPiercer
            };
            def.Projectiles.Add(proj);
            def.ProjectilesByName[pName] = proj;

            var turret = new TurretDef
            {
                Name = $"wf_t{s}",
                TurretIndex = s,
                X = WarForgeCatalogs.TurretAnchors[4, s].X,
                Y = WarForgeCatalogs.TurretAnchors[4, s].Y,
                ProjectileName = pName,
                DelaySeconds = delay,
                CanAttackFlyingUnits = hitsAir,
                CanAttackLandUnits = !wp.WaterSubHoverOnly || ch.MoveType == Map.MovementType.Hover,
                CanAttackUnderwaterUnits = wp.WaterSubHoverOnly,
                AimOffsetSpread = 0.6f + stats.ScatterAddDeg
            };
            def.Turrets.Add(turret);
            def.TurretsByName[turret.Name] = turret;
        }
        def.Attack.ShootDelaySeconds = fastestDelay;
        def.Core.DamageType = (DamageType)WarForgeCatalogs.GetWeapon(bp.WeaponId0).System;
        return def;
    }

    private static void AttachToFactionFactories(RwUnitRegistry registry, string customUnitName)
    {
        string[] factories = { "bld_foundry", "bld_barracks", "bld_aether_sanctum" };
        foreach (string fname in factories)
        {
            if (registry.GetUnit(fname) is { } fac &&
                !fac.Core.CanBuildUnits.Contains(customUnitName, StringComparer.OrdinalIgnoreCase))
            {
                fac.Core.CanBuildUnits.Add(customUnitName);
            }
        }
    }

    public static string ExportToIni(int teamId, int slotIdx, in CustomPatternBlueprint bp)
    {
        WarForgeComputedStats stats = EvaluateBlueprint(in bp);
        ref readonly var ch = ref WarForgeCatalogs.GetChassis(bp.ChassisId);
        var sb = new StringBuilder(512);
        sb.AppendLine("[core]");
        sb.AppendLine($"name: wf_custom_{teamId}_{slotIdx}");
        sb.AppendLine($"displayText: {ch.Name} Custom");
        sb.AppendLine($"price: {stats.TotalValue}");
        sb.AppendLine($"maxHp: {stats.MaxHp:0}");
        sb.AppendLine($"maxShield: {stats.MaxShield:0}");
        sb.AppendLine($"supplyCost: {stats.SupplyCost}");
        sb.AppendLine($"buildSpeed: {stats.BuildTimeSec:0.0}s");
        sb.AppendLine($"techLevel: 3");
        sb.AppendLine("[graphics]");
        sb.AppendLine("directional8: true");
        sb.AppendLine("[movement]");
        sb.AppendLine($"movementType: {ch.MoveType.ToString().ToUpperInvariant()}");
        sb.AppendLine($"moveSpeed: {(stats.SpeedTilesPerSec * 20f / 60f):0.00}");
        sb.AppendLine("[attack]");
        sb.AppendLine("canAttack: true");
        sb.AppendLine($"maxAttackRange: {(stats.MaxRangeTiles * 20f):0}");
        return sb.ToString();
    }

    /// <summary>
    /// Isolated lightweight Proving Grounds simulation (0 side effects on SimWorld / Lockstep).
    /// Returns simulated 15s burst DPS &amp; TTK against Heavy Golem (2400 EHP) and Air Wyvern (1200 HP).
    /// </summary>
    public static (float EffectiveDps15s, float TtkHeavySec, float TtkAirSec, bool CanHitAir) RunProvingGroundsSample(in CustomPatternBlueprint bp)
    {
        WarForgeComputedStats st = EvaluateBlueprint(in bp);
        if (!st.CanSave) return (0f, 999f, 999f, false);
        float scatterPenalty = 1f - Math.Clamp(st.ScatterAddDeg * 0.025f, 0f, 0.25f);
        float effDps = st.TotalDps * scatterPenalty;
        bool canHitAir = (st.TacticalTagMask & (ushort)TacticalTagMask.AntiAir) != 0;
        float ttkHeavy = effDps > 0.1f ? 2400f / effDps : 999f;
        float ttkAir = (canHitAir && effDps > 0.1f) ? 1200f / effDps : 999f;
        return (effDps, ttkHeavy, ttkAir, canHitAir);
    }

    public static ushort ComputeCrc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= (ushort)(data[i] << 8);
            for (int b = 0; b < 8; b++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }

    public void ExportState(BinaryWriter bw)
    {
        for (int f = 0; f < MaxFactions; f++)
        {
            bw.Write(UnlockedPartsMask[f]);
            bw.Write(ActiveBossCoreUnits[f]);
            for (int p = 0; p < 40; p++) bw.Write(ReverseProgress[f, p]);
            for (int s = 0; s < MaxSlotsPerFaction; s++)
            {
                ref readonly var bp = ref Patterns[f, s];
                bw.Write(bp.PatternUid);
                bw.Write(bp.FactionOwnerId);
                bw.Write(bp.ChassisId);
                bw.Write(bp.CoreId);
                bw.Write(bp.WeaponId0);
                bw.Write(bp.WeaponId1);
                bw.Write(bp.WeaponId2);
                bw.Write(bp.AugmentId);
                bw.Write(bp.Flags);
                bw.Write(bp.TacticalTagMask);
                bw.Write(bp.NameTokenId);
            }
        }
    }

    public void ImportState(BinaryReader br, SimWorld world)
    {
        for (int f = 0; f < MaxFactions; f++)
        {
            UnlockedPartsMask[f] = br.ReadUInt64();
            ActiveBossCoreUnits[f] = br.ReadByte();
            for (int p = 0; p < 40; p++) ReverseProgress[f, p] = br.ReadByte();
            for (int s = 0; s < MaxSlotsPerFaction; s++)
            {
                var bp = new CustomPatternBlueprint
                {
                    PatternUid = br.ReadUInt16(),
                    FactionOwnerId = br.ReadByte(),
                    ChassisId = br.ReadByte(),
                    CoreId = br.ReadByte(),
                    WeaponId0 = br.ReadByte(),
                    WeaponId1 = br.ReadByte(),
                    WeaponId2 = br.ReadByte(),
                    AugmentId = br.ReadByte(),
                    Flags = br.ReadByte(),
                    TacticalTagMask = br.ReadUInt16(),
                    NameTokenId = br.ReadUInt16()
                };
                Patterns[f, s] = bp;
                if (bp.ChassisId > 0 && world.Registry != null)
                {
                    WarForgeComputedStats st = EvaluateBlueprint(in bp);
                    if (st.CanSave)
                    {
                        RwUnitDef def = CompileToUnitDef(f, s, in bp, in st);
                        world.Registry.RegisterDynamicDef(def);
                        AttachToFactionFactories(world.Registry, def.Core.Name);
                    }
                }
            }
        }
    }
}
