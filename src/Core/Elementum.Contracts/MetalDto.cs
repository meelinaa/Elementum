namespace Elementum.Contracts;

/// <summary>A precious metal.</summary>
public sealed record MetalDto
{
    /// <summary>ID of the metal.</summary>
    public required int Id { get; init; }

    /// <summary>Symbol of the metal, e.g. XAU.</summary>
    public required string Symbol { get; init; }

    /// <summary>English name of the metal, e.g. Gold.</summary>
    public required string Name { get; init; }
}
