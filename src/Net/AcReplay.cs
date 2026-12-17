using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using AetherCrown.SimCore;
using AetherCrown.UI;

namespace AetherCrown.Net;

/// <summary>
/// Full 1:1 port of AetherCrown simulation architecture command types.
/// </summary>
public enum ReplayCommandKind : byte
{
    Move = 1,
    AttackMove = 2,
    Stop = 3,
    Guard = 4,
    Patrol = 5,
    Reclaim = 6,
    AttackTarget = 7,
    HoldPosition = 8,
    Build = 9,
    Produce = 10,
    Upgrade = 11,
    CancelQueue = 12,
    CancelBuild = 13,
    ExecuteAction = 14,
    SetRally = 15,
    LoadTransport = 16,
    UnloadTransport = 17,
    NukeLaunch = 18,
    Chat = 19,
    Surrender = 20,
    Repair = 21,
    ReclaimTile = 22,
    AssistBuild = 23,
    InfiniteQueueToggle = 24,
    ChangeStepRate = 25,
    MapPing = 26,
    CommanderSkillCast = 32,
    SetStandingOrder = 33,
    ReleaseManualLock = 34,
    CivicActionTrigger = 35,
    DeityMiracleCast = 36,
    DungeonEnterOrExtract = 37,
    CoopShareSupply = 38,
    FlagJointCrusade = 39,
    HireMercenarySnapshot = 40,
    EventChoiceOrder = 41,
    CampaignChoiceOrder = 42,
    SandboxCommandOrder = 43,
    ToggleRoyalEdict = 44,
    ResolveTribunal = 45,
    CouncilVoteOrLobby = 46,
    TriggerTerraformingAct = 47,
    ActivateGeoEngineSpire = 48,
    AdvanceEmpireEraOrder = 70,
    HatcheryActionOrder = 71,
    SelectPatronDeityOrder = 72,
    CastDeityMiracleOrder = 73,
    SetRacePolicyOrder = 74,
    HoldGrandUnityFestivalOrder = 75,
    MultiracialDoctrineOrAuxOrder = 76,
    TitanDeployOrRefitOrder = 77,
    RuneRailOrder = 78,
    CorsairContractOrBounty = 79,
    SetPortOrSkyMode = 80,
    MultiModalRouteOrder = 81,
    WaygateLinkAndJump = 57,
    WaygateUpgradeOrSealAction = 58,
    SanctumInteractAction = 59,
    MercenaryBidAction = 49,
    NemesisBountyAction = 50,
    SaveWarForgePattern = 51,
    DeleteOrArchivePattern = 52,
    ToggleFactoryBuildSlot = 53,
    GuildContractAction = 54,
    GauntletInnOrRefitAction = 55,
    MonumentPilgrimAction = 56,
    CreateOrToggleTradeRoute = 60,
    TradeGuildContractAction = 61,
    EconomicWarfareOrder = 62,
    FieldCommissionDecision = 63,
    AcademyMentorshipOrRetrain = 64,
    DynastySuccessionAction = 65,
    WarExpeditionAction = 66,
    GauntletSelectNodeOrMutator = 67
}

public readonly record struct ReplayCommand(
    long Tick,
    ReplayCommandKind Kind,
    int TeamId,
    float DestX,
    float DestY,
    int[] UnitSlots,
    int TargetSlot = -1,
    uint TargetGen = 0u,
    ushort TypeId = 0,
    string StringArg = "",
    bool BoolArg = false);

public sealed class ReplayHeader
{
    public int Version { get; set; } = 2;
    public int MatchSeed { get; set; } = 4242;
    public string MapVfsPath { get; set; } = "";
    public string MapHash { get; set; } = "";
    public double StartingCredits { get; set; } = 4000.0;
    public int StartingUnits { get; set; } = StartingUnitsPresets.Normal;
    public int AiDifficulty { get; set; }
    public double IncomeMultiplier { get; set; } = 1.0;
    public bool FogEnabled { get; set; } = true;
    public FogMode FogMode { get; set; } = FogMode.LosFog;
    public bool AllowNukes { get; set; } = true;
    public bool SharedControl { get; set; }
    public bool EnableVoidLeviathans { get; set; } = true;
    public int TeamUnitCap { get; set; } = 1000;
    public long TotalTicks { get; set; }
    public ulong FinalChecksum { get; set; }
    public readonly MatchSlotConfig[] Slots = new MatchLaunchConfig().Slots;

