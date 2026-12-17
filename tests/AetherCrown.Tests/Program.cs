using System;

namespace AetherCrown.Tests;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--phase0")
            return Phase0Tests.Run();
        if (args.Length > 0 && args[0] == "--phase2")
            return Phase2Tests.Run();
        if (args.Length > 0 && args[0] == "--phase6")
            return Phase6Tests.Run();
        if (args.Length > 0 && args[0] == "--phase89")
            return Phase8And9Tests.Run();
        if (args.Length > 0 && args[0] == "--phase10")
            return Phase10Tests.Run();
        if (args.Length > 0 && args[0] == "--phase11")
            return Phase11Tests.Run();
        if (args.Length > 0 && args[0] == "--phase12")
            return Phase12Tests.Run();
        if (args.Length > 0 && args[0] == "--phase13")
            return Phase13Tests.Run();
        if (args.Length > 0 && args[0] == "--phase14")
            return Phase14Tests.Run();
        if (args.Length > 0 && args[0] == "--phase15")
            return Phase15Tests.Run();
        if (args.Length > 0 && args[0] == "--phase16")
            return Phase16Tests.Run();
        if (args.Length > 0 && args[0] == "--phase17")
            return Phase17AetherUiTests.Run();
        if (args.Length > 0 && args[0] == "--phase18")
            return Phase18OpenWorldTests.Run();
        if (args.Length > 0 && args[0] == "--phase19")
            return Phase19ColonyAndBrandingTests.Run();
        if (args.Length > 0 && args[0] == "--phase20")
            return Phase20CommandersAndCorpsTests.Run();
        if (args.Length > 0 && args[0] == "--phase21")
            return Phase21CombatSiegeAndSolarianTests.Run();
        if (args.Length > 0 && args[0] == "--phase22")
            return Phase22LivingAiDiplomacyTests.Run();
        if (args.Length > 0 && args[0] == "--phase23")
            return Phase23RigAndPotentialTests.Run();
        if (args.Length > 0 && args[0] == "--phase24")
            return Phase24MonstersBossesSeasonsTests.Run();
        if (args.Length > 0 && args[0] == "--phase25")
            return Phase25Session9Tests.Run();
        if (args.Length > 0 && args[0] == "--phase26")
            return Phase26Session10Tests.Run();
        if (args.Length > 0 && args[0] == "--phase27")
            return Phase27Session11Tests.Run();
        if (args.Length > 0 && args[0] == "--phase28")
            return Phase28Session12Tests.Run();
        if (args.Length > 0 && args[0] == "--phase29")
            return Phase29Session13Tests.Run();
        if (args.Length > 0 && args[0] == "--phase30")
            return Phase30Session14Tests.Run();
        if (args.Length > 0 && args[0] == "--phase31")
            return Phase31Session15Tests.Run();
        if (args.Length > 0 && args[0] == "--phase32")
            return Phase32Session16Tests.Run();
        if (args.Length > 0 && args[0] == "--phase33")
            return Phase33Session17Tests.Run();
        if (args.Length > 0 && args[0] == "--phase34")
            return Phase34Session18Tests.Run();
        if (args.Length > 0 && args[0] == "--phase35")
            return Phase35MainHallWardsAndBossEscortTests.Run();
        if (args.Length > 0 && args[0] == "--realm01")
            return RealmPhase01AssetAtlasTests.Run();
        if (args.Length > 0 && args[0] == "--realm02")
            return RealmPhase02ContinentMapTests.Run();
        if (args.Length > 0 && args[0] == "--realm03")
            return RealmPhase03WorldRenderTests.Run();
        if (args.Length > 0 && args[0] == "--realm04")
            return RealmPhase04ActorProgressionTests.Run();
        if (args.Length > 0 && args[0] == "--realm05")
            return RealmPhase05MotionFarmTests.Run();
        if (args.Length > 0 && args[0] == "--realm06")
            return RealmPhase06ActorPainterTests.Run();
        if (args.Length > 0 && args[0] == "--realm07")
            return RealmPhase07SkillCombatTests.Run();
        if (args.Length > 0 && args[0] == "--realm08")
            return RealmPhase08MonstersNpcsTests.Run();
        if (args.Length > 0 && args[0] == "--realm09")
            return RealmPhase09AiUiTests.Run();
        if (args.Length > 0 && args[0] == "--realm10")
            return RealmPhase10FinalAuditTests.Run();
        if (args.Length > 0 && args[0] == "--phase7")
            return Phase7Tests.Run();

        Console.WriteLine("=== AetherCrown Verification Suite ===");

        int r0 = Phase0Tests.Run();
        if (r0 != 0) return r0;

        int r1 = Phase1Tests.Run();
        if (r1 != 0) return r1;

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();

        int r2 = Phase2Tests.Run();
        if (r2 != 0) return r2;

        int r3 = Phase3Tests.Run();
        if (r3 != 0) return r3;

        int r4 = Phase4Tests.Run();
        if (r4 != 0) return r4;

        int r5 = Phase5Tests.Run();
        if (r5 != 0) return r5;

        int r6 = Phase6Tests.Run();
        if (r6 != 0) return r6;

        int r7 = Phase7Tests.Run();
        if (r7 != 0) return r7;

        int r89 = Phase8And9Tests.Run();
        if (r89 != 0) return r89;

        int r10 = Phase10Tests.Run();
        if (r10 != 0) return r10;

        int r11 = Phase11Tests.Run();
        if (r11 != 0) return r11;

        int r12 = Phase12Tests.Run();
        if (r12 != 0) return r12;

        int r13 = Phase13Tests.Run();
        if (r13 != 0) return r13;

        int r14 = Phase14Tests.Run();
        if (r14 != 0) return r14;

        int r15 = Phase15Tests.Run();
        if (r15 != 0) return r15;

        int r16 = Phase16Tests.Run();
        if (r16 != 0) return r16;

        int r17 = Phase17AetherUiTests.Run();
        if (r17 != 0) return r17;

        int r18 = Phase18OpenWorldTests.Run();
        if (r18 != 0) return r18;

        int r19 = Phase19ColonyAndBrandingTests.Run();
        if (r19 != 0) return r19;

        int r20 = Phase20CommandersAndCorpsTests.Run();
        if (r20 != 0) return r20;

        int r21 = Phase21CombatSiegeAndSolarianTests.Run();
        if (r21 != 0) return r21;

        int r22 = Phase22LivingAiDiplomacyTests.Run();
        if (r22 != 0) return r22;

        int r23 = Phase23RigAndPotentialTests.Run();
        if (r23 != 0) return r23;

        int r24 = Phase24MonstersBossesSeasonsTests.Run();
        if (r24 != 0) return r24;

        int r25 = Phase25Session9Tests.Run();
        if (r25 != 0) return r25;

        int r26 = Phase26Session10Tests.Run();
        if (r26 != 0) return r26;

        int r27 = Phase27Session11Tests.Run();
        if (r27 != 0) return r27;

        int r28 = Phase28Session12Tests.Run();
        if (r28 != 0) return r28;

        int r29 = Phase29Session13Tests.Run();
        if (r29 != 0) return r29;

        int r30 = Phase30Session14Tests.Run();
        if (r30 != 0) return r30;

        int r31 = Phase31Session15Tests.Run();
        if (r31 != 0) return r31;

        int r32 = Phase32Session16Tests.Run();
        if (r32 != 0) return r32;

        int r33 = Phase33Session17Tests.Run();
        if (r33 != 0) return r33;

        int r34 = Phase34Session18Tests.Run();
        if (r34 != 0) return r34;

        int rRealm01 = RealmPhase01AssetAtlasTests.Run();
        if (rRealm01 != 0) return rRealm01;

        int rRealm02 = RealmPhase02ContinentMapTests.Run();
        if (rRealm02 != 0) return rRealm02;

        int rRealm03 = RealmPhase03WorldRenderTests.Run();
        if (rRealm03 != 0) return rRealm03;

        int rRealm04 = RealmPhase04ActorProgressionTests.Run();
        if (rRealm04 != 0) return rRealm04;

        int rRealm05 = RealmPhase05MotionFarmTests.Run();
        if (rRealm05 != 0) return rRealm05;

        int rRealm06 = RealmPhase06ActorPainterTests.Run();
        if (rRealm06 != 0) return rRealm06;

        int rRealm07 = RealmPhase07SkillCombatTests.Run();
        if (rRealm07 != 0) return rRealm07;

        int rRealm08 = RealmPhase08MonstersNpcsTests.Run();
        if (rRealm08 != 0) return rRealm08;

        int rRealm09 = RealmPhase09AiUiTests.Run();
        if (rRealm09 != 0) return rRealm09;

        int rRealm10 = RealmPhase10FinalAuditTests.Run();
        if (rRealm10 != 0) return rRealm10;

        Console.WriteLine("=== ALL TESTS PASSED ===");
        return 0;
    }
}
