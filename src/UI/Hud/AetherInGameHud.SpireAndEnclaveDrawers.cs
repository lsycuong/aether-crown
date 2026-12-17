using System;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Empire;

namespace AetherCrown.UI;

public sealed partial class AetherInGameHud
{
    private short _enclaveSelectedSid = -1;
    private string _lastSummonSummary = "No recent summoning recorded.";

    private int ResolveTeamSettlement()
    {
        if (_world == null) return -1;
        var ss = _world.Colony.Settlements;
        if (_enclaveSelectedSid >= 0 && _enclaveSelectedSid < ss.SettlementCount &&
            ss.Active[_enclaveSelectedSid] && ss.OwnerTeam[_enclaveSelectedSid] == _playerTeamId)
            return _enclaveSelectedSid;
        _enclaveSelectedSid = (short)FindNextTeamSettlementId(ss, _playerTeamId, -1);
        return _enclaveSelectedSid;
    }

    private void BuildLiveAstralSpireContent(int sub)
    {
        if (_world == null) return;
        EmpireProgressionSystem emp = _world.Empire;
        var banner = (SummonBannerKind)Math.Clamp(sub, 0, 2);
        ref var bn = ref emp.Banners[_playerTeamId * EmpireProgressionSystem.MaxBanners + (int)banner];
        ref readonly var fs = ref emp.ForgeStates[_playerTeamId];
        ref readonly var loot = ref _world.Ecology.TeamLoot[_playerTeamId];

        var topRow = AddSectionRow(_drawerStubBody);
        topRow.AddChild(_theme.CreateLabel(
            $"Astral Summoning | Glory: {loot.GloryTokens} | Cores: {loot.CrystalCores} | Crests: {fs.AetherCrests} | Blueprints: {Snapshot.BlueprintCount}/10",
            11, AetherTheme.TextGold, bold: true));

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);

        int hardCap = banner == SummonBannerKind.HallOfCrowns ? EmpireProgressionSystem.Banner1HardPity
            : (banner == SummonBannerKind.ArcaneReliquary ? EmpireProgressionSystem.Banner2HardPity : EmpireProgressionSystem.Banner3HardPity);
        int midCap = banner == SummonBannerKind.HallOfCrowns ? EmpireProgressionSystem.Banner1MidPity
            : (banner == SummonBannerKind.ArcaneReliquary ? EmpireProgressionSystem.Banner2MidPity : 0);

        var pityBox = AddSectionCard(list);
        string title = banner switch
        {
            SummonBannerKind.HallOfCrowns => "BANNER I: HALL OF CROWNS (16 Heroes · 100% Earned via Glory Tokens)",
            SummonBannerKind.ArcaneReliquary => "BANNER II: ARCANE RELIQUARY (No-Dupe Blueprints & Relics · Relic Cores)",
            _ => "BANNER III: GUILD DISPATCH (Mercenaries, Eggs & Gear · Weekly Crowns Cap)"
        };
        pityBox.AddChild(_theme.CreateLabel(title, 12, AetherTheme.TextCyan, bold: true));
        string pityLine = banner == SummonBannerKind.GuildDispatch
            ? $"Weekly Cap: {bn.WeeklyPullsUsed}/{EmpireProgressionSystem.Banner3WeeklyCap} | Epic Pity: {bn.HighPityCounter}/{hardCap} | Cost: 500 / 4,500 Crowns"
            : $"Mythic Pity: {bn.HighPityCounter}/{hardCap} | Mid Pity: {bn.MidPityCounter}/{midCap} | Guaranteed Wishlist: {(bn.GuaranteedWishlist != 0 ? "YES (100%)" : "50/50 -> 100%")}";
        var pityLbl = _theme.CreateLabel(pityLine, 11, AetherTheme.TextPrimary);
        pityLbl.TooltipText = T("tooltip.pity");
        pityBox.AddChild(pityLbl);

