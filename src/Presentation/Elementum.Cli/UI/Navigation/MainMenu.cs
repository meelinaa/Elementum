using Elementum.Cli.Constants;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Views;

namespace Elementum.Cli.UI.Navigation;

/// <summary>Entries of the main menu and which one is selected.</summary>
public sealed class MainMenu
{
    public MainMenu(DashboardView dashboard, TradingView trading, HistoryView history, InfoView info)
    {
        Items =
        [
            new('D', "DASHBOARD", CliStrings.MenuDashboardDescription, dashboard),
            new('T', "TRADING", CliStrings.MenuTradingDescription, trading, StartsGroup: true),
            new('H', "HISTORY", CliStrings.MenuHistoryDescription, history),
            new('I', "INFO", CliStrings.MenuInfoDescription, info, StartsGroup: true),
            new('X', "EXIT", CliStrings.MenuExitDescription, View: null)
        ];
    }

    public IReadOnlyList<MenuItem> Items { get; }

    public int SelectedIndex { get; private set; }

    public MenuItem SelectedItem => Items[SelectedIndex];

    /// <summary>Moves the selection down (1) or up (-1). At the end, it continues on the other side.</summary>
    public void Move(int step) => SelectedIndex = (SelectedIndex + step + Items.Count) % Items.Count;

    /// <summary>Selects the entry with this key, in upper or lower case. Returns false if there is none.</summary>
    public bool TrySelect(char key)
    {
        for (var index = 0; index < Items.Count; index++)
        {
            if (Items[index].Key == char.ToUpperInvariant(key))
            {
                SelectedIndex = index;
                return true;
            }
        }

        return false;
    }
}
