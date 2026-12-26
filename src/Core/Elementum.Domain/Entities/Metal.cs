using Elementum.Domain.Constants;

namespace Elementum.Domain.Entities;

/// <summary>
/// Domain entity for a supported metal. The rows come from the <see cref="MetalCatalog"/>.
/// </summary>
public class Metal
{
    public int Id { get; init; }
    public required string Symbol { get; init; }
    public required string Name { get; init; }
}
