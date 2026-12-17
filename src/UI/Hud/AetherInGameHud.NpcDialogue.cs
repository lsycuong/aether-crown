using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.UI;

public enum NpcAdvisorId : byte
{
    Vaelen = 0, // KPAH Swordmaster (Kim) head avatar
    Lyra = 1,   // KPAH Archmage (Thuy) head avatar
    Brok = 2,   // KPAH Brawler (Hoa) head avatar
    Krag = 3,   // KPAH Warrior (Moc) head avatar
    Elder = 4   // KPAH Elder head avatar
}

public partial class AetherInGameHud
{
    private PanelContainer _npcPanel = null!;
    private TextureRect _npcPortraitRect = null!;
    private Label _npcNameLbl = null!;
    private Label _npcSpeechLbl = null!;
    private Button _npcNextBtn = null!;
    private Button _npcCloseBtn = null!;
    private HBoxContainer _npcActionsRow = null!;
    private int _npcTargetZoneIdx;
    private int _activeWorldNpcSlot = -1;

    private NpcAdvisorId _activeNpc = NpcAdvisorId.Vaelen;
    private string _activeNpcMsgKey = "npc.step1";
    private float _npcHideTimer;
    private byte _lastNpcStepShown = 255;
    private byte _npcTipMask; // bit0=barracks, bit1=kitchen, bit2=citizen

    private void BuildNpcDialogueBanner()
    {
        _npcPanel = new PanelContainer
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            CustomMinimumSize = new Vector2(490, 82)
        };
        _npcPanel.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _npcPanel.OffsetLeft = 240f;
        _npcPanel.OffsetRight = 740f;
        _npcPanel.OffsetTop = -222f;
        _npcPanel.OffsetBottom = -134f;
        _npcPanel.AddThemeStyleboxOverride("panel", (StyleBox?)_kpahPanelStyle ?? _theme.PanelWoodStone(10, 8, 0.96f));
        AddChild(_npcPanel);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        _npcPanel.AddChild(row);

        var portraitFrame = new PanelContainer
        {
            CustomMinimumSize = new Vector2(68, 68),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        portraitFrame.AddThemeStyleboxOverride("panel", (StyleBox?)_kpahInsetStyle ?? _theme.PanelParchment(4, 4, 0.96f));
        row.AddChild(portraitFrame);

        _npcPortraitRect = new TextureRect
        {
            CustomMinimumSize = new Vector2(60, 60),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        portraitFrame.AddChild(_npcPortraitRect);

        var col = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        col.AddThemeConstantOverride("separation", 3);
        row.AddChild(col);

        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 6);
        col.AddChild(topRow);

        _npcNameLbl = _theme.CreateLabel("", 12, AetherTheme.TextGold, bold: true);
        _npcNameLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        topRow.AddChild(_npcNameLbl);

        _npcNextBtn = _theme.CreateButton(T("npc.next", "Next"), "wood", 10, null, CycleNpcTip, padX: 6);
        _npcNextBtn.CustomMinimumSize = new Vector2(56, 22);
        topRow.AddChild(_npcNextBtn);

        _npcCloseBtn = _theme.CreateButton("X", "danger", 10, null, () => _npcPanel.Visible = false, padX: 4);
        _npcCloseBtn.CustomMinimumSize = new Vector2(24, 22);
        topRow.AddChild(_npcCloseBtn);

        _npcSpeechLbl = _theme.CreateLabel("", 11, AetherTheme.TextPrimary);
        _npcSpeechLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _npcSpeechLbl.MaxLinesVisible = 3;
        col.AddChild(_npcSpeechLbl);

        _npcActionsRow = new HBoxContainer { Visible = false };
        _npcActionsRow.AddThemeConstantOverride("separation", 6);
        col.AddChild(_npcActionsRow);
    }