    public MatchLaunchConfig ToLaunchConfig()
    {
        var cfg = new MatchLaunchConfig
        {
            MapVfsPath = MapVfsPath,
            StartingCredits = StartingCredits,
            StartingUnits = StartingUnits,
            AiDifficulty = AiDifficulty,
            IncomeMultiplier = IncomeMultiplier,
            FogEnabled = FogEnabled,
            FogMode = FogMode,
            AllowNukes = AllowNukes,
            SharedControl = SharedControl,
            EnableVoidLeviathans = EnableVoidLeviathans,
            TeamUnitCap = TeamUnitCap
        };
        for (int i = 0; i < 20; i++)
        {
            MatchSlotConfig s = Slots[i];
            cfg.Slots[i] = new MatchSlotConfig
            {
                SlotIndex = i,
                IsOccupied = s.IsOccupied,
                IsAi = s.IsAi,
                IsSpectator = s.IsSpectator,
                PlayerName = s.PlayerName,
                SpawnPointIndex = s.SpawnPointIndex,
                Alliance = s.Alliance,
                ColorTeamId = s.ColorTeamId,
                AiDifficulty = s.AiDifficulty,
                StartingUnitsOverride = s.StartingUnitsOverride
            };
        }
        return cfg;
    }

    public static ReplayHeader FromLaunchConfig(MatchLaunchConfig cfg, int seed, string mapHash = "")
    {
        var h = new ReplayHeader
        {
            MatchSeed = seed,
            MapVfsPath = cfg.MapVfsPath,
            MapHash = mapHash,
            StartingCredits = cfg.StartingCredits,
            StartingUnits = cfg.StartingUnits,
            AiDifficulty = cfg.AiDifficulty,
            IncomeMultiplier = cfg.IncomeMultiplier,
            FogEnabled = cfg.FogEnabled,
            FogMode = cfg.FogMode,
            AllowNukes = cfg.AllowNukes,
            SharedControl = cfg.SharedControl,
            EnableVoidLeviathans = cfg.EnableVoidLeviathans,
            TeamUnitCap = cfg.TeamUnitCap
        };
        for (int i = 0; i < 20; i++)
        {
            MatchSlotConfig s = cfg.Slots[i];
            h.Slots[i] = new MatchSlotConfig
            {
                SlotIndex = i,
                IsOccupied = s.IsOccupied,
                IsAi = s.IsAi,
                IsSpectator = s.IsSpectator,
                PlayerName = s.PlayerName,
                SpawnPointIndex = s.SpawnPointIndex,
                Alliance = s.Alliance,
                ColorTeamId = s.ColorTeamId,
                AiDifficulty = s.AiDifficulty,
                StartingUnitsOverride = s.StartingUnitsOverride
            };
        }
        return h;
    }
}

/// <summary>
/// Deterministic command stream recorder, compact gzip replay file serializer (v2 with full header),
/// and 64-bit FNV-1a state checksum calculator for Replay & Multiplayer desync verification.
/// </summary>
public sealed partial class AcReplayLog
{
    public string MapVfsPath
    {
        get => Header.MapVfsPath;
        init => Header.MapVfsPath = value;
    }

    public ReplayHeader Header { get; set; } = new();
    public readonly List<ReplayCommand> Commands = new();

    public event Action<int, string>? ChatMessageReplayed;

    public void Record(long tick, ReplayCommandKind kind, int teamId, float x, float y, int[] unitSlots)
        => Record(new ReplayCommand(tick, kind, teamId, x, y, unitSlots));

    public void Record(ReplayCommand cmd)
    {
        int[] copy = new int[cmd.UnitSlots.Length];
        Array.Copy(cmd.UnitSlots, copy, cmd.UnitSlots.Length);
        Commands.Add(cmd with { UnitSlots = copy });
    }

