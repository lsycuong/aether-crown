using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;

namespace AetherCrown.Audio;

/// <summary>
/// Manages AETHER CROWN CC0/CC-BY 4.0 SFX (`assets/audio/sfx/*.ogg`), 4 volume channels
/// (`masterVolume`, `gameVolume`, `interfaceVolume`, `musicVolume`), polyphony cap (20 PC / 16 Mobile),
/// distance + zoom attenuation, zoom-gated village ambience (`civ_*` >= 1.15x), and
/// 5-bucket dynamic music (`tribal_peace`, `kingdom_buildup`, `village_festival`, `battle_intensity`, `eclipse_calamity`).
/// </summary>
public partial class RwAudioManager : Node
{
    public const int MaxSfxChannels = 20;
    public const int MobileSfxChannels = 16;
    public const int ReservedPriorityChannels = 4;
    public const int MaxWorldSfxPerFrame = 4;

    private static readonly Dictionary<string, string> LegacyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["click"] = "ui_click_wood",
        ["click_add"] = "ui_click_wood",
        ["click_remove"] = "ui_click_wood",
        ["message"] = "ui_dispatch_ping",
        ["move"] = "ui_order_move",
        ["attack"] = "ui_order_attack",
        ["attack2"] = "ui_order_attack",
        ["interface_error"] = "ui_error_horn",
        ["warning"] = "boss_telegraph_horn",
        ["unit_ready"] = "dynasty_succession_bell",
        ["nuke_launch"] = "alert_eclipse_gong",
        ["nuke_explode"] = "vfx_explode_titan",
        ["unit_explode"] = "vfx_explode_small",
        ["unit_explode_old"] = "vfx_explode_small",
        ["buiding_explode"] = "vfx_explode_titan",
        ["bug_die"] = "vfx_explode_small",
        ["bug_attack"] = "wpn_sword_clash1",
        ["missile_hit"] = "vfx_explode_small",
        ["missile_fire"] = "wpn_bow_twang",
        ["gun_fire"] = "wpn_crossbow_snap",
        ["firing3"] = "wpn_bow_twang",
        ["firing4"] = "wpn_crossbow_snap",
        ["cannon_firing"] = "wpn_steam_cannon",
        ["tank_firing"] = "wpn_steam_cannon",
        ["large_gun_fire1"] = "wpn_mortar_thump",
        ["large_gun_fire2"] = "wpn_mortar_thump",
        ["plasma_fire"] = "wpn_aether_bolt",
        ["plasma_fire2"] = "wpn_aether_bolt",
        ["lighting_burst"] = "wpn_lightning_crack",
        ["laser_deflect"] = "siege_shield_hum",
        ["laser_deflect2"] = "siege_shield_break"
    };

    private readonly Dictionary<string, AudioStream> _sfxCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AudioStream> _musicStreamCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly AudioStreamPlayer[] _sfxPool = new AudioStreamPlayer[MaxSfxChannels];
    private AudioStreamPlayer _bgmPrimary = null!;
    private AudioStreamPlayer _bgmOutgoing = null!;
    private RwAssetVfs? _vfs;
    private int _nextWorldChannel;
    private int _nextPriorityChannel;
    private int _activePoolLimit = MaxSfxChannels;
    private int _worldSfxStartedThisFrame;
    private readonly Dictionary<string, ulong> _sfxCooldownMs = new(StringComparer.OrdinalIgnoreCase);

    public RwMusicStateMachine MusicMachine { get; } = new();

    public float MasterVolumeLinear { get; private set; } = 0.8f;
    public float GameVolumeLinear { get; private set; } = 1.0f;
    public float InterfaceVolumeLinear { get; private set; } = 0.8f;
    public float MusicVolumeLinear { get; private set; } = 0.6f;

    public float GameSfxVolumeDb { get; set; } = -6f;
    public float InterfaceSfxVolumeDb { get; set; } = -8f;
    public float MusicVolumeDb { get; set; } = -10f;
    public int LoadedSfxCount => _sfxCache.Count;
    public IReadOnlyCollection<string> LoadedSfxNames => _sfxCache.Keys;

    public override void _Ready()
    {
        bool isMobile = OS.HasFeature("mobile") || OS.HasFeature("android") || OS.HasFeature("ios");
        _activePoolLimit = isMobile ? MobileSfxChannels : MaxSfxChannels;

        for (int i = 0; i < MaxSfxChannels; i++)
        {
            var p = new AudioStreamPlayer { Name = $"SfxChannel{i}", VolumeDb = GameSfxVolumeDb };
            AddChild(p);
            _sfxPool[i] = p;
        }

        _bgmPrimary = new AudioStreamPlayer { Name = "BgmPrimary", VolumeDb = MusicVolumeDb };
        _bgmPrimary.Finished += () => MusicMachine.NotifyCurrentTrackFinished();
        AddChild(_bgmPrimary);

        _bgmOutgoing = new AudioStreamPlayer { Name = "BgmOutgoing", VolumeDb = -80f };
        AddChild(_bgmOutgoing);
    }

    public void Initialize(RwAssetVfs vfs)
    {
        _vfs = vfs;
        _sfxCache.Clear();
        _musicStreamCache.Clear();

        foreach (string path in vfs.EnumerateFiles("assets/audio/sfx", ".ogg"))
        {
            string nameNoExt = System.IO.Path.GetFileNameWithoutExtension(path);
            AudioStream? stream = TryLoadAudioFromVfs(vfs, path);
            if (stream != null)
                _sfxCache[nameNoExt] = stream;
        }

        MusicMachine.InitializeTracks(vfs.EnumerateFiles("assets/audio/music", ".ogg"));
        MusicMachine.BeginMatch(1);
    }

    public bool HasSfx(string name)
        => _sfxCache.ContainsKey(ResolveSfxKey(name));

    private static string ResolveSfxKey(string name)
        => LegacyAliases.TryGetValue(name, out string? mapped) ? mapped : name;

    public void BeginAudioFrame() => _worldSfxStartedThisFrame = 0;

    private static float ResolveWorldSfxCooldownMs(string key, bool alwaysPlay)
    {
        if (alwaysPlay) return 35f;
        if (key.StartsWith("civ_", StringComparison.OrdinalIgnoreCase)) return 650f;
        if (key.StartsWith("wpn_sword_", StringComparison.OrdinalIgnoreCase) ||
            key is "wpn_bow_twang" or "wpn_crossbow_snap" or "wpn_aether_bolt" or "vfx_explode_small" or "siege_shield_hum")
            return 110f;
        if (key is "wpn_steam_cannon" or "wpn_mortar_thump" or "wpn_lightning_crack" or "vfx_explode_titan")
            return 85f;
        return 75f;
    }

    private static bool IsPriorityWorldSfx(string key, bool alwaysPlay)
        => alwaysPlay || key is "boss_telegraph_horn" or "beast_dragon_roar" or "beast_egg_crack"
            or "dynasty_succession_bell" or "alert_eclipse_gong" or "vfx_explode_titan" or "vfx_inferno_whoosh";

    private AudioStreamPlayer AcquireChannel(bool priority)
    {
        int worldCap = Math.Max(4, _activePoolLimit - ReservedPriorityChannels);
        int start = priority ? worldCap : 0;
        int end = priority ? _activePoolLimit : worldCap;
        int span = Math.Max(1, end - start);

        for (int i = 0; i < span; i++)
        {
            int idx = start + (((priority ? _nextPriorityChannel : _nextWorldChannel) + i) % span);
            if (!_sfxPool[idx].Playing)
            {
                if (priority) _nextPriorityChannel = (idx - start + 1) % span;
                else _nextWorldChannel = (idx - start + 1) % span;
                return _sfxPool[idx];
            }
        }

        int chosen = start + (priority ? _nextPriorityChannel : _nextWorldChannel);
        if (priority) _nextPriorityChannel = (_nextPriorityChannel + 1) % span;
        else _nextWorldChannel = (_nextWorldChannel + 1) % span;
        return _sfxPool[chosen];
    }

    public void PlayUiSfx(string name, float cooldownMs = 25f, float volumeScale = 1.0f)
        => PlaySfxInternal(name, cooldownMs, volumeScale, isUi: true, priority: true);

    public void PlaySfx(string name, float cooldownMs = 0f, float volumeScale = 1.0f, bool isUi = false)
        => PlaySfxInternal(name, cooldownMs, volumeScale, isUi, priority: isUi);

    private void PlaySfxInternal(string name, float cooldownMs, float volumeScale, bool isUi, bool priority)
    {
        string key = ResolveSfxKey(name);
        float baseDb = isUi ? InterfaceSfxVolumeDb : GameSfxVolumeDb;
        if (baseDb <= -55f || volumeScale <= 0.05f || !_sfxCache.TryGetValue(key, out AudioStream? stream)) return;
        if (!priority && _worldSfxStartedThisFrame >= MaxWorldSfxPerFrame) return;

        if (cooldownMs > 0f)
        {
            ulong now = Time.GetTicksMsec();
            if (_sfxCooldownMs.TryGetValue(key, out ulong lastMs) && (now - lastMs) < (ulong)cooldownMs)
                return;
            _sfxCooldownMs[key] = now;
        }
        AudioStreamPlayer ch = AcquireChannel(priority);
        if (!priority) _worldSfxStartedThisFrame++;
        ch.VolumeDb = baseDb + Mathf.LinearToDb(Mathf.Clamp(volumeScale, 0.05f, 1.5f));
        ch.Stream = stream;
        ch.Play();
    }

    public void PlayWorldSfx(string name, float wx, float wy, Rect2 visibleWorldRect, bool alwaysPlay = false, float cameraZoom = 1.0f)
    {
        string key = ResolveSfxKey(name);
        // Zoom-Gated Village Ambience (PHASE_12 §4.1): civic SFX only plays at Village zoom (>= 1.15x)
        if (!alwaysPlay && key.StartsWith("civ_", StringComparison.OrdinalIgnoreCase) && cameraZoom < 1.15f)
            return;

        float volScale = ComputeAttenuation(wx, wy, visibleWorldRect, alwaysPlay, cameraZoom);
        if (volScale <= 0.05f) return;
        if (!alwaysPlay && key.StartsWith("civ_", StringComparison.OrdinalIgnoreCase))
            volScale *= 0.55f;
        float cd = ResolveWorldSfxCooldownMs(key, alwaysPlay);
        bool prio = IsPriorityWorldSfx(key, alwaysPlay);
        PlaySfxInternal(key, cooldownMs: cd, volumeScale: volScale, isUi: false, priority: prio);
    }

    public static float ComputeAttenuation(float wx, float wy, Rect2 visibleWorldRect, bool alwaysPlay, float cameraZoom)
    {
        if (alwaysPlay) return 1.0f;
        float halfW = MathF.Max(1f, visibleWorldRect.Size.X * 0.5f);
        Vector2 center = visibleWorldRect.GetCenter();
        float dist = MathF.Sqrt((wx - center.X) * (wx - center.X) + (wy - center.Y) * (wy - center.Y));
        if (dist > halfW * 1.72f) return 0f;

        float atten = dist > halfW ? MathF.Max(0f, 1f - (dist - halfW) / halfW) : 1.0f;
        if (cameraZoom < 0.5f)
            atten *= Math.Clamp(4f * cameraZoom * cameraZoom, 0.12f, 1f);
        return atten;
    }

    public void ApplyVolumes(float sfxLinear, float musicLinear)
        => ApplyVolumes(sfxLinear, 1.0f, 0.8f, musicLinear);

    public void ApplyVolumes(float masterLinear, float gameLinear, float interfaceLinear, float musicLinear)
    {
        MasterVolumeLinear = Math.Clamp(masterLinear, 0f, 1f);
        GameVolumeLinear = Math.Clamp(gameLinear, 0f, 1f);
        InterfaceVolumeLinear = Math.Clamp(interfaceLinear, 0f, 1f);
        MusicVolumeLinear = Math.Clamp(musicLinear, 0f, 1f);

        GameSfxVolumeDb = ToDb(MasterVolumeLinear * GameVolumeLinear);
        InterfaceSfxVolumeDb = ToDb(MasterVolumeLinear * InterfaceVolumeLinear);
        MusicVolumeDb = ToDb(MasterVolumeLinear * MusicVolumeLinear);
        ApplyMusicDeckVolumes();
    }

    public void BeginMatchMusic(int seed = 1)
    {
        MusicMachine.BeginMatch(seed);
        ConsumePendingMusicStart();
    }

    public void StepDynamicMusic(
        float dt,
        bool inMatch,
        float combatIntensity,
        bool playerUnderAttack,
        byte eraIndex = 1,
        bool isFestivalCloseUp = false,
        bool isEclipseOrCrisis = false)
    {
        if (_vfs == null || MusicMachine.TotalTrackCount == 0) return;
        MusicMachine.Step(dt, inMatch, combatIntensity, playerUnderAttack, eraIndex, isFestivalCloseUp, isEclipseOrCrisis);
        ConsumePendingMusicStart();
        ApplyMusicDeckVolumes();
    }

    public void PlayMusicTrack(int index)
    {
        if (_vfs == null || MusicMachine.TotalTrackCount == 0) return;
        BeginMatchMusic(index + 1);
    }

    public void PlayNextMusicTrack()
    {
        if (_vfs == null || MusicMachine.TotalTrackCount == 0) return;
        MusicMachine.RequestSkipTrack();
        ConsumePendingMusicStart();
        ApplyMusicDeckVolumes();
    }

    public void ToggleMusicPaused()
    {
        if (_bgmPrimary == null) return;
        _bgmPrimary.StreamPaused = !_bgmPrimary.StreamPaused;
    }

    private void ConsumePendingMusicStart()
    {
        if (_vfs == null) return;
        string? trackPath = MusicMachine.ConsumePendingTrackStart(out bool noLoop);
        if (string.IsNullOrEmpty(trackPath)) return;

        AudioStream? stream = LoadMusicCached(trackPath);
        if (stream == null) return;

        if (_bgmPrimary.Playing)
            (_bgmPrimary, _bgmOutgoing) = (_bgmOutgoing, _bgmPrimary);
        else if (_bgmOutgoing.Playing)
            _bgmOutgoing.Stop();

        if (stream is AudioStreamOggVorbis ogg)
            ogg.Loop = !noLoop;

        _bgmPrimary.Stream = stream;
        _bgmPrimary.Play();
        ApplyMusicDeckVolumes();
    }

    private void ApplyMusicDeckVolumes()
    {
        float baseLinear = MasterVolumeLinear * MusicVolumeLinear;
        float priLinear = baseLinear * MusicMachine.CurrentVolumeWeight;
        float outLinear = baseLinear * MusicMachine.OutgoingVolumeWeight;
        if (_bgmPrimary != null) _bgmPrimary.VolumeDb = ToDb(priLinear);
        if (_bgmOutgoing != null)
        {
            _bgmOutgoing.VolumeDb = ToDb(outLinear);
            if (!MusicMachine.IsCrossfading && _bgmOutgoing.Playing)
                _bgmOutgoing.Stop();
        }
    }

    private AudioStream? LoadMusicCached(string vfsPath)
    {
        if (_vfs == null) return null;
        if (_musicStreamCache.TryGetValue(vfsPath, out var cached)) return cached;
        var stream = TryLoadAudioFromVfs(_vfs, vfsPath);
        if (stream != null) _musicStreamCache[vfsPath] = stream;
        return stream;
    }

    private static float ToDb(float linear)
        => linear <= 0.01f ? -80f : Mathf.LinearToDb(Mathf.Clamp(linear, 0.01f, 1.5f));

    private static AudioStream? TryLoadAudioFromVfs(RwAssetVfs vfs, string vfsPath)
    {
        byte[] bytes = vfs.ReadAllBytes(vfsPath);
        if (vfsPath.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
            return AudioStreamOggVorbis.LoadFromBuffer(bytes);
        return null;
    }
}
