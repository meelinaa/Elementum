using System.Globalization;

namespace Elementum.Application.Exceptions;

/// <summary>
/// Thrown when a file with historical prices contains errors. In this case, nothing of the file is saved.
/// </summary>
public sealed class HistoryFileException : ApplicationException
{
    private HistoryFileException(IReadOnlyList<string> errors)
        : base(string.Create(CultureInfo.InvariantCulture, $"The file contains {errors.Count} error(s), so nothing was changed.")) =>
        Errors = errors;

    /// <summary>One message for each problem, with its line number.</summary>
    public IReadOnlyList<string> Errors { get; }

    public static HistoryFileException WithErrors(IReadOnlyList<string> errors) => new(errors);
}
