using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using AetherCrown.IO;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Campaign;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Mercenaries;
using AetherCrown.SimCore.Progression;
using AetherCrown.Units;

namespace AetherCrown.Net;

public sealed record WeeklySeedConfig(
    int WeekId,
    int MatchSeed,
    GauntletMutatorId MutatorA,
    GauntletMutatorId MutatorB,
    SeasonPressurePreset SeasonPressure,
    byte GauntletHeat,
    string Title);

public sealed record WeeklySeedSubmission(
    int WeekId,
    string PlayerName,
    int MatchSeed,
    uint Score,
    ulong FinalChecksum,
    int ElapsedSeconds,
    string ModHash,
    bool IsCreativeSandbox,
    bool IsGauntlet,
    uint ContentCrc32);

public interface ISocialBridge
{
    bool IsOnline { get; }
    string LocalPlayerName { get; }
    bool ExportMercenaryCompany(in MercenaryCompanySnapshot snapshot);
    IReadOnlyList<MercenaryCompanySnapshot> FetchFriendMercenaries();
    bool SubmitWeeklySeedScore(in WeeklySeedSubmission submission);
    IReadOnlyList<WeeklySeedSubmission> FetchWeeklyLeaderboard(int weekId);
}

/// <summary>
/// Offline-first / Steam-ready Async Online &amp; Weekly Seed Bridge (PHASE_11 §5.1, Watchlist #1/#8):
/// - Exports/fetches 128-byte MercenaryCompanySnapshot with CRC32 &amp; Hyperbolic Soft-Cap
/// - Generates deterministic Weekly Seed Challenges &amp; validates submissions against ModHash/Sandbox
/// </summary>
public sealed class LocalAsyncSocialBridge : ISocialBridge
{
    public static LocalAsyncSocialBridge Instance { get; } = new();

    private readonly List<MercenaryCompanySnapshot> _localPool = new();
    private readonly List<WeeklySeedSubmission> _weeklyBoard = new();
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public bool IsOnline => RwSteamPlatform.Instance.IsSteamConnected;
    public string LocalPlayerName => RwSteamPlatform.Instance.GetPlayerNameFallback("Commander");

    public static string AsyncPoolDir => Path.Combine(AcUserPaths.RootDir, "async_pool");
    public static string MercPoolPath => Path.Combine(AsyncPoolDir, "mercenaries_128b.bin");
    public static string WeeklyBoardPath => Path.Combine(AsyncPoolDir, "weekly_seed_board.json");

