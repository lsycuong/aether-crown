using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using AetherCrown.SimCore;
using AetherCrown.UI;

namespace AetherCrown.Net;

public sealed partial class AcLockstepNet
{
    public void SendJoinRequest(string ip, int port, string playerName, string password = "")
    {
        var hostEp = new IPEndPoint(IPAddress.Parse(ip), port);
        if (_peers.Count == 0) _peers.Add(hostEp);
        _endpointToPeerId[hostEp.ToString()] = 1;
        _peerById[1] = new NetPeerState
        {
            PeerId = 1,
            EndPoint = hostEp,
            PlayerName = "Host",
            AssignedSlot = 0,
            Connected = true,
            LastHeardMs = Environment.TickCount64
        };

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write("ACN2");
        bw.Write((byte)NetPacketKind.JoinRequest);
        bw.Write(_nextSeq++);
        bw.Write(0);
        bw.Write(playerName ?? "Commander");
        bw.Write(ProtocolVersion);
        bw.Write(ModHash ?? "");
        bw.Write(MapHash ?? "");
        bw.Write(password ?? "");
        bw.Flush();
        byte[] bytes = ms.ToArray();
        _udp.Send(bytes, bytes.Length, hostEp);
    }

    public void SendReadyToggle(bool ready)
    {
        if (IsHost)
        {
            SlotReady[0] = ready;
            BroadcastLobbyState();
            return;
        }
        if (!_peerById.TryGetValue(1, out var host)) return;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write("ACN2");
        bw.Write((byte)NetPacketKind.ClientReady);
        uint seq = _nextSeq++;
        bw.Write(seq);
        bw.Write(LocalPeerId);
        bw.Write(ready);
        bw.Flush();
        SendReliableToPeer(1, host.EndPoint, ms.ToArray(), seq);
    }

    public void SendLobbyChat(string senderName, string msg, bool alliesOnly = false, int senderTeamId = 0)
    {
        LobbyChatReceived?.Invoke(senderName, msg, alliesOnly, senderTeamId);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write("ACN2");
        bw.Write((byte)NetPacketKind.LobbyChat);
        uint seq = _nextSeq++;
        bw.Write(seq);
        bw.Write(LocalPeerId);
        bw.Write(senderName ?? "Player");
        bw.Write(msg ?? "");
        bw.Write(alliesOnly);
        bw.Write(senderTeamId);
        bw.Flush();
        SendReliableToAllPeers(ms.ToArray(), seq);
    }

    public void KickAndBanPeer(int peerId, string reason = "Kicked by host")
    {
        if (!IsHost || !_peerById.TryGetValue(peerId, out var peer)) return;
        string ip = peer.EndPoint.Address.ToString();
        _bannedIpUntilMs[ip] = Environment.TickCount64 + BanTimeSecondsAfterKick * 1000L;

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write("ACN2");
        bw.Write((byte)NetPacketKind.Kick);
        bw.Write(_nextSeq++);
        bw.Write(LocalPeerId);
        bw.Write(reason);
        bw.Flush();
        byte[] bytes = ms.ToArray();
        try { _udp.Send(bytes, bytes.Length, peer.EndPoint); } catch { }

        if ((uint)peer.AssignedSlot < 20)
        {
            LobbyConfig.Slots[peer.AssignedSlot].IsOccupied = false;
            LobbyConfig.Slots[peer.AssignedSlot].IsAi = true;
            SlotReady[peer.AssignedSlot] = false;
        }
        peer.Connected = false;
        _peerById.Remove(peerId);
        _endpointToPeerId.Remove(peer.EndPoint.ToString());
        BroadcastLobbyState();
    }

    public bool IsIpBanned(string ip)
    {
        if (!_bannedIpUntilMs.TryGetValue(ip, out long until)) return false;
        if (Environment.TickCount64 >= until) { _bannedIpUntilMs.Remove(ip); return false; }
        return true;
    }

    public void BroadcastLobbyState()
    {
        if (!IsHost) return;
        byte[] bytes = EncodeLobbyPacket(NetPacketKind.LobbyState, _nextSeq++);
        SendReliableToAllPeers(bytes, _nextSeq - 1);
        LobbyStateUpdated?.Invoke();
    }

