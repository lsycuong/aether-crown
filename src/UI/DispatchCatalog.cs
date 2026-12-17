using System;

namespace AetherCrown.UI;

public readonly record struct DispatchTemplate(
    ushort CardId,
    string Code,
    DispatchSeverity Severity,
    string Title,
    string PrimaryActionLabel,
    DispatchActionType DefaultAction,
    short DefaultTargetDrawer,
    float DefaultGraceSec);

/// <summary>
/// Static catalog of the 18 standard AETHER CROWN Dispatch Feed templates (CATALOG_UI §3).
/// Pure-C# and zero-alloc at lookup time.
/// </summary>
public static class DispatchCatalog
{
    public static readonly DispatchTemplate[] All =
    {
        new(1,  "DSP_01", DispatchSeverity.Green,  "Vanguard cleared border camp",           "Jump",      DispatchActionType.JumpCamera,   -1, 4f),
        new(2,  "DSP_02", DispatchSeverity.Green,  "Bountiful harvest! +Rations & Festival", "View",      DispatchActionType.JumpCamera,   -1, 4f),
        new(3,  "DSP_03", DispatchSeverity.Green,  "Crimson Nomad caravan has arrived",      "Market",    DispatchActionType.OpenDrawer,    2, 5f),
        new(4,  "DSP_04", DispatchSeverity.Green,  "Dragon egg near hatching at Nest",       "Hatchery",  DispatchActionType.OpenDrawer,    3, 5f),
        new(5,  "DSP_05", DispatchSeverity.Yellow, "Granary low — Village faces Famine!",    "Rations",   DispatchActionType.PumpRations,  -1, 180f),
        new(6,  "DSP_06", DispatchSeverity.Yellow, "Happiness < 35% — Strike imminent",      "Festival",  DispatchActionType.HoldFestival, -1, 180f),
        new(7,  "DSP_07", DispatchSeverity.Yellow, "Plague strain exceeds Shrine capacity",  "Sanctuary", DispatchActionType.OpenDrawer,    1, 180f),
        new(8,  "DSP_08", DispatchSeverity.Yellow, "Supply convoy lost — Route threatened",  "Escort",    DispatchActionType.SendEscort,   -1, 120f),
        new(9,  "DSP_09", DispatchSeverity.Yellow, "Refugee caravan fleeing toward Citadel", "Jump",      DispatchActionType.JumpCamera,   -1, 150f),
        new(10, "DSP_10", DispatchSeverity.Yellow, "Officer nomination: Veteran Lv5 ready",  "Academy",   DispatchActionType.OpenDrawer,    1, 240f),
        new(11, "DSP_11", DispatchSeverity.Yellow, "Dynasty Succession: Heir inheritance",   "Dynasty",   DispatchActionType.OpenDrawer,    1, 300f),
        new(12, "DSP_12", DispatchSeverity.Yellow, "Royal Tribunal awaiting verdict",        "Court",     DispatchActionType.OpenDrawer,    0, 240f),
        new(13, "DSP_13", DispatchSeverity.Yellow, "Council of Races vote pending",          "Council",   DispatchActionType.OpenDrawer,    0, 240f),
        new(14, "DSP_14", DispatchSeverity.Yellow, "Enclave Harmony < 30 — Unrest rising",   "Festival",  DispatchActionType.HoldFestival, -1, 240f),
        new(15, "DSP_15", DispatchSeverity.Yellow, "Commander Loyalty < 15 — Strike risk",   "Court",     DispatchActionType.OpenDrawer,    0, 300f),
        new(16, "DSP_16", DispatchSeverity.Red,    "ALERT: Hostile army / Wyrm near Keep!",  "Jump",      DispatchActionType.JumpCamera,   -1, 0f),
        new(17, "DSP_17", DispatchSeverity.Red,    "MASS STRIKE! Citizens refuse orders!",   "Society",   DispatchActionType.OpenDrawer,       1, 0f),
        new(18, "DSP_18", DispatchSeverity.Red,    "Waygate surge — Enemy incursion!",       "Jump",      DispatchActionType.JumpCamera,      -1, 45f)
    };