    public void ShowNpcDialogue(NpcAdvisorId advisor, string msgKey, float durationSec = 14f)
    {
        if (_npcPanel == null || _isSandboxMode) return;
        _activeWorldNpcSlot = -1;
        if (_npcActionsRow != null) _npcActionsRow.Visible = false;
        _npcPanel.OffsetTop = -222f;
        _npcNextBtn.Visible = true;
        _activeNpc = advisor;
        _activeNpcMsgKey = msgKey;
        _npcHideTimer = durationSec;

        Texture2D? avatar = GetAdvisorHeadTexture(advisor);
        if (avatar != null) _npcPortraitRect.Texture = avatar;

        string nameKey = advisor switch
        {
            NpcAdvisorId.Lyra => "npc.lyra.name",
            NpcAdvisorId.Brok => "npc.brok.name",
            NpcAdvisorId.Krag => "npc.krag.name",
            NpcAdvisorId.Elder => "npc.elder.name",
            _ => "npc.vaelen.name"
        };
        _npcNameLbl.Text = T(nameKey);
        _npcSpeechLbl.Text = T(msgKey);
        _npcNextBtn.Text = T("npc.next", "Next");
        _npcPanel.OffsetLeft = _minimapExpanded ? 310f : 240f;
        _npcPanel.OffsetRight = _npcPanel.OffsetLeft + 500f;
        _npcPanel.Visible = !IsQuickGuideOpen && !IsDrawerOpen && !IsPauseMenuOpen;
    }

    public void ShowWorldNpcInteraction(int npcSlot)
    {
        if (_world == null || _npcPanel == null || _realmCatalog == null) return;
        WorldNpcStore npcs = _world.WorldEcology.Npcs;
        if ((uint)npcSlot >= WorldNpcStore.Capacity || npcs.Active[npcSlot] == 0) return;

        NpcTemplate? tpl = _realmCatalog.GetNpc(npcs.TemplateId[npcSlot]);
        if (tpl == null) return;

        _activeWorldNpcSlot = npcSlot;
        Snapshot.SelectedNpcSlot = npcSlot;
        Snapshot.SelectedNpcDialogOpen = 1;
        _npcHideTimer = 25f;

        Texture2D? spr = GetWorldNpcPreviewTexture(tpl.Id);
        if (spr != null) _npcPortraitRect.Texture = spr;

        string line = Snapshot.SelectedNpcChatIdx > 0 && tpl.AutoChats.Count > 0
            ? tpl.AutoChats[(Snapshot.SelectedNpcChatIdx - 1) % tpl.AutoChats.Count]
            : (!string.IsNullOrEmpty(tpl.Greeting) ? tpl.Greeting : tpl.ChatHint);
        if (string.IsNullOrEmpty(line))
            line = T("npc.world.default_greet", "Greetings, traveler!");

        _npcNameLbl.Text = tpl.Name;
        _npcSpeechLbl.Text = line;
        _npcNextBtn.Text = T("npc.world.talk", "Talk");
        _npcNextBtn.Visible = tpl.AutoChats.Count > 0;
        RebuildWorldNpcActions(npcSlot, tpl);

        _npcPanel.OffsetLeft = _minimapExpanded ? 310f : 240f;
        _npcPanel.OffsetRight = _npcPanel.OffsetLeft + 560f;
        _npcPanel.OffsetTop = -256f;
        _npcPanel.Visible = !IsQuickGuideOpen && !IsDrawerOpen && !IsPauseMenuOpen;
    }

