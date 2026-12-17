using System;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Net;

public sealed partial class AcReplayLog
{
    private static void ApplyExtendedReplayCommand(SimWorld world, in ReplayCommand c)
    {
        switch (c.Kind)
        {
            case ReplayCommandKind.HireMercenarySnapshot:
                world.Mercenaries.TryHireCompany(world, c.TeamId, (byte)Math.Clamp((int)c.TypeId, 1, 10),
                    (SimCore.Mercenaries.MercMissionType)Math.Clamp(c.TargetSlot, 0, 3), (int)c.TargetGen);
                break;

            case ReplayCommandKind.GuildContractAction:
                if (c.TypeId == 0) world.Mercenaries.TryAcceptContract(c.TeamId, (SimCore.Mercenaries.MercContractId)c.TargetSlot, (byte)c.TargetGen);
                else if (c.TypeId == 1) world.Mercenaries.AbandonContract(c.TeamId, c.TargetSlot);
                else world.Mercenaries.CompleteContract(world, c.TeamId, c.TargetSlot);
                break;

            case ReplayCommandKind.MercenaryBidAction:
                if (c.TypeId == 0) world.Mercenaries.TryExtendContract(world, c.TeamId, c.TargetSlot);
                else if (c.TypeId == 1) world.Mercenaries.ResolveCounterBid(world, c.TeamId, c.TargetSlot, 0);
                else if (c.TypeId == 2) world.Mercenaries.ResolveCounterBid(world, c.TeamId, c.TargetSlot, 1);
                else if ((uint)c.TargetSlot < SimCore.Mercenaries.MercenaryAndNemesisSystem.MaxHiredSlots)
                    world.Mercenaries.HiredSlots[c.TargetSlot].MissionType = (SimCore.Mercenaries.MercMissionType)Math.Clamp((int)c.TargetGen, 0, 3);
                break;

            case ReplayCommandKind.NemesisBountyAction:
                if (c.TypeId == 1) world.Mercenaries.ResolveKneelingDuel(world, c.TeamId, c.TargetSlot, c.BoolArg);
                break;

            case ReplayCommandKind.SaveWarForgePattern:
                if (!string.IsNullOrEmpty(c.StringArg))
                    world.WarForge.TryImportShareCode(world, c.TeamId, c.TargetSlot, c.StringArg, out _, out _);
                break;

            case ReplayCommandKind.DeleteOrArchivePattern:
                world.WarForge.DeleteOrArchivePattern(c.TeamId, c.TargetSlot);
                break;

            case ReplayCommandKind.ToggleFactoryBuildSlot:
                world.WarForge.ToggleFactoryBuildSlot(c.TeamId, c.TargetSlot, c.BoolArg);
                break;

            case ReplayCommandKind.CreateOrToggleTradeRoute:
                if (c.TypeId == 8) world.Trade.ToggleCancelTradeRoute(c.TeamId, c.TargetSlot);
                else world.Trade.TryCreateTradeRoute(world, c.TeamId, c.TargetSlot, (int)c.TargetGen,
                    (SimCore.Trade.CommodityKind)Math.Clamp((int)c.DestX, 0, 3),
                    isSmuggling: (c.TypeId & 2) != 0, isLendLease: (c.TypeId & 4) != 0);
                break;

            case ReplayCommandKind.TradeGuildContractAction:
                if (c.TypeId == 0) world.Trade.TryAcceptContract(world, c.TeamId, (SimCore.Trade.TradeContractId)c.TargetSlot, (int)c.TargetGen);
                else if (c.TypeId == 1) world.Trade.TryAbandonContract(c.TeamId, c.TargetSlot);
                else if (c.TypeId == 2) world.Trade.TryTriggerGranaryReliefConvoy(world, c.TeamId, c.TargetSlot);
                break;

            case ReplayCommandKind.EconomicWarfareOrder:
                world.Trade.TryExecuteEconomicWarfare(world, c.TeamId,
                    (SimCore.Trade.EconomicWarfareActionKind)Math.Clamp((int)c.TypeId, 0, 3),
                    c.TargetSlot, (SimCore.Trade.CommodityKind)Math.Clamp((int)c.TargetGen, 0, 3));
                break;

            case ReplayCommandKind.FieldCommissionDecision:
                if (c.BoolArg) world.Commanders.CommissionOfficerFromUnit(world, c.TargetSlot);
                else world.Economy.GetTeam(c.TeamId).Credits += 120.0;
                break;

            case ReplayCommandKind.AcademyMentorshipOrRetrain:
                if (c.TypeId == 0) world.Academy.TryStartMentorship(world, c.TeamId, c.TargetSlot, (int)c.TargetGen);
                else if (c.TypeId == 1) world.Academy.TryCancelMentorship(c.TeamId, c.TargetSlot);
                else if (c.TypeId == 2) world.Academy.TryRetrainCommander(world, c.TeamId, c.TargetSlot);
                break;

            case ReplayCommandKind.DynastySuccessionAction:
                world.Academy.ExecuteDynastySuccessionFull(world, c.TeamId, c.TargetSlot, (int)c.TargetGen);
                break;

            case ReplayCommandKind.WarExpeditionAction:
                if (c.TypeId == 0)
                    world.Academy.TryDispatchExpedition(world, c.TeamId, (SimCore.Command.ExpeditionId)Math.Clamp(c.TargetSlot, 1, 16), (int)c.TargetGen, c.UnitSlots);
                else
                    world.Academy.TryClaimAmbushRescue(world, c.TargetSlot);
                break;

            case ReplayCommandKind.GauntletSelectNodeOrMutator:
                if (c.TypeId == 0)
                    world.Gauntlet.TryAddOrReplaceMutator((SimCore.Progression.GauntletMutatorId)Math.Clamp(c.TargetSlot, 1, 32), (int)c.TargetGen);
                break;

            case ReplayCommandKind.GauntletInnOrRefitAction:
                if (c.TypeId == 0) world.Gauntlet.TryUpgradeMutatorAtInn(c.TargetSlot);
                else if (c.TypeId == 1) world.Gauntlet.TryRepairTitanWithScrap((ushort)Math.Max(0, c.TargetSlot));
                break;

            case ReplayCommandKind.MonumentPilgrimAction:
                world.Progression.ResolveMonumentPilgrim(world, c.TargetSlot, c.BoolArg);
                break;
        }
    }

    private static UnitHandle ResolveTargetHandle(UnitStore store, int slot, uint gen)
    {
        if ((uint)slot >= UnitStore.Capacity || (store.Flags[slot] & UnitFlags.Active) == 0)
            return UnitHandle.Invalid;
        uint actualGen = gen != 0u ? gen : store.Gen[slot];
        var h = new UnitHandle(slot, actualGen);
        return store.IsAlive(h) ? h : new UnitHandle(slot, store.Gen[slot]);
    }

    private static RwUnitDef? ResolveUnitDef(RwUnitRegistry? registry, ushort typeId, string name)
    {
        if (registry == null) return null;
        if (typeId != 0 && registry.GetUnitById(typeId) is { } byId) return byId;
        if (!string.IsNullOrEmpty(name)) return registry.GetUnit(name);
        return null;
    }

    private static ActionDef? FindAction(RwUnitDef def, string name)
    {
        for (int i = 0; i < def.Actions.Count; i++)
        {
            if (def.Actions[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return def.Actions[i];
        }
        return null;
    }
}
