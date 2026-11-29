using Elementum.Domain.Constants;

namespace Elementum.Domain.Entities;

/// <summary>
/// Domain entity for a supported metal. The rows come from the <see cref="MetalCatalog"/>.
/// </summary>
public class Metal
{
    public int Id { get; init; }
    public string Symbol { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
}
