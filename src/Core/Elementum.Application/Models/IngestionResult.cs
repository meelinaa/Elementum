namespace Elementum.Application.Models;

/// <summary>Result of an import.</summary>
/// <param name="QuoteTime">Time of the current quote. If it is old, the upstream feed may be frozen.</param>
/// <param name="NewTicks">Number of new price ticks. It is 0 if the upstream still sends the previous quote.</param>
public readonly record struct IngestionResult(DateTimeOffset QuoteTime, int NewTicks);
