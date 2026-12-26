namespace Elementum.Worker.Hosting;

/// <summary>What the Worker does after its start.</summary>
public enum WorkerMode
{
    /// <summary>Runs as a service and imports the prices on its schedule.</summary>
    Daemon,

    /// <summary>Imports the prices once and ends (<c>--run-once</c>).</summary>
    SingleRun,

    /// <summary>Imports historical candles from a file and ends (<c>--import-history &lt;file&gt;</c>).</summary>
    ImportHistory,

    /// <summary>Removes the candles of a file again and ends (<c>--remove-history &lt;file&gt;</c>).</summary>
    RemoveHistory
}
