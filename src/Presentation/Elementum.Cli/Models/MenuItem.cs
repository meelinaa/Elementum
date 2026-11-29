using Elementum.Cli.UI.Views.Abstractions;

namespace Elementum.Cli.Models;

/// <summary>One entry in the main menu.</summary>
/// <param name="Key">Opens the entry directly.</param>
/// <param name="Title">Name of the entry.</param>
/// <param name="Description">Text next to the title.</param>
/// <param name="View">View to open, or null to close the application.</param>
/// <param name="StartsGroup">There is an empty line above the entry.</param>
public sealed record MenuItem(char Key, string Title, string Description, IDetailView? View, bool StartsGroup = false);
