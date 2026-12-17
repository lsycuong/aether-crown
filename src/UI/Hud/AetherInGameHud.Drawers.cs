using System;
using Godot;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private Control _drawerOverlay = null!;
    private PanelContainer _drawerFrame = null!;
    private TextureRect _drawerIcon = null!;
    private Label _drawerTitleLbl = null!;
    private CheckBox _drawerAutoPauseChk = null!;
    private HBoxContainer _drawerSubTabRow = null!;
    private PanelContainer _drawerContentCard = null!;
    private VBoxContainer _drawerStubBody = null!;
    private bool _autoPauseOnDrawer = true;
    private int _activeSubTab;

    private static readonly (string Title, string Icon, string[] SubTabs, string[] StubSpecs)[] DrawerDefs =
    {
        (
            "ROYAL COURT, LAW & DIPLOMACY (F6)", "ico_court",
            new[] { "Cabinet & Provinces", "Edicts & Tribunal", "Diplo, Mercs & Trade" },
            new[]
            {
                "• 4 Royal Cabinet Seats: Grand Marshal, High Treasurer, Agrarian Chancellor, High Prelate\n• Settlement Standing Orders (Iron Bastion / Sector Sweep / Convoy Shield / Mutual Aid)\n• Multiracial Policy Toggle (Integration / Autonomy / Assimilation — Phase 26)",
                "• 4-Column Royal Edict Ledger (Era-gated laws with Citizen Mood & Faith preview)\n• Royal Tribunal & Council of Races Grace Queue (Phase 16 — zero mid-battle popups)",
                "• Living AI Kingdoms Matrix (Relations, Prestige, Blood Debt, 10 Treaties & Espionage — Phase 05)"
            }
        ),
        (
            "SOCIETY, ACADEMY & DYNASTY (F7)", "ico_society",
            new[] { "4-Season Village Pulse", "Officer Academy", "Dynasty Family Tree", "Archaeology Codex" },
            new[]
            {
                "• 4-Season Rhythm (Spring -> Summer -> Autumn -> Winter frost warning)\n• Citizen Amenities: Kitchen Rations, Dance Square, Healing Shrine, Empty Tents, Nursery\n• Exception-First Alert Filter: Famine / Unrest / Plague / Strike villages pinned at top (Phase 24)",
                "• Mentor >= 4★ Pairing & Officer Promotion (Citizen Lv5 -> Commander)\n• Skill Reset & 3 Expedition Dispatch Slots (55%..95% success odds — Phase 23)",
                "• Multi-Generation Dynasty Lineage (I -> II -> III) & Retired Elder Advisors\n• Succession Preview: 100% Stars (1★-5★), 6 Gear Slots & Skills preserved cleanly",
                "• 6 Codex Sets (24 Fragments across Monoliths & 8 Biome Dioramas)\n• 3 Active World Secrets & Waygate Network Status (Phase 21)"
            }
        ),
        (
            "RUNIC FORGE & WAR-FORGE (F8)", "ico_forge",
            new[] { "Commander 6-Slot Gear", "Runic Forge", "War-Forge Chassis" },
            new[]
            {
                "• KPAH 5-Class Hero Preview + 6 Gear Slots ([1]..[6]) with 2/4 & 4/4 Set Bonuses\n• 256-Slot Bag + Smart Auto-Equip + Auto-Salvage + 32-Slot Overflow Chest (Phase 07)",
                "• +0..+5 Enhancement (100% Guaranteed Success), Sub-stat Reforge, 7 Boss Relics & Heirloom Seal",
                "• Custom Golem / War-Engine Chassis Assembly + 12 Tactical Runes (AntiArmor / AntiAir / Siege — Phase 19)"
            }
        ),
        (
            "DRAGON HATCHERY & SANCTUARY (F9)", "ico_hatchery",
            new[] { "Egg Incubators & Stables", "Guardian Deity Shrine" },
            new[]
            {
                "• 4-6 Active Egg Incubator Nests (Hatch %, Thermal & Elemental Feed gauges)\n• Adult Dragon & Beast Roster (1-Click Assign to Commander Slot [3] or Convoy Guard — Phase 25)",
                "• Patron Deity Selection, Faith Meter (filled by Village Square Festivals) & 4 Miracles"
            }
        ),
        (
            "ASTRAL SPIRE SUMMONING (F10)", "ico_spire",
            new[] { "Sovereign Hero Banner", "Relic & Rune Banner", "Standard Crowns Banner" },
            new[]
            {
                "• Clean Zero-Paywall Summon Hall: Glory Tokens & Mythic Pity (0 / 50) + Epic Pity (0 / 10)\n• [100% Wishlist Hero] selector directly on main spire + [1x] / [10x] / [Space Skip]",
                "• Relic Cores Banner: Blueprint & Runic Matrix Wishlist + Transparent Drop Rate Table",
                "• Crowns Weekly Banner (0 / 15 weekly cap) + Immortal Crest Exchange for post-5★ shards"
            }
        )
    };

    private void BuildEmpireDrawerShell()
    {
        _drawerOverlay = new Control
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _drawerOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_drawerOverlay);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _drawerOverlay.AddChild(center);

        _drawerFrame = new PanelContainer
        {
            CustomMinimumSize = new Vector2(900, 520),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _drawerFrame.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(18, 16, 0.97f));
        center.AddChild(_drawerFrame);

        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 10);
        _drawerFrame.AddChild(outer);

        // Header
        var hdr = new HBoxContainer();
        hdr.AddThemeConstantOverride("separation", 10);
        outer.AddChild(hdr);

        _drawerIcon = new TextureRect
        {
            CustomMinimumSize = new Vector2(24, 24),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        hdr.AddChild(_drawerIcon);

        _drawerTitleLbl = _theme.CreateLabel("", 19, AetherTheme.TextGold, bold: true, title: true);
        _drawerTitleLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        hdr.AddChild(_drawerTitleLbl);

        _drawerAutoPauseChk = new CheckBox
        {
            Text = T("drawer.autopause", "Auto-Pause"),
            ButtonPressed = _autoPauseOnDrawer,
            TooltipText = T("tooltip.drawer_autopause", "Pause battle simulation while reviewing Empire Drawers")
        };
        _drawerAutoPauseChk.Toggled += on => _autoPauseOnDrawer = on;
        hdr.AddChild(_drawerAutoPauseChk);

        Button closeBtn = _theme.CreateButton(T("drawer.close", "Close (Esc)"), "danger", 13, null, CloseActiveDrawer);
        closeBtn.CustomMinimumSize = new Vector2(110, 34);
        hdr.AddChild(closeBtn);

        // Sub-tabs row
        _drawerSubTabRow = new HBoxContainer();
        _drawerSubTabRow.AddThemeConstantOverride("separation", 6);
        outer.AddChild(_drawerSubTabRow);

        // Body card
        _drawerContentCard = new PanelContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerContentCard.AddThemeStyleboxOverride("panel", _theme.PanelParchment(18, 16, 0.96f));
        outer.AddChild(_drawerContentCard);

        _drawerStubBody = new VBoxContainer();
        _drawerStubBody.AddThemeConstantOverride("separation", 10);
        _drawerContentCard.AddChild(_drawerStubBody);
    }

    public void ToggleDrawer(EmpireDrawerKind kind)
    {
        if (Snapshot.ActiveDrawer == kind)
        {
            CloseActiveDrawer();
            return;
        }
        Snapshot.SetActiveDrawer(kind);
        _activeSubTab = 0;
        if (_toastPanel != null) _toastPanel.Visible = false;
        RefreshDrawerContents();
        _drawerOverlay.Visible = true;
    }

    public void CloseActiveDrawer()
    {
        Snapshot.SetActiveDrawer(EmpireDrawerKind.None);
        if (_drawerOverlay != null) _drawerOverlay.Visible = false;
    }

    public void OpenDrawerSubTab(EmpireDrawerKind kind, int subTab)
    {
        Snapshot.SetActiveDrawer(kind);
        _activeSubTab = Math.Max(0, subTab);
        if (_toastPanel != null) _toastPanel.Visible = false;
        RefreshDrawerContents();
        if (_drawerOverlay != null) _drawerOverlay.Visible = true;
    }

    private void RefreshDrawerContents()
    {
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.None) return;
        int idx = Math.Clamp((int)Snapshot.ActiveDrawer, 0, DrawerDefs.Length - 1);
        var def = DrawerDefs[idx];

        _drawerTitleLbl.Text = T($"drawer.{idx}.title", def.Title);
        _drawerIcon.Texture = _uiAtlas.GetIcon(def.Icon);
        if (_drawerAutoPauseChk != null) _drawerAutoPauseChk.Text = T("drawer.autopause", "Auto-Pause");

        Vector2 vp = GetViewport().GetVisibleRect().Size;
        if (vp.X > 100f && vp.Y > 100f)
        {
            if (IsMobileLayout)
            {
                Rect2I safe = GetEffectiveSafeArea();
                _drawerFrame.CustomMinimumSize = new Vector2(MathF.Max(280f, safe.Size.X - 16f), MathF.Max(220f, safe.Size.Y - 16f));
            }
            else
            {
                float scale = (_world?.Dungeons.IsCoopMode ?? false) ? 0.85f : 0.88f;
                _drawerFrame.CustomMinimumSize = new Vector2(MathF.Min(960f, vp.X * scale), MathF.Min(560f, vp.Y * (scale - 0.04f)));
            }
        }

        foreach (Node ch in _drawerSubTabRow.GetChildren())
        {
            _drawerSubTabRow.RemoveChild(ch);
            ch.QueueFree();
        }
        for (int i = 0; i < def.SubTabs.Length; i++)
        {
            int tabIdx = i;
            Button b = _theme.CreateButton(T($"drawer.{idx}.tab.{i}", def.SubTabs[i]), i == _activeSubTab ? "primary" : "wood", 13, null, () =>
            {
                _activeSubTab = tabIdx;
                RefreshDrawerContents();
            });
            b.CustomMinimumSize = new Vector2(180, 34);
            _drawerSubTabRow.AddChild(b);
        }

        foreach (Node ch in _drawerStubBody.GetChildren())
        {
            _drawerStubBody.RemoveChild(ch);
            ch.QueueFree();
        }

        int sub = Math.Clamp(_activeSubTab, 0, def.StubSpecs.Length - 1);
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.RoyalCourt && sub == 0 && _world != null)
        {
            BuildLiveRoyalCourtContent();
            return;
        }
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.RoyalCourt && sub == 1 && _world != null)
        {
            BuildLiveGovernanceAndEnclavesContent();
            return;
        }
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.RoyalCourt && sub == 2 && _world != null)
        {
            BuildLiveDiplomacyAndIntelContent();
            return;
        }
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.Society && sub == 0 && _world != null)
        {
            BuildLiveSocietyPulseContent();
            return;
        }
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.Society && sub == 1 && _world != null)
        {
            BuildLiveAcademyAndExpeditionsTab();
            return;
        }
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.Society && sub == 2 && _world != null)
        {
            BuildLiveDynastyAndMonumentsTab();
            return;
        }
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.Society && sub == 3 && _world != null)
        {
            BuildLiveCodexAndSecretsContent();
            return;
        }
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.WarForge && _world != null)
        {
            BuildLiveForgeContent(sub);
            return;
        }
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.Hatchery && _world != null)
        {
            BuildLiveHatcheryContent(sub);
            return;
        }
        if (Snapshot.ActiveDrawer == EmpireDrawerKind.AstralSpire && _world != null)
        {
            BuildLiveAstralSpireContent(sub);
            return;
        }

        _drawerStubBody.AddChild(_theme.CreateLabel(def.SubTabs[sub], 17, AetherTheme.TextGold, bold: true));
        _drawerStubBody.AddChild(_theme.CreateLabel("[PHASE_09 STUB SHELL — Clean socket ready for upcoming Simulation Phases]", 12, AetherTheme.TextCyan, bold: true));

        Label specLbl = _theme.CreateLabel(def.StubSpecs[sub], 14, AetherTheme.TextPrimary);
        specLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _drawerStubBody.AddChild(specLbl);
    }

    private void BuildLiveSocietyPulseContent()
    {
        if (_world == null) return;
        ColonySimulationSystem col = _world.Colony;
        col.SyncToUiSnapshot(Snapshot, _playerTeamId);

        string seasonTxt = T($"season.{(int)col.CurrentSeason}", col.CurrentSeason.ToString());
        var hdrLbl = _theme.CreateLabel(
            $"{T("drawer.1.tab.0", "4-Season Village Pulse")}  •  {seasonTxt}  •  {T("hud.pop")}: {Snapshot.CitizenTotal}/{Snapshot.PopCap}  •  {T("hud.happiness")}: {Snapshot.HappinessAvg}%  •  Convoy: {Snapshot.ActiveConvoyCount}",
            14, AetherTheme.TextGold, bold: true);
        hdrLbl.TooltipText = T("tooltip.society_pulse", "Monitor food, mood, strikes, and tombstones across your settlements.");
        _drawerStubBody.AddChild(hdrLbl);

        var statLbl = _theme.CreateLabel(
            Tf("society.summary_line", "Births: {0}  •  Tombstones: {1} (+{2}% Prod)  •  Strikes: {3}  •  Sick: {4}  •  Deliveries: {5}",
                col.VisualBirthCount, Snapshot.TotalTombstoneCount, Math.Min(5, (int)Snapshot.TotalTombstoneCount) * 2,
                Snapshot.TotalStrikeCount, Snapshot.TotalSickCount, col.TotalConvoyDeliveries),
            12, Snapshot.TotalStrikeCount > 0 ? AetherTheme.TextDanger : AetherTheme.TextCyan, bold: true);
        statLbl.TooltipText = T("tooltip.tombstones", "Each Heritage Tombstone grants +2% village production (max +10%). Strikes stop work until fed or entertained.");
        _drawerStubBody.AddChild(statLbl);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);

        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(list);

        for (int i = 0; i < Snapshot.SettlementCount; i++)
        {
            SettlementSummaryState s = Snapshot.Settlements[i];
            if (!s.Active) continue;
            int sid = s.SettlementId;

            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(10, 8, 0.94f));
            list.AddChild(card);

            var colBox = new VBoxContainer();
            colBox.AddThemeConstantOverride("separation", 6);
            card.AddChild(colBox);

            string flagsTxt = s.StrikeCount > 0
                ? T("society.status_strike", "STRIKE!")
                : ((s.StatusMask & (byte)SettlementStatusFlags.Famine) != 0 ? T("society.status_famine", "FAMINE!") : T("society.status_stable", "Stable"));
            Color hdrCol = s.StrikeCount > 0 || (s.StatusMask & (byte)SettlementStatusFlags.Famine) != 0 ? AetherTheme.TextDanger : AetherTheme.TextGold;
            colBox.AddChild(_theme.CreateLabel(
                $"{Tf("colony.village_name", "Settlement #{0}", sid + 1)} [Lv {Math.Max((byte)1, s.MainHallLevel)}/10 · T{s.Tier}]  •  {T("hud.pop")} {s.Population}/{s.PopCap}  •  {T("hud.rations")} {s.Rations}  •  {T("hud.alloy")} {s.Alloy}  •  {T("hud.happiness")} {s.AvgMood}%  •  [{flagsTxt}]",
                12, hdrCol, bold: true));

            var btnRow = new GridContainer { Columns = 4 };
            btnRow.AddThemeConstantOverride("h_separation", 6);
            btnRow.AddThemeConstantOverride("v_separation", 4);
            colBox.AddChild(btnRow);

            Button AddSocBtn(string label, Action act, string fam = "wood", string tip = "")
            {
                Button b = _theme.CreateButton(label, fam, 11, null, () => { act(); RefreshDrawerContents(); }, padX: 6);
                b.CustomMinimumSize = new Vector2(110, 28);
                if (!string.IsNullOrEmpty(tip)) b.TooltipText = tip;
                btnRow.AddChild(b);
                return b;
            }

            AddSocBtn(T("colony.btn.build_farm", "+Farm"), () => col.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.Farm4Season));
            AddSocBtn(T("colony.btn.build_kitchen", "+Kitchen"), () => col.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.Kitchen));
            AddSocBtn(T("colony.btn.build_tent", "+Tent"), () => col.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.Tent));
            AddSocBtn(T("colony.btn.build_dance", "+Dance"), () => col.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.DanceFloor));
            AddSocBtn(T("colony.btn.build_hospital", "+Sanctum"), () => col.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.HospitalSanctum));
            AddSocBtn(T("colony.btn.build_ward", "+Ward"), () => col.TryConstructColonyBuilding(_world, sid, ColonyBuildingKind.WardBanner));
            AddSocBtn(T("colony.btn.festival", "Festival"), () => col.TryHoldFestival(_world, sid), "primary");
            byte curHallLv = Math.Max((byte)1, s.MainHallLevel);
            if (curHallLv < SettlementStore.MaxMainHallLevel)
                AddSocBtn(s.IsMainHallUpgrading != 0 ? $"Lv {curHallLv + 1} ({s.MainHallUpgradeProgressPct}%)" : Tf("colony.btn.upgrade_lv", "Upgrade Lv {0}", curHallLv + 1), () => col.TryStartMainHallUpgrade(_world, sid), "primary");
            AddSocBtn(T("society.btn.jump", "Focus"), () =>
            {
                CloseActiveDrawer();
                _camera?.FocusWorldPoint(new Vector2(s.WorldX, s.WorldY), zoom: 1.55f);
            });
        }

        // Citizen Career Potential[6] & Direct Job Assignment Roster
        list.AddChild(_theme.CreateLabel(
            T("society.career_hdr", "Citizen Careers & Potential[6] (Click Job to Lock/Switch • Youth Auto-Pick at Age 12)"),
            13, AetherTheme.TextGold, bold: true));

        int shownCitizens = 0;
        for (int ci = 0; ci < col.VisualCitizenCount && shownCitizens < 24; ci++)
        {
            ref readonly var u = ref col.Citizens[ci];
            if (u.Alive == 0 || (!_isSandboxMode && u.TeamId != _playerTeamId)) continue;
            shownCitizens++;
            int citizenIdx = ci;

            var cCard = new PanelContainer();
            cCard.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(8, 6, 0.92f));
            list.AddChild(cCard);

            var cCol = new VBoxContainer();
            cCol.AddThemeConstantOverride("separation", 4);
            cCard.AddChild(cCol);

            string grp = u.AgeGroup == CitizenAgeGroup.Child
                ? Tf("sel.citizen.child", "Child ({0}y)", u.AgeYears)
                : (u.AgeGroup == CitizenAgeGroup.Elder ? Tf("sel.citizen.elder", "Elder ({0}y)", u.AgeYears) : (u.Gender == CitizenGender.Male ? T("sel.citizen.gender_m", "Male") : T("sel.citizen.gender_f", "Female")) + $" {u.AgeYears}");
            string jName = T($"job.{(int)u.JobId}", ColonySimulationSystem.GetJobDisplayName(u.JobId));
            string lockStr = u.JobManualLock != 0 ? $" {T("sel.citizen.lock", "[LOCK]")}" : $" [{T("sel.citizen.auto", "Auto")}]";
            float spdPct = ColonySimulationSystem.GetJobSpeedBonus(u.JobId, u.JobLevel) * 100f;
            float yldPct = ColonySimulationSystem.GetJobYieldBonus(u.JobId, u.JobLevel) * 100f;

            cCol.AddChild(_theme.CreateLabel(
                $"#{ci + 1} {grp}  •  {jName} Lv.{u.JobLevel}{lockStr}  •  ★ {u.Pot0}/{u.Pot1}/{u.Pot2}/{u.Pot3}/{u.Pot4}/{u.Pot5}  •  +{spdPct:0}%Spd/+{yldPct:0}%Yld",
                11, u.AgeGroup == CitizenAgeGroup.Child ? AetherTheme.TextCyan : AetherTheme.TextPrimary, bold: true));

            var jRow = new HBoxContainer();
            jRow.AddThemeConstantOverride("separation", 4);
            cCol.AddChild(jRow);

            for (int j = 1; j <= VisualCitizenSlot.CareerCount; j++)
            {
                var job = (CitizenJobKind)j;
                bool active = u.JobId == job;
                Button jb = _theme.CreateButton(
                    $"{T($"job.{j}", ColonySimulationSystem.GetJobDisplayName(job))} ({u.GetPotentialAt(j - 1)}★)",
                    active ? "primary" : "wood", 10, null,
                    () =>
                    {
                        if (col.TryAssignCitizenJob(citizenIdx, job, lockManual: true))
                        {
                            Snapshot.SelectedCitizenIdx = citizenIdx;
                            _lastStructHash = int.MinValue;
                            RefreshDrawerContents();
                        }
                    }, padX: 4);
                jb.CustomMinimumSize = new Vector2(88, 26);
                jRow.AddChild(jb);
            }

            Button jumpBtn = _theme.CreateButton(T("society.btn.select", "Select"), "wood", 10, null, () =>
            {
                Snapshot.SelectedCitizenIdx = citizenIdx;
                _lastStructHash = int.MinValue;
                CloseActiveDrawer();
                ref readonly var cu = ref col.Citizens[citizenIdx];
                _camera?.FocusWorldPoint(new Vector2(cu.PosX, cu.PosY), zoom: 1.65f);
            }, padX: 6);
            jumpBtn.CustomMinimumSize = new Vector2(64, 26);
            jRow.AddChild(jumpBtn);
        }
    }
}
