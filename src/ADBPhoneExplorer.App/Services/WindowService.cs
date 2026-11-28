using Avalonia.Controls;
using ADBPhoneExplorer.App.Services;
using ADBPhoneExplorer.App.ViewModels;
using ADBPhoneExplorer.App.Views;
using ADBPhoneExplorer.Core.Models;

namespace ADBPhoneExplorer.App.Services;

/// <summary>Opening child windows. The <see cref="IWindowService"/> implementation for Avalonia.</summary>
public sealed class WindowService : IWindowService
{
    private readonly AppServices _services;

    public WindowService(AppServices services)
    {
        _services = services;
    }

    private Window? Owner => _services.MainWindow;

    /// <summary>Opens a link in the default browser.</summary>
    public async Task OpenUrlAsync(string url)
    {
        var topLevel = Owner is null ? null : TopLevel.GetTopLevel(Owner);
        var launcher = topLevel?.Launcher;
        if (launcher is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return;
        }

        try
        {
            await launcher.LaunchUriAsync(uri).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // No browser available — the link is still visible in the settings text.
        }
    }

    public async Task<bool> ShowContactEditorAsync(Contact contact, bool isNew)
    {
        var session = _services.Session;
        var viewModel = new ContactEditorViewModel(_services, contact, isNew);

        // Groups and accounts are needed for the drop-down lists.
        if (session.Contacts is not null)
        {
            try
            {
                var groups = await session.Contacts.GetGroupsAsync().ConfigureAwait(true);
                viewModel.SetGroups(groups);
            }
            catch (Exception)
            {
                viewModel.SetGroups(Array.Empty<ContactGroup>());
            }

            try
            {
                var accounts = await session.Contacts.ResolveDefaultAccountAsync().ConfigureAwait(true);
                var known = new List<ContactAccount> { accounts, new ContactAccount(null, null) };
                viewModel.SetAccounts(known);
            }
            catch (Exception)
            {
                viewModel.SetAccounts(new[] { new ContactAccount(null, null) });
            }
        }
        else
        {
            viewModel.SetGroups(Array.Empty<ContactGroup>());
            viewModel.SetAccounts(new[] { new ContactAccount(null, null) });
        }

        var window = new ContactEditorWindow { DataContext = viewModel };

        if (Owner is null)
        {
            window.Show();
            return false;
        }

        return await window.ShowDialog<bool>(Owner).ConfigureAwait(true);
    }

    public async Task<bool> ShowSettingsAsync()
    {
        var viewModel = new SettingsViewModel(_services);
        var window = new SettingsWindow { DataContext = viewModel };

        if (Owner is null)
        {
            window.Show();
            return false;
        }

        return await window.ShowDialog<bool>(Owner).ConfigureAwait(true);
    }

    public async Task ShowDeviceInfoAsync()
    {
        var window = new DeviceInfoWindow { DataContext = new DeviceInfoViewModel(_services) };
        await ShowAsync(window).ConfigureAwait(true);
    }

    public async Task ShowDiagnosticsAsync()
    {
        var window = new DiagnosticsWindow { DataContext = new DiagnosticsViewModel(_services) };
        await ShowAsync(window).ConfigureAwait(true);
    }

    public async Task ShowCommandLogAsync()
    {
        var window = new CommandLogWindow { DataContext = new CommandLogViewModel(_services) };
        await ShowAsync(window).ConfigureAwait(true);
    }

    public async Task ShowMultiSyncAsync()
    {
        var window = new MultiSyncWindow { DataContext = new MultiSyncViewModel(_services) };
        await ShowAsync(window).ConfigureAwait(true);
    }

    public async Task<ContactCardAction> ShowContactCardAsync(Contact contact)
    {
        var viewModel = new ContactCardViewModel(_services, contact);
        var window = new ContactCardWindow { DataContext = viewModel };

        viewModel.ActionRequested += (_, action) => window.Close(action);

        if (Owner is null)
        {
            window.Show();
            return ContactCardAction.None;
        }

        var result = await window.ShowDialog<ContactCardAction>(Owner).ConfigureAwait(true);
        return result;
    }

    public async Task ShowSmsComposeAsync(string contactName, string number, string? initialText = null)
    {
        var viewModel = new SmsComposeViewModel(_services, contactName, number, initialText);
        var window = new SmsComposeWindow { DataContext = viewModel };
        viewModel.CloseRequested += (_, _) => window.Close();

        if (Owner is null)
        {
            window.Show();
            return;
        }

        await window.ShowDialog(Owner).ConfigureAwait(true);
    }

    public async Task ShowFileBrowserAsync()
    {
        var window = new FileBrowserWindow { DataContext = new FileBrowserViewModel(_services) };
        await ShowAsync(window).ConfigureAwait(true);
    }

    public async Task<bool> ShowAddEventAsync(DateTime date)
    {
        var viewModel = new CalendarEventViewModel(_services, date);
        viewModel.CloseRequested += (_, _) => { };

        if (Owner is null)
        {
            return false;
        }

        return await CalendarEventWindow.ShowAsync(Owner, viewModel).ConfigureAwait(true);
    }

    public async Task ShowAboutAsync()
    {
        var window = new AboutWindow();
        await ShowAsync(window).ConfigureAwait(true);
    }

    private async Task ShowAsync(Window window)
    {
        if (Owner is null)
        {
            window.Show();
            return;
        }

        await window.ShowDialog(Owner).ConfigureAwait(true);
    }
}
