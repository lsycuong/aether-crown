using System;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Empire;

namespace AetherCrown.UI;

public sealed partial class AetherInGameHud
{
    private short _forgeSelectedCmdId = -1;
    private int _hatchBreedAIdx = -1;

    private short ResolveTeamCommander(CommanderStore cs)
    {
        if (_forgeSelectedCmdId >= 0 && _forgeSelectedCmdId < cs.CommanderCount &&
            cs.Commanders[_forgeSelectedCmdId].Active != 0 && cs.Commanders[_forgeSelectedCmdId].TeamId == _playerTeamId)
            return _forgeSelectedCmdId;
        _forgeSelectedCmdId = FindNextTeamCommanderId(cs, _playerTeamId, -1);
        return _forgeSelectedCmdId;
    }

    private void BuildLiveForgeContent(int sub)
    {
        if (_world == null) return;
        EmpireProgressionSystem emp = _world.Empire;
        CommanderStore cs = _world.Commanders.Store;
        short cmdId = ResolveTeamCommander(cs);
        ref var fs = ref emp.ForgeStates[_playerTeamId];
        float smithBonus = EmpireProgressionSystem.GetTeamBlacksmithEfficiencyBonus(_world, _playerTeamId);

        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 8);
        _drawerStubBody.AddChild(topRow);

