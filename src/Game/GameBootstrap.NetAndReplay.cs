using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.UI;

namespace AetherCrown;

public partial class GameBootstrap
{
    private AcReplayLog? _activeReplayLog;
    private AcReplayLog? _playbackReplay;
    private int _replayCursor;
    private bool _isReplayMode;
    private bool _replaySavedForCurrentMatch;
    private readonly List<ReplayCommand> _localPendingNetCmds = new(16);

    public void StartCoopHostSession(int port = AcLockstepNet.DefaultPort, int coopPlayers = 2, int matchSeed = 4242)
    {
        CloseNetSession();
        _netSession = new AcLockstepNet(port, isHost: true)
        {
            HostName = _settings.PlayerName,
            MaxPlayers = Math.Clamp(coopPlayers, 2, 4),
            MatchSeed = matchSeed,
            ModHash = "vanilla",
            InGame = true
        };
        BindInGameNetCallbacks(_netSession);
        _simWorld.Dungeons.IsCoopMode = true;
        if (_simWorld.Pathing.FlowCache != null)
            _simWorld.Pathing.FlowCache.DeterministicSync = true;
    }

    public void JoinCoopSession(string hostIp, int port = AcLockstepNet.DefaultPort)
    {
        CloseNetSession();
        _netSession = new AcLockstepNet(0, isHost: false)
        {
            ModHash = "vanilla"
        };
        BindInGameNetCallbacks(_netSession);
        _netSession.SendJoinRequest(hostIp, port, _settings.PlayerName);
    }

    public void CloseNetSession()
    {
        _netSession?.Dispose();
        _netSession = null;
        _simWorld.Dungeons.IsCoopMode = false;
    }

    private void InitializeNetAndReplayHooks()
    {
        _inGameHud.QuickSaveRequested += QuickSave;
        _inGameHud.QuickLoadRequested += QuickLoad;
        _inGameHud.NamedSaveRequested += SaveNamedGame;
        _inGameHud.HudCommandIssued += (kind, x, y, slots, typeId, strArg, boolArg) =>
            RecordOrQueuePlayerCommand(kind, x, y, slots, typeId: typeId, stringArg: strArg, boolArg: boolArg);
        _inGameHud.InGameChatSubmitted += (msg, alliesOnly) =>
        {
            int team = _inGameHud.PlayerTeamId;
            if (_netSession != null && _netSession.InGame)
            {
                _netSession.SendLobbyChat(_settings.PlayerName, msg, alliesOnly, team);
            }
            else
            {
                _inGameHud.AppendInGameChat(_settings.PlayerName, msg, alliesOnly);
                RecordOrQueuePlayerCommand(ReplayCommandKind.Chat, 0f, 0f, Array.Empty<int>(), stringArg: msg, boolArg: alliesOnly);
            }
        };
    }

    private void BindInGameNetCallbacks(AcLockstepNet net)
    {
        net.LobbyChatReceived += (sender, msg, alliesOnly, senderTeam) =>
        {
            Callable.From(() =>
            {
                if (_inMenuMode) return;
                if (alliesOnly && _simWorld.Economy.GetTeam(senderTeam).Alliance != _simWorld.Economy.GetTeam(_inGameHud.PlayerTeamId).Alliance)
                    return;
                _inGameHud.AppendInGameChat(sender, msg, alliesOnly);
            }).CallDeferred();
        };
        net.DesyncOccurred += (_, details) =>
            Callable.From(() => _inGameHud.SetDesyncBanner(true, details)).CallDeferred();
    }