    public void BroadcastStartMatch()
    {
        if (!IsHost) return;
        InGame = true;
        IsOpen = false;
        byte[] bytes = EncodeLobbyPacket(NetPacketKind.StartMatch, _nextSeq++);
        SendReliableToAllPeers(bytes, _nextSeq - 1);
    }

    private int _rxTransferId = -1;
    private byte[][]? _rxSnapshotChunks;
    private int _rxSnapshotReceived;
    private byte[]? _completedReconnectSnapshot;

    public void SendHotReconnectSnapshot(int peerId, byte[] compressedSaveBytes)
    {
        if (!IsHost || !_peerById.TryGetValue(peerId, out var peer) || !peer.Connected) return;
        const int chunkMax = 960;
        int totalChunks = Math.Max(1, (compressedSaveBytes.Length + chunkMax - 1) / chunkMax);
        int transferId = (int)(_nextSeq & 0x7FFFFFFFu);

        for (int c = 0; c < totalChunks; c++)
        {
            int offset = c * chunkMax;
            int len = Math.Min(chunkMax, compressedSaveBytes.Length - offset);
            using var ms = new MemoryStream(len + 32);
            using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            bw.Write("ACN2");
            bw.Write((byte)NetPacketKind.SnapshotChunk);
            uint seq = _nextSeq++;
            bw.Write(seq);
            bw.Write(LocalPeerId);
            bw.Write(transferId);
            bw.Write(c);
            bw.Write(totalChunks);
            bw.Write(len);
            if (len > 0) bw.Write(compressedSaveBytes, offset, len);
            bw.Flush();
            SendReliableToPeer(peerId, peer.EndPoint, ms.ToArray(), seq);
        }
    }

    private void ReceiveSnapshotChunk(int transferId, int chunkIdx, int totalChunks, byte[] data)
    {
        if (totalChunks <= 0 || (uint)chunkIdx >= (uint)totalChunks) return;
        if (_rxTransferId != transferId || _rxSnapshotChunks == null || _rxSnapshotChunks.Length != totalChunks)
        {
            _rxTransferId = transferId;
            _rxSnapshotChunks = new byte[totalChunks][];
            _rxSnapshotReceived = 0;
        }
        if (_rxSnapshotChunks[chunkIdx] == null)
        {
            _rxSnapshotChunks[chunkIdx] = data;
            _rxSnapshotReceived++;
        }
        if (_rxSnapshotReceived == totalChunks)
        {
            using var ms = new MemoryStream();
            for (int i = 0; i < totalChunks; i++)
                if (_rxSnapshotChunks[i] != null) ms.Write(_rxSnapshotChunks[i], 0, _rxSnapshotChunks[i].Length);
            _completedReconnectSnapshot = ms.ToArray();
            _rxSnapshotChunks = null;
        }
    }

    public bool TryConsumeReconnectedSnapshot(out byte[] snapshotBytes)
    {
        if (_completedReconnectSnapshot == null)
        {
            snapshotBytes = Array.Empty<byte>();
            return false;
        }
        snapshotBytes = _completedReconnectSnapshot;
        _completedReconnectSnapshot = null;
        return true;
    }

    public void ConsumePendingMatchStart() => PendingMatchStart = false;

    public int PollIncoming()
    {
        int received = 0;
        long now = Environment.TickCount64;

        while (_udp.Available > 0)
        {
            IPEndPoint? remote = null;
            byte[] raw;
            try { raw = _udp.Receive(ref remote); } catch { break; }
            if (remote == null) continue;

            if (IsHost && raw.Length >= 8 && Encoding.ASCII.GetString(raw, 0, 8) == "ACLNPING")
            {
                byte[] reply = EncodeLanInfo();
                try { _udp.Send(reply, reply.Length, remote); } catch { }
                continue;
            }

            if (TryDecodeV2Packet(raw, remote, now, out bool counted))
            {
                if (counted) received++;
                continue;
            }

            if (TryDecode(raw, out NetTurnPacket? pkt) && pkt != null)
            {
                _inbox.Enqueue(pkt);
                int pid = _endpointToPeerId.TryGetValue(remote.ToString(), out int existing) ? existing : 1;
                if (_peerById.TryGetValue(pid, out var peer)) peer.LastHeardMs = now;
                RecordTurnPacketForBarrier(pid, pkt);
                received++;
            }
        }

        PumpReliableResendsAndTimeouts(now);
        return received;
    }

