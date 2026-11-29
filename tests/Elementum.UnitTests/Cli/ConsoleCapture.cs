namespace Elementum.UnitTests.Cli;

/// <summary>
/// Collects everything that is written to the console until it is disposed.
/// Tests that use it must be in the <see cref="ConsoleCollection"/>.
/// </summary>
internal sealed class ConsoleCapture : IDisposable
{
    private readonly TextWriter _previous = Console.Out;
    private readonly StringWriter _output = new();

    public ConsoleCapture() => Console.SetOut(_output);

    /// <summary>The collected text with the line endings of this computer.</summary>
    public string Text => _output.ToString().ReplaceLineEndings();

    public void Clear() => _output.GetStringBuilder().Clear();

    public void Dispose() => Console.SetOut(_previous);
}