        if (banner == SummonBannerKind.HallOfCrowns)
        {
            var wlRow = AddSectionRow(list);
            int curWl = Math.Clamp((int)bn.WishlistTargetId, 0, EmpireCatalogs.MaxHeroPool - 1);
            wlRow.AddChild(_theme.CreateLabel(Tf("spire.wishlist", "Wishlist Hero: {0}", EmpireCatalogs.HeroRosterNames[curWl]), 11, AetherTheme.TextGold));
            Button nextWl = _theme.CreateButton(T("spire.cycle_wl"), "wood", 10, null, () =>
            {
                ref var bRef = ref _world.Empire.Banners[_playerTeamId * EmpireProgressionSystem.MaxBanners];
                bRef.WishlistTargetId = (ushort)((bRef.WishlistTargetId + 1) % EmpireCatalogs.MaxHeroPool);
                RefreshDrawerContents();
            });
            nextWl.CustomMinimumSize = new Vector2(116, 24);
            wlRow.AddChild(nextWl);
        }

        var pullRow = AddSectionRow(list);
        Button pull1 = _theme.CreateButton(T("spire.summon_1"), "wood", 11, null, () => ExecuteUiSummon(banner, 1));
        Button pull10 = _theme.CreateButton(T("spire.summon_10"), "primary", 11, null, () => ExecuteUiSummon(banner, 10));
        Button skipBtn = _theme.CreateButton(T("spire.fast_reveal"), "wood", 11, null, () => ShowToast(T("spire.fast_reveal")));
        pull1.CustomMinimumSize = new Vector2(115, 30);
        pull10.CustomMinimumSize = new Vector2(125, 30);
        skipBtn.CustomMinimumSize = new Vector2(145, 30);
        pullRow.AddChild(pull1);
        pullRow.AddChild(pull10);
        pullRow.AddChild(skipBtn);

        list.AddChild(_theme.CreateLabel($"Latest Result: {_lastSummonSummary}", 11, AetherTheme.TextGold));

        var rosterCard = AddSectionCard(list);
        rosterCard.AddChild(_theme.CreateLabel("HERO ROSTER & IMMORTAL CREST PROMOTION (0 -> 5★):", 11, AetherTheme.TextCyan, bold: true));
        for (int h = 0; h < 6; h++)
        {
            int heroIdx = h;
            byte stars = emp.HeroStars[_playerTeamId * EmpireCatalogs.MaxHeroPool + h];
            var hRow = AddSectionRow(list);
            hRow.AddChild(_theme.CreateLabel($"{EmpireCatalogs.HeroRosterNames[h]} — {stars}★", 11, stars >= 5 ? AetherTheme.TextGold : AetherTheme.TextPrimary));
            if (stars < 5)
            {
                bool mythic = h < 3;
                Button exBtn = _theme.CreateButton($"+1★ ({(mythic ? 60 : 20)} Crests)", "wood", 10, null, () =>
                {
                    ShowToast(_world.Empire.TryExchangeCrestsForStar(_playerTeamId, (ushort)heroIdx, mythic)
                        ? $"{EmpireCatalogs.HeroRosterNames[heroIdx]} ascended +1★!"
                        : "Need more Aether Crests");
                    RefreshDrawerContents();
                });
                exBtn.CustomMinimumSize = new Vector2(128, 22);
                hRow.AddChild(exBtn);
            }
        }

