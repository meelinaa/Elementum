namespace Elementum.Application.DTOs;

public sealed record MetalDto
{
    public int Id { get; init; }
    public string Symbol { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
}
