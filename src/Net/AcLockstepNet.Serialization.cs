using System;
using System.IO;
using System.Text;
using AetherCrown.SimCore;
using AetherCrown.UI;

namespace AetherCrown.Net;

public sealed partial class AcLockstepNet
{
    private byte[] EncodeLobbyPacket(NetPacketKind kind, uint seq)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write("ACN2");
        bw.Write((byte)kind);
        bw.Write(seq);
        bw.Write(LocalPeerId);
        WriteLobbyPayload(bw);
        bw.Flush();
        return ms.ToArray();
    }

    private void WriteLobbyPayload(BinaryWriter bw)
    {
        bw.Write(MatchSeed);
        bw.Write(InputDelayTicks);
        bw.Write(MapVfsPath ?? "");
        bw.Write(MapHash ?? "");
        bw.Write(ModHash ?? "");
        bw.Write(LobbyConfig.StartingCredits);
        bw.Write(LobbyConfig.StartingUnits);
        bw.Write(LobbyConfig.AiDifficulty);
        bw.Write(LobbyConfig.IncomeMultiplier);
        bw.Write(LobbyConfig.FogEnabled);
        bw.Write((byte)LobbyConfig.FogMode);
        bw.Write(LobbyConfig.AllowNukes);
        bw.Write(LobbyConfig.SharedControl);
        bw.Write(LobbyConfig.EnableVoidLeviathans);
        bw.Write(LobbyConfig.TeamUnitCap);
        for (int i = 0; i < 20; i++)
        {
            MatchSlotConfig s = LobbyConfig.Slots[i];
            bw.Write(s.IsOccupied);
            bw.Write(s.IsAi);
            bw.Write(s.IsSpectator);
            bw.Write(s.PlayerName ?? "");
            bw.Write(s.SpawnPointIndex);
            bw.Write(s.Alliance);
            bw.Write(s.ColorTeamId);
            bw.Write(s.AiDifficulty);
            bw.Write(s.StartingUnitsOverride);
            bw.Write(SlotReady[i]);
        }
    }

    private void ReadLobbyPayload(BinaryReader br)
    {
        MatchSeed = br.ReadInt32();
        InputDelayTicks = br.ReadInt32();
        LobbyConfig.MapVfsPath = br.ReadString();
        MapVfsPath = LobbyConfig.MapVfsPath;
        MapHash = br.ReadString();
        ModHash = br.ReadString();
        LobbyConfig.StartingCredits = br.ReadDouble();
        LobbyConfig.StartingUnits = br.ReadInt32();
        LobbyConfig.AiDifficulty = br.ReadInt32();
        LobbyConfig.IncomeMultiplier = br.ReadDouble();
        LobbyConfig.FogEnabled = br.ReadBoolean();
        LobbyConfig.FogMode = (FogMode)br.ReadByte();
        LobbyConfig.AllowNukes = br.ReadBoolean();
        LobbyConfig.SharedControl = br.ReadBoolean();
        LobbyConfig.EnableVoidLeviathans = br.ReadBoolean();
        LobbyConfig.TeamUnitCap = br.ReadInt32();
        LobbyConfig.IsMultiplayer = true;
        for (int i = 0; i < 20; i++)
        {
            LobbyConfig.Slots[i] = new MatchSlotConfig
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
            SlotReady[i] = br.ReadBoolean();
        }
    }

    private byte[] EncodeLanInfo()
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write("ACLNINFO2");
        bw.Write(LocalPort);
        bw.Write(HostName ?? "Host");
        bw.Write(MapName ?? "Skirmish");
        bw.Write(PlayerCount);
        bw.Write(MaxPlayers);
        bw.Write(ProtocolVersion);
        bw.Write(IsOpen);
        bw.Write(MapVfsPath ?? "");
        bw.Write(ModHash ?? "");
        bw.Write(!string.IsNullOrEmpty(Password));
        bw.Write(InGame);
        bw.Flush();
        return ms.ToArray();
    }

    private static bool TryDecodeLanInfo(byte[] raw, string ip, int fallbackPort, int pingMs, out LanServerInfo? info)
    {
        info = null;
        try
        {
            using var ms = new MemoryStream(raw);
            using var br = new BinaryReader(ms, Encoding.UTF8);
            string hdr = br.ReadString();
            bool v2 = hdr == "ACLNINFO2";
            if (!v2 && hdr != "ACLNINFO") return false;
            int port = br.ReadInt32();
            string host = br.ReadString();
            string map = br.ReadString();
            int cur = br.ReadInt32();
            int max = br.ReadInt32();
            string ver = br.ReadString();
            bool open = br.ReadBoolean();
            string mapVfs = v2 ? br.ReadString() : "";
            string modHash = v2 ? br.ReadString() : "";
            bool reqPw = v2 && br.ReadBoolean();
            bool inGame = v2 && br.ReadBoolean();
            info = new LanServerInfo(ip, port > 0 ? port : fallbackPort, host, map, cur, max, ver, open, pingMs, mapVfs, modHash, reqPw, inGame);
            return true;
        }
        catch { return false; }
    }

    private static byte[] EncodeReliableTurn(int senderPeerId, uint seq, NetTurnPacket p)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write("ACN2");
        bw.Write((byte)NetPacketKind.Turn);
        bw.Write(seq);
        bw.Write(senderPeerId);
        bw.Write(p.TurnTick);
        bw.Write(p.SenderTeamId);
        bw.Write(p.StateChecksum);
        bw.Write(p.ChatMessage ?? "");
        bw.Write(p.Commands.Length);
        foreach (ReplayCommand c in p.Commands)
            AcReplayLog.WriteCommand(bw, in c);
        bw.Flush();
        return ms.ToArray();
    }

    private static NetTurnPacket ReadTurnBody(BinaryReader br)
    {
        long tick = br.ReadInt64();
        int sender = br.ReadInt32();
        ulong checksum = br.ReadUInt64();
        string chat = br.ReadString();
        int cmdCount = br.ReadInt32();
        var cmds = new ReplayCommand[cmdCount];
        for (int i = 0; i < cmdCount; i++)
            cmds[i] = AcReplayLog.ReadCommand(br, v2: true);
        return new NetTurnPacket(tick, sender, checksum, chat, cmds);
    }

    private static byte[] Encode(NetTurnPacket p) => EncodeTurn(p);

    private static byte[] EncodeTurn(NetTurnPacket p)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write("ACNT");
        bw.Write(p.TurnTick);
        bw.Write(p.SenderTeamId);
        bw.Write(p.StateChecksum);
        bw.Write(p.ChatMessage ?? "");
        bw.Write(p.Commands.Length);
        foreach (ReplayCommand c in p.Commands)
            AcReplayLog.WriteCommand(bw, in c);
        bw.Flush();
        return ms.ToArray();
    }

    private static bool TryDecode(byte[] bytes, out NetTurnPacket? packet)
    {
        packet = null;
        try
        {
            using var ms = new MemoryStream(bytes);
            using var br = new BinaryReader(ms, Encoding.UTF8);
            if (br.ReadString() != "ACNT") return false;
            packet = ReadTurnBody(br);
            return true;
        }
        catch { return false; }
    }
}