        string cmdLabel = cmdId >= 0 ? $"Commander: {cs.Commanders[cmdId].Archetype} Lv{cs.Commanders[cmdId].Level} (Gen {Math.Max(1, (int)cs.Commanders[cmdId].GenerationNumber)})" : "Commander: None";
        topRow.AddChild(_theme.CreateLabel(cmdLabel, 12, AetherTheme.TextGold, bold: true));
        Button nextCmdBtn = _theme.CreateButton("Next Cmd", "wood", 11, null, () =>
        {
            _forgeSelectedCmdId = FindNextTeamCommanderId(cs, _playerTeamId, cmdId);
            RefreshDrawerContents();
        });
        nextCmdBtn.CustomMinimumSize = new Vector2(82, 26);
        topRow.AddChild(nextCmdBtn);
        topRow.AddChild(_theme.CreateLabel($"Blacksmith Career: +{smithBonus * 100f:0}% (Cap +30%) | Shards: {_world.Ecology.TeamLoot[_playerTeamId].RelicShards}", 11, AetherTheme.TextCyan));

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);

        if (sub == 0)
        {
            if (cmdId >= 0)
            {
                CommanderSoftCappedStats stats = emp.ComputeCommanderSoftCappedStats(_world, cmdId);
                ref readonly var cmd = ref cs.Commanders[cmdId];
                var gearCard = AddSectionCard(list);
                string kpahGearDesc = "KPAH 5-Class";
                if (cmd.UnitSlot >= 0 && (uint)cmd.UnitSlot < SimCore.UnitStore.Capacity && _world.Actors.UnitProfiles[cmd.UnitSlot].Enabled != 0)
                {
                    ref readonly var ap = ref _world.Actors.UnitProfiles[cmd.UnitSlot];
                    kpahGearDesc = $"{GetClassAndElementLabel(ap.ClassId)} | {GetWeaponName(ap.ClassId, ap.WeaponStyleId)} +{ap.EnhanceLevel}";
                }
                var gHdr = _theme.CreateLabel(
                    $"SOFT-CAPPED GEAR & KPAH RIG | {kpahGearDesc}", 11, AetherTheme.TextCyan, bold: true);
                gHdr.TooltipText = T("tooltip.forge_cap");
                gearCard.AddChild(gHdr);
                gearCard.AddChild(_theme.CreateLabel(
                    $"DPS +{stats.WeaponDpsMult * 100f:0.0}%/22%  |  EHP +{stats.ArmorEhpMult * 100f:0.0}%/25%  |  CDR {stats.CooldownReduction * 100f:0.0}%/20%  |  DR {stats.DirectDmgReduction * 100f:0.0}%/60%  |  Spd +{stats.MoveSpeedBonus * 100f:0.0}%/30%",
                    11, AetherTheme.TextPrimary));
            }

            var autoRow = new HBoxContainer();
            autoRow.AddThemeConstantOverride("separation", 6);
            autoRow.AddChild(_theme.CreateLabel("Auto-Salvage:", 11, AetherTheme.TextMuted));
            for (int r = 0; r < 3; r++)
            {
                int bit = 1 << r;
                string lbl = r == 0 ? "Common" : (r == 1 ? "Uncommon" : "Rare");
                bool on = (fs.AutoSalvageMask & bit) != 0;
                Button tog = _theme.CreateButton($"{lbl}: {(on ? "ON" : "OFF")}", on ? "primary" : "wood", 10, null, () =>
                {
                    _world.Empire.ForgeStates[_playerTeamId].AutoSalvageMask ^= (byte)bit;
                    RefreshDrawerContents();
                });
                tog.CustomMinimumSize = new Vector2(88, 24);
                autoRow.AddChild(tog);
            }
            list.AddChild(autoRow);

            int invBase = _playerTeamId * EmpireProgressionSystem.InventoryCapacity;
            int shown = 0;
            for (int i = 0; i < EmpireProgressionSystem.InventoryCapacity && shown < 14; i++)
            {
                ref readonly var it = ref emp.Inventory[invBase + i];
                if (it.ItemUid == 0) continue;
                shown++;
                int idx = i;
                ref readonly var spec = ref EmpireCatalogs.GetItemSpec(it.CatalogId);
                string itemName = spec.Name;
                var rowCard = AddSectionRow(list);
                string eqTag = it.EquippedByCommander >= 0 ? $" [EQ #{it.EquippedByCommander}]" : "";
                string seal = (it.Flags & ItemFlags.Heirloom) != 0 ? " [Heirloom]" : "";
                rowCard.AddChild(_theme.CreateLabel($"{itemName} ({it.Rarity} +{it.TemperLevel}){eqTag}{seal}", 11, it.Rarity >= ItemRarity.Mythic ? AetherTheme.TextGold : AetherTheme.TextPrimary));
                if (cmdId >= 0)
                {
                    Button eqBtn = _theme.CreateButton(T("forge.equip", "Equip"), "primary", 10, null, () =>
                    {
                        if (_world.Empire.TryEquipItemToCommander(_world, _playerTeamId, idx, cmdId))
                        {
                            ShowToast($"{T("forge.equip")}: {itemName}");
                            RefreshDrawerContents();
                        }
                    });
                    eqBtn.CustomMinimumSize = new Vector2(64, 24);
                    rowCard.AddChild(eqBtn);
                }
                Button tmpBtn = _theme.CreateButton(T("forge.temper", "+Temper"), "wood", 10, null, () =>
                {
                    ShowToast(_world.Empire.TryTemperItem(_world, _playerTeamId, idx) ? "+1 (100%)!" : "Max +5 / Shards");
                    RefreshDrawerContents();
                });
                tmpBtn.CustomMinimumSize = new Vector2(80, 24);
                rowCard.AddChild(tmpBtn);
                if (it.EquippedByCommander < 0)
                {
                    Button salBtn = _theme.CreateButton(T("forge.salvage", "Salvage75%"), "wood", 10, null, () =>
                    {
                        if (_world.Empire.TrySalvageItem(_world, _playerTeamId, idx)) ShowToast("75% Shards");
                        RefreshDrawerContents();
                    });
                    salBtn.CustomMinimumSize = new Vector2(90, 24);
                    rowCard.AddChild(salBtn);
                }
            }
            if (shown == 0) list.AddChild(_theme.CreateLabel("Bag empty — run Runic Forge tab or Arcane Reliquary in Spire.", 11, AetherTheme.TextMuted));
        }
        else if (sub == 1)
        {
            var craftHdr = _theme.CreateLabel(T("forge.craft_hdr"), 11, AetherTheme.TextCyan, bold: true);
            list.AddChild(craftHdr);
            ushort[] craftIds = { 1, 2, 3, 6, 7, 19, 20, 23 };
            foreach (ushort catId in craftIds)
            {
                ushort targetCat = catId;
                ref readonly var spec = ref EmpireCatalogs.GetItemSpec(catId);
                string specName = spec.Name;
                bool isBoss = spec.IsBossRelic;
                var row = AddSectionRow(list);
                row.AddChild(_theme.CreateLabel($"{spec.Code}: {specName} ({spec.Slot}, +{spec.MainStatValue * 100f:0}%)", 11, isBoss ? AetherTheme.TextGold : AetherTheme.TextPrimary));
                Button cBtn = _theme.CreateButton(isBoss ? T("forge.craft_relic") : T("forge.craft_item"), "primary", 10, null, () =>
                {
                    int slot = _world.Empire.TryCraftTargetedItem(_world, _playerTeamId, targetCat, isBoss);
                    ShowToast(slot >= 0 ? $"Forged {specName}!" : "Need Shards/Materials");
                    if (slot >= 0 && cmdId >= 0) _world.Empire.TryEquipItemToCommander(_world, _playerTeamId, slot, cmdId);
                    RefreshDrawerContents();
                });
                cBtn.CustomMinimumSize = new Vector2(88, 26);
                row.AddChild(cBtn);
            }
        }
        else
        {
            BuildLiveWarForgeAssemblyTab(list);

            // Titan Drydock Deck Hardpoints (Session 11)
            int activeTitanIdx = -1;
            for (int ti = 0; ti < SimCore.Titans.TitanAndRailSystem.MaxTitans; ti++)
            {
                if (_world.Titans.Titans[ti].Active != 0 && _world.Titans.Titans[ti].TeamId == _playerTeamId)
                {
                    activeTitanIdx = ti;
                    break;
                }
            }
            if (activeTitanIdx >= 0)
            {
                int ti = activeTitanIdx;
                ref var titan = ref _world.Titans.Titans[ti];
                _world.Titans.GetBudgetUsage(_world, ti, out int usedS, out int maxS, out int pwr, out int maxPwr, out int wgt, out int maxWgt);
                string shareCode = _world.Titans.ExportLoadoutShareCode(_world, ti);
                list.AddChild(_theme.CreateLabel(
                    $"TITAN DRYDOCK ({titan.Archetype} · {titan.DeployState}) | Slots {usedS}/{maxS} | Power {pwr}/{maxPwr} | Weight {wgt}/{maxWgt} | Code: {shareCode}",
                    11, AetherTheme.TextGold, bold: true));
                var pRow = AddSectionRow(list);
                string[] presetNames = { "Preset: Siege", "Preset: Logistics", "Preset: Anti-Air" };
                for (int p = 0; p < 3; p++)
                {
                    int pi = p;
                    Button pb = _theme.CreateButton(presetNames[p], "primary", 10, null, () =>
                    {
                        _world.Titans.TryApplyPreset(_world, ti, pi);
                        ShowToast($"Applied {presetNames[pi]} to Titan!");
                        RefreshDrawerContents();
                    });
                    pb.CustomMinimumSize = new Vector2(118, 24);
                    pRow.AddChild(pb);
                }
                Button depBtn = _theme.CreateButton(titan.DeployState == SimCore.Titans.TitanDeployState.Deployed ? "Pack Up [D]" : "Deploy [D]", "wood", 10, null, () =>
                {
                    _world.Titans.BeginToggleDeploy(_world, ti);
                    RefreshDrawerContents();
                });
                depBtn.CustomMinimumSize = new Vector2(96, 24);
                pRow.AddChild(depBtn);
            }
            else
            {
                list.AddChild(_theme.CreateLabel("TITAN DRYDOCK: Build Strider, Crystal Rail, or Sky-Citadel to customize 24 Deck Modules.", 11, AetherTheme.TextMuted));
            }
        }
    }

    private void DrainTitansAndNavalDispatches()
    {
        if (_world == null) return;
        if (_world.Titans.PendingDispatchCount > 0)
        {
            Span<SimCore.Titans.PendingTitanDispatch> titanDispatches = stackalloc SimCore.Titans.PendingTitanDispatch[8];
            int tc = _world.Titans.DrainPendingDispatches(titanDispatches);
            for (int i = 0; i < tc; i++)
            {
                ref readonly var td = ref titanDispatches[i];
                if (td.TeamId != _playerTeamId && td.TeamId != 255) continue;
                ushort cardId = td.Kind == SimCore.Titans.PendingTitanDispatchKind.WreckSalvageRace ? (ushort)113 : (ushort)114;
                ref readonly var tmpl = ref DispatchCatalog.Get(cardId);
                Snapshot.PushDispatch(cardId, tmpl.Severity, tmpl.DefaultAction, -1, tmpl.DefaultGraceSec, td.WorldX, td.WorldY, td.TeamId, 0, deduplicate: true);
            }
        }

        if (_world.Naval.PendingDispatchCount > 0)
        {
            Span<SimCore.Naval.PendingNavalDispatch> navDispatches = stackalloc SimCore.Naval.PendingNavalDispatch[8];
            int nc = _world.Naval.DrainPendingDispatches(navDispatches);
            for (int i = 0; i < nc; i++)
            {
                ref readonly var nd = ref navDispatches[i];
                if (nd.TeamId != _playerTeamId && nd.TeamId != 255) continue;
                ushort cardId = nd.Kind switch
                {
                    SimCore.Naval.PendingNavalDispatchKind.CorsairTributeDemand => (ushort)115,
                    SimCore.Naval.PendingNavalDispatchKind.TidalFloodWarning => (ushort)116,
                    _ => (ushort)117
                };
                ref readonly var tmpl = ref DispatchCatalog.Get(cardId);
                Snapshot.PushDispatch(cardId, tmpl.Severity, tmpl.DefaultAction, nd.TargetId, tmpl.DefaultGraceSec, nd.WorldX, nd.WorldY, nd.TeamId, 0, deduplicate: true);
            }
        }
    }

    private void BuildLiveHatcheryContent(int sub)
    {
        if (_world == null) return;
        EmpireProgressionSystem emp = _world.Empire;
        ref var ef = ref emp.ErasAndFaith[_playerTeamId];

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);

        if (sub == 0)
        {
            int cap = emp.GetIncubatorNestCap(_playerTeamId);
            var hdrRow = AddSectionRow(list);
            hdrRow.AddChild(_theme.CreateLabel(Tf("hatchery.nests_hdr", "Incubator Nests: Cap {0}/6 | Total Eggs: {1}", cap, Snapshot.TotalEggs), 12, AetherTheme.TextGold, bold: true));
            bool af = ef.AutoFeedEnabled != 0;
            Button afBtn = _theme.CreateButton(Tf("colony.btn.autofeed", "Auto-Feed: {0}", af ? "ON" : "OFF"), af ? "primary" : "wood", 10, null, () =>
            {
                _world.Empire.ErasAndFaith[_playerTeamId].AutoFeedEnabled ^= 1;
                RefreshDrawerContents();
            });
            afBtn.CustomMinimumSize = new Vector2(110, 24);
            hdrRow.AddChild(afBtn);

            int incBase = _playerTeamId * EmpireProgressionSystem.IncubatorsPerTeam;
            for (int n = 0; n < cap; n++)
            {
                int nestIdx = n;
                ref readonly var nest = ref emp.Incubators[incBase + n];
                var row = AddSectionRow(list);
                if (nest.Active == 0)
                {
                    row.AddChild(_theme.CreateLabel(Tf("hatchery.empty", "Nest #{0}: Empty", n + 1), 11, AetherTheme.TextMuted));
                    Button insWolf = _theme.CreateButton(T("hatchery.inc_beast"), "wood", 10, null, () =>
                    {
                        ref readonly var efNow = ref _world.Empire.ErasAndFaith[_playerTeamId];
                        var sp = efNow.GetEggCount((int)BeastSpeciesId.Wolf) > 0 ? BeastSpeciesId.Wolf : BeastSpeciesId.Ibex;
                        if (_world.InstantBuildEnabled && efNow.GetEggCount((int)sp) == 0) _world.Empire.GrantEgg(_playerTeamId, sp, 1);
                        if (_world.Empire.InsertEggIntoIncubator(_world, _playerTeamId, sp) >= 0) ShowToast("Egg +1!");
                        RefreshDrawerContents();
                    });
                    Button insDrg = _theme.CreateButton(T("hatchery.inc_dragon"), "primary", 10, null, () =>
                    {
                        var sp = BeastSpeciesId.DragonFire;
                        if (_world.InstantBuildEnabled && _world.Empire.ErasAndFaith[_playerTeamId].GetEggCount((int)sp) == 0) _world.Empire.GrantEgg(_playerTeamId, sp, 1);
                        if (_world.Empire.InsertEggIntoIncubator(_world, _playerTeamId, sp) >= 0) ShowToast("Dragon Egg +1!");
                        else ShowToast("Need Dragon Egg");
                        RefreshDrawerContents();
                    });
                    insWolf.CustomMinimumSize = new Vector2(102, 24);
                    insDrg.CustomMinimumSize = new Vector2(110, 24);
                    row.AddChild(insWolf);
                    row.AddChild(insDrg);
                }
                else
                {
                    ref readonly var bSpec = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)nest.SpeciesId);
                    float pct = 100f * nest.ProgressTicks / Math.Max(1, (int)nest.TargetTicks);
                    string wobble = pct >= 75f ? " [!]" : "";
                    row.AddChild(_theme.CreateLabel($"#{n + 1}: {bSpec.DisplayName} {pct:0}%{wobble} | Fed={nest.FedCount}", 11, pct >= 75f ? AetherTheme.TextGold : AetherTheme.TextPrimary));
                    Button feedBtn = _theme.CreateButton(T("hatchery.feed"), "wood", 10, null, () =>
                    {
                        _world.Empire.TryFeedIncubator(_world, _playerTeamId, nestIdx);
                        RefreshDrawerContents();
                    });
                    Button hatchBtn = _theme.CreateButton(T("hatchery.hatch"), "primary", 10, null, () =>
                    {
                        _world.Empire.TryInstantHatchForTestOrSandbox(_world, _playerTeamId, nestIdx);
                        RefreshDrawerContents();
                    });
                    feedBtn.CustomMinimumSize = new Vector2(64, 24);
                    hatchBtn.CustomMinimumSize = new Vector2(68, 24);
                    row.AddChild(feedBtn);
                    row.AddChild(hatchBtn);
                }
            }

            list.AddChild(_theme.CreateLabel(T("hatchery.roster_hdr"), 11, AetherTheme.TextCyan, bold: true));
            int bstBase = _playerTeamId * EmpireProgressionSystem.BeastsPerTeam;
            short cmdId = ResolveTeamCommander(_world.Commanders.Store);
            for (int i = 0; i < EmpireProgressionSystem.BeastsPerTeam; i++)
            {
                ref readonly var b = ref emp.TamedBeasts[bstBase + i];
                if (b.Active == 0) continue;
                int bIdx = i;
                ref readonly var bSpec = ref EmpireCatalogs.GetBeastSpec((BeastSpeciesId)b.SpeciesId);
                string beastName = bSpec.DisplayName;
                string f1Tag = (b.Flags & BeastFlags.IsF1Hybrid) != 0 ? " [F1]" : "";
                string rebTag = (b.Flags & BeastFlags.RecoveringEgg) != 0 ? $" [REBIRTH {b.RecoverTicks / 30}s]" : "";
                var row = AddSectionRow(list);
                row.AddChild(_theme.CreateLabel($"{beastName}{f1Tag} | Bond {b.Bond}/100 | Role={b.Role}{rebTag}", 11, bSpec.IsDragon ? AetherTheme.TextGold : AetherTheme.TextPrimary));
                Button petBtn = _theme.CreateButton("+Bond", "wood", 9, null, () =>
                {
                    _world.Empire.TryNurtureBeast(_world, _playerTeamId, bIdx, 25);
                    RefreshDrawerContents();
                });
                petBtn.CustomMinimumSize = new Vector2(52, 22);
                row.AddChild(petBtn);

                if (cmdId >= 0)
                {
                    Button mBtn = _theme.CreateButton("Mount[3]", "wood", 9, null, () =>
                    {
                        ShowToast(_world.Empire.TryAssignBeastToCommanderMount(_world, _playerTeamId, bIdx, cmdId) ? "Mounted in Slot [3]!" : "Grow Juvenile first");
                        RefreshDrawerContents();
                    });
                    mBtn.CustomMinimumSize = new Vector2(62, 22);
                    row.AddChild(mBtn);
                }
                Button depBtn = _theme.CreateButton("Deploy", "primary", 9, null, () =>
                {
                    var ss = _world.Colony.Settlements;
                    float wx = 400f, wy = 400f;
                    for (int s = 0; s < ss.SettlementCount; s++)
                        if (ss.Active[s] && ss.OwnerTeam[s] == _playerTeamId) { wx = ss.PosX[s] + 48f; wy = ss.PosY[s] + 48f; break; }
                    var h = _world.Empire.TryDeployBeastCombat(_world, _playerTeamId, bIdx, wx, wy);
                    ShowToast(h.IsValid ? $"Deployed {beastName}!" : "Already deployed or Mythic cap/Rebirth");
                    RefreshDrawerContents();
                });
                depBtn.CustomMinimumSize = new Vector2(56, 22);
                row.AddChild(depBtn);

                if ((b.Flags & BeastFlags.RecoveringEgg) != 0)
                {
                    Button rBtn = _theme.CreateButton("Awaken", "primary", 9, null, () =>
                    {
                        _world.Empire.TryAwakenRebirthEgg(_world, _playerTeamId, bIdx);
                        RefreshDrawerContents();
                    });
                    rBtn.CustomMinimumSize = new Vector2(56, 22);
                    row.AddChild(rBtn);
                }
                else
                {
                    bool selA = _hatchBreedAIdx == bIdx;
                    Button f1Btn = _theme.CreateButton(selA ? "BreedA*" : "F1Pair", selA ? "primary" : "wood", 9, null, () =>
                    {
                        if (_hatchBreedAIdx < 0 || _hatchBreedAIdx == bIdx) { _hatchBreedAIdx = selA ? -1 : bIdx; }
                        else
                        {
                            int nSlot = _world.Empire.TryCrossbreedF1(_world, _playerTeamId, _hatchBreedAIdx, bIdx);
                            ShowToast(nSlot >= 0 ? "F1 Hybrid Egg laid in Nest!" : "Need Era III+, Bond>=70, non-F1 parents");
                            _hatchBreedAIdx = -1;
                        }
                        RefreshDrawerContents();
                    });
                    f1Btn.CustomMinimumSize = new Vector2(52, 22);
                    row.AddChild(f1Btn);
                }
            }
        }
        else // Guardian Deity Shrine
        {
            list.AddChild(_theme.CreateLabel(Tf("hatchery.deity_hdr", "PATRON DEITY SHRINE | Faith: {0} / {1} | Major CD: {2}s", ef.Faith, EmpireProgressionSystem.MaxFaith, ef.GlobalMiracleCdTicks / 30), 12, AetherTheme.TextGold, bold: true));
            for (int d = 0; d < EmpireCatalogs.MaxDeities; d++)
            {
                ref readonly var sp = ref EmpireCatalogs.Deities[d];
                GuardianDeityId deityId = sp.Deity;
                string deityName = sp.Name;
                bool chosen = ef.PatronDeityId == (byte)deityId;
                var row = AddSectionRow(list);
                row.AddChild(_theme.CreateLabel($"{deityName} — {sp.PassiveSummary}", 11, chosen ? AetherTheme.TextGold : AetherTheme.TextPrimary));
                Button selBtn = _theme.CreateButton(chosen ? "Patron*" : "Vow", chosen ? "primary" : "wood", 10, null, () =>
                {
                    ShowToast(_world.Empire.SelectPatronDeity(_world, _playerTeamId, deityId) ? $"Patron Deity: {deityName}" : "Need Unlock or Wait Swap CD");
                    RefreshDrawerContents();
                });
                selBtn.CustomMinimumSize = new Vector2(68, 24);
                row.AddChild(selBtn);
            }

            if (ef.PatronDeityId != 0)
            {
                ref readonly var cur = ref EmpireCatalogs.GetDeitySpec((GuardianDeityId)ef.PatronDeityId);
                string minorName = cur.MinorMiracleName;
                string majorName = cur.MajorMiracleName;
                var castRow = AddSectionRow(list);
                float tx = _camera?.Position.X ?? 400f, ty = _camera?.Position.Y ?? 400f;
                Button minBtn = _theme.CreateButton($"Minor: {minorName} (90F)", "wood", 10, null, () =>
                {
                    ShowToast(_world.Empire.TryCastMiracle(_world, _playerTeamId, 0, tx, ty) ? $"Cast {minorName}!" : "Need 90 Faith or Off CD");
                    RefreshDrawerContents();
                });
                Button majBtn = _theme.CreateButton($"Major: {majorName} (240F)", "primary", 10, null, () =>
                {
                    ShowToast(_world.Empire.TryCastMiracle(_world, _playerTeamId, 1, tx, ty) ? $"Cast {majorName}!" : "Need 240 Faith or Off CD");
                    RefreshDrawerContents();
                });
                minBtn.CustomMinimumSize = new Vector2(210, 28);
                majBtn.CustomMinimumSize = new Vector2(210, 28);
                castRow.AddChild(minBtn);
                castRow.AddChild(majBtn);
            }
        }
    }

    private VBoxContainer AddSectionCard(VBoxContainer parent)
    {
        var card = new PanelContainer();
        card.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(8, 6, 0.94f));
        parent.AddChild(card);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        card.AddChild(box);
        return box;
    }

    private HBoxContainer AddSectionRow(VBoxContainer parent)
    {
        var card = new PanelContainer();
        card.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(6, 4, 0.90f));
        parent.AddChild(card);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        card.AddChild(row);
        return row;
    }
}
