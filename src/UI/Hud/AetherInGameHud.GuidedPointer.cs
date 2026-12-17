using System;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private Control _ptrLayer = null!;
    private TextureRect _ptrHandRect = null!;
    private PanelContainer _ptrCalloutPanel = null!;
    private Label _ptrCalloutLbl = null!;
    private Texture2D? _handPtrTex;

    private string _shownPtrCaptionKey = "";
    private float _ptrAnimTime;

    public void BeginColonyBuildPlacement(int settlementId, ColonyBuildingKind kind)
    {
        ClearPendingBuild();
        PendingColonyBuildSettlementId = settlementId;
        PendingColonyBuildKind = (int)kind;
        ShowToast(Tf("colony.toast.place_hint", "LMB to place {0}", T($"colony.bld.{(int)kind}", kind.ToString())));
    }

    public void BeginConvoyLinkPlacement(int sourceSid)
    {
        int altSid = FindNearestOtherPlayerSettlement(sourceSid);
        if (altSid < 0)
        {
            BeginColonyBuildPlacement(sourceSid, ColonyBuildingKind.SettlementHall);
            ShowToast(T("colony.toast.need_second_village"));
            _lastStructHash = int.MinValue;
            return;
        }
        ClearPendingBuild();
        PendingConvoySourceSid = sourceSid;
        _lastStructHash = int.MinValue;
        ShowToast(T("colony.toast.convoy_hint"));
    }

    public bool TryPlacePendingColonyBuilding(Vector2 worldPos, bool keepMode = false)
    {
        if (_world == null || PendingColonyBuildKind < 0) return false;
        var kind = (ColonyBuildingKind)PendingColonyBuildKind;
        int sid = PendingColonyBuildSettlementId;
        int bIdx = _world.Colony.TryConstructColonyBuildingAtWorld(_world, sid, kind, worldPos.X, worldPos.Y);
        if (bIdx < 0) return false;

        _lastStructHash = int.MinValue;
        ShowToast(T($"colony.bld.{(int)kind}", kind.ToString()));
        if (!keepMode) ClearPendingBuild();
        return true;
    }

    public bool TryLinkPendingConvoyAt(Vector2 worldPos)
    {
        if (_world == null || PendingConvoySourceSid < 0) return false;
        int src = PendingConvoySourceSid;
        int teamFilter = _isSandboxMode ? -1 : _playerTeamId;
        int dst = _world.Colony.Settlements.FindSettlementAtWorldPoint(worldPos.X, worldPos.Y, teamFilter, 96f);
        return dst >= 0 && dst != src && TryLinkConvoyPair(src, dst);
    }

    private bool TryLinkConvoyPair(int src, int dst)
    {
        if (_world == null || dst < 0 || dst == src) return false;
        int routeIdx = _world.Colony.CreateSupplyRoute((byte)_playerTeamId, src, dst, ColonyResourceKind.Rations, autoReplace: true);
        if (routeIdx < 0) return false;

        _world.Director.NotifyPlayerLinkedConvoy(_playerTeamId);
        ClearPendingBuild();
        _lastStructHash = int.MinValue;
        ShowToast(Tf("colony.toast.convoy_linked", "Convoy: #{0} -> #{1}", src + 1, dst + 1));
        return true;
    }

    private int FindNearestOtherPlayerSettlement(int sourceSid)
    {
        if (_world == null) return -1;
        SettlementStore ss = _world.Colony.Settlements;
        if ((uint)sourceSid >= SettlementStore.MaxSettlements || !ss.Active[sourceSid]) return -1;
        float sx = ss.PosX[sourceSid], sy = ss.PosY[sourceSid], bestD2 = float.MaxValue;
        int best = -1;
        for (int i = 0; i < ss.SettlementCount; i++)
        {
            if (i == sourceSid || !ss.Active[i] || ss.OwnerTeam[i] != _playerTeamId) continue;
            float d2 = (ss.PosX[i] - sx) * (ss.PosX[i] - sx) + (ss.PosY[i] - sy) * (ss.PosY[i] - sy);
            if (d2 < bestD2) { bestD2 = d2; best = i; }
        }
        return best;
    }

    private void BuildGuidedPointerOverlay()
    {
        _ptrLayer = new Control
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _ptrLayer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_ptrLayer);

        _ptrHandRect = new TextureRect
        {
            Texture = _handPtrTex ?? _uiAtlas.GetIcon("cursor_pointer"),
            CustomMinimumSize = new Vector2(34, 34),
            Size = new Vector2(34, 34),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _ptrLayer.AddChild(_ptrHandRect);

        _ptrCalloutPanel = new PanelContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _ptrCalloutPanel.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(8, 4, 0.96f));
        _ptrLayer.AddChild(_ptrCalloutPanel);

        _ptrCalloutLbl = _theme.CreateLabel("", 10, AetherTheme.TextGold, bold: true);
        _ptrCalloutLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
        _ptrCalloutPanel.AddChild(_ptrCalloutLbl);
    }

    private void StepGuidedPointer(float dt)
    {
        if (_ptrLayer == null || _world == null) return;
        bool allow = !_isSandboxMode && !IsQuickGuideOpen && !IsPauseMenuOpen && !IsDrawerOpen &&
                     (_settings == null || _settings.ShowGuidedPointer);
        if (!allow)
        {
            _ptrLayer.Visible = false;
            return;
        }

        ResolvePointerTarget(out Control? targetCtrl, out string captionKey, out bool worldGhostMode);
        if (!worldGhostMode && (targetCtrl == null || !IsInstanceValid(targetCtrl) || !targetCtrl.Visible))
        {
            _ptrLayer.Visible = false;
            return;
        }

        _ptrAnimTime += dt;
        float bob = MathF.Sin(_ptrAnimTime * 5.8f) * 5.5f;
        Vector2 vp = _ptrLayer.GetViewportRect().Size;
        if (vp.X < 64f || vp.Y < 64f) vp = new Vector2(1280f, 720f);

        if (!_shownPtrCaptionKey.Equals(captionKey, StringComparison.Ordinal))
        {
            _shownPtrCaptionKey = captionKey;
            _ptrCalloutLbl.Text = T(captionKey);
            _ptrCalloutPanel.ResetSize();
        }

        _ptrLayer.Visible = true;
        if (worldGhostMode)
        {
            _ptrHandRect.FlipV = true;
            Vector2 wPos = new(vp.X * 0.50f - 17f, vp.Y * 0.42f + bob);
            _ptrHandRect.Position = wPos;
            _ptrCalloutPanel.Position = new Vector2(
                Math.Clamp(wPos.X - _ptrCalloutPanel.Size.X * 0.5f + 17f, 12f, vp.X - _ptrCalloutPanel.Size.X - 12f),
                wPos.Y - _ptrCalloutPanel.Size.Y - 4f);
            return;
        }

        Rect2 tr = targetCtrl!.GetGlobalRect();
        bool pointDownAtBottomBtn = tr.Position.Y > vp.Y * 0.55f;
        _ptrHandRect.FlipV = pointDownAtBottomBtn;

        float hx = Math.Clamp(tr.Position.X + tr.Size.X * 0.5f - 17f, 8f, vp.X - 42f);
        float hy = pointDownAtBottomBtn
            ? Math.Max(8f, tr.Position.Y - 38f + bob)
            : Math.Min(vp.Y - 42f, tr.Position.Y + tr.Size.Y + 4f - bob);

        _ptrHandRect.Position = new Vector2(hx, hy);
        float callY = pointDownAtBottomBtn
            ? Math.Max(8f, hy - _ptrCalloutPanel.Size.Y - 3f)
            : hy + 36f;
        float callX = Math.Clamp(hx - _ptrCalloutPanel.Size.X * 0.5f + 17f, 10f, vp.X - Math.Max(120f, _ptrCalloutPanel.Size.X) - 10f);
        _ptrCalloutPanel.Position = new Vector2(callX, callY);
    }

    private void ResolvePointerTarget(out Control? targetCtrl, out string captionKey, out bool worldGhostMode)
    {
        targetCtrl = null;
        captionKey = "";
        worldGhostMode = false;

        if (PendingColonyBuildKind >= 0 || !string.IsNullOrEmpty(PendingBuildUnitName))
        {
            captionKey = "ptr.world_place";
            worldGhostMode = true;
            return;
        }
        if (PendingConvoySourceSid >= 0)
        {
            if (_selectedColonyKind == (int)ColonyBuildingKind.SettlementHall && _autoLinkConvoyBtn != null && _autoLinkConvoyBtn.Visible)
            {
                targetCtrl = _autoLinkConvoyBtn;
                captionKey = "ptr.auto_link_convoy";
            }
            else
            {
                captionKey = "ptr.click_second_village";
                worldGhostMode = true;
            }
            return;
        }

        byte step = Snapshot.ObjectiveStep;
        byte mask = Snapshot.ObjectiveMask;
        if (_selectedFactorySlot >= 0 && _selectedFactoryEmptyQueue && _objProdBtn != null)
        {
            targetCtrl = _objProdBtn;
            captionKey = "ptr.train_troop";
            return;
        }
        if (step == 0 || step >= 5) return;

        bool hallSelected = _selectedColonyKind == (int)ColonyBuildingKind.SettlementHall;
        bool danceSelected = _selectedColonyKind == (int)ColonyBuildingKind.DanceFloor;

        if (step == 1)
        {
            if (hallSelected && _objHighlightBtn != null)
            {
                targetCtrl = _objHighlightBtn;
                captionKey = !_civicBuildMenuOpen
                    ? "ptr.open_civic"
                    : ((mask & (1 << 0)) == 0 ? "ptr.build_farm" : "ptr.build_kitchen");
            }
            else
            {
                targetCtrl = _objJumpBtn;
                captionKey = "ptr.jump_hall";
            }
            return;
        }

        if (step == 2)
        {
            if ((mask & (1 << 2)) == 0)
            {
                if (hallSelected && _objHighlightBtn != null)
                {
                    targetCtrl = _objHighlightBtn;
                    captionKey = !_civicBuildMenuOpen ? "ptr.open_civic" : "ptr.build_dance";
                }
                else
                {
                    targetCtrl = _objJumpBtn;
                    captionKey = "ptr.jump_hall";
                }
            }
            else if (danceSelected && _objHighlightBtn != null)
            {
                targetCtrl = _objHighlightBtn;
                captionKey = "ptr.hold_festival";
            }
            else
            {
                targetCtrl = _objJumpBtn;
                captionKey = "ptr.jump_dance";
            }
            return;
        }

        if (step == 3)
        {
            if (_selectedFactorySlot >= 0 && _selectedFactoryEmptyQueue && _objProdBtn != null)
            {
                targetCtrl = _objProdBtn;
                captionKey = "ptr.train_troop";
            }
            else if ((mask & (1 << 4)) == 0)
            {
                if (hallSelected && _objHighlightBtn != null)
                {
                    targetCtrl = _objHighlightBtn;
                    captionKey = !_civicBuildMenuOpen ? "ptr.open_civic" : "ptr.build_tower";
                }
                else
                {
                    targetCtrl = _objJumpBtn;
                    captionKey = "ptr.jump_hall";
                }
            }
            else
            {
                targetCtrl = _objJumpBtn;
                captionKey = "ptr.clear_hive";
            }
            return;
        }

        if (step == 4)
        {
            if (_ascendEraBtn != null && _ascendEraBtn.Visible)
            {
                targetCtrl = _ascendEraBtn;
                captionKey = "ptr.ascend_era2";
            }
            else if ((mask & (1 << 6)) == 0)
            {
                if (hallSelected && _objHighlightBtn != null)
                {
                    targetCtrl = _objHighlightBtn;
                    captionKey = _civicBuildMenuOpen ? "ptr.back_for_convoy" : "ptr.link_convoy";
                }
                else
                {
                    targetCtrl = _objJumpBtn;
                    captionKey = "ptr.jump_hall";
                }
            }
            else
            {
                targetCtrl = _drawerTabBtns[0];
                captionKey = "ptr.era2_progress";
            }
        }
    }
}
