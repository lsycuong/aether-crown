using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AetherCrown.IO;
using AetherCrown.SimCore;

namespace AetherCrown.UI;

/// <summary>
/// Game &amp; keybinding settings persisted via AcUserPaths.
/// </summary>
public sealed class RwGameSettings
{
    // Language / Misc
    public string Language { get; set; } = "en";
    public bool ForceEnglish { get; set; }

    // Graphics
    public int WindowModeIndex { get; set; } // 0=Windowed, 1=Maximized, 2=Fullscreen
    public bool Slick2dFullScreen { get; set; }
    public bool Slick2dBorderless { get; set; }
    public float RenderDensity { get; set; } = 1.0f;
    public bool ShowUnitWaypoints { get; set; } = true;
    public bool ShowHp { get; set; } = true;
    public bool ShowHpChanges { get; set; }
    public bool ShowUnitIcons { get; set; } = true;
    public bool RenderVsync { get; set; }
    public int FpsLimit { get; set; } // 0 = Unlimited, or 30/60/80/120/140/240/320
    public bool RenderClouds { get; set; }
    public bool ShaderEffects { get; set; }
    public bool ShockwaveDisplacement { get; set; } = true;
    public bool TeamShaders { get; set; }

    // Input
    public bool EnableMouseCapture { get; set; }
    public bool QuickRally { get; set; } = true;
    public bool DoubleClickToAttackMove { get; set; } = true;
    public int MouseOrders { get; set; } = 1;    // 0=Auto, 1=L-Sel/R-Act, 2=L-Act/R-Sel
    public int MousePlacement { get; set; } = 1; // 1=L-Apply/R-Cancel, 2=L-Cancel/R-Apply
    public float ScrollSpeed { get; set; } = 1.5f;
    public float EdgeScrollSpeed { get; set; } = 1.5f;

    // Gameplay
    public int AiDifficulty { get; set; } = 3; // -2..3
    public bool ShowSelectedUnitsList { get; set; } = true;
    public bool UseMinimapAllyColors { get; set; } = true;
    public bool ShowActionInfoHoverNearMouse { get; set; } = true;
    public bool ShowWarLogOnScreen { get; set; } = true;
    public bool SmartSelectionV2 { get; set; } = true;
    public bool SkipQuickGuide { get; set; }
    public bool ShowGuidedPointer { get; set; } = true;
    public int TeamUnitCapSinglePlayer { get; set; } = 1000;
    public int TeamUnitCapHostedGame { get; set; } = 250;

    // Audio
    public float MasterVolume { get; set; } = 0.8f;
    public float GameVolume { get; set; } = 1.0f;
    public float InterfaceVolume { get; set; } = 0.8f;
    public float MusicVolume { get; set; } = 0.6f;

    // Replays / Dev
    public bool SaveMultiplayerReplays { get; set; } = true;
    public bool ReplaysShowRecordedChat { get; set; }
    public bool ShowFps { get; set; } = true;
    public bool SendReports { get; set; } = true;
    public bool LiveReloading { get; set; }

    // Networking & Colors
    public int NetworkPort { get; set; } = 5123;
    public bool UdpInMultiplayer { get; set; }
    public bool ShowChatAndPingShortcuts { get; set; } = true;
    public bool ShowMapPingsOnBattlefield { get; set; } = true;
    public bool ShowMapPingsOnMinimap { get; set; } = true;
    public bool ShowPlayerChatInGame { get; set; } = true;
    public string PlayerName { get; set; } = "Commander";
    public string LastNetworkIP { get; set; } = "127.0.0.1";
    public string TeamColors { get; set; } = "#00ff00,#d02013,#0463f3,#ffff40,#00ffff,#d0f8f7,#000000,#ff00ea,#ff7f18,#9368c4";
    public string TeamColorsNames { get; set; } = "GREEN,RED,BLUE,YELLOW,CYAN,WHITE,BLACK,PINK,ORANGE,PURPLE";
    public string LeaderboardType { get; set; } = "none";
    public string LeaderboardGrouping { get; set; } = "player";