        short cmdId = ResolveTeamCommander(_world.Commanders.Store);
        if (cmdId >= 0)
        {
            ref readonly var cmd = ref _world.Commanders.Store.Commanders[cmdId];
            var dynRow = AddSectionRow(list);
            dynRow.AddChild(_theme.CreateLabel(
                $"DYNASTY SUCCESSION: {cmd.Archetype} Gen-{Math.Max(1, (int)cmd.GenerationNumber)} (Age {Math.Max(22, (int)cmd.AgeYears)}, Elders {cmd.ElderCounselorCount}) -> 100% Stars & 6 Gear preserved",
                11, AetherTheme.TextPrimary));
            Button dynBtn = _theme.CreateButton("Ascend Heir + Seal", "primary", 10, null, () =>
            {
                if (_world.Empire.TryExecuteDynastySuccession(_world, _playerTeamId, cmdId))
                    ShowToast("Dynasty Heir crowned — 100% Gear & Heirloom Seal preserved!");
                RefreshDrawerContents();
            });
            dynBtn.CustomMinimumSize = new Vector2(138, 26);
            dynRow.AddChild(dynBtn);
        }
    }

    private void ExecuteUiSummon(SummonBannerKind banner, int count)
    {
        if (_world == null) return;
        if (_world.Empire.TryPullBanner(_world, _playerTeamId, banner, count))
        {
            ref readonly var bn = ref _world.Empire.Banners[_playerTeamId * EmpireProgressionSystem.MaxBanners + (int)banner];
            string rewardName = banner == SummonBannerKind.HallOfCrowns
                ? EmpireCatalogs.HeroRosterNames[Math.Clamp((int)bn.LastPullCatalogId, 0, EmpireCatalogs.MaxHeroPool - 1)]
                : (bn.LastPullCatalogId >= 1000
                    ? $"Blueprint #{bn.LastPullCatalogId - 999}"
                    : EmpireCatalogs.GetItemSpec(bn.LastPullCatalogId).Name);
            string newTag = bn.LastPullWasNew != 0 ? " [NEW!]" : "";
            _lastSummonSummary = $"{count}x -> {rewardName} ({(ItemRarity)bn.LastPullRarity}){newTag}";
            ShowToast($"Astral Summoning {count}x: {rewardName}{newTag}");
        }
        else
        {
            ShowToast(banner == SummonBannerKind.GuildDispatch
                ? "Need Crowns or Weekly Cap (15) reached"
                : "Need Glory Tokens / Relic Cores");
        }
        RefreshDrawerContents();
    }

    private void BuildLiveEnclavesAndEdictsContent()
    {
        if (_world == null) return;
        EmpireProgressionSystem emp = _world.Empire;
        var ss = _world.Colony.Settlements;
        int sid = ResolveTeamSettlement();
        ref readonly var mr = ref emp.Multiracial[_playerTeamId];
        byte auxCap = (byte)emp.ComputeMaxAuxSupplyCap(_world, _playerTeamId);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);

        var lawCard = AddSectionCard(list);
        lawCard.AddChild(_theme.CreateLabel(
            $"MULTIRACIAL LAWS & AUXILIARY SUPPLY: {mr.ActiveAuxSupply} / {auxCap} (Hard Cap 20% Supply) | Law={mr.ImperialLaw} | Doctrine={mr.ActiveHybridDoctrine}",
            11, AetherTheme.TextGold, bold: true));

        var lawRow = new HBoxContainer();
        lawRow.AddThemeConstantOverride("separation", 6);
        foreach (ImperialRaceLaw law in new[] { ImperialRaceLaw.AutonomyLaw19, ImperialRaceLaw.IntegrationLaw18, ImperialRaceLaw.AssimilationLaw20 })
        {
            bool cur = mr.ImperialLaw == law;
            Button lBtn = _theme.CreateButton(law.ToString(), cur ? "primary" : "wood", 10, null, () =>
            {
                _world.Empire.SetImperialRaceLaw(_playerTeamId, law);
                ShowToast($"Imperial Race Law -> {law}");
                RefreshDrawerContents();
            });
            lBtn.CustomMinimumSize = new Vector2(138, 26);
            lawRow.AddChild(lBtn);
        }
        lawCard.AddChild(lawRow);

        var docRow = new HBoxContainer();
        docRow.AddThemeConstantOverride("separation", 6);
        for (int d = 1; d <= 4; d++)
        {
            var docId = (HybridDoctrineId)d;
            bool cur = mr.ActiveHybridDoctrine == docId;
            Button dBtn = _theme.CreateButton($"DOC_0{d}: {docId}", cur ? "primary" : "wood", 10, null, () =>
            {
                ShowToast(_world.Empire.TrySetHybridDoctrine(_world, _playerTeamId, docId)
                    ? $"Activated {docId}!"
                    : "Need Enclaves & Harmony thresholds (or wait CD)");
                RefreshDrawerContents();
            });
            dBtn.CustomMinimumSize = new Vector2(132, 24);
            docRow.AddChild(dBtn);
        }
        lawCard.AddChild(docRow);

        if (sid < 0)
        {
            list.AddChild(_theme.CreateLabel("No active settlement to inspect demographics.", 11, AetherTheme.TextDanger));
            return;
        }

        ref readonly var coh = ref ss.Cohorts[sid];
        var sHdr = AddSectionRow(list);
        sHdr.AddChild(_theme.CreateLabel($"Settlement #{sid + 1} | EcoHeat={coh.EcoHeat}/100 | CosmoRelics={System.Numerics.BitOperations.PopCount(mr.CosmoRelicMask)}/6", 11, AetherTheme.TextCyan, bold: true));
        Button nextS = _theme.CreateButton("Next Town", "wood", 10, null, () =>
        {
            _enclaveSelectedSid = (short)FindNextTeamSettlementId(ss, _playerTeamId, (short)sid);
            RefreshDrawerContents();
        });
        Button festBtn = _theme.CreateButton("Grand Unity Festival (2x Faith + Relic)", "primary", 10, null, () =>
        {
            if (_world.Empire.TryHoldGrandUnityFestival(_world, sid, out ushort relicId))
                ShowToast(relicId > 0 ? $"Unity Festival! Forged Relic #{relicId} + 2x Faith!" : "Grand Unity Festival! +2x Faith & +12 Harmony!");
            else
                ShowToast("Need Crowns/Rations or wait Festival CD");
            RefreshDrawerContents();
        });
        nextS.CustomMinimumSize = new Vector2(88, 24);
        festBtn.CustomMinimumSize = new Vector2(238, 24);
        sHdr.AddChild(nextS);
        sHdr.AddChild(festBtn);

        string[] raceNames = { "Human", "Sylvan Elf", "Iron Dwarf", "Orc" };
        for (int r = 0; r < 4; r++)
        {
            int raceId = r;
            ref readonly var eSpec = ref EmpireCatalogs.GetEnclaveSpec(r);
            string enclaveName = eSpec.Name;
            string auxUnitA = eSpec.AuxUnitA;
            string auxUnitB = eSpec.AuxUnitB;
            ushort rPop = coh.GetRacePop(r);
            byte harm = coh.GetRaceHarmony(r);
            bool built = (mr.UnlockedEnclaveMask & (1 << r)) != 0;
            var row = AddSectionRow(list);
            row.AddChild(_theme.CreateLabel($"{raceNames[r]} | Pop {rPop} | Harmony {harm}/100 | Enclave={(built ? "BUILT" : "Locked")}", 11, built ? AetherTheme.TextGold : AetherTheme.TextPrimary));

            Button encBtn = _theme.CreateButton(built ? "Enclave OK" : $"Build {raceNames[r]}", built ? "wood" : "primary", 9, null, () =>
            {
                if (_world.Empire.TryBuildEnclave(_world, sid, raceId)) ShowToast($"Built {enclaveName}!");
                else ShowToast("Need Alloy/Crowns or already built");
                RefreshDrawerContents();
            });
            encBtn.CustomMinimumSize = new Vector2(92, 24);
            row.AddChild(encBtn);

            Button auxA = _theme.CreateButton($"+{auxUnitA}", "wood", 9, null, () =>
            {
                var h = _world.Empire.TryRecruitAuxiliaryUnit(_world, sid, raceId, 0);
                ShowToast(h.IsValid ? $"Recruited {auxUnitA}!" : "Need Enclave, Era II+ & <=20% Aux Cap");
                RefreshDrawerContents();
            });
            Button auxB = _theme.CreateButton($"+{auxUnitB}", "wood", 9, null, () =>
            {
                var h = _world.Empire.TryRecruitAuxiliaryUnit(_world, sid, raceId, 1);
                ShowToast(h.IsValid ? $"Recruited {auxUnitB}!" : "Need Enclave, Era II+ & <=20% Aux Cap");
                RefreshDrawerContents();
            });
            auxA.CustomMinimumSize = new Vector2(98, 24);
            auxB.CustomMinimumSize = new Vector2(98, 24);
            row.AddChild(auxA);
            row.AddChild(auxB);
        }
    }
}
