using System;
using System.Diagnostics;
using System.IO;

namespace AcAudioGen;

internal static class Program
{
    private const int SampleRate = 44100;

    public static int Main(string[] args)
    {
        string outRoot = args.Length > 0
            ? Path.GetFullPath(args[0])
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "game_data", "assets", "audio"));

        string sfxDir = Path.Combine(outRoot, "sfx");
        string musicDir = Path.Combine(outRoot, "music");
        string tmpDir = Path.Combine(Path.GetTempPath(), "ac_audiogen_tmp");
        Directory.CreateDirectory(sfxDir);
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(tmpDir);

        int count = 0;

        // --- 36 CC0 SFX (-14 LUFS) ---
        void Sfx(string id, float durSec, Func<int, float, float> synth)
        {
            string wav = Path.Combine(tmpDir, id + ".wav");
            string ogg = Path.Combine(sfxDir, id + ".ogg");
            WriteWav(wav, RenderMono(durSec, synth));
            RunFfmpeg(wav, ogg, isMusic: false);
            count++;
        }

        // UI & Orders (6)
        Sfx("ui_click_wood", 0.14f, (i, t) => Exp(t, 38f) * (Sin(680f, t) * 0.5f + Sin(1120f, t) * 0.3f + Noise(i) * 0.25f * Exp(t, 90f)));
        Sfx("ui_panel_open", 0.28f, (i, t) => Exp(t, 12f) * (Sin(320f + t * 520f, t) * 0.5f + Tri(480f + t * 340f, t) * 0.3f));
        Sfx("ui_order_move", 0.24f, (i, t) => Exp(t, 16f) * (Sin(440f + t * 220f, t) * 0.55f + Sin(660f, t) * 0.35f * MathF.Min(1f, t * 25f)));
        Sfx("ui_order_attack", 0.30f, (i, t) => Exp(t, 11f) * (Saw(220f + t * 140f, t) * 0.45f + Sin(520f - t * 180f, t) * 0.4f + Noise(i) * 0.2f * Exp(t, 28f)));
        Sfx("ui_error_horn", 0.34f, (i, t) => Exp(t, 7f) * (Saw(146f, t) * 0.5f + Saw(154f, t) * 0.45f));
        Sfx("ui_dispatch_ping", 0.45f, (i, t) => Exp(t, 6f) * (Sin(784f, t) * 0.45f + Sin(1174f, t) * 0.35f * (t > 0.08f ? 1f : 0f)));

        // Gacha & Dynasty (4)
        Sfx("gacha_spin_crystal", 0.85f, (i, t) => Exp(t, 3.5f) * (Sin(523f + t * 440f, t) * 0.4f + Sin(1046f + 60f * MathF.Sin(t * 28f), t) * 0.35f));
        Sfx("gacha_drop_epic", 0.90f, (i, t) => Exp(t, 3.2f) * (Sin(523.25f, t) * 0.35f + Sin(659.25f, t) * 0.35f + Sin(783.99f, t) * 0.35f + Sin(1046.5f, t) * 0.3f));
        Sfx("gacha_drop_mythic", 1.25f, (i, t) => Exp(t, 2.2f) * (Sin(392f, t) * 0.3f + Sin(587.33f, t) * 0.35f + Sin(783.99f, t) * 0.35f + Sin(1174.66f, t) * 0.35f + Saw(196f, t) * 0.2f));
        Sfx("dynasty_succession_bell", 1.10f, (i, t) => Exp(t, 2.6f) * (Sin(440f, t) * 0.5f + Sin(880f, t) * 0.3f + Sin(1320f, t) * 0.2f));

        // Village Chibi Life (6)
        Sfx("civ_hoe_dig", 0.22f, (i, t) => Exp(t, 24f) * (Noise(i) * 0.65f + Sin(140f - t * 240f, t) * 0.45f));
        Sfx("civ_axe_chop", 0.20f, (i, t) => Exp(t, 28f) * (Sin(195f - t * 300f, t) * 0.6f + Noise(i) * 0.4f * Exp(t, 45f)));
        Sfx("civ_kitchen_sizzle", 0.55f, (i, t) => MathF.Sin(MathF.PI * t / 0.55f) * (Noise(i) - Noise(i - 1)) * 0.45f);
        Sfx("civ_dance_flute_loop", 0.80f, (i, t) => MathF.Sin(MathF.PI * t / 0.80f) * (Sin(587.3f + (t > 0.4f ? 70f : 0f), t) * 0.5f + Sin(1174.6f, t) * 0.15f));
        Sfx("civ_tent_birth_chime", 0.65f, (i, t) => Exp(t, 4.5f) * (Sin(659.25f, t) * 0.4f + Sin(987.77f, t) * 0.4f * (t > 0.12f ? 1f : 0f)));
        Sfx("civ_strike_grumble", 0.50f, (i, t) => Exp(t, 5f) * (Saw(110f + 12f * MathF.Sin(t * 22f), t) * 0.5f + Noise(i) * 0.15f));

        // Weapons & Melee (8)
        Sfx("wpn_sword_clash1", 0.28f, (i, t) => Exp(t, 16f) * (Sin(1420f, t) * 0.35f + Sin(2180f, t) * 0.3f + Sin(3100f, t) * 0.2f + Noise(i) * 0.3f * Exp(t, 35f)));
        Sfx("wpn_sword_clash2", 0.28f, (i, t) => Exp(t, 16f) * (Sin(1650f, t) * 0.35f + Sin(2460f, t) * 0.3f + Sin(3420f, t) * 0.2f + Noise(i) * 0.3f * Exp(t, 35f)));
        Sfx("wpn_bow_twang", 0.26f, (i, t) => Exp(t, 18f) * (Sin(240f - t * 180f, t) * 0.55f + Tri(480f, t) * 0.25f + Noise(i) * 0.2f * Exp(t, 50f)));
        Sfx("wpn_crossbow_snap", 0.22f, (i, t) => Exp(t, 24f) * (Noise(i) * 0.45f * Exp(t, 55f) + Sin(360f - t * 320f, t) * 0.5f));
        Sfx("wpn_steam_cannon", 0.42f, (i, t) => Exp(t, 10f) * (Sin(95f - t * 140f, t) * 0.65f + Noise(i) * 0.55f * Exp(t, 14f)));
        Sfx("wpn_mortar_thump", 0.48f, (i, t) => Exp(t, 8f) * (Sin(78f - t * 90f, t) * 0.75f + Noise(i) * 0.35f * Exp(t, 16f)));
        Sfx("wpn_aether_bolt", 0.32f, (i, t) => Exp(t, 13f) * (Sin(920f - t * 1400f, t) * 0.5f + Sin(460f, t) * 0.3f));
        Sfx("wpn_lightning_crack", 0.38f, (i, t) => Exp(t, 12f) * (Noise(i) * 0.6f + Saw(180f + 900f * Exp(t, 30f), t) * 0.4f));

        // Siege, Magic & Explosions (7)
        Sfx("siege_ram_gate", 0.45f, (i, t) => Exp(t, 9f) * (Sin(88f - t * 80f, t) * 0.7f + Noise(i) * 0.5f * Exp(t, 20f)));
        Sfx("siege_shield_hum", 0.40f, (i, t) => MathF.Sin(MathF.PI * t / 0.40f) * (Sin(260f, t) * 0.45f + Sin(520f + 35f * MathF.Sin(t * 25f), t) * 0.35f));
        Sfx("siege_shield_break", 0.48f, (i, t) => Exp(t, 9f) * (Sin(1100f - t * 1600f, t) * 0.4f + Noise(i) * 0.55f));
        Sfx("vfx_combo_shatter", 0.50f, (i, t) => Exp(t, 8f) * (Sin(1800f, t) * 0.3f + Sin(2700f, t) * 0.25f + Noise(i) * 0.5f * Exp(t, 14f)));
        Sfx("vfx_inferno_whoosh", 0.55f, (i, t) => MathF.Sin(MathF.PI * t / 0.55f) * (Noise(i) * 0.6f + Sin(140f + t * 120f, t) * 0.3f));
        Sfx("vfx_explode_small", 0.45f, (i, t) => Exp(t, 9f) * (Noise(i) * 0.65f + Sin(90f - t * 110f, t) * 0.55f));
        Sfx("vfx_explode_titan", 0.95f, (i, t) => Exp(t, 4.2f) * (Noise(i) * 0.65f + Sin(62f - t * 48f, t) * 0.7f));

        // Dragons, Bosses & Alerts (5)
        Sfx("beast_dragon_roar", 0.90f, (i, t) => Exp(t, 3.2f) * (Saw(115f - t * 45f, t) * 0.5f + Saw(172f - t * 65f, t) * 0.35f + Noise(i) * 0.35f));
        Sfx("beast_egg_crack", 0.35f, (i, t) => Exp(t, 18f) * (Noise(i) * 0.5f * Exp(t, 40f) + Sin(820f, t) * 0.4f));
        Sfx("boss_telegraph_horn", 0.80f, (i, t) => Exp(t, 3.4f) * (Saw(130.8f, t) * 0.5f + Saw(196f, t) * 0.4f));
        Sfx("alert_waygate_pulse", 0.65f, (i, t) => Exp(t, 4.5f) * (Sin(330f + 165f * MathF.Sin(t * 14f), t) * 0.5f + Sin(660f, t) * 0.3f));
        Sfx("alert_eclipse_gong", 1.25f, (i, t) => Exp(t, 2.1f) * (Sin(98f, t) * 0.6f + Sin(196f, t) * 0.4f + Sin(311f, t) * 0.25f + Sin(466f, t) * 0.15f));

        // Titans, Naval, Skyships & Corsairs (6)
        Sfx("ship_cannon_boom", 0.55f, (i, t) => Exp(t, 7.5f) * (Sin(72f - t * 48f, t) * 0.72f + Noise(i) * 0.55f * Exp(t, 12f)));
        Sfx("sub_dive_sonar", 0.65f, (i, t) => Exp(t, 4.2f) * (Sin(980f, t) * 0.55f + Sin(1960f, t) * 0.2f * Exp(t, 9f)));
        Sfx("airship_steam_chug", 0.52f, (i, t) => MathF.Sin(MathF.PI * t / 0.52f) * (Noise(i) * 0.45f * MathF.Abs(MathF.Sin(t * 18f)) + Saw(86f, t) * 0.35f));
        Sfx("sea_mine_detonate", 0.75f, (i, t) => Exp(t, 5.5f) * (Noise(i) * 0.68f + Sin(58f - t * 40f, t) * 0.65f + Sin(145f, t) * 0.3f * Exp(t, 16f)));
        Sfx("corsair_horn", 0.85f, (i, t) => Exp(t, 3.0f) * (Saw(116.5f, t) * 0.5f + Saw(174.6f, t) * 0.42f + Sin(233f, t) * 0.2f));
        Sfx("titan_deploy_horn", 1.10f, (i, t) => Exp(t, 2.4f) * (Saw(82.4f, t) * 0.55f + Saw(123.5f, t) * 0.4f + Noise(i) * 0.25f * Exp(t, 8f)));

        // Dungeons, Waygates, Codex & World Secrets (10 SFX)
        Sfx("sfx_vault_gate_open", 0.90f, (i, t) => Exp(t, 3.2f) * (Noise(i) * 0.45f + Saw(68f + t * 22f, t) * 0.5f + Sin(110f, t) * 0.3f));
        Sfx("sfx_trap_trigger", 0.32f, (i, t) => Exp(t, 14f) * (Saw(310f - t * 420f, t) * 0.55f + Noise(i) * 0.45f * Exp(t, 30f)));
        Sfx("sfx_soul_bell_warn", 1.15f, (i, t) => Exp(t, 2.5f) * (Sin(392f, t) * 0.45f + Sin(784f, t) * 0.35f + Sin(1176f, t) * 0.25f));
        Sfx("sfx_brazier_heal", 0.70f, (i, t) => Exp(t, 4.2f) * (Sin(523.25f + t * 180f, t) * 0.45f + Sin(784f, t) * 0.35f));
        Sfx("sfx_cache_unlock", 0.55f, (i, t) => Exp(t, 6.0f) * (Sin(659f, t) * 0.4f + Sin(988f, t) * 0.35f * (t > 0.1f ? 1f : 0f) + Sin(1318f, t) * 0.3f * (t > 0.2f ? 1f : 0f)));
        Sfx("sfx_warden_horn", 1.05f, (i, t) => Exp(t, 2.6f) * (Saw(92.5f, t) * 0.55f + Saw(138.6f, t) * 0.45f + Noise(i) * 0.2f));
        Sfx("sfx_recall_chime", 0.95f, (i, t) => Exp(t, 3.0f) * (Sin(440f + t * 320f, t) * 0.45f + Sin(880f, t) * 0.35f + Sin(1320f, t) * 0.2f));
        Sfx("waygate_channel_hum", 1.20f, (i, t) => MathF.Sin(MathF.PI * t / 1.20f) * (Sin(220f + t * 140f, t) * 0.45f + Sin(440f + 25f * MathF.Sin(t * 16f), t) * 0.35f));
        Sfx("codex_tablet_chime", 0.85f, (i, t) => Exp(t, 3.5f) * (Sin(587.33f, t) * 0.42f + Sin(880f, t) * 0.35f + Sin(1174.66f, t) * 0.25f));
        Sfx("sanctum_seal_open", 1.10f, (i, t) => Exp(t, 2.4f) * (Saw(146.8f, t) * 0.35f + Sin(293.6f + t * 220f, t) * 0.45f + Noise(i) * 0.25f * Exp(t, 10f)));

        // Imperial Laws, Tribunals, Council & Seasons/Cataclysms/Terraforming (9 SFX)
        Sfx("law_seal_stamp", 0.42f, (i, t) => Exp(t, 11f) * (Sin(112f - t * 90f, t) * 0.65f + Noise(i) * 0.35f * Exp(t, 28f)));
        Sfx("tribunal_gavel", 0.48f, (i, t) => Exp(t, 9f) * (Sin(180f - t * 140f, t) * 0.55f + Tri(360f, t) * 0.25f + Noise(i) * 0.3f * Exp(t, 35f)));
        Sfx("council_chime", 1.05f, (i, t) => Exp(t, 2.8f) * (Sin(523.25f, t) * 0.4f + Sin(783.99f, t) * 0.35f + Sin(1046.5f, t) * 0.25f));
        Sfx("edict_unrest_bell", 0.90f, (i, t) => Exp(t, 3.0f) * (Saw(233.1f, t) * 0.38f + Sin(311.1f, t) * 0.42f + Noise(i) * 0.15f));
        Sfx("env_ice_crack_warn", 0.72f, (i, t) => Exp(t, 5.5f) * (Noise(i) * 0.55f * (0.4f + 0.6f * MathF.Abs(MathF.Sin(t * 28f))) + Sin(1380f - t * 620f, t) * 0.35f));
        Sfx("env_ice_break_splash", 0.85f, (i, t) => Exp(t, 4.2f) * (Noise(i) * 0.68f + Sin(92f - t * 48f, t) * 0.55f + Sin(920f, t) * 0.25f * Exp(t, 18f)));
        Sfx("env_dam_flood_roar", 1.40f, (i, t) => MathF.Sin(MathF.PI * t / 1.40f) * (Noise(i) * 0.65f + Saw(58f + 16f * MathF.Sin(t * 9f), t) * 0.42f));
        Sfx("env_quake_rumble", 1.25f, (i, t) => Exp(t, 2.2f) * (Noise(i) * 0.55f + Sin(46f + 12f * MathF.Sin(t * 14f), t) * 0.72f));
        Sfx("env_winter_wind_loop", 1.50f, (i, t) => MathF.Sin(MathF.PI * t / 1.50f) * (Noise(i) - Noise(i - 2)) * (0.35f + 0.25f * MathF.Sin(t * 4.5f)));

        // Session #14: Arcane War-Forge, Mercenary Guilds & Nemesis, Trade & Smuggling (11 CC0 SFX)
        Sfx("forge_anvil_clang", 0.52f, (i, t) => Exp(t, 8.5f) * (Sin(880f, t) * 0.45f + Sin(1320f, t) * 0.35f + Sin(2140f, t) * 0.25f + Noise(i) * 0.3f * Exp(t, 32f)));
        Sfx("forge_blueprint_stamp", 0.34f, (i, t) => Exp(t, 14f) * (Sin(240f - t * 140f, t) * 0.55f + Tri(640f, t) * 0.25f + Noise(i) * 0.35f * Exp(t, 38f)));
        Sfx("forge_reverse_scan", 0.72f, (i, t) => Exp(t, 4.0f) * (Sin(520f + t * 620f, t) * 0.45f + Sin(1040f + 80f * MathF.Sin(t * 28f), t) * 0.35f));
        Sfx("forge_overheat_hiss", 0.58f, (i, t) => Exp(t, 5.2f) * (Noise(i) * 0.65f + Sin(310f - t * 180f, t) * 0.25f));
        Sfx("merc_contract_horn", 0.88f, (i, t) => Exp(t, 3.0f) * (Saw(146.8f, t) * 0.48f + Saw(220f, t) * 0.42f + Sin(293.6f, t) * 0.25f));
        Sfx("bounty_poster_pin", 0.26f, (i, t) => Exp(t, 20f) * (Noise(i) * 0.45f * Exp(t, 45f) + Sin(340f - t * 240f, t) * 0.55f));
        Sfx("nemesis_taunt_roar", 0.92f, (i, t) => Exp(t, 2.8f) * (Saw(98f - t * 30f, t) * 0.55f + Saw(147f - t * 42f, t) * 0.38f + Noise(i) * 0.3f));
        Sfx("nemesis_execute_clang", 0.62f, (i, t) => Exp(t, 6.5f) * (Sin(1180f, t) * 0.4f + Sin(1760f, t) * 0.3f + Noise(i) * 0.45f * Exp(t, 25f)));
        Sfx("trade_coin_tally", 0.42f, (i, t) => Exp(t, 9.5f) * (Sin(1568f, t) * 0.4f + Sin(2093f, t) * 0.35f * (t > 0.08f ? 1f : 0f) + Sin(2637f, t) * 0.3f * (t > 0.16f ? 1f : 0f)));
        Sfx("trade_market_bell", 0.78f, (i, t) => Exp(t, 3.8f) * (Sin(784f, t) * 0.45f + Sin(1174.7f, t) * 0.35f + Sin(1568f, t) * 0.25f));
        Sfx("smuggle_crate_latch", 0.28f, (i, t) => Exp(t, 16f) * (Sin(210f - t * 120f, t) * 0.55f + Noise(i) * 0.3f * Exp(t, 40f)));

        // Session #15: Officer Academy, War Expeditions, Aether Gauntlet, Monuments & Chronicle (6 CC0 SFX)
        Sfx("officer_promote_fanfare", 0.95f, (i, t) => Exp(t, 2.8f) * (Saw(261.6f, t) * 0.4f + Saw(392f, t) * 0.38f * (t > 0.14f ? 1f : 0f) + Sin(523.25f, t) * 0.4f * (t > 0.28f ? 1f : 0f) + Noise(i) * 0.2f * Exp(t, 24f)));
        Sfx("academy_quill_seal", 0.36f, (i, t) => Exp(t, 13f) * (Sin(420f - t * 240f, t) * 0.5f + Noise(i) * 0.4f * Exp(t, 35f)));
        Sfx("expedition_horn_depart", 0.90f, (i, t) => Exp(t, 2.9f) * (Saw(130.8f, t) * 0.52f + Saw(196f, t) * 0.42f + Sin(261.6f, t) * 0.22f));
        Sfx("gauntlet_node_clear", 0.85f, (i, t) => Exp(t, 3.4f) * (Sin(523.25f, t) * 0.4f + Sin(659.25f, t) * 0.35f * (t > 0.1f ? 1f : 0f) + Sin(783.99f, t) * 0.35f * (t > 0.2f ? 1f : 0f) + Sin(1046.5f, t) * 0.3f * (t > 0.3f ? 1f : 0f)));
        Sfx("monument_erect_horn", 1.15f, (i, t) => Exp(t, 2.3f) * (Saw(98f, t) * 0.52f + Saw(146.8f, t) * 0.42f + Sin(293.6f, t) * 0.28f + Noise(i) * 0.2f * Exp(t, 10f)));
        Sfx("chronicle_page_turn", 0.32f, (i, t) => MathF.Sin(MathF.PI * t / 0.32f) * (Noise(i) - Noise(i - 1)) * 0.55f);

        // --- 5 Dynamic Music Buckets (10 CC0 Tracks covering 4 Eras + Festival + Battle + Eclipse, -16 LUFS) ---
        void Music(string bucket, string fileName, int seed, float bpm, int[] scaleHz, bool drums, bool brass, bool dark)
        {
            string bDir = Path.Combine(musicDir, bucket);
            Directory.CreateDirectory(bDir);
            string wav = Path.Combine(tmpDir, fileName + ".wav");
            string ogg = Path.Combine(bDir, fileName + ".ogg");
            float[] buf = RenderMusicLoop(24.0f, seed, bpm, scaleHz, drums, brass, dark);
            WriteWav(wav, buf);
            RunFfmpeg(wav, ogg, isMusic: true);
            count++;
        }

        Music("tribal_peace", "hearth_of_windmills", 101, 92f, new[] { 220, 261, 293, 329, 392, 440, 523 }, drums: false, brass: false, dark: false);
        Music("tribal_peace", "dawn_over_oak_tents", 102, 86f, new[] { 196, 246, 293, 329, 392, 493 }, drums: false, brass: false, dark: false);

        Music("kingdom_buildup", "era2_guild_banners", 201, 106f, new[] { 220, 246, 261, 329, 392, 440, 523 }, drums: true, brass: false, dark: false);
        Music("kingdom_buildup", "era3_runic_forges", 202, 112f, new[] { 246, 293, 329, 369, 440, 493, 587 }, drums: true, brass: true, dark: false);
        Music("kingdom_buildup", "era4_magitech_spires", 203, 118f, new[] { 261, 293, 349, 392, 440, 523, 587 }, drums: true, brass: true, dark: false);

        Music("village_festival", "lantern_square_waltz", 301, 128f, new[] { 293, 329, 369, 440, 493, 587, 659 }, drums: true, brass: false, dark: false);

        Music("battle_intensity", "iron_vanguard_charge", 401, 138f, new[] { 146, 174, 196, 220, 261, 293, 349 }, drums: true, brass: true, dark: true);
        Music("battle_intensity", "siege_of_sundered_reach", 402, 144f, new[] { 164, 196, 220, 246, 293, 329, 392 }, drums: true, brass: true, dark: true);

        Music("eclipse_calamity", "crimson_eclipse_omen", 501, 88f, new[] { 110, 123, 130, 164, 174, 220, 246 }, drums: true, brass: false, dark: true);
        Music("eclipse_calamity", "vael_nyx_awakening", 502, 126f, new[] { 110, 130, 146, 164, 196, 220, 261 }, drums: true, brass: true, dark: true);
        Music("dungeon_delve", "bgm_dungeon_tense", 601, 96f, new[] { 130, 146, 155, 196, 207, 261, 293 }, drums: true, brass: false, dark: true);

        try { Directory.Delete(tmpDir, true); } catch { }
        Console.WriteLine($"[AUDIO_GEN_OK] generated={count} normalized OGG files in {outRoot}");
        return 0;
    }

    private static float[] RenderMono(float durSec, Func<int, float, float> fn)
    {
        int n = Math.Max(64, (int)(durSec * SampleRate));
        float[] buf = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float fadeOut = i > n - 441 ? (n - i) / 441f : 1f;
            buf[i] = Math.Clamp(fn(i, t) * fadeOut, -0.95f, 0.95f);
        }
        return buf;
    }

    private static float[] RenderMusicLoop(float durSec, int seed, float bpm, int[] scaleHz, bool drums, bool brass, bool dark)
    {
        int n = (int)(durSec * SampleRate);
        float[] buf = new float[n];
        float beatSec = 60f / bpm;
        float barSec = beatSec * 4f;
        uint rng = (uint)seed * 2654435761u + 17u;

        int totalSteps = (int)(durSec / (beatSec * 0.5f));
        int[] melNotes = new int[Math.Max(1, totalSteps)];
        for (int s = 0; s < melNotes.Length; s++)
        {
            rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
            melNotes[s] = scaleHz[rng % (uint)scaleHz.Length];
        }

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            int step = Math.Min(melNotes.Length - 1, (int)(t / (beatSec * 0.5f)));
            float stepT = t - step * (beatSec * 0.5f);
            float barT = t % barSec;
            float beatT = t % beatSec;

            // Warm pad chord
            float root = scaleHz[0] * 0.5f;
            float fifth = root * 1.5f;
            float third = root * (dark ? 1.1892f : 1.2599f);
            float pad = (Sin(root, t) * 0.45f + Sin(third, t) * 0.28f + Sin(fifth, t) * 0.30f) * 0.42f;

            // Melodic voice (wooden flute / harp pluck / brass lead)
            float melHz = melNotes[step];
            float melEnv = Exp(stepT, brass ? 4.5f : 6.0f) * MathF.Min(1f, stepT * 35f);
            float mel = brass
                ? (Saw(melHz, t) * 0.5f + Sin(melHz * 2f, t) * 0.25f) * melEnv * 0.32f
                : (Sin(melHz, t) * 0.65f + Tri(melHz * 2f, t) * 0.2f) * melEnv * 0.35f;

            // Bass pulse on quarter/half beats
            float bassEnv = Exp(beatT, 5.5f);
            float bassHz = (barT < barSec * 0.5f) ? root : root * 0.75f;
            float bass = Sin(bassHz, t) * bassEnv * 0.32f;

            // Optional war drums / tambourine
            float perc = 0f;
            if (drums)
            {
                float kickEnv = Exp(beatT, 18f);
                perc += Sin(68f - beatT * 110f, beatT) * kickEnv * 0.36f;
                if (((int)(t / beatSec) & 1) == 1)
                    perc += Noise(i) * Exp(beatT, 34f) * 0.16f;
            }

            float seam = 1f;
            if (t < 0.04f) seam = t / 0.04f;
            else if (t > durSec - 0.04f) seam = (durSec - t) / 0.04f;

            buf[i] = Math.Clamp((pad + mel + bass + perc) * seam, -0.95f, 0.95f);
        }
        return buf;
    }

    private static float Sin(float hz, float t) => MathF.Sin(2f * MathF.PI * hz * t);
    private static float Tri(float hz, float t) => 2f * MathF.Abs(2f * (t * hz - MathF.Floor(t * hz + 0.5f))) - 1f;
    private static float Saw(float hz, float t) => 2f * (t * hz - MathF.Floor(t * hz + 0.5f));
    private static float Exp(float t, float k) => MathF.Exp(-k * MathF.Max(0f, t));
    private static float Noise(int i)
    {
        uint x = (uint)i * 747796405u + 2891336453u;
        x = ((x >> (int)((x >> 28) + 4)) ^ x) * 277803737u;
        x = (x >> 22) ^ x;
        return (x / (float)uint.MaxValue) * 2f - 1f;
    }

    private static void WriteWav(string path, float[] samples)
    {
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        int byteCount = samples.Length * 2;
        bw.Write("RIFF"u8);
        bw.Write(36 + byteCount);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(SampleRate);
        bw.Write(SampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(byteCount);
        for (int i = 0; i < samples.Length; i++)
            bw.Write((short)Math.Clamp((int)(samples[i] * 32767f), -32767, 32767));
    }

    private static void RunFfmpeg(string inWav, string outOgg, bool isMusic)
    {
        string targetLufs = isMusic ? "-16" : "-14";
        var psi = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            Arguments = $"-y -v error -i \"{inWav}\" -ar 44100 -ac 1 -af \"loudnorm=I={targetLufs}:TP=-1.5:LRA=11\" -c:a libvorbis -q:a 5 \"{outOgg}\"",
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch ffmpeg");
        string err = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"ffmpeg failed ({proc.ExitCode}): {err}");
    }
}
