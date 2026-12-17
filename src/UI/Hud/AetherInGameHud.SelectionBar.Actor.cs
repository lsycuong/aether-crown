using System;
using System.Text;
using Godot;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Command;
using AetherCrown.Units;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private const int MaxHudSkillButtons = ActorBuffCooldownStore.MaxSkillSlotsPerActor;

    private PanelContainer? _actorSkillBarPanel;
    private readonly Button[] _skillSlotBtns = new Button[MaxHudSkillButtons];
    private readonly TextureRect[] _skillSlotIcons = new TextureRect[MaxHudSkillButtons];
    private readonly Label[] _skillSlotLvLbls = new Label[MaxHudSkillButtons];
    private readonly Label[] _skillSlotKeyLbls = new Label[MaxHudSkillButtons];
    private readonly Label[] _skillSlotCdLbls = new Label[MaxHudSkillButtons];
    private readonly int[] _cachedSkillTooltipSig = new int[MaxHudSkillButtons];

    private HBoxContainer? _selRpgBarsRow;
    private ProgressBar? _selMpBar;
    private Label? _selMpLbl;
    private ProgressBar? _selExpBar;
    private Label? _selExpLbl;
    private Label? _selRpgGearLbl;

    private readonly StringBuilder _rpgTextSb = new(192);

    private void BuildActorSkillHotbar(VBoxContainer parentCol)
    {
        _actorSkillBarPanel = new PanelContainer
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _actorSkillBarPanel.AddThemeStyleboxOverride("panel", _theme.PanelTopBar(6, 3, 0.94f));
        parentCol.AddChild(_actorSkillBarPanel);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 3);
        _actorSkillBarPanel.AddChild(row);

        for (int i = 0; i < MaxHudSkillButtons; i++)
        {
            int slotIdx = i;
            Button btn = _theme.CreateButton("", "wood", 9, null, () => TryCastActorSkillSlot(slotIdx), padX: 2);
            btn.CustomMinimumSize = new Vector2(36, 36);
            if (_skillSlotStyle != null)
                btn.AddThemeStyleboxOverride("normal", _skillSlotStyle);

            var ico = new TextureRect
            {
                CustomMinimumSize = new Vector2(22, 22),
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            ico.SetAnchorsPreset(Control.LayoutPreset.Center);
            ico.OffsetLeft = -11f;
            ico.OffsetTop = -11f;
            ico.OffsetRight = 11f;
            ico.OffsetBottom = 11f;
            btn.AddChild(ico);

            Label lvLbl = _theme.CreateLabel("", 8, AetherTheme.TextGold, bold: true);
            lvLbl.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
            lvLbl.OffsetLeft = 2f;
            lvLbl.OffsetTop = 1f;
            lvLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
            btn.AddChild(lvLbl);

            Label keyLbl = _theme.CreateLabel(ResolveSkillSlotKeyTag(i, isClan: false), 8, AetherTheme.TextMuted, bold: true);
            keyLbl.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
            keyLbl.OffsetLeft = -18f;
            keyLbl.OffsetTop = -12f;
            keyLbl.OffsetRight = -2f;
            keyLbl.OffsetBottom = -1f;
            keyLbl.HorizontalAlignment = HorizontalAlignment.Right;
            keyLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
            btn.AddChild(keyLbl);

            Label cdLbl = _theme.CreateLabel("", 10, AetherTheme.TextDanger, bold: true);
            cdLbl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            cdLbl.HorizontalAlignment = HorizontalAlignment.Center;
            cdLbl.VerticalAlignment = VerticalAlignment.Center;
            cdLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
            btn.AddChild(cdLbl);

            _skillSlotBtns[i] = btn;
            _skillSlotIcons[i] = ico;
            _skillSlotLvLbls[i] = lvLbl;
            _skillSlotKeyLbls[i] = keyLbl;
            _skillSlotCdLbls[i] = cdLbl;
            _cachedSkillTooltipSig[i] = int.MinValue;
            row.AddChild(btn);
        }
    }

    private void BuildActorBarsAndGearRow(VBoxContainer infoCol)
    {
        _selRpgBarsRow = new HBoxContainer { Visible = false };
        _selRpgBarsRow.AddThemeConstantOverride("separation", 6);
        infoCol.AddChild(_selRpgBarsRow);

        _selMpBar = _theme.CreatePixelProgressBar(new Color(0.24f, 0.56f, 0.96f, 1f), 6f);
        _selMpBar.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _selRpgBarsRow.AddChild(_selMpBar);

        _selMpLbl = _theme.CreateLabel("MP", 10, AetherTheme.TextCyan);
        _selMpLbl.CustomMinimumSize = new Vector2(68, 0);
        _selRpgBarsRow.AddChild(_selMpLbl);

        _selExpBar = _theme.CreatePixelProgressBar(new Color(0.95f, 0.78f, 0.22f, 1f), 6f);
        _selExpBar.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _selRpgBarsRow.AddChild(_selExpBar);

        _selExpLbl = _theme.CreateLabel("EXP", 10, AetherTheme.TextGold);
        _selExpLbl.CustomMinimumSize = new Vector2(56, 0);
        _selRpgBarsRow.AddChild(_selExpLbl);

        _selRpgGearLbl = _theme.CreateLabel("", 10, AetherTheme.TextPrimary);
        _selRpgGearLbl.ClipText = true;
        _selRpgGearLbl.Visible = false;
        infoCol.AddChild(_selRpgGearLbl);
    }

    private static string ResolveSkillSlotKeyTag(int idx, bool isClan)
    {
        if (isClan) return "C";
        return idx switch
        {
            0 => "1/Q",
            1 => "2/W",
            2 => "3/E",
            3 => "4/R",
            4 => "5",
            5 => "6",
            6 => "7",
            7 => "8",
            8 => "9",
            9 => "0",
            10 => "-",
            _ => "C"
        };
    }

    private void HideActorBarsAndSkillHotbar()
    {
        if (_actorSkillBarPanel != null) _actorSkillBarPanel.Visible = false;
        if (_selRpgBarsRow != null) _selRpgBarsRow.Visible = false;
        if (_selRpgGearLbl != null) _selRpgGearLbl.Visible = false;
    }

    private void UpdateActorLiveBarsAndCooldowns()
    {
        if (Snapshot.SelectedActorIndex >= 0 && Snapshot.SelectedActorProfile.Enabled != 0)
        {
            ref readonly ActorProfileData p = ref Snapshot.SelectedActorProfile;
            if (_selRpgBarsRow != null) _selRpgBarsRow.Visible = true;
            if (_selMpBar != null)
                _selMpBar.Value = p.MaxMp > 0 ? Math.Clamp(p.CurrentMp * 100.0 / p.MaxMp, 0.0, 100.0) : 100.0;
            if (_selMpLbl != null)
                _selMpLbl.Text = $"MP {p.CurrentMp}/{Math.Max(1, p.MaxMp)}";
            if (_selExpBar != null)
                _selExpBar.Value = p.ExpToNext > 0 ? Math.Clamp(p.Exp * 100.0 / p.ExpToNext, 0.0, 100.0) : 100.0;
            if (_selExpLbl != null)
                _selExpLbl.Text = p.Level >= ActorProfileData.MaxLevel ? "MAX" : $"{(p.ExpToNext > 0 ? (int)(p.Exp * 100 / p.ExpToNext) : 0)}%";

            RefreshSkillHotbarLiveState();
        }
        else if (Snapshot.SelectedMonsterSlot >= 0)
        {
            double mMax = Math.Max(1.0, Snapshot.SelectedMonsterMaxHp);
            _selHpBar.Value = Math.Clamp(Snapshot.SelectedMonsterHp * 100.0 / mMax, 0.0, 100.0);
        }
    }

    private void RefreshSkillHotbarLiveState()
    {
        if (_actorSkillBarPanel == null) return;
        int count = Snapshot.SelectedActorSkillCount;
        if (count <= 0 || Snapshot.SelectedActorProfile.Enabled == 0)
        {
            _actorSkillBarPanel.Visible = false;
            return;
        }

        _actorSkillBarPanel.Visible = true;
        int clsId = Snapshot.SelectedActorProfile.ClassId;
        bool hasClan = Snapshot.SelectedActorClanSkillActive != 0;

        for (int i = 0; i < MaxHudSkillButtons; i++)
        {
            Button btn = _skillSlotBtns[i];
            if (i >= count)
            {
                btn.Visible = false;
                continue;
            }

            btn.Visible = true;
            bool isClan = hasClan && i == count - 1;
            int skId = Snapshot.SelectedActorSkillIds[i];
            byte skLv = Snapshot.SelectedActorSkillLevels[i];
            float cd = Snapshot.SelectedActorSkillCooldowns[i];
            int actorLv = Snapshot.SelectedActorProfile.Level;

            _skillSlotIcons[i].Texture = GetSkillIconTexture(clsId, skId, isClan);
            _skillSlotKeyLbls[i].Text = ResolveSkillSlotKeyTag(i, isClan);
            _skillSlotCdLbls[i].Text = cd > 0.05f ? $"{cd:0.0}" : "";
            _skillSlotIcons[i].Modulate = skLv > 0
                ? (cd > 0.05f ? new Color(0.55f, 0.55f, 0.55f, 0.9f) : Colors.White)
                : new Color(0.35f, 0.35f, 0.35f, 0.7f);

            int sig = (clsId << 20) ^ (skId << 12) ^ (skLv << 4) ^ (isClan ? 1 : 0) ^ (actorLv << 24);
            if (_cachedSkillTooltipSig[i] != sig)
            {
                _cachedSkillTooltipSig[i] = sig;
                SkillDefinition? skDef = ResolveSkillDefinition(clsId, skId, isClan);
                if (skLv > 0)
                {
                    _skillSlotLvLbls[i].Text = $"L{skLv}";
                    _skillSlotLvLbls[i].AddThemeColorOverride("font_color", AetherTheme.TextGold);
                }
                else
                {
                    int reqUnlock = skDef != null ? ActorProgressionSystem.RequiredLevelForNext(skDef, 0) : 1;
                    _skillSlotLvLbls[i].Text = reqUnlock > 1 ? $"v{reqUnlock}" : "";
                    _skillSlotLvLbls[i].AddThemeColorOverride("font_color", AetherTheme.TextMuted);
                }
                btn.TooltipText = BuildSkillTooltipText(skDef, clsId, skId, skLv, isClan);
            }
        }
    }

    private SkillDefinition? ResolveSkillDefinition(int classId, int skillId, bool isClan)
    {
        if (_realmCatalog == null) return null;
        if (isClan) return _realmCatalog.GetClanSkill(skillId);
        int cls = Math.Clamp(classId, 0, 4);
        return (uint)skillId < (uint)_realmCatalog.ClassSkillsByClassAndId.GetLength(1)
            ? _realmCatalog.ClassSkillsByClassAndId[cls, skillId]
            : null;
    }

    private string BuildSkillTooltipText(SkillDefinition? sk, int classId, int skillId, byte skLv, bool isClan)
    {
        string nm = sk?.Name ?? GetSkillDisplayName(classId, skillId, isClan);
        if (sk == null) return $"{nm} (Lv.{skLv})";

        int reqUnlock = ActorProgressionSystem.RequiredLevelForNext(sk, 0);
        if (skLv == 0)
        {
            int d1 = ActorBuffCooldownStore.ReadLevelValue(sk.DamagePercentByLevel, 1);
            int d10 = ActorBuffCooldownStore.ReadLevelValue(sk.DamagePercentByLevel, 10);
            return $"{nm} (Chưa học • Yêu cầu Lv.{reqUnlock})\n{sk.Description}\nSát thương/hiệu lực (+1..+10): {d1}%..{d10}% | Tầm: {sk.Range}px";
        }

        int dmgPct = ActorBuffCooldownStore.ReadLevelValue(sk.DamagePercentByLevel, skLv);
        int mpCost = ActorBuffCooldownStore.ReadLevelValue(sk.MpCostByLevel, skLv);
        int cdMs = ActorBuffCooldownStore.ReadLevelValue(sk.CooldownMsByLevel, skLv);
        string nextReq = skLv < 10 ? $" | Nâng tiếp: Lv.{ActorProgressionSystem.RequiredLevelForNext(sk, skLv)}" : " | Đạt tối đa (+10)";
        string kindStr = sk.IsPassive ? "Bị động" : $"MP: {mpCost} | Hồi: {cdMs * 0.001f:0.##}s | Tầm: {sk.Range}px";
        return $"{nm} (+{skLv}/10)\n{sk.Description}\nTỷ lệ: {dmgPct}% | {kindStr}{nextReq}";
    }

    private string GetSkillDisplayName(int classId, int skillId, bool isClan)
    {
        if (_realmCatalog == null) return $"Skill #{skillId}";
        if (isClan)
            return (uint)skillId < (uint)_realmCatalog.AllClanSkills.Length ? _realmCatalog.AllClanSkills[skillId].Name : $"Clan #{skillId}";
        int cls = Math.Clamp(classId, 0, 4);
        return (uint)skillId < (uint)_realmCatalog.ClassSkillsByClassAndId.GetLength(1)
            ? (_realmCatalog.ClassSkillsByClassAndId[cls, skillId]?.Name ?? $"Skill #{skillId}")
            : $"Skill #{skillId}";
    }

    private void BuildSelectedActorInspector(
        int primarySlot,
        int selectedCmdId,
        RwUnitDef? pDef,
        float hpSum,
        float maxHpSum,
        int selCount)
    {
        if (_world == null) return;
        ref readonly ActorProfileData prof = ref Snapshot.SelectedActorProfile;

        AddActorAvatarBadge(in prof);

        string classLabel = GetClassAndElementLabel(prof.ClassId);
        string genderLabel = prof.Gender == (byte)CharacterGender.Female
            ? T("realm.gender.female", "Female")
            : T("realm.gender.male", "Male");

        if (selectedCmdId >= 0)
        {
            ref readonly var cmd = ref _world.Commanders.Store.Commanders[selectedCmdId];
            _selTitleLbl.Text = selCount == 1
                ? $"{CommanderStore.GetDisplayName(in cmd, selectedCmdId)}  •  Lv.{prof.Level}  •  {classLabel}"
                : $"{CommanderStore.GetShortName(in cmd, selectedCmdId)} +{selCount - 1}  •  Lv.{prof.Level}";
            _selSubLbl.Text = $"HP {hpSum:0}/{maxHpSum:0}  •  E {cmd.Energy:0}/100  •  {genderLabel}  •  ATK {prof.Attack} DEF {prof.Defense}";
        }
        else
        {
            string baseName = pDef?.Core.DisplayText ?? $"Unit #{primarySlot}";
            _selTitleLbl.Text = selCount == 1
                ? $"{baseName}  •  Lv.{prof.Level}  •  {classLabel}"
                : $"{baseName} (+{selCount - 1})  •  Lv.{prof.Level}";
            _selSubLbl.Text = $"HP {hpSum:0}/{maxHpSum:0}  •  {genderLabel}  •  ATK {prof.Attack} DEF {prof.Defense} MDEF {prof.MagicDefense}";
        }

        _selHpBar.Value = maxHpSum > 0.01f ? Math.Clamp(hpSum * 100.0 / maxHpSum, 0.0, 100.0) : 100.0;
        _manualLockBtn.Visible = Snapshot.SelectionManualLocked;
        UpdateActorGearLabel(in prof);
        UpdateActorLiveBarsAndCooldowns();

        RebuildTacticalCmdStrip(selectedCmdId, true);
        AddMountToggleButtonToCmdGrid(in prof);
        if (selectedCmdId < 0 && selCount == 1 &&
            ((prof.Flags & (byte)ActorProfileFlags.FromColonyCitizen) != 0 || ActorProgressionSystem.IsHumanoidSoldierDef(pDef)))
        {
            _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.unit.to_citizen", "To Village"), false, () => ReturnSelectedSoldierToCitizen(primarySlot), "wood"));
        }
    }

    private void BuildSelectedCitizenActorInspector(int citIdx)
    {
        if (_world == null || (uint)citIdx >= (uint)_world.Colony.VisualCitizenCount) return;
        ref readonly var u = ref _world.Colony.Citizens[citIdx];
        if (u.Alive == 0) return;

        NotifyNpcContextualSelection(2);

        ref readonly var prof = ref Snapshot.SelectedActorProfile;
        if (prof.Enabled != 0)
            AddActorAvatarBadge(in prof);

        string jobName = T($"job.{(int)u.JobId}", ColonySimulationSystem.GetJobDisplayName(u.JobId));
        string genderStr = u.Gender == CitizenGender.Male
            ? T("realm.gender.male", "Male")
            : T("realm.gender.female", "Female");
        string classLabel = GetClassAndElementLabel(prof.ClassId);

        _selTitleLbl.Text = $"Lv.{prof.Level} {classLabel}  •  {genderStr} ({u.AgeYears}y)  •  {jobName} Lv.{u.JobLevel}";
        _selSubLbl.Text = $"HP {u.Hp:0}/{u.MaxHp:0}  •  ATK {prof.Attack}  •  DEF {prof.Defense}  •  {u.State}";
        _selHpBar.Value = u.MaxHp > 0.01f ? Math.Clamp((u.Hp / u.MaxHp) * 100.0, 0.0, 100.0) : 100.0;
        _manualLockBtn.Visible = u.ManualLocked != 0;

        UpdateActorGearLabel(in prof);
        UpdateActorLiveBarsAndCooldowns();

        ClearCmdGrid();
        if (_cmdGridBox is GridContainer gc) gc.Columns = 6;

        for (int j = 1; j <= VisualCitizenSlot.CareerCount; j++)
        {
            var job = (CitizenJobKind)j;
            byte stars = u.GetPotentialAt(j - 1);
            bool active = u.JobId == job;
            string jLabel = T($"job.{j}", ColonySimulationSystem.GetJobDisplayName(job));
            Button jb = _theme.CreateButton($"{jLabel}\n{stars}★", active ? "primary" : "wood", 9, null, () =>
            {
                if (_world != null && _world.Colony.TryAssignCitizenJob(citIdx, job, lockManual: true))
                {
                    _lastStructHash = int.MinValue;
                    ShowToast($"{jLabel} ({stars}★)");
                }
                else ShowToast(T("sel.citizen.strike_err"));
            }, padX: 3);
            jb.CustomMinimumSize = new Vector2(44, 30);
            _cmdGridBox.AddChild(jb);
        }

        _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.cit.cmd_farm", "Farm"), u.State == CitizenState.FarmResource, () => SetSelectedCitizenOrder(citIdx, CitizenState.FarmResource, CitizenJobKind.FarmerGatherer)));
        _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.cit.cmd_build", "Build"), u.State == CitizenState.Work && u.JobId == CitizenJobKind.BuilderForester, () => SetSelectedCitizenOrder(citIdx, CitizenState.Work, CitizenJobKind.BuilderForester)));
        _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.cit.cmd_smith", "Smith"), u.State == CitizenState.Work && u.JobId == CitizenJobKind.BlacksmithCrafter, () => SetSelectedCitizenOrder(citIdx, CitizenState.Work, CitizenJobKind.BlacksmithCrafter)));
        _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.cit.cmd_heal", "Heal"), u.State == CitizenState.Work && u.JobId == CitizenJobKind.HealerMage, () => SetSelectedCitizenOrder(citIdx, CitizenState.Work, CitizenJobKind.HealerMage)));
        _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.cit.cmd_hunt", "Hunt/Fight"), u.State == CitizenState.AutoHuntMonster, () => SetSelectedCitizenOrder(citIdx, CitizenState.AutoHuntMonster, CitizenJobKind.MilitiaSoldier)));
        _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.cit.cmd_soldier", "To Soldier"), false, () => DeploySelectedCitizenAsSoldier(citIdx), "danger"));
        _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.cit.cmd_rest", "Rest Home"), u.State == CitizenState.Rest, () => IssueCitizenRestHome(citIdx)));
        _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.cit.cmd_stop", "Stop"), u.State == CitizenState.Idle && u.ManualLocked != 0, () => StopSelectedCitizenTask(citIdx)));
        _cmdGridBox.AddChild(MakeCitActionBtn(T("sel.cit.cmd_promote", "Promote Officer"), false, () => PromoteSelectedCitizenToOfficer(citIdx), "primary"));
        AddMountToggleButtonToCmdGrid(in prof);
    }

    private Button MakeCitActionBtn(string text, bool active, Action onClick, string? familyOverride = null)
    {
        Button b = _theme.CreateButton(text, familyOverride ?? (active ? "primary" : "wood"), 9, null, onClick, padX: 3);
        b.CustomMinimumSize = new Vector2(58, 28);
        return b;
    }

    private void AddActorAvatarBadge(in ActorProfileData prof)
    {
        var frame = new PanelContainer { CustomMinimumSize = new Vector2(56, 56) };
        frame.AddThemeStyleboxOverride("panel", (StyleBox?)_kpahInsetStyle ?? _theme.PanelTopBar(4, 4));
        frame.AddChild(new TextureRect
        {
            Texture = GetHeadAvatarTexture(prof.HeadId),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            CustomMinimumSize = new Vector2(46, 46)
        });
        _selPortraitsBox.AddChild(frame);
    }

    private void UpdateActorGearLabel(in ActorProfileData prof)
    {
        if (_selRpgGearLbl == null) return;
        if (prof.Enabled == 0) { _selRpgGearLbl.Visible = false; return; }

        _rpgTextSb.Clear();
        _rpgTextSb.Append(GetWeaponName(prof.ClassId, prof.WeaponStyleId)).Append(" +").Append(prof.EnhanceLevel);
        if (prof.SkinIndex >= 0) _rpgTextSb.Append(" • ").Append(GetSkinName(prof.SkinIndex));
        if (prof.MountIndex >= 0) _rpgTextSb.Append(" • ").Append(GetMountName(prof.MountKind, prof.MountIndex));
        if (prof.PetIndex >= 0) _rpgTextSb.Append(" • ").Append(GetPetName(prof.PetIndex));
        if (Snapshot.SelectedActorBuffCount > 0)
            _rpgTextSb.Append("  [").Append(FormatBuffSummary(Snapshot.SelectedActorBuffCount, Snapshot.SelectedActorBuffIds, Snapshot.SelectedActorBuffRemSec)).Append(']');
        _rpgTextSb.Append("  [SM:").Append(prof.Strength).Append(" TP:").Append(prof.Agility).Append(" TT:").Append(prof.Spirit).Append(" TL:").Append(prof.Health).Append(" MM:").Append(prof.Luck).Append(']');

        _selRpgGearLbl.Text = _rpgTextSb.ToString();
        _selRpgGearLbl.Visible = true;
    }

    private string FormatBuffSummary(int count, short[] ids, float[] remSec)
    {
        string result = "";
        int shown = Math.Min(count, 3);
        for (int i = 0; i < shown; i++)
        {
            BuffDefinition? bd = _realmCatalog != null && (uint)ids[i] < (uint)_realmCatalog.BuffsById.Length
                ? _realmCatalog.BuffsById[ids[i]]
                : null;
            string nm = bd?.Name ?? $"B{ids[i]}";
            if (i > 0) result += ", ";
            result += remSec[i] >= 900f ? nm : $"{nm} {remSec[i]:0}s";
        }
        return result;
    }
}
