using Elementum.Cli.Config;
using Elementum.Cli.Constants;
using Elementum.Cli.Exceptions;
using Elementum.Cli.Logging;
using Elementum.Cli.UI.Output;
using Microsoft.Extensions.Logging;

namespace Elementum.Cli.UI;

/// <summary>
/// Controls what is visible on the console. Data is loaded in the background while the user can already open another
/// view. That cancels the load, so a late answer can never overwrite the current view.
/// </summary>
public sealed class Screen : IDisposable
{
    private readonly CliSettings _settings;
    private readonly ILogger<Screen> _logger;
    private readonly Lock _lock = new();
    private CancellationTokenSource? _currentView;

    public Screen(CliSettings settings, ILogger<Screen> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(logger);

        _settings = settings;
        _logger = logger;
    }

    /// <summary>Shows a new view and cancels the load of the previous one.</summary>
    public void Show(Action draw) => StartView(draw);

    /// <summary>Changes a part of the current view.</summary>
    public void Update(Action draw)
    {
        lock (_lock)
            draw();
    }

    /// <summary>
    /// Shows a new view: first a message, then the loaded data or an error. If another view is shown in the meantime,
    /// nothing more is drawn. The returned task never fails.
    /// </summary>
    public async Task LoadAsync<T>(
        string title, string loadingMessage, Func<CancellationToken, Task<T>> load, Action<T> drawResult)
    {
        var token = StartView(() => DrawMessage(title, loadingMessage));
        try
        {
            var result = await load(token);
            DrawIfStillVisible(() => drawResult(result), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Another view is visible.
        }
        catch (CliException ex)
        {
            CliLogMessages.RequestFailed(_logger, title, ex);
            DrawIfStillVisible(() => DrawError(title, ex.Message), token);
        }
        catch (Exception ex)
        {
            CliLogMessages.ViewFailed(_logger, title, ex);
            DrawIfStillVisible(() => DrawError(title, CliStrings.UnexpectedErrorMessage), token);
        }
    }

    /// <summary>Cancels the current load when the application ends.</summary>
    public void Dispose()
    {
        lock (_lock)
            CancelCurrentView();
    }

    private CancellationToken StartView(Action draw)
    {
        lock (_lock)
        {
            CancelCurrentView();
            _currentView = new CancellationTokenSource();

            ClearAndDraw(draw);
            return _currentView.Token;
        }
    }

    private void CancelCurrentView()
    {
        _currentView?.Cancel();
        _currentView?.Dispose();
        _currentView = null;
    }

    private void DrawIfStillVisible(Action draw, CancellationToken token)
    {
        lock (_lock)
        {
            if (!token.IsCancellationRequested)
                ClearAndDraw(draw);
        }
    }

    private static void ClearAndDraw(Action draw)
    {
        CliOutputHelper.SafeClear();
        draw();
    }

    private static void DrawMessage(string title, string message)
    {
        CliOutputHelper.RenderViewHeader(title);
        Console.WriteLine();
        Console.WriteLine($"  {message}");
        CliOutputHelper.RenderViewFooter();
    }

    private void DrawError(string title, string message)
    {
        CliOutputHelper.RenderViewHeader(title);
        CliOutputHelper.RenderError(message, _settings.LogFolder);
        CliOutputHelper.RenderViewFooter();
    }
}
