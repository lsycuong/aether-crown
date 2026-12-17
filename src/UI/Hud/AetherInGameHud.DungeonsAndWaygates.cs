using System;
using Godot;
using AetherCrown.IO;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Dungeons;
using AetherCrown.SimCore.Exploration;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private PanelContainer _dungeonHudPanel = null!;
    private Label _dungeonHudTitleLbl = null!;
    private Label _dungeonHudStatusLbl = null!;
    private Button _dungeonExtractBtn = null!;
    private Button _dungeonDelveBtn = null!;
    private Button _dungeonPinBtn = null!;
    private Button _dungeonAbortBtn = null!;

    private Texture2D? _codexJournal9sTex;
    private Texture2D? _waygateLens9sTex;
    private Texture2D? _codexIconsTex;
    private int _lastDungeonHudKey = -1;

    private void LoadSession12UiTextures(RwAssetVfs vfs)
    {
        _codexJournal9sTex = LoadUiTex(vfs, "assets/ui/aether_crown/ui_codex_journal_9s.png");
        _waygateLens9sTex = LoadUiTex(vfs, "assets/ui/aether_crown/ui_waygate_lens_9s.png");
        _codexIconsTex = LoadUiTex(vfs, "assets/ui/aether_crown/codex_icons_atlas.png");
    }

    private static Texture2D? LoadUiTex(RwAssetVfs vfs, string path)
    {
        if (!vfs.Exists(path)) return null;
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(vfs.ReadAllBytes(path)) != Error.Ok) return null;
        if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);
        return ImageTexture.CreateFromImage(img);
    }

    private void BuildDungeonHudStrip()
    {
        _dungeonHudPanel = new PanelContainer
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        if (_waygateLens9sTex != null)
        {
            var sb = new StyleBoxTexture
            {
                Texture = _waygateLens9sTex,
                TextureMarginLeft = 12,
                TextureMarginRight = 12,
                TextureMarginTop = 12,
                TextureMarginBottom = 12,
                ContentMarginLeft = 12,
                ContentMarginRight = 12,
                ContentMarginTop = 8,
                ContentMarginBottom = 8
            };
            _dungeonHudPanel.AddThemeStyleboxOverride("panel", sb);
        }
        else
        {
            _dungeonHudPanel.AddThemeStyleboxOverride("panel", _theme.PanelWoodStone(12, 8, 0.95f));
        }
        _dungeonHudPanel.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        _dungeonHudPanel.AnchorLeft = 0.16f;
        _dungeonHudPanel.AnchorRight = 0.66f;
        _dungeonHudPanel.OffsetTop = 104f;
        _dungeonHudPanel.OffsetBottom = 172f;
        AddChild(_dungeonHudPanel);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        _dungeonHudPanel.AddChild(row);

        var txtCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(txtCol);

        _dungeonHudTitleLbl = _theme.CreateLabel("VAULT EXPEDITION", 13, AetherTheme.TextGold, bold: true);
        txtCol.AddChild(_dungeonHudTitleLbl);
        _dungeonHudStatusLbl = _theme.CreateLabel("", 11, AetherTheme.TextCyan);
        txtCol.AddChild(_dungeonHudStatusLbl);

        _dungeonPinBtn = _theme.CreateButton("Pin Best Loot", "wood", 11, null, () =>
        {
            if (_world == null) return;
            int slot = _world.Dungeons.FindActiveArenaForTeam(_playerTeamId);
            if (slot >= 0 && _world.Dungeons.Arenas[slot].LootCount > 0)
            {
                byte bestIdx = (byte)(_world.Dungeons.Arenas[slot].LootCount - 1);
                _world.Dungeons.TryPinEmergencyItem(slot, bestIdx);
                ShowToast("Pinned valuable loot to Emergency Pouch!");
            }
        });
        _dungeonPinBtn.CustomMinimumSize = new Vector2(104, 52);
        row.AddChild(_dungeonPinBtn);

        _dungeonExtractBtn = _theme.CreateButton("EXTRACT (3s)", "primary", 11, null, () =>
        {
            if (_world == null) return;
            int slot = _world.Dungeons.FindActiveArenaForTeam(_playerTeamId);
            if (slot >= 0 && _world.Dungeons.BeginRecallExtract(_world, slot))
                ShowToast("Recall Circle channeling (3.0s) — 350 Aegis shield!");
        });
        _dungeonExtractBtn.CustomMinimumSize = new Vector2(116, 52);
        row.AddChild(_dungeonExtractBtn);

        _dungeonDelveBtn = _theme.CreateButton("DELVE DEEPER", "wood", 11, null, () =>
        {
            if (_world == null) return;
            int slot = _world.Dungeons.FindActiveArenaForTeam(_playerTeamId);
            if (slot >= 0 && _world.Dungeons.TryDelveDeeper(_world, slot))
                ShowToast($"Descended to Floor {_world.Dungeons.Arenas[slot].CurrentFloor}!");
        });
        _dungeonDelveBtn.CustomMinimumSize = new Vector2(116, 52);
        row.AddChild(_dungeonDelveBtn);

        _dungeonAbortBtn = _theme.CreateButton("Abort (5s)", "wood", 11, null, () =>
        {
            if (_world == null) return;
            int slot = _world.Dungeons.FindActiveArenaForTeam(_playerTeamId);
            if (slot >= 0 && _world.Dungeons.BeginCoopAbort(_world, slot))
                ShowToast("Emergency Abort channeling (5.0s)...");
        });
        _dungeonAbortBtn.CustomMinimumSize = new Vector2(96, 52);
        row.AddChild(_dungeonAbortBtn);
    }

    private void RefreshDungeonHudStrip()
    {
        if (_dungeonHudPanel == null || _world == null) return;
        int slot = _world.Dungeons.FindActiveArenaForTeam(_playerTeamId);
        if (slot < 0)
        {
            _dungeonHudPanel.Visible = false;
            _lastDungeonHudKey = -1;
            return;
        }

        _dungeonHudPanel.Visible = true;
        ref readonly var ar = ref _world.Dungeons.Arenas[slot];
        int alertLvl = DungeonCatalogs.GetAlertLevel(ar.AlertScore);
        int key = (ar.CurrentFloor << 16) | (alertLvl << 12) | (ar.BossCleared << 8) | (ar.LootCount << 2) | (ar.CollapseTicksLeft > 0 ? 1 : 0);
        if (key != _lastDungeonHudKey || ar.CollapseTicksLeft > 0 || ar.RecallChannelTicks > 0)
        {
            _lastDungeonHudKey = key;
            string archName = DungeonCatalogs.GetArchetype(ar.Archetype).DisplayName;
            string stasisTag = _world.Dungeons.IsOverworldStasisActive ? "STASIS 0.0x OVERWORLD" : "CO-OP LOCKSTEP";
            _dungeonHudTitleLbl.Text = $"{archName} (T{ar.Tier}) — Floor {ar.CurrentFloor}/{ar.TotalFloors} | {stasisTag}";

            string collapseStr = ar.CollapseTicksLeft > 0 ? $" | COLLAPSE {ar.CollapseTicksLeft / 30f:0.0}s!" : "";
            string recallStr = ar.RecallChannelTicks > 0 ? $" | RECALL {ar.RecallChannelTicks / 30f:0.0}s" : "";
            _dungeonHudStatusLbl.Text = $"Alert Lv{alertLvl}/5 ({ar.AlertScore:0}%) | Bag: {ar.LootCount}/24 | Pouch: {ar.EmergencyCount}{collapseStr}{recallStr}";

            _dungeonExtractBtn.Disabled = ar.BossCleared == 0 || ar.RecallMode != 0;
            _dungeonDelveBtn.Disabled = ar.BossCleared == 0 || ar.CurrentFloor >= ar.TotalFloors || ar.RecallMode != 0;
            _dungeonPinBtn.Disabled = ar.LootCount == 0;
            _dungeonAbortBtn.Visible = _world.Dungeons.IsCoopMode;
        }
    }

    private void BuildLiveCodexAndSecretsContent()
    {
        if (_world == null) return;
        var wg = _world.Waygates;
        ref readonly var prog = ref wg.TeamProgress[_playerTeamId];

        if (_codexJournal9sTex != null)
        {
            var banner = new PanelContainer();
            var sb = new StyleBoxTexture
            {
                Texture = _codexJournal9sTex,
                TextureMarginLeft = 12, TextureMarginRight = 12, TextureMarginTop = 12, TextureMarginBottom = 12,
                ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 8
            };
            banner.AddThemeStyleboxOverride("panel", sb);
            banner.AddChild(_theme.CreateLabel(
                $"ARCHAEOLOGY FIELD CODEX & ANCIENT WAYGATES | Waygates: {wg.WaygateCount} | Seal Pillars: {wg.SealPillarCount} | Vault Keys: {_world.Dungeons.VaultKeys[_playerTeamId]}",
                12, AetherTheme.TextPrimary, bold: true));
            _drawerStubBody.AddChild(banner);
        }

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _drawerStubBody.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);

        list.AddChild(_theme.CreateLabel("6 ARCHAEOLOGY CODEX SETS (24 Fragments: 16 Monoliths + 8 Dioramas)", 12, AetherTheme.TextCyan, bold: true));
        for (int s = 0; s < WaygateAndSecretsCatalogs.CodexSets.Length; s++)
        {
            ref readonly var spec = ref WaygateAndSecretsCatalogs.CodexSets[s];
            int have = 0;
            for (int f = 0; f < 4; f++)
                if ((prog.CodexFragmentMask & (1u << (s * 4 + f))) != 0) have++;
            bool done = (prog.CompletedSetsMask & (1 << s)) != 0;
            var row = AddSectionRow(list);
            row.AddChild(_theme.CreateLabel($"{spec.Code}: {spec.Name} [{have}/4] — {spec.PassiveBonusSummary}", 11, done ? AetherTheme.TextGold : AetherTheme.TextPrimary));
        }

        list.AddChild(_theme.CreateLabel("3 ACTIVE WORLD SECRETS (Horizontal Power Artifacts & Ancient Eggs)", 12, AetherTheme.TextCyan, bold: true));
        for (int i = 0; i < wg.SanctumCount; i++)
        {
            ref readonly var san = ref wg.Sanctums[i];
            if (san.Active == 0) continue;
            ref readonly var wSpec = ref WaygateAndSecretsCatalogs.WorldSecrets[(int)san.SecretId - 1];
            bool revealed = (prog.SanctumRevealedMask & (1 << i)) != 0 || san.Solved != 0;
            string status = san.Solved != 0 ? "[SOLVED]" : (revealed ? $"[Revealed @ ({san.TileX},{san.TileY})]" : "[Triangulate via Codex]");
            var row = AddSectionRow(list);
            row.AddChild(_theme.CreateLabel($"{wSpec.Code}: {wSpec.Name} {status} -> {wSpec.RewardSummary}", 11, san.Solved != 0 ? AetherTheme.TextGold : AetherTheme.TextPrimary));
        }

        list.AddChild(_theme.CreateLabel("WAYGATE NETWORK & VAULT EXPEDITIONS", 12, AetherTheme.TextCyan, bold: true));
        for (int i = 0; i < Math.Min(6, wg.WaygateCount); i++)
        {
            ref readonly var g = ref wg.Waygates[i];
            if (g.ActiveSlot == 0) continue;
            ref readonly var tSpec = ref WaygateAndSecretsCatalogs.GetTierSpec(g.Tier);
            string ownerStr = g.OwnerFactionId == 255 ? "Neutral" : $"Team {g.OwnerFactionId}";
            var row = AddSectionRow(list);
            int gIdx = i;
            float focusX = g.TileX * 20f;
            float focusY = g.TileY * 20f;
            row.AddChild(_theme.CreateLabel($"{tSpec.Code} #{g.GateId} ({ownerStr}, Cap {tSpec.SupplyCap} Sup) @ ({g.TileX},{g.TileY})", 11, AetherTheme.TextPrimary));
            Button jumpBtn = _theme.CreateButton("Focus", "wood", 10, null, () =>
            {
                CloseActiveDrawer();
                _camera?.FocusWorldPoint(new Vector2(focusX, focusY), zoom: 1.15f);
            });
            jumpBtn.CustomMinimumSize = new Vector2(64, 24);
            row.AddChild(jumpBtn);
        }
    }
}