    private void RebuildWorldNpcActions(int npcSlot, NpcTemplate tpl)
    {
        foreach (Node ch in _npcActionsRow.GetChildren())
        {
            _npcActionsRow.RemoveChild(ch);
            ch.QueueFree();
        }
        _npcActionsRow.Visible = true;

        bool isZoneChanger = tpl.IsZoneChanger || ContainsAny(tpl.Name, "phu", "dịch", "bến", "cổng", "xa phu");
        bool isBlacksmith = ContainsAny(tpl.Name, "rèn", "thợ", "forge", "smith") || AnyOptionContains(tpl.MenuOptions, "Cường", "Rèn", "Nâng");
        bool isMerchant = ContainsAny(tpl.Name, "buôn", "thương", "tạp hóa", "tiệm", "quán", "hoa", "dược") || AnyOptionContains(tpl.MenuOptions, "Mua", "Bán", "Đổi");

        if (isZoneChanger && _world?.CurrentMap?.WorldZones.Count > 0)
        {
            var zones = _world.CurrentMap.WorldZones;
            int zIdx = Math.Clamp(_npcTargetZoneIdx, 0, zones.Count - 1);
            WorldZoneMetadata z = zones[zIdx];
            _npcActionsRow.AddChild(MakeNpcActionBtn(Tf("npc.act.tp_zone", "Teleport: {0}", z.Name), "primary", () => TeleportSelectedSquadToZone(z)));
            _npcActionsRow.AddChild(MakeNpcActionBtn(T("npc.act.next_zone", "Zone >"), "wood", () =>
            {
                _npcTargetZoneIdx = (_npcTargetZoneIdx + 1) % zones.Count;
                ShowWorldNpcInteraction(npcSlot);
            }));
        }

        if (isBlacksmith)
            _npcActionsRow.AddChild(MakeNpcActionBtn(T("npc.act.enhance", "Enhance Weapon +1"), "primary", TryBlacksmithEnhanceSelected));

        if (isMerchant)
        {
            _npcActionsRow.AddChild(MakeNpcActionBtn(T("npc.act.buy_food", "250 Cr -> 120 Food"), "primary", () => TradeCrownsForResource(250, true)));
            _npcActionsRow.AddChild(MakeNpcActionBtn(T("npc.act.buy_alloy", "250 Cr -> 90 Alloy"), "wood", () => TradeCrownsForResource(250, false)));
        }

        if (!isZoneChanger && !isBlacksmith && !isMerchant)
        {
            _npcActionsRow.AddChild(MakeNpcActionBtn(T("npc.act.festival", "Hold Festival"), "primary", TryElderHoldFestival));
            _npcActionsRow.AddChild(MakeNpcActionBtn(T("npc.act.boss_hunt", "Boss Mission"), "danger", IssueElderBossHuntMission));
        }

        for (int i = 0; i < Math.Min(2, tpl.MenuOptions.Count); i++)
        {
            string opt = tpl.MenuOptions[i];
            if (string.IsNullOrWhiteSpace(opt)) continue;
            int optIdx = i;
            _npcActionsRow.AddChild(MakeNpcActionBtn(opt, "wood", () =>
            {
                if (isZoneChanger && _world?.CurrentMap?.WorldZones.Count > 0)
                    TeleportSelectedSquadToZone(_world.CurrentMap.WorldZones[_npcTargetZoneIdx % _world.CurrentMap.WorldZones.Count]);
                else if (isBlacksmith)
                    TryBlacksmithEnhanceSelected();
                else if (isMerchant)
                    TradeCrownsForResource(250, (optIdx & 1) == 0);
                else
                    IssueElderBossHuntMission();
            }));
        }
    }

    private Button MakeNpcActionBtn(string label, string family, Action onClick)
    {
        Button b = _theme.CreateButton(label, family, 9, null, onClick, padX: 6);
        b.CustomMinimumSize = new Vector2(0, 24);
        return b;
    }

    private void TeleportSelectedSquadToZone(WorldZoneMetadata zone)
    {
        if (_world == null || _world.CurrentMap == null) return;
        float tx = zone.CenterTileX * _world.CurrentMap.TileWidth;
        float ty = zone.CenterTileY * _world.CurrentMap.TileHeight;
        int tileX = Math.Clamp(zone.CenterTileX, 2, _world.CurrentMap.Width - 3);
        int tileY = Math.Clamp(zone.CenterTileY, 2, _world.CurrentMap.Height - 3);
        if (PathingWorld.TryFindNearestPassableTile(_world.Pathing.GetLayer(MovementType.Land), tileX, tileY, 18, out int px, out int py))
        {
            tx = (px + 0.5f) * _world.CurrentMap.TileWidth;
            ty = (py + 0.5f) * _world.CurrentMap.TileHeight;
        }

        int moved = 0;
        UnitStore st = _world.Store;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if (st.TeamId[s] != _playerTeamId || (st.Flags[s] & UnitFlags.Selected) == 0 || (st.Flags[s] & UnitFlags.Building) != 0)
                continue;
            float ox = (moved % 4 - 1.5f) * 24f;
            float oy = (moved / 4) * 24f;
            st.PosX[s] = Math.Clamp(tx + ox, 32f, _world.CurrentMap.WorldWidth - 32f);
            st.PosY[s] = Math.Clamp(ty + oy, 32f, _world.CurrentMap.WorldHeight - 32f);
            st.Order[s] = OrderType.None;
            moved++;
        }

        int cIdx = Snapshot.SelectedCitizenIdx;
        if (cIdx >= 0 && cIdx < _world.Colony.VisualCitizenCount && _world.Colony.Citizens[cIdx].Alive != 0)
        {
            ref var cu = ref _world.Colony.Citizens[cIdx];
            cu.PosX = cu.TargetX = tx;
            cu.PosY = cu.TargetY = ty;
            moved++;
        }

