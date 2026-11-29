using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using ADBPhoneExplorer.Core.Settings;

namespace ADBPhoneExplorer.App.Skins;

/// <summary>Applies a skin: replaces the resource brushes and the variant of the base Fluent theme.</summary>
public sealed class SkinManager
{
    private readonly Application _application;
    private ResourceDictionary? _currentSkinResources;

    public SkinManager(Application application)
    {
        _application = application;
    }

    public SkinDefinition CurrentSkin { get; private set; } = SkinCatalog.Default;

    public SkinPalette CurrentPalette { get; private set; } = SkinCatalog.Default.Light;

    /// <summary>The skin or the scheme changed — refresh the preview in the settings.</summary>
    public event EventHandler? SkinChanged;

    /// <summary>Applies the skin and the scheme (light / dark / as in the system).</summary>
    public void Apply(string? skinId, ThemeFlavour flavour)
    {
        CurrentSkin = SkinCatalog.Get(skinId);
        CurrentPalette = ResolvePalette(CurrentSkin, flavour);
        ApplyPalette(CurrentPalette);
    }

    /// <summary>Applies a ready-made palette.</summary>
    public void ApplyPalette(SkinPalette palette)
    {
        CurrentPalette = palette;

        var resources = BuildResources(palette);
        var merged = _application.Resources.MergedDictionaries;
        if (_currentSkinResources is not null)
        {
            merged.Remove(_currentSkinResources);
        }

        merged.Add(resources);
        _currentSkinResources = resources;

        // The base Fluent theme is responsible for pop-up lists, context menus and scroll bars.
        _application.RequestedThemeVariant = palette.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        SkinChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The skin palette for the given scheme.</summary>
    public SkinPalette ResolvePalette(SkinDefinition skin, ThemeFlavour flavour) => flavour switch
    {
        ThemeFlavour.Light => skin.Light,
        ThemeFlavour.Dark => skin.Dark,
        _ => SystemPrefersDark ? skin.Dark : skin.Light
    };

    /// <summary>Determines whether the system is currently using the dark theme.</summary>
    public bool SystemPrefersDark => _application.ActualThemeVariant == ThemeVariant.Dark;

    /// <summary>Builds a resource dictionary from the palette (the keys are visible in Controls.axaml as DynamicResource).</summary>
    public static ResourceDictionary BuildResources(SkinPalette palette)
    {
        var dictionary = new ResourceDictionary
        {
            ["SkinWindowBackground"] = Brush(palette.WindowBg),
            ["SkinPanelBackground"] = Brush(palette.PanelBg),
            ["SkinSurfaceBackground"] = Brush(palette.SurfaceBg),
            ["SkinToolbarBackground"] = Brush(palette.ToolbarBg),
            ["SkinBorderBrush"] = Brush(palette.Border),
            ["SkinTextBrush"] = Brush(palette.Text),
            ["SkinTextMutedBrush"] = Brush(palette.TextMuted),
            ["SkinAccentBrush"] = Brush(palette.Accent),
            ["SkinAccentHoverBrush"] = Brush(palette.AccentHover),
            ["SkinAccentTextBrush"] = Brush(palette.AccentText),
            ["SkinSelectionBrush"] = Brush(palette.SelectionBg),
            ["SkinHeaderBrush"] = Brush(palette.HeaderBg),
            ["SkinAlternateRowBrush"] = Brush(palette.AlternateRowBg),
            ["SkinDangerBrush"] = Brush(palette.Danger),
            ["SkinSuccessBrush"] = Brush(palette.Success),
            ["SkinCornerRadius"] = new CornerRadius(palette.CornerRadius),
            ["SkinIsDark"] = palette.IsDark
        };

        // Align the accent of the Fluent system elements (CheckBox, RadioButton, Slider,
        // ComboBox, table selection, scroll bars) with the skin's accent.
        var accent = Color.Parse(palette.Accent);
        dictionary["SystemAccentColor"] = accent;
        dictionary["SystemAccentColorLight1"] = Blend(accent, Colors.White, 0.15);
        dictionary["SystemAccentColorLight2"] = Blend(accent, Colors.White, 0.30);
        dictionary["SystemAccentColorLight3"] = Blend(accent, Colors.White, 0.45);
        dictionary["SystemAccentColorDark1"] = Blend(accent, Colors.Black, 0.15);
        dictionary["SystemAccentColorDark2"] = Blend(accent, Colors.Black, 0.30);
        dictionary["SystemAccentColorDark3"] = Blend(accent, Colors.Black, 0.45);

        return dictionary;
    }

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));

    /// <summary>Blends colors: amount is the share of <paramref name="target"/>.</summary>
    private static Color Blend(Color source, Color target, double amount)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromArgb(
            source.A,
            Mix(source.R, target.R),
            Mix(source.G, target.G),
            Mix(source.B, target.B));
    }
}
