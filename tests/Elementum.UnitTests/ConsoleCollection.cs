namespace Elementum.UnitTests;

/// <summary>
/// Tests that redirect the console share one collection. <see cref="Console.Out"/> exists only once per process,
/// so these tests must not run in parallel.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ConsoleCollection
{
    public const string Name = "Console";
}