    private bool StepSimulationFixedTick(float dt)
    {
        long nextTick = _simWorld.TickNumber + 1;

        if (_isReplayMode && _playbackReplay != null)
        {
            _playbackReplay.ApplyTickCommands(_simWorld, _unitRegistry, nextTick, ref _replayCursor);
            long simTs0 = RwFrameProfiler.BeginScope();
            _simWorld.Step(dt);
            RwFrameProfiler.EndScope(PerfScope.Sim, simTs0);
            long aiTs0 = RwFrameProfiler.BeginScope();
            _aiBrain.Tick(_simWorld, _unitRegistry, dt, (float)Engine.GetFramesPerSecond());
            RwFrameProfiler.EndScope(PerfScope.Ai, aiTs0);
            return true;
        }

        if (!_inMenuMode && _netSession != null && _netSession.InGame)
        {
            _netSession.PollIncoming();
            if (_netSession.TryConsumeReconnectedSnapshot(out byte[] snapBytes))
            {
                AcSaveGame.LoadFromBytes(snapBytes, _simWorld, _unitRegistry, _tmxLoader, _aiBrain);
                _simWorld.Dungeons.IsCoopMode = true;
                if (_simWorld.Pathing.FlowCache != null)
                    _simWorld.Pathing.FlowCache.DeterministicSync = true;
            }
            if (!_netSession.CanAdvanceTick(nextTick))
                return false;

            ulong checksum = (_simWorld.TickNumber % 60 == 0)
                ? AcReplayLog.ComputeStateChecksum(_simWorld)
                : 0UL;

            ReplayCommand[] outgoing = _localPendingNetCmds.Count > 0
                ? _localPendingNetCmds.ToArray()
                : Array.Empty<ReplayCommand>();
            _localPendingNetCmds.Clear();

            _netSession.SubmitLocalTurn(_simWorld.TickNumber, _inGameHud.PlayerTeamId, checksum, "", outgoing);

            List<ReplayCommand> turnCmds = _netSession.DrainCommandsForTurn(nextTick);
            for (int i = 0; i < turnCmds.Count; i++)
            {
                ReplayCommand c = turnCmds[i];
                AcReplayLog.ApplyCommand(_simWorld, _unitRegistry, in c);
                _activeReplayLog?.Record(c);
            }

            if (checksum != 0UL)
                _netSession.VerifyChecksum(_simWorld.TickNumber, checksum);
        }

        long simTs = RwFrameProfiler.BeginScope();
        _simWorld.Step(dt);
        RwFrameProfiler.EndScope(PerfScope.Sim, simTs);

        long aiTs = RwFrameProfiler.BeginScope();
        _aiBrain.Tick(_simWorld, _unitRegistry, dt, (float)Engine.GetFramesPerSecond());
        RwFrameProfiler.EndScope(PerfScope.Ai, aiTs);

        if (!_inMenuMode && !_replaySavedForCurrentMatch && _simWorld.Triggers.Outcome != MatchOutcome.Ongoing)
        {
            FlushActiveReplayToDisk();
            if (_simWorld.Triggers.Outcome == MatchOutcome.Victory)
            {
                var vault = DynastyVaultStore.Load();
                DynastyVaultStore.RecordValidVictory(
                    vault,
                    _simWorld.Director.IsCreativeSandbox,
                    _simWorld.Director.HasModdedCombatStats,
                    _simWorld.Director.Campaign.Completed != 0);
            }
        }

        return true;
    }

    private void RecordOrQueuePlayerCommand(
        ReplayCommandKind kind,
        float x,
        float y,
        int[] unitSlots,
        int targetSlot = -1,
        uint targetGen = 0u,
        ushort typeId = 0,
        string stringArg = "",
        bool boolArg = false)
    {
        if (_inMenuMode || _isReplayMode) return;
        long tick = _simWorld.TickNumber + 1;
        var cmd = new ReplayCommand(tick, kind, _inGameHud.PlayerTeamId, x, y, unitSlots, targetSlot, targetGen, typeId, stringArg, boolArg);

        if (_netSession != null && _netSession.InGame)
        {
            long execTick = _simWorld.TickNumber + Math.Max(1, _netSession.InputDelayTicks);
            _localPendingNetCmds.Add(cmd with { Tick = execTick });
            return;
        }

        _activeReplayLog?.Record(cmd);
    }

    private void QuickSave()
    {
        if (_inMenuMode || _simWorld.CurrentMap == null) return;
        string path = AcUserPaths.GetSaveFilePath("quicksave.acsave");
        AcSaveGame.SaveToFile(path, _simWorld, _aiBrain);
        _inGameHud.ShowToast("Quick Saved (F5)");
    }

