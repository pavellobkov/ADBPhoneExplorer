using ADBPhoneExplorer.Core.Localization;

namespace ADBPhoneExplorer.App.Skins;

/// <summary>
/// Skin palette. All colors are given as <c>#RRGGBB</c> strings so that they can be
/// described declaratively and shown in the settings.
/// </summary>
public sealed record SkinPalette(
    string WindowBg,
    string PanelBg,
    string SurfaceBg,
    string ToolbarBg,
    string Border,
    string Text,
    string TextMuted,
    string Accent,
    string AccentHover,
    string AccentText,
    string SelectionBg,
    string HeaderBg,
    string AlternateRowBg,
    string Danger,
    string Success,
    double CornerRadius,
    bool IsDark);

/// <summary>A skin is a named set of palettes for the light and dark schemes.</summary>
/// <remarks>
/// <see cref="Name"/> and <see cref="Description"/> are localization keys (the skin name is a
/// proper noun and is translated to itself, the description is a Russian source string).
/// The localized values are available through <see cref="LocalizedName"/> and
/// <see cref="LocalizedDescription"/>, so switching the language renames the skins.
/// </remarks>
public sealed record SkinDefinition(
    string Id,
    string Name,
    string Description,
    SkinPalette Light,
    SkinPalette Dark)
{
    /// <summary>Skin name in the current interface language.</summary>
    public string LocalizedName => Loc.T(Name);

    /// <summary>Skin description in the current interface language.</summary>
    public string LocalizedDescription => Loc.T(Description);

    /// <summary>Colors for the preview circles in the settings window.</summary>
    public string[] PreviewColors(SkinPalette palette) =>
        new[] { palette.WindowBg, palette.Accent, palette.SurfaceBg, palette.Text };
}

