using System.Diagnostics.Metrics;

namespace Elementum.Worker.Observability;

/// <summary>
/// Metrics for the metals ingestion job (runs, errors) for production observability.
/// </summary>
public sealed class IngestionMetrics
{
    public const string MeterName = "Elementum.Worker";

    private readonly Counter<long> _runsTotal;
    private readonly Counter<long> _errorsTotal;
    private readonly Counter<long> _pricesSavedTotal;

    /// <summary>Creates the meter and counters for ingestion runs, errors, and new prices.</summary>
    /// <param name="meterFactory">Disposes the meter together with the host and separates the meters of parallel tests.</param>
    public IngestionMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var meter = meterFactory.Create(MeterName, "1.0");
        _runsTotal = meter.CreateCounter<long>("ingestion_runs_total", description: "Total number of ingestion job runs");
        _errorsTotal = meter.CreateCounter<long>("ingestion_errors_total", description: "Total number of ingestion errors");
        _pricesSavedTotal = meter.CreateCounter<long>("ingestion_prices_saved_total", description: "Total number of new prices saved");
    }

    /// <summary>Increments the ingestion runs counter by one.</summary>
    public void RecordRun() => _runsTotal.Add(1);

    /// <summary>Increments the ingestion errors counter by one, with optional reason tag.</summary>
    public void RecordError(string? reason = null) => _errorsTotal.Add(1, new KeyValuePair<string, object?>("reason", reason ?? "unknown"));

    /// <summary>Adds the given count to the prices-saved counter.</summary>
    public void RecordPricesSaved(int count) => _pricesSavedTotal.Add(count);
}
