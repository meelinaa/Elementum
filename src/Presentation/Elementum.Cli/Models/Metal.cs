namespace Elementum.Cli.Models;

/// <summary>A metal that can be selected in the CLI.</summary>
public sealed record Metal(string Symbol, string Name)
{
    /// <summary>All metals in the order of their keys: [1] Gold to [4] Palladium.</summary>
    public static IReadOnlyList<Metal> All { get; } =
    [
        new("XAU", "Gold"),
        new("XAG", "Silver"),
        new("XPT", "Platinum"),
        new("XPD", "Palladium")
    ];

    /// <summary>Name and symbol for the header of a view, e.g. "GOLD (XAU)".</summary>
    public string HeaderTitle => $"{Name.ToUpperInvariant()} ({Symbol})";
}
