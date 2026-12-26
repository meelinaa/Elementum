using System.Text;
using Elementum.Application.Models;
using Elementum.Worker.Inbound.Import;

namespace Elementum.UnitTests.Worker.Inbound.Import;

public class HistoryCsvReaderTests
{
    private const string Header = "date,symbol,currency,open,high,low,close";

    private static readonly HistoricalCandleRow GoldRow =
        new(2, new DateOnly(2026, 8, 21), "XAU", "USD", 3337.10m, 3349.80m, 3331.40m, 3344.25m);

    // [R]IGHT-BICEP: every line becomes a row with its line number. Comments and empty lines are skipped but counted
    [Fact]
    public void Parse_ValidLines_ReturnsRowsWithTheirLineNumbers()
    {
        // Arrange - symbol and currency in lower case, spaces around the values
        string[] lines =
        [
            "# Synthetic example",
            Header,
            "",
            "2026-08-21,XAU,USD,3337.10,3349.80,3331.40,3344.25",
            "   ",
            "  # another comment",
            " 2026-08-21 , xag , eur , 32 , 32.5 , 31.75 , 32.2 "
        ];

        // Act
        var (rows, errors) = HistoryCsvReader.Parse(lines);

        // Assert
        Assert.Empty(errors);
        Assert.Equal(
            [
                GoldRow with { LineNumber = 4 },
                new HistoricalCandleRow(7, new DateOnly(2026, 8, 21), "XAG", "EUR", 32m, 32.5m, 31.75m, 32.2m)
            ],
            rows);
    }

    // RIGHT-B[I]CEP: the header may use upper case and spaces
    [Fact]
    public void Parse_HeaderInOtherSpelling_IsAccepted()
    {
        var (rows, errors) = HistoryCsvReader.Parse([" Date, Symbol ,CURRENCY,open,high,low,close", "2026-08-21,XAU,USD,3337.10,3349.80,3331.40,3344.25"]);

        Assert.Empty(errors);
        Assert.Equal([GoldRow], rows);
    }

    // RIGHT-BIC[E]P: without the header, the columns could be in another order. The file is rejected
    [Fact]
    public void Parse_WrongHeader_RejectsTheFile()
    {
        var (rows, errors) = HistoryCsvReader.Parse(["# comment", "date,symbol,currency,close,open,high,low", "2026-08-21,XAU,USD,1,1,1,1"]);

        Assert.Empty(rows);
        Assert.Equal(["Line 2: The first line must be \"date,symbol,currency,open,high,low,close\"."], errors);
    }

    // RIGHT-[B]ICEP: a file without a header is empty, also if it has comments
    [Theory]
    [InlineData]
    [InlineData("")]
    [InlineData("# only a comment", "")]
    public void Parse_EmptyFile_IsRejected(params string[] lines)
    {
        var (rows, errors) = HistoryCsvReader.Parse(lines);

        Assert.Empty(rows);
        Assert.Equal(["The file is empty. Its first line must be \"date,symbol,currency,open,high,low,close\"."], errors);
    }

    // RIGHT-[B]ICEP: a file with only the header has no rows and no errors. The use case reports that it has no prices
    [Fact]
    public void Parse_OnlyHeader_ReturnsNoRows()
    {
        var (rows, errors) = HistoryCsvReader.Parse([Header]);

        Assert.Empty(rows);
        Assert.Empty(errors);
    }

