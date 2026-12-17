namespace AetherCrown.Rendering;

public readonly record struct TurretVisualSpec(
    int Cell,
    float QuadSize,
    float OffsetX,
    float OffsetY,
    float DrawOffsetX,
    float DrawOffsetY,
    bool ApplyTeamColors);

public readonly struct UnitVisualSpec
{
    public readonly int HullCell;
    public readonly int HullFrameCount;
    public readonly float HullQuadSize;
    public readonly int TurretCell;
    public readonly float TurretQuadSize;
    public readonly float TurretOffsetX;
    public readonly float TurretOffsetY;
    public readonly bool HasTurret;
    public readonly int WreakCell;
    public readonly float WreakQuadSize;
    public readonly float ShadowOffsetX;
    public readonly float ShadowOffsetY;
    public readonly bool IsBuilding;
    public readonly bool IsAir;
    public readonly bool ShowHealthBar;
    public readonly float VisualHalfExtent;
    public readonly int BackCell;
    public readonly float BackQuadSize;
    public readonly int DoorCell;
    public readonly float DoorQuadSize;
    public readonly float DoorOffsetX;
    public readonly float DoorClosedOffsetY;
    public readonly float DoorOpenOffsetY;
    public readonly float ProducingBayOffsetY;
    public readonly int ShieldCell;
    public readonly float ShieldQuadSize;
    public readonly bool HasSplastEffect;
    public readonly bool CanCarryCargo;
    public readonly TurretVisualSpec[]? MultiTurrets;
    public readonly UnitKinematicsSpec? Kinematics;
    public readonly bool IsDirectional8;
    public readonly byte DirActionCols;
    public readonly byte FactionOwnerId;
    public readonly byte ModularRigKindPlusOne;
    public readonly ulong WarForgePacked;

    public bool HasBack => BackCell > 0 && BackQuadSize > 0f;
    public bool HasDoor => DoorCell > 0 && DoorQuadSize > 0f;
    public bool HasShield => ShieldCell > 0 && ShieldQuadSize > 0f;
    public bool HasKinematics => Kinematics != null;
    public bool HasModularRig => ModularRigKindPlusOne > 0;
    public Rig.RigArchetypeKind ModularRigKind => (Rig.RigArchetypeKind)(ModularRigKindPlusOne - 1);

    public static ulong PackWarForge(byte ch, byte cr, byte w0, byte w1, byte w2, byte aug)
        => (ulong)ch | ((ulong)cr << 8) | ((ulong)w0 << 16) | ((ulong)w1 << 24) | ((ulong)w2 << 32) | ((ulong)aug << 40);

    public static void UnpackWarForge(ulong p, out byte ch, out byte cr, out byte w0, out byte w1, out byte w2, out byte aug)
    {
        ch = (byte)(p & 0xFF);
        cr = (byte)((p >> 8) & 0xFF);
        w0 = (byte)((p >> 16) & 0xFF);
        w1 = (byte)((p >> 24) & 0xFF);
        w2 = (byte)((p >> 32) & 0xFF);
        aug = (byte)((p >> 40) & 0xFF);
    }

    public UnitVisualSpec(
        int hullCell,
        int hullFrameCount,
        float hullQuadSize,
        int turretCell,
        float turretQuadSize,
        float turretOffsetX,
        float turretOffsetY,
        bool hasTurret,
        int wreakCell,
        float wreakQuadSize,
        float shadowOffsetX,
        float shadowOffsetY,
        bool isBuilding,
        bool isAir,
        bool showHealthBar,
        float visualHalfExtent,
        int backCell = 0,
        float backQuadSize = 0f,
        int shieldCell = 0,
        float shieldQuadSize = 0f,
        bool hasSplastEffect = false,
        TurretVisualSpec[]? multiTurrets = null,
        int doorCell = 0,
        float doorQuadSize = 0f,
        float doorOffsetX = 0f,
        float doorClosedOffsetY = 0f,
        float doorOpenOffsetY = 0f,
        float producingBayOffsetY = 0f,
        UnitKinematicsSpec? kinematics = null,
        bool canCarryCargo = false,
        bool isDirectional8 = false,
        byte dirActionCols = 4,
        byte factionOwnerId = 0,
        byte modularRigKindPlusOne = 0,
        ulong warForgePacked = 0)
    {
        HullCell = hullCell;
        HullFrameCount = hullFrameCount;
        HullQuadSize = hullQuadSize;
        TurretCell = turretCell;
        TurretQuadSize = turretQuadSize;
        TurretOffsetX = turretOffsetX;
        TurretOffsetY = turretOffsetY;
        HasTurret = hasTurret;
        WreakCell = wreakCell;
        WreakQuadSize = wreakQuadSize;
        ShadowOffsetX = shadowOffsetX;
        ShadowOffsetY = shadowOffsetY;
        IsBuilding = isBuilding;
        IsAir = isAir;
        ShowHealthBar = showHealthBar;
        VisualHalfExtent = visualHalfExtent;
        BackCell = backCell;
        BackQuadSize = backQuadSize;
        DoorCell = doorCell;
        DoorQuadSize = doorQuadSize;
        DoorOffsetX = doorOffsetX;
        DoorClosedOffsetY = doorClosedOffsetY;
        DoorOpenOffsetY = doorOpenOffsetY;
        ProducingBayOffsetY = producingBayOffsetY;
        ShieldCell = shieldCell;
        ShieldQuadSize = shieldQuadSize;
        HasSplastEffect = hasSplastEffect;
        CanCarryCargo = canCarryCargo;
        MultiTurrets = multiTurrets;
        Kinematics = kinematics;
        IsDirectional8 = isDirectional8;
        DirActionCols = dirActionCols;
        FactionOwnerId = factionOwnerId;
        ModularRigKindPlusOne = modularRigKindPlusOne;
        WarForgePacked = warForgePacked;
    }

    public static readonly UnitVisualSpec Default = new(
        hullCell: 0,
        hullFrameCount: 1,
        hullQuadSize: 128f,
        turretCell: 0,
        turretQuadSize: 0f,
        turretOffsetX: 0f,
        turretOffsetY: 0f,
        hasTurret: false,
        wreakCell: 0,
        wreakQuadSize: 0f,
        shadowOffsetX: 2f,
        shadowOffsetY: 2f,
        isBuilding: false,
        isAir: false,
        showHealthBar: true,
        visualHalfExtent: 14f);
}