    private bool TryDecodeV2Packet(byte[] raw, IPEndPoint remote, long now, out bool countedTurn)
    {
        countedTurn = false;
        try
        {
            using var ms = new MemoryStream(raw);
            using var br = new BinaryReader(ms, Encoding.UTF8);
            if (br.ReadString() != "ACN2") return false;

            var kind = (NetPacketKind)br.ReadByte();
            uint seq = br.ReadUInt32();
            int senderPeerId = br.ReadInt32();

            if (kind == NetPacketKind.Ack)
            {
                for (int i = _unacked.Count - 1; i >= 0; i--)
                    if (_unacked[i].Seq == seq && _unacked[i].TargetPeerId == senderPeerId)
                        _unacked.RemoveAt(i);
                if (_peerById.TryGetValue(senderPeerId, out var ackPeer))
                    ackPeer.LastHeardMs = now;
                return true;
            }

            if (kind != NetPacketKind.JoinRequest)
                SendAck(remote, seq);

            if (senderPeerId > 0 && _peerById.TryGetValue(senderPeerId, out var knownPeer))
                knownPeer.LastHeardMs = now;

            ulong dedupKey = ((ulong)(uint)senderPeerId << 32) | seq;
            if (kind != NetPacketKind.JoinRequest && !_seenSeqKeys.Add(dedupKey))
                return true;

            switch (kind)
            {
                case NetPacketKind.JoinRequest when IsHost:
                    HandleJoinRequest(br, remote, now);
                    break;
                case NetPacketKind.JoinAccept when !IsHost:
                    LocalPeerId = br.ReadInt32();
                    LocalSlotIndex = br.ReadInt32();
                    IsConnectedToHost = true;
                    ReadLobbyPayload(br);
                    LobbyStateUpdated?.Invoke();
                    break;
                case NetPacketKind.JoinReject when !IsHost:
                    LastRejectReason = br.ReadString();
                    IsConnectedToHost = false;
                    RejectedOrKicked?.Invoke(LastRejectReason);
                    break;
                case NetPacketKind.Kick when !IsHost:
                    LastRejectReason = br.ReadString();
                    IsConnectedToHost = false;
                    RejectedOrKicked?.Invoke(LastRejectReason);
                    break;
                case NetPacketKind.LobbyState when !IsHost:
                    ReadLobbyPayload(br);
                    LobbyStateUpdated?.Invoke();
                    break;
                case NetPacketKind.StartMatch when !IsHost:
                    ReadLobbyPayload(br);
                    InGame = true;
                    PendingMatchStart = true;
                    LobbyStateUpdated?.Invoke();
                    break;
                case NetPacketKind.ClientReady when IsHost:
                {
                    bool ready = br.ReadBoolean();
                    if (_peerById.TryGetValue(senderPeerId, out var p))
                    {
                        p.IsReady = ready;
                        if ((uint)p.AssignedSlot < 20) SlotReady[p.AssignedSlot] = ready;
                        BroadcastLobbyState();
                    }
                    break;
                }
                case NetPacketKind.LobbyChat:
                {
                    string sender = br.ReadString();
                    string msg = br.ReadString();
                    bool allies = br.ReadBoolean();
                    int teamId = br.ReadInt32();
                    LobbyChatReceived?.Invoke(sender, msg, allies, teamId);
                    if (IsHost)
                    {
                        // Relay chat to all other peers
                        foreach (var kv in _peerById)
                            if (kv.Key != senderPeerId && kv.Value.Connected)
                                SendReliableToPeer(kv.Key, kv.Value.EndPoint, raw, _nextSeq++);
                    }
                    break;
                }
                case NetPacketKind.Turn:
                {
                    NetTurnPacket pkt = ReadTurnBody(br);
                    _inbox.Enqueue(pkt);
                    RecordTurnPacketForBarrier(senderPeerId, pkt);
                    countedTurn = true;
                    break;
                }
                case NetPacketKind.SnapshotChunk when !IsHost:
                {
                    int transferId = br.ReadInt32();
                    int chunkIdx = br.ReadInt32();
                    int totalChunks = br.ReadInt32();
                    int len = br.ReadInt32();
                    byte[] data = br.ReadBytes(len);
                    ReceiveSnapshotChunk(transferId, chunkIdx, totalChunks, data);
                    break;
                }
            }
            return true;
        }
        catch { return false; }
    }

