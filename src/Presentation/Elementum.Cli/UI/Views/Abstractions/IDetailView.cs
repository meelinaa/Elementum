namespace Elementum.Cli.UI.Views.Abstractions;

/// <summary>
/// A view that can be opened from the main menu. It only handles its own selections. The navigation handles the keys
/// that work in every view.
/// </summary>
public interface IDetailView
{
    /// <summary>
    /// Shows the view with its current selections. The task ends when all data is visible. It never fails, because
    /// errors are shown in the view.
    /// </summary>
    Task ShowAsync();

    /// <summary>Forgets all selections. Called when the view is opened from the main menu.</summary>
    void Reset()
    {
    }

    /// <summary>Handles a key, e.g. the selection of a metal. Returns true if the view must be shown again.</summary>
    bool HandleKey(ConsoleKeyInfo key) => false;

    /// <summary>Goes back to the previous selection. Returns false if the main menu comes next.</summary>
    bool GoBack() => false;
}
