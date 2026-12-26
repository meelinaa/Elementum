namespace Elementum.Application.Models;

/// <summary>Result of an import.</summary>
/// <param name="Imported">Candles that were added.</param>
/// <param name="AlreadyPresent">Candles whose metal, currency and day already had one. They stay unchanged.</param>
public sealed record HistoryImportResult(int Imported, int AlreadyPresent);
