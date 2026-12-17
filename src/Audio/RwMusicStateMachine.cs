using System;
using System.Collections.Generic;

namespace AetherCrown.Audio;

public enum RwMusicPhase : byte
{
    Starting = 0,          // tribal_peace (Era I & peaceful start)
    Buildup = 1,           // kingdom_buildup (Era II-IV)
    Attacked = 2,          // battle_intensity
    VillageFestival = 3,   // village_festival (Zoom >= 1.15x + Festival)
    EclipseCalamity = 4    // eclipse_calamity (Blood Eclipse / World Boss / Crisis)
}

/// <summary>
/// Pure C# deterministic 5-bucket dynamic music state machine for AETHER CROWN:
/// `tribal_peace`, `kingdom_buildup`, `village_festival`, `battle_intensity`, `eclipse_calamity`.
/// Manages recent history avoidance (last 4 tracks) and dual-deck crossfade envelopes.
/// </summary>
public sealed class RwMusicStateMachine
{
    private const int RecentHistoryLimit = 4;
    private const float LoopingSwitchSeconds = 60.0f;
    private const float NoLoopMinPlaySeconds = 10.0f;
    private const float AttackedHoldDurationSeconds = 18.0f;
    private const float AttackedEscalationThreshold = 1.0f;
    private const float FastFadeRatePerSec = 6.0f;
    private const float CrossfadeRatePerSec = 0.36f;
    private const float SlowCalmFadeRatePerSec = 0.18f;

    private readonly List<string> _starting = new();
    private readonly List<string> _buildup = new();
    private readonly List<string> _attacked = new();
    private readonly List<string> _festival = new();
    private readonly List<string> _eclipse = new();
    private readonly List<string> _recentHistory = new(RecentHistoryLimit + 1);
    private uint _rngState = 0x51A7BEEFu;

    public RwMusicPhase CurrentPhase { get; private set; } = RwMusicPhase.Starting;
    public string? CurrentTrack { get; private set; }
    public string? OutgoingTrack { get; private set; }
    public bool CurrentTrackNoLoop { get; private set; }
    public bool IsCrossfading { get; private set; }
    public float CrossfadeRemaining { get; private set; }
    public float CurrentVolumeWeight => IsCrossfading ? Math.Clamp(1f - CrossfadeRemaining, 0f, 1f) : 1f;
    public float OutgoingVolumeWeight => IsCrossfading ? Math.Clamp(CrossfadeRemaining, 0f, 1f) : 0f;

    public bool PendingStartTrack { get; private set; }
    public float TrackPlayTimerSec { get; private set; }
    public float IdleNoLoopPostEndSec { get; private set; }
    public float AttackedHoldSec { get; private set; }
    public float HeavyCombatAccumSec { get; private set; }

    private float _fadeRatePerSec = CrossfadeRatePerSec;
    private bool _playedStarting;
    private bool _trackFinished;

    public IReadOnlyList<string> StartingTracks => _starting;
    public IReadOnlyList<string> BuildupTracks => _buildup;
    public IReadOnlyList<string> AttackedTracks => _attacked;
    public IReadOnlyList<string> FestivalTracks => _festival;
    public IReadOnlyList<string> EclipseTracks => _eclipse;
    public int TotalTrackCount => _starting.Count + _buildup.Count + _attacked.Count + _festival.Count + _eclipse.Count;

    public void InitializeTracks(IEnumerable<string> vfsMusicPaths)
    {
        _starting.Clear();
        _buildup.Clear();
        _attacked.Clear();
        _festival.Clear();
        _eclipse.Clear();

        var sorted = new List<string>(vfsMusicPaths);
        sorted.Sort(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in sorted)
        {
            string norm = raw.Replace('\\', '/');
            if (norm.Contains("/tribal_peace/", StringComparison.OrdinalIgnoreCase) || norm.Contains("/starting/", StringComparison.OrdinalIgnoreCase))
                _starting.Add(norm);
            else if (norm.Contains("/battle_intensity/", StringComparison.OrdinalIgnoreCase) || norm.Contains("/attacked/", StringComparison.OrdinalIgnoreCase))
                _attacked.Add(norm);
            else if (norm.Contains("/village_festival/", StringComparison.OrdinalIgnoreCase))
                _festival.Add(norm);
            else if (norm.Contains("/eclipse_calamity/", StringComparison.OrdinalIgnoreCase))
                _eclipse.Add(norm);
            else
                _buildup.Add(norm);
        }

        if (_buildup.Count == 0 && _starting.Count > 0)
            _buildup.AddRange(_starting);
    }

