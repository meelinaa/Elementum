using Elementum.Cli.Models;
using Elementum.Cli.UI.Input;
using Elementum.Cli.UI.Output;

namespace Elementum.Cli.UI.Views.Abstractions;

/// <summary>
/// Base class for views that show the data of one metal. The user selects it first.
/// </summary>
public abstract class MetalViewBase : IDetailView
{
    protected MetalViewBase(Screen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        Screen = screen;
    }

    protected Screen Screen { get; }

    /// <summary>Name of the view in the selection, e.g. "TRADING".</summary>
    protected abstract string Name { get; }

    /// <summary>The selected metal, or null if the selection is visible.</summary>
    protected Metal? SelectedMetal { get; private set; }

    /// <inheritdoc />
    public Task ShowAsync()
    {
        if (SelectedMetal is not null)
            return ShowAsync(SelectedMetal);

        Screen.Show(() => CliOutputHelper.RenderMetalSelectionPrompt(Name));
        return Task.CompletedTask;
    }

    /// <summary>Shows the view for the selected metal.</summary>
    protected abstract Task ShowAsync(Metal metal);

    /// <inheritdoc />
    public virtual void Reset() => SelectedMetal = null;

    /// <inheritdoc />
    public virtual bool HandleKey(ConsoleKeyInfo key)
    {
        if (SelectedMetal is not null || KeyInput.GetChoice(key) is not { } choice)
            return false;

        SelectedMetal = Metal.All[choice - 1];
        return true;
    }

    /// <inheritdoc />
    public virtual bool GoBack() => false;
}
