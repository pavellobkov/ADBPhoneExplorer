using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>A sidebar item (a category of phone data).</summary>
public sealed partial class SidebarItem : ObservableObject
{
    public required string Key { get; init; }

    public required string Title { get; init; }

    /// <summary>The item icon (Path geometry).</summary>
    public Geometry? Icon { get; init; }

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private bool _isActive;

    /// <summary>The item selection command — assigned by the main view model.</summary>
    public IRelayCommand? SelectCommand { get; set; }

    public string CountText => Count > 0 ? Count.ToString() : string.Empty;

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(CountText));
}

/// <summary>A group of sidebar items — an "accordion".</summary>
public sealed partial class SidebarGroup : ObservableObject
{
    public required string Title { get; init; }

    public Geometry? Icon { get; init; }

    public List<SidebarItem> Items { get; } = new();

    [ObservableProperty]
    private bool _isExpanded = true;
}

/// <summary>A skin option for the "View → Theme" menu.</summary>
public sealed record SkinOption(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>An interface language option.</summary>
public sealed record LanguageOption(string Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A color scheme option.</summary>
public sealed record FlavourOption(string Name, Core.Settings.ThemeFlavour Value)
{
    public override string ToString() => Name;
}
