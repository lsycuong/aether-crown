using System;
using System.Text;
using Godot;
using AetherCrown.AI;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private void BuildLiveDiplomacyAndIntelContent()
    {
        if (_world == null || _brain == null) return;
        DiplomacySystem diplo = _brain.Diplomacy;
        EspionageSystem esp = _brain.Espionage;
        SettlementStore ss = _world.Colony.Settlements;

        int activeSpies = esp.GetActiveSpyCount(_playerTeamId);
        int activeKingdoms = 0;
        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            if (t == _playerTeamId) continue;
            if (_brain.States[t].IsAiControlled || _brain.Intel.Teams[t].Alive) activeKingdoms++;
        }

        _drawerStubBody.AddChild(_theme.CreateLabel(
            Tf("diplo.hdr", "LIVING KINGDOMS DIPLOMACY & SHADOW INTEL (F3)  •  Active: {0}  •  Spies: {1}/{2}", activeKingdoms, activeSpies, EspionageSystem.MaxSpymasterSlots),
            14, AetherTheme.TextGold, bold: true));

        var quickRow = new HBoxContainer();
        quickRow.AddThemeConstantOverride("separation", 8);
        _drawerStubBody.AddChild(quickRow);

        Button lensBtn = _theme.CreateButton(
            Snapshot.ActiveLens == MapOverlayLens.DiplomacyAndRaces ? T("diplo.lens_on", "Lens F3: ON") : T("diplo.lens_off", "Switch Lens F3 (Diplo)"),
            Snapshot.ActiveLens == MapOverlayLens.DiplomacyAndRaces ? "primary" : "wood",
            11, "ico_dispatch",
            () => { SetOverlayLens(MapOverlayLens.DiplomacyAndRaces); CloseActiveDrawer(); },
            padX: 8);
        lensBtn.CustomMinimumSize = new Vector2(170, 30);
        quickRow.AddChild(lensBtn);

        quickRow.AddChild(_theme.CreateLabel(
            T("diplo.axes", "3-Axis Matrix: Trust (-100..+100) · Threat · WarScore & Truce"),
            12, AetherTheme.TextCyan));

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);

        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(list);

        if (_world.Naval.HavenCount > 0)
        {
            var corsairHdr = _theme.CreateLabel(
                $"FREEBOOTER CORSAIRS & LETTERS OF MARQUE ({_world.Naval.HavenCount} Havens · Tide: {_world.Naval.CurrentTide})",
                12, AetherTheme.TextCyan, bold: true);
            list.AddChild(corsairHdr);
            int firstEnemy = -1;
            for (int et = 0; et < WWIntel.MaxTeams; et++)
                if (et != _playerTeamId && _brain.Intel.Teams[et].Alive && _world.AreTeamsHostile(_playerTeamId, et)) { firstEnemy = et; break; }

            for (int hIdx = 0; hIdx < _world.Naval.HavenCount; hIdx++)
            {
                ref readonly var hv = ref _world.Naval.Havens[hIdx];
                if (hv.Active == 0) continue;
                int hi = hIdx;
                var hRow = AddSectionRow(list);
                string nemTxt = hv.NemesisCommanderId > 0 ? $" · Nemesis #{hv.NemesisCommanderId}" : "";
                hRow.AddChild(_theme.CreateLabel(
                    $"Haven #{hi + 1} (T{hv.Tier} {(hv.SkyHaven != 0 ? "Sky" : "Sea")}) | Plunder {hv.PlunderPoolCrowns}/{hv.PlunderCapCrowns} C{nemTxt}",
                    11, hv.Alive != 0 ? AetherTheme.TextGold : AetherTheme.TextMuted));
                if (hv.Alive != 0)
                {
                    Button tribBtn = _theme.CreateButton("Pay Tribute (600s)", "wood", 10, null, () =>
                    {
                        ShowToast(_world.Naval.TryPayCorsairTribute(_world, _playerTeamId, hi) ? "Paid Corsair Tribute (600s safe)!" : "Insufficient Crowns");
                        RefreshDrawerContents();
                    });
                    tribBtn.CustomMinimumSize = new Vector2(126, 24);
                    hRow.AddChild(tribBtn);
                    if (firstEnemy >= 0)
                    {
                        int tgt = firstEnemy;
                        Button mqBtn = _theme.CreateButton("Marque I (450C)", "primary", 10, null, () =>
                        {
                            if (_world.Naval.TrySignLetterOfMarque(_world, _playerTeamId, tgt, hi, SimCore.Naval.MarqueTier.Tier1_Harass, out bool exp))
                                ShowToast(exp ? "Letter of Marque EXPOSED!" : "Corsair Marque signed silently!");
                            else
                                ShowToast("Cannot sign Marque");
                            RefreshDrawerContents();
                        });
                        mqBtn.CustomMinimumSize = new Vector2(116, 24);
                        hRow.AddChild(mqBtn);
                    }
                }
            }
        }

        var sbReasons = new StringBuilder(160);
        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            if (t == _playerTeamId) continue;
            AetherKingdomBrain.TeamState ks = _brain.States[t];
            WWIntel.TeamSnapshot snap = _brain.Intel.Teams[t];
            bool hasSettlement = HasTeamSettlement(ss, t);
            if (!snap.Alive && !hasSettlement && !ks.IsAiControlled) continue;
            if (!snap.Alive && !hasSettlement && ks.Strategic.SettlementCount == 0) continue;

            int tid = t;
            KingdomArchetypeDef arch = KingdomCatalog.Archetypes[ks.ArchetypeId % KingdomCatalog.Archetypes.Length];
            RelationPairState rel = diplo.GetPair(_playerTeamId, tid);
            byte threat = diplo.GetThreatFromTo(tid, _playerTeamId);
            byte grudge = diplo.GetGrudgeFromTo(tid, _playerTeamId);
            short warScore = diplo.GetWarScoreFromTo(_playerTeamId, tid);
            float spyNet = esp.GetSpyNetwork(_playerTeamId, tid);
            bool hasSpy = esp.HasSpyOn(_playerTeamId, tid);
            bool scouted = esp.IsScoutRevealed(_playerTeamId, tid);

            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(10, 8, 0.94f));
            list.AddChild(card);

            var colBox = new VBoxContainer();
            colBox.AddThemeConstantOverride("separation", 5);
            card.AddChild(colBox);

            Color statusCol = rel.Status switch
            {
                DiplomaticState.TotalWar => AetherTheme.TextDanger,
                DiplomaticState.Hostile => new Color(0.96f, 0.56f, 0.18f),
                DiplomaticState.TradePartner or DiplomaticState.MilitaryAlliance => AetherTheme.TextGreen,
                DiplomaticState.Vassal => AetherTheme.TextCyan,
                _ => AetherTheme.TextGold
            };

            string raceTxt = KingdomCatalog.GetRaceDisplayName(ks.Race);
            string lodTxt = ks.LodTier switch
            {
                SimLodTier.TierA_ActiveTactical => "LOD:A",
                SimLodTier.TierB_RegionalSkirmish => "LOD:B",
                _ => "LOD:C"
            };
            string truceTxt = rel.TruceTicksLeft > 0 ? $"  •  Truce {rel.TruceTicksLeft / 30}s" : "";
            string scoutTxt = scouted ? $"  •  Treasury {(int)_world.Economy.GetTeam(tid).Credits}" : "";

            colBox.AddChild(_theme.CreateLabel(
                $"{arch.KingdomName} ({raceTxt})  •  {arch.LeaderName}  •  [{rel.Status}]  •  {lodTxt}{truceTxt}{scoutTxt}",
                13, statusCol, bold: true));

            sbReasons.Clear();
            sbReasons.Append($"Trust {rel.Trust:+0;-0;0}  |  Threat {threat}  |  Grudge {grudge}  |  WarScore {warScore:+0;-0;0}  |  SpyNet {spyNet:0}%");
            if (rel.ReasonCount > 0)
            {
                sbReasons.Append("   •   Reasons: ");
                int showN = Math.Min(3, (int)rel.ReasonCount);
                for (int r = 0; r < showN; r++)
                {
                    DiplomaticReasonEntry re = DiplomacySystem.GetReasonAt(in rel, r);
                    if (r > 0) sbReasons.Append(", ");
                    sbReasons.Append($"{re.Kind}({re.Delta:+0;-0;0})");
                }
            }
            colBox.AddChild(_theme.CreateLabel(sbReasons.ToString(), 11, AetherTheme.TextPrimary));

            // Row 1: Diplomacy 3-Axis Actions
            var dipRow = new HBoxContainer();
            dipRow.AddThemeConstantOverride("separation", 5);
            colBox.AddChild(dipRow);

            Button AddActionBtn(HBoxContainer row, string txt, string fam, Action act, int minW = 86)
            {
                Button b = _theme.CreateButton(txt, fam, 11, null, () => { act(); RefreshDrawerContents(); }, padX: 6);
                b.CustomMinimumSize = new Vector2(minW, 28);
                row.AddChild(b);
                return b;
            }

            if (rel.Status != DiplomaticState.TotalWar)
            {
                AddActionBtn(dipRow, T("diplo.btn.trade", "Trade Pact"), (rel.Treaties & DiplomaticTreatyMask.TradePact) != 0 ? "primary" : "wood", () =>
                {
                    ShowToast(diplo.SignTreaty(_world, _playerTeamId, tid, DiplomaticTreatyMask.TradePact, _brain.States)
                        ? $"{arch.KingdomName}: OK"
                        : $"{arch.KingdomName}: Trust >= 5");
                }, 92);
                AddActionBtn(dipRow, T("diplo.btn.ally", "Alliance"), rel.Status == DiplomaticState.MilitaryAlliance ? "primary" : "wood", () =>
                {
                    ShowToast(diplo.SignTreaty(_world, _playerTeamId, tid, DiplomaticTreatyMask.MilitaryAlliance, _brain.States)
                        ? $"{arch.KingdomName}: OK!"
                        : $"{arch.KingdomName}: Trust >= 40");
                }, 82);
                AddActionBtn(dipRow, T("diplo.btn.aid", "Relief Aid"), "wood", () =>
                {
                    ShowToast(diplo.SendReliefAid(_world, _playerTeamId, tid, _brain.States)
                        ? $"{arch.KingdomName}: +25 Trust"
                        : "150 Crowns");
                }, 86);
                AddActionBtn(dipRow, T("diplo.btn.war", "Declare War"), "danger", () =>
                {
                    diplo.DeclareWar(_world, _playerTeamId, tid, _brain.States);
                    ShowToast($"{T("diplo.btn.war")}: {arch.KingdomName}!");
                }, 96);
            }
            else
            {
                AddActionBtn(dipRow, T("diplo.btn.peace", "Offer Peace"), "primary", () =>
                {
                    diplo.SignPeaceTreaty(_world, _playerTeamId, tid, vassalize: false);
                    ShowToast($"{T("diplo.btn.peace")}: {arch.KingdomName}");
                }, 96);
                AddActionBtn(dipRow, T("diplo.btn.vassal", "Vassalize (75WS)"), warScore >= 75 ? "primary" : "wood", () =>
                {
                    if (warScore >= 75)
                    {
                        diplo.SignPeaceTreaty(_world, _playerTeamId, tid, vassalize: true);
                        ShowToast($"{arch.KingdomName} -> Vassal!");
                    }
                    else ShowToast($"WarScore {warScore}/75");
                }, 122);
            }

            AddActionBtn(dipRow, T("society.btn.jump", "Focus"), "wood", () =>
            {
                CloseActiveDrawer();
                _camera?.FocusWorldPoint(new Vector2(snap.CenterX, snap.CenterY), zoom: 1.05f);
            }, 64);

            // Row 2: Espionage Shadow Network
            var spyRow = new HBoxContainer();
            spyRow.AddThemeConstantOverride("separation", 5);
            colBox.AddChild(spyRow);

            AddActionBtn(spyRow, hasSpy ? "Spy: ACTIVE" : "Assign Spy", hasSpy ? "primary" : "wood", () =>
            {
                bool on = esp.ToggleSpymaster(_playerTeamId, tid);
                ShowToast(on ? $"Spymaster infiltrating {arch.KingdomName}" : $"Recalled Spymaster from {arch.KingdomName}");
            }, 98);

            void AddSpyOpBtn(string label, EspionageOpKind op)
            {
                AddActionBtn(spyRow, label, "wood", () =>
                {
                    if (esp.TryExecuteOperation(_world, diplo, _brain.States, _playerTeamId, tid, op, out bool det))
                        ShowToast(det ? $"{op} executed (Spy DETECTED! -30 Trust)" : $"{op} executed covertly against {arch.KingdomName}");
                    else
                        ShowToast($"Need SpyNet/Crowns or cooldown active for {op}");
                }, 96);
            }

            AddSpyOpBtn("Scout (20)", EspionageOpKind.ScoutLedger);
            AddSpyOpBtn("Arson (45)", EspionageOpKind.GranaryArson);
            AddSpyOpBtn("Unrest (40)", EspionageOpKind.InciteUnrest);
            AddSpyOpBtn("Sabotage (70)", EspionageOpKind.SabotageSupply);
        }

        BuildMercAndTradeSection(list);
    }

    private static bool HasTeamSettlement(SettlementStore ss, int teamId)
    {
        for (int i = 0; i < ss.SettlementCount; i++)
            if (ss.Active[i] && ss.OwnerTeam[i] == teamId) return true;
        return false;
    }
}