    // RIGHT-BIC[E]P: every wrong line is reported with its number, and the valid lines are still read
    [Fact]
    public void Parse_WrongLines_ReportsAllOfThem()
    {
        string[] lines =
        [
            Header,
            "2026-08-21,XAU,USD,3337.10,3349.80,3331.40",
            "2026-08-21,XAU,USD,3,337.10,3349.80,3331.40,3344.25",
            "21.08.2026,XAU,USD,3337.10,3349.80,3331.40,3344.25",
            "2026-02-30,XAU,USD,3337.10,3349.80,3331.40,3344.25",
            "2026-08-21,XAU,USD,abc,3349.80,3331.40,3344.25",
            "2026-08-21,XAU,USD,3337.10,-3349.80,3331.40,3344.25",
            "2026-08-21,XAU,USD,3337.10,3349.80,1e3,3344.25",
            "2026-08-21,XAU,USD,3337.10,3349.80,3331.40,",
            "2026-08-21,XAU,USD,3337.10,3349.80,3331.40,3344.25"
        ];

        var (rows, errors) = HistoryCsvReader.Parse(lines);

        Assert.Equal([GoldRow with { LineNumber = 10 }], rows);
        Assert.Equal(
            [
                "Line 2: Expected 7 values separated by commas, but found 6.",
                "Line 3: Expected 7 values separated by commas, but found 8.",
                "Line 4: The date '21.08.2026' must look like 2026-08-21.",
                "Line 5: The date '2026-02-30' must look like 2026-08-21.",
                "Line 6: The open price 'abc' must be a number like 3344.25, with a point as decimal separator.",
                "Line 7: The high price '-3349.80' must be a number like 3344.25, with a point as decimal separator.",
                "Line 8: The low price '1e3' must be a number like 3344.25, with a point as decimal separator.",
                "Line 9: The close price '' must be a number like 3344.25, with a point as decimal separator."
            ],
            errors);
    }

    // RIGHT-[B]ICEP: a file may have up to MaxRows lines with prices. One more is rejected before it is read
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Parse_TooManyLines_RejectsTheFile(int extraLines, bool expectedValid)
    {
        var lines = new List<string> { Header };
        lines.AddRange(Enumerable.Repeat("2026-08-21,XAU,USD,3337.10,3349.80,3331.40,3344.25", HistoryCsvReader.MaxRows + extraLines));

        var (rows, errors) = HistoryCsvReader.Parse(lines);

        if (expectedValid)
        {
            Assert.Empty(errors);
            Assert.Equal(HistoryCsvReader.MaxRows, rows.Count);
        }
        else
        {
            Assert.Empty(rows);
            Assert.Equal(["The file has more than 100000 lines with prices. Split it into smaller files."], errors);
        }
    }

    // RIGHT-BI[C]EP: wrong lines count, too. Otherwise, a file with only errors could be of any size
    [Fact]
    public void Parse_TooManyWrongLines_RejectsTheFile()
    {
        var lines = new List<string> { Header };
        lines.AddRange(Enumerable.Repeat("wrong", HistoryCsvReader.MaxRows + 1));

        var (rows, errors) = HistoryCsvReader.Parse(lines);

        Assert.Empty(rows);
        Assert.Equal(["The file has more than 100000 lines with prices. Split it into smaller files."], errors);
    }

    // [R]IGHT-BICEP: a file in UTF-8 with a byte order mark is read like one without
    [Fact]
    public async Task ReadAsync_FileWithByteOrderMark_IsRead()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.Path, "history.csv");
        await File.WriteAllTextAsync(
            path,
            $"{Header}\r\n2026-08-21,XAU,USD,3337.10,3349.80,3331.40,3344.25\r\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var (rows, errors) = await HistoryCsvReader.ReadAsync(path);

        Assert.Empty(errors);
        Assert.Equal([GoldRow], rows);
    }

    // RIGHT-BIC[E]P: a missing file is an error with its full path, not an exception. So a relative path can be checked
    [Fact]
    public async Task ReadAsync_MissingFile_ReportsTheFullPath()
    {
        var (rows, errors) = await HistoryCsvReader.ReadAsync(Path.Combine("missing-folder", "missing.csv"));

        Assert.Empty(rows);
        Assert.Equal(
            [$"The file '{Path.Combine(Directory.GetCurrentDirectory(), "missing-folder", "missing.csv")}' does not exist."],
            errors);
    }

    // RIGHT-BIC[E]P: missing arguments are programming errors
    [Fact]
    public async Task MissingArguments_Throw()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => HistoryCsvReader.ReadAsync(" "));
        Assert.Throws<ArgumentNullException>(() => HistoryCsvReader.Parse(null!));
    }
}
