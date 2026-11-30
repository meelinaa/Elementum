using System.Runtime.CompilerServices;
using Elementum.Contracts;

namespace Elementum.UnitTests.Contracts;

public class RequiredFieldsTests
{
    /// <summary>Without another page, the API does not have to send its link.</summary>
    private static readonly string[] OptionalFields =
        [nameof(PriceHistoryPageDto.NextPageUrl), nameof(PriceHistoryPageDto.PrevPageUrl)];

    // RIGHT-BIC[E]P: a missing field must be an error. Otherwise, a price would be 0, for example if the CLI and the API
    // have different versions. If a value can be missing, the API sends null
    [Fact]
    public void AllFields_AreRequired()
    {
        // Act
        var fields = typeof(MetalDto).Assembly.GetExportedTypes()
            .Where(type => type.IsClass)
            .SelectMany(type => type.GetProperties())
            .ToList();

        // Assert
        Assert.NotEmpty(fields);
        Assert.Equal(
            OptionalFields,
            from field in fields
            where !field.IsDefined(typeof(RequiredMemberAttribute), inherit: false)
            select field.Name);
    }
}
