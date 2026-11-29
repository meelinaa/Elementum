using Elementum.Cli.Config;
using Elementum.Cli.UI.Rendering;
using Elementum.Cli.UI.Views.Abstractions;

namespace Elementum.Cli.UI.Views;

/// <summary>
/// Displays what Elementum is, and which API and log files this CLI uses.
/// </summary>
public sealed class InfoView : IDetailView
{
    private readonly CliSettings _settings;
    private readonly Screen _screen;

    public InfoView(CliSettings settings, Screen screen)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(screen);

        _settings = settings;
        _screen = screen;
    }

    /// <inheritdoc />
    public Task ShowAsync()
    {
        _screen.Show(() => InfoRenderer.Render(_settings));
        return Task.CompletedTask;
    }
}
