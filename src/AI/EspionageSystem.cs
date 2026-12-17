using System;
using System.IO;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.AI;

public enum EspionageOpKind : byte
{
    ScoutLedger = 0,      // Cost 20 SpyNet, 150 Crowns -> reveals target composition/stockpiles 300s
    GranaryArson = 1,     // Cost 45 SpyNet, 400 Crowns -> burns 40% Rations at target settlement
    InciteUnrest = 2,     // Cost 40 SpyNet, 350 Crowns -> -18 Loyalty & -15 Mood
    SabotageSupply = 3,   // Cost 70 SpyNet, 900 Crowns -> reduces enemy Credits/Alloy & pauses production
    SowDiscord = 4,       // Cost 65 SpyNet, 800 Crowns -> -28 Trust between target & its top ally
    BribeGatekeeper = 5,  // Cost 60 SpyNet, 750 Crowns -> weakens enemy wall shields
    StealWarForgePattern = 6 // Cost 55 SpyNet, 450 Crowns -> +35% reverse-engineering progress (PHASE_19)
}

/// <summary>
/// Shadow Network Espionage System (PHASE_05 §4, CATALOG_AI §3).
/// Spymasters passively grow SpyNetwork (0..100) per target kingdom; 1-click strategic ops require zero map micro.
/// </summary>
public sealed class EspionageSystem
{
    public const int MaxTeams = EconomyAndBuildSystem.MaxTeams;
    public const int MaxSpymasterSlots = 3;

    public readonly float[] SpyNetwork = new float[MaxTeams * MaxTeams];
    public readonly sbyte[] SpymasterTargets = new sbyte[MaxTeams * MaxSpymasterSlots];
    public readonly float[] ScoutRevealSec = new float[MaxTeams * MaxTeams];
    public readonly float[] OpCooldownSec = new float[MaxTeams * MaxTeams];

    private float _accumTimer;

    public void Reset()
    {
        Array.Clear(SpyNetwork);
        Array.Fill(SpymasterTargets, (sbyte)-1);
        Array.Clear(ScoutRevealSec);
        Array.Clear(OpCooldownSec);
        _accumTimer = 0f;
    }

    public float GetSpyNetwork(int ownerTeam, int targetTeam)
    {
        if ((uint)ownerTeam >= MaxTeams || (uint)targetTeam >= MaxTeams || ownerTeam == targetTeam) return 0f;
        return SpyNetwork[ownerTeam * MaxTeams + targetTeam];
    }

    public bool IsScoutRevealed(int ownerTeam, int targetTeam)
    {
        if ((uint)ownerTeam >= MaxTeams || (uint)targetTeam >= MaxTeams || ownerTeam == targetTeam) return false;
        return ScoutRevealSec[ownerTeam * MaxTeams + targetTeam] > 0f;
    }

    public int GetActiveSpyCount(int ownerTeam)
    {
        if ((uint)ownerTeam >= MaxTeams) return 0;
        int n = 0;
        int b = ownerTeam * MaxSpymasterSlots;
        for (int i = 0; i < MaxSpymasterSlots; i++)
            if (SpymasterTargets[b + i] >= 0) n++;
        return n;
    }

    public bool HasSpyOn(int ownerTeam, int targetTeam)
    {
        if ((uint)ownerTeam >= MaxTeams || (uint)targetTeam >= MaxTeams) return false;
        int b = ownerTeam * MaxSpymasterSlots;
        for (int i = 0; i < MaxSpymasterSlots; i++)
            if (SpymasterTargets[b + i] == targetTeam) return true;
        return false;
    }

    public bool ToggleSpymaster(int ownerTeam, int targetTeam)
    {
        if ((uint)ownerTeam >= MaxTeams || (uint)targetTeam >= MaxTeams || ownerTeam == targetTeam) return false;
        int b = ownerTeam * MaxSpymasterSlots;
        for (int i = 0; i < MaxSpymasterSlots; i++)
        {
            if (SpymasterTargets[b + i] == targetTeam)
            {
                SpymasterTargets[b + i] = -1;
                return false;
            }
        }
        for (int i = 0; i < MaxSpymasterSlots; i++)
        {
            if (SpymasterTargets[b + i] < 0)
            {
                SpymasterTargets[b + i] = (sbyte)targetTeam;
                return true;
            }
        }
        SpymasterTargets[b] = (sbyte)targetTeam;
        return true;
    }

