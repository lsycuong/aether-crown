using System;
using System.IO;
using System.Net;
using System.Text;

namespace AetherCrown.Net;

public sealed partial class AcLockstepNet
{
    private void PumpReliableResendsAndTimeouts(long now)
    {
        for (int i = _unacked.Count - 1; i >= 0; i--)
        {
            PendingReliableSend p = _unacked[i];
            if (!_peerById.TryGetValue(p.TargetPeerId, out var peer) || !peer.Connected)
            {
                _unacked.RemoveAt(i);
                continue;
            }
            if (now - p.LastSentMs >= ResendIntervalMs)
            {
                if (ReliableUdpMode || p.Attempts < 3)
                {
                    try { _udp.Send(p.Payload, p.Payload.Length, p.EndPoint); } catch { }
                    p.LastSentMs = now;
                    p.Attempts++;
                }
                if (p.Attempts > 40) _unacked.RemoveAt(i);
            }
        }

        if (InGame)
        {
            foreach (var kv in _peerById)
            {
                if (kv.Value.Connected && now - kv.Value.LastHeardMs > DisconnectTimeoutMs)
                    kv.Value.Connected = false;
            }
        }
    }

    private void SendReliableToAllPeers(byte[] payload, uint seq)
    {
        foreach (var kv in _peerById)
        {
            if (!kv.Value.Connected) continue;
            SendReliableToPeer(kv.Key, kv.Value.EndPoint, payload, seq);
        }
    }

    private void SendReliableToPeer(int peerId, IPEndPoint ep, byte[] payload, uint seq)
    {
        try { _udp.Send(payload, payload.Length, ep); } catch { }
        _unacked.Add(new PendingReliableSend
        {
            Seq = seq,
            TargetPeerId = peerId,
            EndPoint = ep,
            Payload = payload,
            LastSentMs = Environment.TickCount64,
            Attempts = 1
        });
    }

    private void SendAck(IPEndPoint ep, uint seq)
    {
        using var ms = new MemoryStream(16);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write("ACN2");
        bw.Write((byte)NetPacketKind.Ack);
        bw.Write(seq);
        bw.Write(LocalPeerId);
        bw.Flush();
        byte[] bytes = ms.ToArray();
        try { _udp.Send(bytes, bytes.Length, ep); } catch { }
    }
}
