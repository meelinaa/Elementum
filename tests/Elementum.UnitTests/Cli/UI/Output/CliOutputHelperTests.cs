using Elementum.Cli.UI.Output;

namespace Elementum.UnitTests.Cli.UI.Output;

[Collection(ConsoleCollection.Name)]
public class CliOutputHelperTests
{
    // RIGHT-[B]ICEP: lines are as long as possible, but not longer. A long word gets a line of its own
    [Theory]
    [InlineData("", 10, "")]
    [InlineData("12345 7890", 10, "12345 7890")]
    [InlineData("12345 78901", 10, "12345", "78901")]
    [InlineData("a bb http://127.0.0.1:5093/ cc dd", 10, "a bb", "http://127.0.0.1:5093/", "cc dd")]
    public void WrapWords_SplitsBetweenWords(string text, int width, params string[] expected)
    {
        Assert.Equal(expected, CliOutputHelper.WrapWords(text, width));
    }

    // RIGHT-[B]ICEP: a text that is too long for the box, e.g. a path, continues on the next line
    [Theory]
    [InlineData(0, 1)]
    [InlineData(64, 1)]
    [InlineData(65, 2)]
    [InlineData(129, 3)]
    public void RenderBoxText_SplitsLongTexts(int length, int expectedLines)
    {
        // Arrange
        using var console = new ConsoleCapture();

        // Act
        CliOutputHelper.RenderBoxText(new string('x', length));

        // Assert
        var lines = console.Text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expectedLines, lines.Length);
        Assert.All(lines, line => Assert.Equal((70, "  │ ", " │"), (line.Length, line[..4], line[^2..])));
        Assert.Equal(length, console.Text.Count(character => character == 'x'));
    }

    // [R]IGHT-BICEP: all parts of a view have the same width, also if it is wider than usual
    [Theory]
    [InlineData(72)]
    [InlineData(100)]
    public void Frames_HaveSameWidth(int width)
    {
        // Arrange
        using var console = new ConsoleCapture();

        // Act
        CliOutputHelper.RenderViewHeader("TITLE", width);
        CliOutputHelper.RenderViewFooter("29.11.2026", width);

        // Assert
        var lines = console.Text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(7, lines.Length);
        Assert.All(lines, line => Assert.Equal(width, line.Length));
        Assert.Contains("║ Last update from: 29.11.2026 ", console.Text);
    }

    // [R]IGHT-BICEP: all parts of a section box have the same width, also with a long title
    [Theory]
    [InlineData(72)]
    [InlineData(79)]
    public void Boxes_HaveSameWidth(int width)
    {
        // Arrange
        using var console = new ConsoleCapture();

        // Act
        CliOutputHelper.RenderSectionTitle("A title with many words, but it still fits into the border", width);
        CliOutputHelper.RenderBoxLine("text", width);
        CliOutputHelper.RenderBoxBottom(width);

        // Assert
        var lines = console.Text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["  ┌─ A", "  │tex", "  └───"], lines.Select(line => line[..6]));
        Assert.All(lines, line => Assert.Equal(width - 2, line.Length));
    }
}
