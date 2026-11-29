using Elementum.Cli.UI.Input;

namespace Elementum.UnitTests.Cli.UI.Input;

public class KeyInputTests
{
    private static ConsoleKeyInfo Key(char character, ConsoleKey key) => new(character, key, shift: false, alt: false, control: false);

    // RIGHT-[B]ICEP: 1 to 4 can be pressed on the number row, on the number pad, and on keyboards without digits
    [Theory]
    [InlineData('1', ConsoleKey.D1, 1)]
    [InlineData('4', ConsoleKey.D4, 4)]
    [InlineData('1', ConsoleKey.NumPad1, 1)]
    [InlineData('\0', ConsoleKey.NumPad4, 4)]
    [InlineData('&', ConsoleKey.D1, 1)]
    [InlineData('\'', ConsoleKey.D4, 4)]
    [InlineData('2', ConsoleKey.None, 2)]
    [InlineData('0', ConsoleKey.D0, null)]
    [InlineData('5', ConsoleKey.D5, null)]
    [InlineData('0', ConsoleKey.NumPad0, null)]
    [InlineData('5', ConsoleKey.NumPad5, null)]
    [InlineData('x', ConsoleKey.X, null)]
    public void GetChoice_ReturnsDigitFromOneToFour(char character, ConsoleKey key, int? expected)
    {
        Assert.Equal(expected, KeyInput.GetChoice(Key(character, key)));
    }

    // [R]IGHT-BICEP: ESC and the left arrow go back
    [Theory]
    [InlineData(ConsoleKey.Escape, true)]
    [InlineData(ConsoleKey.LeftArrow, true)]
    [InlineData(ConsoleKey.RightArrow, false)]
    [InlineData(ConsoleKey.Backspace, false)]
    public void IsBack_ReturnsTrueForEscapeAndLeftArrow(ConsoleKey key, bool expected)
    {
        Assert.Equal(expected, KeyInput.IsBack(Key('\0', key)));
    }
}
