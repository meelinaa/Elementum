namespace Elementum.Application.Models;

/// <summary>Result of removing the candles of a file.</summary>
/// <param name="Removed">Candles that were removed.</param>
/// <param name="Kept">
/// Candles that were kept, because they have other prices than the file, their day has ticks, or they did not exist.
/// </param>
public sealed record HistoryRemovalResult(int Removed, int Kept);
