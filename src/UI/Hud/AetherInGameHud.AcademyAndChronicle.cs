using System;
using System.IO;
using Godot;
using AetherCrown.IO;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Progression;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private Texture2D? _s15MutatorTex;
    private Texture2D? _s15IconsTex;
    private Texture2D? _s15MonumentsTex;
    private PanelContainer? _chronicleOverlay;

    private void LoadSession15UiTextures(RwAssetVfs vfs)
    {
        _s15MutatorTex = LoadPngTex(vfs, "assets/ui/aether_crown/gauntlet_mutator_icons_atlas.png");
        _s15IconsTex = LoadPngTex(vfs, "assets/ui/aether_crown/session15_ui_icons_atlas.png");
        _s15MonumentsTex = LoadPngTex(vfs, "assets/monuments/monuments_atlas.png");
    }

    private static Texture2D? LoadPngTex(RwAssetVfs vfs, string path)
    {
        if (!vfs.Exists(path)) return null;
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(vfs.ReadAllBytes(path)) != Error.Ok) return null;
        if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);
        return ImageTexture.CreateFromImage(img);
    }

    private void DrainSession15Dispatches()
    {
        if (_world == null) return;
        Span<PendingAcademyDispatch> acad = stackalloc PendingAcademyDispatch[8];
        int ac = _world.Academy.DrainPendingDispatches(acad);
        for (int i = 0; i < ac; i++)
        {
            ref readonly var d = ref acad[i];
            if (d.TeamId != _playerTeamId && d.TeamId != 255) continue;
            (ushort cardId, DispatchSeverity sev, DispatchActionType act, float grace) = d.Kind switch
            {
                PendingAcademyDispatchKind.FieldCommissionProposal => ((ushort)10, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 240f),
                PendingAcademyDispatchKind.DynastySuccessionPrompt => ((ushort)11, DispatchSeverity.Yellow, DispatchActionType.OpenDrawer, 300f),
                PendingAcademyDispatchKind.MentorshipComplete => ((ushort)143, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 5f),
                PendingAcademyDispatchKind.ExpeditionReturned => ((ushort)144, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 120f),
                PendingAcademyDispatchKind.ExpeditionAmbushed => ((ushort)145, DispatchSeverity.Red, DispatchActionType.JumpCamera, 240f),
                _ => ((ushort)146, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 6f)
            };
            Snapshot.PushDispatch(cardId, sev, act, d.TargetId, grace, d.WorldX, d.WorldY, d.TeamId, d.ExtraArg);
        }

        Span<PendingProgressionDispatch> prog = stackalloc PendingProgressionDispatch[8];
        int pc = _world.Progression.DrainPendingDispatches(prog);
        for (int i = 0; i < pc; i++)
        {
            ref readonly var d = ref prog[i];
            if (d.TeamId != _playerTeamId && d.TeamId != 255) continue;
            (ushort cardId, DispatchSeverity sev, DispatchActionType act, float grace) = d.Kind switch
            {
                PendingProgressionDispatchKind.MonumentConsecrated => ((ushort)140, DispatchSeverity.Green, DispatchActionType.JumpCamera, 5f),
                PendingProgressionDispatchKind.MonumentPilgrimEvent => ((ushort)141, DispatchSeverity.Yellow, DispatchActionType.JumpCamera, 180f),
                _ => ((ushort)142, DispatchSeverity.Green, DispatchActionType.OpenDrawer, 5f)
            };
            Snapshot.PushDispatch(cardId, sev, act, d.TargetId, grace, d.WorldX, d.WorldY, d.TeamId, d.ExtraArg);
        }
    }

    private void BuildLiveAcademyAndExpeditionsTab()
    {
        if (_world == null) return;
        ref var ac = ref _world.Academy.TeamStates[_playerTeamId];
        CommanderStore cs = _world.Commanders.Store;

        float btnH = IsMobileLayout ? 48f : 30f;
        _drawerStubBody.AddChild(_theme.CreateLabel(
            $"OFFICER ACADEMY & WAR EXPEDITIONS  •  Academy: {(ac.AcademyBuildingSlot >= 0 ? "ACTIVE" : "Not Built")}  •  XP Bank: {ac.AcademyXpBank}  •  Elders: {ac.ElderCount}/5 (+{ac.ElderCount * 2}% Prod)",
            14, AetherTheme.TextGold, bold: true));

        var topAct = new HBoxContainer();
        topAct.AddThemeConstantOverride("separation", 8);
        _drawerStubBody.AddChild(topAct);

        if (ac.AcademyBuildingSlot < 0)
        {
            Button buildBtn = _theme.CreateButton("Establish Officer Academy", "primary", 12, null, () =>
            {
                float ax = _camera?.Position.X ?? 640f;
                float ay = _camera?.Position.Y ?? 640f;
                if (_world.Academy.TryBuildAcademy(_world, _playerTeamId, 900, ax, ay, bypassCost: _isSandboxMode))
                {
                    ShowToast("Officer Academy established!");
                    RefreshDrawerContents();
                }
                else ShowToast("Need Era II+ and 450C / 650 Alloy / 120 Fuel");
            }, padX: 8);
            buildBtn.CustomMinimumSize = new Vector2(210, btnH);
            topAct.AddChild(buildBtn);
        }

        Button mentorBtn = _theme.CreateButton("Pair Mentor >=4★ + Officer", "primary", 12, null, () =>
        {
            int mId = -1, pId = -1;
            for (int i = 0; i < cs.CommanderCount; i++)
            {
                if (cs.Commanders[i].Active == 0 || cs.Commanders[i].TeamId != _playerTeamId) continue;
                if (mId < 0 && (cs.Commanders[i].StarRank >= 4 || cs.Commanders[i].Level >= 20 || cs.Commanders[i].IsElderRetired != 0)) mId = i;
                if (pId < 0 && cs.Commanders[i].IsFieldOfficer != 0) pId = i;
            }
            if (mId >= 0 && pId >= 0 && _world.Academy.TryStartMentorship(_world, _playerTeamId, mId, pId, bypassCost: _isSandboxMode))
            {
                ShowToast("Mentorship paired (10m)!");
                RefreshDrawerContents();
            }
            else ShowToast("Need Academy + Mentor (>=4★/Lv20) + Field Officer");
        }, padX: 8);
        mentorBtn.CustomMinimumSize = new Vector2(210, btnH);
        topAct.AddChild(mentorBtn);

        Button retrainBtn = _theme.CreateButton("Retrain Skills", "wood", 12, null, () =>
        {
            int cmd = FindNextTeamCommanderId(cs, _playerTeamId, -1);
            if (cmd >= 0 && _world.Academy.TryRetrainCommander(_world, _playerTeamId, cmd))
                ShowToast("Commander skills retrained!");
            else ShowToast("Retrain unavailable or on 180s cooldown");
        }, padX: 8);
        retrainBtn.CustomMinimumSize = new Vector2(130, btnH);
        topAct.AddChild(retrainBtn);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);

        // Active Mentorships
        unsafe
        {
            for (int p = 0; p < 2; p++)
            {
                byte mId = ac.Mentors[p];
                byte pId = ac.Proteges[p];
                if (mId == 0xFF || pId == 0xFF) continue;
                int secLeft = ac.MentorTicksLeft[p] / 30;
                list.AddChild(_theme.CreateLabel(
                    $"Mentorship Pair #{p + 1}: Cmd #{mId} -> Officer #{pId}  •  {secLeft}s remaining",
                    12, AetherTheme.TextCyan, bold: true));
            }
        }

        // 6 Rotating Expedition Cards
        list.AddChild(_theme.CreateLabel("WAR EXPEDITION TABLE (Max 3 Active • Watchlist #1 Shard Firewall)", 13, AetherTheme.TextGold, bold: true));
        unsafe
        {
            for (int k = 0; k < 6; k++)
            {
                byte expRaw = ac.OfferedExpIds[k];
                if (expRaw == 0) continue;
                var expId = (ExpeditionId)Math.Clamp((int)expRaw, 1, 16);
                ref readonly var spec = ref AcademyCatalogs.GetExpedition(expId);
                string expCode = spec.Code;
                string expTitle = spec.Title;
                byte expTier = spec.Tier;
                byte expDur = spec.DurationMinutes;
                ushort expCost = spec.CrownCost;

                var row = AddSectionRow(list);
                row.AddChild(_theme.CreateLabel(
                    $"{expCode} [{spec.Group}] {expTitle}  •  T{expTier} · {expDur}m · {expCost}C",
                    11, AetherTheme.TextPrimary));
                Button dispBtn = _theme.CreateButton("Dispatch", "primary", 11, null, () =>
                {
                    int freeCmd = -1;
                    for (int c = 0; c < cs.CommanderCount; c++)
                    {
                        if (cs.Commanders[c].Active != 0 && cs.Commanders[c].TeamId == _playerTeamId &&
                            cs.Commanders[c].RoleMode is CommanderRoleMode.Field or CommanderRoleMode.Governor)
                        { freeCmd = c; break; }
                    }
                    if (freeCmd >= 0 && _world.Academy.TryDispatchExpedition(_world, _playerTeamId, expId, freeCmd, ReadOnlySpan<int>.Empty, bypassCost: _isSandboxMode) >= 0)
                    {
                        ShowToast($"Dispatched {expCode}: {expTitle}!");
                        RefreshDrawerContents();
                    }
                    else ShowToast("Need Academy + Idle Officer & <3 Active Expeditions");
                }, padX: 8);
                dispBtn.CustomMinimumSize = new Vector2(96, btnH);
                row.AddChild(dispBtn);
            }
        }

        // Active Expeditions & Ambush Rescues
        for (int i = 0; i < AcademyAndExpeditionSystem.MaxExpeditions; i++)
        {
            ref readonly var ex = ref _world.Academy.Expeditions[i];
            if (ex.State == ExpeditionState.Empty || ex.OwnerTeamId != _playerTeamId) continue;
            int exIdx = i;
            ref readonly var sp = ref AcademyCatalogs.GetExpedition(ex.MissionId);
            var row = AddSectionRow(list);
            row.AddChild(_theme.CreateLabel(
                $"ACTIVE: {sp.Code} ({ex.State})  •  Odds {ex.SuccessChance * 100f:0}%  •  {(ex.RemainingTicks / 30)}s left",
                11, ex.State == ExpeditionState.AmbushActive ? AetherTheme.TextDanger : AetherTheme.TextCyan, bold: true));
            if (ex.State == ExpeditionState.AmbushActive)
            {
                Button rescueBtn = _theme.CreateButton("Rescue!", "danger", 11, null, () =>
                {
                    if (_world.Academy.TryClaimAmbushRescue(_world, exIdx))
                    {
                        ShowToast("Officer rescued (+15 Loyalty, 100% Loot)!");
                        RefreshDrawerContents();
                    }
                });
                rescueBtn.CustomMinimumSize = new Vector2(96, btnH);
                row.AddChild(rescueBtn);
            }
        }
    }

    private void BuildLiveDynastyAndMonumentsTab()
    {
        if (_world == null) return;
        ProgressionAndChronicleSystem prog = _world.Progression;
        CommanderStore cs = _world.Commanders.Store;
        float btnH = IsMobileLayout ? 48f : 30f;

        var hdrRow = new HBoxContainer();
        hdrRow.AddThemeConstantOverride("separation", 8);
        _drawerStubBody.AddChild(hdrRow);

        hdrRow.AddChild(_theme.CreateLabel(
            $"DYNASTY TREE ({prog.DynastyNodeCount}/256)  •  CHRONICLES ({prog.ChronicleCount}/512)  •  MONUMENTS ({prog.MonumentCount}/24)",
            13, AetherTheme.TextGold, bold: true));

        Button bookBtn = _theme.CreateButton("Chronicle & Timelapse (F12)", "primary", 11, null, () =>
        {
            CloseActiveDrawer();
            ToggleChronicleBook();
        }, padX: 8);
        bookBtn.CustomMinimumSize = new Vector2(210, btnH);
        hdrRow.AddChild(bookBtn);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);

        // 100% Star & 6-Gear Preservation Guarantee + Live Succession Trigger
        for (int i = 0; i < cs.CommanderCount; i++)
        {
            ref readonly var c = ref cs.Commanders[i];
            if (c.Active == 0 || c.TeamId != _playerTeamId || c.IsFieldOfficer != 0) continue;
            int cmdId = i;
            var card = AddSectionRow(list);
            Texture2D? kpahAvatar = GetCommanderHeadTexture(in c);
            if (kpahAvatar != null)
                card.AddChild(new TextureRect { Texture = kpahAvatar, CustomMinimumSize = new Vector2(40, 40), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = CanvasItem.TextureFilterEnum.Nearest });
            card.AddChild(_theme.CreateLabel(
                $"{CommanderStore.GetDisplayName(in c, cmdId)}  •  Gen {Math.Max(1, (int)c.GenerationNumber)}  •  Age {c.AgeYears}  •  {c.StarRank}★ (100% Stars + 6 Gear Preserved)",
                11, AetherTheme.TextPrimary, bold: true));

            Button succBtn = _theme.CreateButton("Dynasty Succession", "primary", 11, null, () =>
            {
                if (_world.Academy.ExecuteDynastySuccessionFull(_world, _playerTeamId, cmdId))
                {
                    ShowToast("Dynasty Succession complete: 100% Stars, Level & 6 Gear transferred!");
                    RefreshDrawerContents();
                }
            }, padX: 8);
            succBtn.CustomMinimumSize = new Vector2(150, btnH);
            card.AddChild(succBtn);
        }

        // Dynasty Nodes
        for (int n = Math.Max(0, prog.DynastyNodeCount - 8); n < prog.DynastyNodeCount; n++)
        {
            ref readonly var dn = ref prog.DynastyNodes[n];
            list.AddChild(_theme.CreateLabel(
                $"Node #{dn.NodeId} [{dn.NodeKind}] Gen {dn.Generation}  •  {dn.Stars}★  •  Heirlooms Passed: {dn.HeirloomsPassed}  •  Renown {dn.RenownScore}",
                11, AetherTheme.TextCyan));
        }

        // Monuments (max 24)
        list.AddChild(_theme.CreateLabel("BATTLEFIELD MONUMENTS (Click to Focus)", 13, AetherTheme.TextGold, bold: true));
        for (int m = 0; m < prog.MonumentCount; m++)
        {
            ref readonly var mon = ref prog.Monuments[m];
            ref readonly var mSpec = ref GauntletCatalogs.GetMonument(mon.TypeId);
            var row = AddSectionRow(list);
            row.AddChild(_theme.CreateLabel(
                $"{mSpec.Code}: {mSpec.Name} @ ({mon.TileX},{mon.TileY})  •  Score {mon.BattleScore}  •  {mSpec.AuraSummary}",
                11, AetherTheme.TextPrimary));
            float wx = mon.TileX * 20f, wy = mon.TileY * 20f;
            Button jump = _theme.CreateButton("Focus", "wood", 11, null, () =>
            {
                CloseActiveDrawer();
                _camera?.FocusWorldPoint(new Vector2(wx, wy), zoom: 1.4f);
            });
            jump.CustomMinimumSize = new Vector2(72, btnH);
            row.AddChild(jump);
        }
    }

    public void ToggleChronicleBook()
    {
        if (_world == null) return;
        if (_chronicleOverlay != null && _chronicleOverlay.Visible)
        {
            _chronicleOverlay.Visible = false;
            return;
        }
        if (_chronicleOverlay == null)
        {
            _chronicleOverlay = new PanelContainer
            {
                CustomMinimumSize = new Vector2(780, 440),
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            };
            _chronicleOverlay.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(18, 16, 0.97f));
            _chronicleOverlay.SetAnchorsPreset(Control.LayoutPreset.Center);
            _chronicleOverlay.OffsetLeft = -390f;
            _chronicleOverlay.OffsetRight = 390f;
            _chronicleOverlay.OffsetTop = -220f;
            _chronicleOverlay.OffsetBottom = 220f;
            AddChild(_chronicleOverlay);
        }

        foreach (Node ch in _chronicleOverlay.GetChildren())
        {
            _chronicleOverlay.RemoveChild(ch);
            ch.QueueFree();
        }

        var vb = new VBoxContainer();
        vb.AddThemeConstantOverride("separation", 8);
        _chronicleOverlay.AddChild(vb);

        var hdr = new HBoxContainer();
        vb.AddChild(hdr);
        hdr.AddChild(_theme.CreateLabel("CHRONICLE BOOK & TERRITORY TIMELAPSE (F12)", 16, AetherTheme.TextGold, bold: true, title: true));
        Button expBtn = _theme.CreateButton("Export Poster PNG", "primary", 11, null, () =>
        {
            string outDir = Path.Combine(AcUserPaths.RootDir, "exports", "chronicles");
            Directory.CreateDirectory(outDir);
            string file = Path.Combine(outDir, $"chronicle_{DateTime.UtcNow:yyyyMMdd_HHmmss}.png");
            using var img = GetViewport().GetTexture().GetImage();
            img?.SavePng(file);
            ShowToast($"Exported Chronicle Poster: {Path.GetFileName(file)}");
        });
        expBtn.CustomMinimumSize = new Vector2(140, IsMobileLayout ? 48 : 30);
        hdr.AddChild(expBtn);
        Button clsBtn = _theme.CreateButton("Close", "danger", 11, null, () => _chronicleOverlay.Visible = false);
        clsBtn.CustomMinimumSize = new Vector2(78, IsMobileLayout ? 48 : 30);
        hdr.AddChild(clsBtn);

        ProgressionAndChronicleSystem prog = _world.Progression;
        vb.AddChild(_theme.CreateLabel(
            $"Timelapse Keyframe: {(prog.HasTimelapseKeyframe ? "READY (64x64 4-bit)" : "Day 0")}  •  Daily Deltas: {prog.DailySampleCount} days ({prog.TimelapseDeltaBytesUsed} bytes XOR-RLE)",
            12, AetherTheme.TextCyan, bold: true));

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        vb.AddChild(scroll);
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(list);

        for (int i = Math.Max(0, prog.ChronicleCount - 16); i < prog.ChronicleCount; i++)
        {
            ref readonly var ce = ref prog.Chronicles[i];
            var code = (ChronicleEventCode)ce.EventCode;
            list.AddChild(_theme.CreateLabel(
                $"[Tick {ce.TickStamp}] {code}: {GauntletCatalogs.GetChronicleTitle(code)}  (Actor #{ce.ActorId0}, Arg={ce.NumericArg})",
                11, AetherTheme.TextPrimary));
        }

        // Weekly Gauntlet & Async Mercenary Status summary
        var wkCfg = LocalAsyncSocialBridge.GetWeeklySeedConfig(LocalAsyncSocialBridge.GetCurrentIsoWeekId(DateTime.UtcNow));
        vb.AddChild(_theme.CreateLabel(
            $"Weekly Seed: {wkCfg.Title} (Heat {wkCfg.GauntletHeat})  •  Gauntlet Active: {_world.Gauntlet.Run.IsActive == 1} (Act {_world.Gauntlet.Run.ActIndex + 1}/5)",
            11, AetherTheme.TextGold));

        _chronicleOverlay.Visible = true;
    }
}