    public static readonly DispatchTemplate[] Extended =
    {
        new(53, "DSP_53", DispatchSeverity.Yellow, "Ecology Alert: High EcoHeat — Elves restless", "Jump",     DispatchActionType.JumpCamera, -1, 180f),
        new(54, "DSP_54", DispatchSeverity.Green,  "Master Artisan Lv3 ready for Officer Promotion!", "Society", DispatchActionType.OpenDrawer, 1, 5f),
        new(55, "DSP_55", DispatchSeverity.Green,  "Elder passed peacefully — Heritage Tombstone set", "Society", DispatchActionType.OpenDrawer, 1, 6f),
        new(56, "DSP_56", DispatchSeverity.Green,  "Youth turned 12 & entered village workforce!", "Society", DispatchActionType.OpenDrawer, 1, 5f),
        // Phase 05: Non-Blocking Diplomatic Envoys & Espionage Alerts (19..27)
        new(19, "DSP_19", DispatchSeverity.Green,  "Envoy proposes Trade Pact (+Trust)",     "Sign Pact", DispatchActionType.AcceptTradePact,  0, 180f),
        new(20, "DSP_20", DispatchSeverity.Green,  "Envoy offers Military Alliance",         "Ally",      DispatchActionType.AcceptAlliance,   0, 180f),
        new(21, "DSP_21", DispatchSeverity.Yellow, "Kingdom requests Winter Relief Aid",     "Send Aid",  DispatchActionType.SendReliefAid,    0, 180f),
        new(22, "DSP_22", DispatchSeverity.Yellow, "Sylvan Ultimatum: EcoHeat too high!",    "Diplomacy", DispatchActionType.OpenDrawer,       0, 180f),
        new(23, "DSP_23", DispatchSeverity.Yellow, "Orc Winter Raid ultimatum at border!",   "Diplomacy", DispatchActionType.OpenDrawer,       0, 180f),
        new(24, "DSP_24", DispatchSeverity.Yellow, "Enemy Envoy offers Peace & Truce",       "Peace",     DispatchActionType.AcceptPeace,      0, 180f),
        new(25, "DSP_25", DispatchSeverity.Red,    "WAR DECLARED! Rival Kingdom mobilizes!", "Diplomacy", DispatchActionType.OpenDrawer,       0, 0f),
        new(26, "DSP_26", DispatchSeverity.Green,  "Kingdom seeks Protectorate Vassalage",   "Diplomacy", DispatchActionType.OpenDrawer,       0, 180f),
        new(27, "DSP_27", DispatchSeverity.Red,    "Shadow Agent caught! (-30 Trust)",       "Intel",     DispatchActionType.OpenDrawer,       0, 120f),
        // Phase 25 / Session 9: Eras, Hatchery, Faith & Enclave Dispatches (57..64)
        new(57, "DSP_57", DispatchSeverity.Green,  "Imperial Era Ascended! New tier unlocked",  "Court",     DispatchActionType.OpenDrawer,       0, 8f),
        new(58, "DSP_58", DispatchSeverity.Green,  "Hatchery Egg Hatched! Ready for Bond",    "Hatchery",  DispatchActionType.OpenDrawer,       3, 10f),
        new(59, "DSP_59", DispatchSeverity.Yellow, "Juvenile Beast hungry — Feed in Hatchery", "Hatchery", DispatchActionType.OpenDrawer,       3, 90f),
        new(60, "DSP_60", DispatchSeverity.Green,  "Guardian Miracle charged & ready!",         "Sanctum",   DispatchActionType.OpenDrawer,       3, 12f),
        new(61, "DSP_61", DispatchSeverity.Green,  "Minor Race Enclave joined our empire!",     "Court",     DispatchActionType.OpenDrawer,       0, 8f),
        new(62, "DSP_62", DispatchSeverity.Green,  "Auxiliary Squad unlocked at Enclave!",      "Court",     DispatchActionType.OpenDrawer,       0, 8f),
        new(63, "DSP_63", DispatchSeverity.Green,  "Unity Festival Relic forged (No-Dupe)!",    "Spire",     DispatchActionType.OpenDrawer,       4, 10f),
        new(64, "DSP_64", DispatchSeverity.Yellow, "Racial Unrest in Enclave — Hold Festival",  "Court",     DispatchActionType.HoldFestival,     0, 120f),
        // Phase 10 & 11: Onboarding, Campaign 5 Chapters, EventDirector, Contracts, Endgame Crisis (65..112)
        new(65, "DSP_65", DispatchSeverity.Green,  "Vaelen: Build a Kitchen & Watchtower before Night #1!", "Jump", DispatchActionType.JumpCamera, -1, 16f),
        new(66, "DSP_66", DispatchSeverity.Green,  "Mira: Festival lit! +2 Glory Tokens earned!", "Spire", DispatchActionType.OpenDrawer, 4, 10f),
        new(67, "DSP_67", DispatchSeverity.Green,  "Era II Guild Citadel! 10 Glory Tokens ready — Pull 10x!", "Spire", DispatchActionType.OpenDrawer, 4, 20f),
        new(68, "DSP_68", DispatchSeverity.Red,    "Mini-Eclipse! Mira holds village while Vaelen & Lyra strike!", "Jump", DispatchActionType.JumpCamera, -1, 15f),
        new(69, "DSP_69", DispatchSeverity.Green,  "Veteran Skip active: Era II, Starters & 10 Tokens ready!", "Spire", DispatchActionType.OpenDrawer, 4, 12f),
        new(70, "DSP_70", DispatchSeverity.Yellow, "Capital Relief Convoy! +150 Rations & +4 Citizens — Build Kitchen!", "Jump", DispatchActionType.JumpCamera, -1, 45f),
        new(71, "DSP_71", DispatchSeverity.Green,  "Ch.I Vaelen & Lyra: Goblins flee a deeper dark in Windmill Heartlands.", "Jump", DispatchActionType.JumpCamera, -1, 18f),
        new(72, "DSP_72", DispatchSeverity.Yellow, "Ch.II Lyra: Malakor's inquisitors burn Sylvan woods! Ally Elf/Dwarf?", "Court", DispatchActionType.OpenDrawer, 0, 180f),
        new(73, "DSP_73", DispatchSeverity.Yellow, "Ch.II Thane Brok: Seal pillars tremble below Ironspine. Forge awaits!", "Forge", DispatchActionType.OpenDrawer, 2, 120f),
        new(74, "DSP_74", DispatchSeverity.Yellow, "Ch.III Krag: Malakor starved our clans! Meet my axe in Brimstone Marshes!", "Jump", DispatchActionType.JumpCamera, -1, 120f),
        new(75, "DSP_75", DispatchSeverity.Red,    "Ch.III Malakor: If I fall, Vael-Nyx breaks Seal #3! Witness Aether's wrath!", "Jump", DispatchActionType.JumpCamera, -1, 30f),
        new(76, "DSP_76", DispatchSeverity.Green,  "Ch.IV Mira & Brok: Seal #3 shattered. Raise Era IV Citadel & hatch Dragons!", "Hatchery", DispatchActionType.OpenDrawer, 3, 24f),
        new(77, "DSP_77", DispatchSeverity.Green,  "Ch.IV Council of 4 Races united! Prepare Waygates for Abyssal Scar!", "Court", DispatchActionType.OpenDrawer, 0, 24f),
        new(78, "DSP_78", DispatchSeverity.Red,    "Ch.V Vael-Nyx: The Aether Debt comes due, little crowns. Kneel in ash!", "Jump", DispatchActionType.JumpCamera, -1, 30f),
        new(79, "DSP_79", DispatchSeverity.Green,  "Ch.V Chronicle Sealed! Vael-Nyx vanquished — Ascension NG+ unlocked!", "Court", DispatchActionType.OpenDrawer, 0, 30f),
        new(80, "DSP_80", DispatchSeverity.Red,    "CRISIS WARNING (12m): Abyssal Awakening! Rift Pillars & Vael-Nyx stir!", "Jump", DispatchActionType.JumpCamera, -1, 45f),
        new(81, "DSP_81", DispatchSeverity.Red,    "CRISIS WARNING (12m): Grand Coalition Pact! Rival Flagships mobilize!", "Court", DispatchActionType.OpenDrawer, 0, 45f),
        new(82, "DSP_82", DispatchSeverity.Red,    "CRISIS WAVE! Defend Frontier Convoys & strike Crisis Objectives!", "Jump", DispatchActionType.JumpCamera, -1, 20f),
        new(83, "DSP_83", DispatchSeverity.Green,  "ENDGAME CRISIS RESOLVED! +5 Glory Tokens, +2 Cores & Ascension +1!", "Court", DispatchActionType.OpenDrawer, 0, 30f)
    };