    private void QuickLoad()
    {
        string path = AcUserPaths.GetSaveFilePath("quicksave.acsave");
        if (!File.Exists(path))
        {
            _inGameHud.ShowToast("No quicksave.acsave found");
            return;
        }
        LaunchConfiguredMatch(new MatchLaunchConfig { LoadSavePath = path });
        _inGameHud.ShowToast("Quick Loaded (F9)");
    }

    private void SaveNamedGame(string name)
    {
        if (_simWorld.CurrentMap == null) return;
        string safe = string.Join("_", name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(safe)) safe = $"save_{DateTime.Now:yyyyMMdd_HHmmss}";
        if (!safe.EndsWith(".acsave", StringComparison.OrdinalIgnoreCase)) safe += ".acsave";
        string path = AcUserPaths.GetSaveFilePath(safe);
        AcSaveGame.SaveToFile(path, _simWorld, _aiBrain);
        _inGameHud.ShowToast($"Saved: {safe}");
    }

    private void FlushActiveReplayToDisk()
    {
        if (_activeReplayLog == null || _replaySavedForCurrentMatch || _isReplayMode) return;
        if (_simWorld.TickNumber < 30 && _activeReplayLog.Commands.Count == 0) return;
        if ((_lastLaunchConfig?.IsMultiplayer ?? false) && !_settings.SaveMultiplayerReplays) return;

        _replaySavedForCurrentMatch = true;
        _activeReplayLog.Header.TotalTicks = _simWorld.TickNumber;
        _activeReplayLog.Header.FinalChecksum = AcReplayLog.ComputeStateChecksum(_simWorld);

        string mapSlug = Path.GetFileNameWithoutExtension(_activeReplayLog.MapVfsPath);
        string safeMap = string.Join("_", mapSlug.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(safeMap)) safeMap = "match";
        string file = $"{safeMap}_{DateTime.Now:yyyyMMdd_HHmmss}.acreplay";
        try
        {
            File.WriteAllBytes(AcUserPaths.GetReplayFilePath(file), _activeReplayLog.Serialize());
        }
        catch { }
    }

    private string ComputeMapVfsHash(string mapVfsPath)
    {
        if (string.IsNullOrEmpty(mapVfsPath) || !_vfs.Exists(mapVfsPath)) return "0";
        byte[] data = _vfs.ReadAllBytes(mapVfsPath);
        ulong h = 14695981039346656037UL;
        for (int i = 0; i < data.Length; i++)
            h = (h ^ data[i]) * 1099511628211UL;
        return h.ToString("X16");
    }

    private string ComputeActiveModHash()
        => _menuScreens.CurrentLaunchConfig.EnableVoidLeviathans ? "vl1" : "vl0";

    private static void CopyLaunchConfig(MatchLaunchConfig src, MatchLaunchConfig dst)
    {
        dst.MapVfsPath = src.MapVfsPath;
        dst.StartingCredits = src.StartingCredits;
        dst.StartingUnits = src.StartingUnits;
        dst.AiDifficulty = src.AiDifficulty;
        dst.IncomeMultiplier = src.IncomeMultiplier;
        dst.FogEnabled = src.FogEnabled;
        dst.FogMode = src.FogMode;
        dst.AllowNukes = src.AllowNukes;
        dst.SharedControl = src.SharedControl;
        dst.EnableVoidLeviathans = src.EnableVoidLeviathans;
        dst.IsSandboxMode = src.IsSandboxMode;
        dst.TeamUnitCap = src.TeamUnitCap;
        for (int i = 0; i < 20; i++)
            dst.Slots[i] = src.Slots[i];
    }

    private int[] CollectSelectedUnitSlotsArray()
    {
        var list = new List<int>(64);
        for (int i = 0; i < _simWorld.Store.ActiveCount; i++)
        {
            int s = _simWorld.Store.ActiveIndices[i];
            if ((_simWorld.Store.Flags[s] & UnitFlags.Selected) != 0)
                list.Add(s);
        }
        return list.ToArray();
    }
}
