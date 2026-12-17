using System;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;

namespace AetherCrown.SimCore.Empire;

public sealed partial class EmpireProgressionSystem
{
    public const int Banner1HardPity = 50;
    public const int Banner1MidPity = 10;
    public const int Banner2HardPity = 35;
    public const int Banner2MidPity = 8;
    public const int Banner3HardPity = 15;
    public const int Banner3WeeklyCap = 15;

    public int GrantVaultHeirloom(int teamId, ushort catalogId, ItemRarity rarity, byte temperLevel, RuneId runeId)
    {
        if ((uint)teamId >= MaxTeams || catalogId == 0) return -1;
        ref readonly var spec = ref EmpireCatalogs.GetItemSpec(catalogId);
        var item = new ItemInstance
        {
            ItemUid = NextItemUid++,
            CatalogId = catalogId,
            SlotType = (byte)spec.Slot,
            SetId = (byte)spec.SetId,
            Flags = ItemFlags.Heirloom | ItemFlags.Locked,
            AffixId0 = 1,
            AffixId1 = 2,
            AffixId2 = 3,
            AffixRoll0 = 85,
            AffixRoll1 = 80,
            AffixRoll2 = 75,
            EquippedByCommander = -1
        };
        item.SetRarityAndLevel(rarity, Math.Min((byte)5, temperLevel));
        if (runeId != RuneId.None && (int)runeId <= 12)
            TeamRuneStock[teamId * 36 + ((int)runeId - 1) * 3] += 1;

        int invBase = teamId * InventoryCapacity;
        for (int i = 0; i < InventoryCapacity; i++)
        {
            if (Inventory[invBase + i].ItemUid == 0)
            {
                Inventory[invBase + i] = item;
                return i;
            }
        }
        return -1;
    }

    public static float HyperbolicSoftCap(float raw, float cap)
    {
        if (raw <= 0f || cap <= 0f) return 0f;
        return cap * (raw / (raw + cap));
    }

    public int GrantItem(SimWorld world, int teamId, ushort catalogId, ItemRarity rarity, byte temperLevel = 0, ItemFlags flags = ItemFlags.None)
    {
        if ((uint)teamId >= MaxTeams || catalogId == 0) return -1;

        // Auto-Salvage filter (PHASE_07 §3.1)
        byte mask = ForgeStates[teamId].AutoSalvageMask;
        if ((int)rarity <= 3 && (mask & (1 << ((int)rarity - 1))) != 0 && (flags & ItemFlags.Heirloom) == 0)
        {
            world.Ecology.TeamLoot[teamId].RelicShards += GetBaseSalvageShards(rarity);
            return -2; // Auto-salvaged cleanly
        }

        ref readonly var spec = ref EmpireCatalogs.GetItemSpec(catalogId);
        uint seed = (uint)(MatchSeed ^ (int)NextItemUid * 2654435761u ^ teamId * 31);
        byte subCount = rarity switch
        {
            ItemRarity.Uncommon => 1,
            ItemRarity.Rare => 2,
            ItemRarity.Epic or ItemRarity.Mythic => 3,
            _ => 0
        };

        var item = new ItemInstance
        {
            ItemUid = NextItemUid++,
            CatalogId = catalogId,
            SlotType = (byte)spec.Slot,
            SetId = (byte)spec.SetId,
            Flags = flags,
            AffixId0 = subCount >= 1 ? (byte)(1 + (seed % 12)) : (byte)0,
            AffixId1 = subCount >= 2 ? (byte)(1 + ((seed >> 4) % 12)) : (byte)0,
            AffixId2 = subCount >= 3 ? (byte)(1 + ((seed >> 8) % 12)) : (byte)0,
            AffixRoll0 = subCount >= 1 ? (byte)(45 + ((seed >> 12) % 56)) : (byte)0,
            AffixRoll1 = subCount >= 2 ? (byte)(45 + ((seed >> 18) % 56)) : (byte)0,
            AffixRoll2 = subCount >= 3 ? (byte)(45 + ((seed >> 24) % 56)) : (byte)0,
            EquippedByCommander = -1
        };
        item.SetRarityAndLevel(rarity, temperLevel);

        int invBase = teamId * InventoryCapacity;
        for (int i = 0; i < InventoryCapacity; i++)
        {
            if (Inventory[invBase + i].ItemUid == 0)
            {
                Inventory[invBase + i] = item;
                return i;
            }
        }

        int ovBase = teamId * OverflowCapacity;
        for (int i = 0; i < OverflowCapacity; i++)
        {
            if (Overflow[ovBase + i].ItemUid == 0)
            {
                Overflow[ovBase + i] = item;
                return InventoryCapacity + i;
            }
        }
        return -1;
    }

