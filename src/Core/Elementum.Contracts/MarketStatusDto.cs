using System.Text.Json.Serialization;

namespace Elementum.Contracts;

/// <summary>The current price compared with the previous close.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MarketStatusDto>))]
public enum MarketStatusDto
{
    /// <summary>The current price is lower.</summary>
    [JsonStringEnumMemberName("bearish")]
    Bearish,

    /// <summary>Both prices are the same.</summary>
    [JsonStringEnumMemberName("unchanged")]
    Unchanged,

    /// <summary>The current price is higher.</summary>
    [JsonStringEnumMemberName("bullish")]
    Bullish
}