    public void Step(SimWorld world, DiplomacySystem diplo, AetherKingdomBrain.TeamState[] states, float dt)
    {
        for (int i = 0; i < ScoutRevealSec.Length; i++)
        {
            if (ScoutRevealSec[i] > 0f) ScoutRevealSec[i] = MathF.Max(0f, ScoutRevealSec[i] - dt);
            if (OpCooldownSec[i] > 0f) OpCooldownSec[i] = MathF.Max(0f, OpCooldownSec[i] - dt);
        }

        _accumTimer += dt;
        if (_accumTimer < 1.0f) return;
        float stepSec = _accumTimer;
        _accumTimer = 0f;

        for (int owner = 0; owner < MaxTeams; owner++)
        {
            int b = owner * MaxSpymasterSlots;
            for (int slot = 0; slot < MaxSpymasterSlots; slot++)
            {
                int target = SpymasterTargets[b + slot];
                if ((uint)target >= MaxTeams || target == owner) continue;

                float perMin = 4.0f;
                var rel = diplo.GetPair(owner, target);
                if ((rel.Treaties & DiplomaticTreatyMask.TradePact) != 0) perMin += 2.5f;
                if (states[owner].Race == KingdomRace.SylvanElf) perMin *= 1.25f;

                int idx = owner * MaxTeams + target;
                SpyNetwork[idx] = MathF.Min(100f, SpyNetwork[idx] + (perMin / 60f) * stepSec);
            }
        }
    }

    public static (float SpyCost, double CrownsCost, float BaseDetectChance) GetOpSpec(EspionageOpKind op) => op switch
    {
        EspionageOpKind.ScoutLedger => (20f, 150.0, 0.12f),
        EspionageOpKind.GranaryArson => (45f, 400.0, 0.30f),
        EspionageOpKind.InciteUnrest => (40f, 350.0, 0.28f),
        EspionageOpKind.SabotageSupply => (70f, 900.0, 0.45f),
        EspionageOpKind.SowDiscord => (65f, 800.0, 0.32f),
        EspionageOpKind.BribeGatekeeper => (60f, 750.0, 0.38f),
        EspionageOpKind.StealWarForgePattern => (55f, 450.0, 0.35f),
        _ => (20f, 150.0, 0.15f)
    };

    public bool TryExecuteOperation(
        SimWorld world,
        DiplomacySystem diplo,
        AetherKingdomBrain.TeamState[] states,
        int ownerTeam,
        int targetTeam,
        EspionageOpKind op,
        out bool detected)
    {
        detected = false;
        if ((uint)ownerTeam >= MaxTeams || (uint)targetTeam >= MaxTeams || ownerTeam == targetTeam) return false;

        int idx = ownerTeam * MaxTeams + targetTeam;
        if (OpCooldownSec[idx] > 0f) return false;

        (float spyCost, double crownsCost, float baseDetect) = GetOpSpec(op);
        if (SpyNetwork[idx] < spyCost) return false;
        TeamState team = world.Economy.GetTeam(ownerTeam);
        if (team.Credits < crownsCost) return false;

        SpyNetwork[idx] -= spyCost;
        team.Credits -= crownsCost;
        OpCooldownSec[idx] = 45f;

        ApplyOperationEffect(world, diplo, states, ownerTeam, targetTeam, op);

        float roll = states[ownerTeam].NextFloat(0f, 1f);
        if (roll < baseDetect)
        {
            detected = true;
            SpyNetwork[idx] *= 0.5f;
            diplo.ModifyRelation(ownerTeam, targetTeam, -30, 0, 25, DiplomaticReasonKind.SpyCaught, states);
            diplo.PushDispatch(PendingDiploDispatchKind.SpyCaught, targetTeam, ownerTeam, (byte)op);
        }
        return true;
    }

