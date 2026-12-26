using Elementum.Application.Requests;
using Elementum.Application.Validation;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Application.Validation;

public class HistoryQueryRequestValidatorTests
{
    private readonly HistoryQueryRequestValidator _validator =
        new(new FakeTimeProvider(new DateTimeOffset(2026, 8, 17, 12, 0, 0, TimeSpan.Zero)));

    // [R]IGHT-BICEP: omitted currency, dates, and take is a valid history query
    [Fact]
    public void Validate_WhenDefaults_PassesValidation()
    {
        Assert.True(_validator.Validate(new HistoryQueryRequest()).IsValid);
    }

    // RIGHT-BIC[E]P: unsupported currency fails on the combined history request, not as a raw query string
    [Fact]
    public void Validate_WhenCurrencyUnsupported_FailsOnCurrency()
    {
        var result = _validator.Validate(new HistoryQueryRequest { Currency = "GBP" });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(HistoryQueryRequest.Currency));
    }

    // RIGHT-BIC[E]P: invalid from is still rejected after currency is folded into the same model
    [Fact]
    public void Validate_WhenFromInvalid_FailsOnFrom()
    {
        var result = _validator.Validate(new HistoryQueryRequest { From = "not-a-date" });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(HistoryQueryRequest.From));
    }

    // RIGHT-BIC[E]P: the paging values are checked, too
    [Theory]
    [InlineData(-1, 1, nameof(HistoryQueryRequest.Skip))]
    [InlineData(0, 0, nameof(HistoryQueryRequest.Take))]
    public void Validate_WhenPagingIsInvalid_FailsOnIt(int skip, int take, string expectedProperty)
    {
        var result = _validator.Validate(new HistoryQueryRequest { Skip = skip, Take = take });

        Assert.Equal(expectedProperty, Assert.Single(result.Errors).PropertyName);
    }

    // RIGHT-BIC[E]P: "today" comes from the injected clock
    [Fact]
    public void Validate_WhenToIsInTheFuture_FailsOnTo()
    {
        var result = _validator.Validate(new HistoryQueryRequest { To = "2026-08-18" });

        Assert.Equal(nameof(HistoryQueryRequest.To), Assert.Single(result.Errors).PropertyName);
    }
}
