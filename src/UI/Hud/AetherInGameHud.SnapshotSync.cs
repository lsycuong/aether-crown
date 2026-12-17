using System;
using AetherCrown.AI;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private void DrainCoreDispatches()
    {
        if (_world == null) return;

        Span<PendingColonyDispatch> dispatches = stackalloc PendingColonyDispatch[8];
        int dc = _world.Colony.DrainPendingDispatches(dispatches);
        for (int i = 0; i < dc; i++)
        {
            ref readonly var d = ref dispatches[i];
            (ushort cardId, DispatchSeverity sev, DispatchActionType act, float grace) = d.Kind switch
            {
                PendingColonyDispatchKind.Famine => ((ushort)5, DispatchSeverity.Yellow, DispatchActionType.PumpRations, 180f),
                PendingColonyDispatchKind.LowHappiness => ((ushort)6, DispatchSeverity.Yellow, DispatchActionType.HoldFestival, 180f),
                PendingColonyDispatchKind.Plague => ((ushort)7, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 180f),
                PendingColonyDispatchKind.ConvoyThreatened => ((ushort)8, DispatchSeverity.Yellow, DispatchActionType.SendEscort, 120f),
                PendingColonyDispatchKind.MassStrike => ((ushort)17, DispatchSeverity.Red, DispatchActionType.OpenDrawer, 0f),
                PendingColonyDispatchKind.ChildGraduated => ((ushort)56, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 5f),
                _ => ((ushort)55, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 6f)
            };
            Snapshot.PushDispatch(cardId, sev, act, d.SettlementId, grace, d.WorldX, d.WorldY);
        }

        Span<PendingCommandDispatch> cmdDispatches = stackalloc PendingCommandDispatch[8];
        int cc = _world.Commanders.DrainPendingDispatches(cmdDispatches);
        for (int i = 0; i < cc; i++)
        {
            ref readonly var cd = ref cmdDispatches[i];
            (ushort cardId, DispatchSeverity sev, DispatchActionType act, float grace) = cd.Kind switch
            {
                PendingCommandDispatchKind.OfficerPromoted => ((ushort)10, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 12f),
                PendingCommandDispatchKind.CommanderWounded => ((ushort)15, DispatchSeverity.Yellow, DispatchActionType.JumpCamera, 30f),
                PendingCommandDispatchKind.GovernorCareTriggered => ((ushort)2, DispatchSeverity.Green, DispatchActionType.JumpCamera, 6f),
                _ => ((ushort)1, DispatchSeverity.Green, DispatchActionType.JumpCamera, 4f)
            };
            Snapshot.PushDispatch(cardId, sev, act, cd.CommanderId, grace, cd.WorldX, cd.WorldY);
        }

        if (_brain != null)
        {
            Span<PendingDiplomaticDispatch> dipDispatches = stackalloc PendingDiplomaticDispatch[8];
            int ddc = _brain.Diplomacy.DrainPendingDispatches(dipDispatches);
            for (int i = 0; i < ddc; i++)
            {
                ref readonly var dd = ref dipDispatches[i];
                (ushort cardId, DispatchSeverity sev, DispatchActionType act, float grace) = dd.Kind switch
                {
                    PendingDiploDispatchKind.TradeOffer => ((ushort)19, DispatchSeverity.Green, DispatchActionType.AcceptTradePact, 180f),
                    PendingDiploDispatchKind.AllianceOffer => ((ushort)20, DispatchSeverity.Green, DispatchActionType.AcceptAlliance, 180f),
                    PendingDiploDispatchKind.ReliefRequest => ((ushort)21, DispatchSeverity.Yellow, DispatchActionType.SendReliefAid, 180f),
                    PendingDiploDispatchKind.EcoUltimatum => ((ushort)22, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 180f),
                    PendingDiploDispatchKind.WinterRaidDemand => ((ushort)23, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 180f),
                    PendingDiploDispatchKind.PeaceOffer => ((ushort)24, DispatchSeverity.Yellow, DispatchActionType.AcceptPeace, 180f),
                    PendingDiploDispatchKind.WarDeclared => ((ushort)25, DispatchSeverity.Red, DispatchActionType.OpenDrawer, 0f),
                    PendingDiploDispatchKind.VassalOffer => ((ushort)26, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 180f),
                    _ => ((ushort)27, DispatchSeverity.Red, DispatchActionType.OpenDrawer, 120f)
                };
                Snapshot.PushDispatch(cardId, sev, act, dd.SourceTeamId, grace, dd.WorldX, dd.WorldY, dd.SourceTeamId, dd.ExtraArg, deduplicate: true);
            }
        }

        Span<SimCore.Empire.PendingEmpireDispatch> empDispatches = stackalloc SimCore.Empire.PendingEmpireDispatch[8];
        int ec = _world.Empire.DrainPendingDispatches(empDispatches);

        Span<SimCore.Dungeons.PendingDungeonDispatch> dngDispatches = stackalloc SimCore.Dungeons.PendingDungeonDispatch[8];
        int dngC = _world.Dungeons.DrainPendingDispatches(dngDispatches);
        for (int i = 0; i < dngC; i++)
        {
            ref readonly var dd = ref dngDispatches[i];
            ushort cid = dd.Kind == SimCore.Dungeons.PendingDungeonDispatchKind.CoopAllyEntered ? (ushort)118 : (ushort)119;
            DispatchSeverity sev = dd.Kind == SimCore.Dungeons.PendingDungeonDispatchKind.CoopAllyEntered ? DispatchSeverity.Yellow : DispatchSeverity.Green;
            Snapshot.PushDispatch(cid, sev, DispatchActionType.JumpCamera, (short)dd.VaultPoiId, dd.Kind == SimCore.Dungeons.PendingDungeonDispatchKind.CoopAllyEntered ? 90f : 6f, dd.WorldX, dd.WorldY);
        }

        Span<SimCore.Exploration.PendingWaygateDispatch> wgDispatches = stackalloc SimCore.Exploration.PendingWaygateDispatch[8];
        int wgC = _world.Waygates.DrainPendingDispatches(wgDispatches);
        for (int i = 0; i < wgC; i++)
        {
            ref readonly var wd = ref wgDispatches[i];
            (ushort cid, DispatchSeverity sev, DispatchActionType act, float grace) = wd.Kind switch
            {
                SimCore.Exploration.PendingWaygateDispatchKind.WaygateSurge => ((ushort)18, DispatchSeverity.Red, DispatchActionType.JumpCamera, 45f),
                SimCore.Exploration.PendingWaygateDispatchKind.CodexSetComplete => ((ushort)120, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 6f),
                SimCore.Exploration.PendingWaygateDispatchKind.WaygateDormant => ((ushort)121, DispatchSeverity.Yellow, DispatchActionType.JumpCamera, 180f),
                _ => ((ushort)122, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 6f)
            };
            Snapshot.PushDispatch(cid, sev, act, (short)wd.TargetId, grace, wd.WorldX, wd.WorldY);
        }
        for (int i = 0; i < ec; i++)
        {
            ref readonly var ed = ref empDispatches[i];
            if (ed.TeamId != _playerTeamId && ed.TeamId != 255) continue;
            (ushort cardId, DispatchSeverity sev, DispatchActionType act, float grace) = ed.Kind switch
            {
                SimCore.Empire.PendingEmpireDispatchKind.EraAscended => ((ushort)57, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 8f),
                SimCore.Empire.PendingEmpireDispatchKind.BeastHatched => ((ushort)58, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 10f),
                SimCore.Empire.PendingEmpireDispatchKind.BeastHungry => ((ushort)59, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 90f),
                SimCore.Empire.PendingEmpireDispatchKind.MiracleReady => ((ushort)60, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 12f),
                SimCore.Empire.PendingEmpireDispatchKind.RaceJoined => ((ushort)61, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 8f),
                SimCore.Empire.PendingEmpireDispatchKind.AuxUnlocked => ((ushort)62, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 8f),
                SimCore.Empire.PendingEmpireDispatchKind.UnityFestivalRelic => ((ushort)63, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 10f),
                _ => ((ushort)64, DispatchSeverity.Yellow, DispatchActionType.HoldFestival, 120f)
            };
            Snapshot.PushDispatch(cardId, sev, act, ed.TargetId, grace, ed.WorldX, ed.WorldY, ed.TeamId, ed.ExtraArg, deduplicate: true);
        }

        if (_world.Director.PendingDispatchCount > 0)
        {
            Span<SimCore.Campaign.PendingDirectorDispatch> dirDispatches = stackalloc SimCore.Campaign.PendingDirectorDispatch[8];
            int dirc = _world.Director.DrainPendingDispatches(dirDispatches);
            for (int i = 0; i < dirc; i++)
            {
                ref readonly var dd = ref dirDispatches[i];
                if (dd.TeamId != _playerTeamId && dd.TeamId != 255) continue;
                ref readonly var tmpl = ref DispatchCatalog.Get(dd.DispatchCardId);
                Snapshot.PushDispatch(dd.DispatchCardId, tmpl.Severity, tmpl.DefaultAction,
                    (short)dd.SourceEventOrContractId, tmpl.DefaultGraceSec, dd.WorldX, dd.WorldY,
                    dd.TeamId, dd.ExtraArg, deduplicate: true);
            }
        }
    }
}
