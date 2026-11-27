using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>Пункт боковой панели (категория данных телефона).</summary>
public sealed partial class SidebarItem : ObservableObject
{
    public required string Key { get; init; }

    public required string Title { get; init; }

    /// <summary>Иконка пункта (геометрия Path).</summary>
    public Geometry? Icon { get; init; }

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private bool _isActive;

    /// <summary>Команда выбора пункта — назначается главной моделью представления.</summary>
    public IRelayCommand? SelectCommand { get; set; }

    public string CountText => Count > 0 ? Count.ToString() : string.Empty;

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(CountText));
}

/// <summary>Группа пунктов боковой панели — «аккордеон».</summary>
public sealed partial class SidebarGroup : ObservableObject
{
    public required string Title { get; init; }

    public Geometry? Icon { get; init; }

    public List<SidebarItem> Items { get; } = new();

    [ObservableProperty]
    private bool _isExpanded = true;
}

/// <summary>Вариант скина для меню «Вид → Тема оформления».</summary>
public sealed record SkinOption(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Вариант языка интерфейса.</summary>
public sealed record LanguageOption(string Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Вариант схемы оформления.</summary>
public sealed record FlavourOption(string Name, Core.Settings.ThemeFlavour Value)
{
    public override string ToString() => Name;
}