        _camera?.FocusWorldPoint(new Vector2(tx, ty), zoom: MathF.Max(1.0f, _camera.Zoom.X));
        ShowToast(Tf("npc.toast.teleported", "Teleported {0} to {1}", moved, zone.Name));
    }

    private void TryBlacksmithEnhanceSelected()
    {
        if (_world == null || Snapshot.SelectedActorIndex < 0)
        {
            ShowToast(T("npc.toast.select_actor", "Select a unit or citizen first."));
            return;
        }

        int actorIdx = Snapshot.SelectedActorIndex;
        ref ActorProfileData p = ref (ActorBuffCooldownStore.IsCitizenActor(actorIdx)
            ? ref _world.Colony.Citizens[ActorBuffCooldownStore.ActorToCitizenIndex(actorIdx)].Profile
            : ref _world.Actors.UnitProfiles[actorIdx]);

        if (p.EnhanceLevel >= 15)
        {
            ShowToast(T("npc.toast.max_enhance", "Weapon already +15!"));
            return;
        }

        int cost = 150 + p.EnhanceLevel * 120;
        TeamState team = _world.Economy.GetTeam(_playerTeamId);
        if (team.Credits < cost)
        {
            ShowToast(Tf("npc.toast.need_crowns", "Need {0} Crowns.", cost));
            return;
        }

        team.Credits -= cost;
        p.EnhanceLevel++;
        p.WeaponColorIdx = GenderGearResolver.ResolveWeaponColorIndex(_realmCatalog, p.ClassId, p.WeaponStyleId, p.EnhanceLevel);
        p.SetManualGearLock(true);
        ActorProgressionSystem.RecomputeStats(ref p, out _);
        _lastStructHash = int.MinValue;
        ShowToast(Tf("npc.toast.enhanced", "Enhanced weapon to +{0}!", p.EnhanceLevel));
    }

    private void TradeCrownsForResource(int crownCost, bool buyFood)
    {
        if (_world == null) return;
        TeamState team = _world.Economy.GetTeam(_playerTeamId);
        if (team.Credits < crownCost)
        {
            ShowToast(Tf("npc.toast.need_crowns", "Need {0} Crowns.", crownCost));
            return;
        }

        int targetSid = -1;
        var ss = _world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (ss.Active[sid] && ss.OwnerTeam[sid] == _playerTeamId) { targetSid = sid; break; }
        }
        if (targetSid < 0) return;

        team.Credits -= crownCost;
        if (buyFood)
            ss.StockRations[targetSid] += 120f;
        else
            ss.StockAlloy[targetSid] += 90f;
        ShowToast(buyFood ? T("npc.toast.bought_food", "+120 Rations") : T("npc.toast.bought_alloy", "+90 Alloy"));
    }

    private void TryElderHoldFestival()
    {
        if (_world == null) return;
        var ss = _world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (ss.Active[sid] && ss.OwnerTeam[sid] == _playerTeamId && _world.Colony.TryHoldFestival(_world, sid))
            {
                ShowToast(T("colony.toast.festival_ok", "Village Festival begun!"));
                return;
            }
        }
        ShowToast(T("npc.toast.festival_wait", "Festival on cooldown."));
    }

    private void IssueElderBossHuntMission()
    {
        if (_world == null) return;
        WorldMonsterStore wms = _world.WorldEcology.Monsters;
        float bestD2 = float.MaxValue;
        int bestMs = -1;
        float cx = _camera?.Position.X ?? 0f;
        float cy = _camera?.Position.Y ?? 0f;
        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int ms = wms.ActiveSlots[i];
            if (wms.IsBoss[ms] == 0 || !wms.IsAliveSlot(ms)) continue;
            float dx = wms.PosX[ms] - cx;
            float dy = wms.PosY[ms] - cy;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; bestMs = ms; }
        }
        if (bestMs < 0) return;

        string bName = _realmCatalog?.GetMonster(wms.TemplateId[bestMs])?.Name ?? "World Boss";
        float bx = wms.PosX[bestMs];
        float by = wms.PosY[bestMs];
        _world.Triggers.RecentPings.Add(new MinimapPingEvent(bx, by, "ping"));
        _camera?.RecordAlert(new Vector2(bx, by));
        _camera?.FocusWorldPoint(new Vector2(bx, by), zoom: MathF.Max(1.0f, _camera.Zoom.X));
        ShowToast(Tf("npc.toast.boss_quest", "Boss Hunt: {0} (Lv.{1}) marked!", bName, wms.Level[bestMs]));
    }

    private static bool ContainsAny(string text, params string[] needles)
    {
        for (int i = 0; i < needles.Length; i++)
            if (text.Contains(needles[i], StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool AnyOptionContains(IReadOnlyList<string> opts, params string[] needles)
    {
        for (int o = 0; o < opts.Count; o++)
            if (ContainsAny(opts[o], needles)) return true;
        return false;
    }

    private void ResetNpcGuideState()
    {
        _lastNpcStepShown = 255;
        _npcTipMask = 0;
        _npcHideTimer = 0f;
        if (_npcPanel != null) _npcPanel.Visible = false;
    }

    private void StepNpcDialogue(float dt)
    {
        if (_npcPanel == null || _isSandboxMode) return;

        if (!IsQuickGuideOpen && Snapshot.ObjectiveStep != _lastNpcStepShown)
        {
            _lastNpcStepShown = Snapshot.ObjectiveStep;
            switch (_lastNpcStepShown)
            {
                case 1: ShowNpcDialogue(NpcAdvisorId.Vaelen, "npc.step1", 16f); break;
                case 2: ShowNpcDialogue(NpcAdvisorId.Lyra, "npc.step2", 15f); break;
                case 3: ShowNpcDialogue(NpcAdvisorId.Krag, "npc.step3", 15f); break;
                case 4: ShowNpcDialogue(NpcAdvisorId.Brok, "npc.step4", 15f); break;
                case 0 when _world != null && _world.TickNumber > 30: ShowNpcDialogue(NpcAdvisorId.Elder, "npc.done", 12f); break;
            }
        }

        if (_npcHideTimer > 0f)
        {
            _npcHideTimer -= dt;
            if (_npcHideTimer <= 0f)
                _npcPanel.Visible = false;
        }

        if (_npcPanel.Visible && (IsQuickGuideOpen || IsDrawerOpen || IsPauseMenuOpen))
            _npcPanel.Visible = false;
    }

    private void NotifyNpcContextualSelection(byte contextKind)
    {
        if (_isSandboxMode || IsQuickGuideOpen) return;
        byte bit = (byte)(1 << contextKind);
        if ((_npcTipMask & bit) != 0) return;
        _npcTipMask |= bit;
        switch (contextKind)
        {
            case 0: ShowNpcDialogue(NpcAdvisorId.Vaelen, "npc.tip.barracks", 12f); break;
            case 1: ShowNpcDialogue(NpcAdvisorId.Elder, "npc.tip.kitchen", 12f); break;
            case 2: ShowNpcDialogue(NpcAdvisorId.Lyra, "npc.tip.citizen", 12f); break;
        }
    }

    private void CycleNpcTip()
    {
        if (_activeWorldNpcSlot >= 0)
        {
            Snapshot.SelectedNpcChatIdx++;
            ShowWorldNpcInteraction(_activeWorldNpcSlot);
            return;
        }
        string[] keys = { "npc.step1", "npc.step2", "npc.step3", "npc.step4", "npc.tip.barracks", "npc.tip.kitchen", "npc.tip.citizen" };
        NpcAdvisorId[] who = { NpcAdvisorId.Vaelen, NpcAdvisorId.Lyra, NpcAdvisorId.Krag, NpcAdvisorId.Brok, NpcAdvisorId.Vaelen, NpcAdvisorId.Elder, NpcAdvisorId.Lyra };
        int cur = Array.IndexOf(keys, _activeNpcMsgKey);
        int nxt = (cur + 1) % keys.Length;
        ShowNpcDialogue(who[nxt], keys[nxt], 14f);
    }

    private void RefreshNpcLocalization()
    {
        if (_npcPanel == null || !_npcPanel.Visible) return;
        if (_activeWorldNpcSlot >= 0)
            ShowWorldNpcInteraction(_activeWorldNpcSlot);
        else
            ShowNpcDialogue(_activeNpc, _activeNpcMsgKey, MathF.Max(6f, _npcHideTimer));
    }
}