    public byte[] Serialize()
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        using (var bw = new BinaryWriter(gz, Encoding.UTF8, leaveOpen: true))
        {
            bw.Write("ACRP2");
            bw.Write(Header.Version);
            bw.Write(Header.MatchSeed);
            bw.Write(Header.MapVfsPath ?? "");
            bw.Write(Header.MapHash ?? "");
            bw.Write(Header.StartingCredits);
            bw.Write(Header.StartingUnits);
            bw.Write(Header.AiDifficulty);
            bw.Write(Header.IncomeMultiplier);
            bw.Write(Header.FogEnabled);
            bw.Write((byte)Header.FogMode);
            bw.Write(Header.AllowNukes);
            bw.Write(Header.SharedControl);
            bw.Write(Header.EnableVoidLeviathans);
            bw.Write(Header.TeamUnitCap);
            bw.Write(Header.TotalTicks);
            bw.Write(Header.FinalChecksum);

            for (int i = 0; i < 20; i++)
            {
                MatchSlotConfig s = Header.Slots[i];
                bw.Write(s.IsOccupied);
                bw.Write(s.IsAi);
                bw.Write(s.IsSpectator);
                bw.Write(s.PlayerName ?? "");
                bw.Write(s.SpawnPointIndex);
                bw.Write(s.Alliance);
                bw.Write(s.ColorTeamId);
                bw.Write(s.AiDifficulty);
                bw.Write(s.StartingUnitsOverride);
            }

            bw.Write(Commands.Count);
            foreach (ReplayCommand c in Commands)
                WriteCommand(bw, c);
            bw.Flush();
        }
        return ms.ToArray();
    }

    public static void WriteCommand(BinaryWriter bw, in ReplayCommand c)
    {
        bw.Write(c.Tick);
        bw.Write((byte)c.Kind);
        bw.Write(c.TeamId);
        bw.Write(c.DestX);
        bw.Write(c.DestY);
        bw.Write(c.TargetSlot);
        bw.Write(c.TargetGen);
        bw.Write(c.TypeId);
        bw.Write(c.StringArg ?? "");
        bw.Write(c.BoolArg);
        bw.Write(c.UnitSlots.Length);
        foreach (int s in c.UnitSlots) bw.Write(s);
    }

    public static ReplayCommand ReadCommand(BinaryReader br, bool v2)
    {
        long tick = br.ReadInt64();
        var kind = (ReplayCommandKind)br.ReadByte();
        int team = br.ReadInt32();
        float x = br.ReadSingle();
        float y = br.ReadSingle();
        int targetSlot = v2 ? br.ReadInt32() : -1;
        uint targetGen = v2 ? br.ReadUInt32() : 0u;
        ushort typeId = v2 ? br.ReadUInt16() : (ushort)0;
        string strArg = v2 ? br.ReadString() : "";
        bool boolArg = v2 ? br.ReadBoolean() : false;
        int n = br.ReadInt32();
        int[] slots = new int[n];
        for (int k = 0; k < n; k++) slots[k] = br.ReadInt32();
        return new ReplayCommand(tick, kind, team, x, y, slots, targetSlot, targetGen, typeId, strArg, boolArg);
    }

    public static AcReplayLog Deserialize(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var br = new BinaryReader(gz, Encoding.UTF8);

        string magic = br.ReadString();
        bool isV2 = magic == "ACRP2";
        if (!isV2 && magic != "ACRP")
            throw new InvalidDataException("Invalid replay header");

        var log = new AcReplayLog();
        if (isV2)
        {
            log.Header.Version = br.ReadInt32();
            log.Header.MatchSeed = br.ReadInt32();
            log.Header.MapVfsPath = br.ReadString();
            log.Header.MapHash = br.ReadString();
            log.Header.StartingCredits = br.ReadDouble();
            log.Header.StartingUnits = br.ReadInt32();
            log.Header.AiDifficulty = br.ReadInt32();
            log.Header.IncomeMultiplier = br.ReadDouble();
            log.Header.FogEnabled = br.ReadBoolean();
            log.Header.FogMode = (FogMode)br.ReadByte();
            log.Header.AllowNukes = br.ReadBoolean();
            log.Header.SharedControl = br.ReadBoolean();
            log.Header.EnableVoidLeviathans = br.ReadBoolean();
            log.Header.TeamUnitCap = br.ReadInt32();
            log.Header.TotalTicks = br.ReadInt64();
            log.Header.FinalChecksum = br.ReadUInt64();

            for (int i = 0; i < 20; i++)
            {
                log.Header.Slots[i] = new MatchSlotConfig
                {
                    SlotIndex = i,
                    IsOccupied = br.ReadBoolean(),
                    IsAi = br.ReadBoolean(),
                    IsSpectator = br.ReadBoolean(),
                    PlayerName = br.ReadString(),
                    SpawnPointIndex = br.ReadInt32(),
                    Alliance = br.ReadInt32(),
                    ColorTeamId = br.ReadInt32(),
                    AiDifficulty = br.ReadInt32(),
                    StartingUnitsOverride = br.ReadInt32()
                };
            }
        }
        else
        {
            log.Header.MapVfsPath = br.ReadString();
        }

        int count = br.ReadInt32();
        for (int i = 0; i < count; i++)
            log.Commands.Add(ReadCommand(br, isV2));
        return log;
    }
}
