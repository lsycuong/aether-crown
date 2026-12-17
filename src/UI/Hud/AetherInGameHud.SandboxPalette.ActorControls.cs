using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Combat;
using AetherCrown.Units;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private static readonly byte[] SbLevelPresets = { 1, 15, 30, 60, 100 };
    private static readonly int[] SbWeatherIds = { -1, 0, 1, 2, 3, 4, 5 };

    public Action<int>? SetWeatherOverrideCallback { get; set; }

    private int _sbClassIdx;
    private int _sbGenderMode; // 0=Random, 1=Male, 2=Female
    private int _sbLevelIdx = 2; // Lv 30 default
    private int _sbEnhanceLv = 9;
    private int _sbSkinListPos; // 0=None, >0 index into gender-filtered skins
    private int _sbMountSlotPos; // 0=None, then AllMounts, AllDragons, AllThanThus
    private int _sbPetIdx = -1; // -1=None, 0..41
    private int _sbMonsterIdx;
    private int _sbBossIdx;
    private int _sbWeatherPos; // 0=Auto (-1), 1..6 = 0..5
    private int _sbZoneIdx;

    private Button? _sbClassBtn, _sbGenderBtn, _sbLevelBtn, _sbEnhanceBtn;
    private Button? _sbSkinBtn, _sbMountBtn, _sbPetBtn, _sbBossToggleBtn;
    private Button? _sbMobBtn, _sbBossBtn, _sbWeatherBtn, _sbZoneBtn;

    private void BuildRealmSandboxControls(VBoxContainer vb)
    {
        var sep = _theme.CreateLabel(T("sb.realm_hdr", "--- REALM SANDBOX (1:1) ---"), 11, AetherTheme.TextCyan, bold: true);
        vb.AddChild(sep);

        Button AddCycleRowBtn(HBoxContainer row, string txt, Action onClick, string family = "wood")
        {
            Button b = _theme.CreateButton(txt, family, 9, null, onClick, padX: 4);
            b.CustomMinimumSize = new Vector2(0, 24);
            b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(b);
            return b;
        }

        var r1 = new HBoxContainer();
        r1.AddThemeConstantOverride("separation", 4);
        vb.AddChild(r1);
        _sbClassBtn = AddCycleRowBtn(r1, "", () => { _sbClassIdx = (_sbClassIdx + 1) % 5; RefreshRealmSandboxLabels(); });
        _sbGenderBtn = AddCycleRowBtn(r1, "", () => { _sbGenderMode = (_sbGenderMode + 1) % 3; _sbSkinListPos = 0; RefreshRealmSandboxLabels(); });
        _sbLevelBtn = AddCycleRowBtn(r1, "", () => { _sbLevelIdx = (_sbLevelIdx + 1) % SbLevelPresets.Length; RefreshRealmSandboxLabels(); });
        _sbEnhanceBtn = AddCycleRowBtn(r1, "", () => { _sbEnhanceLv = (_sbEnhanceLv + 3) % 16; if (_sbEnhanceLv == 0 && _sbEnhanceLv != 15) _sbEnhanceLv = 15; RefreshRealmSandboxLabels(); });

        var r2 = new HBoxContainer();
        r2.AddThemeConstantOverride("separation", 4);
        vb.AddChild(r2);
        _sbSkinBtn = AddCycleRowBtn(r2, "", () => { _sbSkinListPos++; RefreshRealmSandboxLabels(); });
        _sbMountBtn = AddCycleRowBtn(r2, "", () => { int total = 1 + GetTotalMountCatalogCount(); _sbMountSlotPos = (_sbMountSlotPos + 1) % total; RefreshRealmSandboxLabels(); });
        _sbPetBtn = AddCycleRowBtn(r2, "", () => { int maxPet = _realmCatalog?.AllPets.Length ?? 42; _sbPetIdx = _sbPetIdx >= maxPet - 1 ? -1 : _sbPetIdx + 1; RefreshRealmSandboxLabels(); });

        var r3 = new HBoxContainer();
        r3.AddThemeConstantOverride("separation", 4);
        vb.AddChild(r3);
        AddCycleRowBtn(r3, T("sb.spawn_actor", "Spawn Actor"), SpawnCustomRealmHeroUnit, "primary");
        AddCycleRowBtn(r3, T("sb.boost_10", "+10 Lv / Max Skill"), BoostSelectedActor10AndMaxSkills, "primary");
        _sbBossToggleBtn = AddCycleRowBtn(r3, "", ToggleOriginalBossStatsSandbox);

        var r4 = new HBoxContainer();
        r4.AddThemeConstantOverride("separation", 4);
        vb.AddChild(r4);
        _sbMobBtn = AddCycleRowBtn(r4, "", () => { int c = Math.Max(1, _realmCatalog?.AllMonsters.Length ?? 1); _sbMonsterIdx = (_sbMonsterIdx + 1) % c; RefreshRealmSandboxLabels(); });
        AddCycleRowBtn(r4, T("sb.spawn_mob", "+Mob"), () => SpawnSandboxWorldMonster(isBoss: false));
        _sbBossBtn = AddCycleRowBtn(r4, "", () => { int c = Math.Max(1, _realmCatalog?.BossMonsterIds.Length ?? 1); _sbBossIdx = (_sbBossIdx + 1) % c; RefreshRealmSandboxLabels(); });
        AddCycleRowBtn(r4, T("sb.spawn_boss", "+Boss"), () => SpawnSandboxWorldMonster(isBoss: true), "danger");

        var r5 = new HBoxContainer();
        r5.AddThemeConstantOverride("separation", 4);
        vb.AddChild(r5);
        _sbWeatherBtn = AddCycleRowBtn(r5, "", CycleSandboxWeather);
        _sbZoneBtn = AddCycleRowBtn(r5, "", () => { int c = Math.Max(1, _world?.CurrentMap?.WorldZones.Count ?? 1); _sbZoneIdx = (_sbZoneIdx + 1) % c; RefreshRealmSandboxLabels(); });
        AddCycleRowBtn(r5, T("sb.tp_zone", "TP Zone"), TeleportCameraToSelectedZone, "primary");

        RefreshRealmSandboxLabels();
    }

    private void RefreshRealmSandboxLabels()
    {
        if (_sbClassBtn == null) return;
        _sbClassBtn.Text = GetClassAndElementLabel((byte)_sbClassIdx).Split('(')[0].Trim();
        _sbGenderBtn!.Text = _sbGenderMode switch
        {
            1 => T("realm.gender.male", "Nam"),
            2 => T("realm.gender.female", "Nữ"),
            _ => T("sb.gender_rand", "Ngẫu nhiên")
        };
        _sbLevelBtn!.Text = $"Lv.{SbLevelPresets[_sbLevelIdx]}";
        _sbEnhanceBtn!.Text = $"VK+{_sbEnhanceLv}";

        short resolvedSkin = ResolveFilteredSkinIndex(out string skinName);
        _ = resolvedSkin;
        _sbSkinBtn!.Text = skinName;
        _sbMountBtn!.Text = ResolveSelectedMountLabel();
        _sbPetBtn!.Text = _sbPetIdx >= 0 && _realmCatalog != null && (uint)_sbPetIdx < (uint)_realmCatalog.AllPets.Length
            ? _realmCatalog.AllPets[_sbPetIdx].Name
            : T("sb.no_pet", "No Pet");

        bool origBoss = _world?.WorldEcology.UseOriginalBossStats ?? false;
        _sbBossToggleBtn!.Text = origBoss ? T("sb.boss_orig", "Boss: Orig") : T("sb.boss_bal", "Boss: RTS");

        if (_realmCatalog != null && _realmCatalog.AllMonsters.Length > 0)
        {
            MonsterTemplate mob = _realmCatalog.AllMonsters[_sbMonsterIdx % _realmCatalog.AllMonsters.Length];
            _sbMobBtn!.Text = $"M:{mob.Name}";
        }
        else _sbMobBtn!.Text = "M:--";

        if (_realmCatalog != null && _realmCatalog.BossMonsterIds.Length > 0)
        {
            int bId = _realmCatalog.BossMonsterIds[_sbBossIdx % _realmCatalog.BossMonsterIds.Length];
            string bn = _realmCatalog.GetMonster(bId)?.Name ?? $"Boss#{bId}";
            _sbBossBtn!.Text = $"B:{bn}";
        }
        else _sbBossBtn!.Text = "B:--";

        int wid = SbWeatherIds[_sbWeatherPos % SbWeatherIds.Length];
        _sbWeatherBtn!.Text = wid < 0 ? T("menu.weather.auto", "Auto") : T($"menu.weather.{wid}", $"W:{wid}");

        if (_world?.CurrentMap?.WorldZones.Count > 0)
        {
            WorldZoneMetadata z = _world.CurrentMap.WorldZones[_sbZoneIdx % _world.CurrentMap.WorldZones.Count];
            _sbZoneBtn!.Text = z.Name;
        }
        else _sbZoneBtn!.Text = T("sb.no_zone", "Zone");
    }

    private short ResolveFilteredSkinIndex(out string displayName)
    {
        if (_realmCatalog == null || _realmCatalog.AllSkins.Length == 0 || _sbSkinListPos <= 0)
        {
            displayName = T("sb.no_skin", "No Coat");
            return -1;
        }

        CharacterGender want = _sbGenderMode switch
        {
            2 => CharacterGender.Female,
            1 => CharacterGender.Male,
            _ => CharacterGender.Unisex
        };

        SkinDef[] all = _realmCatalog.AllSkins;
        int matchCount = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (want == CharacterGender.Unisex || all[i].GenderKind == CharacterGender.Unisex || all[i].GenderKind == want)
                matchCount++;
        }
        if (matchCount == 0)
        {
            displayName = T("sb.no_skin", "No Coat");
            return -1;
        }

        int pick = (_sbSkinListPos - 1) % (matchCount + 1);
        if (pick == matchCount)
        {
            _sbSkinListPos = 0;
            displayName = T("sb.no_skin", "No Coat");
            return -1;
        }

        int cur = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (want != CharacterGender.Unisex && all[i].GenderKind != CharacterGender.Unisex && all[i].GenderKind != want)
                continue;
            if (cur == pick)
            {
                displayName = all[i].Name;
                return (short)i;
            }
            cur++;
        }

        displayName = T("sb.no_skin", "No Coat");
        return -1;
    }

    private int GetTotalMountCatalogCount()
    {
        if (_realmCatalog == null) return 0;
        return _realmCatalog.AllMounts.Length + _realmCatalog.AllDragons.Length + _realmCatalog.AllThanThus.Length;
    }

    private string ResolveSelectedMountLabel()
    {
        if (_realmCatalog == null || _sbMountSlotPos <= 0)
            return T("sb.no_mount", "On Foot");
        int idx = _sbMountSlotPos - 1;
        if (idx < _realmCatalog.AllMounts.Length)
            return _realmCatalog.AllMounts[idx].Name;
        idx -= _realmCatalog.AllMounts.Length;
        if (idx < _realmCatalog.AllDragons.Length)
            return _realmCatalog.AllDragons[idx].Name;
        idx -= _realmCatalog.AllDragons.Length;
        if (idx < _realmCatalog.AllThanThus.Length)
            return _realmCatalog.AllThanThus[idx].Name;
        return T("sb.no_mount", "On Foot");
    }

    private void ResolveSelectedMount(out byte kind, out sbyte index)
    {
        kind = 0;
        index = -1;
        if (_realmCatalog == null || _sbMountSlotPos <= 0) return;
        int idx = _sbMountSlotPos - 1;
        if (idx < _realmCatalog.AllMounts.Length)
        {
            kind = (byte)MountCategory.NormalMount;
            index = (sbyte)idx;
            return;
        }
        idx -= _realmCatalog.AllMounts.Length;
        if (idx < _realmCatalog.AllDragons.Length)
        {
            kind = (byte)MountCategory.Dragon;
            index = (sbyte)idx;
            return;
        }
        idx -= _realmCatalog.AllDragons.Length;
        if (idx < _realmCatalog.AllThanThus.Length)
        {
            kind = (byte)MountCategory.ThanThu;
            index = (sbyte)idx;
        }
    }

    private void SpawnCustomRealmHeroUnit()
    {
        if (_world == null || _registry == null || _camera == null) return;
        RwUnitDef? baseDef = _registry.GetUnit("hum_knight") ?? _registry.GetUnit("t1_spear");
        if (baseDef == null) return;

        UnitHandle h = _world.SpawnUnitByDef(baseDef, _camera.Position.X, _camera.Position.Y, _sandboxSpawnTeam, builtInstant: true);
        if (!h.IsValid) return;

        int s = h.Index;
        ref ActorProfileData prof = ref _world.Actors.UnitProfiles[s];
        CharacterGender gender = _sbGenderMode switch
        {
            1 => CharacterGender.Male,
            2 => CharacterGender.Female,
            _ => GenderGearResolver.RollDeterministicGender(_world.MatchSeed, _world.TickNumber, s)
        };

        GenderGearResolver.ApplyClassDefaults(_realmCatalog, ref prof, (ClassId)_sbClassIdx, gender);
        prof.Level = SbLevelPresets[_sbLevelIdx];
        prof.EnhanceLevel = (byte)_sbEnhanceLv;
        prof.WeaponColorIdx = GenderGearResolver.ResolveWeaponColorIndex(_realmCatalog, prof.ClassId, prof.WeaponStyleId, prof.EnhanceLevel);

        short skin = ResolveFilteredSkinIndex(out _);
        if (skin >= 0) GenderGearResolver.TrySetSkin(_realmCatalog, ref prof, skin);

        ResolveSelectedMount(out byte mKind, out sbyte mIdx);
        prof.MountKind = mKind;
        prof.MountIndex = mIdx;
        prof.PetIndex = (sbyte)_sbPetIdx;
        prof.SetManualGearLock(true);

        ActorProgressionSystem.SyncAttributesToCurrentLevel(ref prof);
        ActorProgressionSystem.AutoAllocateSkills(_realmCatalog, ref prof, s * 13);
        ActorProgressionSystem.RecomputeStats(ref prof, out int maxHp);
        _world.Store.MaxHp[s] = MathF.Max(_world.Store.MaxHp[s], maxHp);
        _world.Store.Hp[s] = _world.Store.MaxHp[s];
        _world.Store.MaxSpeed[s] = MathF.Max(_world.Store.MaxSpeed[s], ActorProgressionSystem.ComputeMountMoveSpeed(_realmCatalog, in prof));

        _lastStructHash = int.MinValue;
        ShowToast(Tf("sb.toast.spawned_actor", "Spawned Lv.{0} {1}", prof.Level, GetClassAndElementLabel(prof.ClassId)));
    }

    private void BoostSelectedActor10AndMaxSkills()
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

        byte prevLv = p.Level;
        p.Level = (byte)Math.Min(ActorProfileData.MaxLevel, p.Level + 10);
        int gained = Math.Max(0, p.Level - prevLv);
        p.Exp = 0;
        p.ExpToNext = ActorProgressionSystem.ComputeExpToNext(p.Level);
        for (int sk = 0; sk < ActorProfileData.MaxClassSkillSlots; sk++)
            p.SetSkillLevel(sk, ActorProfileData.MaxSkillLevel);
        if (p.ClanSkillId == ActorProfileData.NoClanSkill)
            p.ClanSkillId = 0;
        p.ClanSkillLv = ActorProfileData.MaxSkillLevel;
        p.UnspentSkillPts = 0;
        p.EnhanceLevel = (byte)Math.Min(15, p.EnhanceLevel + 3);
        p.WeaponColorIdx = GenderGearResolver.ResolveWeaponColorIndex(_realmCatalog, p.ClassId, p.WeaponStyleId, p.EnhanceLevel);
        p.SetManualGearLock(true);
        if (p.Strength == 0 && p.Health == 0)
            ActorProgressionSystem.SyncAttributesToCurrentLevel(ref p);
        else
            ActorProgressionSystem.AdvanceAttributesForLevelGain(ref p, gained);
        ActorProgressionSystem.RecomputeStats(ref p, out int newMaxHp);
        p.CurrentMp = p.MaxMp;

        if (ActorBuffCooldownStore.IsCitizenActor(actorIdx))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIdx);
            ref var cit = ref _world.Colony.Citizens[cIdx];
            cit.MaxHp = MathF.Max(cit.MaxHp, ActorProgressionSystem.ComputeCitizenTargetMaxHp(in cit, newMaxHp));
            cit.Hp = cit.MaxHp;
        }
        else
        {
            _world.Store.MaxHp[actorIdx] = MathF.Max(_world.Store.MaxHp[actorIdx], newMaxHp);
            _world.Store.Hp[actorIdx] = _world.Store.MaxHp[actorIdx];
        }
        _lastStructHash = int.MinValue;
        ShowToast(Tf("sb.toast.boosted", "Boosted to Lv.{0} + Max Skills!", p.Level));
    }

    private void ToggleOriginalBossStatsSandbox()
    {
        if (_world == null) return;
        _world.WorldEcology.UseOriginalBossStats = !_world.WorldEcology.UseOriginalBossStats;
        RefreshRealmSandboxLabels();
        ShowToast(_world.WorldEcology.UseOriginalBossStats
            ? T("sb.toast.boss_orig_on", "UseOriginalBossStats: ON (Raw HP/ATK)")
            : T("sb.toast.boss_orig_off", "UseOriginalBossStats: OFF (RTS Balanced)"));
    }

    private void SpawnSandboxWorldMonster(bool isBoss)
    {
        if (_world == null || _realmCatalog == null || _camera == null) return;
        MonsterTemplate? tpl = isBoss && _realmCatalog.BossMonsterIds.Length > 0
            ? _realmCatalog.GetMonster(_realmCatalog.BossMonsterIds[_sbBossIdx % _realmCatalog.BossMonsterIds.Length])
            : (_realmCatalog.AllMonsters.Length > 0 ? _realmCatalog.AllMonsters[_sbMonsterIdx % _realmCatalog.AllMonsters.Length] : null);
        if (tpl == null) return;

        float sx = _camera.Position.X + (isBoss ? 84f : 48f);
        float sy = _camera.Position.Y + 24f;
        int slot = _world.WorldEcology.Monsters.Spawn(
            tpl, sx, sy, zoneId: 0, ringTier: (byte)(isBoss ? 3 : 1),
            useOriginalBossStats: _world.WorldEcology.UseOriginalBossStats);
        if (slot >= 0)
        {
            Snapshot.SelectedMonsterSlot = slot;
            _lastStructHash = int.MinValue;
            ShowToast(Tf("sb.toast.spawn_mob", "Spawned {0} (Lv.{1})", tpl.Name, tpl.Level));
        }
    }

    private void CycleSandboxWeather()
    {
        _sbWeatherPos = (_sbWeatherPos + 1) % SbWeatherIds.Length;
        int wid = SbWeatherIds[_sbWeatherPos];
        SetWeatherOverrideCallback?.Invoke(wid);
        RefreshRealmSandboxLabels();
    }

    private void TeleportCameraToSelectedZone()
    {
        if (_world?.CurrentMap == null || _world.CurrentMap.WorldZones.Count == 0) return;
        WorldZoneMetadata z = _world.CurrentMap.WorldZones[_sbZoneIdx % _world.CurrentMap.WorldZones.Count];
        int tx = Math.Clamp(z.CenterTileX, 2, _world.CurrentMap.Width - 3);
        int ty = Math.Clamp(z.CenterTileY, 2, _world.CurrentMap.Height - 3);
        if (PathingWorld.TryFindNearestPassableTile(_world.Pathing.GetLayer(MovementType.Land), tx, ty, 16, out int px, out int py))
        {
            tx = px;
            ty = py;
        }
        float wx = (tx + 0.5f) * _world.CurrentMap.TileWidth;
        float wy = (ty + 0.5f) * _world.CurrentMap.TileHeight;
        _camera?.FocusWorldPoint(new Vector2(wx, wy), zoom: MathF.Max(1.0f, _camera.Zoom.X));
        ShowToast(Tf("sb.toast.tp_zone", "Teleported to {0}", z.Name));
    }
}