    private void HandleJoinRequest(BinaryReader br, IPEndPoint remote, long now)
    {
        string pName = br.ReadString();
        string ver = br.ReadString();
        string modH = br.ReadString();
        string mapH = br.ReadString();
        string pwd = br.ReadString();

        string ip = remote.Address.ToString();
        string? reject = null;
        if (IsIpBanned(ip)) reject = "Banned for 60s after kick";
        else if (!string.Equals(ver, ProtocolVersion, StringComparison.Ordinal)) reject = $"Version mismatch ({ver} != {ProtocolVersion})";
        else if (!string.Equals(modH, ModHash, StringComparison.OrdinalIgnoreCase)) reject = "Mod hash mismatch";
        else if (!string.IsNullOrEmpty(Password) && !string.Equals(pwd, Password, StringComparison.Ordinal)) reject = "Invalid password";
        else if (!IsOpen || InGame) reject = "Match already started or closed";

        int freeSlot = -1;
        if (reject == null)
        {
            for (int i = 1; i < 20; i++)
            {
                if (!LobbyConfig.Slots[i].IsOccupied || LobbyConfig.Slots[i].IsAi)
                {
                    freeSlot = i;
                    break;
                }
            }
            if (freeSlot < 0) reject = "Server full";
        }

        if (reject != null)
        {
            using var rejMs = new MemoryStream();
            using var rejBw = new BinaryWriter(rejMs, Encoding.UTF8, leaveOpen: true);
            rejBw.Write("ACN2");
            rejBw.Write((byte)NetPacketKind.JoinReject);
            rejBw.Write(_nextSeq++);
            rejBw.Write(LocalPeerId);
            rejBw.Write(reject);
            rejBw.Flush();
            byte[] rBytes = rejMs.ToArray();
            try { _udp.Send(rBytes, rBytes.Length, remote); } catch { }
            return;
        }

        int pid = _nextPeerId++;
        var peer = new NetPeerState
        {
            PeerId = pid,
            EndPoint = remote,
            PlayerName = string.IsNullOrWhiteSpace(pName) ? $"Player {freeSlot + 1}" : pName,
            AssignedSlot = freeSlot,
            Connected = true,
            LastHeardMs = now,
            MapHash = mapH
        };
        _peerById[pid] = peer;
        _endpointToPeerId[remote.ToString()] = pid;
        _peers.Add(remote);

        LobbyConfig.Slots[freeSlot].IsOccupied = true;
        LobbyConfig.Slots[freeSlot].IsAi = false;
        LobbyConfig.Slots[freeSlot].IsSpectator = false;
        LobbyConfig.Slots[freeSlot].PlayerName = peer.PlayerName;
        SlotReady[freeSlot] = false;
        PlayerCount = Math.Min(MaxPlayers, PlayerCount + 1);

        using var accMs = new MemoryStream();
        using var accBw = new BinaryWriter(accMs, Encoding.UTF8, leaveOpen: true);
        accBw.Write("ACN2");
        accBw.Write((byte)NetPacketKind.JoinAccept);
        uint seq = _nextSeq++;
        accBw.Write(seq);
        accBw.Write(LocalPeerId);
        accBw.Write(pid);
        accBw.Write(freeSlot);
        WriteLobbyPayload(accBw);
        accBw.Flush();
        SendReliableToPeer(pid, remote, accMs.ToArray(), seq);
        BroadcastLobbyState();
    }
}