/// <summary>Application skin catalog.</summary>
public static class SkinCatalog
{
    public static IReadOnlyList<SkinDefinition> All { get; } = new List<SkinDefinition>
    {
        new(
            "mint",
            "Linux Mint",
            "Фирменный зелёный Mint: мягкий светлый фон, зелёный акцент.",
            Light: new SkinPalette(
                WindowBg: "#F4F7F1",
                PanelBg: "#E9EFE3",
                SurfaceBg: "#FFFFFF",
                ToolbarBg: "#EDF3E7",
                Border: "#C9D6BE",
                Text: "#1F2A16",
                TextMuted: "#5D6B52",
                Accent: "#6BAF32",
                AccentHover: "#7FC243",
                AccentText: "#FFFFFF",
                SelectionBg: "#D9EDC4",
                HeaderBg: "#DFEAD3",
                AlternateRowBg: "#F7FAF4",
                Danger: "#B3352B",
                Success: "#3C8A32",
                CornerRadius: 6,
                IsDark: false),
            Dark: new SkinPalette(
                WindowBg: "#1C2418",
                PanelBg: "#232D1E",
                SurfaceBg: "#2A3524",
                ToolbarBg: "#242F20",
                Border: "#3C4A33",
                Text: "#EAF2E2",
                TextMuted: "#A3B398",
                Accent: "#8ECF57",
                AccentHover: "#A2DC70",
                AccentText: "#16200F",
                SelectionBg: "#33452A",
                HeaderBg: "#2C3A25",
                AlternateRowBg: "#212B1C",
                Danger: "#E06C5F",
                Success: "#8ED06A",
                CornerRadius: 6,
                IsDark: true)),

        new(
            "mpe",
            "MPE Classic",
            "Классический вид MyPhoneExplorer: серо-голубые панели и прямые углы.",
            Light: new SkinPalette(
                WindowBg: "#F0F0F0",
                PanelBg: "#E3E9F1",
                SurfaceBg: "#FFFFFF",
                ToolbarBg: "#DDE4EE",
                Border: "#9FB0C6",
                Text: "#15202B",
                TextMuted: "#4F5C6B",
                Accent: "#2F5F92",
                AccentHover: "#3C75B0",
                AccentText: "#FFFFFF",
                SelectionBg: "#C8D9EC",
                HeaderBg: "#D6DFEB",
                AlternateRowBg: "#F7F9FC",
                Danger: "#A62B21",
                Success: "#2E7D32",
                CornerRadius: 0,
                IsDark: false),
            Dark: new SkinPalette(
                WindowBg: "#20262E",
                PanelBg: "#262E38",
                SurfaceBg: "#2C3540",
                ToolbarBg: "#252D36",
                Border: "#45515F",
                Text: "#E4EAF1",
                TextMuted: "#A3AEC0",
                Accent: "#5B90C8",
                AccentHover: "#74A5D8",
                AccentText: "#0F1720",
                SelectionBg: "#33455A",
                HeaderBg: "#2A333E",
                AlternateRowBg: "#242B33",
                Danger: "#E4705F",
                Success: "#79C37A",
                CornerRadius: 0,
                IsDark: true)),

        new(
            "graphite",
            "Graphite",
            "Современная тёмная тема с голубым акцентом.",
            Light: new SkinPalette(
                WindowBg: "#F6F7F9",
                PanelBg: "#ECEFF3",
                SurfaceBg: "#FFFFFF",
                ToolbarBg: "#F1F3F6",
                Border: "#D2D8E0",
                Text: "#1B1F24",
                TextMuted: "#5B646F",
                Accent: "#0F7ACC",
                AccentHover: "#1A8BDD",
                AccentText: "#FFFFFF",
                SelectionBg: "#D6E7F6",
                HeaderBg: "#E4E9EF",
                AlternateRowBg: "#FAFBFC",
                Danger: "#C0392B",
                Success: "#1E8449",
                CornerRadius: 8,
                IsDark: false),
            Dark: new SkinPalette(
                WindowBg: "#1E2124",
                PanelBg: "#25282D",
                SurfaceBg: "#2D3137",
                ToolbarBg: "#24272B",
                Border: "#3A3F46",
                Text: "#E8EAED",
                TextMuted: "#A2A9B2",
                Accent: "#4CC2FF",
                AccentHover: "#6FD1FF",
                AccentText: "#0C1B24",
                SelectionBg: "#334450",
                HeaderBg: "#2A2F35",
                AlternateRowBg: "#22262A",
                Danger: "#F0736A",
                Success: "#6DD48A",
                CornerRadius: 8,
                IsDark: true)),

        new(
            "nord",
            "Nord",
            "Холодная северная палитра, популярная среди разработчиков.",
            Light: new SkinPalette(
                WindowBg: "#ECEFF4",
                PanelBg: "#E5E9F0",
                SurfaceBg: "#F8FAFC",
                ToolbarBg: "#E9EDF3",
                Border: "#C2CBD9",
                Text: "#2E3440",
                TextMuted: "#5C6879",
                Accent: "#5E81AC",
                AccentHover: "#6F91BC",
                AccentText: "#FFFFFF",
                SelectionBg: "#D4E0EE",
                HeaderBg: "#DEE5EE",
                AlternateRowBg: "#F4F7FA",
                Danger: "#BF616A",
                Success: "#4C8B6B",
                CornerRadius: 6,
                IsDark: false),
            Dark: new SkinPalette(
                WindowBg: "#2E3440",
                PanelBg: "#343B49",
                SurfaceBg: "#3B4252",
                ToolbarBg: "#333A47",
                Border: "#4C566A",
                Text: "#ECEFF4",
                TextMuted: "#A9B4C4",
                Accent: "#88C0D0",
                AccentHover: "#9FD2E0",
                AccentText: "#22303A",
                SelectionBg: "#40506A",
                HeaderBg: "#3A4150",
                AlternateRowBg: "#333A47",
                Danger: "#BF616A",
                Success: "#A3BE8C",
                CornerRadius: 6,
                IsDark: true)),

        new(
            "solarized",
            "Solarized",
            "Тёплая «бумажная» палитра с низким контрастом.",
            Light: new SkinPalette(
                WindowBg: "#FDF6E3",
                PanelBg: "#F2EBD8",
                SurfaceBg: "#FFFBEF",
                ToolbarBg: "#F6EFDC",
                Border: "#D9CFB2",
                Text: "#073642",
                TextMuted: "#657B83",
                Accent: "#268BD2",
                AccentHover: "#3A9BDE",
                AccentText: "#FFFFFF",
                SelectionBg: "#E3EFE0",
                HeaderBg: "#EDE5CE",
                AlternateRowBg: "#FBF7EA",
                Danger: "#DC322F",
                Success: "#859900",
                CornerRadius: 6,
                IsDark: false),
            Dark: new SkinPalette(
                WindowBg: "#002B36",
                PanelBg: "#04323D",
                SurfaceBg: "#073642",
                ToolbarBg: "#043039",
                Border: "#0F4A57",
                Text: "#EEE8D5",
                TextMuted: "#93A1A1",
                Accent: "#2AA198",
                AccentHover: "#37B5AB",
                AccentText: "#002B36",
                SelectionBg: "#0E4B54",
                HeaderBg: "#05323D",
                AlternateRowBg: "#04303A",
                Danger: "#DC322F",
                Success: "#859900",
                CornerRadius: 6,
                IsDark: true)),

        new(
            "dracula",
            "Dracula",
            "Тёмная фиолетовая тема для любителей ночной работы.",
            Light: new SkinPalette(
                WindowBg: "#F7F5FB",
                PanelBg: "#EFEBF7",
                SurfaceBg: "#FFFFFF",
                ToolbarBg: "#F3F0FA",
                Border: "#D7CFE6",
                Text: "#282A36",
                TextMuted: "#5F6178",
                Accent: "#8B5CF6",
                AccentHover: "#9C74F8",
                AccentText: "#FFFFFF",
                SelectionBg: "#E7DFFB",
                HeaderBg: "#EAE4F6",
                AlternateRowBg: "#FAF9FD",
                Danger: "#E0483C",
                Success: "#3F9E5A",
                CornerRadius: 8,
                IsDark: false),
            Dark: new SkinPalette(
                WindowBg: "#282A36",
                PanelBg: "#21222C",
                SurfaceBg: "#31333F",
                ToolbarBg: "#23242E",
                Border: "#44475A",
                Text: "#F8F8F2",
                TextMuted: "#A7AABF",
                Accent: "#BD93F9",
                AccentHover: "#C9A6FB",
                AccentText: "#1E1F29",
                SelectionBg: "#44475A",
                HeaderBg: "#2C2E3A",
                AlternateRowBg: "#24252F",
                Danger: "#FF5555",
                Success: "#50FA7B",
                CornerRadius: 8,
                IsDark: true)),

        new(
            "contrast",
            "Высокий контраст",
            "Чёрно-белая тема с жёлтым акцентом для доступности.",
            Light: new SkinPalette(
                WindowBg: "#FFFFFF",
                PanelBg: "#F0F0F0",
                SurfaceBg: "#FFFFFF",
                ToolbarBg: "#FFFFFF",
                Border: "#000000",
                Text: "#000000",
                TextMuted: "#333333",
                Accent: "#000000",
                AccentHover: "#333333",
                AccentText: "#FFFFFF",
                SelectionBg: "#FFF3A0",
                HeaderBg: "#E8E8E8",
                AlternateRowBg: "#F7F7F7",
                Danger: "#B00020",
                Success: "#005C1F",
                CornerRadius: 0,
                IsDark: false),
            Dark: new SkinPalette(
                WindowBg: "#000000",
                PanelBg: "#0B0B0B",
                SurfaceBg: "#111111",
                ToolbarBg: "#000000",
                Border: "#FFFFFF",
                Text: "#FFFFFF",
                TextMuted: "#D6D6D6",
                Accent: "#FFD400",
                AccentHover: "#FFE45C",
                AccentText: "#000000",
                SelectionBg: "#3A3A00",
                HeaderBg: "#141414",
                AlternateRowBg: "#0A0A0A",
                Danger: "#FF6B6B",
                Success: "#5CE38A",
                CornerRadius: 0,
                IsDark: true))
    };

    public static SkinDefinition Default => Get("mint");

    public static SkinDefinition Get(string? id) =>
        All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? All[0];
}
