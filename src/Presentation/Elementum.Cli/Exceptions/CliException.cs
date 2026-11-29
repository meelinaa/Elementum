namespace Elementum.Cli.Exceptions;

/// <summary>
/// Base class for CLI-level exceptions. Their messages are written for the user.
/// </summary>
public abstract class CliException : Exception
{
    protected CliException(string message, Exception? innerException = null) : base(message, innerException) { }
}
