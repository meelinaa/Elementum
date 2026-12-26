using Elementum.Application.Exceptions;

namespace Elementum.UnitTests.Application.Exceptions;

public class ApplicationExceptionMessageTests
{
    // [R]IGHT-BICEP: These messages appear in the log, so they must say what is wrong and how to fix it
    [Fact]
    public void Message_DescribesProblem()
    {
        Assert.Equal(
            "Connection string is missing. Set ConnectionStrings:DefaultConnection in appsettings.Development.json, "
            + "or the environment variable ConnectionStrings__DefaultConnection or CONNECTION_STRING.",
            ConfigurationException.MissingConnectionString("DefaultConnection").Message);
        Assert.Equal(
            "Setting RateLimiting:Window has the invalid value 'abc'. Expected: a time span.",
            ConfigurationException.InvalidValue("RateLimiting:Window", "abc", "a time span").Message);
        Assert.Equal(
            "Setting ConnectionStrings:Redis is invalid. Expected: host:port.",
            ConfigurationException.InvalidSecretValue("ConnectionStrings:Redis", "host:port").Message);
        Assert.Equal(
            "External metals API returned an empty or invalid response body.",
            ExternalApiException.InvalidPayload().Message);
        Assert.Equal(
            "The connection to the external metals API broke before its response was complete.",
            ExternalApiException.IncompleteResponse(new IOException()).Message);
        Assert.Equal(
            "Only 2 of 8 prices can be saved, because the metals table is incomplete.",
            IncompleteMetalsTableException.For(2, 8).Message);
        var fileException = HistoryFileException.WithErrors(["Line 2: first", "Line 3: second"]);
        Assert.Equal("The file contains 2 error(s), so nothing was changed.", fileException.Message);
        Assert.Equal(["Line 2: first", "Line 3: second"], fileException.Errors);
    }
}
