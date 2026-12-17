using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Rendering.Realm2D;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private RwAssetVfs? _realmVfs;
    private RealmMasterCatalog? _realmCatalog;
    private RealmSpriteAtlas? _realmAtlas;

    private readonly Texture2D?[] _classSkillSheets = new Texture2D?[5];
    private readonly Texture2D?[] _clanSkillIcons = new Texture2D?[8];
    private Texture2D? _skillSlotFrameTex;
    private StyleBoxTexture? _skillSlotStyle;
    private StyleBoxFlat? _kpahPanelStyle;
    private StyleBoxFlat? _kpahInsetStyle;
    private StyleBoxFlat? _kpahSelectedStyle;
    private StyleBoxFlat? _kpahBarBgStyle;
    private StyleBox? _kpahBtnNormal;
    private StyleBox? _kpahBtnHover;
    private readonly Dictionary<(int ClassId, int SlotIdx), AtlasTexture?> _skillIconCache = new();
    private readonly Dictionary<short, AtlasTexture?> _headAvatarCache = new();
    private readonly Dictionary<string, Texture2D?> _realmTexCache = new(StringComparer.Ordinal);
    private readonly Dictionary<int, AtlasTexture?> _monsterSpriteCache = new();
    private readonly Dictionary<int, AtlasTexture?> _npcSpriteCache = new();

    private static readonly Color KpahBodyFill = new(4f / 255f, 58f / 255f, 52f / 255f, 0.96f);       // #043A34
    private static readonly Color KpahSelectedFill = new(0f, 136f / 255f, 133f / 255f, 0.96f);     // #008885
    private static readonly Color KpahGoldBorder = new(221f / 255f, 172f / 255f, 14f / 255f, 1f);  // #DDAC0E
    private static readonly Color KpahGoldBright = new(241f / 255f, 229f / 255f, 10f / 255f, 1f);  // #F1E50A
    private static readonly Color KpahLightBorder = new(181f / 255f, 182f / 255f, 182f / 255f, 1f);// #B5B6B6

    public RealmMasterCatalog? RealmCatalog => _realmCatalog;

    public void BindRealmAssets(RealmMasterCatalog? catalog, RealmSpriteAtlas? atlas)
    {
        _realmCatalog = catalog;
        _realmAtlas = atlas;
        InitRealmUiTextures();
        _lastStructHash = int.MinValue;
    }

    private void InitRealmUiTextures()
    {
        if (_realmVfs == null) return;

        for (int c = 0; c < 5; c++)
            _classSkillSheets[c] = LoadRealmPngTex($"assets/realm_pack/characters/skills/icons/class_{c}_skills.png");

        for (int k = 0; k < 8; k++)
            _clanSkillIcons[k] = LoadRealmPngTex($"assets/realm_pack/characters/skills/icons/clan_{k}.png");

        _skillSlotFrameTex = LoadRealmPngTex("assets/realm_pack/characters/char/ui/sk31.png");
        if (_skillSlotFrameTex != null)
        {
            _skillSlotStyle = new StyleBoxTexture
            {
                Texture = _skillSlotFrameTex,
                TextureMarginLeft = 3,
                TextureMarginTop = 3,
                TextureMarginRight = 3,
                TextureMarginBottom = 3
            };
        }

        _kpahPanelStyle = new StyleBoxFlat
        {
            BgColor = KpahBodyFill,
            BorderColor = KpahGoldBorder,
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 6,
            ContentMarginBottom = 6
        };
        _kpahInsetStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.015f, 0.16f, 0.14f, 0.96f),
            BorderColor = KpahGoldBorder,
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            ContentMarginLeft = 4,
            ContentMarginRight = 4,
            ContentMarginTop = 4,
            ContentMarginBottom = 4
        };
        _kpahSelectedStyle = new StyleBoxFlat
        {
            BgColor = KpahSelectedFill,
            BorderColor = KpahLightBorder,
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            ContentMarginLeft = 6,
            ContentMarginRight = 6,
            ContentMarginTop = 3,
            ContentMarginBottom = 3
        };
        _kpahBarBgStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.14f, 0.12f, 0.96f),
            BorderColor = new Color(0.55f, 0.42f, 0.08f, 0.95f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1
        };

        Texture2D? btnBar = LoadRealmPngTex("assets/realm_pack/characters/char/ui/button_bar.png");
        Texture2D? btnBarHover = LoadRealmPngTex("assets/realm_pack/characters/char/ui/button_bar1.png");
        if (btnBar != null)
        {
            _kpahBtnNormal = new StyleBoxTexture
            {
                Texture = btnBar,
                TextureMarginLeft = 6,
                TextureMarginTop = 6,
                TextureMarginRight = 6,
                TextureMarginBottom = 6,
                ContentMarginLeft = 6,
                ContentMarginRight = 6,
                ContentMarginTop = 3,
                ContentMarginBottom = 3
            };
        }
        if (btnBarHover != null)
        {
            _kpahBtnHover = new StyleBoxTexture
            {
                Texture = btnBarHover,
                TextureMarginLeft = 6,
                TextureMarginTop = 6,
                TextureMarginRight = 6,
                TextureMarginBottom = 6,
                ContentMarginLeft = 6,
                ContentMarginRight = 6,
                ContentMarginTop = 3,
                ContentMarginBottom = 3
            };
        }

        if (_actorSkillBarPanel != null && _kpahPanelStyle != null)
            _actorSkillBarPanel.AddThemeStyleboxOverride("panel", _kpahPanelStyle);
        if (_npcPanel != null && _kpahPanelStyle != null)
            _npcPanel.AddThemeStyleboxOverride("panel", _kpahPanelStyle);
        for (int i = 0; i < _skillSlotBtns.Length; i++)
        {
            if (_skillSlotBtns[i] == null) continue;
            if (_skillSlotStyle != null)
                _skillSlotBtns[i].AddThemeStyleboxOverride("normal", _skillSlotStyle);
            if (_kpahSelectedStyle != null)
            {
                _skillSlotBtns[i].AddThemeStyleboxOverride("hover", _kpahSelectedStyle);
                _skillSlotBtns[i].AddThemeStyleboxOverride("pressed", _kpahSelectedStyle);
            }
        }
        if (_selMpBar != null && _kpahBarBgStyle != null)
        {
            _selMpBar.AddThemeStyleboxOverride("background", _kpahBarBgStyle);
            _selMpBar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = new Color(0.11f, 0.54f, 0.92f, 1f) });
        }
        if (_selExpBar != null && _kpahBarBgStyle != null)
        {
            _selExpBar.AddThemeStyleboxOverride("background", _kpahBarBgStyle);
            _selExpBar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = new Color(0.95f, 0.72f, 0.14f, 1f) });
        }
    }

    private Texture2D? GetAdvisorHeadTexture(NpcAdvisorId advisor)
    {
        short headId = advisor switch
        {
            NpcAdvisorId.Vaelen => 2,
            NpcAdvisorId.Lyra => 10,
            NpcAdvisorId.Brok => 4,
            NpcAdvisorId.Krag => 14,
            _ => 6
        };
        return GetHeadAvatarTexture(headId);
    }

    private Texture2D? GetCommanderHeadTexture(in SimCore.Command.CommanderSlot cmd)
    {
        if (_world != null && cmd.UnitSlot >= 0 && (uint)cmd.UnitSlot < SimCore.UnitStore.Capacity)
        {
            ref readonly var prof = ref _world.Actors.UnitProfiles[cmd.UnitSlot];
            if (prof.Enabled != 0)
                return GetHeadAvatarTexture(prof.HeadId);
        }
        short fallbackHead = cmd.Archetype switch
        {
            SimCore.Command.CommanderArchetype.Lyra => 10,
            SimCore.Command.CommanderArchetype.Mira => 4,
            SimCore.Command.CommanderArchetype.FieldOfficer => 6,
            _ => 2
        };
        return GetHeadAvatarTexture(fallbackHead);
    }

    private Texture2D? LoadRealmPngTex(string vfsPath)
    {
        if (_realmVfs == null || string.IsNullOrEmpty(vfsPath)) return null;
        if (_realmTexCache.TryGetValue(vfsPath, out Texture2D? cached)) return cached;
        Texture2D? loaded = LoadPngTex(_realmVfs, vfsPath);
        _realmTexCache[vfsPath] = loaded;
        return loaded;
    }

    private Texture2D? GetSkillIconTexture(int classId, int skillIdx, bool isClanSkill)
    {
        if (_realmCatalog == null) return null;
        if (isClanSkill)
            return (uint)skillIdx < (uint)_clanSkillIcons.Length ? _clanSkillIcons[skillIdx] : null;

        int cls = Math.Clamp(classId, 0, 4);
        var key = (cls, skillIdx);
        if (_skillIconCache.TryGetValue(key, out AtlasTexture? cached))
            return cached;

        SkillDefinition? sk = _realmCatalog.ClassSkillsByClassAndId[cls, skillIdx];
        if (sk == null)
        {
            _skillIconCache[key] = null;
            return null;
        }

        Texture2D? sheet = !string.IsNullOrEmpty(sk.IconFile)
            ? LoadRealmPngTex($"assets/realm_pack/characters/{sk.IconFile}")
            : _classSkillSheets[cls];
        sheet ??= _classSkillSheets[cls];
        if (sheet == null)
        {
            _skillIconCache[key] = null;
            return null;
        }

        int w = sk.IconWidth > 0 ? sk.IconWidth : 20;
        int h = sk.IconHeight > 0 ? sk.IconHeight : 20;
        var at = new AtlasTexture
        {
            Atlas = sheet,
            Region = new Rect2(sk.IconSrcX, sk.IconSrcY, w, h)
        };
        _skillIconCache[key] = at;
        return at;
    }

    private Texture2D? GetHeadAvatarTexture(short headId)
    {
        if (_realmCatalog == null || _realmVfs == null) return null;
        if (_headAvatarCache.TryGetValue(headId, out AtlasTexture? cached))
            return cached;

        CharPartData?[] heads = _realmCatalog.PartsBySlotAndId[(int)CharacterPartSlot.Head];
        CharPartData? part = (uint)headId < (uint)heads.Length ? heads[headId] : null;
        part ??= heads.Length > 2 ? heads[2] : (heads.Length > 0 ? heads[0] : null);
        if (part == null || string.IsNullOrEmpty(part.ImageFile))
        {
            _headAvatarCache[headId] = null;
            return null;
        }

        Texture2D? tex = LoadRealmPngTex($"assets/realm_pack/characters/{part.ImageFile}");
        if (tex == null)
        {
            _headAvatarCache[headId] = null;
            return null;
        }

        Rect2 region = part.Avatar != null && part.Avatar.W > 0 && part.Avatar.H > 0
            ? new Rect2(part.Avatar.X, part.Avatar.Y, part.Avatar.W, part.Avatar.H)
            : new Rect2(0, 0, Math.Min(24, tex.GetWidth()), Math.Min(24, tex.GetHeight()));

        var at = new AtlasTexture { Atlas = tex, Region = region };
        _headAvatarCache[headId] = at;
        return at;
    }

    private Texture2D? GetMonsterPreviewTexture(int templateId)
    {
        if (_realmCatalog == null) return null;
        if (_monsterSpriteCache.TryGetValue(templateId, out AtlasTexture? cached))
            return cached;

        MonsterTemplate? tpl = _realmCatalog.GetMonster(templateId);
        if (tpl == null || string.IsNullOrEmpty(tpl.SpriteFile))
        {
            _monsterSpriteCache[templateId] = null;
            return null;
        }

        Texture2D? tex = LoadRealmPngTex($"assets/realm_pack/world/monsters/{tpl.SpriteFile}");
        if (tex == null)
        {
            _monsterSpriteCache[templateId] = null;
            return null;
        }

        int fw = tpl.SpriteLayout != null && tpl.SpriteLayout.FrameWidth > 0 ? tpl.SpriteLayout.FrameWidth : tex.GetWidth();
        int fh = tpl.SpriteLayout != null && tpl.SpriteLayout.FrameHeight > 0 ? tpl.SpriteLayout.FrameHeight : tex.GetHeight();
        var at = new AtlasTexture
        {
            Atlas = tex,
            Region = new Rect2(0, 0, Math.Min(fw, tex.GetWidth()), Math.Min(fh, tex.GetHeight()))
        };
        _monsterSpriteCache[templateId] = at;
        return at;
    }

    private Texture2D? GetWorldNpcPreviewTexture(int templateId)
    {
        if (_realmCatalog == null) return null;
        if (_npcSpriteCache.TryGetValue(templateId, out AtlasTexture? cached))
            return cached;

        NpcTemplate? tpl = _realmCatalog.GetNpc(templateId);
        if (tpl == null || string.IsNullOrEmpty(tpl.SpriteFile))
        {
            _npcSpriteCache[templateId] = null;
            return null;
        }

        Texture2D? tex = LoadRealmPngTex($"assets/realm_pack/world/npcs/{tpl.SpriteFile}");
        if (tex == null)
        {
            _npcSpriteCache[templateId] = null;
            return null;
        }

        int fw = tpl.SpriteLayout != null && tpl.SpriteLayout.FrameWidth > 0 ? tpl.SpriteLayout.FrameWidth : tex.GetWidth();
        int fh = tpl.SpriteLayout != null && tpl.SpriteLayout.FrameHeight > 0 ? tpl.SpriteLayout.FrameHeight : tex.GetHeight();
        var at = new AtlasTexture
        {
            Atlas = tex,
            Region = new Rect2(0, 0, Math.Min(fw, tex.GetWidth()), Math.Min(fh, tex.GetHeight()))
        };
        _npcSpriteCache[templateId] = at;
        return at;
    }
}
