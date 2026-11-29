namespace Elementum.Contracts;

/// <summary>A precious metal.</summary>
public sealed record MetalDto
{
    /// <summary>ID of the metal.</summary>
    public int Id { get; init; }

    /// <summary>Symbol of the metal, e.g. XAU.</summary>
    public string Symbol { get; init; } = string.Empty;

    /// <summary>English name of the metal, e.g. Gold.</summary>
    public string Name { get; init; } = string.Empty;
}
