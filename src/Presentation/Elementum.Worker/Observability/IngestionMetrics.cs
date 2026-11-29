using System.Diagnostics.Metrics;

namespace Elementum.Worker.Observability;

/// <summary>
/// Metrics of the import, named by the OpenTelemetry conventions. Prometheus changes the names slightly, e.g. to
/// <c>elementum_ingestion_runs_total</c>.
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

    /// <summary>Unix time in seconds, or 0 if there was no successful run since the start.</summary>
    private long _lastSuccess;

    /// <summary>Creates the meter and its instruments.</summary>
    /// <param name="meterFactory">Disposes the meter together with the host and separates the meters of parallel tests.</param>
    /// <param name="timeProvider">Clock for the time of the last successful run.</param>
    public IngestionMetrics(IMeterFactory meterFactory, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _timeProvider = timeProvider;

        var meter = meterFactory.Create(MeterName);
        _runs = meter.CreateCounter<long>("elementum.ingestion.runs", "{run}", "Finished runs by outcome.");
        _errors = meter.CreateCounter<long>("elementum.ingestion.errors", "{error}", "Failed runs by type of error.");
        _pricesSaved = meter.CreateCounter<long>("elementum.ingestion.prices_saved", "{price}", "New prices.");
        meter.CreateObservableGauge(
            "elementum.ingestion.last_success.time", ObserveLastSuccess, "s", "Unix time of the last successful run.");

        // Prometheus only detects an increase if it already knows a previous value. Without these zeros, the first
        // error after a start would not be visible.
        foreach (var outcome in (string[])[Success, Error, Skipped])
            RecordRun(outcome, count: 0);
        _pricesSaved.Add(0);
    }

    /// <summary>Counts a successful run and its new prices, and remembers its time.</summary>
    /// <param name="newPrices">Is 0 if the upstream still sends the previous quote.</param>
    public void RecordSuccess(int newPrices)
    {
        RecordRun(Success);
        _pricesSaved.Add(newPrices);
        Volatile.Write(ref _lastSuccess, _timeProvider.GetUtcNow().ToUnixTimeSeconds());
    }

    /// <summary>Counts a failed run.</summary>
    /// <param name="errorType">Name of the exception. Must not contain details, so there are only a few values.</param>
    public void RecordError(string errorType)
    {
        RecordRun(Error);
        _errors.Add(1, new KeyValuePair<string, object?>("error.type", errorType));
    }

    /// <summary>Counts a run that was skipped because another instance was already importing.</summary>
    public void RecordSkipped() => RecordRun(Skipped);

    private void RecordRun(string outcome, int count = 1) =>
        _runs.Add(count, new KeyValuePair<string, object?>("outcome", outcome));

    private IEnumerable<Measurement<long>> ObserveLastSuccess()
    {
        var lastSuccess = Volatile.Read(ref _lastSuccess);
        return lastSuccess == 0 ? [] : [new Measurement<long>(lastSuccess)];
    }
}
