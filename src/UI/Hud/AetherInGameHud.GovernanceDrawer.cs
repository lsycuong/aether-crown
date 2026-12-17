using System;
using Godot;
using AetherCrown.IO;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Governance;
using AetherCrown.SimCore.Terraforming;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private Texture2D? _lawCouncilIconsTex;
    private int _previewLawBit = -1;

    private void LoadSession13UiTextures(RwAssetVfs vfs)
    {
        const string path = "assets/ui/aether_crown/law_council_icons_atlas.png";
        if (!vfs.Exists(path)) return;
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(vfs.ReadAllBytes(path)) != Error.Ok) return;
        if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);
        _lawCouncilIconsTex = ImageTexture.CreateFromImage(img);
    }

    private void DrainGovernanceAndTerraDispatches()
    {
        if (_world == null) return;

        Span<PendingGovernanceDispatch> govDispatches = stackalloc PendingGovernanceDispatch[8];
        int gc = _world.Governance.DrainPendingDispatches(govDispatches);
        for (int i = 0; i < gc; i++)
        {
            ref readonly var gd = ref govDispatches[i];
            if (gd.TeamId != _playerTeamId && gd.TeamId != 255) continue;
            (ushort cardId, DispatchSeverity sev, DispatchActionType act, float grace) = gd.Kind switch
            {
                PendingGovernanceDispatchKind.TribunalOpened => ((ushort)12, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 240f),
                PendingGovernanceDispatchKind.CouncilVoteOpened => ((ushort)13, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 240f),
                PendingGovernanceDispatchKind.LawTransitionShock => ((ushort)123, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 180f),
                _ => ((ushort)124, DispatchSeverity.Red, DispatchActionType.OpenDrawer, 30f)
            };
            Snapshot.PushDispatch(cardId, sev, act, gd.TargetId, grace, gd.WorldX, gd.WorldY, gd.TeamId, gd.ExtraArg, deduplicate: true);
        }

        Span<PendingTerraDispatch> terraDispatches = stackalloc PendingTerraDispatch[8];
        int tc = _world.Terraforming.DrainPendingDispatches(terraDispatches);
        for (int i = 0; i < tc; i++)
        {
            ref readonly var td = ref terraDispatches[i];
            if (td.TeamId != _playerTeamId && td.TeamId != 255) continue;
            (ushort cardId, DispatchSeverity sev, DispatchActionType act, float grace) = td.Kind switch
            {
                PendingTerraDispatchKind.CataclysmWarn => ((ushort)125, DispatchSeverity.Yellow, DispatchActionType.JumpCamera, 240f),
                PendingTerraDispatchKind.WinterRationWarn => ((ushort)126, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 180f),
                PendingTerraDispatchKind.BrittleIceCrack => ((ushort)127, DispatchSeverity.Red, DispatchActionType.JumpCamera, 15f),
                _ => ((ushort)128, DispatchSeverity.Red, DispatchActionType.JumpCamera, 12f)
            };
            Snapshot.PushDispatch(cardId, sev, act, td.TargetId, grace, td.WorldX, td.WorldY, td.TeamId, td.ExtraArg, deduplicate: true);
        }
    }

    private void BuildLiveGovernanceAndEnclavesContent()
    {
        if (_world == null) return;
        var gov = _world.Governance;
        ref readonly var law = ref gov.TeamLaws[_playerTeamId];
        byte era = _world.Empire.GetTeamEra(_playerTeamId);
        int cap = gov.GetEraLawLimit(_world, _playerTeamId);
        int activeCount = System.Numerics.BitOperations.PopCount(law.ActiveLawFlags);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(list);

        // 1. Header: Archetype Seal + Royal Influence + Rogue Hegemon Repentance
        var topCard = AddSectionCard(list);
        var hdrRow = new HBoxContainer();
        hdrRow.AddThemeConstantOverride("separation", 10);
        topCard.AddChild(hdrRow);

        if (_lawCouncilIconsTex != null)
        {
            int sealCol = (int)law.Archetype;
            var atlasTex = new AtlasTexture
            {
                Atlas = _lawCouncilIconsTex,
                Region = new Rect2(sealCol * 32f, 0f, 32f, 32f)
            };
            hdrRow.AddChild(new TextureRect
            {
                Texture = atlasTex,
                CustomMinimumSize = new Vector2(36, 36),
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            });
        }

        string archName = GovernanceCatalogs.ArchetypeNames[(int)law.Archetype];
        string rogueTxt = law.RogueTicksLeft > 0 ? $"  •  ROGUE HEGEMON ({law.RogueTicksLeft / 30}s)" : "";
        hdrRow.AddChild(_theme.CreateLabel(
            $"Archetype: {archName}  •  Royal Influence: {law.RoyalInfluence}/200  •  Active Edicts: {activeCount}/{cap} (Era {era}){rogueTxt}",
            12, law.RogueTicksLeft > 0 ? AetherTheme.TextDanger : AetherTheme.TextGold, bold: true));

        if (law.RogueTicksLeft > 0)
        {
            Button repBtn = _theme.CreateButton("Repent (800C + 30 Inf)", "danger", 10, null, () =>
            {
                ShowToast(gov.TryRepentRogueHegemon(_world, _playerTeamId)
                    ? "Re-admitted to Council of Races!"
                    : "Need 800C, 30 Inf, and repeal LAW_15 first");
                RefreshDrawerContents();
            });
            repBtn.CustomMinimumSize = new Vector2(160, 48);
            hdrRow.AddChild(repBtn);
        }

        // 2. Active Realm Tribunal (Zero Blocking Popups — Watchlist #7, >= 48dp buttons)
        var trbCard = AddSectionCard(list);
        if (law.Tribunal.CaseId != TribunalCaseId.None)
        {
            ref readonly var trbSpec = ref GovernanceCatalogs.GetTribunal(law.Tribunal.CaseId);
            trbCard.AddChild(_theme.CreateLabel(
                $"ACTIVE TRIBUNAL [{trbSpec.Code}]: {trbSpec.Title}  •  Grace: {law.Tribunal.GraceTicksLeft / 30}s",
                12, AetherTheme.TextGold, bold: true));

            var vRow = new HBoxContainer();
            vRow.AddThemeConstantOverride("separation", 8);
            trbCard.AddChild(vRow);

            string[] labels = { trbSpec.OptALabel, trbSpec.OptBLabel, trbSpec.OptCLabel };
            for (int c = 0; c < 3; c++)
            {
                int choice = c;
                Button vb = _theme.CreateButton(labels[c], c == trbSpec.DefaultChoice ? "primary" : "wood", 11, null, () =>
                {
                    gov.ResolveTribunal(_world, _playerTeamId, choice);
                    ShowToast($"Tribunal verdict issued: {labels[choice]}");
                    RefreshDrawerContents();
                });
                vb.CustomMinimumSize = new Vector2(180, 48);
                vRow.AddChild(vb);
            }
        }
        else
        {
            trbCard.AddChild(_theme.CreateLabel(
                $"REALM TRIBUNAL: No active case (Cooldown: {law.Tribunal.GlobalCdTicks / 30}s). Cases trigger organically from Famine, Spies, Strikes, EcoHeat, or Captures.",
                11, AetherTheme.TextPrimary));
        }

        // 3. Council of Races (8 Resolutions, AI Vote Preview, Lobbying)
        var cncCard = AddSectionCard(list);
        if (gov.Council.IsActive != 0)
        {
            int seats = gov.ComputeSeatVotes(_world, _playerTeamId);
            cncCard.AddChild(_theme.CreateLabel(
                $"COUNCIL OF RACES (Active · Your Seats: {seats} · Next Cycle: {gov.Council.CycleTicksLeft / 30}s)",
                12, AetherTheme.TextCyan, bold: true));

            if (gov.Council.PendingProposal != CouncilResolutionId.None)
            {
                ref readonly var rSpec = ref GovernanceCatalogs.GetResolution(gov.Council.PendingProposal);
                cncCard.AddChild(_theme.CreateLabel(
                    $"VOTE PENDING [{rSpec.Code}]: {rSpec.Title} — {rSpec.Summary} ({gov.Council.VoteTicksLeft / 30}s left)",
                    11, AetherTheme.TextGold));

                var voteRow = new HBoxContainer();
                voteRow.AddThemeConstantOverride("separation", 8);
                cncCard.AddChild(voteRow);

                foreach (var (lbl, vc) in new[] { ("Vote YES", CouncilVoteChoice.Yes), ("Vote NO", CouncilVoteChoice.No), ("Abstain", CouncilVoteChoice.Abstain) })
                {
                    CouncilVoteChoice choice = vc;
                    bool picked = gov.CouncilVotes[_playerTeamId] == choice;
                    Button b = _theme.CreateButton(lbl, picked ? "primary" : "wood", 11, null, () =>
                    {
                        gov.TryCastCouncilVote(_playerTeamId, choice);
                        ShowToast($"Council Vote cast: {lbl}");
                        RefreshDrawerContents();
                    });
                    b.CustomMinimumSize = new Vector2(115, 48);
                    voteRow.AddChild(b);
                }

                Button lobbyBtn = _theme.CreateButton("Lobby AI #1 (-25 Inf)", "wood", 10, null, () =>
                {
                    ShowToast(gov.TryLobbyAiMember(_world, _playerTeamId, 1, voteYes: true)
                        ? "AI Member #1 pledged YES vote!"
                        : "Need 25 Influence to lobby");
                    RefreshDrawerContents();
                });
                lobbyBtn.CustomMinimumSize = new Vector2(165, 48);
                voteRow.AddChild(lobbyBtn);
            }
            else
            {
                cncCard.AddChild(_theme.CreateLabel(
                    $"Active Resolutions Mask: 0x{gov.Council.ActiveResolutionMask:X2} (Last: {gov.Council.LastResolvedId})",
                    11, AetherTheme.TextPrimary));
            }
        }
        else
        {
            cncCard.AddChild(_theme.CreateLabel("COUNCIL OF RACES: Forms at Era II+ with >= 3 living kingdoms.", 11, AetherTheme.TextPrimary));
        }

        // 4. 4-Column Royal Edict Ledger (20 Laws) + Live Consequence Preview
        var edCard = AddSectionCard(list);
        edCard.AddChild(_theme.CreateLabel(T("gov.edicts_hdr"), 12, AetherTheme.TextGold, bold: true));

        if (_previewLawBit >= 0 && _previewLawBit < GovernanceCatalogs.LawCount)
        {
            ref readonly var pSpec = ref GovernanceCatalogs.GetLaw(_previewLawBit);
            var pv = gov.PreviewLawImpact(_world, _playerTeamId, _previewLawBit, !gov.IsLawActive(_playerTeamId, _previewLawBit));
            edCard.AddChild(_theme.CreateLabel(
                $"Preview [{pSpec.Code} {pSpec.Name}]: {pSpec.Summary} | Mood {pv.MoodDelta:+#;-#;0}, Faith {pv.FaithPctDelta:+#;-#;0}%, Cmds {pv.AffectedCommanders}, Trust {pv.TrustDelta:+#;-#;0} [{pv.Reason}]",
                11, pv.TriggersRogueHegemon ? AetherTheme.TextDanger : AetherTheme.TextCyan));
        }

        var colGrid = new GridContainer { Columns = 4 };
        colGrid.AddThemeConstantOverride("h_separation", 6);
        colGrid.AddThemeConstantOverride("v_separation", 6);
        edCard.AddChild(colGrid);

        for (int br = 0; br < 4; br++)
        {
            var brBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            brBox.AddThemeConstantOverride("separation", 4);
            colGrid.AddChild(brBox);

            string brTitle = br switch
            {
                0 => "I. Martial",
                1 => "II. Harvest/Trade",
                2 => "III. Sanctum/Arcana",
                _ => "IV. Justice/Races"
            };
            brBox.AddChild(_theme.CreateLabel(brTitle, 11, AetherTheme.TextGold, bold: true));

            for (int row = 0; row < 5; row++)
            {
                int bit = br * 5 + row;
                LawSpec spec = GovernanceCatalogs.Laws[bit];
                bool active = gov.IsLawActive(_playerTeamId, bit);
                string txt = $"{spec.Code}: {spec.Name} ({spec.InfluenceCost}I)";
                Button lb = _theme.CreateButton(txt, active ? "primary" : "wood", 9, null, () =>
                {
                    _previewLawBit = bit;
                    if (gov.TryToggleLaw(_world, _playerTeamId, bit, !active))
                        ShowToast($"{(active ? "Repealed" : "Enacted")} {spec.Code}: {spec.Name}");
                    else
                    {
                        gov.CanToggleLaw(_world, _playerTeamId, bit, !active, out string rsn);
                        ShowToast($"{spec.Code}: {rsn}");
                    }
                    RefreshDrawerContents();
                });
                lb.CustomMinimumSize = new Vector2(180, 48);
                brBox.AddChild(lb);
            }
        }

        // Preserve Multiracial & Enclaves controls below
        AppendMultiracialAndEnclavesSection(list);
    }

    private void AppendMultiracialAndEnclavesSection(VBoxContainer list)
    {
        if (_world == null) return;
        var emp = _world.Empire;
        var ss = _world.Colony.Settlements;
        int sid = ResolveTeamSettlement();
        ref readonly var mr = ref emp.Multiracial[_playerTeamId];
        byte auxCap = (byte)emp.ComputeMaxAuxSupplyCap(_world, _playerTeamId);

        var lawCard = AddSectionCard(list);
        lawCard.AddChild(_theme.CreateLabel(
            $"MULTIRACIAL ENCLAVES & AUXILIARY SUPPLY: {mr.ActiveAuxSupply} / {auxCap} (20% Cap) | Law={mr.ImperialLaw} | Doctrine={mr.ActiveHybridDoctrine}",
            11, AetherTheme.TextCyan, bold: true));

        if (sid >= 0)
        {
            ref readonly var coh = ref ss.Cohorts[sid];
            string[] raceNames = { "Human", "Sylvan Elf", "Iron Dwarf", "Orc" };
            for (int r = 0; r < 4; r++)
            {
                int raceId = r;
                string enclaveName = SimCore.Empire.EmpireCatalogs.GetEnclaveSpec(r).Name;
                bool built = (mr.UnlockedEnclaveMask & (1 << r)) != 0;
                var row = AddSectionRow(list);
                row.AddChild(_theme.CreateLabel($"{raceNames[r]} | Pop {coh.GetRacePop(r)} | Harmony {coh.GetRaceHarmony(r)}/100 | Enclave={(built ? "BUILT" : "Locked")}", 10, built ? AetherTheme.TextGold : AetherTheme.TextPrimary));
                Button encBtn = _theme.CreateButton(built ? "Enclave OK" : $"Build {raceNames[r]}", built ? "wood" : "primary", 9, null, () =>
                {
                    ShowToast(_world.Empire.TryBuildEnclave(_world, sid, raceId) ? $"Built {enclaveName}!" : "Need Alloy/Crowns");
                    RefreshDrawerContents();
                });
                encBtn.CustomMinimumSize = new Vector2(90, 26);
                row.AddChild(encBtn);
            }
        }
    }
}