    public void BeginMatch(int seed = 1)
    {
        _rngState = seed == 0 ? 0x51A7BEEFu : (uint)seed;
        _recentHistory.Clear();
        CurrentPhase = RwMusicPhase.Starting;
        CurrentTrack = null;
        OutgoingTrack = null;
        IsCrossfading = false;
        CrossfadeRemaining = 0f;
        TrackPlayTimerSec = 0f;
        IdleNoLoopPostEndSec = 0f;
        AttackedHoldSec = 0f;
        HeavyCombatAccumSec = 0f;
        _playedStarting = false;
        _trackFinished = false;

        SelectNextTrack(RwMusicPhase.Starting, fastCrossfade: true);
    }

    public void NotifyCurrentTrackFinished() => _trackFinished = true;

    public string? ConsumePendingTrackStart(out bool noLoop)
    {
        if (!PendingStartTrack)
        {
            noLoop = false;
            return null;
        }
        PendingStartTrack = false;
        noLoop = CurrentTrackNoLoop;
        return CurrentTrack;
    }

    public void RequestSkipTrack()
    {
        if (CurrentPhase == RwMusicPhase.Starting)
        {
            _playedStarting = true;
            CurrentPhase = RwMusicPhase.Buildup;
        }
        SelectNextTrack(CurrentPhase, fastCrossfade: true);
    }

    public void Step(float dt, bool inMatch, float combatIntensity, bool playerUnderAttack)
        => Step(dt, inMatch, combatIntensity, playerUnderAttack, eraIndex: 2, isFestivalCloseUp: false, isEclipseOrCrisis: false);

    public void Step(
        float dt,
        bool inMatch,
        float combatIntensity,
        bool playerUnderAttack,
        byte eraIndex,
        bool isFestivalCloseUp,
        bool isEclipseOrCrisis)
    {
        if (TotalTrackCount == 0 || dt <= 0f) return;

        if (CurrentTrack == null)
            SelectNextTrack(RwMusicPhase.Starting, fastCrossfade: true);

        if (IsCrossfading)
        {
            CrossfadeRemaining -= dt * _fadeRatePerSec;
            if (CrossfadeRemaining <= 0f)
            {
                CrossfadeRemaining = 0f;
                IsCrossfading = false;
                OutgoingTrack = null;
            }
        }

        TrackPlayTimerSec += dt;

        if (inMatch)
        {
            if (isEclipseOrCrisis && _eclipse.Count > 0)
            {
                if (CurrentPhase != RwMusicPhase.EclipseCalamity)
                {
                    CurrentPhase = RwMusicPhase.EclipseCalamity;
                    SelectNextTrack(RwMusicPhase.EclipseCalamity, fastCrossfade: false);
                    return;
                }
            }
            else if (combatIntensity >= AttackedEscalationThreshold)
                HeavyCombatAccumSec += dt;
            else
                HeavyCombatAccumSec = Math.Max(0f, HeavyCombatAccumSec - dt * 0.5f);

            bool shouldAttack = !isEclipseOrCrisis && (playerUnderAttack || HeavyCombatAccumSec >= 1.25f);
            if (shouldAttack)
            {
                AttackedHoldSec = AttackedHoldDurationSeconds;
                if (CurrentPhase != RwMusicPhase.Attacked && _attacked.Count > 0)
                {
                    _playedStarting = true;
                    CurrentPhase = RwMusicPhase.Attacked;
                    SelectNextTrack(RwMusicPhase.Attacked, fastCrossfade: false, slowCalm: false);
                    return;
                }
            }
            else if (CurrentPhase == RwMusicPhase.Attacked)
            {
                AttackedHoldSec -= dt;
                if (AttackedHoldSec <= 0f)
                {
                    AttackedHoldSec = 0f;
                    CurrentPhase = eraIndex <= 1 ? RwMusicPhase.Starting : RwMusicPhase.Buildup;
                    SelectNextTrack(CurrentPhase, fastCrossfade: false, slowCalm: true);
                    return;
                }
            }
            else if (!isEclipseOrCrisis && isFestivalCloseUp && _festival.Count > 0 && CurrentPhase != RwMusicPhase.VillageFestival)
            {
                CurrentPhase = RwMusicPhase.VillageFestival;
                SelectNextTrack(RwMusicPhase.VillageFestival, fastCrossfade: false, slowCalm: true);
                return;
            }
            else if (!isEclipseOrCrisis && !isFestivalCloseUp && CurrentPhase == RwMusicPhase.VillageFestival)
            {
                CurrentPhase = eraIndex <= 1 ? RwMusicPhase.Starting : RwMusicPhase.Buildup;
                SelectNextTrack(CurrentPhase, fastCrossfade: false, slowCalm: true);
                return;
            }
            else if (!isEclipseOrCrisis && CurrentPhase == RwMusicPhase.EclipseCalamity)
            {
                CurrentPhase = eraIndex <= 1 ? RwMusicPhase.Starting : RwMusicPhase.Buildup;
                SelectNextTrack(CurrentPhase, fastCrossfade: false, slowCalm: true);
                return;
            }
        }
        else if (CurrentPhase == RwMusicPhase.Attacked || CurrentPhase == RwMusicPhase.EclipseCalamity || CurrentPhase == RwMusicPhase.VillageFestival)
        {
            CurrentPhase = RwMusicPhase.Buildup;
            AttackedHoldSec = 0f;
        }

        bool shouldAdvance = false;
        if (CurrentTrackNoLoop)
        {
            if (TrackPlayTimerSec >= NoLoopMinPlaySeconds && _trackFinished)
            {
                IdleNoLoopPostEndSec += dt;
                if (IdleNoLoopPostEndSec >= 1.67f)
                    shouldAdvance = true;
            }
        }
        else if (_trackFinished || TrackPlayTimerSec >= LoopingSwitchSeconds)
        {
            shouldAdvance = true;
        }

        if (shouldAdvance)
        {
            if (CurrentPhase == RwMusicPhase.Starting && !_playedStarting)
                _playedStarting = true;
            if (CurrentPhase == RwMusicPhase.Starting && inMatch && eraIndex >= 2)
                CurrentPhase = RwMusicPhase.Buildup;

            SelectNextTrack(CurrentPhase, fastCrossfade: false, slowCalm: false);
        }
    }