    public Dictionary<string, string> KeyBindings { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static RwGameSettings Load(RwAssetVfs vfs)
    {
        var s = new RwGameSettings();
        if (vfs.Exists("aether_settings.ini"))
            ParseIniInto(vfs.ReadAllText("aether_settings.ini"), s);

        string userPrefs = AcUserPaths.SettingsIniPath;
        if (File.Exists(userPrefs))
            ParseIniInto(File.ReadAllText(userPrefs), s);

        return s;
    }

    public void SaveToUserPaths()
    {
        AcUserPaths.EnsureDirectories();
        var sb = new StringBuilder();
        sb.AppendLine("[settings]");
        sb.AppendLine($"overrideLanguageCode:{Language}");
        sb.AppendLine($"forceEnglish:{B(ForceEnglish)}");
        sb.AppendLine($"windowModeIndex:{WindowModeIndex}");
        sb.AppendLine($"slick2dFullScreen:{B(Slick2dFullScreen)}");
        sb.AppendLine($"slick2dBorderless:{B(Slick2dBorderless)}");
        sb.AppendLine($"renderDensity:{F(RenderDensity)}");
        sb.AppendLine($"showUnitWaypoints:{B(ShowUnitWaypoints)}");
        sb.AppendLine($"showHp:{B(ShowHp)}");
        sb.AppendLine($"showHpChanges:{B(ShowHpChanges)}");
        sb.AppendLine($"showUnitIcons:{B(ShowUnitIcons)}");
        sb.AppendLine($"renderVsync:{B(RenderVsync)}");
        sb.AppendLine($"fpsLimit:{FpsLimit}");
        sb.AppendLine($"renderClouds:{B(RenderClouds)}");
        sb.AppendLine($"shaderEffects:{B(ShaderEffects)}");
        sb.AppendLine($"shockwaveDisplacement:{B(ShockwaveDisplacement)}");
        sb.AppendLine($"teamShaders:{B(TeamShaders)}");
        sb.AppendLine($"enableMouseCapture:{B(EnableMouseCapture)}");
        sb.AppendLine($"quickRally:{B(QuickRally)}");
        sb.AppendLine($"doubleClickToAttackMove:{B(DoubleClickToAttackMove)}");
        sb.AppendLine($"mouseOrders:{MouseOrders}");
        sb.AppendLine($"mousePlacement:{MousePlacement}");
        sb.AppendLine($"scrollSpeed:{F(ScrollSpeed)}");
        sb.AppendLine($"edgeScrollSpeed:{F(EdgeScrollSpeed)}");
        sb.AppendLine($"aiDifficulty:{AiDifficulty}");
        sb.AppendLine($"showSelectedUnitsList:{B(ShowSelectedUnitsList)}");
        sb.AppendLine($"useMinimapAllyColors:{B(UseMinimapAllyColors)}");
        sb.AppendLine($"showActionInfoHoverNearMouse:{B(ShowActionInfoHoverNearMouse)}");
        sb.AppendLine($"showWarLogOnScreen:{B(ShowWarLogOnScreen)}");
        sb.AppendLine($"smartSelection_v2:{B(SmartSelectionV2)}");
        sb.AppendLine($"skipQuickGuide:{B(SkipQuickGuide)}");
        sb.AppendLine($"showGuidedPointer:{B(ShowGuidedPointer)}");
        sb.AppendLine($"teamUnitCapSinglePlayer:{TeamUnitCapSinglePlayer}");
        sb.AppendLine($"teamUnitCapHostedGame:{TeamUnitCapHostedGame}");
        sb.AppendLine($"masterVolume:{F(MasterVolume)}");
        sb.AppendLine($"gameVolume:{F(GameVolume)}");
        sb.AppendLine($"interfaceVolume:{F(InterfaceVolume)}");
        sb.AppendLine($"musicVolume:{F(MusicVolume)}");
        sb.AppendLine($"saveMultiplayerReplays:{B(SaveMultiplayerReplays)}");
        sb.AppendLine($"replaysShowRecordedChat:{B(ReplaysShowRecordedChat)}");
        sb.AppendLine($"showFps:{B(ShowFps)}");
        sb.AppendLine($"sendReports:{B(SendReports)}");
        sb.AppendLine($"liveReloading:{B(LiveReloading)}");
        sb.AppendLine($"networkPort:{NetworkPort}");
        sb.AppendLine($"udpInMultiplayer:{B(UdpInMultiplayer)}");
        sb.AppendLine($"showChatAndPingShortcuts:{B(ShowChatAndPingShortcuts)}");
        sb.AppendLine($"showMapPingsOnBattlefield:{B(ShowMapPingsOnBattlefield)}");
        sb.AppendLine($"showMapPingsOnMinimap:{B(ShowMapPingsOnMinimap)}");
        sb.AppendLine($"showPlayerChatInGame:{B(ShowPlayerChatInGame)}");
        sb.AppendLine($"playerName:{PlayerName}");
        sb.AppendLine($"lastNetworkPlayerName:{PlayerName}");
        sb.AppendLine($"lastNetworkIP:{LastNetworkIP}");
        sb.AppendLine($"teamColors:{TeamColors}");
        sb.AppendLine($"teamColorsNames:{TeamColorsNames}");
        sb.AppendLine($"leaderboardType:{LeaderboardType}");
        sb.AppendLine($"leaderboardGrouping:{LeaderboardGrouping}");

        if (KeyBindings.Count > 0)
        {
            sb.AppendLine("[keys]");
            foreach (var kv in KeyBindings)
                sb.AppendLine($"{kv.Key}:{kv.Value}");
        }

        File.WriteAllText(AcUserPaths.SettingsIniPath, sb.ToString());
    }

    private static string B(bool v) => v ? "true" : "false";
    private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static void ParseIniInto(string text, RwGameSettings s)
    {
        bool inKeysSection = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inKeysSection = line.Equals("[keys]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string k = line[..colon].Trim();
            string v = line[(colon + 1)..].Trim();

            if (inKeysSection)
            {
                s.KeyBindings[k] = v;
                continue;
            }

            switch (k)
            {
                case "overrideLanguageCode": if (!string.IsNullOrEmpty(v)) s.Language = v; break;
                case "forceEnglish": if (bool.TryParse(v, out bool fe)) s.ForceEnglish = fe; break;
                case "windowModeIndex": if (int.TryParse(v, out int wm)) s.WindowModeIndex = Math.Clamp(wm, 0, 2); break;
                case "slick2dFullScreen": if (bool.TryParse(v, out bool fs)) s.Slick2dFullScreen = fs; break;
                case "slick2dBorderless": if (bool.TryParse(v, out bool bl)) s.Slick2dBorderless = bl; break;
                case "renderDensity": if (TryF(v, out float rd)) s.RenderDensity = Math.Clamp(rd, 0.5f, 2.5f); break;
                case "showUnitWaypoints": if (bool.TryParse(v, out bool sw)) s.ShowUnitWaypoints = sw; break;
                case "showHp": if (bool.TryParse(v, out bool hp)) s.ShowHp = hp; break;
                case "showHpChanges": if (bool.TryParse(v, out bool hpc)) s.ShowHpChanges = hpc; break;
                case "showUnitIcons": if (bool.TryParse(v, out bool ui)) s.ShowUnitIcons = ui; break;
                case "renderVsync": if (bool.TryParse(v, out bool vs)) s.RenderVsync = vs; break;
                case "fpsLimit": if (int.TryParse(v, out int fl)) s.FpsLimit = Math.Clamp(fl, 0, 1000); break;
                case "renderClouds": if (bool.TryParse(v, out bool rc)) s.RenderClouds = rc; break;
                case "shaderEffects": if (bool.TryParse(v, out bool se)) s.ShaderEffects = se; break;
                case "shockwaveDisplacement": if (bool.TryParse(v, out bool sd)) s.ShockwaveDisplacement = sd; break;
                case "teamShaders": if (bool.TryParse(v, out bool ts)) s.TeamShaders = ts; break;
                case "enableMouseCapture": if (bool.TryParse(v, out bool mc)) s.EnableMouseCapture = mc; break;
                case "quickRally": if (bool.TryParse(v, out bool qr)) s.QuickRally = qr; break;
                case "doubleClickToAttackMove": if (bool.TryParse(v, out bool dc)) s.DoubleClickToAttackMove = dc; break;
                case "mouseOrders": if (int.TryParse(v, out int mo)) s.MouseOrders = Math.Clamp(mo, 0, 2); break;
                case "mousePlacement": if (int.TryParse(v, out int mp)) s.MousePlacement = Math.Clamp(mp, 1, 2); break;
                case "scrollSpeed": if (TryF(v, out float ss)) s.ScrollSpeed = Math.Clamp(ss, 0.2f, 4f); break;
                case "edgeScrollSpeed": if (TryF(v, out float ess)) s.EdgeScrollSpeed = Math.Clamp(ess, 0f, 4f); break;
                case "aiDifficulty": if (int.TryParse(v, out int aid)) s.AiDifficulty = Math.Clamp(aid, -2, 3); break;
                case "showSelectedUnitsList": if (bool.TryParse(v, out bool ssl)) s.ShowSelectedUnitsList = ssl; break;
                case "useMinimapAllyColors": if (bool.TryParse(v, out bool mac)) s.UseMinimapAllyColors = mac; break;
                case "showActionInfoHoverNearMouse": if (bool.TryParse(v, out bool hnm)) s.ShowActionInfoHoverNearMouse = hnm; break;
                case "showWarLogOnScreen": if (bool.TryParse(v, out bool wls)) s.ShowWarLogOnScreen = wls; break;
                case "smartSelection_v2": if (bool.TryParse(v, out bool sm)) s.SmartSelectionV2 = sm; break;
                case "skipQuickGuide": if (bool.TryParse(v, out bool sqg)) s.SkipQuickGuide = sqg; break;
                case "showGuidedPointer": if (bool.TryParse(v, out bool sgp)) s.ShowGuidedPointer = sgp; break;
                case "teamUnitCapSinglePlayer": if (int.TryParse(v, out int usp)) s.TeamUnitCapSinglePlayer = Math.Clamp(usp, 100, 10000); break;
                case "teamUnitCapHostedGame": if (int.TryParse(v, out int ump)) s.TeamUnitCapHostedGame = Math.Clamp(ump, 100, 10000); break;
                case "masterVolume": if (TryF(v, out float mv)) s.MasterVolume = Math.Clamp(mv, 0f, 1f); break;
                case "gameVolume": if (TryF(v, out float gv)) s.GameVolume = Math.Clamp(gv, 0f, 1f); break;
                case "interfaceVolume": if (TryF(v, out float iv)) s.InterfaceVolume = Math.Clamp(iv, 0f, 1f); break;
                case "musicVolume": if (TryF(v, out float msv)) s.MusicVolume = Math.Clamp(msv, 0f, 1f); break;
                case "saveMultiplayerReplays": if (bool.TryParse(v, out bool sr)) s.SaveMultiplayerReplays = sr; break;
                case "replaysShowRecordedChat": if (bool.TryParse(v, out bool rrc)) s.ReplaysShowRecordedChat = rrc; break;
                case "showFps": if (bool.TryParse(v, out bool sfps)) s.ShowFps = sfps; break;
                case "sendReports": if (bool.TryParse(v, out bool srp)) s.SendReports = srp; break;
                case "liveReloading": if (bool.TryParse(v, out bool lr)) s.LiveReloading = lr; break;
                case "networkPort": if (int.TryParse(v, out int port)) s.NetworkPort = Math.Clamp(port, 1024, 65535); break;
                case "udpInMultiplayer": if (bool.TryParse(v, out bool udp)) s.UdpInMultiplayer = udp; break;
                case "showChatAndPingShortcuts": if (bool.TryParse(v, out bool cps)) s.ShowChatAndPingShortcuts = cps; break;
                case "showMapPingsOnBattlefield": if (bool.TryParse(v, out bool mpb)) s.ShowMapPingsOnBattlefield = mpb; break;
                case "showMapPingsOnMinimap": if (bool.TryParse(v, out bool mpm)) s.ShowMapPingsOnMinimap = mpm; break;
                case "showPlayerChatInGame": if (bool.TryParse(v, out bool pci)) s.ShowPlayerChatInGame = pci; break;
                case "playerName":
                case "lastNetworkPlayerName": if (!string.IsNullOrWhiteSpace(v)) s.PlayerName = v; break;
                case "lastNetworkIP": if (!string.IsNullOrWhiteSpace(v)) s.LastNetworkIP = v; break;
                case "teamColors": if (!string.IsNullOrWhiteSpace(v)) s.TeamColors = v; break;
                case "teamColorsNames": if (!string.IsNullOrWhiteSpace(v)) s.TeamColorsNames = v; break;
                case "leaderboardType": if (!string.IsNullOrWhiteSpace(v)) s.LeaderboardType = v; break;
                case "leaderboardGrouping": if (!string.IsNullOrWhiteSpace(v)) s.LeaderboardGrouping = v; break;
            }
        }
    }

    private static bool TryF(string v, out float val)
        => float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out val);
}

