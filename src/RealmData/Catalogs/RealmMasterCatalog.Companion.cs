using System;
using System.Collections.Generic;

namespace AetherCrown.RealmData;

public sealed partial class RealmMasterCatalog
{
    public MountsConfig MountsConfig { get; private set; } = null!;
    public PetsConfig PetsConfig { get; private set; } = null!;
    public EquipmentIconsConfig IconsConfig { get; private set; } = null!;

    public MountDef[] AllMounts { get; private set; } = Array.Empty<MountDef>();
    public MountDef?[] MountsByHorseType { get; private set; } = Array.Empty<MountDef?>();
    public DragonDef[] AllDragons { get; private set; } = Array.Empty<DragonDef>();
    public ThanThuDef[] AllThanThus { get; private set; } = Array.Empty<ThanThuDef>();

    public PetDef[] AllPets { get; private set; } = Array.Empty<PetDef>();
    public PetFollowBehavior?[] PetBehaviorsByMoveType { get; private set; } = Array.Empty<PetFollowBehavior?>();
    public EquipmentIconSheetDef[] AllIconSheets { get; private set; } = Array.Empty<EquipmentIconSheetDef>();

    private readonly Dictionary<string, int> _mountIndexById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _dragonIndexById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _thanThuIndexById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _petIndexById = new(StringComparer.Ordinal);

    private void LoadCompanionDomain(RealmVfsBridge bridge)
    {
        MountsConfig = bridge.ReadCharacterJson<MountsConfig>("mounts/mounts.json");
        PetsConfig = bridge.ReadCharacterJson<PetsConfig>("pets/pets.json");
        IconsConfig = bridge.ReadCharacterJson<EquipmentIconsConfig>("icons/icons.json");

        // 1. Mounts flat array + horseType lookup
        int mCount = MountsConfig.Mounts.Count;
        AllMounts = new MountDef[mCount];
        _mountIndexById.Clear();
        int maxHorseType = 0;
        for (int i = 0; i < mCount; i++)
        {
            MountDef m = MountsConfig.Mounts[i];
            AllMounts[i] = m;
            _mountIndexById[m.MountId] = i;
            if (m.HorseType > maxHorseType) maxHorseType = m.HorseType;
        }
        MountsByHorseType = new MountDef?[maxHorseType + 1];
        for (int i = 0; i < mCount; i++)
            if (AllMounts[i].HorseType >= 0)
                MountsByHorseType[AllMounts[i].HorseType] = AllMounts[i];

        // 2. Dragons flat array
        int dCount = MountsConfig.Dragons.Count;
        AllDragons = new DragonDef[dCount];
        _dragonIndexById.Clear();
        for (int i = 0; i < dCount; i++)
        {
            AllDragons[i] = MountsConfig.Dragons[i];
            _dragonIndexById[AllDragons[i].DragonId] = i;
        }

        // 3. ThanThu flat array
        int ttCount = MountsConfig.ThanThus.Count;
        AllThanThus = new ThanThuDef[ttCount];
        _thanThuIndexById.Clear();
        for (int i = 0; i < ttCount; i++)
        {
            AllThanThus[i] = MountsConfig.ThanThus[i];
            _thanThuIndexById[AllThanThus[i].ThanThuId] = i;
        }

        // 4. Pets flat array + moveType behavior lookup
        int pCount = PetsConfig.Pets.Count;
        AllPets = new PetDef[pCount];
        _petIndexById.Clear();
        for (int i = 0; i < pCount; i++)
        {
            AllPets[i] = PetsConfig.Pets[i];
            _petIndexById[AllPets[i].PetId] = i;
        }

        int maxMoveType = 0;
        for (int i = 0; i < PetsConfig.Behaviors.Count; i++)
            if (PetsConfig.Behaviors[i].MoveType > maxMoveType) maxMoveType = PetsConfig.Behaviors[i].MoveType;

        PetBehaviorsByMoveType = new PetFollowBehavior?[maxMoveType + 1];
        for (int i = 0; i < PetsConfig.Behaviors.Count; i++)
        {
            PetFollowBehavior b = PetsConfig.Behaviors[i];
            if (b.MoveType >= 0) PetBehaviorsByMoveType[b.MoveType] = b;
        }

        // 5. Icon sheets flat array
        int icCount = IconsConfig.Sheets.Count;
        AllIconSheets = new EquipmentIconSheetDef[icCount];
        for (int i = 0; i < icCount; i++)
            AllIconSheets[i] = IconsConfig.Sheets[i];
    }

    public MountDef? GetMount(int index)
        => (uint)index < (uint)AllMounts.Length ? AllMounts[index] : null;

    public MountDef? GetMountByHorseType(int horseType)
        => (uint)horseType < (uint)MountsByHorseType.Length ? MountsByHorseType[horseType] : null;

    public int GetMountIndex(string? mountId)
        => !string.IsNullOrEmpty(mountId) && _mountIndexById.TryGetValue(mountId, out int idx) ? idx : -1;

    public DragonDef? GetDragon(int index)
        => (uint)index < (uint)AllDragons.Length ? AllDragons[index] : null;

    public ThanThuDef? GetThanThu(int index)
        => (uint)index < (uint)AllThanThus.Length ? AllThanThus[index] : null;

    public PetDef? GetPet(int index)
        => (uint)index < (uint)AllPets.Length ? AllPets[index] : null;

    public int GetPetIndex(string? petId)
        => !string.IsNullOrEmpty(petId) && _petIndexById.TryGetValue(petId, out int idx) ? idx : -1;

    public PetFollowBehavior? GetPetBehavior(int moveType)
    {
        if ((uint)moveType < (uint)PetBehaviorsByMoveType.Length && PetBehaviorsByMoveType[moveType] != null)
            return PetBehaviorsByMoveType[moveType];
        return PetsConfig.Behaviors.Count > 0 ? PetsConfig.Behaviors[0] : null;
    }
}
