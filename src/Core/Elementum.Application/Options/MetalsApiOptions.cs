using System.ComponentModel.DataAnnotations;

namespace Elementum.Application.Options;

/// <summary>
/// Configuration for the external metals API (api.edelmetalle.de).
/// Fail-fast validation with DataAnnotations without predefined fallback URLs.
/// </summary>
public class MetalsApiOptions
{
    public const string SectionName = "MetalsApi";

    [Required(ErrorMessage = "MetalsApi:BaseUrl is required and must not be empty.")]
    [Url(ErrorMessage = "MetalsApi:BaseUrl must be a valid absolute URL.")]
    public string BaseUrl { get; set; } = null!;
}