public static class StartingUnitsPresets
{
    public const int Normal = 1;
    public const int SmallArmy = 2;
    public const int ThreeEngineers = 3;
    public const int ThreeEngineersNoCc = 4;
    public const int ExperimentalSpider = 5;
    public const int Custom = 9;

    public static readonly (int Id, string Label)[] All =
    {
        (Normal, "Normal (1 builder)"),
        (SmallArmy, "Small Army"),
        (ThreeEngineers, "3 Engineers"),
        (ThreeEngineersNoCc, "3 Engineers (No Command Center)"),
        (ExperimentalSpider, "Experimental Spider"),
        (Custom, "Custom")
    };
}

public sealed class MatchSlotConfig
{
    public int SlotIndex { get; init; }
    public bool IsOccupied { get; set; }
    public bool IsAi { get; set; } = true;
    public bool IsSpectator { get; set; }
    public string PlayerName { get; set; } = "";
    public int SpawnPointIndex { get; set; }
    public int Alliance { get; set; }
    public int ColorTeamId { get; set; } // -1 = default slot color, 0..19 = selected color index
    public int AiDifficulty { get; set; } = -99; // -99 = Default (match setting), else -2..3
    public int StartingUnitsOverride { get; set; } = -99; // -99 = Default (match setting)
}

