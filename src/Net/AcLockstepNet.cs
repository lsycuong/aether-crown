using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AetherCrown.SimCore;
using AetherCrown.UI;

namespace AetherCrown.Net;

public enum NetPacketKind : byte
{
    Turn = 1,
    Ack = 2,
    JoinRequest = 3,
    JoinAccept = 4,
    JoinReject = 5,
    LobbyState = 6,
    ClientReady = 7,
    ClientSlotEdit = 8,
    LobbyChat = 9,
    StartMatch = 10,
    Kick = 11,
    Heartbeat = 12,
    SnapshotChunk = 13
}

public sealed record NetTurnPacket(
    long TurnTick,
    int SenderTeamId,
    ulong StateChecksum,
    string ChatMessage,
    ReplayCommand[] Commands);

public sealed record LanServerInfo(
    string Ip,
    int Port,
    string HostName,
    string MapName,
    int PlayerCount,
    int MaxPlayers,
    string Version,
    bool IsOpen,
    int PingMs,
    string MapVfsPath = "",
    string ModHash = "",
    bool RequiresPassword = false,
    bool InGame = false);

public sealed class NetPeerState
{
    public int PeerId { get; init; }
    public IPEndPoint EndPoint { get; init; } = null!;
    public string PlayerName { get; set; } = "Player";
    public int AssignedSlot { get; set; } = -1;
    public bool IsReady { get; set; }
    public bool Connected { get; set; } = true;
    public long LastHeardMs { get; set; }
    public int PingMs { get; set; }
    public string MapHash { get; set; } = "";
    public uint LastAckedSeq { get; set; }
}

/// <summary>
/// Full 1:1 Lockstep LAN/Direct-IP Multiplayer Engine modeled on AetherCrown Lockstep UDP Protocol:
/// - LAN Broadcast Auto-Discovery (`ACLNPING` / `ACLNINFO` on port 5123)
/// - Battleroom slot/map/mod hash verification + 60s kick/ban enforcement
/// - Reliable UDP ACK/Resend + Disconnect/Timeout handling
/// - Lockstep Turn-Barrier with `InputDelayTicks` + 60-tick FNV-1a Desync Checksum verification.
/// </summary>
public sealed partial class AcLockstepNet : IDisposable
{
    public const string ProtocolVersion = "AC-1.0";
    public const int DefaultPort = 5123;
    public const int BanTimeSecondsAfterKick = 60;
    public const int DisconnectTimeoutMs = 10000;
    public const int ResendIntervalMs = 80;

    private readonly UdpClient _udp;
    private readonly List<IPEndPoint> _peers = new();
    private readonly Dictionary<int, NetPeerState> _peerById = new();
    private readonly Dictionary<string, int> _endpointToPeerId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _bannedIpUntilMs = new(StringComparer.OrdinalIgnoreCase);

    private readonly Queue<NetTurnPacket> _inbox = new();
    private readonly Dictionary<long, Dictionary<int, NetTurnPacket>> _turnPacketsByTick = new();
    private readonly Dictionary<long, ulong> _localChecksums = new();
    private readonly List<PendingReliableSend> _unacked = new();
    private readonly HashSet<ulong> _seenSeqKeys = new();

    private uint _nextSeq = 1;
    private int _nextPeerId = 2; // Host is always PeerId=1

    private sealed class PendingReliableSend
    {
        public uint Seq;
        public int TargetPeerId;
        public IPEndPoint EndPoint = null!;
        public byte[] Payload = Array.Empty<byte>();
        public long LastSentMs;
        public int Attempts;
    }

    public int LocalPort { get; }
    public bool IsHost { get; }
    public int LocalPeerId { get; private set; }
    public int LocalSlotIndex { get; private set; }
    public string HostName { get; set; } = "Host";
    public string MapName { get; set; } = "World War Crucible";
    public string MapVfsPath { get; set; } = "";
    public string MapHash { get; set; } = "";
    public string ModHash { get; set; } = "vanilla";
    public string Password { get; set; } = "";
    public int PlayerCount { get; set; } = 1;
    public int MaxPlayers { get; set; } = 20;
    public bool IsOpen { get; set; } = true;
    public bool InGame { get; set; }
    public bool ReliableUdpMode { get; set; } = true;
    public int InputDelayTicks { get; set; } = 4;

