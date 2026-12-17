using System;
using Godot;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private readonly sbyte[] _savedUnitMountIdx = new sbyte[UnitStore.Capacity];
    private readonly byte[] _savedUnitMountKind = new byte[UnitStore.Capacity];
    private readonly sbyte[] _savedCitMountIdx = new sbyte[ColonySimulationSystem.MaxVisualCitizens];
    private readonly byte[] _savedCitMountKind = new byte[ColonySimulationSystem.MaxVisualCitizens];
    private bool _mountRestoreInit;

    private void BuildSelectedMonsterInspector(int monsterSlot)
    {
        if (_world == null || !_world.WorldEcology.Monsters.IsAliveSlot(monsterSlot)) return;

        HideActorBarsAndSkillHotbar();

        MonsterTemplate? tpl = _realmCatalog?.GetMonster(Snapshot.SelectedMonsterTemplateId);
        string name = tpl?.Name ?? $"Monster #{Snapshot.SelectedMonsterTemplateId}";
        bool isBoss = Snapshot.SelectedMonsterIsBoss != 0;
        string kindTag = isBoss ? T("realm.mob.boss_tag", "[WORLD BOSS]") : T("realm.mob.normal_tag", "[Monster]");
        string elemStr = GetElementDisplayName(Snapshot.SelectedMonsterElement);
        uint xpReward = WorldEcologySystem.ComputeMonsterKillXp(Snapshot.SelectedMonsterLevel, isBoss);

        Texture2D? mobTex = GetMonsterPreviewTexture(Snapshot.SelectedMonsterTemplateId);
        var card = new PanelContainer { CustomMinimumSize = new Vector2(56, 56) };
        card.AddThemeStyleboxOverride("panel", _theme.PanelTopBar(4, 4));
        card.AddChild(new TextureRect
        {
            Texture = mobTex,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            CustomMinimumSize = new Vector2(48, 48)
        });
        _selPortraitsBox.AddChild(card);

        _selTitleLbl.Text = $"{kindTag} {name}  •  Lv.{Snapshot.SelectedMonsterLevel} ({elemStr})";
        _selSubLbl.Text = $"HP {Snapshot.SelectedMonsterHp:0}/{Snapshot.SelectedMonsterMaxHp:0}  •  ATK {Snapshot.SelectedMonsterAtk:0}  DEF {Snapshot.SelectedMonsterDef:0}  MDEF {Snapshot.SelectedMonsterMDef:0}  •  +{xpReward} XP";
        double maxHp = Math.Max(1.0, Snapshot.SelectedMonsterMaxHp);
        _selHpBar.Value = Math.Clamp(Snapshot.SelectedMonsterHp * 100.0 / maxHp, 0.0, 100.0);
        _manualLockBtn.Visible = false;

        if (_selRpgGearLbl != null)
        {
            _selRpgGearLbl.Visible = Snapshot.SelectedMonsterBuffCount > 0;
            if (Snapshot.SelectedMonsterBuffCount > 0)
                _selRpgGearLbl.Text = FormatBuffSummary(Snapshot.SelectedMonsterBuffCount, Snapshot.SelectedMonsterBuffIds, Snapshot.SelectedMonsterBuffRemSec);
        }

        ClearCmdGrid();
        if (_cmdGridBox is GridContainer gc) gc.Columns = 2;
        _cmdGridBox.AddChild(MakeCmdBtn(T("sel.mob.attack_all", "Attack Target"), () => OrderPlayerSquadAttackPoint(Snapshot.SelectedMonsterX, Snapshot.SelectedMonsterY), "danger"));
        _cmdGridBox.AddChild(MakeCmdBtn(T("sel.mob.center_cam", "Focus"), () => _camera?.FocusWorldPoint(new Vector2(Snapshot.SelectedMonsterX, Snapshot.SelectedMonsterY), zoom: MathF.Max(1.0f, _camera.Zoom.X)), "wood"));
    }

    private void AddMountToggleButtonToCmdGrid(in ActorProfileData prof)
    {
        if (prof.Enabled == 0) return;
        string lbl = prof.MountIndex >= 0 ? T("sel.actor.dismount", "Dismount") : T("sel.actor.mount", "Mount");
        _cmdGridBox.AddChild(MakeCmdBtn(lbl, ToggleSelectedActorMount, prof.MountIndex >= 0 ? "primary" : "wood"));
    }

    private void EnsureMountCacheInit()
    {
        if (_mountRestoreInit) return;
        Array.Fill(_savedUnitMountIdx, (sbyte)-1);
        Array.Fill(_savedCitMountIdx, (sbyte)-1);
        _mountRestoreInit = true;
    }

    public void ToggleSelectedActorMount()
    {
        if (_world == null || Snapshot.SelectedActorIndex < 0) return;
        EnsureMountCacheInit();
        int actorIdx = Snapshot.SelectedActorIndex;
        if (ActorBuffCooldownStore.IsCitizenActor(actorIdx))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIdx);
            if ((uint)cIdx >= (uint)_world.Colony.VisualCitizenCount) return;
            ref ActorProfileData p = ref _world.Colony.Citizens[cIdx].Profile;
            ToggleMountRef(ref p, ref _savedCitMountIdx[cIdx], ref _savedCitMountKind[cIdx]);
            _world.Colony.Citizens[cIdx].MoveSpeed = ActorProgressionSystem.ComputeMountMoveSpeed(_realmCatalog, in p);
        }
        else if ((uint)actorIdx < UnitStore.Capacity)
        {
            ref ActorProfileData p = ref _world.Actors.UnitProfiles[actorIdx];
            ToggleMountRef(ref p, ref _savedUnitMountIdx[actorIdx], ref _savedUnitMountKind[actorIdx]);
            _world.Store.MaxSpeed[actorIdx] = MathF.Max(36f, ActorProgressionSystem.ComputeMountMoveSpeed(_realmCatalog, in p));
        }
        _lastStructHash = int.MinValue;
    }

    private void ToggleMountRef(ref ActorProfileData p, ref sbyte savedIdx, ref byte savedKind)
    {
        if (p.MountIndex >= 0)
        {
            savedIdx = p.MountIndex;
            savedKind = p.MountKind;
            p.MountIndex = -1;
            p.MountKind = 0;
        }
        else
        {
            p.MountIndex = savedIdx >= 0 ? savedIdx : (sbyte)0;
            p.MountKind = savedKind > 0 ? savedKind : (byte)MountCategory.NormalMount;
        }
        p.SetManualGearLock(true);
        ActorProgressionSystem.RecomputeStats(ref p, out _);
    }

    public bool TryCastActorSkillSlot(int slotIdx)
    {
        if (_world == null || Snapshot.SelectedActorIndex < 0) return false;
        if ((uint)slotIdx >= Snapshot.SelectedActorSkillCount) return false;
        bool isClan = Snapshot.SelectedActorClanSkillActive != 0 && slotIdx == Snapshot.SelectedActorSkillCount - 1;
        int skillId = Snapshot.SelectedActorSkillIds[slotIdx];
        int targetActor = Snapshot.SelectedMonsterSlot >= 0 && _world.WorldEcology.Monsters.IsAliveSlot(Snapshot.SelectedMonsterSlot)
            ? ActorBuffCooldownStore.WorldMonsterToActorIndex(Snapshot.SelectedMonsterSlot)
            : Snapshot.SelectedActorIndex;
        SkillCastOutcome res = _world.SkillCombat.TryCastSkill(_world, Snapshot.SelectedActorIndex, skillId, targetActor, isClan);
        if (!res.Accepted)
            return false;
        _lastStructHash = int.MinValue;
        return true;
    }

    private void SetSelectedCitizenOrder(int citIdx, CitizenState state, CitizenJobKind? taskCareer = null)
    {
        if (_world == null || (uint)citIdx >= (uint)_world.Colony.VisualCitizenCount) return;
        if (taskCareer.HasValue)
        {
            if (!_world.Colony.TryCommandCitizenWorkState(_world, citIdx, state, taskCareer.Value))
            {
                ShowToast(T("sel.citizen.strike_err"));
                return;
            }
        }
        else
        {
            _world.Colony.CancelCitizenCurrentTask(citIdx, lockManualIdle: false);
            ref var u = ref _world.Colony.Citizens[citIdx];
            if (u.Alive == 0 || u.State == CitizenState.Strike) return;
            u.State = state;
            u.PrevTaskState = state;
            u.StateTimerSec = 22f;
            u.ManualLocked = 0;
        }
        _lastStructHash = int.MinValue;
    }

    private void ClearSelectedUnitsInStore()
    {
        if (_world == null) return;
        UnitStore st = _world.Store;
        for (int i = 0; i < st.ActiveCount; i++)
            st.Flags[st.ActiveIndices[i]] &= ~UnitFlags.Selected;
    }

    private void DeploySelectedCitizenAsSoldier(int citIdx)
    {
        if (_world == null) return;
        if (_world.Colony.TryConvertCitizenToSoldierUnit(_world, citIdx, out UnitHandle h))
        {
            Snapshot.SelectedCitizenIdx = -1;
            ClearSelectedUnitsInStore();
            _world.Store.Flags[h.Index] |= UnitFlags.Selected;
            _lastStructHash = int.MinValue;
            ShowToast(T("sel.cit.deployed_soldier", "Citizen deployed as Soldier!"));
        }
        else ShowToast(T("sel.citizen.strike_err"));
    }

    private void ReturnSelectedSoldierToCitizen(int unitSlot)
    {
        if (_world == null) return;
        if (_world.Colony.TryConvertSoldierUnitToCitizen(_world, unitSlot, out int citIdx))
        {
            ClearSelectedUnitsInStore();
            Snapshot.SelectedCitizenIdx = citIdx;
            _lastStructHash = int.MinValue;
            ShowToast(T("sel.unit.returned_citizen", "Soldier returned to Village!"));
        }
        else ShowToast(T("court.promote_cit_fail", "Cannot convert unit."));
    }

    private void StopSelectedCitizenTask(int citIdx)
    {
        if (_world == null) return;
        if (_world.Colony.CancelCitizenCurrentTask(citIdx, lockManualIdle: true))
            Snapshot.SelectionManualLocked = true;
        _lastStructHash = int.MinValue;
    }

    private void IssueCitizenRestHome(int citIdx)
    {
        if (_world == null || (uint)citIdx >= (uint)_world.Colony.VisualCitizenCount) return;
        ref var u = ref _world.Colony.Citizens[citIdx];
        if (u.Alive == 0 || u.State == CitizenState.Strike) return;
        _world.Colony.CancelCitizenCurrentTask(citIdx, lockManualIdle: false);
        int sid = u.HomeSettlementId;
        if ((uint)sid < SettlementStore.MaxSettlements && _world.Colony.Settlements.Active[sid])
        {
            u.TargetX = _world.Colony.Settlements.PosX[sid];
            u.TargetY = _world.Colony.Settlements.PosY[sid];
        }
        u.State = CitizenState.Rest;
        u.PrevTaskState = CitizenState.Work;
        u.ManualLocked = 0;
        _lastStructHash = int.MinValue;
    }

    private void PromoteSelectedCitizenToOfficer(int citIdx)
    {
        if (_world == null) return;
        int cmdId = _world.Commanders.CommissionOfficerFromCitizen(_world, citIdx);
        if (cmdId >= 0)
        {
            Snapshot.SelectedCitizenIdx = -1;
            _lastStructHash = int.MinValue;
            ShowToast(T("court.promote_cit_ok", "Citizen promoted to Officer!"));
        }
        else ShowToast(T("court.promote_cit_fail", "Cannot promote citizen."));
    }

    private void OrderPlayerSquadAttackPoint(float wx, float wy)
    {
        if (_world == null) return;
        Span<int> slots = stackalloc int[64];
        int count = 0;
        UnitStore st = _world.Store;
        for (int i = 0; i < st.ActiveCount && count < slots.Length; i++)
        {
            int s = st.ActiveIndices[i];
            if (st.TeamId[s] == _playerTeamId && (st.Flags[s] & UnitFlags.Selected) != 0 && (st.Flags[s] & UnitFlags.Building) == 0)
                slots[count++] = s;
        }
        if (count > 0)
            _world.IssueAttackMoveOrder(slots[..count], wx, wy);
    }

    private string GetClassAndElementLabel(byte classId) => classId switch
    {
        1 => T("realm.class.1", "Chiến Binh (Mộc)"),
        2 => T("realm.class.2", "Pháp Sư (Thủy)"),
        3 => T("realm.class.3", "Đấu Sĩ (Hỏa)"),
        4 => T("realm.class.4", "Cung Thủ (Thổ)"),
        _ => T("realm.class.0", "Kiếm Khách (Kim)")
    };

    private string GetElementDisplayName(byte elem) => elem switch
    {
        0 => T("realm.elem.0", "Kim"),
        1 => T("realm.elem.1", "Mộc"),
        2 => T("realm.elem.2", "Thủy"),
        3 => T("realm.elem.3", "Hỏa"),
        4 => T("realm.elem.4", "Thổ"),
        _ => T("realm.elem.neutral", "Thường")
    };

    private string GetWeaponName(byte clsId, byte styleId)
    {
        if (_realmCatalog == null) return $"VK#{styleId}";
        int c = Math.Clamp((int)clsId, 0, _realmCatalog.WeaponsByClassAndStyle.GetLength(0) - 1);
        int s = Math.Clamp((int)styleId, 0, _realmCatalog.WeaponsByClassAndStyle.GetLength(1) - 1);
        return _realmCatalog.WeaponsByClassAndStyle[c, s]?.Name ?? $"VK#{styleId}";
    }

    private string GetSkinName(short idx)
        => _realmCatalog != null && (uint)idx < (uint)_realmCatalog.AllSkins.Length ? _realmCatalog.AllSkins[idx].Name : $"Áo#{idx}";

    private string GetMountName(byte kind, sbyte idx)
    {
        if (_realmCatalog == null || idx < 0) return T("realm.none", "None");
        if (kind == (byte)MountCategory.Dragon && (uint)idx < (uint)_realmCatalog.AllDragons.Length)
            return _realmCatalog.AllDragons[idx].Name;
        if (kind == (byte)MountCategory.ThanThu && (uint)idx < (uint)_realmCatalog.AllThanThus.Length)
            return _realmCatalog.AllThanThus[idx].Name;
        if ((uint)idx < (uint)_realmCatalog.AllMounts.Length)
            return _realmCatalog.AllMounts[idx].Name;
        return $"Mount#{idx}";
    }

    private string GetPetName(sbyte idx)
        => _realmCatalog != null && (uint)idx < (uint)_realmCatalog.AllPets.Length ? _realmCatalog.AllPets[idx].Name : $"Pet#{idx}";
}
