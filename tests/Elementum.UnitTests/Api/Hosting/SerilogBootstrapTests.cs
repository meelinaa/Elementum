using Elementum.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Elementum.UnitTests.Api.Hosting;

[Collection(ConsoleCollection.Name)]
public class SerilogBootstrapTests
{
    // RIGHT-BIC[E]P: without Serilog settings, errors must still reach the console instead of being lost
    [Fact]
    public void UseElementumSerilog_WhenNoSinkIsConfigured_WritesToConsole()
    {
        // Arrange
        var originalOut = Console.Out;
        using var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            var builder = WebApplication.CreateBuilder();
            ((IConfigurationBuilder)builder.Configuration).Sources.Clear();
            builder.Host.UseElementumSerilog();
            var app = builder.Build();

            // Act
            app.Logger.LogError("visible without configuration");

            // Assert
            Assert.Contains("visible without configuration", output.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }
}