    public MatchLaunchConfig LobbyConfig { get; } = new();
    public int MatchSeed { get; set; } = 4242;
    public bool[] SlotReady { get; } = new bool[20];
    public bool DesyncDetected { get; private set; }
    public string DesyncDetails { get; private set; } = "";
    public string? LastRejectReason { get; private set; }
    public bool IsConnectedToHost { get; private set; }
    public bool PendingMatchStart { get; private set; }

    public event Action<string, string, bool, int>? LobbyChatReceived;
    public event Action? LobbyStateUpdated;
    public event Action<string>? RejectedOrKicked;
    public event Action<int, string>? DesyncOccurred;

    public AcLockstepNet(int port, bool isHost)
    {
        IsHost = isHost;
        LocalPeerId = isHost ? 1 : 0;
        LocalSlotIndex = isHost ? 0 : -1;
        IsConnectedToHost = isHost;
        _udp = new UdpClient(port);
        _udp.EnableBroadcast = true;
        LocalPort = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        if (isHost) SlotReady[0] = true;
    }

    public IReadOnlyCollection<NetPeerState> Peers => _peerById.Values;

    public void AddPeer(string ip, int port)
    {
        var ep = new IPEndPoint(IPAddress.Parse(ip), port);
        _peers.Add(ep);
        string epKey = ep.ToString();
        if (!_endpointToPeerId.ContainsKey(epKey))
        {
            int pid = IsHost ? _nextPeerId++ : 1;
            _endpointToPeerId[epKey] = pid;
            _peerById[pid] = new NetPeerState
            {
                PeerId = pid,
                EndPoint = ep,
                PlayerName = IsHost ? $"Peer{pid}" : HostName,
                AssignedSlot = IsHost ? Math.Clamp(pid - 1, 1, 19) : 0,
                Connected = true,
                LastHeardMs = Environment.TickCount64
            };
        }
    }

    public void BroadcastTurn(NetTurnPacket packet)
    {
        RecordTurnPacketForBarrier(LocalPeerId, packet);
        byte[] bytes = EncodeTurn(packet);
        foreach (IPEndPoint peer in _peers)
            _udp.Send(bytes, bytes.Length, peer);
        foreach (var kv in _peerById)
        {
            if (!kv.Value.Connected) continue;
            bool alreadyInList = false;
            foreach (var p in _peers)
                if (p.Equals(kv.Value.EndPoint)) { alreadyInList = true; break; }
            if (!alreadyInList)
                _udp.Send(bytes, bytes.Length, kv.Value.EndPoint);
        }
    }

    public void SubmitLocalTurn(long currentTick, int teamId, ulong stateChecksum, string chat, ReplayCommand[] commands)
    {
        long targetTurn = currentTick + Math.Max(0, InputDelayTicks);
        var pkt = new NetTurnPacket(targetTurn, teamId, stateChecksum, chat, commands);
        if (stateChecksum != 0UL)
            _localChecksums[currentTick] = stateChecksum;

        RecordTurnPacketForBarrier(LocalPeerId, pkt);
        byte[] payload = EncodeReliableTurn(LocalPeerId, _nextSeq++, pkt);
        SendReliableToAllPeers(payload, _nextSeq - 1);
    }

    public bool CanAdvanceTick(long nextTick)
    {
        if (nextTick <= InputDelayTicks) return true;
        if (!_turnPacketsByTick.TryGetValue(nextTick, out var map))
            return _peerById.Count == 0;

        foreach (var kv in _peerById)
        {
            if (!kv.Value.Connected) continue;
            if (!map.ContainsKey(kv.Key))
                return false;
        }
        return true;
    }