    public static int GetBaseSalvageShards(ItemRarity rarity) => rarity switch
    {
        ItemRarity.Common => 10,
        ItemRarity.Uncommon => 25,
        ItemRarity.Rare => 65,
        ItemRarity.Epic => 180,
        ItemRarity.Mythic => 450,
        _ => 10
    };

    /// <summary>
    /// Deterministic +0..+5 Tempering (100% success, 0 break).
    /// Applies Blacksmith Career speed/efficiency discount (strictly capped <= +30%, PHASE_24 §2.3).
    /// </summary>
    public bool TryTemperItem(SimWorld world, int teamId, int invSlotIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)invSlotIdx >= InventoryCapacity) return false;
        ref var it = ref Inventory[teamId * InventoryCapacity + invSlotIdx];
        if (it.ItemUid == 0 || it.TemperLevel >= 5) return false;

        byte nextLvl = (byte)(it.TemperLevel + 1);
        int shardCost = nextLvl switch { 1 => 40, 2 => 80, 3 => 140, 4 => 240, _ => 380 };
        int alloyCost = nextLvl switch { 1 => 150, 2 => 300, 3 => 500, 4 => 800, _ => 1200 };

        // Blacksmith Career Potential & JobRank bonus: strictly <= +30% speed/alloy efficiency
        float smithBonus = GetTeamBlacksmithEfficiencyBonus(world, teamId); // 0..0.30f
        if ((GuardianDeityId)ErasAndFaith[teamId].PatronDeityId == GuardianDeityId.Thormir)
            smithBonus = MathF.Min(0.30f, smithBonus + 0.15f);
        alloyCost = (int)MathF.Ceiling(alloyCost * (1f - smithBonus));

        if (!world.InstantBuildEnabled)
        {
            if (world.Ecology.TeamLoot[teamId].RelicShards < shardCost) return false;
            GetTeamSettlementStocks(world, teamId, out float alloy, out _);
            if (alloy < alloyCost) return false;
            world.Ecology.TeamLoot[teamId].RelicShards -= shardCost;
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.Alloy, alloyCost);
        }

        it.SetRarityAndLevel(it.Rarity, nextLvl);
        if (nextLvl is 3 or 5 && it.AffixId0 != 0)
            it.AffixRoll0 = (byte)Math.Min(100, it.AffixRoll0 + 12);
        if (it.EquippedByCommander >= 0)
            ApplyCommanderGearAndMountStats(world, it.EquippedByCommander);
        return true;
    }

    public int TryCraftTargetedItem(SimWorld world, int teamId, ushort catalogId, bool isBossRelic)
    {
        if ((uint)teamId >= MaxTeams || catalogId == 0 || catalogId >= EmpireCatalogs.Items.Length) return -1;
        int shardCost = isBossRelic ? 800 : 350;
        int alloyCost = isBossRelic ? 1500 : 400;
        float smithBonus = GetTeamBlacksmithEfficiencyBonus(world, teamId); // capped <= 0.30f
        alloyCost = (int)MathF.Ceiling(alloyCost * (1f - smithBonus));

        if (!world.InstantBuildEnabled)
        {
            if (world.Ecology.TeamLoot[teamId].RelicShards < shardCost) return -1;
            if (isBossRelic && world.Ecology.TeamLoot[teamId].MythicMaterials < 1) return -1;
            GetTeamSettlementStocks(world, teamId, out float alloy, out _);
            if (alloy < alloyCost) return -1;

            world.Ecology.TeamLoot[teamId].RelicShards -= shardCost;
            if (isBossRelic) world.Ecology.TeamLoot[teamId].MythicMaterials -= 1;
            DeductTeamSettlementStock(world, teamId, ColonyResourceKind.Alloy, alloyCost);
        }

        ref readonly var spec = ref EmpireCatalogs.GetItemSpec(catalogId);
        return GrantItem(world, teamId, catalogId, isBossRelic ? ItemRarity.Mythic : spec.MaxRarity);
    }

    public bool TrySalvageItem(SimWorld world, int teamId, int invSlotIdx)
    {
        if ((uint)teamId >= MaxTeams || (uint)invSlotIdx >= InventoryCapacity) return false;
        ref var it = ref Inventory[teamId * InventoryCapacity + invSlotIdx];
        if (it.ItemUid == 0 || it.EquippedByCommander >= 0 || (it.Flags & ItemFlags.Locked) != 0) return false;

        int refundShards = GetBaseSalvageShards(it.Rarity);
        int investedShards = 0;
        for (int l = 1; l <= it.TemperLevel; l++)
            investedShards += l switch { 1 => 40, 2 => 80, 3 => 140, 4 => 240, _ => 380 };
        refundShards += (investedShards * 75) / 100; // 75% upgrade refund (PHASE_07 §3.1)

        world.Ecology.TeamLoot[teamId].RelicShards += refundShards;
        it = default;
        return true;
    }

    public bool TryEquipItemToCommander(SimWorld world, int teamId, int invSlotIdx, int commanderId)
    {
        if ((uint)teamId >= MaxTeams || (uint)invSlotIdx >= InventoryCapacity) return false;
        if ((uint)commanderId >= (uint)world.Commanders.Store.CommanderCount) return false;
        ref var cmd = ref world.Commanders.Store.Commanders[commanderId];
        if (cmd.Active == 0 || cmd.TeamId != teamId) return false;

        int absSlot = teamId * InventoryCapacity + invSlotIdx;
        ref var item = ref Inventory[absSlot];
        if (item.ItemUid == 0) return false;

        int gearIdx = item.SlotType - 1;
        int maxGear = cmd.IsFieldOfficer != 0 ? 4 : 6;
        if ((uint)gearIdx >= (uint)maxGear) return false;

        // Unequip existing item in this slot
        int prevUid = world.Commanders.Store.EquippedItems[commanderId * CommanderStore.GearSlotsPerCommander + gearIdx];
        if (prevUid != 0)
        {
            int invBase = teamId * InventoryCapacity;
            for (int i = 0; i < InventoryCapacity; i++)
            {
                if (Inventory[invBase + i].ItemUid == (uint)prevUid)
                {
                    Inventory[invBase + i].EquippedByCommander = -1;
                    break;
                }
            }
        }

        item.EquippedByCommander = (short)commanderId;
        world.Commanders.Store.EquippedItems[commanderId * CommanderStore.GearSlotsPerCommander + gearIdx] = (int)item.ItemUid;

        // Update Modular Rig visual weapon/armor immediately!
        ref readonly var spec = ref EmpireCatalogs.GetItemSpec(item.CatalogId);
        if (item.SlotType == (byte)ItemSlotKind.Weapon && spec.WeaponVisual != ForgeWeaponVisual.Default)
            cmd.WeaponVisualId = (byte)spec.WeaponVisual;
        if (item.SlotType == (byte)ItemSlotKind.Armor && spec.ArmorVisual != ForgeArmorVisual.Default)
            cmd.ArmorVisualId = (byte)spec.ArmorVisual;

        ApplyCommanderGearAndMountStats(world, commanderId);
        return true;
    }

    public CommanderSoftCappedStats ComputeCommanderSoftCappedStats(SimWorld world, int commanderId)
    {
        var res = new CommanderSoftCappedStats();
        if ((uint)commanderId >= (uint)world.Commanders.Store.CommanderCount) return res;
        ref readonly var cmd = ref world.Commanders.Store.Commanders[commanderId];
        int teamId = cmd.TeamId;
        if ((uint)teamId >= MaxTeams) return res;

        float rawDps = 0f, rawEhp = 0f, rawAura = 0f, rawCd = 0f, rawEnergy = 0f, rawDr = 0f, rawSpd = 0f;
        int invBase = teamId * InventoryCapacity;
        int maxGear = cmd.IsFieldOfficer != 0 ? 4 : 6;

        for (int g = 0; g < maxGear; g++)
        {
            int uid = world.Commanders.Store.EquippedItems[commanderId * CommanderStore.GearSlotsPerCommander + g];
            if (uid == 0) continue;
            for (int i = 0; i < InventoryCapacity; i++)
            {
                ref readonly var it = ref Inventory[invBase + i];
                if (it.ItemUid != (uint)uid) continue;

                ref readonly var spec = ref EmpireCatalogs.GetItemSpec(it.CatalogId);
                float rarScale = ((int)it.Rarity * 0.15f + 0.25f) * (1f + it.TemperLevel * 0.04f);
                float heirloomScale = (it.Flags & ItemFlags.Heirloom) != 0
                    ? IO.DynastyVaultStore.GetEraScaledHeirloomFactor(GetTeamEra(teamId))
                    : 1f;
                float val = spec.MainStatValue * MathF.Min(1.20f, rarScale) * heirloomScale;
                if (it.SlotType == 1) rawDps += val;
                else if (it.SlotType == 2) rawEhp += val;
                else if (it.SlotType == 4) { rawAura += 3.5f; rawCd += 0.10f; }
                else if (it.SlotType == 5) { rawEnergy += 0.12f; rawDr += 0.08f; }
                if (it.CatalogId == 2) res.GrantsSkyPiercer = true;
                if ((it.Flags & ItemFlags.Heirloom) != 0) rawEnergy += 0.03f;
                break;
            }
        }

        // Mount Slot [3]
        int baseBeast = teamId * BeastsPerTeam;
        for (int b = 0; b < BeastsPerTeam; b++)
        {
            ref readonly var beast = ref TamedBeasts[baseBeast + b];
            if (beast.Active != 0 && beast.Role == BeastRoleKind.CommanderMount && beast.AssignedId == commanderId)
            {
                ref readonly var bSpec = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)beast.SpeciesId);
                rawSpd += bSpec.MountSpeedBonus;
                rawEhp += bSpec.MountHpBonus;
                if (bSpec.GrantsOverCliff) res.GrantsOverCliff = true;
                if (bSpec.GrantsAmphibious) res.GrantsAmphibious = true;
                if (bSpec.GrantsFlying) res.GrantsFlying = true;
                if (bSpec.GrantsDetector) res.GrantsDetector = true;
                break;
            }
        }

        // Watchlist #9 Hyperbolic Soft-Cap
        res.WeaponDpsMult = HyperbolicSoftCap(rawDps, 0.22f);
        res.ArmorEhpMult = HyperbolicSoftCap(rawEhp, 0.25f);
        res.AuraRadiusBonus = HyperbolicSoftCap(rawAura, 4.0f);
        res.CooldownReduction = HyperbolicSoftCap(rawCd, 0.20f);
        res.EnergyRegenMult = HyperbolicSoftCap(rawEnergy, 0.25f);
        res.DirectDmgReduction = MathF.Min(0.60f, HyperbolicSoftCap(rawDr, 0.45f));
        res.MoveSpeedBonus = HyperbolicSoftCap(rawSpd, 0.30f);
        return res;
    }

    public void ApplyCommanderGearAndMountStats(SimWorld world, int commanderId)
    {
        if ((uint)commanderId >= (uint)world.Commanders.Store.CommanderCount) return;
        ref var c = ref world.Commanders.Store.Commanders[commanderId];
        var st = ComputeCommanderSoftCappedStats(world, commanderId);

        if (c.UnitSlot >= 0 && world.Store.IsAlive(new UnitHandle(c.UnitSlot, c.UnitGen)))
        {
            int s = c.UnitSlot;
            float baseSpd = c.Archetype == CommanderArchetype.Lyra ? 58f : (c.Archetype == CommanderArchetype.Mira ? 48f : 52f);
            world.Store.MaxSpeed[s] = baseSpd * (1f + st.MoveSpeedBonus);

            if (st.GrantsFlying)
            {
                world.Store.MoveType[s] = Map.MovementType.Air;
                world.Store.Flags[s] |= UnitFlags.Air;
                world.Store.Height[s] = 22f;
            }
            else if (st.GrantsAmphibious)
            {
                world.Store.MoveType[s] = Map.MovementType.Hover;
                world.Store.Flags[s] &= ~UnitFlags.Air;
                world.Store.Height[s] = 0f;
            }
            else if (st.GrantsOverCliff)
            {
                world.Store.MoveType[s] = Map.MovementType.OverCliff;
                world.Store.Flags[s] &= ~UnitFlags.Air;
                world.Store.Height[s] = 0f;
            }
        }
    }

}
