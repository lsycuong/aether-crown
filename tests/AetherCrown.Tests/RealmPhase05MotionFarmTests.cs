using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.Tests;

internal static partial class RealmPhase05MotionFarmTests
{
    private const float TickDt = 1f / 30f;

    private sealed class TestAttackProbe : IActorAttackTrigger
    {
        public int UnitAttackCount;
        public int CitizenAttackCount;
        public int LastCitizenTargetSlot = -1;

        public void OnUnitAttackTriggered(SimWorld world, int unitSlot, int targetSlot, byte splashType, int skillIndex)
            => UnitAttackCount++;

        public void OnCitizenAttackTriggered(SimWorld world, int citizenIdx, int targetUnitSlot, byte splashType, int skillIndex)
        {
            CitizenAttackCount++;
            LastCitizenTargetSlot = targetUnitSlot;
        }
    }

    public static int Run()
    {
        Console.WriteLine("=== Phase Realm-05 Tests (1:1 Actor Motion, 20Hz FSM, Mount, Pet, JumpZ, Citizen Farm/Hunt AI, 0-Alloc) ===");
        var sw = Stopwatch.StartNew();

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);

        if (RuntimeHelpers.IsReferenceOrContainsReferences<ActorMotionState>())
        {
            Console.Error.WriteLine("[FAIL] Realm-05: ActorMotionState must be purely blittable (0 managed references)");
            return 5001;
        }
        int motionBytes = Marshal.SizeOf<ActorMotionState>();

        int rAnim = VerifyAnimatorMountAndSlide(catalog);
        if (rAnim != 0) return rAnim;

        int rJump = VerifyJumpAndKnockZPhysics();
        if (rJump != 0) return rJump;

        int rPet = VerifyPetFollower(catalog);
        if (rPet != 0) return rPet;

        int rFarm = VerifyCitizenFarmLevelUpAndHunt(catalog);
        if (rFarm != 0) return rFarm;

        int rNav = VerifyAvoidanceDetourAndTaskCancel(catalog);
        if (rNav != 0) return rNav;

        int rPass = VerifyNarrowCorridorPassThrough(catalog);
        if (rPass != 0) return rPass;

        int rObs = VerifyGroupConvergeAndLiveObstacleBypass(catalog);
        if (rObs != 0) return rObs;

        int rPerf = VerifyZeroAllocAndDeterminism(catalog, out double unitStepMs, out double citizenStepMs);
        if (rPerf != 0) return rPerf;

