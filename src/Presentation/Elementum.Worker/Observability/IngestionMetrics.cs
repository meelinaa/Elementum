using System.Diagnostics.Metrics;

namespace Elementum.Worker.Observability;

/// <summary>
/// Metrics of the import and the daily maintenance, named by the OpenTelemetry conventions. Prometheus changes the names
/// slightly, e.g. to <c>elementum_ingestion_runs_total</c>.
/// </summary>
public sealed class IngestionMetrics
{
    public const string MeterName = "Elementum.Worker";

    private const string Success = "success";
    private const string Error = "error";
    private const string Skipped = "skipped";

    private readonly TimeProvider _timeProvider;
    private readonly Counter<long> _runs;
    private readonly Counter<long> _errors;
    private readonly Counter<long> _pricesSaved;
    private readonly Counter<long> _maintenanceRuns;

    /// <summary>Unix time in seconds, or 0 if there was no successful import since the start.</summary>
    private long _lastSuccess;

    /// <summary>Unix time in seconds, or 0 if there was no quote since the start.</summary>
    private long _quoteTime;

    /// <summary>Creates the meter and its instruments.</summary>
    /// <param name="meterFactory">Disposes the meter together with the host and separates the meters of parallel tests.</param>
    /// <param name="timeProvider">Clock for the time of the last successful import.</param>
    public IngestionMetrics(IMeterFactory meterFactory, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _timeProvider = timeProvider;

        var meter = meterFactory.Create(MeterName);
        _runs = meter.CreateCounter<long>("elementum.ingestion.runs", "{run}", "Finished imports by outcome.");
        _errors = meter.CreateCounter<long>("elementum.ingestion.errors", "{error}", "Failed imports by type of error.");
        _pricesSaved = meter.CreateCounter<long>("elementum.ingestion.prices_saved", "{price}", "New prices.");
        _maintenanceRuns = meter.CreateCounter<long>(
            "elementum.maintenance.runs", "{run}", "Finished daily maintenance runs by outcome.");
        meter.CreateObservableGauge(
            "elementum.ingestion.last_success.time",
            () => Observe(ref _lastSuccess),
            "s",
            "Unix time of the last successful import.");
        meter.CreateObservableGauge(
            "elementum.ingestion.quote.time",
            () => Observe(ref _quoteTime),
            "s",
            "Unix time of the prices in the last quote. It does not change while the upstream feed is frozen.");

        // Prometheus only detects an increase if it already knows a previous value. Without these zeros, the first
        // error after a start would not be visible.
        foreach (var outcome in (string[])[Success, Error, Skipped])
            Add(_runs, outcome, count: 0);
        foreach (var outcome in (string[])[Success, Error])
            Add(_maintenanceRuns, outcome, count: 0);
        _pricesSaved.Add(0);
    }

    /// <summary>Counts a successful import and its new prices, and remembers its time and the time of the quote.</summary>
    /// <param name="newPrices">Is 0 if the upstream still sends the previous quote.</param>
    /// <param name="quoteTime">Time of the prices.</param>
    public void RecordSuccess(int newPrices, DateTimeOffset quoteTime)
    {
        Add(_runs, Success);
        _pricesSaved.Add(newPrices);
        Volatile.Write(ref _lastSuccess, _timeProvider.GetUtcNow().ToUnixTimeSeconds());
        Volatile.Write(ref _quoteTime, quoteTime.ToUnixTimeSeconds());
    }

    /// <summary>Counts a failed import.</summary>
    /// <param name="errorType">Name of the exception. Must not contain details, so there are only a few values.</param>
    public void RecordError(string errorType)
    {
        Add(_runs, Error);
        _errors.Add(1, new KeyValuePair<string, object?>("error.type", errorType));
    }

    /// <summary>Counts an import that was skipped because another instance was already importing.</summary>
    public void RecordSkipped() => Add(_runs, Skipped);

    /// <summary>Counts a successful daily maintenance.</summary>
    public void RecordMaintenanceSuccess() => Add(_maintenanceRuns, Success);

    /// <summary>Counts a failed daily maintenance. The import before it was successful.</summary>
    public void RecordMaintenanceError() => Add(_maintenanceRuns, Error);

    private static void Add(Counter<long> counter, string outcome, int count = 1) =>
        counter.Add(count, new KeyValuePair<string, object?>("outcome", outcome));

    private static IEnumerable<Measurement<long>> Observe(ref long time)
    {
        var value = Volatile.Read(ref time);
        return value == 0 ? [] : [new Measurement<long>(value)];
    }
}
