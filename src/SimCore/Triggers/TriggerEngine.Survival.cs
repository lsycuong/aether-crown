using System;
using System.Collections.Generic;
using System.Globalization;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class TriggerEngine
{
    private static readonly (string Name, float Weight)[] DynamicPoolRegular =
    {
        ("t1_spear", 1.0f),
        ("t1_slinger", 1.0f),
        ("t1_scout", 0.9f),
        ("t1_shaman", 0.7f),
        ("hum_knight", 0.9f),
        ("hum_arbalest", 0.8f),
        ("hum_lancer", 0.7f),
        ("hum_catapult", 0.6f),
        ("hum_steamwagon", 0.6f),
        ("hum_mortar", 0.45f),
        ("hum_skyclipper", 0.55f)
    };

    private static readonly (string Name, float Weight)[] DynamicPoolBoss =
    {
        ("hum_paladin_mech", 1.0f),
        ("hum_solaris", 0.45f)
    };

    private readonly List<SurvivalWaveDefinition> _scriptedWaves = new();
    private bool _classicSurvivalWaves;
    private int _classicIndex;
    private int _classicCount = 1;
    private int _classicTier = 1;
    private int _dynamicWaveIndex;
    private bool _spawnLocked;

    public float SurvivalWaveCountdownSec =>
        MathF.Max(0f, SurvivalWaveIntervalSec - SurvivalTimerSec);

    private void ResetSurvivalState()
    {
        SurvivalWave = 0;
        SurvivalTimerSec = 0f;
        SurvivalWaveIntervalSec = 50f;
        SurvivalNoTimer = false;
        SurvivalIsPaused = false;
        NextWaveName = "";
        NextWaveSummary = "";
        _scriptedWaves.Clear();
        _classicSurvivalWaves = false;
        _classicIndex = 0;
        _classicCount = 1;
        _classicTier = 1;
        _dynamicWaveIndex = 0;
        _spawnLocked = false;
    }

    private void InitializeSurvivalSchedule(string? survivalScript, bool classicWaves)
    {
        _classicSurvivalWaves = classicWaves;
        if (!string.IsNullOrWhiteSpace(survivalScript))
            ParseSurvivalScript(survivalScript);

        SurvivalWaveIntervalSec = _scriptedWaves.Count > 0 ? _scriptedWaves[0].DelaySec : 50f;
        UpdateNextWavePreview();
    }

    private void StepSurvival(SimWorld world, RwUnitRegistry registry, float dt)
    {
        if (SurvivalIsPaused || _survivalAttackPoints.Count == 0) return;

        SurvivalTimerSec += dt;
        if (SurvivalTimerSec < SurvivalWaveIntervalSec) return;

        SurvivalTimerSec = 0f;
        SurvivalWave++;
        SurvivalWaveDefinition waveDef = BuildNextWaveDefinition(advanceCounters: true);

        if (waveDef.NoTimer) SurvivalNoTimer = true;
        if (waveDef.Paused) SurvivalIsPaused = true;
        if (waveDef.LockSpawn) _spawnLocked = true;
        if (waveDef.UnlockSpawn) _spawnLocked = false;
        if (waveDef.TriggerWin)
        {
            Outcome = MatchOutcome.Victory;
            return;
        }

        if (!_spawnLocked && waveDef.Units.Count > 0)
            SpawnSurvivalWaveUnits(world, registry, waveDef);

        UpdateNextWavePreview();
    }

    private SurvivalWaveDefinition BuildNextWaveDefinition(bool advanceCounters)
    {
        if (_scriptedWaves.Count > 0)
        {
            int idx = advanceCounters ? SurvivalWave - 1 : SurvivalWave;
            if ((uint)idx < (uint)_scriptedWaves.Count)
            {
                SurvivalWaveDefinition w = _scriptedWaves[idx];
                SurvivalWaveIntervalSec = w.DelaySec > 0f ? w.DelaySec : 50f;
                return w;
            }
        }

        SurvivalWaveIntervalSec = 50f;
        return _classicSurvivalWaves ? BuildClassicWave(advanceCounters) : BuildDynamicWave(advanceCounters);
    }

    private SurvivalWaveDefinition BuildDynamicWave(bool advanceCounters)
    {
        var wave = new SurvivalWaveDefinition();
        int idx = _dynamicWaveIndex;

        if (idx > 50 && (idx + 1) % 100 == 0)
        {
            int bossLoop = idx / 100;
            var boss = DynamicPoolBoss[bossLoop % DynamicPoolBoss.Length];
            int count = Math.Max(1, (int)(bossLoop * boss.Weight));
            wave.Units.Add(new SurvivalWaveUnitSpec { UnitName = boss.Name, Count = count });
        }

        var main = DynamicPoolRegular[idx % DynamicPoolRegular.Length];
        int mainCount = Math.Max(1, (int)((idx + 3) * 0.5 * main.Weight));
        wave.Units.Add(new SurvivalWaveUnitSpec { UnitName = main.Name, Count = mainCount });

        if (idx > 15)
        {
            int subIdx = (int)(idx * 1.1f) - 11;
            if (subIdx >= 0)
            {
                var sub = DynamicPoolRegular[subIdx % DynamicPoolRegular.Length];
                int subCount = Math.Max(1, (int)((subIdx + 3) * 0.5 * sub.Weight * 0.5f));
                wave.Units.Add(new SurvivalWaveUnitSpec { UnitName = sub.Name, Count = subCount });
            }
        }

        if (advanceCounters) _dynamicWaveIndex++;
        return wave;
    }

    private SurvivalWaveDefinition BuildClassicWave(bool advanceCounters)
    {
        var wave = new SurvivalWaveDefinition();
        int count = _classicCount;
        string unit = "t1_spear";
        switch (_classicIndex)
        {
            case 0: count++; unit = "t1_spear"; break;
            case 1: unit = "hum_arbalest"; break;
            case 2: unit = "hum_knight"; break;
            case 3: count = _classicTier; unit = "hum_skyclipper"; break;
            case 4: count = _classicTier; unit = (_classicTier % 2 == 0) ? "hum_steamwagon" : "hum_mortar"; break;
            case 5: count = 1; unit = "hum_paladin_mech"; break;
        }
        wave.Units.Add(new SurvivalWaveUnitSpec { UnitName = unit, Count = Math.Max(1, count) });

        if (advanceCounters)
        {
            int nextIdx = _classicIndex + 1;
            bool tierUp = (_classicTier == 1 && nextIdx > 2) ||
                          (_classicTier < 5 && nextIdx > 4) ||
                          nextIdx > 5 ||
                          (nextIdx > 4 && _classicTier % 2 == 0);
            if (tierUp)
            {
                _classicIndex = 0;
                _classicCount += 2;
                _classicTier++;
            }
            else
            {
                _classicIndex = nextIdx;
            }
        }
        return wave;
    }

    private void SpawnSurvivalWaveUnits(SimWorld world, RwUnitRegistry registry, SurvivalWaveDefinition waveDef)
    {
        float goalX = (world.CurrentMap?.WorldWidth ?? 2000f) * 0.5f;
        float goalY = (world.CurrentMap?.WorldHeight ?? 2000f) * 0.5f;
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] == 0 && (store.Flags[s] & UnitFlags.Building) != 0)
            {
                goalX = store.PosX[s];
                goalY = store.PosY[s];
                break;
            }
        }

        var spawnedSlots = new List<int>(64);
        foreach (var (ax, ay) in _survivalAttackPoints)
        {
            int offsetIdx = 0;
            foreach (SurvivalWaveUnitSpec spec in waveDef.Units)
            {
                RwUnitDef? def = registry.GetUnit(spec.UnitName) ?? registry.GetUnit("t1_spear");
                if (def == null) continue;
                for (int k = 0; k < spec.Count; k++)
                {
                    UnitHandle h = world.Economy.SpawnFromDef(
                        world, def, ax + (offsetIdx % 5) * 18f, ay + (offsetIdx / 5) * 18f, SurvivalAiTeam);
                    if (h.IsValid) spawnedSlots.Add(h.Index);
                    offsetIdx++;
                }
            }
        }

        if (spawnedSlots.Count > 0)
        {
            world.IssueAttackMoveOrder(spawnedSlots.ToArray(), goalX, goalY);
            RecentPings.Add(new MinimapPingEvent(_survivalAttackPoints[0].X, _survivalAttackPoints[0].Y, "attack"));
        }

        string title = string.IsNullOrEmpty(waveDef.DisplayName) ? $"Wave {SurvivalWave}" : waveDef.DisplayName;
        MessageLog.Add($"{title} ({spawnedSlots.Count} units)");
    }

    private void UpdateNextWavePreview()
    {
        SurvivalWaveDefinition preview = BuildNextWaveDefinition(advanceCounters: false);
        NextWaveName = !string.IsNullOrEmpty(preview.DisplayName) ? preview.DisplayName : $"Wave {SurvivalWave + 1}";
        var parts = new List<string>(preview.Units.Count);
        for (int i = 0; i < preview.Units.Count; i++)
            parts.Add($"{preview.Units[i].Count}x {preview.Units[i].UnitName}");
        NextWaveSummary = string.Join(", ", parts);
    }

    private void ParseSurvivalScript(string script)
    {
        string normalized = script.Replace("\\n", "\n");
        foreach (string rawLine in normalized.Split('\n'))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("//") || line.StartsWith('#')) continue;

            if (line.StartsWith("!"))
            {
                string opt = line[1..].Trim().ToLowerInvariant();
                if (opt == "notimer") SurvivalNoTimer = true;
                else if (opt == "paused") SurvivalIsPaused = true;
                continue;
            }

            // Format: +0:50 Wave 1 [lockSpawn] - 3 tank, 2 hoverTank
            float delay = 50f;
            string header = line;
            string unitsPart = "";
            int dash = line.IndexOf(" - ", StringComparison.Ordinal);
            if (dash >= 0)
            {
                header = line[..dash].Trim();
                unitsPart = line[(dash + 3)..].Trim();
            }

            if (header.StartsWith('+'))
            {
                header = header[1..].Trim();
                int sp = header.IndexOf(' ');
                string timeTok = sp > 0 ? header[..sp] : header;
                header = sp > 0 ? header[(sp + 1)..].Trim() : "";
                delay = ParseMmSs(timeTok, 50f);
            }

            var w = new SurvivalWaveDefinition
            {
                DelaySec = delay,
                DisplayName = string.IsNullOrWhiteSpace(header) ? null : header
            };

            if (header.Contains("[win]", StringComparison.OrdinalIgnoreCase)) w = WithFlag(w, win: true);
            if (header.Contains("[noTimer]", StringComparison.OrdinalIgnoreCase)) w = WithFlag(w, noTimer: true);
            if (header.Contains("[lockSpawn]", StringComparison.OrdinalIgnoreCase)) w = WithFlag(w, lockSpawn: true);
            if (header.Contains("[unlockSpawn]", StringComparison.OrdinalIgnoreCase)) w = WithFlag(w, unlockSpawn: true);

            foreach (string uTok in unitsPart.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] parts = uTok.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && int.TryParse(parts[0], out int cnt))
                    w.Units.Add(new SurvivalWaveUnitSpec { UnitName = parts[1].Trim(), Count = cnt });
                else
                {
                    ParseSpawnUnitSpec(uTok, out string un, out int c, out _);
                    if (!string.IsNullOrEmpty(un))
                        w.Units.Add(new SurvivalWaveUnitSpec { UnitName = un, Count = c });
                }
            }
            _scriptedWaves.Add(w);
        }
    }

    private static SurvivalWaveDefinition WithFlag(SurvivalWaveDefinition src, bool win = false, bool noTimer = false, bool lockSpawn = false, bool unlockSpawn = false)
    {
        var copy = new SurvivalWaveDefinition
        {
            DisplayName = src.DisplayName,
            DelaySec = src.DelaySec,
            TriggerWin = src.TriggerWin || win,
            NoTimer = src.NoTimer || noTimer,
            Paused = src.Paused,
            LockSpawn = src.LockSpawn || lockSpawn,
            UnlockSpawn = src.UnlockSpawn || unlockSpawn
        };
        copy.Units.AddRange(src.Units);
        return copy;
    }

    private static float ParseMmSs(string token, float fallback)
    {
        int colon = token.IndexOf(':');
        if (colon >= 0 &&
            int.TryParse(token[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) &&
            float.TryParse(token[(colon + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out float s))
            return MathF.Max(1f, m * 60f + s);

        if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float raw))
            return MathF.Max(1f, raw);
        return fallback;
    }
}
