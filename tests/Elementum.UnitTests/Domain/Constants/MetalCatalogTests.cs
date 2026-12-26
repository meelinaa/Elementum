using Elementum.Domain.Constants;
using Elementum.Domain.Exceptions;

namespace Elementum.UnitTests.Domain.Constants;

public class MetalCatalogTests
{
    // RIGHT-B[I]CEP: IDs are primary keys of existing databases and must never change
    [Fact]
    public void All_ContainsTheFourMetalsWithTheirDatabaseIds()
    {
        Assert.Equal(
            [(1, "XAU", "Gold"), (2, "XAG", "Silver"), (3, "XPT", "Platinum"), (4, "XPD", "Palladium")],
            MetalCatalog.All.Select(metal => (metal.Id, metal.Symbol, metal.Name)));
    }

    // RIGHT-[B]ICEP: case and surrounding spaces do not matter
    [Theory]
    [InlineData("XAU", "Gold")]
    [InlineData("xag", "Silver")]
    [InlineData("  XpT ", "Platinum")]
    [InlineData("XPD", "Palladium")]
    public void Get_ReturnsMetalWithSymbol(string symbol, string expectedName)
    {
        Assert.Equal(expectedName, MetalCatalog.Get(symbol).Name);
    }

    // RIGHT-BIC[E]P: the message names the wrong symbol and the valid ones
    [Theory]
    [InlineData("ABC", "'ABC'")]
    [InlineData("Gold", "'Gold'")]
    [InlineData(" XAUX ", "'XAUX'")]
    [InlineData("", "''")]
    [InlineData(null, "''")]
    public void Get_WhenSymbolIsUnknown_ThrowsWithSupportedSymbols(string? symbol, string expectedSymbol)
    {
        var exception = Assert.Throws<UnknownMetalException>(() => MetalCatalog.Get(symbol));

        Assert.Equal(
            $"There is no metal with the symbol {expectedSymbol}. Supported symbols: XAU, XAG, XPT, XPD.",
            exception.Message);
    }
}
