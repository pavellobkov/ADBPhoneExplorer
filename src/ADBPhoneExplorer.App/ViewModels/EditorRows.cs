using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.App.ViewModels;

/// <summary>A drop-down list item for "phone / e-mail / address type".</summary>
public sealed record TypeOption(int Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Base class for an editor row (phone, e-mail, messenger, address).</summary>
public abstract partial class EntryRowViewModel : ObservableObject
{
    protected EntryRowViewModel(Action<EntryRowViewModel>? remove)
    {
        RemoveCommand = new RelayCommand(() => remove?.Invoke(this));
    }

    /// <summary>The _id of the corresponding row in the data table (0 — a new record).</summary>
    public long DataId { get; set; }

    public IRelayCommand RemoveCommand { get; }
}

/// <summary>The "phone" row.</summary>
public sealed partial class PhoneRowViewModel : EntryRowViewModel
{
    [ObservableProperty]
    private string _number = string.Empty;

    [ObservableProperty]
    private TypeOption _type;

    [ObservableProperty]
    private string _label = string.Empty;

    public PhoneRowViewModel(
        IReadOnlyList<TypeOption> typeOptions,
        TypeOption defaultType,
        Action<EntryRowViewModel>? remove = null)
        : base(remove)
    {
        TypeOptions = typeOptions;
        _type = defaultType;
    }

    public IReadOnlyList<TypeOption> TypeOptions { get; }

    public static PhoneRowViewModel FromEntry(
        PhoneEntry entry,
        IReadOnlyList<TypeOption> typeOptions,
        Action<EntryRowViewModel>? remove = null)
    {
        var options = typeOptions.Count > 0 ? typeOptions : new[] { new TypeOption(entry.Type, "Другой") };
        var type = options.FirstOrDefault(o => o.Value == entry.Type) ?? options[0];
        return new PhoneRowViewModel(options, type, remove)
        {
            DataId = entry.DataId,
            Number = entry.Number,
            Label = entry.Label ?? string.Empty
        };
    }

    public PhoneEntry ToEntry() => new()
    {
        DataId = DataId,
        Number = Number.Trim(),
        Type = Type.Value,
        Label = string.IsNullOrWhiteSpace(Label) ? null : Label.Trim()
    };
}

/// <summary>The "e-mail" row.</summary>
public sealed partial class EmailRowViewModel : EntryRowViewModel
{
    [ObservableProperty]
    private string _address = string.Empty;

    [ObservableProperty]
    private TypeOption _type;

    public EmailRowViewModel(
        IReadOnlyList<TypeOption> typeOptions,
        TypeOption defaultType,
        Action<EntryRowViewModel>? remove = null)
        : base(remove)
    {
        TypeOptions = typeOptions;
        _type = defaultType;
    }

    public IReadOnlyList<TypeOption> TypeOptions { get; }

    public static EmailRowViewModel FromEntry(
        EmailEntry entry,
        IReadOnlyList<TypeOption> typeOptions,
        Action<EntryRowViewModel>? remove = null)
    {
        var options = typeOptions.Count > 0 ? typeOptions : new[] { new TypeOption(entry.Type, "Другой") };
        var type = options.FirstOrDefault(o => o.Value == entry.Type) ?? options[0];
        return new EmailRowViewModel(options, type, remove)
        {
            DataId = entry.DataId,
            Address = entry.Address
        };
    }

    public EmailEntry ToEntry() => new()
    {
        DataId = DataId,
        Address = Address.Trim(),
        Type = Type.Value
    };
}

/// <summary>The "messenger" row.</summary>
public sealed partial class ImRowViewModel : EntryRowViewModel
{
    [ObservableProperty]
    private string _handle = string.Empty;

    [ObservableProperty]
    private TypeOption _type;

    [ObservableProperty]
    private TypeOption _protocol;

    [ObservableProperty]
    private string _customProtocol = string.Empty;

    public ImRowViewModel(
        IReadOnlyList<TypeOption> typeOptions,
        IReadOnlyList<TypeOption> protocolOptions,
        TypeOption defaultType,
        TypeOption defaultProtocol,
        Action<EntryRowViewModel>? remove = null)
        : base(remove)
    {
        TypeOptions = typeOptions;
        ProtocolOptions = protocolOptions;
        _type = defaultType;
        _protocol = defaultProtocol;
    }

    public IReadOnlyList<TypeOption> TypeOptions { get; }

    public IReadOnlyList<TypeOption> ProtocolOptions { get; }

    public static ImRowViewModel FromEntry(
        ImEntry entry,
        IReadOnlyList<TypeOption> typeOptions,
        IReadOnlyList<TypeOption> protocolOptions,
        Action<EntryRowViewModel>? remove = null)
    {
        var types = typeOptions.Count > 0 ? typeOptions : new[] { new TypeOption(entry.Type, "Другой") };
        var protocols = protocolOptions.Count > 0
            ? protocolOptions
            : new[] { new TypeOption(0, "Другой") };

        var type = types.FirstOrDefault(o => o.Value == entry.Type) ?? types[0];
        var protocolIndex = Array.FindIndex(ImProtocolValues, p => p == entry.Protocol);
        var protocol = protocolIndex >= 0 && protocolIndex < protocols.Count
            ? protocols[protocolIndex]
            : protocols[0];

        return new ImRowViewModel(types, protocols, type, protocol, remove)
        {
            DataId = entry.DataId,
            Handle = entry.Handle,
            CustomProtocol = entry.CustomProtocol ?? string.Empty
        };
    }

    public static TypeOption[] DefaultProtocolOptions =>
        Core.Android.ContactsContract.ImProtocol.All
            .Select(p => new TypeOption(0, p.Label))
            .ToArray();

    internal static string[] ImProtocolValues { get; } =
        Core.Android.ContactsContract.ImProtocol.All.Select(p => p.Value).ToArray();

    public ImEntry ToEntry()
    {
        var index = ProtocolOptions.ToList().IndexOf(Protocol);
        var protocol = index >= 0 && index < ImProtocolValues.Length
            ? ImProtocolValues[index]
            : Core.Android.ContactsContract.ImProtocol.Custom;

        return new ImEntry
        {
            DataId = DataId,
            Handle = Handle.Trim(),
            Type = Type.Value,
            Protocol = protocol,
            CustomProtocol = protocol == Core.Android.ContactsContract.ImProtocol.Custom
                ? (string.IsNullOrWhiteSpace(CustomProtocol) ? null : CustomProtocol.Trim())
                : null
        };
    }
}

/// <summary>The "postal address" row.</summary>
public sealed partial class AddressRowViewModel : EntryRowViewModel
{
    [ObservableProperty]
    private TypeOption _type;

    [ObservableProperty]
    private string _street = string.Empty;

    [ObservableProperty]
    private string _city = string.Empty;

    [ObservableProperty]
    private string _region = string.Empty;

    [ObservableProperty]
    private string _postCode = string.Empty;

    [ObservableProperty]
    private string _country = string.Empty;

    public AddressRowViewModel(
        IReadOnlyList<TypeOption> typeOptions,
        TypeOption defaultType,
        Action<EntryRowViewModel>? remove = null)
        : base(remove)
    {
        TypeOptions = typeOptions;
        _type = defaultType;
    }

    public IReadOnlyList<TypeOption> TypeOptions { get; }

    public static AddressRowViewModel FromEntry(
        PostalEntry entry,
        IReadOnlyList<TypeOption> typeOptions,
        Action<EntryRowViewModel>? remove = null)
    {
        var options = typeOptions.Count > 0 ? typeOptions : new[] { new TypeOption(entry.Type, "Другой") };
        var type = options.FirstOrDefault(o => o.Value == entry.Type) ?? options[0];
        return new AddressRowViewModel(options, type, remove)
        {
            DataId = entry.DataId,
            Street = entry.Street ?? string.Empty,
            City = entry.City ?? string.Empty,
            Region = entry.Region ?? string.Empty,
            PostCode = entry.PostCode ?? string.Empty,
            Country = entry.Country ?? string.Empty
        };
    }

    public PostalEntry ToEntry() => new()
    {
        DataId = DataId,
        Type = Type.Value,
        Street = NullIfEmpty(Street),
        City = NullIfEmpty(City),
        Region = NullIfEmpty(Region),
        PostCode = NullIfEmpty(PostCode),
        Country = NullIfEmpty(Country)
    };

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