    private void SelectNextTrack(RwMusicPhase phase, bool fastCrossfade, bool slowCalm = false)
    {
        string? next = PickTrackForPhase(phase);
        if (string.IsNullOrEmpty(next) || string.Equals(next, CurrentTrack, StringComparison.Ordinal))
        {
            TrackPlayTimerSec = 0f;
            _trackFinished = false;
            return;
        }

        OutgoingTrack = CurrentTrack;
        CurrentTrack = next;
        CurrentTrackNoLoop = next.Contains("[noloop]", StringComparison.OrdinalIgnoreCase);
        TrackPlayTimerSec = 0f;
        IdleNoLoopPostEndSec = 0f;
        _trackFinished = false;
        PendingStartTrack = true;

        _recentHistory.Add(next);
        if (_recentHistory.Count > RecentHistoryLimit)
            _recentHistory.RemoveAt(0);

        if (!string.IsNullOrEmpty(OutgoingTrack))
        {
            IsCrossfading = true;
            CrossfadeRemaining = 1.0f;
            _fadeRatePerSec = fastCrossfade
                ? FastFadeRatePerSec
                : (slowCalm ? SlowCalmFadeRatePerSec : CrossfadeRatePerSec);
        }
        else
        {
            IsCrossfading = false;
            CrossfadeRemaining = 0f;
        }
    }

    private string? PickTrackForPhase(RwMusicPhase phase)
    {
        List<string> primary = phase switch
        {
            RwMusicPhase.Starting => _starting.Count > 0 ? _starting : _buildup,
            RwMusicPhase.Attacked => _attacked.Count > 0 ? _attacked : _buildup,
            RwMusicPhase.VillageFestival => _festival.Count > 0 ? _festival : _starting,
            RwMusicPhase.EclipseCalamity => _eclipse.Count > 0 ? _eclipse : _attacked,
            _ => _buildup.Count > 0 ? _buildup : _starting
        };
        if (primary.Count == 0) return null;
        if (primary.Count == 1) return primary[0];

        for (int attempt = 0; attempt < 30; attempt++)
        {
            string candidate = primary[NextInt(primary.Count)];
            if (!string.Equals(candidate, CurrentTrack, StringComparison.Ordinal) && !_recentHistory.Contains(candidate))
                return candidate;
            if (attempt > 20)
                _recentHistory.Clear();
        }
        return primary[NextInt(primary.Count)];
    }

    private int NextInt(int maxExclusive)
    {
        uint x = _rngState;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _rngState = x;
        return (int)(x % (uint)maxExclusive);
    }
}
