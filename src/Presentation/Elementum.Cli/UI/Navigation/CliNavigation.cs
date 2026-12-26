using Elementum.Cli.Api;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Input;
using Elementum.Cli.UI.Rendering;
using Elementum.Cli.UI.Views.Abstractions;

namespace Elementum.Cli.UI.Navigation;

/// <summary>
/// Handles all keys: selection in the main menu, keys that every view supports, and the keys of the open view.
/// </summary>
public sealed class CliNavigation
{
    private readonly MainMenu _menu;
    private readonly Screen _screen;
    private readonly IElementumApiClient _api;
    private readonly CurrencySelection _currency;

    /// <summary>The open view, or null if the main menu is visible.</summary>
    private IDetailView? _view;

    public CliNavigation(
        MainMenu menu,
        Screen screen,
        IElementumApiClient api,
        CurrencySelection currency)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(currency);

        _menu = menu;
        _screen = screen;
        _api = api;
        _currency = currency;
    }

    /// <summary>False after the user has chosen to exit.</summary>
    public bool Running { get; private set; } = true;

    /// <summary>Closes the open view and shows the main menu.</summary>
    public void ShowMenu()
    {
        _view = null;
        _screen.Show(() => MenuRenderer.Render(_menu));
    }

    /// <summary>
    /// Handles one key. If the key opens or reloads a view, the returned task ends when its data is visible.
    /// The task never fails.
    /// </summary>
    public Task HandleKeyAsync(ConsoleKeyInfo key) =>
        _view is null ? HandleMenuKeyAsync(key) : HandleViewKeyAsync(_view, key);

    private Task HandleMenuKeyAsync(ConsoleKeyInfo key)
    {
        switch (key.Key)
        {
            case ConsoleKey.UpArrow:
                MoveSelection(-1);
                return Task.CompletedTask;

            case ConsoleKey.DownArrow:
                MoveSelection(1);
                return Task.CompletedTask;

            case ConsoleKey.Enter:
            case ConsoleKey.RightArrow:
                return OpenSelectedItemAsync();

            case ConsoleKey.Escape:
                Running = false;
                return Task.CompletedTask;

            default:
                return _menu.TrySelect(key.KeyChar) ? OpenSelectedItemAsync() : Task.CompletedTask;
        }
    }

    private Task HandleViewKeyAsync(IDetailView view, ConsoleKeyInfo key)
    {
        if (KeyInput.IsBack(key))
        {
            if (view.GoBack())
                return view.ShowAsync();

            ShowMenu();
            return Task.CompletedTask;
        }

        switch (key.Key)
        {
            case ConsoleKey.R:
                _api.ClearCache();
                return view.ShowAsync();

            case ConsoleKey.C:
                _currency.Toggle();
                return view.ShowAsync();

            default:
                return view.HandleKey(key) ? view.ShowAsync() : Task.CompletedTask;
        }
    }

    private void MoveSelection(int step)
    {
        var previousIndex = _menu.SelectedIndex;
        _menu.Move(step);
        _screen.Update(() => MenuRenderer.UpdateSelection(_menu, previousIndex));
    }

    private Task OpenSelectedItemAsync()
    {
        if (_menu.SelectedItem.View is not { } view)
        {
            Running = false;
            return Task.CompletedTask;
        }

        _view = view;
        view.Reset();
        return view.ShowAsync();
    }
}