        Console.WriteLine($"[PASS] Phase Realm-05 verified in {sw.ElapsedMilliseconds}ms: ActorMotionState={motionBytes}B (0-ref), 5-profile 20Hz FSM + Mount + JumpZ + Pet + Farm/Hunt Lv2+ + Determinism + 0B alloc (StepUnits@2000={unitStepMs:F3}ms/tick, StepCitizens@512={citizenStepMs:F3}ms/tick).");
        return 0;
    }

    private static int VerifyAnimatorMountAndSlide(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatTestMap(96, 96, 24);
        // Carve a vertical cliff wall near x=30..31 tiles to test CollisionGrid X/Y slide
        for (int ty = 15; ty <= 45; ty++)
        {
            int idx = ty * map.Width + 30;
            map.TerrainGrid[idx] = TileTerrainFlags.Cliff;
            map.PassabilityGrid[idx] = 0;
        }
        map.TerrainDynamicGrid = new byte[map.Width * map.Height];
        // Flooded patch along row 55 to verify flying mounts avoid shallow/flooded slowdowns
        for (int tx = 5; tx <= 60; tx++)
            map.TerrainDynamicGrid[55 * map.Width + tx] = (byte)((byte)TileSurfaceState.Flooded << 2);

        using var world = new SimWorld { MatchSeed = 50501 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);

        UnitHandle hero = world.Store.Spawn(300f, 300f, 0, MovementType.Land, maxSpeed: 100f);
        int s = hero.Index;
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, s, null, world.MatchSeed, 1, overrideStartLevel: 1);
        world.Actors.UnitProfiles[s].MountKind = (byte)MountCategory.None;
        world.Actors.UnitProfiles[s].MountIndex = -1;

        // 1. Single-tick walk -> immediate AnimState=Walk and RunFramesWalk[0] (80 px/s walk speed, 0 distance boost)
        world.Store.Order[s] = OrderType.Move;
        world.Store.TargetX[s] = 324f;
        world.Store.TargetY[s] = 300f;
        ActorMotionSystem.StepUnits(world, TickDt);

        ref ActorMotionState m = ref world.ActorMotions.UnitMotions[s];
        int expectedFirstWalkFrame = catalog.ClassesConfig.RunFramesWalk[0];
        if (m.AnimState != (byte)CharacterAnimState.Walk || m.CharFrame != expectedFirstWalkFrame)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: 1-tick move expected AnimState=Walk & CharFrame={expectedFirstWalkFrame}, got state={m.AnimState}, frame={m.CharFrame}");
            return 5010;
        }
        float movedDx = world.Store.PosX[s] - 300f;
        float expectedStep = ActorMotionSystem.DefaultBaseWalkSpeedPxPerSec * TickDt; // 80 px/s walk
        if (MathF.Abs(movedDx - expectedStep) > 0.25f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Base walk speed expected ~{expectedStep:F2}px/tick ({ActorMotionSystem.DefaultBaseWalkSpeedPxPerSec:F0}px/s), got {movedDx:F2}");
            return 5011;
        }

        // Reset hero for long-distance check (must stay 80 px/s so walking never sprints faster than mounts)
        world.Store.PosX[s] = 300f;
        world.Store.TargetX[s] = 520f;
        world.Store.TargetY[s] = 300f;
        ActorMotionSystem.StepUnits(world, TickDt);
        float movedLongDx = world.Store.PosX[s] - 300f;
        if (MathF.Abs(movedLongDx - expectedStep) > 0.25f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Long-distance walk expected ~{expectedStep:F2}px/tick (80px/s), got {movedLongDx:F2}");
            return 5011;
        }

        // 1b. Diagonal normalization (right+top) vs cardinal + walking strictly slower than mounted
        UnitHandle diagUnit = world.Store.Spawn(300f, 600f, 0, MovementType.Land, maxSpeed: 80f);
        int ds = diagUnit.Index;
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, ds, null, world.MatchSeed, 3, overrideStartLevel: 1);
        world.Actors.UnitProfiles[ds].MountKind = (byte)MountCategory.None;
        world.Actors.UnitProfiles[ds].MountIndex = -1;
        world.Store.Order[ds] = OrderType.Move;
        world.Store.TargetX[ds] = 520f;
        world.Store.TargetY[ds] = 380f; // right + top 45-degree diagonal

        UnitHandle rideWalkUnit = world.Store.Spawn(300f, 800f, 0, MovementType.Land, maxSpeed: 180f);
        int rs = rideWalkUnit.Index;
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, rs, null, world.MatchSeed, 4, overrideStartLevel: 1);
        int groundSpeedMountIdx = FindMountByFlight(catalog, wantFlying: false);
        world.Actors.UnitProfiles[rs].MountKind = (byte)MountCategory.NormalMount;
        world.Actors.UnitProfiles[rs].MountIndex = (sbyte)groundSpeedMountIdx;
        world.Store.Order[rs] = OrderType.Move;
        world.Store.TargetX[rs] = 520f;
        world.Store.TargetY[rs] = 580f; // diagonal mount movement

        ActorMotionSystem.StepUnits(world, TickDt);
        float diagDist = MathF.Sqrt((world.Store.PosX[ds] - 300f) * (world.Store.PosX[ds] - 300f) + (world.Store.PosY[ds] - 600f) * (world.Store.PosY[ds] - 600f));
        if (MathF.Abs(diagDist - movedLongDx) > 0.15f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Diagonal move must match cardinal speed (cardinal={movedLongDx:F3}, diag={diagDist:F3})");
            return 5019;
        }
        float mountDiagDist = MathF.Sqrt((world.Store.PosX[rs] - 300f) * (world.Store.PosX[rs] - 300f) + (world.Store.PosY[rs] - 800f) * (world.Store.PosY[rs] - 800f));
        int groundBonus = catalog.GetMount(groundSpeedMountIdx)!.SpeedBonus;
        float expectedMountStep = (ActorMotionSystem.DefaultBaseWalkSpeedPxPerSec + groundBonus * ActorMotionSystem.MountSpeedBonusPxPerLevel) * TickDt;
        if (mountDiagDist <= diagDist * 1.15f || MathF.Abs(mountDiagDist - expectedMountStep) > 0.25f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Walk ({diagDist:F2}) must be slower than mounted ({mountDiagDist:F2}, expected {expectedMountStep:F2})");
            return 5026;
        }

        // 2. All 5 Attack Profiles (8 / 15 / 16 / 18 / 20 ticks)
        ushort[] profiles = { 8, 15, 16, 18, 20 };
        byte[] classes = { (byte)ClassId.KiemKhach, (byte)ClassId.DauSi, (byte)ClassId.ChienBinh, (byte)ClassId.PhapSu, (byte)ClassId.DauSi };
        for (int p = 0; p < profiles.Length; p++)
        {
            ActorMotionState am = default;
            ActorProfileData prof = world.Actors.UnitProfiles[s];
            prof.ClassId = classes[p];
            prof.MountKind = (byte)MountCategory.None;
            prof.MountIndex = -1;

            ActorMotionSystem.StartAttack(ref am, in prof, catalog, splashType: (byte)p, overrideAttackTicks: profiles[p]);
            bool sawWeapon7 = false;
            int guard = 0;
            while (am.AnimState == (byte)CharacterAnimState.Attack && guard++ < 120)
            {
                if (am.WeaponFrame == 7) sawWeapon7 = true;
                ActorMotionSystem.AdvanceAnimationAndMount(ref am, in prof, catalog, isMoving: false, ActorMotionSystem.AnimStepSec);
            }
            if (!sawWeapon7 || am.AnimState != (byte)CharacterAnimState.Idle)
            {
                Console.Error.WriteLine($"[FAIL] Realm-05: Attack profile {profiles[p]} failed (sawWep7={sawWeapon7}, endState={am.AnimState})");
                return 5012;
            }
        }

        // 3. Ground Mount: idle frame 0 -> move jump to frame 1 + speed boost
        int groundMountIdx = FindMountByFlight(catalog, wantFlying: false);
        int flyingMountIdx = FindMountByFlight(catalog, wantFlying: true);
        if (groundMountIdx < 0 || flyingMountIdx < 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-05: Could not locate both ground and flying mounts in catalog");
            return 5013;
        }

        world.Actors.UnitProfiles[s].MountKind = (byte)MountCategory.NormalMount;
        world.Actors.UnitProfiles[s].MountIndex = (sbyte)groundMountIdx;
        world.Store.Order[s] = OrderType.None;
        world.ActorMotions.ClearUnitSlot(s);
        ActorMotionSystem.StepUnits(world, TickDt);
        if (world.ActorMotions.UnitMotions[s].MountFrameIndex != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Ground mount when idle should hold frame 0, got {world.ActorMotions.UnitMotions[s].MountFrameIndex}");
            return 5014;
        }

        float posBeforeRide = world.Store.PosX[s];
        world.Store.Order[s] = OrderType.Move;
        world.Store.TargetX[s] = posBeforeRide + 250f;
        ActorMotionSystem.StepUnits(world, TickDt);
        ref ActorMotionState gm = ref world.ActorMotions.UnitMotions[s];
        if (gm.AnimState != (byte)CharacterAnimState.Ride || gm.MountFrameIndex != 1)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Ground mount on move start expected Ride & MountFrameIndex=1, got state={gm.AnimState}, frame={gm.MountFrameIndex}");
            return 5015;
        }

        // 4. Flying Mount: flaps wings continuously even when Idle + never slowed by Flooded water
        ActorProfileData flyProf = world.Actors.UnitProfiles[s];
        flyProf.MountKind = (byte)MountCategory.NormalMount;
        flyProf.MountIndex = (sbyte)flyingMountIdx;
        ActorMotionState fm = default;
        bool flyAdvancedIdle = false;
        for (int t = 0; t < 18; t++)
        {
            ActorMotionSystem.AdvanceAnimationAndMount(ref fm, in flyProf, catalog, isMoving: false, TickDt);
            if (fm.MountFrameIndex > 0) flyAdvancedIdle = true;
        }
        if (!flyAdvancedIdle)
        {
            Console.Error.WriteLine("[FAIL] Realm-05: Flying mount did not flap wings while idle");
            return 5016;
        }

        UnitHandle floodRunner = world.Store.Spawn(200f, 55f * 24f + 12f, 0, MovementType.Land, maxSpeed: 100f);
        int fs = floodRunner.Index;
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, fs, null, world.MatchSeed, 2, overrideStartLevel: 1);
        world.Actors.UnitProfiles[fs].MountKind = (byte)MountCategory.NormalMount;
        world.Actors.UnitProfiles[fs].MountIndex = (sbyte)flyingMountIdx;
        int flyBonus = catalog.GetMount(flyingMountIdx)!.SpeedBonus;
        world.Store.Order[fs] = OrderType.Move;
        world.Store.TargetX[fs] = 600f;
        world.Store.TargetY[fs] = 55f * 24f + 12f;
        ActorMotionSystem.StepUnits(world, TickDt);
        float flyMoved = world.Store.PosX[fs] - 200f;
        float expectedFly = (ActorMotionSystem.DefaultBaseWalkSpeedPxPerSec + flyBonus * ActorMotionSystem.MountSpeedBonusPxPerLevel) * TickDt;
        if (MathF.Abs(flyMoved - expectedFly) > 0.35f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Flying mount must not be slowed on flooded tiles (expected {expectedFly:F2}, got {flyMoved:F2})");
            return 5017;
        }

        // 4b. Citizen autonomous diagonal move (right+top) vs cardinal + unmounted slower than mounted
        int cSid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 500f, 500f, 20, 20);
        int cCard = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)cSid, 20, 400f, 420f, 701);
        int cDiag = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)cSid, 20, 400f, 620f, 702);
        int cMount = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)cSid, 20, 400f, 820f, 703);
        ref var cc = ref world.Colony.Citizens[cCard];
        ref var cd = ref world.Colony.Citizens[cDiag];
        ref var cm = ref world.Colony.Citizens[cMount];
        cc.ManualLocked = 1; cc.State = CitizenState.Move; cc.TargetX = 620f; cc.TargetY = 420f;
        cd.ManualLocked = 1; cd.State = CitizenState.Move; cd.TargetX = 620f; cd.TargetY = 400f;
        cm.ManualLocked = 1; cm.State = CitizenState.Move; cm.TargetX = 620f; cm.TargetY = 600f;
        cm.Profile.MountKind = (byte)MountCategory.NormalMount;
        cm.Profile.MountIndex = (sbyte)groundMountIdx;
        ActorMotionSystem.StepCitizens(world, TickDt);
        float cCardStep = MathF.Sqrt((cc.PosX - cc.PrevPosX) * (cc.PosX - cc.PrevPosX) + (cc.PosY - cc.PrevPosY) * (cc.PosY - cc.PrevPosY));
        float cDiagStep = MathF.Sqrt((cd.PosX - cd.PrevPosX) * (cd.PosX - cd.PrevPosX) + (cd.PosY - cd.PrevPosY) * (cd.PosY - cd.PrevPosY));
        float cMountStep = MathF.Sqrt((cm.PosX - cm.PrevPosX) * (cm.PosX - cm.PrevPosX) + (cm.PosY - cm.PrevPosY) * (cm.PosY - cm.PrevPosY));
        if (MathF.Abs(cCardStep - cDiagStep) > 0.10f || cMountStep <= cDiagStep * 1.15f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Citizen diagonal/mount parity invalid (card={cCardStep:F2}, diag={cDiagStep:F2}, mount={cMountStep:F2})");
            return 5027;
        }

        // 5. CollisionGrid X/Y slide around vertical cliff wall at tx=30 (x=720..744)
        var layer = world.Pathing.GetLayer(MovementType.Land)!;
        bool slid = ActorMotionSystem.TrySlideMove(layer, 710f, 500f, dx: 20f, dy: 8f, 24, 24, out float sx, out float sy);
        if (!slid || sy <= 500f || sx > 720f - ActorMotionSystem.CollisionHalfWidth)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: CollisionGrid slide against wall failed (slid={slid}, sx={sx:F2}, sy={sy:F2})");
            return 5018;
        }

        Console.WriteLine("  [OK] Animator & Mount & Slide: 1-tick Walk, 5 attack profiles (8/15/16/18/20), ground gallop, flying idle flap & flood immunity, 8x6 X/Y slide OK");
        return 0;
    }

    private static int VerifyJumpAndKnockZPhysics()
    {
        ActorMotionState m = default;

        // Active jump without hit flash
        ActorMotionSystem.TriggerActiveJump(ref m, doubleJump: false);
        if (m.JumpZ >= 0f || m.HitFlashSec != 0f || m.IsJumpingOrAir != 1)
        {
            Console.Error.WriteLine("[FAIL] Realm-05: TriggerActiveJump initial state invalid");
            return 5020;
        }

        float minZ = 0f;
        for (int t = 0; t < 40; t++)
        {
            ActorMotionSystem.StepJumpAndHitFlash(ref m, TickDt);
            if (m.JumpZ < minZ) minZ = m.JumpZ;
        }
        if (minZ >= -4f || m.JumpZ != 0f || m.JumpVz != 0f || m.IsJumpingOrAir != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Jump arc failed to apex/land cleanly (minZ={minZ:F2}, endZ={m.JumpZ:F2})");
            return 5021;
        }

        // KnockUp sets -6f/-5f + 0.30s white flash toggling @ 20Hz
        ActorMotionSystem.TriggerKnockUp(ref m, doubleJump: true);
        if (MathF.Abs(m.JumpVz + 6f) > 0.01f || MathF.Abs(m.JumpZ + 5f) > 0.01f || MathF.Abs(m.HitFlashSec - 0.30f) > 0.001f)
        {
            Console.Error.WriteLine("[FAIL] Realm-05: TriggerKnockUp doubleJump params mismatch");
            return 5022;
        }
        bool sawFlashOn = false, sawFlashOff = false;
        for (int t = 0; t < 8; t++)
        {
            if (m.IsHitFlashing) sawFlashOn = true;
            else sawFlashOff = true;
            ActorMotionSystem.StepJumpAndHitFlash(ref m, 0.05f);
        }
        if (!sawFlashOn || !sawFlashOff || m.HitFlashSec > 0.001f)
        {
            Console.Error.WriteLine("[FAIL] Realm-05: HitFlash 20Hz toggle/expiry mismatch");
            return 5023;
        }

        // Airborne suspension freezes JumpZ until released
        ActorMotionSystem.SetAirborneSuspension(ref m, -16f, suspended: true);
        for (int t = 0; t < 12; t++) ActorMotionSystem.StepJumpAndHitFlash(ref m, TickDt);
        if (MathF.Abs(m.JumpZ + 16f) > 0.001f || m.IsJumpingOrAir != 2)
        {
            Console.Error.WriteLine("[FAIL] Realm-05: Airborne suspension did not freeze JumpZ");
            return 5024;
        }
        ActorMotionSystem.SetAirborneSuspension(ref m, m.JumpZ, suspended: false);
        for (int t = 0; t < 40; t++) ActorMotionSystem.StepJumpAndHitFlash(ref m, TickDt);
        if (m.JumpZ != 0f || m.IsJumpingOrAir != 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-05: Post-suspension fall failed to land at Z=0");
            return 5025;
        }

        Console.WriteLine("  [OK] Jump & KnockZ Physics: TriggerActiveJump, TriggerKnockUp (+0.30s flash @ 20Hz), SetAirborneSuspension OK");
        return 0;
    }

    private static int VerifyPetFollower(RealmMasterCatalog catalog)
    {
        int bobPetIdx = 0;
        for (int i = 0; i < catalog.AllPets.Length; i++)
        {
            var b = catalog.GetPetBehavior(catalog.AllPets[i].MoveType);
            if (b != null && b.BobAmplitudePx > 0.1f)
            {
                bobPetIdx = i;
                break;
            }
        }
        ActorProfileData owner = new() { Enabled = 1, ClassId = 0, Level = 10, PetIndex = (sbyte)bobPetIdx, MountIndex = -1 };
        ActorMotionState m = new() { Direction = (byte)CharacterDirection.Right };

        // Initialize pet at owner anchor
        ActorMotionSystem.StepPetFollower(ref m, in owner, catalog, ownerX: 200f, ownerY: 200f, ownerSpeedPxPerSec: 100f, ownerMoving: false, dt: TickDt);
        if (m.PetInitialized != 1)
        {
            Console.Error.WriteLine("[FAIL] Realm-05: PetFollower failed to initialize");
            return 5030;
        }

        // Owner leaps +300px right -> pet enters Return/Follow and catches up with sine bobbing
        bool sawCatchupState = false;
        float minBob = float.MaxValue, maxBob = float.MinValue;
        float lastPrevX = m.PetX;
        for (int t = 0; t < 90; t++)
        {
            ActorMotionSystem.StepPetFollower(ref m, in owner, catalog, ownerX: 500f, ownerY: 200f, ownerSpeedPxPerSec: 100f, ownerMoving: false, dt: TickDt);
            if (m.PetMotionState is (byte)PetMotionState.Follow or (byte)PetMotionState.Return) sawCatchupState = true;
            if (m.PetBobOffsetY < minBob) minBob = m.PetBobOffsetY;
            if (m.PetBobOffsetY > maxBob) maxBob = m.PetBobOffsetY;
            if (t == 1) lastPrevX = m.PrevPetX;
        }

        float finalDist = MathF.Abs(500f - m.PetX);
        if (!sawCatchupState || finalDist > 60f || minBob >= -0.2f || maxBob <= 0.2f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Pet catchup/bobbing failed (sawCatchup={sawCatchupState}, finalDist={finalDist:F1}, bob=[{minBob:F2},{maxBob:F2}], prevX={lastPrevX:F1})");
            return 5031;
        }

        Console.WriteLine($"  [OK] Pet Follower: 300px Follow/Return catchup OK (finalDist={finalDist:F1}px, sineBob=[{minBob:F2},{maxBob:F2}]px)");
        return 0;
    }
}
