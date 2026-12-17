using System;
using Godot;

namespace AetherCrown.UI;

/// <summary>
/// Project AETHER CROWN 9-Slice Pixel Art Theme builder (SYS_10).
/// Zero StyleBoxFlat or DrawRect placeholder panels: every surface uses StyleBoxTexture from ui_mega_atlas.png.
/// </summary>
public sealed class AetherTheme
{
    public static readonly Color TextPrimary = new(0.95f, 0.92f, 0.84f, 1f);
    public static readonly Color TextMuted = new(0.74f, 0.71f, 0.63f, 1f);
    public static readonly Color TextGold = new(0.96f, 0.80f, 0.36f, 1f);
    public static readonly Color TextCyan = new(0.45f, 0.90f, 0.96f, 1f);
    public static readonly Color TextGreen = new(0.42f, 0.90f, 0.50f, 1f);
    public static readonly Color TextDanger = new(0.96f, 0.42f, 0.38f, 1f);

    public AetherUiAtlas Atlas { get; }
    public Font? TitleFont { get; }
    public Font? BodyBoldFont { get; }
    public Font? BodyFont { get; }
    public Theme WidgetTheme { get; }

    public AetherTheme(AetherUiAtlas atlas)
    {
        Atlas = atlas;
        TitleFont = atlas.TryLoadFont("assets/fonts/aether_crown/Lora-Bold.ttf")
            ?? atlas.TryLoadFont("assets/fonts/aether_crown/BeVietnamPro-Bold.ttf");
        BodyBoldFont = atlas.TryLoadFont("assets/fonts/aether_crown/BeVietnamPro-Bold.ttf") ?? TitleFont;
        BodyFont = atlas.TryLoadFont("assets/fonts/aether_crown/BeVietnamPro-Regular.ttf") ?? BodyBoldFont;
        WidgetTheme = BuildWidgetTheme();
    }

    public StyleBoxTexture PanelWoodStone(int padX = 16, int padY = 14, float alpha = 0.96f)
        => Atlas.CreateNineSliceStyle("ui_panel_wood_stone_9s", padX, padY, padX, padY, new Color(1f, 1f, 1f, alpha));

    public StyleBoxTexture PanelParchment(int padX = 14, int padY = 12, float alpha = 0.96f)
        => Atlas.CreateNineSliceStyle("ui_panel_parchment_9s", padX, padY, padX, padY, new Color(1f, 1f, 1f, alpha));

    public StyleBoxTexture PanelTopBar(int padX = 12, int padY = 5, float alpha = 0.96f)
        => Atlas.CreateNineSliceStyle("ui_top_bar_9s", padX, padY, padX, padY, new Color(1f, 1f, 1f, alpha));

    public StyleBoxTexture PanelTooltip(int padX = 12, int padY = 10)
        => Atlas.CreateNineSliceStyle("ui_tooltip_9s", padX, padY, padX, padY);

    public StyleBoxTexture PanelMinimapFrame()
        => Atlas.CreateNineSliceStyle("ui_minimap_frame_9s", 14, 14, 14, 14);

    public StyleBoxTexture PanelDispatch(DispatchSeverity sev) => sev switch
    {
        DispatchSeverity.Red => Atlas.CreateNineSliceStyle("ui_dispatch_red_9s", 10, 7, 10, 7),
        DispatchSeverity.Yellow => Atlas.CreateNineSliceStyle("ui_dispatch_yellow_9s", 10, 7, 10, 7),
        _ => Atlas.CreateNineSliceStyle("ui_dispatch_green_9s", 10, 7, 10, 7)
    };

    public Button CreateButton(
        string text,
        string family = "wood",
        int fontSize = 14,
        string? iconRegion = null,
        Action? onClick = null,
        int padX = 8)
    {
        var btn = new Button
        {
            Text = text,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            FocusMode = Control.FocusModeEnum.None,
            ClipText = false
        };

        string prefix = family is "primary" or "danger" ? $"btn_{family}" : "btn_wood";
        btn.AddThemeStyleboxOverride("normal", Atlas.CreateNineSliceStyle($"{prefix}_normal", padX, 5, padX, 5));
        btn.AddThemeStyleboxOverride("hover", Atlas.CreateNineSliceStyle($"{prefix}_hover", padX, 5, padX, 5));
        btn.AddThemeStyleboxOverride("pressed", Atlas.CreateNineSliceStyle($"{prefix}_pressed", padX, 6, padX, 4));
        btn.AddThemeStyleboxOverride("disabled", Atlas.CreateNineSliceStyle($"{prefix}_disabled", padX, 5, padX, 5));
        btn.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());

        if (BodyBoldFont != null) btn.AddThemeFontOverride("font", BodyBoldFont);
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        btn.AddThemeColorOverride("font_color", TextPrimary);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", TextGold);
        btn.AddThemeColorOverride("font_disabled_color", TextMuted);

