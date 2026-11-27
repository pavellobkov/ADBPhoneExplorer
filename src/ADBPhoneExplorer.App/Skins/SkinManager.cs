using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using ADBPhoneExplorer.Core.Settings;

namespace ADBPhoneExplorer.App.Skins;

/// <summary>Применяет скин: подменяет ресурсные кисти и вариант базовой темы Fluent.</summary>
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

    /// <summary>Скин или схема изменились — обновляем превью в настройках.</summary>
    public event EventHandler? SkinChanged;

    /// <summary>Применяет скин и схему (светлая / тёмная / как в системе).</summary>
    public void Apply(string? skinId, ThemeFlavour flavour)
    {
        CurrentSkin = SkinCatalog.Get(skinId);
        CurrentPalette = ResolvePalette(CurrentSkin, flavour);
        ApplyPalette(CurrentPalette);
    }

    /// <summary>Применяет готовую палитру.</summary>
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

        // Базовая тема Fluent отвечает за всплывающие списки, контекстные меню и полосы прокрутки.
        _application.RequestedThemeVariant = palette.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        SkinChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Палитра скина для заданной схемы.</summary>
    public SkinPalette ResolvePalette(SkinDefinition skin, ThemeFlavour flavour) => flavour switch
    {
        ThemeFlavour.Light => skin.Light,
        ThemeFlavour.Dark => skin.Dark,
        _ => SystemPrefersDark ? skin.Dark : skin.Light
    };

    /// <summary>Определяет, что система сейчас в тёмной теме.</summary>
    public bool SystemPrefersDark => _application.ActualThemeVariant == ThemeVariant.Dark;

    /// <summary>Собирает ресурсный словарь из палитры (ключи видны в Controls.axaml как DynamicResource).</summary>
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

        // Согласуем акцент системных элементов Fluent (CheckBox, RadioButton, Slider,
        // ComboBox, выделение в таблицах, полосы прокрутки) с акцентом скина.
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

    /// <summary>Смешивает цвета: amount — доля <paramref name="target"/>.</summary>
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