    public List<ReplayCommand> DrainCommandsForTurn(long tick)
    {
        var result = new List<ReplayCommand>();
        if (_turnPacketsByTick.TryGetValue(tick, out var map))
        {
            var sortedPeers = new List<int>(map.Keys);
            sortedPeers.Sort();
            foreach (int pid in sortedPeers)
            {
                NetTurnPacket pkt = map[pid];
                if (pkt.Commands.Length > 0)
                    result.AddRange(pkt.Commands);
                if (!string.IsNullOrEmpty(pkt.ChatMessage))
                    LobbyChatReceived?.Invoke(GetPeerName(pid), pkt.ChatMessage, false, pkt.SenderTeamId);
            }
            if (tick > 120)
                _turnPacketsByTick.Remove(tick - 120);
        }
        return result;
    }

    public bool VerifyChecksum(long tick, ulong localChecksum)
    {
        _localChecksums[tick] = localChecksum;
        if (!_turnPacketsByTick.TryGetValue(tick + InputDelayTicks, out var _) &&
            !_turnPacketsByTick.TryGetValue(tick, out var _))
            return true;

        foreach (var kv in _turnPacketsByTick)
        {
            foreach (var pkv in kv.Value)
            {
                ulong remoteSum = pkv.Value.StateChecksum;
                if (remoteSum == 0UL) continue;
                // Peer sends its checksum from (TurnTick - InputDelayTicks) or exact TurnTick
                long refTick = kv.Key - InputDelayTicks;
                if (_localChecksums.TryGetValue(refTick, out ulong localRef) && localRef != 0UL && remoteSum != localRef)
                {
                    MarkDesync(refTick, $"Tick {refTick}: local=0x{localRef:X16} != peer#{pkv.Key}=0x{remoteSum:X16}");
                    return false;
                }
            }
        }
        return !DesyncDetected;
    }

    private void MarkDesync(long tick, string details)
    {
        if (DesyncDetected) return;
        DesyncDetected = true;
        DesyncDetails = details;
        DesyncOccurred?.Invoke((int)tick, details);
    }

    private string GetPeerName(int peerId)
        => peerId == LocalPeerId ? HostName : (_peerById.TryGetValue(peerId, out var p) ? p.PlayerName : $"Peer {peerId}");

    private void RecordTurnPacketForBarrier(int peerId, NetTurnPacket pkt)
    {
        if (!_turnPacketsByTick.TryGetValue(pkt.TurnTick, out var map))
        {
            map = new Dictionary<int, NetTurnPacket>();
            _turnPacketsByTick[pkt.TurnTick] = map;
        }
        map[peerId] = pkt;
    }

    public bool TryDequeuePacket(out NetTurnPacket? packet)
    {
        if (_inbox.Count > 0)
        {
            packet = _inbox.Dequeue();
            return true;
        }
        packet = null;
        return false;
    }

    public static List<LanServerInfo> DiscoverLanServers(int port = DefaultPort, int timeoutMs = 180)
    {
        var results = new List<LanServerInfo>();
        try
        {
            using var probe = new UdpClient(0) { EnableBroadcast = true };
            byte[] ping = Encoding.ASCII.GetBytes("ACLNPING");
            long sentTs = Environment.TickCount64;
            try { probe.Send(ping, ping.Length, new IPEndPoint(IPAddress.Broadcast, port)); } catch { }
            try { probe.Send(ping, ping.Length, new IPEndPoint(IPAddress.Loopback, port)); } catch { }

            long deadline = sentTs + Math.Clamp(timeoutMs, 40, 1000);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (Environment.TickCount64 < deadline)
            {
                while (probe.Available > 0)
                {
                    IPEndPoint? remote = null;
                    byte[] raw = probe.Receive(ref remote);
                    if (remote == null || !TryDecodeLanInfo(raw, remote.Address.ToString(), port, (int)Math.Max(1, Environment.TickCount64 - sentTs), out LanServerInfo? info) || info == null)
                        continue;
                    string key = $"{info.Ip}:{info.Port}";
                    if (seen.Add(key)) results.Add(info);
                }
                if (results.Count > 0 && Environment.TickCount64 - sentTs > 45) break;
                System.Threading.Thread.Sleep(15);
            }
        }
        catch { }
        return results;
    }

    public void Dispose() => _udp.Dispose();
}