    public static int GetCurrentIsoWeekId(DateTime utcNow)
    {
        Calendar cal = CultureInfo.InvariantCulture.Calendar;
        int week = cal.GetWeekOfYear(utcNow, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
        return utcNow.Year * 100 + week;
    }

    public static WeeklySeedConfig GetWeeklySeedConfig(int weekId)
    {
        uint h = AcademyAndExpeditionSystem.Hash((uint)weekId, 0xAC1101u, 0x5EEDu);
        var mutA = (GauntletMutatorId)(1 + (h % 16u));
        var mutB = (GauntletMutatorId)(17 + ((h >> 8) % 16u));
        var season = (SeasonPressurePreset)(h % 3u);
        byte heat = (byte)(3 + (h % 6u));
        return new WeeklySeedConfig(
            weekId,
            (int)(h & 0x7FFFFFFFu),
            mutA,
            mutB,
            season,
            heat,
            $"Week {weekId}: {GauntletCatalogs.GetMutator(mutA).Name} + {GauntletCatalogs.GetMutator(mutB).Name}");
    }

    public bool ExportMercenaryCompany(in MercenaryCompanySnapshot snapshot)
    {
        var copy = snapshot;
        uint crc = copy.ContentCrc32;
        if (crc == 0 || crc != copy.ComputeCrc32()) return false;
        if ((copy.SchemaAndRuleFlags & 0x6u) != 0) return false; // reject modded or sandbox

        LoadMercPoolFromDisk();
        for (int i = 0; i < _localPool.Count; i++)
        {
            if (_localPool[i].CompanyUid == copy.CompanyUid)
            {
                _localPool[i] = copy;
                SaveMercPoolToDisk();
                return true;
            }
        }
        if (_localPool.Count >= 32) _localPool.RemoveAt(0);
        _localPool.Add(copy);
        SaveMercPoolToDisk();
        return true;
    }

    public IReadOnlyList<MercenaryCompanySnapshot> FetchFriendMercenaries()
    {
        LoadMercPoolFromDisk();
        return _localPool;
    }

    public bool SubmitWeeklySeedScore(in WeeklySeedSubmission submission)
    {
        if (submission.IsCreativeSandbox || !string.Equals(submission.ModHash, "vanilla", StringComparison.OrdinalIgnoreCase))
            return false;
        if (submission.FinalChecksum == 0 || submission.Score == 0)
            return false;

        LoadWeeklyBoardFromDisk();
        _weeklyBoard.Add(submission);
        _weeklyBoard.Sort((a, b) => b.Score.CompareTo(a.Score));
        if (_weeklyBoard.Count > 100)
            _weeklyBoard.RemoveRange(100, _weeklyBoard.Count - 100);
        SaveWeeklyBoardToDisk();
        return true;
    }

    public IReadOnlyList<WeeklySeedSubmission> FetchWeeklyLeaderboard(int weekId)
    {
        LoadWeeklyBoardFromDisk();
        var filtered = new List<WeeklySeedSubmission>();
        for (int i = 0; i < _weeklyBoard.Count; i++)
        {
            if (_weeklyBoard[i].WeekId == weekId)
                filtered.Add(_weeklyBoard[i]);
        }
        return filtered;
    }

    public static unsafe bool TryExportWorldCompanySnapshot(
        SimWorld world,
        int teamId,
        int commanderId,
        ReadOnlySpan<int> squadUnitSlots,
        ulong steamOrPlayerId,
        uint localCounter,
        out MercenaryCompanySnapshot snap)
    {
        snap = default;
        if (world.Director.IsCreativeSandbox || world.Director.HasModdedCombatStats)
            return false;
        if (world.Empire.GetTeamEra(teamId) < 3 && world.TickNumber > 0)
            return false;

        CommanderStore cs = world.Commanders.Store;
        if ((uint)commanderId >= (uint)cs.CommanderCount || cs.Commanders[commanderId].Active == 0)
            return false;

        ref readonly var cmd = ref cs.Commanders[commanderId];
        snap = new MercenaryCompanySnapshot
        {
            CompanyUid = steamOrPlayerId ^ ((ulong)localCounter << 32) ^ (uint)commanderId,
            SchemaAndRuleFlags = 1u | (((uint)cmd.Race & 0x0Fu) << 4),
            CommanderCatalogId = (ushort)((int)cmd.Archetype + 1),
            CommanderStars = Math.Clamp(cmd.StarRank, (byte)1, (byte)5),
            CommanderLevel = Math.Clamp(cmd.Level, (byte)1, (byte)30),
            SkillBuildBits = cmd.SkillTreeBits,
            MountBeastId = cmd.MountSpeciesId,
            TacticalTagMask = 0x15u,
            BannerEmblemId = (ushort)(teamId + 1)
        };

        int totalSupply = 0;
        int entryCount = 0;
        UnitStore us = world.Store;
        for (int i = 0; i < squadUnitSlots.Length && entryCount < 8 && totalSupply < 36; i++)
        {
            int s = squadUnitSlots[i];
            if ((uint)s >= UnitStore.Capacity || (us.Flags[s] & UnitFlags.Active) == 0) continue;
            if (us.TeamId[s] != teamId || (us.Flags[s] & UnitFlags.Building) != 0) continue;

            ushort tid = us.TypeId[s];
            int existing = -1;
            for (int k = 0; k < entryCount; k++)
                if (snap.SquadUnitIds[k] == tid) { existing = k; break; }
            if (existing >= 0)
            {
                if (snap.SquadCounts[existing] < 250) snap.SquadCounts[existing]++;
            }
            else
            {
                snap.SquadUnitIds[entryCount] = tid;
                snap.SquadCounts[entryCount] = 1;
                entryCount++;
            }
            totalSupply++;
        }

        // Hyperbolic Soft-Cap clamping (Watchlist #8/#9)
        float rawPower = cmd.Level * 60f + cmd.StarRank * 140f + totalSupply * 85f;
        float clampedPower = 4000f * (rawPower / (rawPower + 2200f));
        snap.PowerScoreClamped = (uint)Math.Max(300, (int)clampedPower);
        snap.HireCostCrowns = (ushort)Math.Clamp(400 + totalSupply * 28 + cmd.StarRank * 60, 400, 1600);
        snap.ContentCrc32 = snap.ComputeCrc32();
        return true;
    }

    private void LoadMercPoolFromDisk()
    {
        _localPool.Clear();
        try
        {
            if (!File.Exists(MercPoolPath)) return;
            byte[] all = File.ReadAllBytes(MercPoolPath);
            int sz = Marshal.SizeOf<MercenaryCompanySnapshot>();
            for (int off = 0; off + sz <= all.Length; off += sz)
            {
                var snap = MemoryMarshal.Read<MercenaryCompanySnapshot>(all.AsSpan(off, sz));
                uint crc = snap.ContentCrc32;
                if (crc != 0 && crc == snap.ComputeCrc32())
                    _localPool.Add(snap);
            }
        }
        catch { }
    }

    private void SaveMercPoolToDisk()
    {
        try
        {
            Directory.CreateDirectory(AsyncPoolDir);
            int sz = Marshal.SizeOf<MercenaryCompanySnapshot>();
            byte[] buf = new byte[_localPool.Count * sz];
            for (int i = 0; i < _localPool.Count; i++)
            {
                var item = _localPool[i];
                MemoryMarshal.Write(buf.AsSpan(i * sz, sz), in item);
            }
            File.WriteAllBytes(MercPoolPath, buf);
        }
        catch { }
    }

    private void LoadWeeklyBoardFromDisk()
    {
        _weeklyBoard.Clear();
        try
        {
            if (!File.Exists(WeeklyBoardPath)) return;
            var loaded = JsonSerializer.Deserialize<List<WeeklySeedSubmission>>(File.ReadAllText(WeeklyBoardPath));
            if (loaded != null) _weeklyBoard.AddRange(loaded);
        }
        catch { }
    }

    private void SaveWeeklyBoardToDisk()
    {
        try
        {
            Directory.CreateDirectory(AsyncPoolDir);
            File.WriteAllText(WeeklyBoardPath, JsonSerializer.Serialize(_weeklyBoard, JsonOpts));
        }
        catch { }
    }
}