    private void ApplyOperationEffect(
        SimWorld world, DiplomacySystem diplo, AetherKingdomBrain.TeamState[] states,
        int ownerTeam, int targetTeam, EspionageOpKind op)
    {
        int idx = ownerTeam * MaxTeams + targetTeam;
        var ss = world.Colony.Settlements;

        switch (op)
        {
            case EspionageOpKind.ScoutLedger:
                ScoutRevealSec[idx] = 300f;
                break;

            case EspionageOpKind.GranaryArson:
                for (int sid = 0; sid < ss.SettlementCount; sid++)
                {
                    if (ss.Active[sid] && ss.OwnerTeam[sid] == targetTeam)
                    {
                        ss.StockRations[sid] *= 0.55f;
                        break;
                    }
                }
                break;

            case EspionageOpKind.InciteUnrest:
                for (int sid = 0; sid < ss.SettlementCount; sid++)
                {
                    if (ss.Active[sid] && ss.OwnerTeam[sid] == targetTeam)
                    {
                        ss.Loyalty[sid] = MathF.Max(0f, ss.Loyalty[sid] - 18f);
                        ss.Cohorts[sid].AvgMood = (byte)Math.Max(0, ss.Cohorts[sid].AvgMood - 15);
                        break;
                    }
                }
                break;

            case EspionageOpKind.SabotageSupply:
                for (int sid = 0; sid < ss.SettlementCount; sid++)
                {
                    if (ss.Active[sid] && ss.OwnerTeam[sid] == targetTeam)
                        ss.StockAlloy[sid] *= 0.65f;
                }
                TeamState targetSt = world.Economy.GetTeam(targetTeam);
                targetSt.Credits = Math.Max(0.0, targetSt.Credits * 0.85);
                break;

            case EspionageOpKind.SowDiscord:
                int bestAlly = -1;
                sbyte bestTrust = sbyte.MinValue;
                for (int t = 0; t < MaxTeams; t++)
                {
                    if (t == targetTeam || t == ownerTeam) continue;
                    var pair = diplo.GetPair(targetTeam, t);
                    if (pair.Discovered && pair.Trust > bestTrust)
                    {
                        bestTrust = pair.Trust;
                        bestAlly = t;
                    }
                }
                if (bestAlly >= 0)
                    diplo.ModifyRelation(targetTeam, bestAlly, -28, 15, 15, DiplomaticReasonKind.TreatyBroken, states);
                break;

            case EspionageOpKind.BribeGatekeeper:
                UnitStore st = world.Store;
                for (int i = 0; i < st.ActiveCount; i++)
                {
                    int s = st.ActiveIndices[i];
                    if (st.TeamId[s] == targetTeam && (st.Flags[s] & UnitFlags.Building) != 0 && st.Shield[s] > 0f)
                        st.Shield[s] = 0f;
                }
                break;

            case EspionageOpKind.StealWarForgePattern:
                for (int p = SimCore.WarForge.WarForgeCatalogs.MaxChassis; p < SimCore.WarForge.WarForgeCatalogs.TotalPartsCount; p++)
                {
                    if (world.WarForge.StealPatternProgress(ownerTeam, p, 35))
                        break;
                }
                break;
        }
    }

    public void ExportState(BinaryWriter bw)
    {
        bw.Write(SpyNetwork.Length);
        for (int i = 0; i < SpyNetwork.Length; i++) bw.Write(SpyNetwork[i]);
        bw.Write(SpymasterTargets.Length);
        for (int i = 0; i < SpymasterTargets.Length; i++) bw.Write(SpymasterTargets[i]);
    }

    public void ImportState(BinaryReader br)
    {
        int snLen = br.ReadInt32();
        for (int i = 0; i < snLen; i++)
        {
            float v = br.ReadSingle();
            if (i < SpyNetwork.Length) SpyNetwork[i] = v;
        }
        int smLen = br.ReadInt32();
        for (int i = 0; i < smLen; i++)
        {
            sbyte v = br.ReadSByte();
            if (i < SpymasterTargets.Length) SpymasterTargets[i] = v;
        }
    }
}
