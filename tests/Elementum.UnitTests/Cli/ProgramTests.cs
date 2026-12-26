using Elementum.Cli.Constants;

namespace Elementum.UnitTests.Cli;

[Collection(ConsoleCollection.Name)]
public class ProgramTests
{
    // RIGHT-BIC[E]P: without a keyboard, there is a clear message. Before, the CLI crashed with a stack trace
    [Fact]
    public void Run_WhenInputIsRedirected_ExitsWithMessage()
    {
        // Arrange
        using var console = new ConsoleCapture();
        var previousError = Console.Error;
        using var error = new StringWriter();
        Console.SetError(error);

        try
        {
            // Act
            var exitCode = Elementum.Cli.Program.Run(isInputRedirected: true);

            // Assert
            Assert.Equal(1, exitCode);
            Assert.Equal(CliStrings.KeyboardRequired + Environment.NewLine, error.ToString());
            Assert.Empty(console.Text);
        }
        finally
        {
            Console.SetError(previousError);
        }
    }
}