        if (!string.IsNullOrEmpty(iconRegion))
        {
            btn.Icon = Atlas.GetIcon(iconRegion);
            btn.ExpandIcon = false;
        }
        if (onClick != null) btn.Pressed += onClick;
        return btn;
    }

    public Label CreateLabel(string text, int fontSize = 14, Color? color = null, bool bold = false, bool title = false)
    {
        var lbl = new Label { Text = text };
        Font? f = title ? TitleFont : (bold ? BodyBoldFont : BodyFont);
        if (f != null) lbl.AddThemeFontOverride("font", f);
        lbl.AddThemeFontSizeOverride("font_size", fontSize);
        lbl.AddThemeColorOverride("font_color", color ?? TextPrimary);
        lbl.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.78f));
        lbl.AddThemeConstantOverride("shadow_offset_x", 1);
        lbl.AddThemeConstantOverride("shadow_offset_y", 1);
        return lbl;
    }

    public ProgressBar CreatePixelProgressBar(Color fillTint, float height = 8f)
    {
        var pb = new ProgressBar
        {
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0f, height),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        pb.AddThemeStyleboxOverride("background", Atlas.CreateNineSliceStyle("ui_top_bar_9s", 2, 2, 2, 2));
        pb.AddThemeStyleboxOverride("fill", Atlas.CreateNineSliceStyle("btn_primary_normal", 2, 2, 2, 2, fillTint));
        return pb;
    }

    private Theme BuildWidgetTheme()
    {
        var t = new Theme();
        if (BodyFont != null) t.DefaultFont = BodyFont;
        t.DefaultFontSize = 14;

        var boxNorm = Atlas.CreateNineSliceStyle("btn_wood_normal", 10, 6, 10, 6);
        var boxHov = Atlas.CreateNineSliceStyle("btn_wood_hover", 10, 6, 10, 6);
        var boxPres = Atlas.CreateNineSliceStyle("btn_wood_pressed", 10, 6, 10, 6);
        var panelPop = Atlas.CreateNineSliceStyle("ui_panel_wood_stone_9s", 10, 8, 10, 8);
        var empty = new StyleBoxEmpty();

        foreach (string cls in new[] { "OptionButton", "CheckBox", "Button" })
        {
            t.SetStylebox("normal", cls, boxNorm);
            t.SetStylebox("hover", cls, boxHov);
            t.SetStylebox("pressed", cls, boxPres);
            t.SetStylebox("hover_pressed", cls, boxPres);
            t.SetStylebox("disabled", cls, Atlas.CreateNineSliceStyle("btn_wood_disabled", 10, 6, 10, 6));
            t.SetStylebox("focus", cls, empty);
            t.SetColor("font_color", cls, TextPrimary);
            t.SetColor("font_hover_color", cls, Colors.White);
            t.SetColor("font_pressed_color", cls, TextGold);
        }

        t.SetStylebox("normal", "LineEdit", Atlas.CreateNineSliceStyle("ui_top_bar_9s", 10, 6, 10, 6));
        t.SetStylebox("focus", "LineEdit", Atlas.CreateNineSliceStyle("ui_panel_parchment_9s", 10, 6, 10, 6));
        t.SetColor("font_color", "LineEdit", TextPrimary);

        t.SetStylebox("panel", "PopupMenu", panelPop);
        t.SetStylebox("hover", "PopupMenu", Atlas.CreateNineSliceStyle("btn_primary_hover", 8, 5, 8, 5));
        t.SetColor("font_color", "PopupMenu", TextPrimary);
        t.SetColor("font_hover_color", "PopupMenu", Colors.White);

        t.SetStylebox("slider", "HSlider", Atlas.CreateNineSliceStyle("ui_top_bar_9s", 4, 4, 4, 4));
        t.SetStylebox("grabber_area", "HSlider", Atlas.CreateNineSliceStyle("btn_primary_normal", 4, 4, 4, 4));
        t.SetStylebox("grabber_area_highlight", "HSlider", Atlas.CreateNineSliceStyle("btn_primary_hover", 4, 4, 4, 4));

        var sbTrack = Atlas.CreateNineSliceStyle("ui_top_bar_9s", 5, 4, 5, 4);
        var sbGrab = Atlas.CreateNineSliceStyle("btn_wood_normal", 4, 6, 4, 6);
        var sbGrabHover = Atlas.CreateNineSliceStyle("btn_primary_hover", 4, 6, 4, 6);
        var sbGrabPressed = Atlas.CreateNineSliceStyle("btn_primary_pressed", 4, 6, 4, 6);
        foreach (string sbCls in new[] { "VScrollBar", "HScrollBar" })
        {
            t.SetStylebox("scroll", sbCls, sbTrack);
            t.SetStylebox("scroll_focus", sbCls, sbTrack);
            t.SetStylebox("grabber", sbCls, sbGrab);
            t.SetStylebox("grabber_highlight", sbCls, sbGrabHover);
            t.SetStylebox("grabber_pressed", sbCls, sbGrabPressed);
        }

        t.SetColor("font_color", "Label", TextPrimary);
        return t;
    }
}