    public static readonly DispatchTemplate[] EventAndContractTemplates =
    {
        new(90,  "EVT_01", DispatchSeverity.Yellow, "Bards at Dance Square — Host Gala (-80C) for Mood/Faith?", "Host Gala", DispatchActionType.ResolveEventOpt1, -1, 180f),
        new(91,  "EVT_02", DispatchSeverity.Yellow, "Spring Blossom & Weddings — Royal Bouquets (-60R) for 2x Births?", "Bouquets", DispatchActionType.ResolveEventOpt1, -1, 180f),
        new(92,  "EVT_03", DispatchSeverity.Yellow, "Elder Funeral Rite — Heritage Tomb (-50C) for +5% Craft?", "Heritage", DispatchActionType.ResolveEventOpt1, -1, 240f),
        new(93,  "EVT_04", DispatchSeverity.Yellow, "Pre-Winter Frost — Serve Hot Broth (-100R) vs Cold?", "Hot Broth", DispatchActionType.ResolveEventOpt1, -1, 180f),
        new(94,  "EVT_05", DispatchSeverity.Yellow, "Granary Damp & Pests — Seal Granary (-60A) or Feast?", "Seal (-60A)", DispatchActionType.ResolveEventOpt1, -1, 180f),
        new(95,  "EVT_06", DispatchSeverity.Yellow, "Sylvan Elf Caravan Ambushed — Send Escort (+25 Elf)?", "Escort", DispatchActionType.ResolveEventOpt1, -1, 210f),
        new(96,  "EVT_07", DispatchSeverity.Yellow, "Iron Dwarf Forge Envoy — Sign Steel Pact (-200C)?", "Sign Pact", DispatchActionType.ResolveEventOpt1, -1, 240f),
        new(97,  "EVT_08", DispatchSeverity.Yellow, "Orc Warchief Honor Duel — Champion Duel (+30 Orc)?", "Duel", DispatchActionType.ResolveEventOpt1, -1, 180f),
        new(98,  "EVT_09", DispatchSeverity.Yellow, "Refugees Fleeing Hive — Open Gates (+6 Citizens)?", "Open Gates", DispatchActionType.ResolveEventOpt1, -1, 150f),
        new(99,  "EVT_10", DispatchSeverity.Yellow, "Spy Caught at Festival — Tribunal Arrest?", "Arrest", DispatchActionType.ResolveEventOpt1, -1, 240f),
        new(100, "EVT_11", DispatchSeverity.Yellow, "Rare Beast Egg by Riverbank — Take to Hatchery Nest?", "Keep Egg", DispatchActionType.ResolveEventOpt1, -1, 240f),
        new(101, "EVT_12", DispatchSeverity.Yellow, "Sanctum Omen — Thanksgiving (-120R) for 2x Faith?", "Offer", DispatchActionType.ResolveEventOpt1, -1, 180f),
        new(102, "EVT_13", DispatchSeverity.Yellow, "Memorial Raiders — Arrest (+1 Gear +60 Shards)?", "Arrest", DispatchActionType.ResolveEventOpt1, -1, 180f),
        new(103, "EVT_14", DispatchSeverity.Yellow, "Aether Vein Eruption — Tap Vein (+260 Fuel)?", "Tap Vein", DispatchActionType.ResolveEventOpt1, -1, 210f),
        new(104, "EVT_15", DispatchSeverity.Yellow, "Waygate Surge — Stabilize Rune (-30% Waygate)?", "Stabilize", DispatchActionType.ResolveEventOpt1, -1, 180f),
        new(105, "EVT_16", DispatchSeverity.Yellow, "Velvet Caravan Under Attack — Rescue (-35% Market)?", "Rescue", DispatchActionType.ResolveEventOpt1, -1, 150f),
        new(106, "EVT_17", DispatchSeverity.Yellow, "Storm Skyship Wreckage — Salvage (+200 Alloy)?", "Salvage", DispatchActionType.ResolveEventOpt1, -1, 240f),
        new(107, "EVT_18", DispatchSeverity.Yellow, "Village Culinary & Dance Fair — Sponsor (-150C)?", "Sponsor", DispatchActionType.ResolveEventOpt1, -1, 210f),
        new(108, "EVT_19", DispatchSeverity.Yellow, "Lv5 Veteran Seeks Academy — Promote / Drill?", "Promote", DispatchActionType.ResolveEventOpt1, -1, 240f),
        new(109, "EVT_20", DispatchSeverity.Green,  "Meteor Shower! +80 Shards & +60 Fuel before Eclipse!", "Jump", DispatchActionType.JumpCamera, -1, 12f),
        new(110, "CTR_NEW", DispatchSeverity.Green, "New Council Contract active — Fulfill for Glory Tokens!", "Court", DispatchActionType.OpenDrawer, 0, 12f),
        new(111, "CTR_OK",  DispatchSeverity.Green, "Council Contract Completed! Rewards granted.", "Spire", DispatchActionType.OpenDrawer, 4, 12f),
        new(112, "CTR_EXP", DispatchSeverity.Yellow,"Council Contract Expired.", "Court", DispatchActionType.OpenDrawer, 0, 8f),
        // Phase 13 & 15 (Session 11): Titan Salvage, Rune-Rail, Corsairs, Tides & Offshore Spires (113..117)
        new(113, "DSP_19",  DispatchSeverity.Yellow,"Titan Wreck awaiting salvage (05:00 race)!", "Jump", DispatchActionType.JumpCamera, -1, 300f),
        new(114, "DSP_20",  DispatchSeverity.Yellow,"Crystal Rune-Rail line interrupted!", "Jump", DispatchActionType.JumpCamera, -1, 180f),
        new(115, "DSP_23",  DispatchSeverity.Yellow,"Corsairs demand shipping tribute!", "Court", DispatchActionType.OpenDrawer, 0, 180f),
        new(116, "DSP_24",  DispatchSeverity.Yellow,"High Tide approaching — Land units at risk!", "Jump", DispatchActionType.JumpCamera, -1, 60f),
        new(117, "DSP_25",  DispatchSeverity.Green, "Offshore Aether Spire claimed (+Fuel)!", "Jump", DispatchActionType.JumpCamera, -1, 6f),
        new(118, "DSP_21_VAULT", DispatchSeverity.Yellow, "Co-op Ally entered Dungeon — Guard Vault Gate!", "Jump", DispatchActionType.JumpCamera, -1, 90f),
        new(119, "DSP_22_VAULT", DispatchSeverity.Green,  "Ancient Vault unlocked for new expedition!", "Jump", DispatchActionType.JumpCamera, -1, 6f),
        new(120, "DSP_43",       DispatchSeverity.Green,  "Codex Set Complete — Sealed Sanctum revealed!", "Society", DispatchActionType.OpenDrawer, 1, 6f),
        new(121, "DSP_44",       DispatchSeverity.Yellow, "Waygate Dormant — Needs Aether-Fuel!", "Jump", DispatchActionType.JumpCamera, -1, 180f),
        new(122, "DSP_45",       DispatchSeverity.Green,  "World Secret Solved — Relic / Egg claimed!", "Court", DispatchActionType.OpenDrawer, 0, 6f),
        // Phase 16 & 17 (Session 13): Laws, Rogue Hegemon, Seasons, Cataclysms & Dam/Ice Alerts (123..128)
        new(123, "DSP_26",       DispatchSeverity.Yellow, "Law Transition Shock! Unrest rising in towns!", "Court", DispatchActionType.OpenDrawer, 0, 180f),
        new(124, "DSP_27",       DispatchSeverity.Red,    "ROGUE HEGEMON! Outlawed by Council (-35 Trust)!", "Court", DispatchActionType.OpenDrawer, 0, 30f),
        new(125, "DSP_28",       DispatchSeverity.Yellow, "Cataclysm Warning! Disaster strikes sector soon!", "Jump", DispatchActionType.JumpCamera, -1, 240f),
        new(126, "DSP_29",       DispatchSeverity.Yellow, "Winter Approaching — Build Braziers & save Rations!", "Society", DispatchActionType.OpenDrawer, 1, 180f),
        new(127, "DSP_30",       DispatchSeverity.Red,    "BRITTLE ICE CRACKING under Heavy units!", "Jump", DispatchActionType.JumpCamera, -1, 15f),
        new(128, "DSP_31",       DispatchSeverity.Red,    "DAM SLUICE FLOOD WARNING! Evacuate valley!", "Jump", DispatchActionType.JumpCamera, -1, 12f),
        // Phase 18, 19 & 22 (Session 14): War-Forge, Mercenaries, Nemesis & Trade Warfare (129..139)
        new(129, "DSP_37",       DispatchSeverity.Green,  "War-Forge part blueprint decoded!", "Forge", DispatchActionType.OpenDrawer, 2, 12f),
        new(130, "DSP_38",       DispatchSeverity.Yellow, "Rare wreckage discovered — Reclaim to decode!", "Jump", DispatchActionType.JumpCamera, -1, 180f),
        new(131, "DSP_39",       DispatchSeverity.Yellow, "War-Forge Pattern Slots full (16/16)!", "Forge", DispatchActionType.OpenDrawer, 2, 60f),
        new(132, "DSP_32",       DispatchSeverity.Red,    "Mercenary Counter-Bid! Match or Lose company!", "Court", DispatchActionType.OpenDrawer, 0, 90f),
        new(133, "DSP_33",       DispatchSeverity.Yellow, "Mercenary Guild Contract update!", "Court", DispatchActionType.OpenDrawer, 0, 120f),
        new(134, "DSP_34",       DispatchSeverity.Red,    "NEMESIS WARLORD RETURNED WITH NEW SCARS!", "Jump", DispatchActionType.JumpCamera, -1, 45f),
        new(135, "DSP_35",       DispatchSeverity.Yellow, "New High-Value Bounty posted on Guild Board!", "Court", DispatchActionType.OpenDrawer, 0, 120f),
        new(136, "DSP_36",       DispatchSeverity.Red,    "NEMESIS KNEELING! 12s Execute/Spare Duel!", "Jump", DispatchActionType.JumpCamera, -1, 12f),
        new(137, "DSP_46",       DispatchSeverity.Yellow, "Regional Commodity Price Spike — Trade opportunity!", "Market", DispatchActionType.OpenDrawer, 0, 120f),
        new(138, "DSP_47",       DispatchSeverity.Red,    "Trade Caravan Blockaded or Intercepted!", "Jump", DispatchActionType.JumpCamera, -1, 90f),
        new(139, "DSP_48",       DispatchSeverity.Yellow, "Trade Guild Contract deadline approaching!", "Market", DispatchActionType.OpenDrawer, 0, 90f),
        // Phase 20 & 23 (Session 15): Monuments, Gauntlet Meta, Mentorship, Expeditions & Retirement (140..146)
        new(140, "DSP_40",       DispatchSeverity.Green,  "Chronicle: Battlefield Monument consecrated!", "Jump", DispatchActionType.JumpCamera, -1, 5f),
        new(141, "DSP_41",       DispatchSeverity.Yellow, "Pilgrims & Raiders gather at Monument!", "Jump", DispatchActionType.JumpCamera, -1, 180f),
        new(142, "DSP_42",       DispatchSeverity.Green,  "Aether Gauntlet Legacy unlocked for Account!", "Society", DispatchActionType.OpenDrawer, 1, 5f),
        new(143, "DSP_49",       DispatchSeverity.Green,  "Mentorship complete: Officer learned Trait/W!", "Academy", DispatchActionType.OpenDrawer, 1, 5f),
        new(144, "DSP_50",       DispatchSeverity.Green,  "War Expedition returned with spoils!", "Academy", DispatchActionType.OpenDrawer, 1, 120f),
        new(145, "DSP_51",       DispatchSeverity.Red,    "URGENT: Expedition ambushed at frontier!", "Jump", DispatchActionType.JumpCamera, -1, 240f),
        new(146, "DSP_52",       DispatchSeverity.Green,  "Officer retired with honor (+Academy XP)!", "Dynasty", DispatchActionType.OpenDrawer, 1, 6f)
    };

    public static ref readonly DispatchTemplate Get(ushort cardId)
    {
        if (cardId >= 90 && cardId <= 146)
            return ref EventAndContractTemplates[cardId - 90];
        if (cardId >= 65 && cardId <= 83)
            return ref Extended[21 + (cardId - 65)];
        if (cardId >= 57 && cardId <= 64)
            return ref Extended[13 + (cardId - 57)];
        if (cardId >= 53 && cardId <= 56)
            return ref Extended[cardId - 53];
        if (cardId >= 19 && cardId <= 27)
            return ref Extended[4 + (cardId - 19)];
        int idx = Math.Clamp(cardId - 1, 0, All.Length - 1);
        return ref All[idx];
    }
}