public sealed class MatchLaunchConfig
{
    public bool UseProceduralWorld { get; set; } = true;
    public int WorldWidth { get; set; } = 2048;
    public int WorldHeight { get; set; } = 2048;
    public int MatchSeed { get; set; } = 4242;
    public string MapVfsPath { get; set; } = "";
    public double StartingCredits { get; set; } = 4000.0;
    public int StartingUnits { get; set; } = StartingUnitsPresets.Normal;
    public int AiDifficulty { get; set; } = 0; // -2..3
    public int AiFactionCount { get; set; } = 4; // 1..19
    public int DefaultWeatherOverride { get; set; } = -1; // -1=Auto, 0=Clear, 1..5=Weather
    public byte StartingCommanderClass { get; set; } // 0..4
    public bool UseOriginalBossStats { get; set; }
    public double IncomeMultiplier { get; set; } = 1.0;
    public bool FogEnabled { get; set; } = true;
    public SimCore.FogMode FogMode { get; set; } = SimCore.FogMode.LosFog;
    public bool AllowNukes { get; set; } = true;
    public bool SharedControl { get; set; }
    public bool EnableVoidLeviathans { get; set; } = true;
    public bool IsSandboxMode { get; set; }
    public bool IsMultiplayer { get; set; }
    public int TeamUnitCap { get; set; } = 1000;
    public SimCore.Campaign.GamePlayMode PlayMode { get; set; } = SimCore.Campaign.GamePlayMode.OpenConquestSeed;
    public bool VeteranSkip { get; set; }
    public SimCore.Campaign.WinConditionMode WinCondition { get; set; } = SimCore.Campaign.WinConditionMode.ConquerCapitals;
    public SimCore.Campaign.SeasonPressurePreset SeasonPressure { get; set; } = SimCore.Campaign.SeasonPressurePreset.Standard;
    public SimCore.Campaign.MonsterDensityPreset MonsterDensity { get; set; } = SimCore.Campaign.MonsterDensityPreset.Standard;
    public byte StartingHouseId { get; set; }
    public byte AscensionTier { get; set; }
    public string? LoadSavePath { get; set; }
    public string? ReplayPath { get; set; }
    public readonly MatchSlotConfig[] Slots = new MatchSlotConfig[20];

    public MatchLaunchConfig()
    {
        for (int i = 0; i < 20; i++)
        {
            Slots[i] = new MatchSlotConfig
            {
                SlotIndex = i,
                IsOccupied = i < 4,
                IsAi = i != 0,
                PlayerName = i == 0 ? "Player" : $"AI {i}",
                SpawnPointIndex = i,
                Alliance = i,
                ColorTeamId = i,
                AiDifficulty = -99,
                StartingUnitsOverride = -99
            };
        }
    }
}
