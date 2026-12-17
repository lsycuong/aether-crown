using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AetherCrown.Audio;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase5Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 5 Tests: Multi-Turret, Submarine Dive/Stealth, Lead Targeting, Missile Accel, Defense & Audio ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);

        // Register synthetic unit fixtures for Sub stealth/dive, LaserDefence & AntiNuke mechanics
        RwUnitDef subDef = reg.RegisterSyntheticUnit(
            "[core]\nname: attackSubmarine\nprice: 600\nmaxHp: 350\nradius: 12\n[attack]\ncanAttack: false\n[movement]\nmovementType: WATER\nmoveSpeed: 1.0\ntargetHeight: -10");
        RwUnitDef mShipDef = reg.RegisterSyntheticUnit(
            "[core]\nname: syn_hunter_ship\nprice: 650\nmaxHp: 450\nradius: 14\n[attack]\ncanAttack: true\ncanAttackUnderwaterUnits: true\ncanAttackLandUnits: true\nmaxAttackRange: 250\nshootDelay: 1.0s\n[turret_1]\nx: 0\ny: 0\nprojectile: torpedo1\n[projectile_torpedo1]\ndirectDamage: 80\nspeed: 8\nlife: 3s\n[movement]\nmovementType: WATER\nmoveSpeed: 1.2");
        RwUnitDef laserSynDef = reg.RegisterSyntheticUnit(
            "[core]\nname: laserDefence\nisBuilding: true\nprice: 1200\nmaxHp: 600\nenergyMax: 100\nenergyRegen: 0.5\nnanoRange: 140\n[attack]\ncanAttack: false\n[movement]\nmovementType: BUILDING");
        RwUnitDef antiNukeSynDef = reg.RegisterSyntheticUnit(
            "[core]\nname: AntiNukeLaucher\nisBuilding: true\nprice: 3000\nmaxHp: 1200\n[attack]\ncanAttack: false\n[movement]\nmovementType: BUILDING");
        RwUnitDef nukeSynDef = reg.RegisterSyntheticUnit(
            "[core]\nname: NukeLaucher\nisBuilding: true\nprice: 5000\nmaxHp: 1500\n[attack]\ncanAttack: false\n[movement]\nmovementType: BUILDING");

        int rawSfx = vfs.EnumerateFiles("assets/audio/sfx", ".ogg").Count();
        int musicTracks = vfs.EnumerateFiles("assets/audio/music", ".ogg").Count();
        Console.WriteLine($"[AUDIO_ASSETS] assets/audio/sfx OGG={rawSfx}, assets/audio/music OGG={musicTracks}");
        if (rawSfx < 36 || musicTracks < 10)
        {
            Console.Error.WriteLine($"[FAIL] Missing cleanroom CC0 audio files: sfx={rawSfx}, music={musicTracks}");
            return 1;
        }

        var map = TestCompatMap.Create20TeamMap();
        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 50000, maxScorchMarks: 10);

        const float dt = 1f / 30f;

        // 1. Multi-turret independence, IdleSpin, Recoil & Astral Leviathan kill test
        RwUnitDef levDef = reg.GetUnit("astralLeviathan")!;
        RwUnitDef heavyTankDef = reg.GetUnit("hum_arbalest")!;
        RwUnitDef bomberDef = reg.GetUnit("hum_skyclipper")!;
        UnitHandle lev = sim.Economy.SpawnFromDef(sim, levDef, 500f, 500f, teamId: 0, builtInstant: true);
        UnitHandle airTarget = sim.Economy.SpawnFromDef(sim, bomberDef, 500f, 320f, teamId: 1, builtInstant: true);
        UnitHandle eastTank = sim.Economy.SpawnFromDef(sim, heavyTankDef, 680f, 500f, teamId: 1, builtInstant: true);

        int coreIdx = levDef.Turrets.FindIndex(t => t.Name.Equals("core", StringComparison.OrdinalIgnoreCase));
        int ringIdx = levDef.Turrets.FindIndex(t => t.Name.Equals("ring", StringComparison.OrdinalIgnoreCase));
        int arc2Idx = levDef.Turrets.FindIndex(t => t.Name.Equals("arc2", StringComparison.OrdinalIgnoreCase));
        float initialRingAngle = 0f;
        for (int t = 0; t < 45; t++)
        {
            sim.Step(dt);
            if (t == 1) initialRingAngle = sim.Combat.TurretHeadings[lev.Index * CombatSystem.MaxTurretsPerUnit + ringIdx];
        }
        float ringAngleAfter = sim.Combat.TurretHeadings[lev.Index * CombatSystem.MaxTurretsPerUnit + ringIdx];
        if (MathF.Abs(ringAngleAfter - initialRingAngle) < 0.25f)
        {
            Console.Error.WriteLine($"[FAIL] Astral Leviathan turret_ring idleSpin did not rotate (delta={ringAngleAfter - initialRingAngle})");
            return 1;
        }
        float coreAng = sim.Combat.TurretHeadings[lev.Index * CombatSystem.MaxTurretsPerUnit + coreIdx];
        float arc2Ang = sim.Combat.TurretHeadings[lev.Index * CombatSystem.MaxTurretsPerUnit + arc2Idx];
        float turretDivergence = MathF.Abs(MathF.Atan2(MathF.Sin(coreAng - arc2Ang), MathF.Cos(coreAng - arc2Ang)));
        if (turretDivergence < 0.35f)
        {
            Console.Error.WriteLine($"[FAIL] Multi-turrets did not aim independently (core={coreAng:F2}, arc2={arc2Ang:F2})");
            return 1;
        }
        for (int t = 0; t < 300 && (sim.Store.IsAlive(airTarget) || sim.Store.IsAlive(eastTank)); t++)
            sim.Step(dt);
        if (sim.Store.IsAlive(airTarget) || sim.Store.IsAlive(eastTank))
        {
            Console.Error.WriteLine($"[FAIL] Astral Leviathan failed to destroy split ground+air targets (airAlive={sim.Store.IsAlive(airTarget)}, tankAlive={sim.Store.IsAlive(eastTank)}, airHp={(sim.Store.IsAlive(airTarget) ? sim.Store.Hp[airTarget.Index] : 0f)})");
            return 1;
        }

        // Batch 6 tanks verification
        sim.Initialize(map, reg, startingCredits: 50000, maxScorchMarks: 10);
        lev = sim.Economy.SpawnFromDef(sim, levDef, 500f, 500f, teamId: 0, builtInstant: true);
        for (int i = 0; i < 6; i++)
            sim.Economy.SpawnFromDef(sim, heavyTankDef, 650f + (i % 3) * 24f, 480f + (i / 3) * 24f, teamId: 1, builtInstant: true);
        for (int t = 0; t < 210; t++) sim.Step(dt);
        if (sim.Combat.KillCount < 6)
        {
            Console.Error.WriteLine($"[FAIL] Astral Leviathan failed to eliminate 6 heavy tanks (kills={sim.Combat.KillCount})");
            return 1;
        }

        // 2. Submarine Stealth/Dive/Surface & Anti-Submarine Torpedoes
        sim.Initialize(map, reg, startingCredits: 50000, maxScorchMarks: 10);
        // Find a water tile near center
        float waterX = 500f, waterY = 500f;
        for (int y = 0; y < map.Height; y++)
        {
            for (int x = 0; x < map.Width; x++)
            {
                if ((map.GetTerrainFlags(x, y) & (TileTerrainFlags.Water | TileTerrainFlags.DeepWater)) != 0)
                {
                    waterX = (x + 0.5f) * map.TileWidth;
                    waterY = (y + 0.5f) * map.TileHeight;
                    goto FoundWater;
                }
            }
        }
        FoundWater:
        UnitHandle sub = sim.Economy.SpawnFromDef(sim, subDef, waterX, waterY, teamId: 0, builtInstant: true);
        sim.Combat.SetSubmarineSubmerged(sim.Store, sub, submerged: true);
        UnitHandle blindTank = sim.Economy.SpawnFromDef(sim, heavyTankDef, waterX + 100f, waterY, teamId: 1, builtInstant: true);
        float subInitHp = sim.Store.Hp[sub.Index];
        for (int t = 0; t < 60; t++) sim.Step(dt);
        if (sim.Store.Hp[sub.Index] < subInitHp || sim.Store.TargetSlot[blindTank.Index] == sub.Index)
        {
            Console.Error.WriteLine($"[FAIL] Submerged attackSubmarine was targeted/damaged by heavyTank (hp={sim.Store.Hp[sub.Index]}/{subInitHp})");
            return 1;
        }

        // MissileShip (anti-sub) CAN target & hit submerged submarine
        UnitHandle hunterShip = sim.Economy.SpawnFromDef(sim, mShipDef, waterX + 140f, waterY, teamId: 1, builtInstant: true);
        for (int t = 0; t < 90; t++) sim.Step(dt);
        if (sim.Store.Hp[sub.Index] >= subInitHp)
        {
            Console.Error.WriteLine("[FAIL] missileShip failed to hit submerged attackSubmarine");
            return 1;
        }

        // Surface submarine -> now heavyTank CAN acquire & damage it
        sim.Store.Hp[sub.Index] = subInitHp;
        sim.Combat.SetSubmarineSubmerged(sim.Store, sub, submerged: false);
        for (int t = 0; t < 120; t++) sim.Step(dt);
        if (sim.Store.Height[sub.Index] <= -1.0f || sim.Store.Hp[sub.Index] >= subInitHp)
        {
            Console.Error.WriteLine($"[FAIL] Surfaced submarine check failed (height={sim.Store.Height[sub.Index]}, hp={sim.Store.Hp[sub.Index]}/{subInitHp})");
            return 1;
        }

        // 3. Lead Targeting + Projectile Speed Acceleration
        CombatSystem.ComputeLeadPoint(0f, 0f, 200f, 0f, 0f, 120f, 400f, 3f, out float leadX, out float leadY);
        if (leadY <= 30f || MathF.Abs(leadX - 200f) > 0.1f)
        {
            Console.Error.WriteLine($"[FAIL] Lead targeting math incorrect (lead=({leadX:F1},{leadY:F1}))");
            return 1;
        }
        int torpSlot = sim.Combat.Projectiles.Spawn(
            -1, 0, ProjectileKind.Torpedo, 100f, 100f, 800f, 100f, -1, 0u,
            speedPxPerSec: 12f, maxLifeSec: 4f, directDamage: 50f, areaDamage: 0f, areaRadius: 0f,
            targetSpeedPxPerSec: 120f, targetSpeedAccelPxPerSec2: 180f);
        sim.Step(dt);
        sim.Step(dt);
        if (sim.Combat.Projectiles.Speed[torpSlot] <= 15f)
        {
            Console.Error.WriteLine($"[FAIL] Torpedo acceleration failed (speed={sim.Combat.Projectiles.Speed[torpSlot]})");
            return 1;
        }

        // 4. LaserDefence intercepts normal shot, ignores torpedo (deflectionPower=-1), AntiNuke intercepts Nuke
        sim.Initialize(map, reg, startingCredits: 50000, maxScorchMarks: 10);
        UnitHandle laserDef = sim.Economy.SpawnFromDef(sim, laserSynDef, 400f, 400f, teamId: 0, builtInstant: true);
        sim.Combat.Projectiles.Spawn(-1, teamId: 1, ProjectileKind.Ballistic, 420f, 400f, 600f, 400f, -1, 0u, 120f, 5f, 50f, 0f, 0f);
        int torpRes = sim.Combat.Projectiles.Spawn(-1, teamId: 1, ProjectileKind.Torpedo, 420f, 410f, 600f, 410f, -1, 0u, 90f, 5f, 50f, 0f, 0f, deflectionPower: -1f);
        sim.Step(dt);
        if (sim.Combat.InterceptedByLaserCount != 1 || !sim.Combat.Projectiles.Active[torpRes])
        {
            Console.Error.WriteLine($"[FAIL] LaserDefence intercept mismatch (intercepted={sim.Combat.InterceptedByLaserCount}, torpActive={sim.Combat.Projectiles.Active[torpRes]})");
            return 1;
        }

        UnitHandle antiNuke = sim.Economy.SpawnFromDef(sim, antiNukeSynDef, 800f, 800f, teamId: 0, builtInstant: true);
        UnitHandle nukeSilo = sim.Economy.SpawnFromDef(sim, nukeSynDef, 1600f, 800f, teamId: 1, builtInstant: true);
        sim.Store.Ammo[nukeSilo.Index] = 2;
        if (!sim.Combat.TryQueueAntiNukeAmmo(sim, antiNuke))
        {
            Console.Error.WriteLine("[FAIL] Failed to queue AntiNuke ammo");
            return 1;
        }
        sim.Combat.LaunchNuke(sim, nukeSilo, 820f, 800f);
        for (int t = 0; t < 200 && sim.Combat.InterceptedNukesCount == 0; t++)
            sim.Step(dt);
        if (sim.Combat.InterceptedNukesCount < 1)
        {
            Console.Error.WriteLine("[FAIL] AntiNukeLaucher failed to intercept enemy nuke");
            return 1;
        }

        // 5. MaxScorchMarks cap respected
        for (int k = 0; k < 25; k++)
            sim.Combat.Projectiles.Spawn(-1, 1, ProjectileKind.Ballistic, 300f, 300f, 305f, 300f, -1, 0u, 300f, 1f, 5f, 5f, 20f);
        for (int t = 0; t < 20; t++) sim.Step(dt);
        if (sim.Combat.ScorchMarks.Count > 10)
        {
            Console.Error.WriteLine($"[FAIL] ScorchMarks exceeded maxScorchMarks=10 (got {sim.Combat.ScorchMarks.Count})");
            return 1;
        }

        // 6. ShockwaveDisplacement on Nuke, UnderAttack escalation, 4-channel Audio & Dynamic Music (starting -> buildup -> attacked -> buildup)
        sim.Combat.RecentVfx.Clear();
        sim.TriggerSandboxNuke(600f, 600f, sourceTeamId: 1);
        if (!sim.Combat.RecentVfx.Any(v => v.Kind == VfxKind.ShockwaveDisplacement && v.Radius >= 200f))
        {
            Console.Error.WriteLine("[FAIL] Nuke blast did not emit ShockwaveDisplacement VFX event");
            return 1;
        }

        sim.Initialize(map, reg, startingCredits: 50000, maxScorchMarks: 10);
        UnitHandle victim = sim.Economy.SpawnFromDef(sim, heavyTankDef, 400f, 400f, teamId: 0, builtInstant: true);
        sim.Combat.Projectiles.Spawn(-1, teamId: 1, ProjectileKind.Ballistic, 395f, 400f, 400f, 400f, victim.Index, sim.Store.Gen[victim.Index], 300f, 1f, 50f, 0f, 0f);
        for (int t = 0; t < 6; t++) sim.Step(dt);
        if (!sim.Combat.IsTeamUnderAttack(0, sim.TickNumber))
        {
            Console.Error.WriteLine("[FAIL] CombatSystem.IsTeamUnderAttack did not register enemy hit on team 0");
            return 1;
        }

        var defaults = new RwGameSettings();
        if (defaults.MasterVolume <= 0f || defaults.GameVolume <= 0f || defaults.InterfaceVolume <= 0f || defaults.MusicVolume <= 0f)
        {
            Console.Error.WriteLine("[FAIL] RwGameSettings default 4-channel audio volumes invalid");
            return 1;
        }
        var loadedSettings = RwGameSettings.Load(vfs);
        if (loadedSettings.MasterVolume < 0f || loadedSettings.MasterVolume > 1f ||
            loadedSettings.GameVolume < 0f || loadedSettings.GameVolume > 1f ||
            loadedSettings.InterfaceVolume < 0f || loadedSettings.InterfaceVolume > 1f ||
            loadedSettings.MusicVolume < 0f || loadedSettings.MusicVolume > 1f)
        {
            Console.Error.WriteLine("[FAIL] RwGameSettings.Load 4-channel audio volumes out of range");
            return 1;
        }
        string tmpPrefsDir = Path.Combine(Path.GetTempPath(), $"rw_prefs_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpPrefsDir);
        try
        {
            AcUserPaths.SetOverrideRoot(tmpPrefsDir);
            new RwGameSettings { MasterVolume = 0.85f, GameVolume = 0.72f, InterfaceVolume = 0.45f, MusicVolume = 0.63f }.SaveToUserPaths();
            var rtSettings = RwGameSettings.Load(vfs);
            if (MathF.Abs(rtSettings.MasterVolume - 0.85f) > 0.01f ||
                MathF.Abs(rtSettings.GameVolume - 0.72f) > 0.01f ||
                MathF.Abs(rtSettings.InterfaceVolume - 0.45f) > 0.01f ||
                MathF.Abs(rtSettings.MusicVolume - 0.63f) > 0.01f)
            {
                Console.Error.WriteLine("[FAIL] RwGameSettings 4-channel save/load roundtrip mismatch");
                return 1;
            }
        }
        finally
        {
            AcUserPaths.ResetToDefault();
            try { Directory.Delete(tmpPrefsDir, recursive: true); } catch { }
        }

        var music = new RwMusicStateMachine();
        music.InitializeTracks(vfs.EnumerateFiles("assets/audio/music", ".ogg"));
        music.BeginMatch(seed: 42);
        if (music.CurrentPhase != RwMusicPhase.Starting ||
            music.StartingTracks.Count < 2 || music.BuildupTracks.Count < 3 ||
            music.AttackedTracks.Count < 2 || music.FestivalTracks.Count < 1 || music.EclipseTracks.Count < 2)
        {
            Console.Error.WriteLine($"[FAIL] Music 5-bucket split invalid: start={music.StartingTracks.Count}, build={music.BuildupTracks.Count}, atk={music.AttackedTracks.Count}, fest={music.FestivalTracks.Count}, eclipse={music.EclipseTracks.Count}");
            return 1;
        }
        // Finish starting track -> transitions to Buildup
        for (int s = 0; s < 65; s++) music.Step(1f, inMatch: true, combatIntensity: 0f, playerUnderAttack: false);
        if (music.CurrentPhase != RwMusicPhase.Buildup)
        {
            Console.Error.WriteLine($"[FAIL] Music did not transition Starting -> Buildup (phase={music.CurrentPhase})");
            return 1;
        }
        // Player under attack -> crossfade to Attacked
        music.Step(0.1f, inMatch: true, combatIntensity: 2.0f, playerUnderAttack: true);
        if (music.CurrentPhase != RwMusicPhase.Attacked || !music.IsCrossfading)
        {
            Console.Error.WriteLine($"[FAIL] Music did not escalate Buildup -> Attacked with crossfade (phase={music.CurrentPhase}, xfade={music.IsCrossfading})");
            return 1;
        }
        // Calm sustained > 18s -> de-escalate back to Buildup
        for (int s = 0; s < 25; s++) music.Step(1f, inMatch: true, combatIntensity: 0f, playerUnderAttack: false);
        if (music.CurrentPhase != RwMusicPhase.Buildup)
        {
            Console.Error.WriteLine($"[FAIL] Music did not calm Attacked -> Buildup (phase={music.CurrentPhase})");
            return 1;
        }

        Console.WriteLine($"[PASS] Phase 5 verified: multi-turret divergence={turretDivergence:F2}rad, sub stealth/surface OK, lead+accel OK, laserIntercept=1, antiNukeIntercept={sim.Combat.InterceptedNukesCount}, scorchCap={sim.Combat.ScorchMarks.Count}/10, shockwave+4ch+dynamicMusic(start->buildup->attacked->buildup) OK, sfx={rawSfx}, music={musicTracks}.");
        return 0;
    }
}
