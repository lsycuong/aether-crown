using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.UI;

namespace AetherCrown.Tests;

internal static class Phase19ColonyAndBrandingTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 19 AETHER CROWN Branding, Vietnamese Fonts, Settlements, Convoys & Hybrid Citizen Sim Tests ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameData = Path.Combine(root, "game_data");

        // 1. Cleanroom Purge & Official AETHER CROWN Branding Audit
        string[] mustNotExist =
        {
            Path.Combine(gameData, "font"),
            Path.Combine(gameData, "res"),
            Path.Combine(gameData, "assets", "gui"),
            Path.Combine(gameData, "assets", "translations"),
            Path.Combine(gameData, "assets", "music"),
            Path.Combine(gameData, "assets", "commanders"),
            Path.Combine(gameData, "assets", "citizens", "citizen_chibi_atlas.png"),
            Path.Combine(gameData, "assets", "citizens", "citizen_chibi_manifest.json"),
            Path.Combine(gameData, "assets", "citizens", "citizen_bubbles_atlas.png"),
            Path.Combine(gameData, "assets", "rig_parts", "char_parts_atlas.png"),
            Path.Combine(gameData, "assets", "rig_parts", "race_forge_parts_atlas.png"),
            Path.Combine(gameData, "assets", "rig_parts", "weapons_tools_atlas.png"),
            Path.Combine(gameData, "assets", "ui", "aether_crown", "ui_officer_portrait_parts.png"),
            Path.Combine(gameData, "assets", "tilesets", "original_highlands"),
            Path.Combine(gameData, "assets", "units"),
            Path.Combine(gameData, "assets", "maps", "skirmish"),
            Path.Combine(gameData, "assets", "maps", "menu_background"),
            Path.Combine(gameData, "aether_settings.ini"),
            Path.Combine(gameData, "AetherAiConfig")
        };
        foreach (string p in mustNotExist)
        {
            if (Directory.Exists(p) || File.Exists(p))
            {
                Console.Error.WriteLine($"[FAIL] Legacy clone folder/file still exists: {p}");
                return 1901;
            }
        }

        string[] mustExist =
        {
            Path.Combine(root, "icon.png"),
            Path.Combine(root, "icon.ico"),
            Path.Combine(root, "THIRD_PARTY_NOTICES.txt"),
            Path.Combine(root, "docs", "ASSETS_CREDITS_AND_LICENSES.md"),
            Path.Combine(gameData, "assets", "ui", "aether_crown", "aether_crown_crest.png"),
            Path.Combine(gameData, "assets", "ui", "aether_crown", "cursor_pointer.png"),
            Path.Combine(gameData, "assets", "realm_pack", "characters", "char", "head", "2.png"),
            Path.Combine(gameData, "assets", "realm_pack", "characters", "char", "ui", "sk31.png"),
            Path.Combine(gameData, "assets", "rig_parts", "rig_parts_manifest.json"),
            Path.Combine(gameData, "assets", "settlements", "settlement_atlas.png"),
            Path.Combine(gameData, "assets", "settlements", "settlement_manifest.json")
        };
        foreach (string p in mustExist)
        {
            if (!File.Exists(p))
            {
                Console.Error.WriteLine($"[FAIL] Missing required AETHER CROWN asset: {p}");
                return 1902;
            }
        }

        string godotProj = File.ReadAllText(Path.Combine(root, "project.godot"));
        string exportCfg = File.ReadAllText(Path.Combine(root, "export_presets.cfg"));
        if (!godotProj.Contains("config/name=\"AETHER CROWN\"", StringComparison.Ordinal) ||
            !exportCfg.Contains("AetherCrown.exe", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("[FAIL] project.godot or export_presets.cfg missing official AETHER CROWN / AetherCrown.exe branding.");
            return 1903;
        }

        // 2. Verify Commercial SIL OFL 1.1 Vietnamese Fonts (0 missing diacritics!)
        string fontDir = Path.Combine(gameData, "assets", "fonts", "aether_crown");
        string[] vnFonts = { "Lora-Bold.ttf", "BeVietnamPro-Bold.ttf", "BeVietnamPro-Regular.ttf" };
        const string vnSample =
            "aáàảãạăắằẳẵặâấầẩẫậeéèẻẽẹêếềểễệiíìỉĩịoóòỏõọôốồổỗộơớờởỡợuúùủũụưứừửữựyýỳỷỹỵđ" +
            "AÁÀẢÃẠĂẮẰẲẴẶÂẤẦẨẪẬEÉÈẺẼẸÊẾỀỂỄỆIÍÌỈĨỊOÓÒỎÕỌÔỐỒỔỖỘƠỚỜỞỠỢUÚÙỦŨỤƯỨỪỬỮỰYÝỲỶỸỴĐ";
        foreach (string fontName in vnFonts)
        {
            string fp = Path.Combine(fontDir, fontName);
            if (!File.Exists(fp))
            {
                Console.Error.WriteLine($"[FAIL] Missing font {fp}");
                return 1904;
            }
            HashSet<int> codepoints = ReadTrueTypeCodepoints(File.ReadAllBytes(fp));
            int missing = 0;
            foreach (char ch in vnSample)
            {
                if (!codepoints.Contains(ch)) missing++;
            }
            if (missing > 0)
            {
                Console.Error.WriteLine($"[FAIL] Font {fontName} missing {missing} Vietnamese UTF-8 glyphs!");
                return 1905;
            }
        }
        Console.WriteLine("[PASS] Branding, Cleanroom Purge & 100% Vietnamese UTF-8 SIL OFL 1.1 fonts verified.");

        // 3. Verify 8-Dir (5-Gen + FlipX) mapping
        ColonySimulationSystem.ComputeFacing5(0f, -1f, out byte dN, out byte fN);   // N -> 0, FlipX=0
        ColonySimulationSystem.ComputeFacing5(1f, 0f, out byte dE, out byte fE);    // E -> 2, FlipX=0
        ColonySimulationSystem.ComputeFacing5(-1f, 0f, out byte dW, out byte fW);   // W -> 2, FlipX=1
        ColonySimulationSystem.ComputeFacing5(-1f, -1f, out byte dNW, out byte fNW);// NW -> 1, FlipX=1
        if (dN != 0 || fN != 0 || dE != 2 || fE != 0 || dW != 2 || fW != 1 || dNW != 1 || fNW != 1)
        {
            Console.Error.WriteLine("[FAIL] 8-Dir (5-Gen + FlipX) facing quantization mismatch.");
            return 1906;
        }

        // 4. Verify Settlement T1 -> T2 -> T3 Upgrade & 4-Season Farming
        RwTmxMap map = OpenWorldGenerator.Generate(512, 512, 9191);
        using var sim = new SimWorld();
        sim.Initialize(map, null, startingCredits: 10000, fogEnabled: false);
        ColonySimulationSystem col = sim.Colony;

        int baseTx = map.Regions.Count > 0 ? map.Regions[0].CenterTileX : 256;
        int baseTy = map.Regions.Count > 0 ? map.Regions[0].CenterTileY : 256;
        float s0x = (baseTx - 8) * map.TileWidth;
        float s0y = baseTy * map.TileHeight;
        float s1x = s0x + 600f;
        float s1y = s0y;
        int s1tx = (int)(s1x / map.TileWidth);
        int s1ty = baseTy;
        int sid0 = col.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, s0x, s0y, baseTx - 8, baseTy, initialRations: 100f, initialAlloy: 2000f);
        int sid1 = col.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.FoundryHamlet, s1x, s1y, s1tx, s1ty, initialRations: 40f, initialAlloy: 300f);
        col.Settlements.AddBuilding(sid0, ColonyBuildingKind.Farm4Season, s0x - 80f, s0y, baseTx - 11, baseTy);

        if (!col.TryUpgradeSettlement(sim, sid0) || col.Settlements.Tier[sid0] != SettlementTier.MarketTownT2 ||
            !col.TryUpgradeSettlement(sim, sid0) || col.Settlements.Tier[sid0] != SettlementTier.CitadelT3)
        {
            Console.Error.WriteLine("[FAIL] Settlement T1 -> T2 -> T3 upgrade failed.");
            return 1907;
        }

        col.SeasonOverride = SeasonKind.Spring;
        float rBeforeSpring = col.Settlements.StockRations[sid0];
        for (int t = 0; t < 150; t++) sim.Step(1f / 30f);
        float springGain = col.Settlements.StockRations[sid0] - rBeforeSpring;

        col.SeasonOverride = SeasonKind.Winter;
        float rBeforeWinter = col.Settlements.StockRations[sid0];
        for (int t = 0; t < 150; t++) sim.Step(1f / 30f);
        float winterGain = col.Settlements.StockRations[sid0] - rBeforeWinter;
        if (springGain <= 2f || winterGain >= springGain)
        {
            Console.Error.WriteLine($"[FAIL] 4-Season farming mismatch: springGain={springGain:F2}, winterGain={winterGain:F2}");
            return 1908;
        }

        // 5. Verify Supply Convoy delivery, AutoReplace, and 2-losses Suspension + DSP_08
        int routeIdx = col.CreateSupplyRoute(0, sid0, sid1, ColonyResourceKind.Rations, autoReplace: true);
        float destRationsBefore = col.Settlements.StockRations[sid1];
        for (int t = 0; t < 450; t++) sim.Step(1f / 30f); // 15s -> 600px at 64px/s arrives cleanly
        if (col.Routes[routeIdx].TripsCompleted < 1 || col.Settlements.StockRations[sid1] <= destRationsBefore)
        {
            Console.Error.WriteLine($"[FAIL] Convoy failed delivery: trips={col.Routes[routeIdx].TripsCompleted}, dstRations={col.Settlements.StockRations[sid1]}");
            return 1909;
        }

        // Destroy convoy #1 -> auto-replaces after 30s
        col.DamageConvoy(routeIdx, 9999f);
        if (col.Routes[routeIdx].ConvoyAlive != 0 || (col.Routes[routeIdx].Flags & SupplyRouteFlags.Suspended) != 0)
        {
            Console.Error.WriteLine("[FAIL] First convoy destruction should schedule respawn, not suspend immediately.");
            return 1910;
        }
        for (int t = 0; t < 960; t++) sim.Step(1f / 30f); // 32s
        if (col.Routes[routeIdx].ConvoyAlive == 0)
        {
            Console.Error.WriteLine("[FAIL] Convoy AutoReplace did not respawn after 30s.");
            return 1911;
        }

        // Destroy convoy #2 within 180s window -> Route Suspended + DSP_08 pending
        col.DamageConvoy(routeIdx, 9999f);
        if ((col.Routes[routeIdx].Flags & SupplyRouteFlags.Suspended) == 0)
        {
            Console.Error.WriteLine("[FAIL] Second convoy loss in 180s should suspend route.");
            return 1912;
        }
        Span<PendingColonyDispatch> dBuf = stackalloc PendingColonyDispatch[16];
        int dCount = col.DrainPendingDispatches(dBuf);
        bool sawConvoyDispatch = false;
        for (int i = 0; i < dCount; i++)
            if (dBuf[i].Kind == PendingColonyDispatchKind.ConvoyThreatened) sawConvoyDispatch = true;
        if (!sawConvoyDispatch)
        {
            Console.Error.WriteLine("[FAIL] ConvoyThreatened (DSP_08) dispatch not emitted on route suspension.");
            return 1913;
        }
        col.ResumeSupplyRoute(routeIdx);

        // 6. Verify Hybrid Citizen Sim: Courtship/Birth (Age 0), Needs Recovery, Strike Refusal, Aging (0..100 -> Tombstone)
        col.SeasonOverride = SeasonKind.Spring;
        int bushIdx = col.Settlements.AddBuilding(sid1, ColonyBuildingKind.FlowerBush, s1x + 40f, s1y + 20f, s1tx + 2, s1ty + 1);
        col.Settlements.AddBuilding(sid1, ColonyBuildingKind.Tent, s1x - 20f, s1y + 40f, s1tx - 1, s1ty + 2);
        col.Settlements.AddBuilding(sid1, ColonyBuildingKind.Kitchen, s1x + 40f, s1y - 40f, s1tx + 2, s1ty - 2);
        col.Settlements.AddBuilding(sid1, ColonyBuildingKind.DanceFloor, s1x - 50f, s1y - 40f, s1tx - 2, s1ty - 2);
        col.Settlements.AddBuilding(sid1, ColonyBuildingKind.Cemetery, s1x - 60f, s1y + 60f, s1tx - 3, s1ty + 3);

        int mIdx = col.SpawnVisualCitizen(0, (ushort)sid1, CitizenGender.Male, 22, s1x + 10f, s1y + 5f, 1);
        int fIdx = col.SpawnVisualCitizen(0, (ushort)sid1, CitizenGender.Female, 20, s1x - 10f, s1y + 15f, 2);

        // Step up to 20s for courtship -> PickFlower -> GiftFlower -> TentHeart -> Birth Age 0
        bool sawTentHeart = false;
        for (int t = 0; t < 600; t++)
        {
            sim.Step(1f / 30f);
            if (col.VisualBirthCount > 0)
            {
                sawTentHeart = true;
                break;
            }
        }
        if (!sawTentHeart || col.VisualBirthCount < 1)
        {
            Console.Error.WriteLine($"[FAIL] Courtship/Birth did not spawn Age 0 child (births={col.VisualBirthCount}, bushDepleted={col.Settlements.Buildings[bushIdx].IsDepleted}).");
            return 1914;
        }

        // Verify newborn child is Age 0
        bool foundNewborn = false;
        for (int i = 0; i < col.VisualCitizenCount; i++)
        {
            if (col.Citizens[i].Alive != 0 && col.Citizens[i].HomeSettlementId == sid1 && col.Citizens[i].AgeYears == 0)
                foundNewborn = true;
        }
        if (!foundNewborn)
        {
            Console.Error.WriteLine("[FAIL] Newborn child does not have AgeYears == 0.");
            return 1915;
        }

        // Step 5 ticks so both parents exit TentHeart cleanly
        for (int t = 0; t < 5; t++) sim.Step(1f / 30f);

        // Verify Strike & Order Refusal when Winter / Supply Route cut, Hunger >= 95 & StockRations == 0
        col.SeasonOverride = SeasonKind.Winter;
        col.Routes[routeIdx].Active = 0;
        col.Settlements.StockRations[sid1] = 0f;
        col.Citizens[mIdx].Hunger = 97f;
        sim.Step(1f / 30f);
        if (col.Citizens[mIdx].State != CitizenState.Strike)
        {
            Console.Error.WriteLine($"[FAIL] Expected Strike state at Hunger=97 & Rations=0, got {col.Citizens[mIdx].State} (rations={col.Settlements.StockRations[sid1]})");
            return 1916;
        }
        if (col.TryCommandVisualCitizenMove(mIdx, 1700f, 1050f))
        {
            Console.Error.WriteLine("[FAIL] Striking citizen must refuse player move order!");
            return 1917;
        }

        // Recover from Strike after supplying rations + hunger drop
        col.Settlements.StockRations[sid1] = 200f;
        col.Citizens[mIdx].Hunger = 30f;
        col.Citizens[mIdx].Mood = 80f;
        sim.Step(1f / 30f);
        if (!col.TryCommandVisualCitizenMove(mIdx, 1700f, 1050f))
        {
            Console.Error.WriteLine("[FAIL] Recovered citizen should accept move order.");
            return 1918;
        }

        // Verify Aging 0 -> 12 (Adult) -> 70 (Elder) -> 90..100 (Death -> Tombstone)
        col.AgeTicksPerYear = 5f; // Accelerated aging clock for test
        col.Citizens[fIdx].AgeYears = 68;
        for (int t = 0; t < 20; t++) sim.Step(1f / 30f);
        if (col.Citizens[fIdx].AgeGroup != CitizenAgeGroup.Elder)
        {
            Console.Error.WriteLine($"[FAIL] Expected Elder at age >= 70, got age={col.Citizens[fIdx].AgeYears}, group={col.Citizens[fIdx].AgeGroup}");
            return 1919;
        }
        for (int t = 0; t < 250 && col.Citizens[fIdx].Alive != 0; t++)
            sim.Step(1f / 30f);
        if (col.Citizens[fIdx].Alive != 0 || col.Settlements.Cohorts[sid1].TombstoneCount < 1)
        {
            Console.Error.WriteLine($"[FAIL] Expected natural death at 90..100 + Tombstone (alive={col.Citizens[fIdx].Alive}, tombs={col.Settlements.Cohorts[sid1].TombstoneCount})");
            return 1920;
        }

        // 7. Zero-Allocation Hot Path Verification (100 Visual Citizens + 32 Cohort Settlements + 16 Convoys for 1800 ticks)
        col.Reset(7777);
        col.AgeTicksPerYear = 5400f;
        for (int s = 0; s < 32; s++)
        {
            int sid = col.Settlements.CreateSettlement((byte)(s & 1), SettlementTier.MarketTownT2, SettlementProfession.GranaryStead, 300f + s * 60f, 300f + (s % 4) * 120f, 15 + s * 3, 15);
            col.Settlements.AddBuilding(sid, ColonyBuildingKind.Farm4Season, 320f + s * 60f, 320f, 16 + s * 3, 16);
            col.Settlements.Cohorts[sid].AdultsCount = 20;
            col.Settlements.Cohorts[sid].MaleAdults = 10;
            col.Settlements.Cohorts[sid].FemaleAdults = 10;
            if (s > 0 && s <= 16)
                col.CreateSupplyRoute(0, s - 1, s, ColonyResourceKind.Rations, virtualLod: s > 4);
        }
        for (int c = 0; c < ColonySimulationSystem.MaxVisualCitizens; c++)
        {
            col.SpawnVisualCitizen(0, (ushort)(c % 4), (c & 1) == 0 ? CitizenGender.Male : CitizenGender.Female, (byte)(18 + (c % 50)), 320f + (c % 10) * 18f, 320f + (c / 10) * 18f, c);
        }

        // Warmup 10 ticks
        for (int t = 0; t < 10; t++) col.Step(sim, 1f / 30f);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        for (int t = 0; t < 1800; t++)
            col.Step(sim, 1f / 30f);
        double elapsedMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        long allocDelta = allocAfter - allocBefore;
        double avgMs = elapsedMs / 1800.0;

        if (allocDelta != 0 || avgMs > 0.50)
        {
            Console.Error.WriteLine($"[FAIL] Colony 0-alloc / perf budget failed: allocDelta={allocDelta}B, avgStep={avgMs:F4}ms");
            return 1921;
        }

        Console.WriteLine($"[PASS] Phase 19 verified: Branding/Purge/VN Fonts OK | T1->T3 & 4-Season Farming OK | Convoy & AutoReplace/Suspend OK | Hybrid Citizen Birth/Strike/Age0..100/Tombstone OK | 0-alloc ({allocDelta}B over 1800 ticks, {avgMs:F4}ms/tick).");
        return 0;
    }

    private static HashSet<int> ReadTrueTypeCodepoints(byte[] ttf)
    {
        var cps = new HashSet<int>();
        static ushort U16(byte[] b, int o) => (ushort)((b[o] << 8) | b[o + 1]);
        static uint U32(byte[] b, int o) => ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];

        int numTables = U16(ttf, 4);
        int cmapOffset = -1;
        for (int i = 0; i < numTables; i++)
        {
            int rec = 12 + i * 16;
            string tag = Encoding.ASCII.GetString(ttf, rec, 4);
            if (tag == "cmap")
            {
                cmapOffset = (int)U32(ttf, rec + 8);
                break;
            }
        }
        if (cmapOffset < 0) return cps;

        int numSub = U16(ttf, cmapOffset + 2);
        for (int s = 0; s < numSub; s++)
        {
            int subRec = cmapOffset + 4 + s * 8;
            int subOff = cmapOffset + (int)U32(ttf, subRec + 4);
            ushort fmt = U16(ttf, subOff);
            if (fmt == 4)
            {
                int segCount = U16(ttf, subOff + 6) / 2;
                int endOff = subOff + 14;
                int startOff = endOff + segCount * 2 + 2;
                for (int i = 0; i < segCount; i++)
                {
                    int endCode = U16(ttf, endOff + i * 2);
                    int startCode = U16(ttf, startOff + i * 2);
                    if (endCode == 0xFFFF && startCode == 0xFFFF) break;
                    for (int c = startCode; c <= endCode; c++)
                        cps.Add(c);
                }
            }
            else if (fmt == 12)
            {
                uint nGroups = U32(ttf, subOff + 12);
                for (int g = 0; g < nGroups; g++)
                {
                    int gOff = subOff + 16 + g * 12;
                    uint startChar = U32(ttf, gOff);
                    uint endChar = U32(ttf, gOff + 4);
                    for (uint c = startChar; c <= endChar && c <= 0xFFFF; c++)
                        cps.Add((int)c);
                }
            }
        }
        return cps;
    }
}
