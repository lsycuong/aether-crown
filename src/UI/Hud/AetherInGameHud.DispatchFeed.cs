using System;
using Godot;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private const int MaxVisibleDispatchCards = 3;

    private VBoxContainer _dispatchContainer = null!;
    private readonly DispatchSlotView[] _dispatchViews = new DispatchSlotView[MaxVisibleDispatchCards];
    private uint _renderedDispatchVersion = uint.MaxValue;

    private sealed class DispatchSlotView
    {
        public PanelContainer Panel = null!;
        public Label TitleLbl = null!;
        public Label TimerLbl = null!;
        public Button ActionBtn = null!;
        public Button DismissBtn = null!;
        public uint BoundSeq;
        public int LastShownSec = int.MinValue;
        public DispatchSeverity Severity;
    }

    private void BuildDispatchFeed()
    {
        _dispatchContainer = new VBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _dispatchContainer.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _dispatchContainer.AnchorLeft = 1f;
        _dispatchContainer.AnchorRight = 1f;
        _dispatchContainer.OffsetLeft = -306f;
        _dispatchContainer.OffsetRight = -10f;
        _dispatchContainer.OffsetTop = 54f;
        _dispatchContainer.OffsetBottom = 260f;
        _dispatchContainer.AddThemeConstantOverride("separation", 4);
        AddChild(_dispatchContainer);

        for (int i = 0; i < MaxVisibleDispatchCards; i++)
        {
            int slotIdx = i;
            var card = new PanelContainer
            {
                CustomMinimumSize = new Vector2(296, 46),
                Visible = false,
                MouseFilter = Control.MouseFilterEnum.Stop,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            };
            _dispatchContainer.AddChild(card);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            card.AddChild(row);

            if (_uiAtlas.GetIcon("ico_dispatch") is { } ico)
            {
                row.AddChild(new TextureRect
                {
                    Texture = ico,
                    CustomMinimumSize = new Vector2(18, 18),
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    TextureFilter = CanvasItem.TextureFilterEnum.Nearest
                });
            }

            var txtCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            txtCol.AddThemeConstantOverride("separation", 1);
            row.AddChild(txtCol);

            Label titleLbl = _theme.CreateLabel("", 11, AetherTheme.TextPrimary, bold: true);
            titleLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            titleLbl.MaxLinesVisible = 2;
            txtCol.AddChild(titleLbl);

            Label timerLbl = _theme.CreateLabel("", 10, AetherTheme.TextGold);
            txtCol.AddChild(timerLbl);

            Button actBtn = _theme.CreateButton("Jump", "primary", 10, null, () => OnDispatchActionClicked(slotIdx), padX: 5);
            actBtn.CustomMinimumSize = new Vector2(68, 26);
            row.AddChild(actBtn);

            Button disBtn = _theme.CreateButton("X", "wood", 10, null, () => OnDispatchDismissClicked(slotIdx), padX: 4);
            disBtn.CustomMinimumSize = new Vector2(24, 26);
            disBtn.TooltipText = T("dispatch.dismiss_tip", "Dismiss");
            row.AddChild(disBtn);

            var view = new DispatchSlotView
            {
                Panel = card,
                TitleLbl = titleLbl,
                TimerLbl = timerLbl,
                ActionBtn = actBtn,
                DismissBtn = disBtn
            };
            card.MouseEntered += () => card.Modulate = Colors.White;
            card.MouseExited += () =>
            {
                if (view.Severity == DispatchSeverity.Green)
                    card.Modulate = new Color(1f, 1f, 1f, 0.72f);
            };
            _dispatchViews[i] = view;
        }
    }

    private void RefreshDispatchFeedVisuals()
    {
        _renderedDispatchVersion = Snapshot.DispatchVersion;
        int total = Snapshot.DispatchCount;
        int cap = IsMobileLayout ? 2 : MaxVisibleDispatchCards;
        int start = Math.Max(0, total - cap);

        for (int i = 0; i < MaxVisibleDispatchCards; i++)
        {
            DispatchSlotView view = _dispatchViews[i];
            int ringIdx = total - 1 - i;
            if (i >= cap || ringIdx < start || ringIdx < 0)
            {
                view.Panel.Visible = false;
                view.BoundSeq = 0;
                continue;
            }

            ref readonly DispatchCardState st = ref Snapshot.DispatchRing[ringIdx];
            ref readonly DispatchTemplate tmpl = ref DispatchCatalog.Get(st.CardId);
            var sev = (DispatchSeverity)st.Severity;

            view.BoundSeq = st.SequenceId;
            view.Severity = sev;
            view.Panel.AddThemeStyleboxOverride("panel", _theme.PanelDispatch(sev));
            view.Panel.Modulate = sev == DispatchSeverity.Green ? new Color(1f, 1f, 1f, 0.72f) : Colors.White;
            string prefix = (st.CardId >= 19 && st.CardId <= 27)
                ? $"[{AI.KingdomCatalog.GetArchetypeForTeam(st.SourceTeamId).KingdomName}] "
                : "";
            string titleTxt = T($"dsp.{tmpl.Code}.title", tmpl.Title);
            view.TitleLbl.Text = $"{prefix}{titleTxt}";
            view.TitleLbl.AddThemeColorOverride("font_color", sev switch
            {
                DispatchSeverity.Red => AetherTheme.TextDanger,
                DispatchSeverity.Yellow => AetherTheme.TextGold,
                _ => AetherTheme.TextGreen
            });
            view.ActionBtn.Text = T($"dsp.{tmpl.Code}.btn", T($"dsp.act.{tmpl.PrimaryActionLabel}", tmpl.PrimaryActionLabel));
            view.DismissBtn.TooltipText = T("dispatch.dismiss_tip", "Dismiss");
            view.LastShownSec = int.MinValue;
            UpdateDispatchTimerLabel(view, st.GraceSecLeft);
            view.Panel.Visible = true;
        }
    }

    private void RefreshDispatchCountdowns()
    {
        int total = Snapshot.DispatchCount;
        int cap = IsMobileLayout ? 2 : MaxVisibleDispatchCards;
        int start = Math.Max(0, total - cap);
        for (int i = 0; i < MaxVisibleDispatchCards; i++)
        {
            int ringIdx = total - 1 - i;
            if (ringIdx < start || ringIdx < 0) break;
            UpdateDispatchTimerLabel(_dispatchViews[i], Snapshot.DispatchRing[ringIdx].GraceSecLeft);
        }
    }

    private void UpdateDispatchTimerLabel(DispatchSlotView view, float graceSec)
    {
        int sec = graceSec <= 0f ? -1 : (int)MathF.Ceiling(graceSec);
        if (sec == view.LastShownSec) return;
        view.LastShownSec = sec;
        view.TimerLbl.Text = sec < 0 ? T("dispatch.live", "LIVE ALERT") : Tf("dispatch.grace", "Grace: {0}s", sec);
    }

    private void OnDispatchActionClicked(int slotIdx)
    {
        uint seq = _dispatchViews[slotIdx].BoundSeq;
        if (seq == 0) return;
        for (int i = 0; i < Snapshot.DispatchCount; i++)
        {
            if (Snapshot.DispatchRing[i].SequenceId != seq) continue;
            DispatchCardState card = Snapshot.DispatchRing[i];
            ref readonly DispatchTemplate tmpl = ref DispatchCatalog.Get(card.CardId);
            var actType = (DispatchActionType)card.ActionType;
            if (actType == DispatchActionType.PumpRations && _world != null)
            {
                _world.Colony.TryPumpEmergencyRations(_world, card.TargetId);
                ShowToast($"Emergency Rations delivered to Settlement #{card.TargetId + 1}");
            }
            else if (actType == DispatchActionType.HoldFestival && _world != null)
            {
                _world.Colony.TryHoldFestival(_world, card.TargetId);
                ShowToast($"Square Festival opened at Settlement #{card.TargetId + 1}");
            }
            else if (actType == DispatchActionType.SendEscort && _world != null)
            {
                for (int r = 0; r < _world.Colony.RouteCount; r++)
                    _world.Colony.ResumeSupplyRoute(r);
                ShowToast("Escort dispatched — Supply Routes resumed");
            }
            else if (actType == DispatchActionType.AcceptTradePact && _world != null && _brain != null)
            {
                bool ok = _brain.Diplomacy.SignTreaty(_world, _playerTeamId, card.TargetId, AI.DiplomaticTreatyMask.TradePact, _brain.States);
                string kName = AI.KingdomCatalog.GetArchetypeForTeam(card.TargetId).KingdomName;
                ShowToast(ok ? $"Trade Pact signed with {kName}!" : $"Trade Pact declined ({kName})");
            }
            else if (actType == DispatchActionType.AcceptAlliance && _world != null && _brain != null)
            {
                bool ok = _brain.Diplomacy.SignTreaty(_world, _playerTeamId, card.TargetId, AI.DiplomaticTreatyMask.MilitaryAlliance, _brain.States);
                string kName = AI.KingdomCatalog.GetArchetypeForTeam(card.TargetId).KingdomName;
                ShowToast(ok ? $"Military Alliance forged with {kName}!" : $"Alliance requires Trust >= 40 ({kName})");
            }
            else if (actType == DispatchActionType.AcceptPeace && _world != null && _brain != null)
            {
                _brain.Diplomacy.SignPeaceTreaty(_world, _playerTeamId, card.TargetId);
                string kName = AI.KingdomCatalog.GetArchetypeForTeam(card.TargetId).KingdomName;
                ShowToast($"Peace & 600s Truce signed with {kName}!");
            }
            else if (actType == DispatchActionType.SendReliefAid && _world != null && _brain != null)
            {
                bool ok = _brain.Diplomacy.SendReliefAid(_world, _playerTeamId, card.TargetId, _brain.States);
                string kName = AI.KingdomCatalog.GetArchetypeForTeam(card.TargetId).KingdomName;
                ShowToast(ok ? $"Sent Winter Relief Aid to {kName} (+Trust)!" : "Insufficient Crowns (150) for Relief Aid");
            }
            else if (actType == DispatchActionType.ResolveEventOpt1 && _world != null)
            {
                ushort evtId = (ushort)Math.Clamp((int)card.TargetId, 1, 20);
                _world.Director.ResolveDynamicEventChoice(_world, _playerTeamId, evtId, choiceIndex: 0);
                ShowToast($"Resolved {tmpl.Code}: {tmpl.PrimaryActionLabel}");
            }
            else if (actType == DispatchActionType.OpenDrawer && tmpl.DefaultTargetDrawer >= 0)
            {
                ToggleDrawer((EmpireDrawerKind)tmpl.DefaultTargetDrawer);
                if ((card.CardId >= 19 && card.CardId <= 27) || (card.CardId >= 129 && card.CardId <= 139))
                {
                    _activeSubTab = 2;
                    RefreshDrawerContents();
                }
                else if (card.CardId is 12 or 13 or 123 or 124)
                {
                    _activeSubTab = 1;
                    RefreshDrawerContents();
                }
            }
            else if (_camera != null)
            {
                _camera.FocusWorldPoint(new Vector2(card.WorldX, card.WorldY), zoom: Math.Max(1.45f, _camera.Zoom.X));
                ShowToast($"Focused {tmpl.Code}: {tmpl.Title}");
            }
            Snapshot.DismissDispatchBySeq(seq);
            RefreshDispatchFeedVisuals();
            return;
        }
    }

    private void OnDispatchDismissClicked(int slotIdx)
    {
        uint seq = _dispatchViews[slotIdx].BoundSeq;
        if (seq == 0) return;
        if (Snapshot.DismissDispatchBySeq(seq))
            RefreshDispatchFeedVisuals();
    }
}
